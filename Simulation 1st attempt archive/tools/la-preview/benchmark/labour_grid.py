"""Read-only GP-168 labour geography screen. Run after --labour-grid."""
import argparse
import heapq
import json
import os
from pathlib import Path

os.environ["OPENBLAS_NUM_THREADS"] = "1"
os.environ["MKL_NUM_THREADS"] = "1"
import numpy as np

BUDGET = 5400
LOCAL = 600
SIDE = 256


def partitions(free, xy, targets, *, tree_order=False):
    """Complete linkage on mutually reachable neighbours. Never split a fine area."""
    n = len(xy)
    parts = {i: [i] for i in range(n)}
    links = {i: {} for i in range(n)}
    queue = []
    for i in range(n):
        # Bound spatial extent as well as time to avoid long highway jumps.
        dist = np.square(xy[:i] - xy[i]).sum(axis=1)
        j = np.flatnonzero(dist <= (4*SIDE)**2)
        seconds = np.maximum(free[i, j], free[j, i])
        valid = (seconds <= LOCAL) & (free[i, j] >= 0) & (free[j, i] >= 0)
        for k, t in zip(j[valid].tolist(), seconds[valid].tolist()):
            links[i][k] = links[k][i] = t
            queue.append((t, 2, k, i))
    heapq.heapify(queue)
    new = n
    for target in sorted(set(targets), reverse=True):
        while len(parts) > target and queue:
            _, _, a, b = heapq.heappop(queue)
            if a not in parts or b not in parts:
                continue
            members = parts.pop(a) + parts.pop(b)
            parts[new] = members
            left, right = links.pop(a), links.pop(b)
            links[new] = {}
            for k in left.keys() & right.keys():
                t = max(left[k], right[k])
                links[new][k] = links[k][new] = t
                heapq.heappush(queue, (t, len(members)+len(parts[k]), k, new))
            for k in left:
                if k != b:
                    del links[k][a]
            for k in right:
                if k != a:
                    del links[k][b]
            new += 1
        yield target, list(parts.values()) if tree_order else sorted(sorted(v) for v in parts.values())


def representatives(parts, free, activity):
    result = []
    for ids in parts:
        if len(ids) == 1:
            result.append(ids[0])
            continue
        times = free[np.ix_(ids, ids)].copy()
        np.fill_diagonal(times, 0)
        if not (np.isfinite(times).all() and times.min() >= 0 and times.max() <= LOCAL):
            raise ValueError("Invalid merge")
        weight = activity[ids]
        cost = (times+times.T) @ (weight if weight.sum() else np.ones(len(ids)))
        result.append(ids[int(cost.argmin())])
    return np.array(result)


def axis(parts, reps):
    ix = np.array([i for p in parts for i in p])
    if not np.array_equal(np.sort(ix), np.arange(len(ix))):
        raise ValueError("Partition lost or duplicated a site")
    sizes = np.array(list(map(len, parts)))
    return ix, np.repeat(np.arange(len(parts)), sizes), np.cumsum(sizes)-sizes, reps


def shares(x, starts, g):
    total = np.add.reduceat(x, starts)[g]
    return np.divide(x, total, out=np.zeros_like(total), where=total > 0)


def quantile(values, weights, p):
    use = weights > 0
    if not use.any():
        return None
    v, w = values[use], weights[use]
    order = np.argsort(v)
    cumulative = np.cumsum(w[order])
    return float(v[order[np.searchsorted(cumulative, p*cumulative[-1])]])


