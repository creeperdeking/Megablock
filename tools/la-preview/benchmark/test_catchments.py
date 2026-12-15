import unittest

import numpy as np

from catchments import FLOW, masks, summarize


class Catchments(unittest.TestCase):
    def test_running_time_only(self):
        # 200 fixed + 2600 running at half speed reaches exactly 5400 s.
        free = np.array([2800., 2800.5, 2800., np.inf])
        possible, priced = masks(np.array([1000., 1000., 1001., 1000.]), free - 1000, free, 200., 50)
        np.testing.assert_array_equal(possible, [True, False, True, False])
        np.testing.assert_array_equal(priced, [True, False, False, False])

    def test_lost_hires_and_tier_coverage(self):
        areas = [
            dict(X=0, Y=0, Side=1, workers=10, jobs=0, workerShare=1, jobShare=1,
                 skills=[.6, .4], requirements=[1, 0]),
            dict(X=1, Y=0, Side=1, workers=0, jobs=12, workerShare=1, jobShare=1,
                 skills=[1, 0], requirements=[0, 1])]
        free = np.array([[60., 1800.], [1500., 60.]])
        travel = np.stack((free, free, free.T), axis=1)
        flows = np.array([(0, 1, 4.)], dtype=FLOW)
        for speed, workers, jobs, kept in [(100, 6, 0, 1), (50, 10, 12, 0)]:
            row = summarize(travel, np.zeros(2), areas, flows, speed)
            self.assertEqual(row["isolated_workers"], workers)
            self.assertEqual(row["isolated_jobs"], jobs)
            self.assertEqual(row["kept_pairs"], kept)
            self.assertEqual(row["all_pairs"], 2 + 2 * kept)


if __name__ == "__main__":
    unittest.main()
