import unittest

import numpy as np
import pandas as pd

from area_profile import change, components, refined, tile_ids


class AreaProfileTests(unittest.TestCase):
    def test_change_incoming_turns_without_change_in_total(self):
        old = pd.DataFrame([(-1,0,0,8.), (0,1,0,5.), (0,2,0,3.), (3,-1,0,6.)],
                           columns=["start","end","kind","daily"])
        new = old.copy()
        new["daily"] = [8.,4.,4.,6.]
        active, delta, scale = change(old,new,4)
        np.testing.assert_array_equal(active,[True]*4)
        np.testing.assert_array_equal(delta,[2,1,1,0])
        np.testing.assert_array_equal(scale,[16,5,4,6])

    def test_changed_class_and_removed_arc(self):
        old = pd.DataFrame([(0,1,1,10.), (0,2,0,2.)],columns=["start","end","kind","daily"])
        new = old.iloc[:1].copy()
        new["kind"] = 2
        _, delta, _ = change(old,new,3)
        np.testing.assert_array_equal(delta,[22,20,2])

    def test_cycles_and_disconnected_roads(self):
        group = components(7,np.array([0,1,2,2,3,4,5]),np.array([1,2,1,3,4,5,3]))
        self.assertEqual(len(set(group)),4)
        self.assertEqual(group[1],group[2])
        self.assertEqual(group[3],group[5])
        self.assertNotEqual(group[0],group[1])
        self.assertNotEqual(group[6],group[0])

    def test_split_stops_at_boundary(self):
        m = pd.DataFrame([(10,0,520,0,0),(520,0,550,0,0),(3000,0,3600,0,1),(-1,0,0,0,0)],
                         columns=["x","y","u","v","keep"])
        u,v = refined(m,np.ones(4,dtype=bool))
        np.testing.assert_array_equal(u==v,[False,True,True,False])
        u,v = tile_ids(m,4096)
        np.testing.assert_array_equal(u==v,[True,True,True,False])


if __name__=="__main__":
    unittest.main()
