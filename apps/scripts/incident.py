#!/usr/bin/env python3
"""Runs one incident on the local stack under load, and prints what the metrics said.

Usage: scripts/incident.py STEP [STEP ...] [--dish ID] [--old-orders N] [--seconds BEFORE DURING AFTER] [--alerts]

With --alerts, Prometheus runs too, with alerts/rules.yaml, and every alert that fired is listed. The rules look at the
last two minutes and wait for one more, so the times are longer then.

A step is one of
  payment.latency                         a fault with its default settings
  payment.latency:'{"delayMs": 3000}'     a fault with settings
  deploy:DISHPATCH_DB_HOST=postgers       a second API with this setting, as in a rolling update
  release:0.2.0                           the API of another release instead of the running one (scripts/build-release.sh)
  report:16                               the accounting's sales report starts now, with so many readers (--old-orders gives it work)
  wait:20                                 seconds before the next step
The steps run one after the other when the time DURING begins; at its end all of them are taken back.

--old-orders gives the shop a past (old-orders.sql) before the load begins; some releases are only slow with one.

The stack stays up for the next one: docker compose --file compose.yaml down --volumes
"""

import argparse
import json
import os
import pathlib
import re
import subprocess
import tempfile
import time
import urllib.parse
import urllib.request

APPS = pathlib.Path(__file__).resolve().parent.parent
PORTS = {"api": 8081, "payment": 8082, "kitchen": 8083, "dispatch": 8084}
NEW_VERSION = "dishpatch-new-version"
REPORT = "dishpatch-sales-report"
TIME = ("script", "time", frozenset())
EVERY = 5  # seconds between two looks
LINE = re.compile(r"^(\w+)(?:\{(.*?)\})? (\S+)")
LABEL = re.compile(r'(\w+)="([^"]*)"')


def scrape():
    """Every sample of every service: (service, name, labels) -> value."""
    samples = {TIME: time.monotonic()}
    for service, port in PORTS.items():
        with urllib.request.urlopen(f"http://127.0.0.1:{port}/metrics", timeout=5) as answer:
            for line in answer.read().decode().splitlines():
                if match := LINE.match(line):
                    name, labels, value = match.groups()
                    samples[service, name, frozenset(LABEL.findall(labels or ""))] = float(value)
    return samples


class Window:
    """What happened between the first and the last look."""

    def __init__(self, looks):
        self.looks = looks
        self.seconds = looks[-1][TIME] - looks[0][TIME]

    @staticmethod
    def pick(look, service, name, labels):
        wanted = set(labels.items())
        return {key[2]: value for key, value in look.items() if key[:2] == (service, name) and wanted <= key[2]}

    def grew(self, service, name, **labels):
        first, last = (sum(self.pick(look, service, name, labels).values()) for look in (self.looks[0], self.looks[-1]))
        return last - first

    def top(self, service, name, **labels):
        return max(sum(self.pick(look, service, name, labels).values()) for look in self.looks)

    def p95(self, service, name, **labels):
        """The upper end of the bucket that holds the 95th percentile, as a text."""
        buckets = {}
        for look, sign in ((self.looks[0], -1), (self.looks[-1], 1)):
            for found, value in self.pick(look, service, f"{name}_bucket", labels).items():
                end = float(dict(found)["le"])
                buckets[end] = buckets.get(end, 0) + sign * value
        total = buckets.get(float("inf"), 0)
        if total == 0:
            return "-"
        end = min(end for end, count in buckets.items() if count >= 0.95 * total)
        return f"> {max(e for e in buckets if e != end):g} s" if end == float("inf") else f"<= {end:g} s"

    def rows(self):
        http = "http_server_request_duration_seconds"
        yield "requests to the API, per second", f"{self.grew('api', f'{http}_count') / self.seconds:.1f}"
        statuses = {value for look in self.looks for key in look if key[1] == f"{http}_count" and key[0] == "api"
                    for label, value in key[2] if label == "http_response_status_code" and value >= "402"}
        yield "failed requests", ", ".join(
            f"{status}: {count:.0f}" for status in sorted(statuses)
            if (count := self.grew("api", f"{http}_count", http_response_status_code=status))) or "0"
        for method, route in (("GET", "/api/restaurants/"), ("GET", "/api/restaurants/{id:guid}/menu"), ("POST", "/api/orders/")):
            yield f"p95 of `{method} {route}`", self.p95("api", http, http_route=route, http_request_method=method)
        results = {value for look in self.looks for key in look if key[1] == "dishpatch_payment_attempts_total"
                   for label, value in key[2] if label == "result"}
        yield "payment calls", ", ".join(
            f"{result}: {count:.0f}" for result in sorted(results)
            if (count := self.grew("api", "dishpatch_payment_attempts_total", result=result))) or "0"
        yield "`dishpatch_payment_circuit`, highest", f"{self.top('api', 'dishpatch_payment_circuit'):.0f}"
        yield "database connections in use, highest", (
            f"{self.top('api', 'db_client_connection_count', db_client_connection_state='used'):.0f}"
            f" of {self.top('api', 'db_client_connection_max'):.0f}")
        for queue in ("kitchen", "dispatch", "status"):
            waiting = self.top("api", "dishpatch_queue_messages", queue=queue)
            dead = self.top("api", "dishpatch_queue_messages", queue=f"{queue}-dlq")
            yield f"messages in `{queue}` / its dead letters, highest", f"{waiting:.0f} / {dead:.0f}"
        yield "oldest message in `kitchen`, highest", f"{self.top('kitchen', 'dishpatch_queue_oldest_age_seconds', queue='kitchen'):.0f} s"
        yield "p95 of a status message's wait in the queue", self.p95("api", "dishpatch_message_wait_seconds", queue="status")
        for status in ("paid", "preparing", "delivered"):
            yield f"orders that became `{status}`", f"{self.grew('api', 'dishpatch_order_status_changes_total', status=status):.0f}"
        yield "p95 from placed to `preparing`", self.p95("api", "dishpatch_order_time_to_status_seconds", status="preparing")
        yield "menus from the cache", f"{self.grew('api', 'dishpatch_cache_operations_total', operation='get', result='hit'):.0f}"
        cpu = self.grew("api", "dotnet_process_cpu_time_seconds_total") / self.seconds
        yield "the API's CPU, in processors", f"{cpu:.2f}"
        yield "the API's memory, highest", f"{self.top('api', 'dotnet_process_memory_working_set_bytes') / 1_000_000:.0f} MB"


