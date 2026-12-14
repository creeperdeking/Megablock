"""Crosswalk census blocks to Megablock's rotated 768 m grid, including split polygons."""
from fetch import D, regions
from pathlib import Path
import base64, json, sys
sys.path.insert(0,str(D/'lib'))
import numpy as np
from PIL import Image

g=json.load(open('tools/age-pyramid/src/metroGrid.json'))
N=256
assert g['columns']==g['rows']==N and g['meters']==768
height=np.frombuffer(base64.b64decode(g['elevations']),'<i2').reshape(N,N)
def xy(lon,lat):
    e=(lon-g['centerLon'])*g['lonScale']
    n=(lat-g['centerLat'])*g['latScale']
    return tuple(128+(e*g[t+'East']+n*g[t+'North'])/768**2 for t in ('col','row'))

def crosswalk():
    import pandas as pd, shapely as s
    from pyogrio.raw import read
    fields=['GEOID20','HOUSING20','POP20']
    meta,_,wkb,(codes,homes,people)=read(D/'tl_2024_06_tabblock20.shp',columns=fields,
                                          bbox=(-119.61,32.93,-116.58,35.44))
    assert list(meta['fields'])==fields
    jobs=pd.read_csv(D/'jobs.csv.gz',index_col='w_geocode')
    assert jobs.index.is_unique
    j=jobs.reindex(codes.astype(np.int64),fill_value=0)
    # O, R, I, S are broad proxies for building use. E.g. education and health go to services.
    groups=[[9,10,11,12,13,14],[7,17,18],[1,2,3,4,5,6,8],[15,16,19,20]]
    sectors=[j[[f'CNS{k:02}' for k in group]].sum(axis=1).to_numpy() for group in groups]
    assert np.array_equal(sum(sectors),j.C000.to_numpy())
    target=np.column_stack([people,homes,*sectors])
    used=target.sum(axis=1)>0
    shapes=s.transform(s.from_wkb(wkb[used]),xy,interleaved=False)
    target=target[used]
    selected=s.intersects(shapes,s.box(0,0,N,N))
    shapes=shapes[selected]
    target=target[selected]
    bad=~s.is_valid(shapes)
    shapes[bad]=s.make_valid(shapes[bad])
    print('Intersecting inhabited or employed Census blocks',len(shapes),'repaired',bad.sum(),flush=True)
    y,x=np.indices((N,N)).reshape(2,-1)
    tiles=s.box(x,y,x+1,y+1)
    b,t=s.STRtree(tiles).query(shapes)
    # Retain exact areas, including the portion of a border polygon outside the map.
    area=s.area(shapes)
    overlap=np.empty(len(b))
    for k in range(0,len(b),30000):
        r=slice(k,k+30000)
        overlap[r]=s.area(s.intersection(shapes[b[r]],tiles[t[r]]))
    use=overlap>0
    b,t,overlap=b[use],t[use],overlap[use]
    assert np.all(area>0)
    share=overlap/area[b]
    coverage=np.bincount(b,share,minlength=len(shapes))
    assert coverage.max()<1.000001
    split=np.where(np.bincount(b,minlength=len(shapes))>1)[0]
    print('Pieces',len(b),'split blocks',len(split),'target',np.round(coverage@target),flush=True)
    np.savez(D/'pieces.npz',b=b,t=t,share=share,coverage=coverage,target=target,
             split=split,geom=s.to_wkb(shapes[split]))

def samples():
    import shapely as s
    p=np.load(D/'pieces.npz',allow_pickle=True)
    b,t,share,coverage,target,split=[p[k] for k in ['b','t','share','coverage','target','split']]
    tree=s.STRtree(s.from_wkb(p['geom']))
    # Only use known solid class colours. Exclude ambiguous transparent boundary pixels.
    info=json.loads((D/'scaglayer.json').read_bytes())['drawingInfo']['renderer']['uniqueValueInfos']
    classes=['Single Family Residential','Rural Residential','Mobile Homes and Trailer Parks',
             'Multi-Family Residential','Mixed Residential','Mixed Residential and Commercial',
             'General Office','Commercial and Services','Industrial','Mixed Commercial and Industrial',
             'Education','Facilities','Transportation, Communications, and Utilities']
    lut=np.zeros(1<<24,dtype=np.uint8)
    for entry in info:
        if entry['value'] in classes:
            r,gc,bc,_=entry['symbol']['color']
            lut[r+256*gc+65536*bc]=1+classes.index(entry['value'])
    assert np.count_nonzero(lut)==len(classes)
    K=len(classes)+1
    counts=np.zeros((N*N,K))
    keys=b.astype('int64')*(N*N)+t
    order=np.argsort(keys)
    sorted_keys=keys[order]
    hits=np.zeros((len(t),2))
    for path,west,south in regions():
        im=np.asarray(Image.open(path).convert('RGBA'))
        rgb=im.view('<u4').reshape(1800,1800)
        kind=lut[rgb&0xffffff]
        v,u=np.nonzero((kind!=0)&(im[:,:,3]>=128))
        x,y=xy(west+(u+.5)/3000,south+(1799.5-v)/3000)
        keep=(x>=0)&(x<N)&(y>=0)&(y<N)
        x,y,c=x[keep],y[keep],kind[v[keep],u[keep]]
        tile=y.astype(int)*N+x.astype(int)
        counts+=np.bincount(tile*K+c,minlength=N*N*K).reshape(-1,K)
        for k in range(0,len(x),50000):
            r=slice(k,k+50000)
            a,idx=tree.query(s.points(x[r],y[r]),predicate='within')
            codes=split[idx].astype('int64')*(N*N)+tile[r][a]
            rows=order[np.searchsorted(sorted_keys,codes)]
            assert np.array_equal(keys[rows],codes)
            typ=c[r][a]
            np.add.at(hits[:,0],rows,typ<=6)
            np.add.at(hits[:,1],rows,typ>=6)
        print(path.name,len(x),flush=True)
    # For well sampled split blocks favour parcels of the right use. A small area
    # prior keeps parcels smaller than one pixel from being rounded out entirely.
    result=[]
    for col,values in enumerate((target[:,:2],target[:,2:])):
        total=np.bincount(b,hits[:,col],minlength=len(target))
        w=(hits[:,col]*coverage[b]+2*share)/(total[b]+2)
        assert np.allclose(np.bincount(b,w,minlength=len(target)),coverage)
        result.extend(np.bincount(t,w*v[b],minlength=N*N) for v in values.T)
        print('Weighted split blocks',col,np.sum((total>0)&(values.sum(axis=1)>0)))
    out=np.array(result).T
    assert np.allclose(out.sum(axis=0),coverage@target)
    np.savez(D/'tiles.npz',data=out,land=counts[:,1:],classes=classes)
    print(out.sum(axis=0),counts.sum(axis=0))

if __name__=='__main__':
    if 'sample' not in sys.argv: crosswalk()
    if 'crosswalk' not in sys.argv: samples()
