"""Check paired GP-184 measurements. Pass completed --la-routing-sections logs."""
from collections import defaultdict
from pathlib import Path
from statistics import median
import re
import sys

from supply_profile import read


def report(files):
    results = defaultdict(list)
    identities = {}
    for path in files:
        text = read(path)
        name = re.search(r"^Nodes \d+, links (\d+),", text, re.M)[1]
        aggregate = re.search(r"^GP-184 ([0-9A-F]{64}) aggregate ([\d.]+)", text, re.M)
        passes = re.findall(r"^GP-182 pass (\d+) ([0-9A-F]{64})", text, re.M)
        rows = [line.split() for line in text.splitlines() if line.startswith("GP-184 pair ")]
        if not rows or len(rows) != len(passes) or len(rows) % 2 or not aggregate:
            raise ValueError(f"Missing comparison in {path}")
        if "Incomplete turn at " in text or "Cumulative managed allocation" not in text:
            raise ValueError(f"Interrupted measurement in {path}")
        print(path.name, "aggregation", aggregate[2])
        for i, (row, (index, digest)) in enumerate(zip(rows, passes)):
            trial = row[4] == "True"
            if (int(index) != i or int(row[2]) != i // 2 or trial != (i % 4 in (1, 2))
                    or row[6] != "False"):
                raise ValueError(f"Unexpected order or fallback in {path} pass {i}")
            signature = aggregate[1], digest
            if identities.setdefault((name, trial), signature) != signature:
                raise ValueError(f"Different network, grants or prices in {path} pass {i}")
            profile, total, audit, gross = map(float, row[8:15:2])
            if abs(total-profile-float(aggregate[2])) > 2e-6 or abs(gross-audit-profile) > 2e-6:
                raise ValueError(f"Timing mismatch in {path} pass {i}")
            if i % 2:
                pair = [tuple(map(float, r[8:15:2])) for r in rows[i-1:i+1]]
                results[name].append(pair if trial else pair[::-1])

    for links, pairs in results.items():
        detailed, joined = zip(*pairs)
        left, right = ([median(column) for column in zip(*side)] for side in (detailed, joined))
        print(links, "links,", len(pairs), "pairs. Median profile, complete, audit, gross profile")
        for label, values in (("Detailed", left), ("Sections", right)):
            print(label, *(round(x, 6) for x in values))
        print("Median complete times saved %.2f%%, median paired saving %.2f%%" % (
            100*(1-right[1]/left[1]), 100*median(1-b[1]/a[1] for a, b in pairs)))


if __name__ == "__main__":
    if len(sys.argv) < 2:
        raise SystemExit("Pass at least one completed section pricing log.")
    report([Path(p) for p in sys.argv[1:]])
