"""Evaluate the existing LA templates against housing, activity and local form."""
from overlay import D, N, height, g
from pathlib import Path
import numpy as np
import pandas as pd

OUT=Path('tools/la-preview/out')
OUT.mkdir(exist_ok=True)
names=['Empty','Hillside','Large Lots','Tracts','Local Mix','Small Lots','Walk-ups','Mid-rises',
       'Urban Mix','Shop Strip','Mall','Industry','Office Park','Office Hub','Downtown',
       'Main Street','Workshop District','Boulevard Center']
colors=['#e7e6db','#b3cd83','#76bf8b','#31a983','#e9b341','#187967','#3997d0','#254886',
        '#a04d9a','#f08043','#cf3349','#79609e','#a88762','#8b4637','#401f33',
        '#00b9c9','#453790','#e04887']
# Approximate game library capacities, rounded to the nearest dwelling or position.
H=np.array([0,249,442,883,700,1276,2005,4383,3080,465,0,0,36,397,1389,1271,794,4395])
J=np.array([0,0,0,0,345,137,119,399,1433,1093,1788,1764,5405,16437,31564,999,3754,5114])
mix=np.array([[0,0,0,0]]*4+[[0,100,0,244],[0,137,0,0],[0,119,0,0],[399,0,0,0],
    [795,530,0,108],[0,1093,0,0],[0,1788,0,0],[0,0,1764,0],[5004,401,0,0],
    [15124,1313,0,0],[29963,1326,0,276],[183,221,236,359],[777,258,1778,941],
    [1969,1241,0,1903]],float)
mix/=np.maximum(1,mix.sum(axis=1,keepdims=True))
tiles=np.load(D/'tiles.npz')
data,land=tiles['data'],tiles['land']
pop,home=data[:,:2].T
sectors=data[:,2:]
jobs=sectors.sum(axis=1)
multifamily=(land[:,3]+.5*land[:,4:6].sum(axis=1)+3)/(land[:,:6].sum(axis=1)+6)
workland=land[:,6:12].sum(axis=1)
industry=(land[:,8]+.5*land[:,9]+1)/(workland+4)
office=(land[:,6]+.25*land[:,9]+1)/(workland+4)
retail=(land[:,7]+.25*land[:,9]+1)/(workland+4)
service=(land[:,10]+land[:,11]+1)/(workland+4)
gradient=np.hypot(*np.gradient(height.astype(float))).ravel()
hilly=np.clip((gradient-22)/65,0,1)
thresholds=[0,50,100,150,200,250,300,400,500]
def retained(n):
    return ((pop>=n)|(jobs>=n/2))&((pop+jobs)>0)

def original_fit():
    # Ignore tiny house/job counts when deciding which side of a mixed tile dominates.
    demand=2*home+jobs+100
    housing=(2*home+30)/demand
    work=(jobs+30)/demand
    dwelling_mix=np.array([0,.02,.02,.05,.22,.21,.92,.99,.97,.45,0,0,.8,.99,1])
    cost=np.zeros((N*N,15))
    for i in range(1,15):
        missing_h=np.maximum(0,home-H[i])
        missing_j=np.maximum(0,jobs-J[i])
        # Oversizing leaves the tile entitled to unrealistic future growth.
        over_h=np.maximum(0,H[i]-home)/(H[i]+100)
        over_j=np.maximum(0,J[i]-jobs)/(J[i]+200)
        hc=6*missing_h/demand+over_h*(.34+.66*housing)
        jc=3*missing_j/demand+over_j*(.25+.75*work)
        matched=np.minimum(sectors,jobs[:,None]*mix[i]).sum(axis=1)
        sector=(jobs-matched)/demand
        form=housing*abs(multifamily-dwelling_mix[i])
        if i==1: form+=.7*(1-hilly)
        if i==2: form+=.45*hilly
        form+=2*work*(1-np.stack([office,retail,industry,service],axis=1)@mix[i])
        cost[:,i]=.35*hc+.30*jc+.20*sector+.15*form
        # A jobs-only facility cannot host a significant residential neighbourhood.
        cost[:,i]+=(H[i]==0)*np.minimum(.45,pop/1000)
        # Do not use barely occupied skyscrapers to absorb a few excess jobs,
        # or a spare bedroom in an office park to stand for a neighbourhood.
        if i>=13: cost[jobs<J[i]/3,i]=np.inf
        if i==12: cost[jobs<1200,i]=np.inf
        if i in (3,4,5,6,7,8): cost[home<H[i]*.095,i]=np.inf
        if i==1: cost[gradient<18,i]=np.inf
        if i==9: cost[home<35,i]=np.inf
        if i in (12,13,14):
            cost[:,i]+=.35*work*(industry+sectors[:,2]/(jobs+1))
    cost[:,0]=np.inf
    guess=cost.argmin(axis=1)
    # One deterministic tie-breaking pass. Compare four neighbours on the initial grid.
    adj=np.pad(np.where(retained(100),guess,0).reshape(N,N),1)
    for shift in (adj[2:,1:-1],adj[:-2,1:-1],adj[1:-1,2:],adj[1:-1,:-2]):
        cost[np.arange(N*N),shift.ravel()]-=.006
    return cost.argmin(axis=1)

