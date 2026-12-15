"""Report non-overlapping stage times from a --first-update benchmark log."""
import argparse
from pathlib import Path
import re


# Only disjoint scopes. For example, "updated market" already includes
# labour and shopping, so it must never be added here.
PHASES = (
    "route compilation", "labour market", "retail visit allocation",
    "shopping road checks", "congestion pricing", "route observations",
    "expectations and shopping costs", "work routes", "round audit",
)


def split_profile(path, phases=False, opening_only=False):
    raw = path.read_bytes()
    text = raw.decode("utf-16" if raw.startswith(b"\xff\xfe") else "utf-8-sig")
    parts = text.split("Incomplete turn profile")
    if len(parts) < 2 or "Opening stages before feedback" not in parts[0]:
        raise ValueError("No complete opening in this --first-update log")
    complete = len(parts) == 3 and "First feedback update audited at" in parts[1]
    if not opening_only and not complete and (len(parts) != 3 or "Incomplete turn at" not in parts[1]):
        raise ValueError("Missing second profile. Use --opening-only for interrupted runs.")

    def snapshot(part):
        self_times, inclusive = {}, {}
        for line in part.splitlines():
            match = re.fullmatch(r"\s*([\d.]+)\s+([\d.]+)\s+[\d.]+\s+[\d.]+\s+\d+\s+(.+)", line)
            if match:
                self_times[match[3]] = float(match[1])
                inclusive[match[3]] = float(match[2])
        if not phases:
            return self_times
        selected = {name: inclusive[name] for name in PHASES if name in inclusive}
        # Only the first feedback update builds the two sets of detours.
        if "work routes" in selected:
            detours = inclusive.get("outward detours", 0) + inclusive.get("return detours", 0)
            selected["initial work detours"] = detours
            selected["work routes"] -= detours
        remainder = sum(self_times.values()) - sum(selected.values())
        if remainder < -0.01:
            raise ValueError("Phase totals overlap")
        selected["Remaining work"] = remainder
        return selected

    opening = snapshot(parts[1])
    total = opening if opening_only else snapshot(parts[2])
    if "labour market" not in opening or (complete and not opening_only and "round audit" not in total):
        raise ValueError("Incomplete stage list")
    return complete, [(name, opening.get(name, 0), seconds-opening.get(name, 0)) for name, seconds in total.items()]


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("log", type=Path)
    parser.add_argument("--top", type=int, default=15)
    parser.add_argument("--phases", action="store_true", help="Group child stages into major simulation phases")
    parser.add_argument("--opening-only", action="store_true", help="Rank only the completed opening")
    args = parser.parse_args()
    complete, rows = split_profile(args.log, args.phases, args.opening_only)
    if args.top < 1:
        parser.error("--top must be positive")
    rows.sort(key=lambda r: r[1]+r[2], reverse=True)
    if args.opening_only:
        print("| Stage | Opening (s) |")
        print("| --- | ---: |")
    else:
        label = "First update" if complete else "Partial update"
        print(f"| Stage | Opening (s) | {label} (s) | Combined (s) |")
        print("| --- | ---: | ---: | ---: |")

    def report(name, opening, update):
        suffix = "" if args.opening_only else f" {update:.2f} | {opening+update:.2f} |"
        print(f"| {name} | {opening:.2f} |{suffix}")

    for row in rows[:args.top]:
        report(*row)
    for label, subset in [("Other stages", rows[args.top:]), ("Total", rows)]:
        if not subset:
            continue
        a = sum(r[1] for r in subset)
        b = sum(r[2] for r in subset)
        report(label, a, b)
