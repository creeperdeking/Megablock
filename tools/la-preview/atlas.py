"""Render the complete planning grid and offline inspection map, without writing any save."""
import json, base64, io, math
from PIL import Image,ImageDraw,ImageFont
from classify import *
from overlay import xy

highways=OUT/'highways/verified.json'
if not highways.exists():
    # Compatibility with the original local project before the highway rebuild.
    highways=Path('data/maps/3ef44815b16b40299bda90a7f9e649d5/city.json')
if not highways.exists():
    raise FileNotFoundError('Rebuild the highway baseline with highways/create.py and highways/Check.csproj. See tools/la-preview/README.md.')
print('Highway overlay:',highways)
city=json.loads(highways.read_bytes())
network=city['infrastructure']
pos={p['id']:[p['x']/256,p['y']/256] for p in network['nodes']}
roads=[[pos[e['from']],pos[e['to']]] for e in network['edges'] if e['kind']=='Highway']
assert len(roads)==819 and city['year']==2019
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
ink='#172c37'
mute='#49626b'
teal='#107663'
paper='#faf9f4'
def make_base():
    h=np.asarray(Image.fromarray(height.astype('float32')).resize((W,W),Image.Resampling.BICUBIC))
    dy,dx=np.gradient(h)
    shade=np.clip(.54*(dx+dy),-46,34)
    colors=np.empty((W,W,3),dtype='uint8')
    for i,channel in enumerate([[166,188,198,235,222,215,236],[202,221,228,232,224,216,231],[219,233,238,218,206,201,228]]):
        comp=np.interp(h,[-1000,-100,0,1,600,1600,3400],channel)
        colors[:,:,i]=np.clip(comp+np.where(h>0,shade,0),0,255)
    return Image.fromarray(colors)
base=make_base()
def font(size,bold=False):
    return ImageFont.truetype('segoeui'+('b' if bold else '')+'.ttf',size)
def write(x0,y0,s,size=22,color=ink,bold=False,anchor='lm',halo=0):
    draw.text((x0,y0),s,font=font(size,bold),fill=color,anchor=anchor,stroke_width=halo,stroke_fill=paper)
def dot(a,b,r,fill):
    draw.ellipse([a-r,b-r,a+r,b+r],fill)
def line(a,b,c,d,fill='#dae0dc',w=1):
    draw.line((a,b,c,d),fill,w)
def design_map():
    pic=Image.new('RGBA',(256,256))
    d=ImageDraw.Draw(pic)
    for k in np.flatnonzero(mask):
        d.point((int(x[k]),int(y[k])),fill=colors[ix[k]])
    pic.resize((W,W),Image.Resampling.NEAREST).save(OUT/'blocks-transparent.png')
    return pic