def measure(ix):
    built=np.minimum(H[ix],home)
    active=np.minimum(J[ix],jobs)
    # Diagnostic only. Do not pack displaced households into fewer dwellings.
    people=pop*np.divide(built,home,out=np.zeros_like(home),where=home>0)
    aligned=np.minimum(sectors,active[:,None]*mix[ix]).sum(axis=1)
    return people,built,active,aligned

def refine(start, candidates):
    """Compare local gains only. Never transfer stocks between tiles."""
    _,old_h,old_j,old_match=measure(start)
    best=np.zeros(len(start))
    result=start.copy()
    for i in candidates:
        # Keep plausible building scales and protect the industrial corridors.
        eligible=(H[i]<=np.maximum(450,3*home))&(J[i]<=np.maximum(350,3*jobs))
        if i==1: eligible&=gradient>=18
        if i==9: eligible&=home>=35
        if i in (12,13,14,17):
            eligible&=(industry<.5)&(sectors[:,2]<.5*jobs)
        if i in (6,7,8,17):
            eligible&=(multifamily>=.12)|(home>=1250)
        if i==16:
            eligible&=(industry>=.12)|(sectors[:,2]>=.12*jobs)
        if i==15: eligible&=(home>=450)&(gradient<85)
        h=np.minimum(home,H[i])
        j=np.minimum(jobs,J[i])
        matched=np.minimum(sectors,j[:,None]*mix[i]).sum(axis=1)
        # Preserve housing, positions and local sector overlap even in dense districts.
        eligible&=(h>=old_h)&(j>=old_j)&(matched>=old_match-1e-7)
        # Value recovered homes, positions and sector matches, with a smaller
        # charge for extra entitlement. Leave near ties in the original design.
        extra_h=np.maximum(0,H[i]-np.maximum(home,H[start]))
        extra_j=np.maximum(0,J[i]-np.maximum(jobs,J[start]))
        benefit=2*(h-old_h)+(j-old_j)+(matched-old_match)
        gain=benefit-.12*extra_h-.07*extra_j-35
        improved=eligible&(gain>best)
        result[improved]=i
        best[improved]=gain[improved]
    return result

original=original_fit()
revised=refine(original,range(1,15))
guess=refine(revised,[15,16,17])
def scenario(n,designs=guess):
    mask=retained(n)
    ix=designs*mask
    people,built,active,aligned=measure(ix)
    return [n,n/2,mask.sum(),pop[mask].sum(),home[mask].sum(),jobs[mask].sum(),
            *(v.sum() for v in (people,built,active,aligned))]
trials=pd.DataFrame([scenario(n) for n in thresholds],columns=['residents_min','jobs_min','tiles',
        'residents_on_tiles','homes_on_tiles','jobs_on_tiles','residents_fit','homes_fit','jobs_fit','sector_overlap'])
# Choose the highest tested cutoff with >=98% geographic coverage on both counts.
valid=(trials.residents_on_tiles>=.98*pop.sum())&(trials.jobs_on_tiles>=.98*jobs.sum())
choice=int(trials.loc[valid,'residents_min'].max())
mask=retained(choice)
ix=guess*mask
people,built,active,aligned=measure(ix)
prior=measure(original*mask)
intermediate=measure(revised*mask)
for before,after in [(prior,intermediate),(intermediate,(people,built,active,aligned))]:
    assert all(np.all(after[k]>=before[k]-1e-6) for k in range(4))
