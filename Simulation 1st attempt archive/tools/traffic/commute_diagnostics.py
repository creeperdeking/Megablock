"""Phase 10D. Usage: python commute_diagnostics.py RESULTS/metro [BEFORE/metro]"""
import sys
from math import isclose
from pathlib import Path

from decision_study import load, within


def require_close(x, y):
    if not isclose(x, y, abs_tol=1e-4, rel_tol=1e-10):
        raise ValueError(f"Commute account mismatch {x} vs {y}")


def verify(reference, final, rows):
    # GP-133 prior runs omit cross-bank under-budget detail in some releases.
    prior = load(reference, "final")
    for key in ("hash", "Review", "Parameters", "growth", "Settled"):
        if prior[key] != final[key]:
            raise ValueError(f"Changed outcome {key}")
    for before, after in zip(prior["Rounds"], final["Rounds"], strict=True):
        if any(before[k] != after[k] for k in before if k != "Seconds"):
            raise ValueError("Changed feedback record")
    for row in rows:
        old = load(reference, f'round-{row["k"]}')
        for k in old.keys() - {"seconds", "bytes", "DemandSeconds", "ProfileSeconds"}:
            if row[k] != old[k]:
                raise ValueError(f'Changed {k} at round {row["k"]}')


def percent(x, total):
    return f"{x/total:.1%}" if total else "n/a"


def describe(label, group):
    bands, n = group["Bands"], group["Workers"]
    require_close(sum(bands), n)
    print(f"{label} ({n:,.0f})", *[f"{v:,.0f}" for v in bands], sep=" | ")


def combine(changes, key):
    return {"Workers": sum(c[key]["Workers"] for c in changes),
            "Bands": [sum(values) for values in zip(*(c[key]["Bands"] for c in changes), strict=True)]}


def read_arm(folder, reference=None):
    final = load(folder, "final")
    policy = final["Parameters"]
    if (policy["Network"] != "Spillback" or not policy["Fractional"] or not policy["Evolve"]
            or not policy["ShoppingFeedback"] or policy["RoundLimit"] != 30):
        raise ValueError("The study requires the developing fractional spillback method")
    opening = load(folder, "input")
    if opening["hash"] != final["hash"]:
        raise ValueError("Mismatched opening")
    for flag in ("unlimited", "unlimitedSplits"):
        if opening.get(flag, False) != final.get(flag, False):
            raise ValueError(f"Mismatched {flag}")
    n = len(final["Rounds"])
    rows = [load(folder, f"round-{k}") for k in range(1, n+1)]
    for k, row in enumerate(rows, 1):
        if row["k"] != k or row["measurement"] != final["Rounds"][k-1]["Outcomes"]:
            raise ValueError(f"Stale round {k}")
        obs = row["convergence"]["current"]
        require_close(obs["Total"], row["measurement"]["Employed"])
        require_close(obs["Above"]["Workers"], row["above"])
        require_close(obs["Below"]["Workers"], within(row))
    require_close(final["Review"]["Above90"], rows[-1]["above"])
    if reference:
        verify(reference, final, rows)
    return rows, final


