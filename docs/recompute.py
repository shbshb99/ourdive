"""Recompute every latency and success number in the report from the raw CSV files.

Usage: python docs/recompute.py [raw_dir]
Reads raw_ours.csv and raw_ps.csv (columns: method,target,op,i,ms,ok,locked,note).
Prints one Markdown table. Standard library only.
"""
import csv
import statistics
import sys
from collections import defaultdict
from math import ceil
from pathlib import Path

data = Path(sys.argv[1]) if len(sys.argv) > 1 else Path(__file__).resolve().parent.parent / "bench"

groups = defaultdict(list)
for name in ("raw_ours.csv", "raw_ps.csv"):
    with open(data / name, encoding="utf-8-sig", newline="") as f:
        for row in csv.DictReader(f):
            groups[(row["target"], row["op"], row["method"])].append(row)


def nearest_rank(sorted_values, p):
    return sorted_values[ceil(p * len(sorted_values)) - 1]


print("| target | op | method | n | ok | median ms | p25 ms | p75 ms | p95 ms | min ms | max ms | locked |")
print("|---|---|---|---|---|---|---|---|---|---|---|---|")
for key in sorted(groups):
    rows = groups[key]
    ms = sorted(float(r["ms"]) for r in rows)
    ok = sum(r["ok"] == "True" for r in rows)
    locked = "/".join(sorted({r["locked"] for r in rows}))
    print(
        f"| {key[0]} | {key[1]} | {key[2]} | {len(ms)} | {ok} | {statistics.median(ms):.0f} "
        f"| {nearest_rank(ms, 0.25):.0f} | {nearest_rank(ms, 0.75):.0f} | {nearest_rank(ms, 0.95):.0f} "
        f"| {ms[0]:.0f} | {ms[-1]:.0f} | {locked} |"
    )

total = sum(len(v) for v in groups.values())
print(f"\nrows: {total}, groups: {len(groups)}")
print("median = mean of the two middle values (n=50); p25/p75/p95 = nearest rank.")
