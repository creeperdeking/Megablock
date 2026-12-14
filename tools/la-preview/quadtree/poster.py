"""Plot the complete footprint at native atlas scale using the generated terrain."""
from PIL import Image, ImageDraw, ImageFont
from functools import lru_cache


@lru_cache(None)
def font(size,bold):
    return ImageFont.truetype('segoeui'+('b' if bold else '')+'.ttf',size)


def render(d, base, places, path):
    w = base.width
    px = w//256
    paper, ink, muted, teal = '#faf9f4','#132e39','#49616b','#087568'
    page = Image.new('RGB',(w+560,w),paper)
    page.paste(base)
    pen = ImageDraw.Draw(page,'RGBA')
    def text(x,y,s,size=22,color=ink,bold=False,anchor='lm',halo=0):
        pen.text((x,y),s,font=font(size,bold),fill=color,anchor=anchor,stroke_width=halo,stroke_fill=paper)

    scenario=d['scenarios'][4]
    for group in scenario['groups']:
        side=group['size']
        for k in group['cells']:
            if side==.5:
                x,y=group['x']*px,group['y']*px
                width=px//2
            else:
                x,y,width=k%256*px,k//256*px,px
            pen.rectangle((x,y,x+width-1,y+width-1),fill=d['colors'][side])
    for layer in ['SurfaceRoad','Highway']:
        for segment in d['lines'][layer]:
            line=[z*px for z in segment]
            if layer=='Highway':
                pen.line(line,(255,255,255,145),3)
            pen.line(line,(15,38,53,190 if layer=='Highway' else 120),1)
    for name,x,y,sign in places:
        x,y=x*px,y*px
        pen.ellipse((x-5,y-5,x+5,y+5),ink,paper,2)
        text(x+sign*11,y-1,name,27 if name=='Los Angeles' else 20,ink,True,'lm' if sign==1 else 'rm',3)
    text(172,888,'P A C I F I C',21,'#456577',True,'mm')
    text(172,921,'O C E A N',21,'#456577',True,'mm')
    from overlay import g
    dx,dy = g['colNorth']/768,g['rowNorth']/768
    x,y = w-103,102
    pen.ellipse((x-65,y-65,x+65,y+65),(255,255,255,165))
    for sign,colour in [(1,ink),(-1,'#93a8a9')]:
        pen.polygon([(x+dx*sign*38,y+dy*sign*38),(x-dy*10,y+dx*10),(x+dy*10,y-dx*10)],colour)
    text(x+dx*51,y+dy*51,'N',20,ink,True,'mm')
    for i in range(2):
        pen.rectangle((50+i*78,w-57,128+i*78,w-47),paper if i else ink,ink)
    text(50,w-82,'0',18,ink,True)
    text(206,w-82,'20 km',18,ink,True,'rm')
    left,right=w+42,w+518
    def rule(y):
        pen.line((left,y,right,y),'#c9d3d0',2)
    text(left,56,'M E G A B L O C K    /    2 0 1 9',19,teal,True)
    text(left,125,'Los Angeles',57,ink,True)
    text(left,187,'Quadtree aggregation',30,muted)
    rule(236)
    n,m=len(d['scenarios'][1]['groups']),len(scenario['groups'])
    text(left,306,f'{n:,}  →  {m:,}',46,ink,True)
    text(left,362,f'{1-m/n:.1%} fewer simulation areas',24,teal,True)
    text(left,402,f'{1-(m/n)**2:.1%} fewer possible area pairs',23,muted)
    rule(456)
    for x,label in [(left,'SIZE'),(right-246,'AREAS'),(right-127,'BLOCKS'),(right,'AVG. POP.')]:
        text(x,506,label,17,muted,True,'lm' if x==left else 'rm')
    for i,r in enumerate(scenario['counts']):
        y=549+i*47
        n=r['side']
        pen.rounded_rectangle((left,y-16,left+32,y+16),5,d['colors'][n])
        text(left+45,y,f'{n} × {n}',20 if n==.5 else 24,ink,True)
        text(right-246,y,f"{r['count']:,}",24,ink,True,'rm')
        text(right-127,y,f"{r['blocks']:,}",24,ink,False,'rm')
        text(right,y,f"{r['meanResidents']:,.0f}" if r['count'] else '—',24,ink,False,'rm')
    if scenario['mergedCount']:
        text(left,750,f"{scenario['mergedMean']:,.0f} residents per merged area",24,teal,True)
    text(left,793,f"{scenario['meanResidents']:,.0f} per area across the map",22,muted)
    rule(838)
    text(left,882,'How the grid adapts',26,ink,True)
    for i,line in enumerate([f"Above {d['high']:,} residents plus jobs, split",
                             "one block into four equal 384 m cells.",
                             f"Merge below {d['high']:,} if each block has",
                             f"at most {d['cap']:,} residents and {d['cap']:,} jobs.",
                             "All pairs must be within 10 minutes",
                             "each way at free flow."]):
        text(left,927+i*33,line,22,muted)
    rule(1130)
    text(left,1170,'Internal trip time',26,ink,True)
    for i,r in enumerate(scenario['counts']):
        t=r['mean']
        text(left,1215+i*37,"{0} × {0} areas".format(r['side']),22,muted)
        text(right,1215+i*37,f'{t/60:.2f} min' if t else '—',22,ink,True,'rm')
    text(left,1376,'Quarter cells use half the original access',20,muted)
    text(left,1409,'and within-block times. Player blocks',20,muted)
    text(left,1442,'remain 768 m across.',20,muted)
    text(left,1482,'Highway guides © OpenStreetMap contributors',17,muted)
    page.save(path)
