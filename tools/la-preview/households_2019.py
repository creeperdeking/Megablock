"""Weighted ACS 2019 household diagnostics. Run household_grid.py first."""
from pathlib import Path
import numpy as np
import pandas as pd
import zipfile

D=Path('.godot/la-inputs')
def read(kind, fields):
    with zipfile.ZipFile(D/(kind+'.zip')) as z:
        with z.open('psam_'+kind[0]+'06.csv') as f:
            return pd.read_csv(f,usecols=fields.split(),low_memory=False)
def quantile(x,w,q=.5):
    idx=x.notna()&(w>0)
    v=x[idx].to_numpy()
    a=v.argsort()
    cw=w[idx].to_numpy()[a].cumsum()
    return v[a[np.searchsorted(cw,q*cw[-1])]]

areas=pd.read_csv(D/'household_grid.csv').set_index('PUMA')
housing=read('housing','SERIALNO WGTP ADJINC ADJHSG PUMA HINCP TEN GRNTP SMOCP BDSP TYPE NP HHT HHT2 MULTG MV GRPIP')
persons=read('person','SERIALNO AGEP RELSHIPP PINCP MAR SCH SEX SFN PWGTP')
for region in ['Metro','Grid']:
    share=areas.share if region=='Grid' else (areas.index.to_series()//100).isin([37,59]).astype(float)
    h=housing[(housing.TYPE==1)&(housing.NP>0)&(housing.PUMA.map(share)>0)].copy()
    h['w']=h.WGTP*h.PUMA.map(share)
    h['county']=h.PUMA//100
    h['income']=h.HINCP*h.ADJINC/1e6
    h['rent']=h.GRNTP*h.ADJHSG/1e6
    h['cost']=np.where(h.TEN<=2,h.SMOCP*h.ADJHSG/1e6,h.rent)
    h.loc[h.TEN==4,'cost']=np.nan
    w=h.w
    print(region,len(h),round(w.sum()))
    print('types',100*w.groupby(h.HHT).sum()/w.sum())
    single=h.NP==1
    for name,q in [('family',h.HHT<=3),('alone',single),('4+',h.NP>=4),('3gen',h.MULTG==2),('cohabit',h.HHT2.isin([3,4])),('renters',h.TEN>=3)]:
        print(name,round(w[q].sum()),round(w[q].sum()/w.sum()*100,2))
    print('HH income',quantile(h.income,w),'renter income',quantile(h.income,w*(h.TEN>=3)),'gross rent',quantile(h.rent,w*(h.TEN==3)))
    renters=(h.TEN==3)&h.GRPIP.notna()
    print('burden',w[renters&(h.GRPIP>=30)].sum()/w[renters].sum())
    p=persons.merge(h,on='SERIALNO',validate='many_to_one')
    assert len(p)==h.NP.sum()
    p['pw']=p.PWGTP*p.PUMA.map(share)
    print('person weights pop, size',p.pw.sum(),p.pw.sum()/w.sum())
    print('person-weighted adult counts',p.loc[p.AGEP>=18].groupby('RELSHIPP').pw.sum().round())
    a=p.AGEP
    rel=p.RELSHIPP
    child=rel.between(25,27)
    adult=a>=18
    print('adult children proportions')
    for lo,hi in [(18,25),(25,30),(30,35),(35,65)]:
        sel=a.between(lo,hi-1)
        print(lo,round(p.pw[sel&child].sum()),round(p.pw[sel&child].sum()/p.pw[sel].sum(),3))
    if region=='Metro':continue
    print('grid partial share',w[h.PUMA.map(share)<.999].sum()/w.sum())
    np.savetxt(D/'ages.txt',np.bincount((p.SEX-1)*101+a.clip(upper=100),weights=p.pw,minlength=202))
    scale=16653561.444633156/p.pw.sum()
    for name,q in [('minors',~adult),('head',adult&(rel==20)),('partner',adult&rel.between(21,24)),('adult children',adult&child),('other family',adult&rel.between(28,33)),('roommate',adult&(rel==34)),('other',adult&(rel>=35)),('older parent', (a>=65)&rel.isin([29,31])),('other family under65',a.between(18,64)&rel.between(28,33))]:
        print(name,round(p.pw[q].sum()),'scaled',round(p.pw[q].sum()*scale))
    recent=(h.MV==1)&(h.TEN==3)&(h.BDSP<=1)&(h.rent>0)
    print('recent sample',recent.sum())
    for i in [0,1]:
        print('BDSP',i,quantile(h.rent,w*recent*(h.BDSP==i)))
    print('rent percentiles',[quantile(h.rent,w*recent,q) for q in [.25,.5,.75]])
    # Exclude householders, their partners, enrolled students, married adults and subfamilies.
    print('subfamily',p.SFN.value_counts(dropna=False))
    core=a.between(25,64)&(p.MAR!=1)&(p.SCH==1)&(p.SFN.fillna(0)==0)
    p['personal']=p.PINCP*p.ADJINC/1e6
    p['left']=p.income-p.personal
    # At most one new home per origin, even with multiple eligible adults.
    def count(q):
        return p.loc[q].drop_duplicates('SERIALNO').w.sum()
    main=core&(child|(rel==34))
    broad=core&rel.between(25,36)
    print('pool',count(main),count(broad),quantile(p.personal,p.pw*main))
    for county,t in h[recent].groupby('county'):
        print('county',county,len(t),quantile(t.rent,t.w))
    for pct in [.25,.5,.75]:
        median=quantile(h.rent,w*recent,pct)
        by={i:quantile(t.rent,t.w,pct) for i,t in h[recent].groupby('county') if len(t)>=35}
        rent=p.county.map(by).fillna(median)
        for rate in [.30,.40]:
            solo=p.personal*rate>=12*rent
            host=p.left*rate>=12*p.cost
            print(pct,rate,'core/broad',*[round(count(q)) for q in [main&solo,main&solo&host,broad&solo,broad&solo&host]],'children/other',*[round(count(main&solo&q)) for q in [child,rel==34]])
            if rate==.30 and pct==.5:
                print('same rent',count(main&(p.personal*rate>=12*median)), 'unweighted',sum(main&solo))
                print('person-weighted individual candidates',p.pw[main].sum(),p.pw[main&solo].sum(),p.pw[main&solo&host].sum())
                print('person-weighted broader',p.pw[broad&solo].sum(),p.pw[broad&solo&host].sum())
                print('lower rent 20%',count(main&(p.personal*rate>=12*rent*.8)),count(main&host&(p.personal*rate>=12*rent*.8)))
                print('fixed hosts',count(main&solo&(p.left*.4>=12*p.cost)))
