"""Numerical checks for the closed and repeated city-form benchmarks."""
import unittest
import numpy as np

from city_forms import SIZES, layouts, nearby_jobs, scenarios, spans
from commute_geography import KM, TAU, Travel, check


class FormTests(unittest.TestCase):
    def test_closed_allocation(self):
        check()  # Explicit small matrix, two-employer limit, 70 x 70 lab regression.

    def test_layouts_and_previews(self):
        for n in SIZES:
            cases = layouts(n)
            for name, (homes, jobs) in cases.items():
                with self.subTest(n=n, name=name):
                    area = n*n if name == "uniform" else 3*n*n // 16
                    self.assertEqual(homes.sum(), area)
                    if name in ("polycentric", "monocentric"):
                        np.testing.assert_array_equal(homes, cases["circular"][0])
                        self.assertEqual(jobs.sum(), n*n // 256)
                        self.assertEqual(len(spans(jobs)), 4 if name == "polycentric" else 1)
                        self.assertTrue(np.all(jobs <= homes))
                    else:
                        np.testing.assert_array_equal(homes, jobs)
                    for mask in (homes, jobs):
                        if name != "linear":
                            np.testing.assert_array_equal(mask, np.rot90(mask))
                        drawn = np.zeros_like(mask)
                        for x, y, width, height in spans(mask):
                            drawn[y:y+height, x:x+width] += 1
                        np.testing.assert_array_equal(drawn, mask)

    def test_every_copy_has_its_own_travel_time(self):
        # One home and one employer per tile, near opposite edges. Sum copies
        # directly for a check independent of both convolution and folding.
        n = 16
        homes, jobs = np.zeros((2, n, n))
        homes[0, 0] = jobs[2, -1] = 1
        offsets = np.arange(-32, 33) * n
        t = np.hypot(offsets[:, None] + 2, offsets + n - 1) * KM * 60 / 35
        w = np.exp(-t / TAU)
        expected = np.average(t, weights=w), np.average(t > 45, weights=w)
        for repeated in (True, False):
            model = Travel(n, repeat=repeated)
            nearby = nearby_jobs(model, jobs)[0, 0]
            if repeated:
                np.testing.assert_allclose(model.solve(homes, jobs, 1), expected, atol=1e-6)
                self.assertEqual(nearby, np.sum(t <= 30))
            else:
                self.assertAlmostEqual(model.solve(homes, jobs, 1)[0], t[32, 32])
                self.assertEqual(nearby, 1)

    def test_shortcut_across_edge_only_in_repeated_region(self):
        homes, jobs = np.zeros((2, 64, 64))
        homes[0, 0] = jobs[0, -1] = 1
        closed, repeated = Travel(64), Travel(64, repeat=True)
        self.assertEqual(nearby_jobs(closed, jobs)[0, 0], 0)
        self.assertEqual(nearby_jobs(repeated, jobs)[0, 0], 1)

    def test_settlement_matches_interactive_lab(self):
        # Default 70 x 70 Settlement view with one 17 x 17 job cluster.
        homes = np.ones((70, 70))
        jobs = np.zeros_like(homes)
        jobs[26:43, 26:43] = 1
        results = scenarios(Travel(70, 25), homes, jobs)["surplus"]
        for mode, population, minutes in [("housing", .548511, 34.64728),
                                          ("penalty", .374870, 28.12030)]:
            self.assertAlmostEqual(results[mode]["population"], population, delta=1e-6)
            self.assertAlmostEqual(results[mode]["minutes"], minutes, delta=1e-4)

    def test_final_match_preserves_original_job_capacity(self):
        class CaptureRatios(Travel):
            def match(self, residents, positions, ratio=None):
                matches.append((residents.sum(), ratio))
                return super().match(residents, positions, ratio)

        matches = []
        homes, jobs = layouts(64)["monocentric"]
        scenarios(CaptureRatios(64), homes, jobs)
        self.assertEqual(len(matches), 9)
        for i, (population, ratio) in enumerate(matches):
            if i < 3:
                self.assertIsNone(ratio)
            else:
                self.assertAlmostEqual(population * ratio, homes.sum() * (1 if i < 6 else 1.2))

    def test_reference_dimensions(self):
        model = Travel(256, repeat=True)
        plane = np.ones((256, 256))
        line = np.zeros_like(plane)
        line[128, :] = 1
        # The lattice and the distant copies of the line introduce small errors.
        self.assertAlmostEqual(model.solve(plane, plane)[0], 2 * TAU, delta=.01)
        self.assertAlmostEqual(model.solve(line, line)[0], TAU, delta=.05)


if __name__ == "__main__":
    unittest.main()
