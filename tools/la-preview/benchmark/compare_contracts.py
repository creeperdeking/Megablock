"""Compare two completed GP-165 district logs, including Windows PowerShell output."""
from pathlib import Path
import json
import re
import sys


def read(path):
    data = Path(path).read_bytes()
    lines = data.decode("utf-16" if data.startswith(b"\xff\xfe") else "utf-8-sig").splitlines()

    def line(prefix):
        return next(x for x in lines if x.startswith(prefix))

    cells = {}
    for row in lines:
        if row.startswith("Local "):
            _, x, y, *values = row.split()
            cells[int(x), int(y)] = tuple(map(float, values))
    review = json.loads(line("Review ")[7:])
    metrics = {
        "seconds": float(re.search(r"in ([\d.]+)s", line("Completed turn "))[1]),
        "paid contracts": int(next(x.split()[0] for x in lines if x.endswith(" pay accepted slot contracts"))),
        "site pairs": int(line("Final site pairs ").split()[3].rstrip(",")),
        "unresolved": float(line("Final site pairs ").split("unresolved ")[1].split(",")[0]),
        **{k: review[k] for k in ("Filled", "Below90", "OutSeconds", "BackSeconds", "MeanSeconds", "UnmetShopping")},
    }
    return (line("City "), line("Isolated district ")), metrics, cells


if __name__ == "__main__":
    _, control, trial = sys.argv
    inputs, base, cells = read(control)
    other, sample, areas = read(trial)
    if inputs != other or not cells or cells.keys() != areas.keys():
        raise ValueError("Expected matched district inputs and cells")
    for key, old in base.items():
        new = sample[key]
        change = f"{new/old-1:+.2%}" if old else "n/a"
        print(f"{key:18} {old:15,.3f} {new:15,.3f} {change:>9}")
    for i, label in ((0, "resident hires"), (1, "jobs filled"), (3, "unmet + unresolved visits")):
        changes = {k: (areas[k][i]-v[i])/max(100, v[i]) for k, v in cells.items()}
        worst = max(changes, key=lambda k: abs(changes[k]))
        outside = sum(abs(v) > .03 for v in changes.values())
        print(f"{label}: largest change {changes[worst]:+.2%} at {worst}, {outside}/{len(cells)} outside 3%")