def report(rows, final):
    print("Hiring ceiling", "off" if final.get("unlimited") else "90 min",
          "| Route split guard", "off" if final.get("unlimitedSplits") else "on")
    print(f'{len(rows)} rounds, settled {final["Settled"]}, observer '
          f'{final["overhead"]:.1f} s of {final["total"]:.1f} s')
    print("Round | over 90 | mean excess min | within 5 min above | above 105 | cross-bank over | unmet shopping")
    for row in rows:
        trace = row["convergence"]
        above = trace["current"]["Above"]
        m = above["MeanMinutes"]
        print(row["k"], round(above["Workers"]), round(m, 2) if m is not None else "n/a",
              round(sum(above["Bands"][:2])), round(sum(above["Bands"][4:])),
              round(trace["crossing"]["Above"]["Workers"]), round(row["unserved"]), sep=" | ")
    print("Final distance in minutes (upper bound inclusive) | 0–1 | 1–5 | 5–10 | 10–15 | 15–30 | >30")
    last = rows[-1]["convergence"]
    for key in ("Below", "Above"):
        describe(key, last["current"][key])
    print("Exactly 90", last["current"]["Equal"])
    if last["repricing"]["UpTo"]["Workers"]:
        source = 90 - last["repricing"]["UpFrom"]["MeanMinutes"]
        target = 90 + last["repricing"]["UpTo"]["MeanMinutes"]
        print(f"Mean upward revision across budget {source:.1f} to {target:.1f} min")
    print("Final assignments | below 90 | mean minutes | unserved shopping | queued | held")
    review = final["Review"]
    print(round(review["Filled"]), round(review["Below90"]), round(review["MeanSeconds"]/60, 2),
          round(review["UnmetShopping"]), round(review["Spillback"]["Queued"]),
          round(review["Spillback"]["Held"]), sep=" | ")
    describe("Expected distance below for upward revisions", last["repricing"]["UpFrom"])
    describe("Distance above after upward revisions", last["repricing"]["UpTo"])
    late = [r["convergence"] for r in rows if r["convergence"]["replay"]]
    if not late:
        print("No replay window before stopping")
        return
    print("Late transitions. Positive values add over-budget assignments.")
    print("Round | reroute | composition | work pressure | shopping pressure | retained up | retained down | added over | removed over")
    for row in rows:
        trace = row["convergence"]
        p = trace["replay"]
        if not p:
            continue
        t = trace["transition"]
        levels = [p[k] for k in ("previousAbove", "routeAbove", "compositionAbove", "workAbove", "finalAbove")]
        effects = [b-a for a, b in zip(levels, levels[1:])]
        require_close(sum(effects), t["retained"]["NetAbove"] + t["added"]["Above"]["Workers"]
                      - t["removed"]["Above"]["Workers"])
        print(row["k"], *map(round, effects), round(t["retained"]["UpTo"]["Workers"]),
              round(t["retained"]["DownTo"]["Workers"]), round(t["added"]["Above"]["Workers"]),
              round(t["removed"]["Above"]["Workers"]), sep=" | ")
    print("Gross crossings across late transitions, counting both directions")
    print("Each replay stage uses only retained mass. Interactions depend on stage order.")
    for key in ("routes", "work", "shops", "retained", "repricing"):
        if key == "retained":
            changes = [r["transition"][key] for r in late]
        elif key == "repricing":
            changes = [r[key] for r in late]
        else:
            changes = [r["replay"][key] for r in late]
        crossings = sum(c["Crossings"] for c in changes)
        near = sum(c["BothWithinFive"] for c in changes)
        far = sum(c["EitherBeyondFifteen"] for c in changes)
        label = "All workers, forecast to repricing" if key == "repricing" else key
        if key == "retained":
            describe("Before upward crossing", combine(changes, "UpFrom"))
            describe("After upward crossing", combine(changes, "UpTo"))
            describe("Before downward crossing", combine(changes, "DownFrom"))
            describe("After downward crossing", combine(changes, "DownTo"))
        print(f"{label} {crossings:,.0f}, both within 5 min {percent(near, crossings)}, "
              f"either beyond 15 min {percent(far, crossings)}")


def policies(directory):
    folders = ("district", "district-hiring-only", "district-unlimited")
    print("Map | policy | round | hires | under 90 | expected over | repriced over | mean min | "
          "unserved shopping | queued | held")
    for arm in ("Connected", "Divided"):
        baseline = None
        for index, name in enumerate(folders):
            rows, final = read_arm(directory / name / arm)
            flags = final["unlimited"], final["unlimitedSplits"]
            if flags != (index > 0, index == 2):
                raise ValueError(f"Incorrect rule in {name}")
            key = final["hash"], final["Parameters"]
            if baseline is not None and key != baseline:
                raise ValueError("Unmatched inputs")
            baseline = key
            review = final["Review"]
            print(arm, name, len(rows), round(review["Filled"]), round(review["Below90"]),
                  round(rows[-1]["convergence"]["expected"]["Above"]["Workers"]),
                  round(review["Above90"]), round(review["MeanSeconds"]/60, 2),
                  round(review["UnmetShopping"]), round(review["Spillback"]["Queued"]),
                  round(review["Spillback"]["Held"]), sep=" | ")


if __name__ == "__main__":
    if len(sys.argv) == 3 and sys.argv[1] == "--policies":
        policies(Path(sys.argv[2]))
    elif len(sys.argv) in (2, 3):
        for arm in ("Connected", "Divided"):
            print(arm)
            report(*read_arm(Path(sys.argv[1]) / arm, Path(sys.argv[2]) / arm if len(sys.argv) > 2 else None))
    else:
        sys.exit("Specify RESULTS/metro [BEFORE/metro] or --policies RESULTS")
