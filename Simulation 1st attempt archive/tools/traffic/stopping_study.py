"""Audit GP-149 decision projections. Pass the .../Connected/stopping directory."""
import argparse
import csv
import json
import math
import sys
from pathlib import Path


def load(directory, name):
    return json.loads((directory / f"{name}.json").read_text(encoding="utf-8"))


def within(row):
    return row["measurement"]["Employed"] * row["measurement"]["Below90"]


def quote_coverage(row):
    b = row["growth"]["Business"]
    return tuple((b[k] or {}).get("Positions", 0) for k in ("OfficeRent", "RetailRent"))


def gates(row, close, feedback, solver, convergence):
    """Match the developing fractional spillback stop, including the preceding price."""
    m = row["measurement"]
    w = m["Window"]
    failures = []
    if not w:
        failures.append("history")
    else:
        for key, threshold in [
            ("EmploymentChange", "EmploymentSpread"), ("MeanSeconds", "MeanSpread"),
            ("P90Seconds", "TailSpread"), ("Below90Change", "CoverageSpread"),
            ("DelayChange", "DelaySpread")
        ]:
            if w[key] is None or w[key] >= solver[threshold]:
                failures.append(key)
        for key in ("StableWorkerShare", "StableHomeShare"):
            if w[key] is None or w[key] < solver["StableShare"]:
                failures.append(key)
        if w["Stable"] != (not failures):
            raise ValueError("Window test disagrees with engine")
    for key in ("unresolved", "Outstanding", "ResidualOffers"):
        if row[key] > solver["FlowResidual"]:
            failures.append(key)
    # Pre-1.4 reports used absolute worker counts and an inclusive cost limit.
    if convergence is None:
        excess = row["above"] > solver["FlowResidual"]
        inaccurate = close["error"] > solver["CostResidual"]
    else:
        excess = row["above"] > m["Employed"] * convergence["OverBudgetShare"]
        inaccurate = close["error"] >= convergence["PredictionError"]
    if excess:
        failures.append("above")
    if inaccurate:
        failures.append("legError")
    if not close["pressureSettled"]:
        failures.append("previousPressure")
    if max(close["serviceExcess"], close["overlap"], feedback["ReservationExcess"]) > solver["ServiceResidual"]:
        failures.append("service")
    return failures


def comparison(early, later, solver):
    """Use later stocks for weights. Sum absolute changes so gains cannot cancel losses."""
    a, left = early
    b, right = later
    workers = affected = units = changed = unpriced = 0
    residents = jobs = population_gap = job_gap = risk_gap = staffing_gap = 0
    flips = missing = 0
    for x, y in zip(left, right, strict=True):
        workers += y["Workers"]
        if y["Workers"] and abs(y["EmploymentRate"] - x["EmploymentRate"]) >= solver["LocalEmployment"]:
            affected += y["Workers"]
        if min(x["Occupied"], y["Occupied"]) < 0:
            raise ValueError("Unknown dwelling coverage")
        if y["Occupied"] > 0:
            units += y["Occupied"]
            p, q = x["LandValue"], y["LandValue"]
            if p is None or q is None:
                unpriced += y["Occupied"]
            elif p != q and abs(p-q) >= solver["LocalValue"] * min(p, q):
                changed += y["Occupied"]
        residents += y["EndResidents"]
        jobs += y["EndJobs"]
        population_gap += abs(x["EndResidents"] - y["EndResidents"])
        job_gap += abs(x["EndJobs"] - y["EndJobs"])
        risk_gap += abs(x["risk"] - y["risk"])
        staffing_gap += sum(abs(x[k] - y[k]) for k in ("RetailFilled", "OfficeFilled"))
        for k in ("officeMargin", "retailMargin"):
            if x[k] is None or y[k] is None:
                missing += (x[k] is None) != (y[k] is None)
            else:
                flips += (x[k] < 0) != (y[k] < 0)

    ma, mb = a["measurement"], b["measurement"]
    # Review bands for this study only. No production early stop uses the endpoint.
    stats = dict(
        hiresGap=abs(ma["Employed"] / mb["Employed"] - 1),
        belowGap=abs(within(a) / within(b) - 1),
        payGap=abs(a["labour"] / b["labour"] - 1),
        rentGap=abs(ma["CoveredRent"] / mb["CoveredRent"] - 1),
        visitGap=abs(a["unserved"] - b["unserved"]) / (b["served"] + b["unserved"]),
        residentsGap=population_gap / residents, jobsGap=job_gap / jobs,
        workersAffected=affected/workers, homesAffected=changed/units, unpriced=unpriced/units)
    flags = [k for k in ("hiresGap", "belowGap", "payGap", "rentGap", "visitGap",
                         "residentsGap", "jobsGap") if stats[k] >= .01]
    if 1-stats["workersAffected"] < solver["StableShare"]:
        flags.append("localEmployment")
    if 1-(changed+unpriced)/units < solver["StableShare"]:
        flags.append("localValue")
    return dict(**stats, riskAbs=risk_gap, staffingAbs=staffing_gap, lossFlips=flips,
                quoteChanges=missing, review=" ".join(flags))


