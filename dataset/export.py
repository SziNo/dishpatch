"""Reads one time window out of Prometheus, Loki and Tempo, and writes it as files. README.md describes the files.

Whatever would tell that the incident was made goes to hidden/, and check() looks for what is left of it.
"""

import base64
import concurrent.futures
import datetime
import gzip
import hashlib
import json
import pathlib
import re
import subprocess
import urllib.error
import urllib.parse
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parent.parent
PROMETHEUS = "http://127.0.0.1:9090/api/v1"
LOKI = "http://127.0.0.1:3000/api/datasources/proxy/uid/loki/loki/api/v1"
TEMPO = "http://127.0.0.1:3200/api"
STEP = 5  # seconds, as often as Prometheus reads the services
HIDDEN_METRIC = "dishpatch_faults_active"
HIDDEN_LOGGER = "Dishpatch.Shared.Faults"
CHANGE_LOGGER = "Dishpatch.Shared.ChangeEvent"
TRACES = {"{status=error}": 40, "{duration>1s}": 40, "{}": 60}  # for each half minute


def iso(seconds):
    return datetime.datetime.fromtimestamp(seconds, datetime.UTC).isoformat(timespec="milliseconds").replace("+00:00", "Z")


def get(address, **query):
    with urllib.request.urlopen(f"{address}?{urllib.parse.urlencode(query)}", timeout=60) as answer:
        return json.load(answer)


def sha256(text):
    return hashlib.sha256(text.encode()).hexdigest()


def write_lines(path, rows):
    # Without a time and a name in the header, the same rows give the same file.
    with open(path, "wb") as raw, gzip.GzipFile("", "wb", fileobj=raw, mtime=0) as file:
        for row in rows:
            file.write((json.dumps(row, separators=(",", ":"), ensure_ascii=False) + "\n").encode())


def read_lines(path):
    with gzip.open(path, "rt") as file:
        return [json.loads(line) for line in file]


def write_json(path, value):
    path.write_text(json.dumps(value, indent=2, ensure_ascii=False) + "\n")


def metrics(start, end):
    """Every series of the services: {name, labels, values: [[time, value], ...]}."""
    series = 'match[]={job=~"dishpatch-.%2B"}'
    with urllib.request.urlopen(f"{PROMETHEUS}/label/__name__/values?{series}&start={start}&end={end}", timeout=30) as answer:
        names = json.load(answer)["data"]
    for name in names:
        if name.startswith("ALERTS"):
            continue
        for one in get(f"{PROMETHEUS}/query_range", query=f'{name}{{job=~"dishpatch-.+"}}', start=start, end=end, step=STEP)["data"]["result"]:
            labels = one["metric"]
            yield {"name": labels.pop("__name__", name), "labels": labels,
                   "values": [[int(time), float(value) if value not in ("NaN", "+Inf", "-Inf") else None] for time, value in one["values"]]}


def alerts(start, end):
    """One entry for each time an alert fired, with its labels. "resolvedAt" is null while it still fires."""
    found = []
    for one in get(f"{PROMETHEUS}/query_range", query='ALERTS{alertstate="firing"}', start=start, end=end, step=STEP)["data"]["result"]:
        labels = {key: value for key, value in one["metric"].items() if key not in ("__name__", "alertstate", "alertname")}
        service, times = labels.pop("service", None), [int(time) for time, _ in one["values"]]
        # A gap: it was resolved, and fired again.
        starts = [time for before, time in zip([0, *times], times) if time - before > 2 * STEP]
        for first, following in zip(starts, [*starts[1:], None]):
            last = max(time for time in times if following is None or time < following)
            found.append({"alert": one["metric"]["alertname"], "service": service, "labels": labels,
                          "firedAt": iso(first), "resolvedAt": None if last > end - 2 * STEP else iso(last + STEP),
                          "runbook": f"docs/runbooks/{one['metric']['alertname']}.md"})
    found.sort(key=lambda alert: (alert["firedAt"], alert["alert"], json.dumps(alert["labels"], sort_keys=True)))
    return [{"id": f"alert-{number:02}", **alert} for number, alert in enumerate(found, 1)]


def logs(start, end):
    """Every line of the services, in order: {timestamp, service, ...the fields that the service wrote}."""
    limit, begin, seen = 1000, int(start * 1e9), set()
    while True:
        try:
            streams = get(f"{LOKI}/query_range", query='{service_name=~"dishpatch-.+"}', start=begin, end=int(end * 1e9),
                          limit=limit, direction="forward")["data"]["result"]
        except urllib.error.HTTPError as error:
            # Loki sends itself 4 MB at most, and lines with a stack trace are long.
            if error.code != 500 or limit < 50:
                raise
            limit //= 2
            continue
        rows = sorted((int(value[0]), value[1], stream["stream"].get("container_name", "")) for stream in streams for value in stream["values"])
        fresh = [row for row in rows if row not in seen]
        for nanoseconds, line, container in fresh:
            try:
                yield {**json.loads(line), "container": container.strip("/")}
            except ValueError:
                yield {"timestamp": iso(nanoseconds / 1e9), "message": line, "container": container.strip("/")}
        if len(rows) < limit or not fresh:
            return
        begin, seen = rows[-1][0], set(rows)  # the last moment again: more lines can have it


def text_of(value):
    kind, content = next(iter(value.items()), (None, None))
    if kind == "intValue":
        return int(content)
    return [text_of(one) for one in content.get("values", [])] if kind == "arrayValue" else content


