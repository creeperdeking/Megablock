"""Crosswalk 2010 California PUMAs to the game footprint using 2020 block population."""
from overlay import D,xy
from pyogrio.raw import read
import shapely as sh
import numpy as np
import pandas as pd

_,_,wkb,(codes,names)=read(D/'pumas.zip',columns=['PUMACE10','NAMELSAD10'])
_,_,_,(lat,lon,pop)=read(D/'tl_2024_06_tabblock20.shp',columns=['INTPTLAT20','INTPTLON20','POP20'],read_geometry=False)
lat,lon=lat.astype(float),lon.astype(float)
x,y=xy(lon,lat)
inside=(x>=0)&(x<256)&(y>=0)&(y<256)
points=np.where(pop>0)[0]
i,j=sh.STRtree(sh.from_wkb(wkb)).query(sh.points(lon[points],lat[points]),predicate='within')
print('unmapped population',pop.sum()-pop[points[i]].sum())
total=np.bincount(j,weights=pop[points[i]],minlength=len(codes))
part=np.bincount(j,weights=(pop*inside)[points[i]],minlength=len(codes))
df=pd.DataFrame(dict(PUMA=codes.astype(int),name=names,total=total,part=part,share=part/total))
print(df[df.part>0].groupby(df.PUMA//100).part.sum())
print(df[df.part>0].groupby(df.PUMA//100).name.first())
df.to_csv(D/'household_grid.csv',index=False)
