#!/usr/bin/env python3
"""Checks that nothing under apps/ refers to a path outside apps/.

The platform repository takes over apps/ alone (git archive), so a file there that reaches out of
it with "../" would break there. For each file git tracks under apps/, every run of "../" is
resolved from the file's own folder; if it climbs above apps/, the check fails and names it.

A path written relative to another folder (a script's working folder, a Dockerfile's context) is
judged from the file's folder too: here those folders are always at the file's depth or deeper,
so the check errs on the safe side.

    python3 .github/scripts/check-apps-self-contained.py
"""
import re
import subprocess
import sys
from pathlib import PurePosixPath

UP = re.compile(r"(?:\.\./)+|(?:\.\.\\)+")


def escapes(path: str, text: str) -> list[str]:
    """The "../" runs in text that climb above apps/ from the folder of path (apps/...)."""
    depth = len(PurePosixPath(path).parent.parts) - 1  # folders below apps/
    found = []
    for match in UP.finditer(text):
        ups = match.group(0).count("..")
        if ups > depth:
            line = text.count("\n", 0, match.start()) + 1
            found.append(f"{path}:{line}: {ups} x '../' from depth {depth}")
    return found


def main() -> int:
    names = subprocess.run(
        ["git", "ls-files", "-z", "apps"], check=True, capture_output=True
    ).stdout.split(b"\0")
    problems = []
    for name in filter(None, (n.decode() for n in names)):
        try:
            with open(name, encoding="utf-8") as handle:
                problems += escapes(name, handle.read())
        except UnicodeDecodeError:
            continue  # binary files (the favicon)
    for problem in problems:
        print(problem)
    print(f"apps/ self-contained: {len(problems)} reference(s) outside apps/")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
