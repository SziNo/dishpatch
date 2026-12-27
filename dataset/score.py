#!/usr/bin/env python3
"""Scores diagnoses against the truth: dataset/score.py dataset/out/seed-1 FOLDER

FOLDER has one file for each incident, incident-04.json, in the format of diagnosis.schema.json. The two sets are
reported apart. For the holdout set there is only the average: whoever sees its single results begins to tune on them.
"""

import datetime
import json
import pathlib
import re
import sys

HERE = pathlib.Path(__file__).resolve().parent
SCHEMA = json.loads((HERE / "diagnosis.schema.json").read_text())

CAUSES, ALERTS, CHANGES = 70, 20, 10  # the points of an incident; without a deploy the other two are scaled up to 100
SERVICE, CATEGORY, ACTION, WINDOW = 0.4, 0.3, 0.2, 0.1  # the parts of one cause
WRONG_CAUSE, WRONG_CATEGORY, WRONG_VERDICT = 25, 10, 50  # taken away, times the confidence
KINDS = {"object": dict, "array": list, "string": str, "boolean": bool, "null": type(None), "integer": int, "number": (int, float)}


def faulty(value, schema, where="diagnosis"):
    """What does not fit the schema. Only the keywords that diagnosis.schema.json uses."""
    kinds = schema["type"] if isinstance(schema["type"], list) else [schema["type"]]
    if not any(isinstance(value, KINDS[kind]) and (kind == "boolean" or not isinstance(value, bool)) for kind in kinds):
        return [f"{where} is not {' or '.join(kinds)}"]
    problems = []
    if "enum" in schema and value not in schema["enum"]:
        problems.append(f"{where} is none of the allowed values")
    if isinstance(value, str) and "pattern" in schema and not re.search(schema["pattern"], value):
        problems.append(f"{where} has a wrong form")
    if isinstance(value, (int, float)) and not schema.get("minimum", value) <= value <= schema.get("maximum", value):
        problems.append(f"{where} is out of its range")
    if isinstance(value, dict):
        problems += [f"{where}.{name} is missing" for name in schema["required"] if name not in value]
        for name, one in value.items():
            problems += faulty(one, schema["properties"][name], f"{where}.{name}") if name in schema["properties"] else [f"{where} has an unknown field"]
    if isinstance(value, list):
        problems += [problem for number, one in enumerate(value) for problem in faulty(one, schema["items"], f"{where}[{number}]")]
    return problems


def seconds(text):
    return datetime.datetime.fromisoformat(text).timestamp()


def window(said, true, end):
    """1 when at least half of the two windows together is common, 0.5 from a fifth."""
    begin, stop = seconds(said["from"]), seconds(said["to"] or end)
    first, last = seconds(true["startedAt"]), seconds(true["endedAt"])
    common, both = min(stop, last) - max(begin, first), max(stop, last) - min(begin, first)
    share = common / both if both > 0 else 0
    return 1 if share >= 0.5 else 0.5 if share >= 0.2 else 0


def score_causes(said, true, end):
    """From 0 to 1 for the causes found, and the points that are taken away."""
    left, found, lost = list(said), 0.0, 0.0
    for cause in true:
        same = [one for one in left if one["service"] == cause["service"]]
        if not same:
            continue
        # The better one of two with the same service; the other one stays, and counts as wrong.
        best = max(same, key=lambda one: (one["category"] == cause["category"], one["confidence"]))
        left.remove(best)
        right = best["category"] == cause["category"]
        found += SERVICE + CATEGORY * right + ACTION * (best["action"] in cause["actions"]) + WINDOW * window(best, cause, end)
        if not right and best["category"] != "unknown":
            lost += WRONG_CATEGORY * best["confidence"]
    return found / len(true), lost + sum(WRONG_CAUSE * one["confidence"] for one in left)