def watch(seconds, *looks):
    looks = [*looks, scrape()]
    for _ in range(seconds // EVERY):
        time.sleep(EVERY)
        looks.append(scrape())
    return Window(looks)


def fired(start, end, change):
    """The alerts that fired: one row for each alert and service, with the routes or queues, and the seconds since the change."""
    query = urllib.parse.urlencode({"query": 'ALERTS{alertstate="firing"}', "start": start, "end": end, "step": EVERY})
    with urllib.request.urlopen(f"http://127.0.0.1:9090/api/v1/query_range?{query}", timeout=10) as answer:
        series = json.load(answer)["data"]["result"]
    rows = {}
    for one in series:
        labels, times = one["metric"], [time for time, _ in one["values"]]
        where = labels.get("http_route") or labels.get("queue") or ""
        rows.setdefault((labels["alertname"], labels["service"]), []).append((times[0], times[-1], where))
    for (alert, service), found in sorted(rows.items(), key=lambda row: min(row[1])):
        last = max(until for _, until, _ in found)
        where = ", ".join(f"`{name}`" for _, _, name in sorted(found) if name)
        yield alert, service, len(found), where, f"{min(found)[0] - change:.0f} s", (
            "still firing" if last > end - 2 * EVERY else f"{last - change:.0f} s")


class Stack:
    """The local stack under load, with a folder for the fault file."""

    def __init__(self, observed, minutes, **load):
        """load: more settings of the load generator, "day_minutes" for DISHPATCH_LOAD_DAY_MINUTES."""
        # The same folder for each run: the stack keeps it.
        folder = pathlib.Path(tempfile.gettempdir(), "dishpatch-incident")
        folder.mkdir(exist_ok=True)
        folder.chmod(0o755)
        self.file = folder / "faults.json"
        self.file.write_text("{}")
        self.compose = ["docker", "compose", "--env-file", APPS / "loadgen/load.env", "--file", APPS / "compose.yaml"]
        if observed:
            self.compose += ["--file", APPS / "compose.observability.yaml"]
        self.env = os.environ | {
            "DISHPATCH_DB_CPUS": "2",
            "DISHPATCH_FAULTS_FOLDER": str(folder),
            "DISHPATCH_LOAD_MINUTES": f"{minutes:.2f}",
        } | {f"DISHPATCH_LOAD_{name.upper()}": str(value) for name, value in load.items()}

    def run(self, *command, **options):
        return subprocess.run([*self.compose, *command], env=self.env, check=True, capture_output=True, **options)

    def up(self):
        self.run("up", "--detach", "--no-build", "--wait")
        self.wait_for("http://127.0.0.1:8180/realms/dishpatch", "http://127.0.0.1:8081/readyz")

    @staticmethod
    def wait_for(*addresses):
        for address in addresses:
            subprocess.run(["curl", "-fsS", "--retry", "60", "--retry-delay", "1", "--retry-all-errors", "-o", os.devnull, address],
                           check=True, capture_output=True)

    def old_orders(self, count):
        with open(APPS / "scripts/old-orders.sql", "rb") as sql:
            self.run("exec", "--no-TTY", "postgres", "psql", "--quiet", "--username", "postgres", "--dbname", "dishpatch",
                     "--set", f"orders={count}", stdin=sql)

    def release(self, tag):
        """Another image for the API. There is one copy here, so nobody answers for some seconds; on the platform the old one stays until the new is ready."""
        self.env["DISHPATCH_API_TAG"] = tag
        self.run("up", "--detach", "--no-build", "--no-deps", "api")
        self.wait_for("http://127.0.0.1:8081/readyz")

    def down(self):
        self.run("--profile", "load", "down", "--volumes", "--timeout", "5")

    def steps(self, steps):
        """Does them, and returns the moment and the text of each one."""
        faults, done = {}, []
        for step in steps:
            what, _, how = step.partition(":")
            if what == "wait":
                time.sleep(int(how))
                continue
            begin = time.time()
            if what == "release":
                self.release(how)
            elif what == "report":
                self.run("run", "--detach", "--no-deps", "--name", REPORT, "--env", f"DISHPATCH_REPORT_READERS={how}",
                         "--env", "DISHPATCH_REPORT_DAYS=180", "sales-report")
            elif what == "deploy":
                self.run("run", "--detach", "--no-deps", "--name", NEW_VERSION, "--env", how, "api")
            else:
                faults[what] = {"enabled": True, **json.loads(how or "{}")}
                self.file.write_text(json.dumps(faults))
            done.append((begin if what == "release" else time.time(), step))
        return done

    def take_back(self):
        self.file.write_text("{}")
        # Stopped and not killed: its last line goes to the log. The answer is empty when it had ended by itself, or never ran.
        running = subprocess.run(["docker", "ps", "--quiet", "--filter", f"name=^{REPORT}$"], check=True, capture_output=True, text=True).stdout.strip()
        self.report_ran_on = bool(running) or getattr(self, "report_ran_on", False)
        if running:
            subprocess.run(["docker", "stop", "--timeout", "10", REPORT], check=True, capture_output=True)
        subprocess.run(["docker", "rm", "--force", REPORT], check=False, capture_output=True)
        subprocess.run(["docker", "rm", "--force", NEW_VERSION], check=False, capture_output=True)
        if self.env.get("DISHPATCH_API_TAG", "local") != "local":
            self.release("local")


def play(stack, steps, seconds):
    """One incident on a stack that is up: the windows, the moments, and what the load generator said."""
    load = subprocess.Popen([*stack.compose, "run", "--rm", "loadgen"], env=stack.env,
                            stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
    try:
        time.sleep(15)  # the sign-ins and the first connections
        begin = time.time()
        before = watch(seconds[0])
        change = time.time()
        done = stack.steps(steps)
        released = any(step.startswith("release:") for step in steps)  # a new process counts from 0 again
        during = watch(max(int(change + seconds[1] - time.time()), EVERY), *([] if released else before.looks[-1:]))
        back = time.time()
        stack.take_back()
        after = watch(seconds[2])
        end = time.time()
        report = load.communicate(timeout=90)[0]
    finally:
        stack.take_back()
        load.terminate()
    return {"windows": (before, during, after), "begin": begin, "change": change, "steps": done, "back": back, "end": end, "report": report}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("steps", nargs="+")
    parser.add_argument("--dish", default="", help="one order in five is for this dish")
    parser.add_argument("--old-orders", type=int, default=0, help="so many delivered orders from the last two months")
    parser.add_argument("--seconds", nargs=3, type=int, help="30 60 45, or 90 210 90 with --alerts")
    parser.add_argument("--alerts", action="store_true")
    parser.add_argument("--profile", default="steady")
    args = parser.parse_args()
    seconds = args.seconds or ([90, 210, 90] if args.alerts else [30, 60, 45])

    stack = Stack(args.alerts, (sum(seconds) + 25) / 60, profile=args.profile, favourite_dish=args.dish)
    stack.up()
    if args.old_orders:
        stack.old_orders(args.old_orders)
    run = play(stack, args.steps, seconds)
    alerts = list(fired(run["begin"], run["end"], run["change"])) if args.alerts else []

    print("| | before | during | after |\n| --- | --- | --- | --- |")
    for (what, first), (_, second), (_, third) in zip(*(window.rows() for window in run["windows"]), strict=True):
        print(f"| {what} | {first} | {second} | {third} |")
    if args.alerts:
        print(f"\nAlerts: {sum(count for _, _, count, *_ in alerts)}, from {len({service for _, service, *_ in alerts})} services\n")
        print("| alert | service | how many | where | first | last |\n| --- | --- | --- | --- | --- | --- |")
        for row in alerts:
            print("| " + " | ".join(map(str, row)) + " |")
    print("\nThe customers' side:")
    print("\n".join(line for line in run["report"].splitlines() if re.search(r"orders_|live_|✗|checks_failed|http_req_duration|dropped|reason", line)))


if __name__ == "__main__":
    main()
