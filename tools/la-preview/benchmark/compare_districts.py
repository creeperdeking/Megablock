"""Audit GP-169 or GP-170 paired --labour-grid logs from the repository root."""
import hashlib
import json
from pathlib import Path
import re
import sys

import numpy as np


def read(log):
    raw = Path(log).read_bytes()
    text = raw.decode("utf-16" if raw.startswith(b"\xff\xfe") else "utf-8-sig")

    def find(pattern):
        match = re.search(pattern, text, re.M)
        if not match:
            raise ValueError(f"{log} missing {pattern}")
        return match[1]

    folder = Path(find(r"^Labour grid output (.+)$").strip())
    stages = {name.strip(): float(t) for t, name in re.findall(
        r"^ +[\d.]+ +([\d.]+) +[\d.]+ +[\d.]+ +\d+ +(.+)$", text, re.M)}
    counters = {name.strip(): int(count) for count, name in re.findall(
        r"^ +(\d+)  ([a-z].+)$", text, re.M)}
    hierarchy = "GP-169 hierarchical work" in text
    bids = "GP-170 district bids" in text or "Live district bids" in text
    if bids != ("district proposals" in stages):
        raise ValueError("District bids flag and profile disagree")
    if hierarchy != ("hierarchical factors" in counters):
        raise ValueError("Hierarchy flag and profile disagree")
    setup = stages.get("employment districts", 0) + stages["priced work access"]
    # hierarchical work weights is already included in priced work access.
    def checkpoint(name):
        match = re.search(r"^([\d.]+)s "+name+",", text, re.M)
        return float(match[1]) if match else None

    metrics = dict(setup_s=setup, labour_s=stages["labour market"],
                   setup_plus_labour_s=setup+stages["labour market"],
                   work_proposals_s=stages["work proposals"], shopping_s=stages["trade and shopping"],
                   clearing_s=checkpoint("employment cleared"), opening_s=checkpoint("opening market"),
                   peak_mb=float(find(r"peak process working set ([\d.]+) MB")),
                   allocated_mb=float(find(r"Cumulative managed allocation ([\d.]+) MB")))
    for name in ("district proposals", "district acceptance", "complete sampled bids",
                 "refill grants and reload", "route compilation"):
        if name in stages:
            metrics[name+"_s"] = stages[name]
    for name in ("pay accepted slot contracts", "completion candidates before pooling",
                 "candidates combined", "pooled wage weights", "completion auction bids",
                 "district pass slot bookings", "work offers", "indexed proposal candidates", "refill requests", "employment districts",
                 "hierarchical active pairs", "hierarchical factors", "hierarchical splits"):
        if name in counters:
            metrics[name] = counters[name]
    return folder, hierarchy or bids, metrics, find(r"^City (.+)$").strip()


def digest(path):
    with path.open("rb") as f:
        return hashlib.file_digest(f, "sha256").hexdigest()


def compare(base, trial):
    a, b = read(base), read(trial)
    if a[1] or not b[1] or a[3] != b[3]:
        raise ValueError("Expected matched baseline and prototype")
    for name in ("areas.json", "travel.bin"):
        if digest(a[0]/name) != digest(b[0]/name):
            raise ValueError(f"Different {name}")
    sites = json.loads((a[0]/"areas.json").read_text())
    n = len(sites)
    times = np.memmap(a[0]/"travel.bin", mode="r", dtype="<f8", shape=(n, 3, n))
    workers = np.array([s["workers"] for s in sites])
    jobs = np.array([s["jobs"] for s in sites])
    flows = []
    for folder, _, metrics, _ in (a, b):
        metrics.update(json.loads((folder/"opening.json").read_text()))
        records = np.memmap(folder/"flows.bin", mode="r", dtype=[("h","<i4"),("j","<i4"),("w","<f8")])
        flow = np.zeros((n, n))
        for start in range(0, len(records), 200000):
            rows = records[start:start+200000]
            h, j, w = rows["h"], rows["j"], rows["w"]
            if np.any(h<0) or np.any(j<0) or np.any(~np.isfinite(w)) or np.any(w<0):
                raise ValueError("Invalid assignment")
            np.add.at(flow, (h,j), w)
        assigned = flow.sum(axis=1)
        filled = flow.sum(axis=0)
        if (assigned>workers+1e-6).any() or (filled>jobs+1e-6).any():
            raise ValueError("Opening exceeds local worker or job stock")
        np.testing.assert_allclose([assigned.sum(), workers.sum(), jobs.sum()],
            [metrics["assigned"], metrics["assigned"]+metrics["unmatched"]+metrics["residual"],
             metrics["assigned"]+metrics["vacant"]], rtol=1e-9)
        daily = 0.
        for start in range(0, n, 64):
            r = slice(start,start+64)
            h,j = np.nonzero(flow[r])
            am, pm = times[r][h,1,j], times[r][h,2,j]
            if not ((am>=0) & (pm>=0) & (am+pm<=5400)).all():
                raise ValueError("Ineligible opening hire")
            daily += (flow[r][h,j]*(am+pm)).sum()
        metrics.update(mean_daily_s=daily/assigned.sum(), positive_pairs=int(np.count_nonzero(flow)))
        flows.append(flow)
    diff = flows[1]
    diff -= flows[0]
    change = dict(absolute_flow_change=sum(float(np.abs(diff[i:i+64]).sum())
                                           for i in range(0,n,64)))
    for name, axis, stock in (("home",1,workers), ("workplace",0,jobs)):
        error = np.abs(diff.sum(axis=axis))
        change[name+"_absolute_change"] = float(error.sum())
        change[name+"_max_change"] = float(error.max())
        change[name+"_stock_above_1pp"] = float(stock[error>stock*.01].sum())
    return dict(baseline=a[2], prototype=b[2], change=change)


if __name__ == "__main__":
    print(json.dumps(compare(*sys.argv[1:]), indent=2))
