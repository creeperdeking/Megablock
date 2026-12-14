"""Read the two GP-133 arms. Usage: python decision_study.py RESULTS/metro"""
import json
import sys
from pathlib import Path


def load(directory, name):
    return json.loads((directory / (name + ".json")).read_text(encoding="utf-8"))


def within(row):
    m = row["measurement"]
    return m["Employed"] * m["Below90"]


def local(start, end):
    people = affected = homes = changed = unpriced = 0
    flips = [0, 0]
    for a, b in zip(start, end, strict=True):
        if b["Workers"]:
            people += b["Workers"]
            if abs(a["EmploymentRate"] - b["EmploymentRate"]) >= .03:
                affected += b["Workers"]
        if b["Occupied"] > 0:
            homes += b["Occupied"]
            x, y = a["LandValue"], b["LandValue"]
            if x is None or y is None:
                unpriced += b["Occupied"]
            elif x != y and abs(x - y) >= .05 * min(x, y):
                changed += b["Occupied"]
        for i, key in enumerate(("officeMargin", "retailMargin")):
            if a[key] is not None and b[key] is not None:
                flips[i] += (a[key] < 0) != (b[key] < 0)
    return (f"{affected / people:.1%} workers, {changed / homes:.1%} homes "
            f"({unpriced / homes:.1%} unpriced), {flips[0]} office and "
            f"{flips[1]} retail blocks change loss status")


def report(folder):
    arms = []
    parameters = None
    for name in ("Connected", "Divided"):
        directory = folder / name
        final = load(directory, "final")
        if final["hash"] != load(directory, "input")["hash"]:
            raise ValueError("Mismatched opening and close")
        if final.get("unlimited") or final.get("unlimitedSplits"):
            raise ValueError("Use commute_diagnostics.py for the isolated hiring experiment")
        policy = final["Parameters"]
        if (policy["Network"] != "Spillback" or not policy["Fractional"] or not policy["Evolve"]
                or not policy["ShoppingFeedback"] or policy["RoundLimit"] != 30):
            raise ValueError("This report requires the current developing method")
        if parameters is not None and parameters != policy:
            raise ValueError("The two arms used different parameters")
        parameters = policy
        n = len(final["Rounds"])
        rounds = [load(directory, f"round-{k}") for k in range(1, n + 1)]
        for k, row in enumerate(rounds, 1):
            if row["k"] != k or row["measurement"] != final["Rounds"][k-1]["Outcomes"]:
                raise ValueError(f"{name} round {k} does not match the final record")
        print(name, final["hash"], n, "rounds, settled", final["Settled"])
        print(f'{final["total"] - final["overhead"]:.2f} s excluding observer, '
              f'{final["total"]:.2f} s overall, {final["bytes"]:,} B allocated, '
              f'{final["peak"]:,} B process peak')
        print("Round | hires | under 90 | mean minutes | west to east | west below 90 | over 90 | unmet visits | positions at risk")
        last = n - n % 5
        for row in rounds:
            k = row["k"]
            if k % 5 and k <= n - 5:
                continue
            risk = row["growth"]["Business"]["AtRisk"] if row["growth"] else None
            m = row["measurement"]
            print(k, round(m["Employed"]), round(within(row)), round(m["MeanSeconds"]/60, 2),
                  round(row["west"]), round(row["westUnder"]), round(row["above"]), round(row["unserved"]),
                  round(risk) if risk is not None else "unsampled", sep=" | ")
            if k % 5 == 0 and k < last:
                print(f"  {k} vs {last}", local(load(directory, f"blocks-{k}"), load(directory, f"blocks-{last}")))
        arms.append(rounds)

    def difference(a, b):
        return [a["measurement"]["Employed"] - b["measurement"]["Employed"],
                within(a) - within(b), a["westUnder"] - b["westUnder"], b["unserved"] - a["unserved"]]

    print("Connected advantage | hires | under 90 | west under 90 | fewer unmet visits")
    for a, b in zip(*arms):
        print(a["k"], *map(round, difference(a, b)), sep=" | ")
    print("Independent stops", *map(round, difference(arms[0][-1], arms[1][-1])), sep=" | ")


if __name__ == "__main__":
    report(Path(sys.argv[1]))
