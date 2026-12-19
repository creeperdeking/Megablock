"""Versioned city-form comparison. Run with --check to reproduce the saved results."""
import argparse
import json
from pathlib import Path

import numpy as np

from commute_geography import KM, TAU, Travel


OUTPUT = Path(__file__).with_name("city_forms.json")
INPUTS = OUTPUT.with_name("city_form_inputs.json")
SIZES = (64, 128, 256)
SPEEDS = (25, 35, 50)
HIRING = {"uncapped": None, "balanced": 1, "surplus": 1.2}
THRESHOLD = 30
FALLOFF = 15


def layouts(n):
    """Return pairs of (worker weights, job weights), in game block coordinates."""
    if n not in SIZES:
        raise ValueError(f"Unknown benchmark side {n}")
    centre = n // 2
    width = 3 * n // 16
    full = np.ones((n, n))
    strip = np.zeros_like(full)
    strip[centre - width // 2:centre + width // 2, :] = 1

    # Fill an exact area. Resolve tied radii by the longer coordinate
    # then rotate one quadrant so each quarter has the same population.
    y, x = np.indices((centre, centre)) + .5
    order = np.lexsort((np.maximum(x, y).ravel(), (x*x + y*y).ravel()))
    quarter = np.zeros_like(x)
    quarter.flat[order[:n * width // 4]] = 1
    disk = np.block([[np.rot90(quarter, 2), np.rot90(quarter)],
                     [np.rot90(quarter, 3), quarter]])

    def centres(offsets, side):
        jobs = np.zeros_like(full)
        for dx in offsets:
            for dy in offsets:
                left = centre + dx - side // 2
                top = centre + dy - side // 2
                jobs[top:top + side, left:left + side] = 1
        return jobs

    d = 7 * n // 64
    return {
        "linear": (strip, strip),
        "circular": (disk, disk),
        "polycentric": (disk, centres([-d, d], n // 32)),
        "monocentric": (disk, centres([0], n // 16)),
        "uniform": (full, full),
    }


def spans(mask):
    """Encode the actual occupied rectangles for the lab's footprint previews."""
    rectangles = []
    previous = {}
    for y, row in enumerate(mask):
        edges = np.flatnonzero(np.diff(row, prepend=0, append=0)).reshape(-1, 2)
        current = {}
        for start, end in edges.tolist():
            key = start, end
            if key in previous:
                rect = previous[key]
                rect[3] += 1
            else:
                rect = [start, y, end - start, 1]
                rectangles.append(rect)
            current[key] = rect
        previous = current
    return rectangles


def preview(cases):
    return {name: {"homes": spans(r), "jobs": [] if np.array_equal(r, j) else spans(j)}
            for name, (r, j) in cases.items()}


def nearby_jobs(model, jobs):
    # Each employment cell has equal weight in the reference layouts.
    # Round off FFT noise before checking for exactly zero reachable jobs.
    counts = np.fft.irfft2(model.spectrum_of(jobs) * np.fft.rfft2(model.reachable))
    return np.rint(counts[:model.n, :model.n])


def scenarios(model, homes, jobs):
    """Run the lab's single settlement pass on the starting residential footprint."""
    initial = homes.sum()
    nearby = nearby_jobs(model, jobs)
    home_access = model.access(homes)
    # Expected commute before competition. Repeated cities count the actual
    # travel time to every copy, including copies outside the starting tile.
    minutes = np.fft.irfft2(model.spectrum_of(jobs) * np.fft.rfft2(model.minute_weight))
    expected = np.divide(minutes[:model.n, :model.n], model.access(jobs),
                         out=np.zeros_like(homes), where=homes > 0)
    retention = np.exp(-np.maximum(0, expected - THRESHOLD) / FALLOFF)

    def record(residents, trips):
        mean, over45 = trips
        return {
            "minutes": round(mean, 5), "over45": round(over45, 7),
            "population": round(float(residents.sum() / initial), 7),
            "access": round(float(np.average(nearby, weights=residents) / jobs.sum()), 7),
            "noAccess": round(float(np.average(nearby == 0, weights=residents)), 7),
        }

    result = {}
    for rule, ratio in HIRING.items():
        a, b = model.match(homes, jobs, ratio)
        stats = {"fixed": record(homes, model.distribution(a, b))}
        # Each employer's actual hires choose homes with the same travel
        # weights. Demand above local capacity leaves without a second choice.
        hires = b * model.access(a)
        per_home = np.divide(hires, home_access, out=np.zeros_like(jobs), where=jobs > 0)
        demand = homes * initial * model.access(per_home)
        assert np.isclose(demand.sum(), initial)
        capped = np.clip(demand, 0, homes)
        for mode, residents in [("housing", capped), ("penalty", capped * retention)]:
            # match() normalises the population. Preserve the original job supply.
            remaining = residents.sum() / initial
            capacity = None if ratio is None else ratio / remaining
            stats[mode] = record(residents, model.solve(residents, jobs, capacity))
        result[rule] = stats
    return result


def measure(model, cases):
    return {name: scenarios(model, homes, jobs) for name, (homes, jobs) in cases.items()}


def continuous_control():
    # Fully developed plane, alternating 32-block districts. Shifting the
    # jobs by one district swaps high and low density without changing totals.
    y, x = np.indices((256, 256))
    homes = 1 + 8 * ((x // 32 + y // 32) % 2)
    model = Travel(256, 35, repeat=True)
    return {name: round(model.solve(homes, jobs, 1)[0], 5)
            for name, jobs in [("aligned", homes), ("shifted", np.roll(homes, 32, axis=1))]}


def inputs():
    """Only these settings and footprints are shipped to the browser."""
    return {"km": KM, "tau": TAU, "sizes": list(SIZES), "speeds": list(SPEEDS),
            "layouts": {str(n): preview(layouts(n)) for n in SIZES}}


def generate():
    # Keep the retired penalty runs reproducible in the v2 reference only.
    data = {"version": 2, **inputs(), "penalty": {"threshold": THRESHOLD, "falloff": FALLOFF}, "runs": []}
    for n in SIZES:
        cases = layouts(n)
        for speed in SPEEDS:
            row = {"side": n, "speed": speed}
            for repeat in (False, True):
                label = "repeated" if repeat else "closed"
                row[label] = measure(Travel(n, speed, repeat=repeat), cases)
                means = [f"{v['balanced']['fixed']['minutes']:.2f}" for v in row[label].values()]
                print(n, speed, label, *means, flush=True)
            data["runs"].append(row)
    data["continuous"] = continuous_control()
    print("Continuous city at 35 km/h:", data["continuous"])
    return data


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    mode = parser.add_mutually_exclusive_group(required=True)
    mode.add_argument("--check", action="store_true", help="compare with the versioned lab data")
    mode.add_argument("--write", action="store_true", help="refresh the lab data after reviewing changes")
    args = parser.parse_args()
    print("Side, km/h, boundary, fixed population mean minutes at one job per worker")
    print("Layout order:", ", ".join(layouts(SIZES[0])))
    for path, compute in [(INPUTS, inputs), (OUTPUT, generate)]:
        result = compute()
        if args.check:
            if result != json.loads(path.read_text(encoding="utf-8")):
                raise SystemExit(f"Generated data differs from {path.name}.")
            print(f"Reproduced {path.name}.")
        else:
            path.write_text(json.dumps(result, separators=(",", ":")) + "\n", encoding="utf-8")
