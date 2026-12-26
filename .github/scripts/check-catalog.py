#!/usr/bin/env python3
"""Checks that apps/catalog/services.json tells the truth about the rest of the repository.

- Its services are the ones that compose.yaml runs, and the ones that a diagnosis can name.
- Every call goes to a service of the list, and every queue is one of queues/elasticmq.conf.
- Its alerts are the rules of alerts/rules.yaml, no more and no less, each with a runbook. Its SLOs are those of slos.yaml.

Whether the calls are real, scripts/observability-check.sh checks with the trace of an order.

    python3 .github/scripts/check-catalog.py
"""
import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent.parent
APPS = ROOT / "apps"


def main() -> int:
    catalog = json.loads((APPS / "catalog/services.json").read_text())
    services = {service["name"]: service for service in catalog["services"]}
    resources = {resource["name"] for resource in catalog["resources"]}
    compose = (APPS / "compose.yaml").read_text()
    images = set(re.findall(r"image: (dishpatch-[\w-]+):local", compose)) - {"dishpatch-loadgen", "dishpatch-frontend"}
    # A job has no image of its own: it is a command of the api's.
    images |= {name for name, service in services.items()
               if service["kind"] == "job" and f"command: [{name.removeprefix('dishpatch-')}]" in compose}
    named = json.loads((ROOT / "dataset/diagnosis.schema.json").read_text())["properties"]["causes"]["items"]["properties"]["service"]["enum"]
    queues = set(re.findall(r"^  dishpatch-(\w+) \{", (APPS / "queues/elasticmq.conf").read_text(), re.MULTILINE))
    rules = set(re.findall(r"- alert: (\w+)", (APPS / "alerts/rules.yaml").read_text()))
    slos = {part.group(1): re.findall(r"- name: ([\w-]+)", part.group(0))
            for part in re.finditer(r"service: (\S+).*?(?=^---|\Z)", (APPS / "catalog/slos.yaml").read_text(), re.DOTALL | re.MULTILINE)}

    problems = [f"{name}: not in both of the catalog and compose.yaml" for name in services.keys() ^ images]
    problems += [f"{name}: not in both of the catalog and diagnosis.schema.json" for name in services.keys() ^ (set(named) - {"platform"})]
    for name, service in services.items():
        for call in service["calls"]:
            if call["to"] not in services or call["how"] not in ("http", "queue") or (call["how"] == "queue") != (call.get("queue") in queues):
                problems.append(f"{name}: a call that cannot be: {call['to']} by {call['how']} {call.get('queue', '')}")
        problems += [f"{name}: there is no resource {use['resource']}" for use in service["uses"] if use["resource"] not in resources]
        if service["slos"] != slos.get(name, []):
            problems.append(f"{name}: its SLOs are not those of slos.yaml")
    listed = {alert for service in services.values() for alert in service["alerts"]}
    problems += [f"{alert}: not in both of the catalog and rules.yaml" for alert in listed ^ rules]
    problems += [f"{alert}: it has no runbook" for alert in listed if not (ROOT / catalog["runbooks"].format(alert=alert)).exists()]

    print("\n".join(problems) or f"OK: {len(services)} services with {sum(map(len, slos.values()))} SLOs and {len(listed)} alerts")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
