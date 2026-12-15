"""Verify the twelve GP-188 district runs and publish the measurements."""
from pathlib import Path
import csv
import json
import math
import re

BASE = Path(__file__).resolve().parents[1]
GRIDS = ("ordinary", "mixed")
EDITS = ("baseline", "bypass", "jobs")
METRICS = ("seconds", "access", "within", "assigned", "served", "local_seconds", "local_within", "local_access")


def read(area, grid, edit):
    log = (BASE / "out" / f"gp188-{area}-{grid}-{edit}.log").read_text(encoding="utf-8-sig")

    def fields(pattern):
        hits = re.findall("^" + pattern, log, re.M)
        if len(hits) != 1:
            raise ValueError(f"{area}/{grid}/{edit} expected one {pattern}")
        return hits[0]

    assert "Completed turn profile" in log and "Exception" not in log
    expected = 0 if grid == "ordinary" else 8
    assert f"GP-185 width {expected} rounds 30 handoff 16 local reset" in log
    if expected:
        assert "GP-186 split 8x8 above 170000 " in log
    review = json.loads(fields(r"GP-185 review (.+)"))
    seconds, rounds, stable = fields(r"Completed turn 2021 in ([\d.]+)s\. Rounds (\d+), settled (\w+), warm False,")
    areas, unmatched, residual, vacant = fields(r"GP-185 final areas (\d+) unmatched (\S+) residual (\S+) vacant (\S+)")
    directions, am, pm = fields(f"GP-188 case {edit} directions "+r"(\d+) bypass estimated work vehicle-km out (\S+) back (\S+)")
    assert (int(directions) > 0) == (edit == "bypass")
    moved = float(fields(r"GP-188 positions moved (\S+)")) if edit == "jobs" else 0
    checks = re.findall(r"^GP-185 pressure .* excess (\S+) (\S+) balance (\S+)", log, re.M)
    assert len(checks) >= int(rounds)+1
    storage, service, balance = [max(map(float, column)) for column in zip(*checks)]
    assert storage <= 1e-7 and service <= 1e-7 and balance <= 1e-5
    allocated, peak = fields(r"Cumulative managed allocation (\S+) MB, peak process working set (\S+) MB")
    row = dict(district=area, grid=grid, edit=edit, areas=int(areas), seconds_elapsed=float(seconds),
               rounds=int(rounds), settled=stable, jobs=review["Positions"], unmatched=float(unmatched),
               unresolved=float(residual), vacant=float(vacant), above90=review["Above90"],
               out_seconds=review["OutSeconds"], back_seconds=review["BackSeconds"],
               served=float(fields(r"Residents .* departures 0.000, .* served visits (\S+)")),
               unmet=review["UnmetShopping"], blocked=review["Spillback"]["BlockedRoads"],
               bypass_out_vkm=float(am), bypass_back_vkm=float(pm), queued=review["Spillback"]["Queued"],
               held=review["Spillback"]["Held"], deferred=review["Deferred"], pending=review["Pending"],
               residual_offers=review["MeterResidual"], allocated_mb=float(allocated), peak_mb=float(peak),
               moved=moved, max_storage_excess=storage, max_service_excess=service, max_imbalance=balance,
               outcome_hash=fields(r"Outcome SHA256 ([A-F0-9]{64})"),
               district_hash=fields(r"Isolated district .* ([A-F0-9]{64})"), inputs=fields(r"City (.+)"))
    for zone, prefix in [("False", ""), ("True", "local_")]:
        values = fields(f"GP-188 local {zone} "+r"workers (\S+) assigned (\S+) within (\S+) seconds (\S+) access (\S+) unknown (\S+)")
        for key, value in zip(("workers", "assigned", "within", "seconds", "access", "unknown"), values):
            row[prefix+key] = float(value)
    assert abs(row["within"]+row["above90"]-row["assigned"]) < 1e-5
    assert abs(row["workers"]-row["assigned"]-row["unmatched"]-row["unresolved"]) < 1e-5
    assert abs(row["assigned"]+row["vacant"]-row["jobs"]) < 1e-5
    assert all(math.isfinite(v) for v in row.values() if isinstance(v, float))
    return row


def compare():
    rows = []
    for area in ("district", "suburban"):
        cases = {(g,e): read(area,g,e) for g in GRIDS for e in EDITS}
        for e in EDITS:
            assert cases["mixed",e]["district_hash"] == cases["ordinary",e]["district_hash"]
        for key in ("workers", "local_workers", "jobs"):
            numbers = [r[key] for r in cases.values()]
            assert max(numbers)-min(numbers) < 1e-5, (area,key,numbers)
        for g in GRIDS:
            base = cases[g,"baseline"]
            reference = BASE / "out" / f"gp187-{area}-{g}.log"
            if reference.exists():
                assert "Outcome SHA256 " + base["outcome_hash"] in reference.read_text(encoding="utf-8-sig")
            for e in EDITS:
                r = cases[g,e]
                for key in METRICS:
                    delta = r[key]-base[key]
                    band = 30 if key.endswith("seconds") else .005*base[key]
                    r["change_"+key] = delta
                    r["response_"+key] = "small" if abs(delta)<band else "up" if delta>0 else "down"
                rows.append(r)
                print(area,g,e,*(f"{r['change_'+k]:+.2f}" for k in METRICS))
    assert len({r["inputs"] for r in rows}) == 1
    target = BASE.parents[1] / "docs/simulation/transport-optimization/12-decision-response.csv"
    with target.open("w", newline="", encoding="utf-8") as f:
        writer = csv.DictWriter(f, fieldnames=rows[0].keys(), lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)


if __name__ == "__main__":
    compare()
