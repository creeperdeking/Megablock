"""Summarize GP-174 runs. Each input directory contains one full three-repeat batch."""
import argparse
import csv
import json
from pathlib import Path
from statistics import median

CASES = ("local", "divided", "connected", "narrow", "wide", "long")
STARTS = ((100, False), (80, False), (60, False), (50, False), (40, False), (50, True))


def collect(folders):
    results = {}
    for name in CASES:
        for slot, (percent, late) in enumerate(STARTS):
            runs = [json.loads((folder / f"{name}-{slot}-{repeat}.json").read_text())
                    for folder in folders for repeat in range(3)]
            first = runs[0]
            for i, row in enumerate(runs):
                if (row["name"], row["percent"], row["late"], row["repeat"]) != (name, percent, late, i % 3):
                    raise ValueError(f"Wrong trial for {name} at slot {slot}")
                if row["hash"] != first["hash"] or row["result"] != first["result"]:
                    raise ValueError(f"Outcome or inputs changed between repeats for {name} at slot {slot}")
            r = first["result"]
            q = r["review"]
            if slot:
                base = results[name, 0]
                if first["hash"] != base["input"] or r["departures"] != base["departures"]:
                    raise ValueError(f"Input or departure mismatch for {name}")
                if late and r["offerHash"] != base["offers"]:
                    raise ValueError(f"Changed frozen offers for {name}")
            times = [x["Seconds"] for x in runs]
            results[name, slot] = dict(
                city=name, speed_pct=percent, after_offers=late, sites=r["sites"],
                median_s=median(times), **{f"run_{i+1}_s": v for i, v in enumerate(times)},
                median_bytes=median(x["Bytes"] for x in runs), updates=r["updates"], settled=r["Settled"],
                active_pairs=r["Active"], opening_pairs=r["Opening"], final_pairs=r["Final"],
                reopened_pairs=r["Reopened"], hires_on_reopened_pairs=r["Hires"],
                departures=r["departures"], workers=r["Workforce"], opening_hires=r["openingHires"],
                filled=q["Filled"], unmatched=r["unmatched"], unresolved=r["unresolved"], vacancies=r["vacancies"],
                outward_s=q["OutSeconds"], return_s=q["BackSeconds"], daily_s=q["MeanSeconds"],
                below_90=q["Below90"], above_90=q["Above90"], error_s=q["MeanAbsoluteError"],
                delay_h=r["delayHours"], pending=q["Pending"], held=q["Spillback"]["Held"],
                deferred=q["Deferred"], meter_residual=q["MeterResidual"], blocked=q["Spillback"]["BlockedRoads"],
                served=r["ServedVisits"], unmet=r["UnservedVisits"], road_denied=r["denied"],
                shopping_s=r["ShopSecondsPerDay"], crossing=r["crossing"] if name in ("divided", "connected") else "",
                west_hires=r["west"] if name in ("divided", "connected") else "",
                west_unmet=r["westUnmet"] if name in ("divided", "connected") else "",
                input=first["hash"], offers=r["offerHash"], outcome=first["digest"])
    return results


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folders", nargs="+", type=Path)
    parser.add_argument("--csv", type=Path)
    args = parser.parse_args()
    rows = collect(args.folders)
    if args.csv:
        with args.csv.open("w", newline="", encoding="utf-8") as file:
            writer = csv.DictWriter(file, fieldnames=list(rows["local", 0]), lineterminator="\n")
            writer.writeheader()
            writer.writerows(rows.values())
    print("speed late seconds updates settled  max_hiring_% max_served_% max_time_s  bridge_gain widening_gain")
    for slot, (percent, late) in enumerate(STARTS):
        trial = [rows[name, slot] for name in CASES]
        def change(key, relative=True):
            def delta(name):
                control = rows[name, 0][key]
                return abs(rows[name, slot][key] - control) * (100 / control if relative else 1)
            return max(map(delta, CASES))
        def gain(before, after):
            return rows[after, slot]["below_90"] - rows[before, slot]["below_90"]
        print(f"{percent:5} {int(late):4} {sum(r['median_s'] for r in trial):7.3f} "
              f"{sum(r['updates'] for r in trial):7} {sum(r['settled'] for r in trial):7} "
              f"{change('filled'):13.3f} {change('served'):12.3f} {change('daily_s', False):10.2f} "
              f"{gain('divided','connected'):12.2f} {gain('narrow','wide'):13.2f}")


if __name__ == "__main__":
    main()