def screen(travel, workers, jobs, skills, required, homes, sites, flow=None):
    """All pairs in strips of whole home districts. No whole new OD matrix per variant."""
    h, hg, hs, hr = homes
    j, jg, js, jr = sites
    n = len(h)
    supply = np.cumsum(skills[:, ::-1], axis=1)[:, ::-1]
    supply[:, 0] = 1
    req = required[j].T
    wh, wj = workers[h], jobs[j]
    hbase, hsim = np.zeros(n), np.zeros(n)
    jbase, jsim = np.zeros(n), np.zeros(n)
    pairs = screened = mixed = exact = bounded = 0
    mass = added = lost = near = near_flip = 0.
    flow_stats = np.zeros(13)
    if flow is not None:
        hired, filled = flow.sum(axis=1)[h], flow.sum(axis=0)[j]
        hp, jp = shares(hired, hs, hg), shares(filled, js, jg)
        check_jobs = np.zeros(n)
        flow_pairs = coarse_flows = 0
    for left in range(0, len(hs), 48):
        right = min(left+48, len(hs))
        start = hs[left]
        stop = hs[right] if right < len(hs) else n
        r = slice(start, stop)
        group = hg[r]-left
        starts = hs[left:right]-start

        def reduce(op, x):
            return op.reduceat(op.reduceat(x, js, axis=1), starts, axis=0)

        def expand(x):
            return x[np.ix_(group, jg)]

        am = travel[h[r, None], 1, j]
        pm = travel[h[r, None], 2, j]
        total = am+pm
        known = (am >= 0) & (pm >= 0) & np.isfinite(total)
        feasible = known & (total <= BUDGET)
        active = (wh[r, None] > 0) & (wj > 0)
        count = reduce(np.add, (feasible & active).astype(np.int32))
        size = reduce(np.add, active.astype(np.int32))
        split = (count > 0) & (count < size)
        pure = (count == size) & (count > 0)
        pairs += int(count.sum())
        screened += int((count > 0).sum())
        mixed += int(split.sum())
        exact += int(pure.sum()+count[split].sum())
        high = reduce(np.maximum, np.where(active, total, -np.inf))
        low = reduce(np.minimum, np.where(active, total, np.inf))
        # Optional stricter fallback on a spread exceeding five minutes.
        safe = pure & (high <= low+300)
        bounded += int(safe.sum()+count[~safe].sum())

        ra = expand(travel[hr[left:right,None], 1, jr])
        rb = expand(travel[hr[left:right,None], 2, jr])
        rep = ra+rb
        ok = (ra >= 0) & (rb >= 0) & np.isfinite(rep) & (rep <= BUDGET)
        weight = np.clip(supply[h[r]] @ req, 0, 1)*wh[r,None]*wj
        base = weight*feasible
        pred = weight*ok
        hbase[r], hsim[r] = base.sum(axis=1), pred.sum(axis=1)
        jbase += base.sum(axis=0)
        jsim += pred.sum(axis=0)
        mass += base.sum()
        added += pred[~feasible].sum()
        lost += base[~ok].sum()
        band = known & (np.abs(total-BUDGET) <= 300)
        near += weight[band].sum()
        near_flip += weight[band & (feasible != ok)].sum()
        if flow is None:
            continue
        # Diagnostic only. Pool observed flows then expand using the true
        # number hired and filled per site. This gives the coarse model
        # information it would not ordinarily know in advance.
        w = flow[np.ix_(h[r], j)]
        grouped = reduce(np.add, w)
        recon = expand(grouped)*hp[r,None]*jp
        np.testing.assert_allclose(recon.sum(axis=1), hired[r], rtol=1e-10, atol=1e-7)
        check_jobs += recon.sum(axis=0)
        flow_pairs += np.count_nonzero(w)
        coarse_flows += np.count_nonzero(grouped)
        comparable = known & np.isfinite(rep) & (ra >= 0) & (rb >= 0)
        affected = w*comparable
        flow_stats += [
            w.sum(), w[~feasible].sum(), w[~ok].sum(), affected.sum(),
            np.sum(w[comparable]*np.abs(am[comparable]-ra[comparable])),
            np.sum(w[comparable]*np.abs(pm[comparable]-rb[comparable])),
            np.sum(w[comparable]*np.abs(total[comparable]-rep[comparable])),
            recon[known & ~feasible].sum(), recon[~known].sum(),
            np.abs(w-recon).sum()/2, w[expand(split)].sum(),
            w[comparable & (np.abs(np.where(known,total,0)-np.where(comparable,rep,0))>300)].sum(),
            np.count_nonzero(recon)]
    def error(base, pred, stock):
        relative = np.divide(abs(pred-base), base, out=np.zeros(n), where=base>0)
        return dict(p95_pct=quantile(100*relative, stock*(base>0), .95),
                    newly_served_stock=float(stock[(base==0) & (pred>0)].sum()),
                    lost_all_stock=float(stock[(base>0) & (pred==0)].sum()))
    result = dict(homes=len(hs), workplaces=len(js), fine_pairs=pairs, any_feasible_groups=screened,
                  mixed_groups=mixed, exact_split_units=exact, bounded_units=bounded,
                  invented_pct=100*added/mass if mass else None, excluded_pct=100*lost/mass if mass else None,
                  near_budget_flip_pct=100*near_flip/near if near else None,
                  homes_error=error(hbase, hsim, wh), workplaces_error=error(jbase, jsim, wj))
    if flow is not None:
        np.testing.assert_allclose(check_jobs, filled, rtol=1e-10, atol=1e-7)
        persons, invalid, denied, common, out, back, daily, over, unknown, tv, edge, large, expanded = flow_stats
        result.update(hires=persons, fine_flow_pairs=int(flow_pairs), pooled_flow_pairs=int(coarse_flows),
                      expanded_flow_pairs=int(expanded), fine_ineligible=invalid, rep_denied=denied,
                      measured=common, outward_mae=out/common if common else None,
                      return_mae=back/common if common else None, daily_mae=daily/common if common else None,
                      above_5min=large, mixed_hires=edge, redistributed_over=over,
                      redistributed_unknown=unknown, reassigned_mass=tv)
    return result


