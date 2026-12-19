"""Audit the closed 256-block city at 35 km/h and one job per initial worker.

The benchmark uses fractional workers. Here one unit is the initial workforce
of a housing block. Each of the 256 workplace blocks can hire 48 such units.
"""
import numpy as np

from city_forms import KM, layouts


def audit():
    homes, jobs = layouts(256)["monocentric"]
    offsets = (np.argwhere(homes) + .5 - 128) * KM
    downtown = (np.argwhere(jobs) + .5 - 128) * KM
    radius = np.linalg.norm(offsets, axis=1)
    times = np.linalg.norm(offsets[:, None] - downtown, axis=2) * 60 / 35
    n, m = times.shape
    capacity = n // m
    assert n == capacity * m
    nearest = times.min(axis=1)
    print(f"Equivalent city radius {KM * np.sqrt(n / np.pi):.2f} km")
    print(f"Within 30 min of any job {np.mean(nearest <= 30):.2%}")
    print(f"Mean to nearest job from all homes, ignoring capacities {nearest.mean():.2f} min")

    # Independent direct sums. All positions fill initially. For these
    # specific settlements no workplace reaches capacity on the second pass.
    compact = radius <= 35
    for tau in (15, 9.4):
        attraction = np.exp(-times / tau)
        demand = (capacity * attraction / attraction.sum(axis=0)).sum(axis=1)
        assert np.isclose(demand.sum(), n)
        residents = np.minimum(1, demand)
        shares = attraction / attraction.sum(axis=1, keepdims=True)

        def commute(population):
            trips = shares * population[:, None]
            assert trips.sum(axis=0).max() <= capacity
            return np.average(times, weights=trips)

        print(f"τ = {tau} min, retained {residents.mean():.2%}, mean {commute(residents):.3f} min")
        print(f"Inside 20 km, demand {demand[radius < 20].sum()/n:.2%}, capacity {np.mean(radius < 20):.2%}")
        print(f"With all homes inside 35 km occupied, same job choice {commute(compact):.2f} min")

    # Feasibility check only. Fill homes to 35 km and offer outer workers
    # the nearest vacancy first. Everyone has exactly one job.
    occupied = np.flatnonzero(compact)
    order = occupied[np.argsort(-radius[occupied], kind="stable")]
    vacancies = np.full(m, capacity)
    trips = []
    for i in order:
        j = np.argmin(np.where(vacancies > 0, times[i], np.inf))
        assert vacancies[j] > 0
        vacancies[j] -= 1
        trips.append(times[i, j])
    assert np.mean(trips) <= 30
    print(f"Nearest vacancy, outside first {compact.mean():.2%} retained, {np.mean(trips):.3f} min")

    # Triangle inequality. Each trip is at least home radius minus job
    # radius. Even the innermost homes and outermost vacancies must fit the
    # budget. Interpolate the last unit since workers are divisible.
    job_radii = np.repeat(np.sort(np.linalg.norm(downtown, axis=1))[::-1], capacity)
    excess = (np.sort(radius) - job_radii) * 60 / 35 - 30
    balance = np.cumsum(excess)
    k = np.flatnonzero(balance > 0)[0]
    upper = (k - balance[k-1] / excess[k]) / n
    assert compact.mean() <= upper
    print(f"Upper bound at a 30 min average {upper:.3%} retained")


if __name__ == "__main__":
    audit()
