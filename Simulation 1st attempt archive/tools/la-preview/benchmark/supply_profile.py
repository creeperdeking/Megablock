"""Verify GP-183 replay equivalence at each threshold and summarise timings."""
from pathlib import Path
import re
from statistics import median
import sys


def read(path):
    data = path.read_bytes()
    return data.decode("utf-16" if data.startswith(b"\xff\xfe") else "utf-8-sig").replace("\r", "")


def summarise(files):
    hashes, timings = {}, {}
    for path in files:
        log = read(path)
        match = re.search(r"GP-183 [^ ]*gp183-(\w+) supply switch (\d+)( local reset True)?", log)
        if not match:
            raise ValueError(f"{path} lacks a GP-183 run")
        city, limit, local = match.groups()
        runs = re.findall(r"^GP-182 pass (\d+) ([0-9A-F]{64})", log, re.M)
        paths = re.findall(r"^GP-183 paths (\d+) handoffs (\d+) searches (\d+) visited (\d+) seconds ([\d.]+)", log, re.M)
        if not paths or any([int(p[0]) for p in rows] != list(range(len(runs))) for rows in (runs, paths)):
            raise ValueError(f"{path} lacks complete paths")
        if city == "la":
            seconds = re.search(r"^GP-183 profile ([\d.]+)", log, re.M)
            end = re.search(rf"^GP-180 supply-{limit} \d+ bytes SHA256 (\w+)", log, re.M)
            count = 1
        else:
            seconds = re.search(r"^Completed preview \d+ in ([\d.]+)s", log, re.M)
            end = re.search(r"^Outcome SHA256 (\w+)", log, re.M)
            count = int(re.search(r"Rounds (\d+), settled", log)[1])+1
        if not seconds or not end or len(runs) != count:
            raise ValueError(f"Incomplete measurement {path}")
        # All rounds, including the independent final price, must match across
        # resets and repeats at a given limit. Across limits differences are allowed.
        identity = runs, end[1], [p[:4] for p in paths]
        if hashes.setdefault((city, limit), identity) != identity:
            raise ValueError(f"Different grant, price, search or outcome at the same limit in {path}")
        supply = float(re.search(r"^\s*([\d.]+).*\bspillback supply$", log, re.M)[1])
        values = float(seconds[1]), supply, sum(float(p[4]) for p in paths)
        timings.setdefault((city, int(limit), "local" if local else "full"), []).append(values)

    for key, rows in sorted(timings.items()):
        elapsed, supply, paths = zip(*rows)
        print(*key, "seconds", *elapsed, "median", round(median(elapsed), 4),
              "supply", round(median(supply), 4), "paths", round(median(paths), 4))


if __name__ == "__main__":
    if len(sys.argv) < 2:
        raise SystemExit("Pass one or more completed --supply-at log files.")
    summarise([Path(p) for p in sys.argv[1:]])
