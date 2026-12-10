#!/usr/bin/env python3
"""Per-step latency for the capacity profile, from k6's CSV output.

k6's end-of-test summary aggregates the whole run, which hides where latency starts to climb. This groups requests
by load step (each step: 15 s ramp + 45 s hold; only the hold is measured) and by endpoint.

    python3 perf/analyze.py perf/results/capacity-<stamp>.csv.gz
"""
import csv
import gzip
import sys
from collections import defaultdict

STEP_SECONDS = 60
RAMP_SECONDS = 15


def percentile(sorted_values, p):
    if not sorted_values:
        return float("nan")
    index = min(len(sorted_values) - 1, max(0, round(p / 100 * len(sorted_values)) - 1))
    return sorted_values[index]


def main(path):
    durations = defaultdict(list)  # (step, endpoint) -> [ms]
    failures = defaultdict(int)
    start = None
    with gzip.open(path, "rt", newline="") as handle:
        for row in csv.DictReader(handle):
            if row["metric_name"] != "http_req_duration" or row["name"] == "setup" or not row["name"]:
                continue
            timestamp = int(row["timestamp"])
            start = timestamp if start is None else min(start, timestamp)
            durations[(timestamp, row["name"])].append(float(row["metric_value"]))
            if row.get("expected_response") == "false":
                failures[(timestamp, row["name"])] += 1

    by_step = defaultdict(list)
    failed = defaultdict(int)
    for (timestamp, name), values in durations.items():
        elapsed = timestamp - start
        step, offset = divmod(elapsed, STEP_SECONDS)
        if offset < RAMP_SECONDS:
            continue
        by_step[(step, name)].extend(values)
        failed[(step, name)] += failures[(timestamp, name)]

    hold = STEP_SECONDS - RAMP_SECONDS
    print(f"{'step':>4}  {'endpoint':<30} {'req/s':>7} {'p50 ms':>8} {'p95 ms':>8} {'p99 ms':>8} {'failed':>7}")
    for (step, name) in sorted(by_step):
        values = sorted(by_step[(step, name)])
        print(f"{step + 1:>4}  {name:<30} {len(values) / hold:>7.0f} {percentile(values, 50):>8.1f} "
              f"{percentile(values, 95):>8.1f} {percentile(values, 99):>8.1f} {failed[(step, name)]:>7}")


if __name__ == "__main__":
    main(sys.argv[1])
