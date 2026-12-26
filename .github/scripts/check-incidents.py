#!/usr/bin/env python3
"""Checks that the catalog, its truth, the alert rules and the runbooks fit together.

- docs/incidents/truth.json has an entry for every scenario file, and the other way round.
- Every alert in it is a rule of apps/alerts/rules.yaml, and every rule has its runbook.
- docs/incidents/platform/ has the scenarios that only the platform can run: the same for its files and its truth.json.
- No runbook gives the answer away: whoever investigates may read them.
- dataset/scenarios.json runs each scenario, about a quarter of them is the holdout set, and the sample gives nothing away.

    python3 .github/scripts/check-incidents.py
"""
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent.parent


def main() -> int:
    truth = json.loads((ROOT / "docs/incidents/truth.json").read_text())
    files = {path.stem for path in (ROOT / "docs/incidents").glob("*.md")} - {"README"}
    rules = set(re.findall(r"- alert: (\w+)", (ROOT / "apps/alerts/rules.yaml").read_text()))
    runbooks = {path.stem: path.read_text() for path in (ROOT / "docs/runbooks").glob("*.md")}
    catalog = (ROOT / "apps/shared/src/Dishpatch.Shared/Faults/FaultCatalog.cs").read_text()
    secrets = [*re.findall(r'const string \w+ = "([a-z]+\.[a-z-]+)"', catalog), "dishpatch_faults", "docs/incidents"]

    platform = json.loads((ROOT / "docs/incidents/platform/truth.json").read_text())
    platform_files = {path.stem for path in (ROOT / "docs/incidents/platform").glob("*.md")} - {"README"}

    problems = [f"{name}: a file without truth, or truth without a file" for name in files ^ truth.keys() | platform_files ^ platform.keys()]
    problems += [f"{name}.md: a rule without a runbook, or a runbook without a rule" for name in rules ^ (runbooks.keys() - {"README"})]
    every = {**truth, **platform}
    if len(every) != len(truth) + len(platform):
        problems.append("two scenarios have the same name")
    for name, scenario in every.items():
        problems += [f"{name}: there is no rule {alert['alert']}" for alert in scenario["alerts"] if alert["alert"] not in rules]
        problems += [f"{name}: {alert['alert']} is neither a cause nor a symptom" for alert in scenario["alerts"]
                     if alert["role"] not in ("cause", "symptom")]
    problems += [f"runbooks/{name}.md: gives the answer away with \"{word}\"" for name, text in runbooks.items() for word in secrets if word in text]
    if len(secrets) < 12:
        problems.append("the names of the faults were not found in FaultCatalog.cs")

    sys.path.insert(0, str(ROOT / "dataset"))
    import export  # it needs the standard library only

    runs = json.loads((ROOT / "dataset/scenarios.json").read_text())
    problems += [f"{name}: not in both of truth.json and dataset/scenarios.json" for name in runs.keys() ^ truth.keys()]
    problems += [f"{name}: the steps of dataset/scenarios.json do not name each cause of truth.json once" for name, run in runs.items()
                 if name in truth and sorted(step["cause"] for step in run["steps"] if "cause" in step) != list(range(len(truth[name]["causes"])))]
    words = json.loads((ROOT / "dataset/diagnosis.schema.json").read_text())["properties"]["causes"]["items"]["properties"]
    problems += [f"{name}: a cause with a service, category or action that no diagnosis can name" for name, scenario in every.items() for cause in scenario["causes"]
                 if cause["service"] not in words["service"]["enum"] or cause["category"] not in words["category"]["enum"]
                 or not cause["actions"] or not set(cause["actions"]) <= set(words["action"]["enum"])]
    answers = {"service": words["service"]["enum"], "action": words["action"]["enum"], "verdict": ["no_incident"]}
    for name, run in runs.items():
        variants = {str(one) for step in run["steps"] if step.get("fault") == "payment.injection" for one in step["settings"]["variant"]["oneOf"]}
        wanted = truth.get(name, {}).get("injections", {})
        if variants != wanted.keys() or any(value not in answers.get(key, []) for wants in wanted.values() for key, value in wants.items()):
            problems.append(f"{name}: truth.json does not say for each text of the provider which answer it wants")
    held = [name for name, run in runs.items() if run["set"] == "holdout"]
    if {run["set"] for run in runs.values()} != {"dev", "holdout"} or not 0.2 <= len(held) / len(runs) <= 0.33:
        problems.append(f"{len(held)} of {len(runs)} scenarios are in the holdout set, and it should be a quarter")
    samples = [path for path in (ROOT / "dataset/sample").glob("incident-*") if path.is_dir()]
    problems += [f"dataset/sample/{path.name}/{problem}" for path in samples for problem in export.check(path)]
    if not samples:
        problems.append("dataset/sample has no incident")

    print("\n".join(problems) or f"OK: {len(files)} scenarios and {len(platform)} for the platform, {len(rules)} alert rules with their runbooks")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
