"""Summarize frozen city references and scoped Stage 7D trace replays.

Usage:
  python tools/traffic/stage7d_investigation.py .godot/study .godot/study-7d-investigation-ed77af7
"""

from __future__ import annotations

import gzip
import hashlib
import json
import math
import sys
from pathlib import Path


SITES = (1771, 573, 1516, 636, 174, 74, 110)
TRACE_SITES = (1771, 1516, 636, 1776)
PROPERTIES = ("In", "Out", "End", "Queue", "Time", "Arrivals", "Storage", "Demand")
BIN_SECONDS = 600


def load_series(root: Path, name: str) -> dict:
    with gzip.open(root / f"{name}.gz", "rt", encoding="utf-8") as stream:
        return json.load(stream)


def load_info(root: Path, name: str) -> dict:
    return json.loads((root / f"{name}.json").read_text(encoding="utf-8"))


def sha256(path: Path) -> str:
    digest = hashlib.sha256()
    with path.open("rb") as stream:
        for chunk in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(chunk)
    return digest.hexdigest().upper()


def episodes(values: list[float], threshold: float) -> list[dict]:
    hits = [value >= threshold for value in values]
    result = []
    start = None
    for index, hit in enumerate(hits + [False]):
        if hit and start is None:
            start = index
        elif not hit and start is not None:
            result.append({
                "firstBin": start,
                "lastBin": index - 1,
                "firstSeconds": start * BIN_SECONDS,
                "lastEndpointSeconds": index * BIN_SECONDS,
                "durationSeconds": (index - start) * BIN_SECONDS,
            })
            start = None
    return result


def link_metrics(matched: dict, ltm: dict, link: int) -> dict:
    offset = link * 144
    a_stock = matched["End"][offset:offset + 144]
    b_stock = ltm["End"][offset:offset + 144]
    storage = matched["Storage"][link]
    thresholds = {}
    for percent in (25, 50, 75, 90):
        limit = storage * percent / 100
        thresholds[str(percent)] = {
            "matched": episodes(a_stock, limit),
            "ltm": episodes(b_stock, limit),
        }
    flow_gaps = [abs(matched["Out"][offset + i] - ltm["Out"][offset + i]) for i in range(144)]
    stock_gaps = [abs(a_stock[i] - b_stock[i]) for i in range(144)]
    first_stock = next((i for i, gap in enumerate(stock_gaps) if gap > 0.01), None)
    first_flow = next((i for i, gap in enumerate(flow_gaps) if gap > 0.01), None)
    peak_a, peak_b = max(a_stock), max(b_stock)
    return {
        "link": link,
        "storageVehicles": storage,
        "assignedOutboundVehicles": matched["Demand"][link],
        "matchedPeakVehicles": peak_a,
        "ltmPeakVehicles": peak_b,
        "peakDifferenceVehicles": peak_b - peak_a,
        "peakDifferencePercentOfMatched": (100 * (peak_b - peak_a) / peak_a) if peak_a else None,
        "matchedPeakBin": a_stock.index(peak_a),
        "ltmPeakBin": b_stock.index(peak_b),
        "endStockAt0520": {"matched": a_stock[31], "ltm": b_stock[31]},
        "endStockAt0900": {"matched": a_stock[53], "ltm": b_stock[53]},
        "firstStockDifferenceOver0_01Bin": first_stock,
        "maximumStockDifferenceVehicles": max(stock_gaps),
        "firstDischargeDifferenceOver0_01Bin": first_flow,
        "maximumDischargeDifferenceVehiclesPerBin": max(flow_gaps),
        "maximumDischargeDifferenceBin": flow_gaps.index(max(flow_gaps)),
        "roadVehicleSeconds": {
            "matched": sum(matched["Time"][offset:offset + 144]),
            "ltm": sum(ltm["Time"][offset:offset + 144]),
        },
        "roadVehicleSecondsByInterval": {
            label: {
                "matched": sum(matched["Time"][offset + first:offset + last]),
                "ltm": sum(ltm["Time"][offset + first:offset + last]),
            }
            for label, first, last in (("00-07", 0, 42), ("07-09", 42, 54),
                                       ("09-12", 54, 72), ("12-24", 72, 144))
        },
        "thresholdEpisodes": thresholds,
    }