pic=design_map()
def render():
    global draw
    page=Image.new('RGB',(W+570,W),paper)
    page.paste(base)
    layer=pic.resize((W,W),Image.Resampling.NEAREST)
    page.paste(layer,(0,0),layer)
    draw=ImageDraw.Draw(page,'RGBA')
    for color,width in [((255,255,255,135),4),((26,48,59,190),2)]:
        for a,b in roads: line(*(u*scale for u in a+b),color,width)
    for name,u,v,side in places:
        px=u*scale
        py=v*scale
        main=name=='Los Angeles'
        dot(px,py,8 if main else 6,paper)
        dot(px,py,5 if main else 3.5,ink)
        write(px+side*12,py-2,name,29 if main else 20,ink,True,'lm' if side>0 else 'rm',3)
    write(195,860,'P A C I F I C',21,'#456577',True,'mm')
    write(195,896,'O C E A N',21,'#456577',True,'mm')
    # North follows the same transform as the tiles.
    dx,dy=g['colNorth']/768,g['rowNorth']/768
    a,b=W-107,111
    dot(a,b,67,(255,255,255,165))
    for sign,color in [(1,ink),(-1,'#93a8a9')]:
        draw.polygon([(a+dx*sign*42,b+dy*sign*42),(a-dy*10,b+dx*10),(a+dy*10,b-dx*10)],color)
    write(a+dx*53,b+dy*53,'N',19,ink,True,'mm')
    a,b=55,W-64
    for j in range(2):
        draw.rectangle((a+78*j,b,a+78*(j+1),b+9),fill=ink if j==0 else paper,outline=ink)
    write(a,b-21,'0',18,ink,True)
    write(a+156,b-21,'20 km',18,ink,True,'rm')
    left=W+42
    end=W+528
    write(left,58,'M E G A B L O C K    /    M A P   S T U D Y',17,teal,True)
    write(left,128,'Los Angeles',60,ink,True)
    write(left,193,'2019   /   Metropolitan block preview',25,mute)
    line(left,236,end,236)
    write(left,287,f'{mask.sum():,}',44,ink,True)
    write(left+260,287,f'{(~mask).sum():,}',44,ink,True)
    write(left,332,'proposed blocks',22,mute)
    write(left+260,332,'empty tiles',22,mute)
    write(left,388,f'Keep ≥ {choice} residents or ≥ {choice//2} jobs per tile',22,teal,True)
    write(left,429,'256 × 256 tiles   /   768 m per side',21,mute)
    line(left,471,end,471)
    write(left,508,'BLOCK DESIGN',18,mute,True)
    write(end,508,'TILES',18,mute,True,'rm')
    for i in range(1,len(names)):
        v=551+(i-1)*39
        draw.rounded_rectangle((left,v-15,left+31,v+16),radius=5,fill=colors[i])
        write(left+50,v,f'{i:02}',19,mute)
        write(left+101,v,names[i],23,ink,True)
        write(end,v,f'{sum(ix==i):,}',23,ink,False,'rm')
    line(left,1220,end,1220)
    line(left,1260,left+36,1260,ink,4)
    write(left+51,1260,'Existing game highways',21)
    write(left,1312,'Within the 17 designs',22,ink,True)
    write(left,1350,f'{people.sum()/pop.sum():.1%} of residents    /    {active.sum()/jobs.sum():.1%} of jobs',22,teal,True)
    write(left,1386,f'{active.sum()-prior[2].sum():+,.0f} jobs compared with the first pass',20,mute)
    line(left,1420,end,1420)
    write(left,1444,'2020 Census  ·  2019 LODES primary jobs',18,mute)
    write(left,1475,'SCAG 2019 land use  ·  Megablock terrain',18,mute)
    write(left,1506,'Motorway guides © OpenStreetMap contributors',18,mute)
    page.save(OUT/'los-angeles-2019.png')
    page.resize((1053,768),Image.Resampling.LANCZOS).save(D/'review.png')

def web():
    buf=io.BytesIO()
    base.save(buf,format='PNG')
    # Keep cutoff decisions at source precision even when the displayed values round to zero.
    limit=np.max([np.where(retained(n),n,-1) for n in thresholds],axis=0)
    rows=np.column_stack([guess,pop,home,jobs,sectors,shortfall,all_short,size_gap,limit,
        revised,original,old_all_short,old_size_gap,poor(H[revised],J[revised]),poor(H[original],J[original])])
    previous=[np.round([scenario(n,a) for n in thresholds],1).tolist() for a in [revised,original]]
    payload=dict(names=names,colors=colors,base=base64.b64encode(buf.getvalue()).decode(),
        rows=np.round(rows,2).tolist(),places=places,roads=roads,H=H.tolist(),J=J.tolist(),
        trials=trials.round(1).values.tolist(),previous=previous,choice=choice,total=[pop.sum(),home.sum(),jobs.sum()])
    template=Path(__file__).with_name('atlas.html.in').read_text(encoding='utf8')
    (OUT/'explore.html').write_text(template.replace('/*DATA*/',json.dumps(payload,separators=(',',':'))),encoding='utf8')

def districts():
    extra=[('Koreatown',34.062,-118.30),('Vernon',34.00,-118.23),
           ('Van Nuys',34.185,-118.45),('Santa Ana',33.745,-117.87)]
    rows=[]
    for label,u,v,*_ in places+[[name,*xy(lo,la)] for name,la,lo in extra]:
        sel=np.hypot(x+.5-u,y+.5-v)<=5000/768
        cols=['residents','homes','jobs','residents_fit','homes_fit','jobs_fit','large_gap','no_close_size',
              'original_jobs_fit','revised_14_jobs_fit','added_jobs','added_homes','added_residents']
        row=df.loc[sel,cols].sum().to_dict()
        rows.append(dict(center=label,blocks=sum(sel&mask),**row,
                         lost_homes=sum((home-built)[sel]),lost_jobs=sum((jobs-active)[sel])))
    centres=pd.DataFrame(rows)
    centres.to_csv(OUT/'areas.csv',index=False,float_format='%.2f')
    print(centres.nlargest(8,'lost_jobs').round().to_string(index=False))

if __name__=='__main__':
    districts()
    render()
    web()