def hierarchy(travel, workers, jobs, cuts, widths=(120, 300, 5400)):
    """Fold rectangular groups bottom up. A failed fold keeps the previous resolution."""
    # The final merge order makes every earlier district contiguous on each axis.
    order = np.array([i for part in cuts[-1][1] for i in part])
    n = len(order)
    if not np.array_equal(np.sort(order), np.arange(n)):
        raise ValueError("Invalid tree leaves")
    levels = []
    for _, parts in cuts:
        labels = np.empty(n, dtype=int)
        for k, ids in enumerate(parts):
            labels[ids] = k
        starts = np.r_[0, 1 + np.flatnonzero(np.diff(labels[order]))]
        if len(starts) != len(parts):
            raise ValueError("District crosses a parent boundary")
        levels.append(starts)
    counts = np.zeros((len(cuts),len(widths)), dtype=np.int64)
    fine = 0
    roots = levels[-1]
    for begin in range(0,len(roots),24):
        start = roots[begin]
        stop = roots[begin+24] if begin+24 < len(roots) else n
        h = order[start:stop]
        am, pm = (travel[h[:,None],i,order] for i in (1,2))
        active = (workers[h,None] > 0) & (jobs[order] > 0)
        valid = active & (am >= 0) & (pm >= 0) & (am+pm <= BUDGET)
        # Inactive pairs do not constrain a fold. Ineligible pairs always veto it.
        low = np.where(valid, am+pm, np.inf)
        high = np.where(valid, low, np.where(active, np.inf, -np.inf))
        fine += int(valid.sum())
        units = [valid.astype(np.int32) for _ in widths]
        previous = [np.arange(start,stop), np.arange(n)]
        for level, starts in enumerate(levels):
            for dim in (1,0):  # workplaces first, then homes
                current = starts if dim else starts[(starts>=start) & (starts<stop)]
                ix = np.searchsorted(previous[dim],current)
                if not np.array_equal(previous[dim][ix],current):
                    raise ValueError("Non-nested districts")
                previous[dim] = current
                low = np.minimum.reduceat(low, ix, axis=dim)
                high = np.maximum.reduceat(high, ix, axis=dim)
                eligible = np.isfinite(high)
                for k, width in enumerate(widths):
                    units[k] = np.add.reduceat(units[k], ix, axis=dim, dtype=np.int32)
                    units[k][eligible & (high <= low+width)] = 1
            counts[level] += [u.sum() for u in units]
    return dict(fine_pairs=fine, spread_seconds=list(widths),
                levels=[dict(target=t, actual=len(parts), units=row.tolist())
                        for (t,parts),row in zip(cuts,counts)])


