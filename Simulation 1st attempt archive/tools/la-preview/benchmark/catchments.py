"""GP-173. Screen a saved opening at hypothetical speeds without changing a turn."""
import argparse
import hashlib
import json
import os
from pathlib import Path

os.environ["OPENBLAS_NUM_THREADS"] = "1"
os.environ["MKL_NUM_THREADS"] = "1"
import numpy as np

BUDGET = 5400
SPEEDS = (100, 90, 80, 70, 60, 50, 40)
FLOW = np.dtype([("h", "<i4"), ("j", "<i4"), ("workers", "<f8")])


def masks(am, pm, free, fixed, percent):
    """Scale only road running time. Keep connectors and same-site times fixed."""
    extra = np.maximum(0, free - fixed) * (1 / (percent / 100) - 1) if percent != 100 else 0
    return free + extra <= BUDGET, am + pm + extra <= BUDGET


def summarize(travel, connectors, areas, flows, percent):
    n = len(areas)
    def field(name):
        return np.array([a[name] for a in areas])

    workers = field("workers") * field("workerShare")
    jobs = field("jobs") * field("jobShare")
    skills = field("skills") * workers[:, None]
    required = field("requirements") * jobs[:, None]
    tiers = np.arange(skills.shape[1])
    lowest = np.where(required > 0, tiers, len(tiers)).min(axis=1)
    highest = np.where(skills > 0, tiers, -1).max(axis=1)
    best_job = np.full(n, len(tiers))
    best_worker = np.full(n, -1)
    opportunities = np.zeros(n, dtype=int)
    hired = np.zeros(n)
    retained = np.zeros(n)
    all_pairs = kept = 0
    offsets = np.searchsorted(flows["h"], np.arange(0, n + 96, 96))
    for index, start in enumerate(range(0, n, 96)):
        stop = min(start + 96, n)
        r = slice(start, stop)
        free = travel[r, 0, :] + travel[:, 0, r].T
        fixed = 2 * (connectors[r, None] + connectors)
        local = np.arange(stop - start)
        fixed[local, local + start] = free[local, local + start]
        possible, priced = masks(travel[r, 1], travel[r, 2], free, fixed, percent)
        all_pairs += int(possible.sum())
        feasible = priced & (jobs > 0) & (workers[r, None] > 0)
        opportunities[r] = feasible.sum(axis=1)
        best_job[r] = np.where(feasible, lowest, len(tiers)).min(axis=1)
        best_worker = np.maximum(best_worker, np.where(feasible, highest[r, None], -1).max(axis=0))
        left, right = offsets[index:index+2]
        block = flows[left:right]
        h, j, w = block["h"], block["j"], block["workers"]
        survives = feasible[h - start, j]
        kept += int(survives.sum())
        hired[r] = np.bincount(h - start, w, minlength=stop-start)
        retained[r] = np.bincount(h - start, w * survives, minlength=stop-start)
    active = opportunities[workers > 0]
    # Split at median active home coordinates, with map y increasing southward.
    x, y = field("X") + field("Side")/2, field("Y") + field("Side")/2
    mx, my = np.median(x[workers > 0]), np.median(y[workers > 0])
    regions, counts = {}, {}
    for name, select in (("NW", (x < mx) & (y < my)), ("NE", (x >= mx) & (y < my)),
                         ("SW", (x < mx) & (y >= my)), ("SE", (x >= mx) & (y >= my))):
        counts[name] = int(opportunities[select].sum())
        if hired[select].sum() > 0:
            regions[name] = round(100 * retained[select].sum() / hired[select].sum(), 3)
    return dict(speed=percent, all_pairs=all_pairs, active_pairs=int(active.sum()), homes=len(active),
                mean=round(float(active.mean()), 2), median=float(np.median(active)),
                isolated_workers=round(float(skills[tiers < best_job[:, None]].sum()), 4),
                isolated_jobs=round(float(required[tiers > best_worker[:, None]].sum()), 4),
                kept_pairs=kept, pair_pct=round(100 * kept / len(flows), 4),
                worker_pct=round(100 * retained.sum() / hired.sum(), 4),
                split_cells=[float(mx), float(my)], active_pairs_by_home=counts, worker_pct_by_home=regions)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("opening", type=Path, help="directory from --labour-grid")
    parser.add_argument("connectors", type=Path, help="connectors.csv from --detour-sample")
    args = parser.parse_args()
    root = args.opening
    digests = {}
    for path in [args.connectors, root/"areas.json", root/"flows.bin", root/"travel.bin"]:
        with path.open("rb") as stream:
            digests[path] = hashlib.file_digest(stream, "sha256").hexdigest()
        print(path.name, digests[path])
    with args.connectors.open() as stream:
        if digests[root/"travel.bin"] != stream.readline().strip().lower():
            raise ValueError("Opening travel matrices differ from the live input")
        connectors, workers, jobs = np.loadtxt(stream, delimiter=",", unpack=True)
    areas = json.loads((root/"areas.json").read_text())
    n = len(areas)
    if not (np.array_equal(workers, [a["workers"] for a in areas]) and
            np.array_equal(jobs, [a["jobs"] for a in areas])):
        raise ValueError("Different worker or job stocks")
    travel = np.memmap(root/"travel.bin", mode="r", dtype="<f8", shape=(n, 3, n))
    flows = np.memmap(root/"flows.bin", mode="r", dtype=FLOW)
    assigned = json.loads((root/"opening.json").read_text())["assigned"]
    if (np.any(flows["h"][1:] < flows["h"][:-1]) or np.any(flows["workers"] <= 0)
            or abs(flows["workers"].sum() - assigned) > 1e-6):
        raise ValueError("Expected ordered positive opening flows with matching totals")
    print(len(flows), "positive opening pairs,", assigned, "assigned workers")
    for percent in SPEEDS:
        row = summarize(travel, connectors, areas, flows, percent)
        if percent == 100 and row["kept_pairs"] != len(flows):
            raise ValueError("Free-flow screen lost opening assignments")
        print(json.dumps(row), flush=True)


if __name__ == "__main__":
    main()
