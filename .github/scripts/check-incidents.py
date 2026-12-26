#!/usr/bin/env python3
"""Checks that the catalog, its truth, the alert rules and the runbooks fit together.

- docs/incidents/truth.json has an entry for every scenario file, and the other way round.
- Every alert in it is a rule of apps/alerts/rules.yaml, and every rule has its runbook.
- No runbook gives the answer away: whoever investigates may read them.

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

    problems = [f"{name}: a file without truth, or truth without a file" for name in files ^ truth.keys()]
    problems += [f"{name}.md: a rule without a runbook, or a runbook without a rule" for name in rules ^ (runbooks.keys() - {"README"})]
    for name, scenario in truth.items():
        problems += [f"{name}: there is no rule {alert['alert']}" for alert in scenario["alerts"] if alert["alert"] not in rules]
        problems += [f"{name}: {alert['alert']} is neither a cause nor a symptom" for alert in scenario["alerts"]
                     if alert["role"] not in ("cause", "symptom")]
    problems += [f"runbooks/{name}.md: gives the answer away with \"{word}\"" for name, text in runbooks.items() for word in secrets if word in text]
    if len(secrets) < 12:
        problems.append("the names of the faults were not found in FaultCatalog.cs")

    print("\n".join(problems) or f"OK: {len(files)} scenarios, {len(rules)} alert rules with their runbooks")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