def run(folder, targets, side_tests, access_only, nested=False):
    areas = json.loads((folder/"areas.json").read_text())
    n = len(areas)
    def data(key):
        return np.array([a[key] for a in areas], dtype=float)
    xy = np.column_stack((data("X"), data("Y"))) + data("Side")[:, None]/2
    workers, jobs = data("workers")*data("workerShare"), data("jobs")*data("jobShare")
    skills, required = data("skills"), data("requirements")
    travel = np.memmap(folder/"travel.bin", mode="r", dtype="<f8", shape=(n, 3, n))
    if nested:
        cuts = list(partitions(travel[:,0,:], xy, targets, tree_order=True))
        result = hierarchy(travel, workers, jobs, cuts)
        report = json.dumps(result, indent=2)
        (folder/"hierarchy.json").write_text(report+"\n")
        print(report)
        return
    flow = None
    if not access_only:
        opening = json.loads((folder/"opening.json").read_text())
        rows = np.fromfile(folder/"flows.bin", dtype=[("h","<i4"),("j","<i4"),("w","<f8")])
        flow = np.zeros((n, n))
        np.add.at(flow, (rows["h"], rows["j"]), rows["w"])
        if not (np.isfinite(flow).all() and (flow>=0).all()):
            raise ValueError("Invalid opening flows")
        np.testing.assert_allclose(flow.sum(), opening["assigned"], rtol=1e-10)
        del rows
    single = axis([[i] for i in range(n)], np.arange(n))
    free = travel[:, 0, :]
    trials = {}
    seen = set()
    for target, parts in partitions(free, xy, targets):
        if len(parts) in seen:
            continue
        seen.add(len(parts))
        reps = representatives(parts, free, workers+jobs)
        grouped = axis(parts, reps)
        cases = [("both", grouped, grouped)]
        if target == side_tests:
            cases += [("homes",grouped,single), ("jobs",single,grouped)]
        for label, h, j in cases:
            result = screen(travel, workers, jobs, skills, required, h, j, flow)
            result.update(target=target, actual=len(parts), max_members=max(map(len,parts)),
                          singles=sum(len(p)==1 for p in parts))
            name = f"{label}-{target}"
            trials[name] = result
            print(name, json.dumps(result,allow_nan=False),flush=True)
        np.savetxt(folder/f"districts-{target}.csv", np.column_stack((grouped[0],grouped[1],reps[grouped[1]])),
                   fmt="%d", delimiter=",",header="fine_area,district,representative",comments="")
    output = "access.json" if access_only else "screen.json"
    (folder/output).write_text(json.dumps(trials,allow_nan=False,indent=2)+"\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("--targets", type=int, nargs="+", default=[3000,2000,1500,1000])
    parser.add_argument("--sides", type=int, default=1500, help="also pool one side at this target")
    parser.add_argument("--access-only", action="store_true",help="analyse travel before hiring finishes")
    parser.add_argument("--hierarchy", action="store_true", help="count nested employment groups at each cut")
    args = parser.parse_args()
    if min(args.targets) < 1:
        parser.error("targets must be positive")
    run(args.folder, args.targets, args.sides, args.access_only, args.hierarchy)
