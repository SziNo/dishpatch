#!/usr/bin/env python3
"""Makes the small sample of the repository out of one exported incident: dataset/sample.py dataset/out/seed-1/dev/incident-04

The same files in the same format, with a few metrics, the traces and the log lines of failures, and nothing else.
"""

import pathlib
import shutil
import sys

HERE = pathlib.Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
import export  # noqa: E402

METRICS = {"up", "dishpatch_build_info", "dishpatch_queue_paused", "dishpatch_queue_messages", "db_client_connection_count", "dotnet_process_memory_working_set_bytes"}
LINES, TRACES = 60, 5  # of each kind


def main():
    source, target = pathlib.Path(sys.argv[1]), HERE / "sample"
    shutil.rmtree(target, ignore_errors=True)
    shutil.copytree(source, target / source.name)
    folder = target / source.name
    export.write_lines(folder / "metrics.jsonl.gz", [one for one in export.read_lines(folder / "metrics.jsonl.gz") if one["name"] in METRICS])
    lines = export.read_lines(folder / "logs.jsonl.gz")
    kept = {level: [line for line in lines if line.get("level") == level][:LINES] for level in ("info", "warn", "error")}
    export.write_lines(folder / "logs.jsonl.gz", sorted(sum(kept.values(), []), key=lambda line: line["timestamp"]))
    traces = export.read_lines(folder / "traces.jsonl.gz")
    export.write_lines(folder / "traces.jsonl.gz", [one for why in ("failed", "slow", "sample") for one in [t for t in traces if t["why"] == why][:TRACES]])
    if problems := export.check(folder):
        sys.exit("\n".join(problems))
    print(f"{folder}: {sum(file.stat().st_size for file in folder.rglob('*') if file.is_file()) / 1000:.0f} kB")


if __name__ == "__main__":
    main()