def spans(trace_id):
    for batch in get(f"{TEMPO}/traces/{trace_id}")["batches"]:
        service = next((text_of(a["value"]) for a in batch["resource"]["attributes"] if a["key"] == "service.name"), None)
        for scope in batch.get("scopeSpans", []):
            for span in scope["spans"]:
                start, end = int(span["startTimeUnixNano"]), int(span["endTimeUnixNano"])
                row = {"spanId": base64.b64decode(span["spanId"]).hex(), "parentId": base64.b64decode(span.get("parentSpanId", "")).hex() or None,
                       "service": service, "name": span["name"], "kind": span.get("kind", "").removeprefix("SPAN_KIND_").lower(),
                       "start": iso(start / 1e9), "durationMs": round((end - start) / 1e6, 3),
                       "error": span.get("status", {}).get("code") == "STATUS_CODE_ERROR",
                       "attributes": {a["key"]: text_of(a["value"]) for a in span.get("attributes", [])}}
                if events := span.get("events"):
                    row["events"] = [{"name": event["name"], **{a["key"]: text_of(a["value"]) for a in event.get("attributes", [])}} for event in events]
                yield row


def traces(start, end):
    """A sample: failed ones, slow ones, and others, from each half minute. {traceId, why, spans}"""
    chosen = {}
    for begin in range(int(start), int(end), 30):
        for query, limit in TRACES.items():
            for trace in get(f"{TEMPO}/search", q=query, start=begin, end=min(begin + 30, int(end)), limit=limit).get("traces", []):
                chosen.setdefault(trace["traceID"].zfill(32), {"{status=error}": "failed", "{duration>1s}": "slow"}.get(query, "sample"))
    with concurrent.futures.ThreadPoolExecutor(8) as pool:
        for (trace_id, why), found in zip(chosen.items(), pool.map(lambda trace_id: list(spans(trace_id)), chosen), strict=True):
            yield {"traceId": trace_id, "why": why, "spans": sorted(found, key=lambda span: span["start"])}


def signs():
    """Words that must not be in the visible part: they tell that somebody made this, or what."""
    catalog = (ROOT / "apps/shared/src/Dishpatch.Shared/Faults/FaultCatalog.cs").read_text()
    names = re.findall(r'const string \w+ = "([a-z]+\.[a-z-]+)"', catalog)
    scenarios = json.loads((ROOT / "dataset/scenarios.json").read_text())
    assert len(names) > 10, "the names of the faults were not found"
    words = [*map(re.escape, names), *map(re.escape, scenarios), "pg_sleep", "scenario", "seed", "holdout"]
    return re.compile(r"\bfaults?\b|faults_|\.Faults\b|Fault[SCF]|SlowQuery|" + "|".join(rf"(?<![\w.-]){word}(?![\w-])" for word in words), re.IGNORECASE)


def check(folder, extra=()):
    """What still gives the answer away in the visible part, as texts. Empty is good."""
    pattern, problems = signs(), []
    for path in sorted(folder.iterdir()):
        if not path.is_file():
            continue
        text = gzip.open(path, "rt").read() if path.suffix == ".gz" else path.read_text()
        hits = {match.group(0): text[max(0, match.start() - 60):match.end() + 40].replace("\n", " ") for match in pattern.finditer(text)}
        hits |= {word: word for word in extra if word in text}
        problems += [f"{path.name}: \"{word}\" in ...{around}..." for word, around in hits.items()]
    return problems


def export(folder, start, end, deploys):
    """Writes the visible part, and hidden/ with what the services themselves said about the faults."""
    hidden = folder / "hidden"
    hidden.mkdir(parents=True)

    series = list(metrics(start, end))
    write_lines(folder / "metrics.jsonl.gz", (one for one in series if one["name"] != HIDDEN_METRIC))
    write_lines(hidden / "metrics.jsonl.gz", (one for one in series if one["name"] == HIDDEN_METRIC))

    lines = list(logs(start, end))
    secret = [line for line in lines if str(line.get("logger", "")).startswith(HIDDEN_LOGGER)]
    visible = [line for line in lines if not str(line.get("logger", "")).startswith(HIDDEN_LOGGER)]
    write_lines(folder / "logs.jsonl.gz", visible)
    write_lines(hidden / "logs.jsonl.gz", secret)

    write_lines(folder / "traces.jsonl.gz", traces(start, end))

    # What ran when the window began, then each start and each deploy.
    changes = [{"time": iso(start), "kind": "running", "service": one["labels"]["job"],
                **{key: one["labels"].get(key) for key in ("version", "commit", "configuration")}}
               for one in series if one["name"] == "dishpatch_build_info" and one["values"][0][0] <= start + 2 * STEP]
    changes += [{"time": line["timestamp"], "kind": "start", "service": line["service"], "container": line["container"],
                 **{key: line.get(key) for key in ("version", "commit", "configuration")}}
                for line in visible if line.get("logger") == CHANGE_LOGGER]
    write_json(folder / "changes.json", sorted([*changes, *deploys], key=lambda change: change["time"]))

    fired = alerts(start, end)
    write_json(folder / "alerts.json", fired)
    return fired


def value_of(container, name):
    """One setting of a running container, by its name."""
    settings = json.loads(subprocess.run(["docker", "inspect", "--format", "{{json .Config.Env}}", container],
                                         check=True, capture_output=True, text=True).stdout)
    return next((one.split("=", 1)[1] for one in settings if one.startswith(f"{name}=")), None)
