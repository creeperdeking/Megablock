"""Run after the focused C# tests, from the project root. Only stdlib required."""
import gzip
import json
import hashlib
from pathlib import Path
from statistics import median

root = Path('.godot/focused-7d')
study = Path('.godot/study')
old = Path('.godot/study-7d-investigation-ed77af7')


def read(path):
    return json.loads(path.read_bytes())


def digest(path):
    with path.open('rb') as f:
        return hashlib.file_digest(f, 'sha256').hexdigest()


def save(name, value):
    (root / name).write_text(json.dumps(value, indent=2, allow_nan=False), encoding='utf8')


def episodes(rows, level):
    hits = [r[0] >= 107.52 * level / 100 for r in rows]
    return [[5*(a+1), 5*b] for a, b in zip(
        [i for i, hit in enumerate(hits) if hit and (not i or not hits[i-1])],
        [i for i in range(1, len(hits)+1) if hits[i-1] and (i == len(hits) or not hits[i])])]


def summarize(case):
    d = read(root / (case+'.json'))
    v = d.pop('result')
    rows = v.pop('rows')
    assert len(rows) == 8640 and d['id'] == case
    index = case.split('-')[1]
    model = {'A':'C4','B':'M','C':'C4','D':'M','fine0':'M'}.get(index,index.replace('fine','C'))
    return dict(**d, **v, model=model, peak=max(r[0] for r in rows), localPeak=max(r[3] for r in rows),
                focalTime=sum(r[4] for r in rows), lateTime=sum(r[4] for r in rows[6480:]),
                discharge=sum(r[1] for r in rows), bindingSteps=sum(r[5]-r[8]>1e-8 for r in rows),
                attemptedDenied=sum(r[5]-r[8] for r in rows),
                episodes={k:episodes(rows,k) for k in (25,50,75,90)}), rows


def overlay(site, curves):
    colors = ['#145781','#9e3310','#16806c','#7541aa']
    svg = ['<svg xmlns="http://www.w3.org/2000/svg" width="1040" height="960">',
           '<rect width="100%" height="100%" fill="white"/>',
           f'<text x="30" y="25">Link {site} · midnight to noon · 5 s intervals</text>']
    for i, case in enumerate(curves):
        svg.append(f'<text x="{500+i*120}" y="25" fill="{colors[i]}">{case}</text>')
    for j, (col, title) in enumerate([(0,'Inventory (veh)'),(1,'Discharge (veh/step)'),
                                       (3,'Local held (veh)'),(5,'Exit request (veh/step)'),(8,'Exit grant (veh/step)')]):
        y=190+180*j
        top=max(r[col] for rows in curves.values() for r in rows) or 1
        svg.append(f'<text x="20" y="{y-135}">{title} · scale 0–{top:.3f}</text>')
        for hour in range(0,13,2):
            x=40+80*hour
            svg.append(f'<path d="M{x} {y}v-125" stroke="#ddd"/><text x="{x-9}" y="{y+17}">{hour:02}:00</text>')
        for i,rows in enumerate(curves.values()):
            pts=' '.join(f'{40+(k+1)/9:.2f},{y-125*r[col]/top:.2f}' for k,r in enumerate(rows))
            svg.append(f'<polyline points="{pts}" fill="none" stroke="{colors[i]}" stroke-width="1.3" opacity=".8"/>')
    (root/f'{site}.svg').write_text('\n'.join(svg+['</svg>']),encoding='utf8')


def city():
    result={}
    for model in ('R0','Matched','L5','L10','L20'):
        samples=[]
        for path in sorted(study.glob(model+'-?.json')):
            d=read(path)
            if d['bins']!=144:
                continue
            assert d['hash']==manifest['City']
            samples.append(dict(file=path.name,sha=digest(path),slowest=max(d['physics']),
                                **{k:d[k] for k in ('elapsed','workingSet','EstimatedBytes','allocated',
                                    'demandSeconds','setup','PhysicsSeconds','StepSeconds','Total','Scheduled',
                                    'Arrivals','Road','Queued','Roundoff','Residual','peakQueue')}))
        result[model]=dict(samples=samples,median=median(s['elapsed'] for s in samples),
                           seriesHash=digest(study/(model+'-1.gz')))
    save('city-benchmark-summary.json',result)


manifest=read(old/'manifest.json')
headers={}
for name in ('Matched','L5'):
    with gzip.open(root/(name+'.gz')) as f:
        headers[name]=json.loads(f.readline())
    headers[name]['sha256']=digest(root/(name+'.gz'))
    assert headers[name]['City']==manifest['inputHashes'][0]['sha256']
