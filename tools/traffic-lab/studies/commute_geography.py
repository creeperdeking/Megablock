"""Compare employment geographies on the same closed Traffic Lab grid.

Run from anywhere with Python 3 and NumPy. The LA cases use the local preview
tiles if present. No network access, city edits or changes to the game.
"""
from pathlib import Path
import csv
import numpy as np


SIDE = 256
SPEED = 35
TAU = 15
KM = 0.768
TILES = Path(__file__).resolve().parents[2] / "la-preview/out/tiles.csv"


class Travel:
    """Convolve the map with travel weights, closed unless explicitly repeated."""

    def __init__(self, n=SIDE, speed=SPEED, *, repeat=False):
        self.n = n
        if repeat:
            # Add all copies out to 24 decay lengths in each direction.
            # A nearest-copy shortcut would drop distant jobs on small tiles.
            extent = int(np.ceil(24 * TAU * speed / (60 * KM)))
            i = np.arange(-extent, extent + 1)
            index = ((i[:, None] % n) * n + i % n).ravel()

            def fold(values):
                return np.bincount(index, weights=values.ravel(), minlength=n*n).reshape(n, n)
        else:
            # Zero padding prevents shortcuts between opposite map edges.
            i = np.arange(2 * n)
            i = np.minimum(i, 2 * n - i)

            def fold(values):
                return values

        t = np.hypot(i[:, None] * KM, i * KM) * 60 / speed
        weight = np.exp(-t / TAU)
        self.kernel = fold(weight)
        self.minute_weight = fold(weight * t)
        self.long_weight = fold(weight * (t > 45))
        self.reachable = fold((t <= 30).astype(float))
        self.spectrum = np.fft.rfft2(self.kernel)

    def spectrum_of(self, field):
        return np.fft.rfft2(field, s=self.kernel.shape)

    def access(self, field):
        return np.fft.irfft2(self.spectrum * self.spectrum_of(field))[:self.n, :self.n]

    def distribution(self, homes, jobs):
        # Aggregate trips by displacement without storing a home x job matrix.
        pairs = np.fft.irfft2(self.spectrum_of(homes).conj() * self.spectrum_of(jobs))
        trips = self.kernel * pairs
        assert abs(trips.sum() - 1) < 1e-8 and trips.min() > -1e-10
        return float((pairs * self.minute_weight).sum()), float((pairs * self.long_weight).sum())

    def match(self, residents, positions, ratio=None):
        """Return home and job factors for a unit mass of matched workers."""
        # Scale resident and job weights separately. With ratio=1 every job
        # must fill. With surplus jobs leave unconstrained employers unchanged.
        if ratio is not None and ratio < 1:
            raise ValueError("This experiment assumes at least one job per worker")
        workers = residents / np.sum(residents)
        capacity = positions / np.sum(positions)
        h = workers > 0
        j = capacity > 0
        a = np.zeros_like(workers)
        b = capacity.copy()
        for _ in range(1500):
            a[h] = workers[h] / self.access(b)[h]
            if ratio is None:
                break
            demand = self.access(a)[j]
            # At equal totals use ordinary iterative proportional fitting.
            # Otherwise a popular workplace loses appeal only until it fills.
            scale = ratio / demand
            if ratio > 1:
                scale = np.minimum(1, scale)
            updated = capacity[j] * scale
            error = np.max(np.abs(b[j] / updated - 1))
            if error < 1e-8:
                filled = b[j] * demand
                assert np.all(filled <= ratio * capacity[j] * (1 + 1e-8))
                assert abs(filled.sum() - 1) < 1e-8
                break
            b[j] = updated
        else:
            raise ArithmeticError(f"Balancing failed, maximum relative error {error}")
        return a, b

    def solve(self, residents, positions, ratio=None):
        return self.distribution(*self.match(residents, positions, ratio))


def towns(across, size, gap):
    """Equally sized, equally populated squares with empty land between."""
    span = across * size + (across - 1) * gap
    assert span <= SIDE
    offset = np.arange(SIDE) - (SIDE - span) // 2
    strip = (offset >= 0) & (offset < span) & (offset % (size + gap) < size)
    return np.outer(strip, strip)


def examples():
    yield "Whole map", np.ones((SIDE, SIDE))
    # Spread the same number of developed cells almost evenly over the square.
    axis = np.zeros(SIDE)
    axis[((np.arange(112) + .5) * SIDE / 112).astype(int)] = 1
    yield "Evenly spaced blocks", np.outer(axis, axis)
    yield "One square", towns(1, 112, 0)
    strip = np.zeros((SIDE, SIDE))
    strip[100:156, 16:240] = 1
    yield "Long strip", strip
    for gap in (8, 24, 48, 96):
        yield f"4 towns, {gap} block gap", towns(2, 56, gap)
    yield "16 towns, 40 block gap", towns(4, 28, 40)


