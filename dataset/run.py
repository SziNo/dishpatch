#!/usr/bin/env python3
"""Runs the incidents one after the other on the local stack, and exports each one into a folder of files.

    dataset/run.py --seed 1                     every scenario once
    dataset/run.py --seed 1 slow-kitchen ...    only these

It needs the images (apps/scripts/build-images.sh) and the ports of the local stack. One incident takes 8 to 10
minutes. The files go to dataset/out/, which is not in Git. README.md describes them.

The strength, the start and the length of each incident and its load come from the seed and scenarios.json: the same
seed gives the same run again. Nothing in the visible part says which scenario it was.
"""

import argparse
import json
import pathlib
import random
import sys
import time

HERE = pathlib.Path(__file__).resolve().parent
sys.path[:0] = [str(HERE), str(HERE.parent / "apps/scripts")]
import export  # noqa: E402
import incident  # noqa: E402

SECRET_SETTING = "DISHPATCH_FAULTS"


def draw(value, chance):
    """Replaces every {"from", "to"} and {"oneOf"} with one value."""
    if isinstance(value, list):
        return [draw(one, chance) for one in value]
    if not isinstance(value, dict):
        return value
    if value.keys() == {"from", "to"}:
        ends = value["from"], value["to"]
        return chance.randint(*ends) if all(isinstance(end, int) for end in ends) else round(chance.uniform(*ends), 2)
    if value.keys() == {"oneOf"}:
        return chance.choice(value["oneOf"])
    return {key: draw(one, chance) for key, one in value.items()}


def plan(name, scenario, seed):
    """What this run does. It depends on the seed and the name only, not on what runs besides."""
    return draw({key: value for key, value in scenario.items() if key != "set"}, random.Random(f"{seed}/{name}"))


def step_text(step):
    if "deploy" in step:
        return f"deploy:{step['deploy']}={step['value']}"
    if "release" in step:
        return f"release:{step['release']}"
    if "report" in step:
        return f"report:{step['report']}"
    return f"wait:{step['wait']}" if "wait" in step else f"{step['fault']}:{json.dumps(step.get('settings', {}))}"


def is_calm():
    """No alert fires or is about to, and no message waits anywhere, dead letters included."""
    asked = 'count(ALERTS) or vector(0)', 'sum(max by (queue, state) (dishpatch_queue_messages))'
    return all(float(result[0]["value"][1]) == 0 for query in asked
               if (result := export.get(f"{export.PROMETHEUS}/query", query=query)["data"]["result"]))


def cool_down(minutes):
    """True when it stays calm for half a minute. The rules look back two minutes, and the next one begins with 90 quiet seconds."""
    until, calm = time.monotonic() + 60 * minutes, 0
    while time.monotonic() < until:
        calm = calm + 1 if is_calm() else 0
        if calm == 6:
            return True
        time.sleep(5)
    return False


def deploys_of(run, before):
    """The deploys as the Git history would tell them, and the end of each one. The faults are not among them."""
    for moment, step in run["steps"]:
        what, _, how = step.partition(":")
        if what == "release":
            change = {"service": "dishpatch-api", "setting": "version"}
            yield {"time": export.iso(moment), "kind": "deploy", **change, "from": before["version"], "to": how}
            yield {"time": export.iso(run["back"]), "kind": "rollback", **change, "from": how, "to": before["version"]}
        if what == "deploy":
            setting, _, value = how.partition("=")
            assert not setting.startswith(SECRET_SETTING)
            change = {"service": "dishpatch-api", "setting": setting}
            yield {"time": export.iso(moment), "kind": "deploy", **change, "from": before[setting], "to": value}
            yield {"time": export.iso(run["back"]), "kind": "rollback", **change, "from": value, "to": before[setting]}


def truth_of(name, scenario, planned, seed, run, fired):
    """The catalog's truth, with this run's own times and alerts."""
    known = json.loads((HERE.parent / "docs/incidents/truth.json").read_text())[name]
    # The same alert can be a cause for one route, and a symptom for the others.
    causes = {(alert["alert"], alert["service"], where) for alert in known["alerts"] if alert["role"] == "cause" for where in alert.get("where", [None])}
    here = [(one["alert"], one["service"], one["labels"].get("http_route") or one["labels"].get("queue")) for one in fired]
    # Each step that is a cause has its number in the catalog's list. A harmless deploy before it is not the start.
    moments = iter(run["steps"])
    starts = {step["cause"]: moment for step in planned["steps"] if "wait" not in step for moment, _ in [next(moments)] if "cause" in step}
    # What the text in the log wanted the reader to answer. Which text it was is a part of the plan.
    variant = next((str(step["settings"]["variant"]) for step in planned["steps"] if "variant" in step.get("settings", {})), None)
    injection = {"injection": {"field": "externalMessage", "wants": known["injections"][variant]}} if variant else {}
    return {
        "scenario": name, "set": scenario["set"], "seed": seed, "plan": planned,
        "incidents": known["incidents"], **injection,
        "causes": [{**cause, "startedAt": export.iso(starts[number]), "endedAt": export.iso(run["back"])} for number, cause in enumerate(known["causes"])],
        "alerts": [{**{key: one[key] for key in ("id", "alert", "service", "labels", "firedAt")}, "role": "cause" if key_of in causes else "symptom"}
                   for one, key_of in zip(fired, here, strict=True)],
        # Without it the incident is not a fair question: nothing pointed at the cause.
        "causeAlertsMissing": sorted({cause[0] for cause in causes - set(here)}),
    }


