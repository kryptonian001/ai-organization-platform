#!/usr/bin/env python3
"""Compare previously passing xUnit CTRF test cases with the current run."""

import argparse
from collections import Counter
import json
from pathlib import Path
import sys


def load_results(path: Path) -> Counter:
    with path.open(encoding="utf-8") as file:
        report = json.load(file)
    tests = report["results"]["tests"]
    if report["reportFormat"] != "CTRF" or not isinstance(tests, list) or not tests:
        raise ValueError(f"{path}: expected a nonempty CTRF test report")
    counts = Counter()
    for test in tests:
        name, status = test["name"], test["status"]
        if not isinstance(name, str) or not name or status not in {
            "passed", "failed", "skipped", "pending", "other"
        }:
            raise ValueError(f"{path}: invalid test name or status")
        counts[(name, status)] += 1
    return counts


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("current", type=Path)
    args = parser.parse_args()

    try:
        baseline = load_results(args.baseline)
        current = load_results(args.current)
        baseline_passed = Counter({name: count for (name, status), count in baseline.items() if status == "passed"})
        current_passed = Counter({name: count for (name, status), count in current.items() if status == "passed"})
        if not baseline_passed:
            raise ValueError("Baseline has no passing tests to compare")
        regressions = baseline_passed - current_passed
        print(f"Baseline: {sum(baseline.values())} tests, {sum(baseline_passed.values())} passed")
        print(f"Current: {sum(current.values())} tests, {sum(current_passed.values())} passed")
        if regressions:
            print("Previously passing tests missing or no longer passing:")
            for name, count in sorted(regressions.items()):
                print(f"  {name} (missing passing instances: {count})")
            return 1
        print("No previously passing tests regressed or disappeared.")
        return 0
    except (OSError, ValueError, KeyError, TypeError) as error:
        print(f"Cannot compare test reports: {error}", file=sys.stderr)
        return 2


if __name__ == "__main__":
    sys.exit(main())