def select_control(matched: dict, ltm: dict) -> dict:
    candidates = sorted(range(len(matched["Storage"])),
                        key=lambda link: (-matched["Demand"][link], link))
    top_decile = candidates[:math.ceil(len(candidates) / 10)]
    eligible = []
    for link in top_decile:
        start = link * 144
        a = matched["End"][start:start + 144]
        b = ltm["End"][start:start + 144]
        if max(a) < 5 or max(b) < 5:
            continue
        eligible.append((max(abs(x - y) for x, y in zip(a, b)), link))
    if not eligible:
        raise ValueError("No negative-control candidate satisfies the fixed rule.")
    eligible.sort()
    gap, selected = eligible[0]
    return {
        "rule": "Top decile by assigned outbound demand; both models peak at >=5 vehicles; minimize maximum 144-bin inventory difference; tie by link ID.",
        "selected": selected,
        "maximumInventoryDifferenceVehicles": gap,
        "eligibleCandidateCount": len(eligible),
        "nextCandidates": [{"link": link, "maximumInventoryDifferenceVehicles": difference}
                           for difference, link in eligible[:10]],
    }


def verify_trace_pair(replay: Path, model: str) -> dict:
    clean = load_series(replay, f"{model}-clean-1")
    traced = load_series(replay, f"{model}-trace-21")
    differences = {}
    for prop in PROPERTIES:
        if clean[prop] != traced[prop]:
            count = sum(1 for left, right in zip(clean[prop], traced[prop]) if left != right)
            differences[prop] = count
    clean_info = load_info(replay, f"{model}-clean-1")
    traced_info = load_info(replay, f"{model}-trace-21")
    return {
        "model": model,
        "completedBins": {"clean": clean_info["bins"], "traced": traced_info["bins"]},
        "seriesArraysBitIdentical": not differences,
        "arrayDifferenceCounts": differences,
        "cleanResidual": clean_info["Residual"],
        "traceResidual": traced_info["Residual"],
        "cleanArrivals": clean_info["Arrivals"],
        "traceArrivals": traced_info["Arrivals"],
        "cleanRoadVehicleSeconds": clean_info["Total"]["RoadVehicleSeconds"],
        "traceRoadVehicleSeconds": traced_info["Total"]["RoadVehicleSeconds"],
        "cleanQueueVehicleSeconds": clean_info["Total"]["QueueVehicleSeconds"],
        "traceQueueVehicleSeconds": traced_info["Total"]["QueueVehicleSeconds"],
        "stepTraceSha256": sha256(replay / f"{model}-trace-21-steps.jsonl.gz"),
        "cleanSeriesSha256": sha256(replay / f"{model}-clean-1.gz"),
        "traceSeriesSha256": sha256(replay / f"{model}-trace-21.gz"),
    }


def read_local_trace(path: Path) -> tuple[dict, dict, dict]:
    links: dict[str, dict[int, dict]] = {"Matched": {}, "L5": {}}
    movement: dict[str, dict[tuple[int, int, int], list[float]]] = {"Matched": {}, "L5": {}}
    manifest = {}
    with gzip.open(path, "rt", encoding="utf-8") as stream:
        for line in stream:
            record = json.loads(line)
            kind = record.get("kind")
            if kind == "traceManifest":
                manifest = record
            elif kind == "link" and record["link"] in TRACE_SITES:
                links[record["model"]][record["stepIndex"], record["link"]] = record
            elif kind == "movement" and record.get("FromLink") in (1771, 1516, 636):
                key = (record["stepIndex"], record["FromLink"], record["group"])
                row = movement[record["model"]].setdefault(key, [0.0, 0.0])
                row[0] += record["beforeSignal"]
                row[1] += record["actual"]
    return manifest, links, movement


def first_gap(left: dict, right: dict, field: str, keys: list[tuple[int, int]], threshold: float = 0.01):
    for step, link in keys:
        a = left.get((step, link))
        b = right.get((step, link))
        if a is None or b is None:
            continue
        if abs(a[field] - b[field]) > threshold:
            return {"stepIndex": step, "t0Seconds": a["t0"], "t1Seconds": a["t1"],
                    "matched": a[field], "ltm": b[field], "difference": b[field] - a[field]}
    return None