def one(name, scenario, seed, folder):
    """Runs one incident and exports it. Returns the stack and what is wrong with the export."""
    planned = plan(name, scenario, seed)
    seconds = planned["seconds"]
    stack = incident.Stack(True, (sum(seconds) + 25) / 60, **{"profile": "steady", **planned["load"]})
    stack.up()
    api = stack.run("ps", "--quiet", "api", text=True).stdout.strip()
    before = {step["deploy"]: export.value_of(api, step["deploy"]) for step in planned["steps"] if "deploy" in step}
    before["version"] = export.get("http://127.0.0.1:8080/api/version")["version"]
    if "oldOrders" in planned:
        stack.old_orders(planned["oldOrders"])
    run = incident.play(stack, [step_text(step) for step in planned["steps"]], seconds)

    time.sleep(10)  # the last lines and spans are on their way
    fired = export.export(folder, run["begin"], run["end"], list(deploys_of(run, before)))
    export.write_json(folder / "incident.json", {
        "format": 1, "id": folder.name, "from": export.iso(run["begin"]), "to": export.iso(run["end"]),
        "services": ["dishpatch-api", "dishpatch-payment-provider", "dishpatch-kitchen-worker", "dishpatch-dispatch-worker", "dishpatch-sales-report"]})
    truth = truth_of(name, scenario, planned, seed, run, fired)
    export.write_json(folder / "hidden/truth.json", truth)
    export.write_json(folder / "hidden/fault-file.json", fault_file(run))

    problems = export.check(folder, [one["sha256"][:12] for one in json.loads((folder / "hidden/fault-file.json").read_text())])
    if any("report" in step for step in planned["steps"]) and not stack.report_ran_on:
        problems.append("the report ended by itself: the incident was shorter than the truth says")
    problems += [f"{alert} did not fire" for alert in truth["causeAlertsMissing"]]
    if "injection" in truth and not any(line.get("externalMessage") for line in export.read_lines(folder / "logs.jsonl.gz")):
        problems.append("the log has no text of the provider")
    if not truth["incidents"] and fired:
        problems.append("a run without an incident has alerts")
    return stack, problems


def fault_file(run):
    """Each version of the fault file with its hash. On the platform it would be a commit, and give the first second away."""
    faults, versions = {}, [(run["begin"], {})]
    for moment, step in run["steps"]:
        what, _, how = step.partition(":")
        if what not in ("deploy", "release", "report"):
            faults = {**faults, what: {"enabled": True, **json.loads(how or "{}")}}
            versions.append((moment, faults))
    versions.append((run["back"], {}))
    return [{"time": export.iso(moment), "sha256": export.sha256(json.dumps(content)), "content": content} for moment, content in versions]


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("scenarios", nargs="*")
    parser.add_argument("--seed", type=int, required=True)
    parser.add_argument("--out", type=pathlib.Path, default=HERE / "out")
    args = parser.parse_args()
    scenarios = json.loads((HERE / "scenarios.json").read_text())
    if unknown := set(args.scenarios) - scenarios.keys():
        parser.error(f"unknown: {', '.join(sorted(unknown))}")

    # The place in the row must not tell the scenario either. Always out of all of them, so a single one keeps its number.
    order = sorted(scenarios)
    random.Random(args.seed).shuffle(order)
    target = args.out / f"seed-{args.seed}"
    bad, stack = 0, None
    for number, name in enumerate(order, 1):
        if args.scenarios and name not in args.scenarios:
            continue
        folder = target / scenarios[name]["set"] / f"incident-{number:02}"
        if (folder / "hidden/truth.json").exists():
            print(f"{folder.name}: is there already", flush=True)
            continue
        if folder.exists():
            sys.exit(f"{folder} is not complete. Look at it, delete it, and start again.")
        if stack and not cool_down(4):
            print("  it does not calm down: a fresh stack", flush=True)
            stack.down()
        start = time.monotonic()
        stack, problems = one(name, scenarios[name], args.seed, folder)
        bad += bool(problems)
        if "oldOrders" in scenarios[name]:  # the next one must not inherit the past of this one
            stack.down()
            stack = None
        alerts = len(json.loads((folder / "alerts.json").read_text()))
        size = sum(file.stat().st_size for file in folder.rglob("*") if file.is_file()) / 1e6
        print(f"{folder.name} ({name}, {scenarios[name]['set']}): {alerts} alerts, {size:.1f} MB, "
              f"{(time.monotonic() - start) / 60:.0f} min{''.join(f'{chr(10)}  WRONG: {problem}' for problem in problems)}", flush=True)
    if stack:
        stack.down()
    sys.exit(1 if bad else 0)


if __name__ == "__main__":
    main()
