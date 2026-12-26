#!/usr/bin/env python3
"""Checks alerts/rules.yaml and alerts/slo-rules.yaml against a running local stack and its Prometheus (port 9090).

1. Prometheus has loaded every rule, and evaluates it without an error.
2. Every metric and every label in a rule exists right now in the services' own metrics.
3. Every metric, and every label value that a rule asks for, is also written in a test. So a new name in the code
   breaks a test first, and nobody can change the test without finding the rule here.
4. No rule gives the answer away: nothing about the failures that are switched on on purpose.

Usage: scripts/check-alerts.py        (scripts/compose-check.sh runs it, in every pull request)
"""

import json
import pathlib
import re
import sys
import time
import urllib.parse
import urllib.request

APPS = pathlib.Path(__file__).resolve().parent.parent
PROMETHEUS = "http://127.0.0.1:9090/api/v1/"
OURS = ("job", "instance")  # Prometheus itself adds these


def ask(path, **query):
    with urllib.request.urlopen(f"{PROMETHEUS}{path}?{urllib.parse.urlencode(query)}", timeout=10) as answer:
        return json.load(answer)["data"]


def selectors(node):
    """Every metric with its label conditions in a parsed expression."""
    if isinstance(node, dict):
        if node.get("type") in ("vectorSelector", "matrixSelector"):
            yield node["name"], [m for m in node["matchers"] if m["name"] != "__name__"]
        for value in node.values():
            yield from selectors(value)
    elif isinstance(node, list):
        for value in node:
            yield from selectors(value)


def groupings(node):
    if isinstance(node, dict):
        yield from node.get("grouping") or []
        for value in node.values():
            yield from groupings(value)
    elif isinstance(node, list):
        for value in node:
            yield from groupings(value)


def values(matcher):
    """The plain values in a condition: error|timeout is two. A pattern like 5.. has none to look for."""
    parts = matcher["value"].split("|")
    return [part for part in parts if re.fullmatch(r"[\w/.:{}-]+", part) and ".." not in part and part]


def check():
    problems = []
    tests = "\n".join(path.read_text() for path in APPS.glob("**/tests/**/*.cs") if "/obj/" not in str(path))
    text = (APPS / "alerts/rules.yaml").read_text()
    catalog = (APPS / "shared/src/Dishpatch.Shared/Faults/FaultCatalog.cs").read_text()
    secrets = [*re.findall(r'const string \w+ = "([a-z]+\.[a-z-]+)"', catalog), "dishpatch_faults", "FaultSwitch"]
    rules = [rule for group in ask("rules", type="alert")["groups"] for rule in group["rules"]]
    # Of the SLOs one window is enough: Sloth writes the same query for each. Its own metrics (slo:...) are made of these.
    slos = [rule for group in ask("rules", type="record")["groups"] for rule in group["rules"] if rule["name"] == "slo:sli_error:ratio_rate5m"]
    if len(slos) != (APPS / "catalog/slos.yaml").read_text().count("- name:"):
        problems.append(f"Prometheus has {len(slos)} SLOs, and catalog/slos.yaml has others")
    if len(secrets) < 10:
        problems.append("the names of the faults were not found in FaultCatalog.cs")
    if len(rules) != text.count("- alert:"):
        problems.append(f"Prometheus has {len(rules)} of {text.count('- alert:')} rules")

    for rule in [*rules, *slos]:
        if "annotations" not in rule:
            rule["name"] = rule["labels"]["sloth_id"]
        said = json.dumps([rule["name"], rule["query"], rule["labels"], rule.get("annotations")])
        problems += [f"{rule['name']}: gives the answer away with \"{word}\"" for word in secrets if word.lower() in said.lower()]
        if rule["health"] != "ok":
            problems.append(f"{rule['name']}: {rule['health']} {rule.get('lastError', '')}")
        tree = ask("parse_query", query=rule["query"])
        known = set(OURS)
        for metric, matchers in selectors(tree):
            series = ask("series", **{"match[]": f'{{__name__="{metric}", job=~"dishpatch-.+"}}'})
            if not series:
                problems.append(f"{rule['name']}: there is no metric {metric}")
                continue
            labels = {label for one in series for label in one}
            known |= labels
            problems += [f"{rule['name']}: {metric} has no label {m['name']}" for m in matchers if m["name"] not in labels]
            base = re.sub(r"_(bucket|count|sum)$", "", metric)
            if metric != "up" and base not in tests:
                problems.append(f"{rule['name']}: no test names {base}")
            for matcher in matchers:
                if matcher["name"] == "le":
                    if not any(one["le"] == matcher["value"] for one in series):
                        problems.append(f"{rule['name']}: {metric} has no bucket {matcher['value']}")
                    continue
                problems += [f'{rule["name"]}: no test names {matcher["name"]}="{value}"' for value in values(matcher)
                             if matcher["name"] not in OURS and value not in tests]
        problems += [f"{rule['name']}: nothing has the label {label}" for label in set(groupings(tree)) - known - {"le"}]

    return problems, len(rules) + len(slos)


def main():
    # A Prometheus that has just started knows nothing yet.
    for _ in range(12):
        try:
            problems, count = check()
        except OSError as error:
            problems, count = [f"Prometheus does not answer: {error}"], 0
        if not problems:
            print(f"PASS  {count} rules for alerts and SLOs: every metric and label exists, and none gives the answer away")
            return 0
        time.sleep(5)
    print("\n".join(problems))
    return 1


if __name__ == "__main__":
    sys.exit(main())
