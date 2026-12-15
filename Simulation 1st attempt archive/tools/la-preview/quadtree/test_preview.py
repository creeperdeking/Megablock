import unittest
from preview import aggregate, decide, mean_residents, partition, quarter_key, subdivide, STOCKS


def cell(r, j, slot=0):
    return dict(r=r,j=j,slot=slot,times=[120]*16)


class QuadtreeTests(unittest.TestCase):
    def test_subdivision_is_strict_and_original_grid_is_unchanged(self):
        tile = cell(3200,7000)
        tiles = {257:tile}
        self.assertEqual([g['size'] for g in partition(tiles)], [1])
        tile['j'] += .125
        self.assertEqual([g['cells'] for g in partition(tiles,1)], [[257]])
        for maximum in (2,4):
            quarters = list(partition(tiles,maximum))
            self.assertEqual([(g['x'],g['y'],g['size']) for g in quarters],
                             [(1,1,.5),(1.5,1,.5),(1,1.5,.5),(1.5,1.5,.5)])
            self.assertEqual([g['cells'] for g in quarters],[[quarter_key(257,q)] for q in range(4)])

    def test_quarter_stocks_and_parent_identity(self):
        parent = dict(r=7001.5,j=4003.25,homes=3001.5,office=3999,commercial=1,industrial=1,
                      services=2,other=.25,key=257,id='stock',name='Design')
        times = [[60 if q==j else 45 for j in range(4)] for q in range(4)]
        children = list(subdivide(parent,times))
        self.assertEqual(len(children),4)
        for q,b in enumerate(children):
            self.assertEqual((b['id'],b['name'],b['parent'],b['slot']),('stock','Design',257,q))
            self.assertEqual(b['times'],times[q])
            for field in STOCKS:
                self.assertEqual(b[field]*4,parent[field])

    def test_strict_total_and_separate_inclusive_caps(self):
        for total,merge in [(1,True),(2048,True),(8192,True),(10199.99,True),(10200,False)]:
            self.assertEqual(not decide([cell(total/4,total/4,k) for k in (0,1)]),merge)
        self.assertFalse(decide([cell(3200,3200),cell(1,1)]))
        for large in [cell(3200.01,0),cell(0,3200.01)]:
            self.assertTrue(decide([large,cell(1,1)]))

    def test_partial_parent_can_contain_two_sparse_children(self):
        tiles = {0:cell(100,0), 771:cell(0,100,15)}
        parent, = partition(tiles)
        self.assertEqual((parent['size'],parent['cells']),(4,[0,771]))
        self.assertEqual([g['size'] for g in partition(tiles,2)],[1,1])

    def test_limit_is_inclusive_in_both_directions_for_every_pair(self):
        tiles = {i:cell(10,0,i) for i in range(4)}
        tiles[1]['times'][3] = 600
        tiles[3]['times'][1] = 600
        self.assertEqual([g['size'] for g in partition(tiles)],[4])
        for invalid in [600.001,None,float('inf')]:
            tiles[3]['times'][1] = invalid
            self.assertEqual([g['cells'] for g in partition(tiles)],[[0,1],[2,3]])

    def test_population_mean_includes_job_only_areas(self):
        self.assertEqual(mean_residents([cell(100,0),cell(0,200)]),50)
        self.assertIsNone(mean_residents([]))

    def test_reject_parent_but_keep_eligible_sibling_and_no_padding(self):
        tiles = {0:cell(1400,0),1:cell(800,0),3:cell(0,3500),4:cell(2000,400)}
        self.assertEqual([(g['size'],g['cells']) for g in partition(tiles)],[(2,[0,1]),(1,[3]),(1,[4])])

    def test_direction_access_and_disconnection(self):
        def tile(r,j,slot,times):
            return dict(r=r,j=j,slot=slot,times=times,homes=0,office=j,commercial=0,industrial=0,services=0,other=0)
        tiles = {0:tile(1500,0,0,[120,180]),1:tile(0,1500,1,[300,120])}
        def group():
            return aggregate(next(partition(tiles)),tiles)
        result = group()
        self.assertEqual((result['outward'],result['returnTime'],result['seconds']),(180,300,180))
        tiles[1]['times'][0] = None
        self.assertEqual([g['size'] for g in partition(tiles)],[1,1])
        self.assertIsNone(aggregate(dict(cells=[0,1]),tiles)['seconds'])


if __name__ == '__main__':
    unittest.main()
