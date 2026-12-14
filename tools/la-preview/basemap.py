"""Terrain and place labels shared by the placement and quadtree previews."""
from overlay import N, xy, height
import numpy as np
from PIL import Image

places=[
 ('Ventura',34.28,-119.29,-1),('Oxnard',34.2,-119.18,-1),('Thousand Oaks',34.17,-118.84,-1),
 ('Santa Clarita',34.4,-118.54,1),('San Fernando',34.28,-118.44,1),('Burbank',34.18,-118.31,1),
 ('Lancaster',34.7,-118.14,1),('Palmdale',34.58,-118.12,1),('Victorville',34.53,-117.3,-1),
 ('Santa Monica',34.019,-118.49,-1),('Malibu',34.03,-118.78,-1),('Los Angeles',34.05,-118.25,-1),
 ('Pasadena',34.14,-118.14,1),('Long Beach',33.77,-118.19,-1),('Anaheim',33.83,-117.91,1),
 ('Irvine',33.68,-117.83,-1),('San Clemente',33.43,-117.61,-1),('Ontario',34.06,-117.65,1),
 ('San Bernardino',34.11,-117.29,1),('Riverside',33.98,-117.37,-1),('Perris',33.78,-117.23,1)]
places=[[name,*xy(lo,la),side] for name,la,lo,side in places]
scale=6
W=N*scale

def make_base():
    h=np.asarray(Image.fromarray(height.astype('float32')).resize((W,W),Image.Resampling.BICUBIC))
    dy,dx=np.gradient(h)
    shade=np.clip(.54*(dx+dy),-46,34)
    colors=np.empty((W,W,3),dtype='uint8')
    for i,channel in enumerate([[166,188,198,235,222,215,236],[202,221,228,232,224,216,231],[219,233,238,218,206,201,228]]):
        comp=np.interp(h,[-1000,-100,0,1,600,1600,3400],channel)
        colors[:,:,i]=np.clip(comp+np.where(h>0,shade,0),0,255)
    return Image.fromarray(colors)