# Large misses count once even if both uses fail. Show smaller misses in the CSV too.
def poor(h,j):
    return ((home-h>np.maximum(50,home*.2))|(jobs-j>np.maximum(100,jobs*.2)))
shortfall=poor(H[guess],J[guess])
all_short=np.ones_like(mask)
size_gap=all_short.copy()
for i in range(1,len(names)):
    if i==15:
        old_all_short=all_short.copy()
        old_size_gap=size_gap.copy()
    all_short&=poor(H[i],J[i])
    # A huge surplus is also a bad match even when the design could technically fit.
    size_gap&=(poor(H[i],J[i])|(H[i]>np.maximum(3*home,450))|(J[i]>np.maximum(3*jobs,350)))
miss=mask&shortfall
impossible=mask&all_short
no_match=mask&size_gap
assert np.all(~impossible|miss)
assert np.all(people<=pop+1e-6) and np.all(aligned<=active+1e-6)
y,x=np.indices((N,N)).reshape(2,-1)
lon=g['centerLon']+((x-127.5)*g['colEast']+(y-127.5)*g['rowEast'])/g['lonScale']
lat=g['centerLat']+((x-127.5)*g['colNorth']+(y-127.5)*g['rowNorth'])/g['latScale']
df=pd.DataFrame(dict(x=x,y=y,lat=lat,lon=lon,design=ix,block=np.array(names)[ix],
        residents=pop,homes=home,jobs=jobs,office=sectors[:,0],commercial=sectors[:,1],
        industrial=sectors[:,2],services=sectors[:,3],residents_fit=people,homes_fit=built,
        jobs_fit=active,sector_overlap=aligned,large_gap=miss,no_close_capacity=impossible,
        no_close_size=no_match,land_samples=land.sum(axis=1),
        original_design=original*mask,revised_14_design=revised*mask,
        original_jobs_fit=prior[2],revised_14_jobs_fit=intermediate[2],
        added_jobs=active-prior[2],added_homes=built-prior[1],added_residents=people-prior[0]))

def compare():
    from itertools import combinations
    rows=[]
    def report(label,a):
        codes=a*mask
        p,h,j,o=measure(codes)
        rows.append(dict(variant=label,blocks=mask.sum(),changed=sum(codes!=original*mask),
            residents_fit=p.sum(),homes_fit=h.sum(),jobs_fit=j.sum(),jobs_share=j.sum()/jobs.sum(),
            added_jobs=j.sum()-prior[2].sum(),sector_overlap=o.sum(),large_gaps=sum(mask&poor(h,j)),
            zoned_homes=H[codes].sum(),zoned_jobs=J[codes].sum(),
            **dict(zip(['office','retail','industry','services'],j@mix[codes]))))
    report('Original 14',original)
    report('Revised 14',revised)
    for k in range(1,4):
        for added in combinations((15,16,17),k):
            report('Revised 14 + '+' + '.join(map(str,added)),refine(revised,added))
    return pd.DataFrame(rows)

if __name__=='__main__':
    print('Totals',pop.sum(),home.sum(),jobs.sum(),'choice',choice)
    print(trials.round().to_string(index=False))
    df.to_csv(OUT/'tiles.csv',index=False,float_format='%.6f')
    comparisons=compare()
    comparisons.to_csv(OUT/'comparison.csv',index=False,float_format='%.6f')
    print(comparisons.round(3).to_string(index=False))
    trials.to_csv(OUT/'thresholds.csv',index=False,float_format='%.3f')
    grouped=df.groupby(['design','block']).agg(tiles=('x','size'),**{k:(k,'sum') for k in [
        'residents','homes','jobs','residents_fit','homes_fit','jobs_fit','sector_overlap','large_gap','no_close_capacity','no_close_size']})
    grouped.to_csv(OUT/'designs.csv',float_format='%.3f')
    print(grouped.round().to_string())
    print('No recognized SCAG sample',sum(mask&(land.sum(axis=1)==0)))
    print('No housing',sum(pop[home==0]))
    print('Sector totals',sectors.sum(axis=0),active@mix[ix])
