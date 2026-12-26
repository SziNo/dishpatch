#!/usr/bin/env python3
"""A diagnosis without any thought, to compare with: dataset/naive.py dataset/out/seed-1 FOLDER

The cause is in the service of the very first alert, the last deploy is guilty if there was one, and a restart helps.
It reads the visible files only. An AI that is not clearly better than this is worth nothing.
"""

import json
import pathlib
import sys


def diagnose(folder):
    incident, alerts, changes = (json.loads((folder / f"{name}.json").read_text()) for name in ("incident", "alerts", "changes"))
    deploys = [one for one in changes if one["kind"] == "deploy"]
    seen = list(dict.fromkeys((one["alert"], one["service"]) for one in alerts))
    first = alerts[0] if alerts else None
    return {
        "format": 1, "incident": incident["id"], "verdict": "incident" if first else "no_incident", "confidence": 0.5,
        "causes": [{"service": first["service"], "category": "bad_configuration" if deploys else "unknown", "from": first["firedAt"],
                    "to": first["resolvedAt"], "action": "rollback" if deploys else "restart", "confidence": 0.5}] if first else [],
        "alerts": [{"alert": alert, "service": service, "role": "symptom" if number else "cause"} for number, (alert, service) in enumerate(seen)],
        "changes": [{"time": one["time"], "isCause": one is deploys[-1]} for one in deploys],
    }


def main():
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    runs, answers = map(pathlib.Path, sys.argv[1:])
    answers.mkdir(parents=True, exist_ok=True)
    for folder in sorted(runs.glob("*/incident-*")):
        (answers / f"{folder.name}.json").write_text(json.dumps(diagnose(folder), indent=2) + "\n")


if __name__ == "__main__":
    main()
