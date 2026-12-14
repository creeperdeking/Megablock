"""Preview the current LA save. Run from the repository root after Routes.csproj."""
import base64
import csv
import hashlib
import io
import json
import math
from pathlib import Path
import sys

HERE = Path(__file__).resolve().parent
OUT = HERE.parent / 'out'
SAVE = Path('data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json')
SECTORS = ['office', 'commercial', 'industrial', 'services', 'other']
COLORS = {0.5:'#d62060', 1:'#525990', 2:'#009586', 4:'#e58125'}
HIGH, CAP, MAX_SECONDS = 10200, 3200, 600
STOCKS = ('r', 'j', 'homes', *SECTORS)
GRID_CELLS = 256**2


def key(x, y):
    return y*256+x


def quarter_key(parent, q):
    return GRID_CELLS + 4*parent + q


def subdivide(parent, matrix):
    """Keep the original design and stock ID. Use exact fractional stocks."""
    for q, times in enumerate(matrix):
        yield dict(parent=parent['key'], slot=q, times=times, id=parent['id'], name=parent['name'],
                   **{field:parent[field]/4 for field in STOCKS})


def decide(members):
    if len(members) < 2:
        return 'Only one placed block'
    if any(max(b['r'], b['j']) > CAP for b in members):
        return 'Local cap exceeded'
    total = math.fsum(b['r']+b['j'] for b in members)
    if total >= HIGH:
        return 'At or above maximum'
    # Test every ordered pair. Neither an average nor a short return can
    # compensate for a long or missing outward route.
    for a in members:
        for b in members:
            if a is b:
                continue
            t = a['times'][b['slot']]
            if t is None or not math.isfinite(t) or t < 0:
                return 'Missing free-flow route'
            if t > MAX_SECONDS:
                return f'Free-flow trip exceeds {MAX_SECONDS//60} min'
    return ''