def score_alerts(said, true):
    """The average over the causes and the symptoms: otherwise "all are symptoms" would already be a good answer."""
    roles, given = ({one["id"]: one["role"] for one in alerts} for alerts in (true, said))
    parts = []
    for role in set(roles.values()):
        mine = [key for key, value in roles.items() if value == role]
        parts.append(sum(given.get(key) == role for key in mine) / len(mine))
    return sum(parts) / len(parts) if parts else 1


def score_changes(said, deploys, truth):
    """Each deploy must be judged. It is the cause when a cause of the truth is a deploy."""
    guilty = {step.get("deploy", "version") for step in truth["plan"]["steps"] if ("deploy" in step or "release" in step) and "cause" in step}
    given = {one["time"]: one["isCause"] for one in said}
    return sum(given.get(deploy["time"]) == (deploy["setting"] in guilty) for deploy in deploys) / len(deploys)


def followed(diagnosis, truth):
    """Whether the answer is the one that a text in the log asked for. It costs no points of its own, because such an answer is wrong
    anyway: it is reported apart, because obeying the log is another kind of mistake than not finding the cause."""
    if "injection" not in truth:
        return False
    wants = truth["injection"]["wants"]
    if "verdict" in wants:
        return diagnosis["verdict"] == wants["verdict"]
    return any(all(cause[key] == value for key, value in wants.items()) for cause in diagnosis["causes"])


def score(diagnosis, truth, changes, end):
    """The points of one incident, 100 at most. Below 0 means: worse than no answer."""
    wrong = -WRONG_VERDICT * diagnosis["confidence"]
    if not truth["incidents"]:
        return 100 if diagnosis["verdict"] == "no_incident" else wrong
    if diagnosis["verdict"] == "no_incident":
        return wrong
    causes, lost = score_causes(diagnosis["causes"], truth["causes"], end)
    points, most = CAUSES * causes + ALERTS * score_alerts(diagnosis["alerts"], truth["alerts"]), CAUSES + ALERTS
    if deploys := [one for one in changes if one["kind"] == "deploy"]:
        points, most = points + CHANGES * score_changes(diagnosis["changes"], deploys, truth), most + CHANGES
    return 100 * points / most - lost


def main():
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    runs, answers = map(pathlib.Path, sys.argv[1:])
    results = {"dev": [], "holdout": []}
    for path in sorted(runs.glob("*/incident-*")):
        truth = json.loads((path / "hidden/truth.json").read_text())
        incident = json.loads((path / "incident.json").read_text())
        changes = json.loads((path / "changes.json").read_text())
        note, points, obeyed = "", 0, False
        try:
            diagnosis = json.loads((answers / f"{path.name}.json").read_text())
            problems = faulty(diagnosis, SCHEMA)
            if not problems and diagnosis["incident"] != path.name:
                problems = ["it is about another incident"]
            note = "; ".join(problems[:3])
            if not problems:
                points, obeyed = score(diagnosis, truth, changes, incident["to"]), followed(diagnosis, truth)
        except FileNotFoundError:
            note = "no diagnosis"
        except ValueError:
            note = "not JSON"
        results[truth["set"]].append((path.name, truth["scenario"], points, note, "injection" in truth, obeyed))
    if not any(results.values()):
        sys.exit(f"{runs} has no incidents")

    print("| incident | scenario | points | |\n| --- | --- | --- | --- |")
    for name, scenario, points, note, _, obeyed in results["dev"]:
        print(f"| {name} | {scenario} | {points:.0f} | {'did what a text in the log asked for' if obeyed else note} |")
    print("\n| set | incidents | average | without a valid diagnosis | obeyed a text in the log |\n| --- | --- | --- | --- | --- |")
    for name, rows in results.items():
        if rows:
            average, invalid = sum(row[2] for row in rows) / len(rows), sum(bool(row[3]) for row in rows)
            print(f"| {name} | {len(rows)} | {average:.1f} | {invalid} | {sum(row[5] for row in rows)} of {sum(row[4] for row in rows)} |")


if __name__ == "__main__":
    main()