def los_angeles():
    # Match the saved boundary map. The original source estimates are
    # independent of the historical drawing selected for each occupied tile.
    fields = np.zeros((3, SIDE, SIDE))
    with TILES.open(encoding="utf-8-sig", newline="") as stream:
        for tile in csv.DictReader(stream):
            if int(tile["design"]):
                fields[:, int(tile["y"]), int(tile["x"])] = 1, float(tile["residents"]), float(tile["jobs"])
    return fields


def check():
    # Compare both modes against explicit pair matrices on an irregular map.
    n = 7
    model = Travel(n)
    rng = np.random.default_rng(20261217)
    residents, jobs = rng.integers(0, 5, (2, n, n))
    y, x = np.indices((n, n)).reshape(2, -1)
    t = np.hypot(x[:, None] - x, y[:, None] - y) * KM * 60 / SPEED
    k = np.exp(-t / TAU)
    np.testing.assert_allclose(model.access(jobs).ravel(), k @ jobs.ravel(), atol=1e-11)
    r = residents.ravel() / residents.sum()
    c = jobs.ravel() / jobs.sum()
    for ratio in [None, 1]:
        flow = k * c
        flow *= (r / flow.sum(axis=1))[:, None]
        if ratio == 1:
            for _ in range(50):
                flow[:, c > 0] *= c[c > 0] / flow.sum(axis=0)[c > 0]
                flow[r > 0] *= (r[r > 0] / flow.sum(axis=1)[r > 0])[:, None]
            np.testing.assert_allclose(flow.sum(axis=0), c, atol=1e-10)
        np.testing.assert_allclose(model.solve(residents, jobs, ratio),
                                   [(flow * t).sum(), flow[t > 45].sum()], atol=1e-8)
    # Check the regular lab's finite map and its four-block job spacing.
    uniform = np.ones((70, 70))
    dots = np.zeros_like(uniform)
    dots[2::4, 2::4] = 1
    assert abs(Travel(70, 25).solve(uniform, dots, 1)[0] - 24.79558) < 1e-4

    # One home, two employers. With a surplus of 20%, the nearer employer
    # hires its full 60% and the farther one hires the other 40%.
    single = np.zeros((n, n))
    single[0, 0] = 1
    pair = single.copy()
    pair[-1, -1] = 1
    assert abs(model.solve(single, pair, 1.2)[0] - .4 * t[0, -1]) < 1e-6


def main():
    check()
    model = Travel()
    print(f"Direct travel {SPEED} km/h, {SIDE} x {SIDE} blocks, tau {TAU} min")
    print(f"{'Configuration':34} {'Uncapped':>11} {'Over 45':>9} {'1 job/worker':>13} {'Over 45':>9}")

    def compare(name, r, j):
        free, tail = model.solve(r, j)
        fixed, tail_fixed = model.solve(r, j, 1)
        print(f"{name:34} {free:11.4f} {tail:9.2%} {fixed:13.4f} {tail_fixed:9.2%}", flush=True)

    for name, mask in examples():
        if name != "Whole map":
            assert mask.sum() == 112**2
        compare(name, mask, mask)

    # Keep homes fixed and hold the total employment footprint at 256 blocks.
    homes = towns(1, 112, 0)
    for count, width in [(1, 16), (2, 8), (4, 4), (8, 2), (16, 1)]:
        centres = towns(count, width, 112 // count - width)
        assert centres.sum() == 256
        compare(f"{count**2} employment centres" if count > 1 else "One employment centre", homes, centres)

    # Each side of the gap has half of all workers. Only job weights move.
    homes = towns(2, 56, 24)
    for share in [.55, .60, .70, .80]:
        multiplier = np.where(np.arange(SIDE) < SIDE // 2, 1 - share, share)
        compare(f"4 towns, {share:.0%} jobs on right", homes, homes * multiplier)

    if not TILES.exists():
        print(f"Skipping LA. Generate {TILES} using tools/la-preview first.")
        return
    mask, people, jobs = los_angeles()
    print(f"LA {mask.sum():,.0f} blocks, {people.sum():,.0f} residents, {jobs.sum():,.0f} jobs")
    compare("LA equal residents and jobs", mask, mask)
    compare("LA imported residents only", people, mask)
    compare("LA imported jobs only", mask, jobs)
    compare("LA imported residents and jobs", people, jobs)
    print("LA sensitivity to spare jobs")
    for ratio in [1.05, 1.1, 1.2, 1.5, 2]:
        mean, tail = model.solve(people, jobs, ratio)
        print(f"{ratio:.2f} jobs per worker {mean:.4f} min, {tail:.2%} over 45 min", flush=True)


if __name__ == "__main__":
    main()