def trace_metrics(replay: Path) -> dict:
    matched_manifest, matched_by_model, matched_moves_by_model = read_local_trace(replay / "Matched-trace-21-steps.jsonl.gz")
    ltm_manifest, ltm_by_model, ltm_moves_by_model = read_local_trace(replay / "L5-trace-21-steps.jsonl.gz")
    matched = matched_by_model["Matched"]
    ltm = ltm_by_model["L5"]
    matched_moves = matched_moves_by_model["Matched"]
    ltm_moves = ltm_moves_by_model["L5"]
    result = {"traceWindow": [matched_manifest["firstHour"], matched_manifest["lastHour"]],
              "neighborhoodLinks": matched_manifest["neighborhoodLinks"], "sites": {}}
    for link in TRACE_SITES:
        keys = sorted(key for key in matched if key[1] == link and key in ltm)
        stock_gaps = [abs(matched[key]["endStock"] - ltm[key]["endStock"]) for key in keys]
        flow_gaps = [abs(matched[key]["discharged"] - ltm[key]["discharged"]) for key in keys]
        requests = []
        move_keys = sorted(key for key in set(matched_moves) | set(ltm_moves) if key[1] == link)
        first_request = None
        first_grant = None
        for step, origin, group in move_keys:
            left = matched_moves.get((step, origin, group), [0, 0])
            right = ltm_moves.get((step, origin, group), [0, 0])
            if first_request is None and abs(left[0] - right[0]) > 0.01:
                first_request = {"stepIndex": step, "t0Seconds": step * 5,
                                 "group": group, "matched": left[0], "ltm": right[0]}
            if first_grant is None and abs(left[1] - right[1]) > 0.01:
                first_grant = {"stepIndex": step, "t0Seconds": step * 5,
                               "group": group, "matched": left[1], "ltm": right[1]}
        composition = None
        for step, site in keys:
            a = matched[(step, site)]
            b = ltm[(step, site)]
            stop = next((cell for cell in a.get("cells", []) if cell.get("stopLine")), None)
            if stop is None:
                continue
            group_a = stop["stockByGroup"]
            group_b = b.get("groupEligible", [0, 0, 0])
            total_a, total_b = sum(group_a), sum(group_b)
            if total_a < 5 or total_b < 5:
                continue
            tv = 0.5 * sum(abs(x / total_a - y / total_b) for x, y in zip(group_a, group_b))
            if tv >= 0.1:
                composition = {"stepIndex": step, "t0Seconds": a["t0"],
                               "matchedStopCellVehiclesByGroup": group_a,
                               "ltmEligibleVehiclesByGroup": group_b,
                               "totalVariationDistance": tv}
                break
        result["sites"][str(link)] = {
            "firstEndStockDifferenceOver0_01": first_gap(matched, ltm, "endStock", keys),
            "firstDischargeDifferenceOver0_01": first_gap(matched, ltm, "discharged", keys),
            "maxEndStockDifferenceVehicles": max(stock_gaps, default=0),
            "maxDischargeDifferenceVehiclesPerStep": max(flow_gaps, default=0),
            "firstPrimaryRequestDifferenceOver0_01": first_request,
            "firstPrimaryGrantDifferenceOver0_01": first_grant,
            "firstStopCellVersusEligibleCompositionDistanceOver0_1": composition,
        }
    return result


def main() -> None:
    if len(sys.argv) not in (3, 4):
        raise SystemExit(__doc__)
    frozen = Path(sys.argv[1])
    study = Path(sys.argv[2])
    replay = study / "replays"
    output = Path(sys.argv[3]) if len(sys.argv) == 4 else study / "summary" / "site-comparison.json"
    output.parent.mkdir(parents=True, exist_ok=True)
    matched = load_series(frozen, "Matched-1")
    ltm = load_series(frozen, "L5-1")
    control = select_control(matched, ltm)
    report = {
        "schema": "megablock-stage-7d-site-summary-v1",
        "frozenInputHash": load_info(frozen, "Matched-1")["hash"],
        "referenceHashes": {name: sha256(frozen / f"{name}.gz") for name in ("Matched-1", "L5-1")},
        "controlSelection": control,
        "citySites": [link_metrics(matched, ltm, link) for link in (*SITES, control["selected"])],
        "traceParity": [verify_trace_pair(replay, model) for model in ("Matched", "L5")],
        "localTrace": trace_metrics(replay),
    }
    output.write_text(json.dumps(report, indent=2), encoding="utf-8")
    print(json.dumps({"output": str(output), "selectedControl": control["selected"],
                      "traceParity": report["traceParity"],
                      "sites": report["citySites"]}, indent=2))


if __name__ == "__main__":
    main()