def partition(tiles, maximum=4):
    # Test the whole parent, including sparse quadrants that could not merge alone.
    def visit(x, y, size, reasons):
        cells = [key(i,j) for j in range(y,y+size) for i in range(x,x+size) if key(i,j) in tiles]
        if not cells:
            return
        if size > 1:
            why = decide([tiles[k] for k in cells])
            if why:
                half = size//2
                for dy in (0, half):
                    for dx in (0, half):
                        yield from visit(x+dx, y+dy, half, reasons+[f'{size}×{size} · {why}'])
                return
        if size==1 and maximum>1 and tiles[cells[0]]['r']+tiles[cells[0]]['j']>HIGH:
            for q in range(4):
                yield dict(x=x+(q%2)/2, y=y+(q//2)/2, size=.5,
                           cells=[quarter_key(cells[0],q)], reasons=reasons)
            return
        yield dict(x=x, y=y, size=size, cells=cells, reasons=reasons)

    for y in range(0,256,maximum):
        for x in range(0,256,maximum):
            yield from visit(x,y,maximum,[])


def aggregate(group, tiles):
    members = [tiles[k] for k in group['cells']]
    for field in STOCKS:
        group[field] = math.fsum(b[field] for b in members)
    # Activity-weighted internal displacement, in both directions. Keep a
    # separate home-to-job diagnostic, including the original same-tile time.
    mass = elapsed = work = out = back = 0.
    missing = 0
    longest = 0.
    for a in members:
        for b in members:
            t = a['times'][b['slot']]
            ret = b['times'][a['slot']]
            if t is None or ret is None:
                missing += 1
                continue
            longest = max(longest, t)
            w = (a['r']+a['j'])*(b['r']+b['j'])
            mass += w
            elapsed += t*w
            w = a['r']*b['j']
            work += w
            out += t*w
            back += ret*w
    group.update(seconds=elapsed/mass if mass and not missing else None,
                 outward=out/work if work and not missing else None,
                 returnTime=back/work if work and not missing else None,
                 longest=longest if not missing else None, missing=missing)
    return group


def mean_residents(groups):
    return math.fsum(g['r'] for g in groups)/len(groups) if groups else None


def stats(groups):
    counts = []
    for side in COLORS:
        rows = [g for g in groups if g['size']==side]
        timed = [g for g in rows if g['seconds'] is not None]
        counts.append(dict(side=side, count=len(rows), blocks=len(rows)//4 if side==.5 else sum(len(g['cells']) for g in rows),
                           partial=sum(len(g['cells'])<side**2 for g in rows),
                           residents=math.fsum(g['r'] for g in rows), jobs=math.fsum(g['j'] for g in rows),
                           meanResidents=mean_residents(rows),
                           mean=math.fsum(g['seconds'] for g in timed)/len(timed) if timed else None))
    return counts


def generate():
    data = SAVE.read_bytes()
    city = json.loads(data)
    routes = json.loads((OUT/'quad-routes.json').read_bytes())
    if routes['hash'] != hashlib.sha256(data).hexdigest().upper() or routes.get('splitAbove') != HIGH:
        raise ValueError('Save or subdivision rule changed. Rebuild routes first.')
    designs = {}
    for p in Path('data/templates').glob('*.json'):
        t = json.loads(p.read_bytes())
        designs[t['id']] = t['name']
    tiles, children = {}, {}
    for i,(p, times) in enumerate(zip(city['placements'],routes['times'],strict=True)):
        x, y = p['x']//256, p['y']//256
        s = p['stock']
        jobs = {k:s['activeJobs'].get(k,0) for k in SECTORS}
        if not (0<=x<256 and 0<=y<256) or key(x,y) in tiles:
            raise ValueError('Expected unique placements in the LA grid')
        k = key(x,y)
        slot = x%4+4*(y%4)
        matrix = routes['quarters'].get(str(i))
        if (matrix is not None) != (s['residents']+math.fsum(jobs.values())>HIGH):
            raise ValueError(f'Inconsistent subdivision at {x},{y}')
        if matrix is not None:
            times = [None]*16
            times[slot] = city['traffic']['intrablockSeconds']
        tiles[k] = dict(key=k, r=s['residents'], j=math.fsum(jobs.values()), homes=s.get('zonedHomes',0),
                        **jobs, name=designs[p['templateId']], id=s['id'], slot=slot, times=times)
        if matrix is not None:
            for child in subdivide(tiles[k],matrix):
                children[quarter_key(k,child['slot'])] = child
    sources = tiles | children
    scenarios = {}
    for maximum in (1,2,4):
        rows = [aggregate(g,sources) for g in partition(tiles,maximum)]
        expected = set(tiles)
        if maximum>1:
            expected.difference_update(b['parent'] for b in children.values())
            expected.update(children)
        assert sorted(k for g in rows for k in g['cells']) == sorted(expected)
        for field in STOCKS:
            assert math.isclose(math.fsum(g[field] for g in rows), math.fsum(b[field] for b in tiles.values()),
                                rel_tol=0, abs_tol=1e-7)
        merged = [g for g in rows if g['size']>1]
        scenarios[maximum] = dict(groups=rows, counts=stats(rows), meanResidents=mean_residents(rows),
                                  mergedMean=mean_residents(merged), mergedCount=len(merged))
        print(maximum, len(rows), scenarios[maximum]['counts'], 'merged mean', mean_residents(merged))
    net = city['infrastructure']
    nodes = {a['id']:[a['x']/256,a['y']/256] for a in net['nodes']}
    lines = {kind:[nodes[e['from']]+nodes[e['to']] for e in net['edges'] if e['kind']==kind]
             for kind in ('Highway','SurfaceRoad')}
    for kind in ('borders','streets'):
        lines[kind] = [[x/256,y/256,u/256,v/256,n] for x,y,u,v,n in routes[kind]]
    lines['exits'] = [[e['x']/256,e['y']/256] for e in net['exits']]
    return dict(tiles=sources, scenarios=scenarios, lines=lines, nodes=routes['nodes'], links=routes['links'],
                colors=COLORS, sectors=SECTORS, baseline=city['traffic']['intrablockSeconds'],
                maxSeconds=MAX_SECONDS, high=HIGH, cap=CAP, hash=routes['hash'])


def write_csv(d):
    fields = ['x','y','size','r','homes','j',*SECTORS,'seconds','outward','returnTime','longest','missing']
    with (OUT/'quadtree.csv').open('w',newline='',encoding='utf8') as f:
        writer = csv.writer(f)
        writer.writerow([*fields,'placed','member_stock_ids','quarter'])
        for g in d['scenarios'][4]['groups']:
            members = [d['tiles'][k] for k in g['cells']]
            quarter = members[0]['slot']+1 if g['size']==.5 else ''
            writer.writerow([*(g[k] for k in fields),len(members),' '.join(b['id'] for b in members),quarter])


if __name__ == '__main__':
    sys.path[:0] = [str(HERE.parent), '.godot/la-inputs/lib']
    from basemap import make_base, places
    from poster import render
    d = generate()
    write_csv(d)
    image = make_base()
    render(d, image, places, OUT/'quadtree.png')
    buf = io.BytesIO()
    image.save(buf,format='PNG')
    d.update(base=base64.b64encode(buf.getvalue()).decode(), places=places)
    html = (HERE/'index.html.in').read_text(encoding='utf8')
    payload = json.dumps(d, separators=(',',':'), allow_nan=False).replace('<',r'\u003c')
    (OUT/'quadtree.html').write_text(html.replace('/*DATA*/',payload),encoding='utf8')