def read_series(directory):
    final = load(directory, "final")
    policy = final["Parameters"]
    opening = load(directory, "input")
    if (final["hash"] != opening["hash"] or final["unlimited"]
            or opening["inputs"]["ModelHash"] != policy["ModelHash"]
            or final["unlimitedSplits"] or policy["Network"] != "Spillback"
            or not all(policy[k] for k in ("Fractional", "Evolve", "ShoppingFeedback", "BusinessDecisions"))
            or policy["RoundLimit"] != 30 or final["Review"]["Queue"] is not None):
        raise ValueError("Expected matched developing fractional spillback reports")
    solver = policy["Values"]["Solver"]
    series = []
    metrics = []
    coordinates = None
    for k, feedback in enumerate(final["Rounds"], 1):
        row = load(directory, f"round-{k}")
        blocks = load(directory, f"blocks-{k}")
        close = load(directory, f"close-{k}")
        xy = [(b["X"], b["Y"]) for b in close["blocks"]]
        if coordinates is None:
            coordinates = xy
        if (row["k"] != k or row["measurement"] != feedback["Outcomes"] or xy != coordinates
                or len(blocks) != len(xy) or not math.isclose(row["unresolved"], feedback["Unresolved"], abs_tol=1e-6)):
            raise ValueError(f"Inconsistent observations at round {k}")
        m = row["measurement"]
        g = row["growth"]
        risk = g["Business"]["AtRisk"]
        # These fixtures open with the full stock and no prior business wait.
        if not math.isclose(risk, sum(b["risk"] for b in blocks), abs_tol=1e-5):
            raise ValueError("Use a fresh reference city with no carried business closures")
        failed = gates(row, close, feedback, solver, policy["Values"].get("Convergence"))
        series.append((row, blocks))
        office, retail = quote_coverage(row)
        # GP-149 starts with 10,000 active jobs per shop block and 15,000
        # per office block. Infill adds only homes and offices. Isolate
        # the sales term of Business.Unsupported on the opening stock.
        shops = [(b, c) for b, c in zip(blocks, close["blocks"], strict=True)
                 if b["EndJobs"] - c["Openings"] == 10_000]
        if (len(shops) * 10_000 != g["Business"]["RetailPositions"]
                or g["Business"]["Closed"]):
            raise ValueError("Sales decomposition requires the unchanged reference stock")
        sustainable = policy["Values"]["Markets"]["SustainableVisits"]
        sales = sum(max(0, b["EndJobs"] - c["Customers"]/sustainable) for b, c in shops)
        if risk + 1e-5 < sales:
            raise ValueError("Incomplete sales assessment")
        window = m["Window"]
        costs = row["convergence"]
        if not math.isclose(sum(b["Customers"] for b in close["blocks"]), row["served"], abs_tol=1e-5):
            raise ValueError("Visit totals disagree")
        metrics.append(dict(
            round=k, seconds=row["seconds"], projectedCloseSeconds=close["closeSeconds"],
            hired=m["Employed"], below90=within(row), above90=row["above"],
            meanMinutes=m["MeanSeconds"]/60, p90Minutes=m["P90Seconds"]/60,
            changedShare=feedback["ChangedShare"], aboveMinutes=row["convergence"]["current"]["Above"]["MeanMinutes"],
            over95=sum(row["convergence"]["current"]["Above"]["Bands"][2:]),
            over105=sum(row["convergence"]["current"]["Above"]["Bands"][4:]),
            legErrorSeconds=close["error"], dailyErrorSeconds=60*costs["repricing"]["MeanAbsoluteMinutes"],
            unresolved=row["unresolved"], unmatched=row["unmatched"],
            pending=row["Outstanding"], held=row["Spillback"]["Held"], deferred=row["Deferred"],
            departures=close["workerExits"],
            unserved=row["unserved"], requested=row["served"]+row["unserved"], roadDenied=row["roadDenied"],
            pay=row["labour"], rent=m["CoveredRent"], westUnserved=row["westUnserved"],
            crossingEast=row["west"], crossingWest=row["east"],
            westBelow90=row["westUnder"], crossingBelow90=row["westCrossUnder"],
            crossingAboveBothWays=costs["crossing"]["Above"]["Workers"],
            moved=g["Moved"], arrivals=g["Arrivals"], homesBuilt=g["HomesBuilt"],
            jobsBuilt=g["JobsBuilt"], openings=g["Openings"], closed=g["Business"]["Closed"],
            risk=risk, salesRisk=sales, incrementalStaffRisk=risk-sales,
            officeQuoted=office, retailQuoted=retail, priority=g["Joint"]["NextPriority"],
            lossPositions=sum((g["Business"][k] or {}).get("LossPositions", 0)
                              for k in ("OfficeRent", "RetailRent")) if office and retail else None,
            windowStable=bool(window and window["Stable"]),
            stableWorkers=window and window["StableWorkerShare"], stableHomes=window and window["StableHomeShare"],
            retireeWaiting=g["Migration"]["RetireesWaiting"], failed=" ".join(failed)))
    if (final["Settled"] != (not metrics[-1]["failed"]) or g != final["growth"]
            or not math.isclose(close["error"], final["Review"]["MeanAbsoluteError"], abs_tol=1e-6)):
        raise ValueError("Final projection does not match the turn")
    for i, record in enumerate(metrics):
        record.update(comparison(series[i], series[-1], solver))
        record["coverageChangesLater"] = any(quote_coverage(series[i][0]) != quote_coverage(later[0])
                                             for later in series[i+1:])
        record["laterFlags"] = sum(bool(comparison(series[i], later, solver)["review"])
                                   for later in series[i+1:])
    return final, metrics


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("--csv", action="store_true", help="Write exact rows, gap columns are fractions")
    args = parser.parse_args()
    final, rows = read_series(args.directory)
    if args.csv:
        writer = csv.DictWriter(sys.stdout, fieldnames=rows[0].keys(), lineterminator="\n")
        writer.writeheader()
        writer.writerows(rows)
        return
    print(final["hash"], "settled", final["Settled"])
    print(f'{final["total"]-final["overhead"]:.2f} seconds through commit excluding '
          f'{final["overhead"]:.2f} seconds of observations')
    print("Gaps against actual close. Risk and staffing sum absolute block differences.")
    print("Round | Seconds | Below 90 | Unmet | At risk | Risk gap | Staffing gap | "
          "Workers affected | Homes affected | Failed gates | Review flags")
    for r in rows:
        print(r["round"], round(r["seconds"], 1), round(r["below90"]), round(r["unserved"]),
              round(r["risk"]), round(r["riskAbs"]), round(r["staffingAbs"]),
              f'{r["workersAffected"]:.1%}', f'{r["homesAffected"]:.1%}',
              r["failed"] or "none", r["review"] or "none", sep=" | ")


if __name__ == "__main__":
    main()