manifest={'City':headers['Matched']['City'],'tapes':headers,'geometry':manifest['geometrySha256'],
          'schedule':manifest['staticAssignmentAndSignalScheduleSha256'],
          'windowSeconds':[0,43200],'columns':['stock','discharge','entry','held','roadSeconds',
              'exitRequest','exitSupply','outsideCompetition','exitGrant'],
          'byRoad':['roadSeconds','peak','entry','discharge']}
city()


def temporal(model):
    with gzip.open(study/(model+'-1.gz')) as f:
        d=json.load(f)
    stats=read(study/(model+'-1.json'))
    assert stats['bins']==144
    return d,stats


ref,base=temporal('L5')
screen={}
for model in ['L10','L20']:
    d,stats=temporal(model)
    indices=range(0,len(d['End']),144)
    misses=[]
    access=[]
    for i in indices:
        a,b=[max(case['End'][i:i+144]) for case in (ref,d)]
        if abs(a-b)>max(5,.1*a):
            misses.append([i//144,a,b])
        a,b=[max(case['Queue'][i:i+144]) for case in (ref,d)]
        if b-a>max(5,.2*a):
            access.append([i//144,a,b])
    screen[model]=dict(peakFlags=misses,accessLinkFlagsAtBinEnds=access,
        allFlowL1=sum(abs(a-b) for a,b in zip(ref['Out'],d['Out']))/sum(ref['Out']),
        totalTimeChange=stats['Total']['TotalSeconds']/base['Total']['TotalSeconds']-1,
        waitChange=stats['Total']['QueueVehicleSeconds']/base['Total']['QueueVehicleSeconds']-1,
        addedWaitSecondsPerServed=(stats['Total']['QueueVehicleSeconds']-base['Total']['QueueVehicleSeconds'])/base['Scheduled'],
        finalChange=stats['Arrivals']-base['Arrivals'])
save('step-screen.json',screen)

native, crossed, fine, interventions = {}, {}, {}, {}
for site,header in zip((1771,636),headers['Matched']['sites']):
    path=root/'sites'/str(site)
    path.mkdir(parents=True,exist_ok=True)
    save(f'sites/{site}/site-manifest.json',dict(**header, focal=site, **manifest,
          ownership='Signal internal. External requests after service. Exit supply before competition. Local sources persistent.'))
    data, curves = {}, {}
    for case in 'ABCD':
        data[case],curves[case]=summarize(f'{site}-{case}')
    for k in 'AD':
        assert data[k]['firstError']==-1 and data[k]['allocatorError']<1e-9
        native[data[k]['id']]=data[k]
    overlay(site,curves)
    contrasts={}
    for metric in ('focalTime','lateTime','roadTime','wait','peak','discharge','completed','escaped'):
        a,b,c,d=[data[k][metric] for k in 'ABCD']
        contrasts[metric]=dict(B_A=b-a,D_C=d-c,C_A=c-a,D_B=d-b,interaction=d-c-b+a)
    first={}
    for j,key in enumerate(manifest['columns']):
        first[key]=next((5*(i+1) for i,(a,d) in enumerate(zip(curves['A'],curves['D'])) if abs(a[j]-d[j])>.01),None)
    crossed[site]=dict(cases=data,contrasts=contrasts,firstEndpointOver001=first)
    refine={}
    prev=None
    for count in (4,8,16,0):
        v,rows=summarize(f'{site}-fine{count}')
        if prev is not None:
            v['changeFromPrevious']={manifest['columns'][j]:sum(abs(a[j]-b[j]) for a,b in zip(rows,prev))
                                     for j in (0,1,3,4)}
        prev=rows
        refine[count]=v
    fine[site]=refine
    for model,k in zip(('C4','M'),'AB' if site==1771 else 'CD'):
        base,rows=summarize(f'{site}-{model}-restore')
        assert rows==curves[k]
        lift,_=summarize(f'{site}-{model}-lift')
        interventions[base['id']]=dict(base=base,lift=lift,restoredExactly=True)

for name,values in [('native-replay-checks',native),('crossed-replay-metrics',crossed),
                    ('refinement-metrics',fine),('interventions',interventions)]:
    save(name+'.json',values)
save('manifest.json',dict(**manifest, hashes={p.name:digest(p) for p in root.glob('*.json') if p.name!='manifest.json'},
     code={str(p.as_posix()):digest(p) for folder,pattern in [('tests','*.cs'),('src/Model','*.cs'),('tools/traffic','*.py')]
           for p in Path(folder).glob(pattern)}))
