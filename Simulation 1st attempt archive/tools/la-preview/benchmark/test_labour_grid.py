import unittest

from labour_grid import axis, hierarchy, partitions, representatives, screen, np


class LabourGridTest(unittest.TestCase):
    def test_merge_requires_every_direction_and_never_chains(self):
        times = np.array([[0,600,601,30], [600,0,350,400],
                          [601,350,0,300], [np.inf,601,601,0.]])
        xy = np.array([[i*256,0] for i in range(4)])
        _, parts = next(partitions(times, xy, [1]))
        self.assertEqual(parts, [[0],[1,2],[3]])
        _, pair = next(partitions(times[:2,:2],xy[:2],[1]))
        self.assertEqual(pair, [[0,1]])
        self.assertEqual(representatives(pair, times, np.array([4,1]))[0],0)

    def test_nested_split_retains_eligible_subgroups(self):
        t = np.zeros((6,3,6))
        t[:2,1,2:] = [[5000,5100,5300,5401],[5050,5100,5300,np.inf]]
        cuts = [(3,[[0,1],[2,3],[4,5]]),(2,[[0,1],[2,3,4,5]])]
        result = hierarchy(t, np.array([1,1,0,0,0,0]), np.array([0,0,1,1,1,1]), cuts)
        self.assertEqual(result["fine_pairs"],6)
        for level in result["levels"]:
            self.assertEqual(level["units"],[3,3,3])
        # Without the fourth workplace, the wider range allows one merged group.
        result = hierarchy(t, np.array([1,1,0,0,0,0]), np.array([0,0,1,1,1,0]), cuts)
        self.assertEqual(result["levels"][-1]["units"],[2,1,1])

    def test_pooled_flow_can_exceed_budget_with_both_margins_preserved(self):
        t = np.zeros((4,3,4))
        t[:2,1,2:] = 1800
        t[:2,2,2:] = [[3600,4200],[3601,3300]]
        fine = axis([[0],[1],[2],[3]],np.arange(4))
        coarse = axis([[0,1],[2,3]],np.array([0,2]))
        skills = np.eye(5)[[2]*4]
        flow = np.zeros((4,4))
        flow[0,2], flow[1,3] = 10,20
        def trial(group):
            return screen(t,flow.sum(1),flow.sum(0),skills,skills,group,group,flow)
        exact, pooled = trial(fine), trial(coarse)
        self.assertEqual(exact["fine_pairs"],2)
        self.assertEqual(exact["redistributed_over"],0)
        self.assertEqual(exact["daily_mae"],0)
        self.assertEqual(pooled["mixed_groups"],1)
        self.assertEqual(pooled["exact_split_units"],2)
        self.assertEqual(pooled["invented_pct"],80)
        self.assertEqual(pooled["near_budget_flip_pct"],100*200/700)
        self.assertEqual(pooled["daily_mae"],200)
        self.assertAlmostEqual(pooled["redistributed_over"],40/3)
        self.assertEqual(pooled["fine_ineligible"],0)
        self.assertEqual(pooled["expanded_flow_pairs"],4)
        t[1,2,2] = np.inf
        self.assertAlmostEqual(trial(coarse)["redistributed_unknown"],20/3)


if __name__ == "__main__":
    unittest.main()
