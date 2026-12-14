"""Fetch public inputs to the ignored local cache. Run from repository root."""
import json, time, zipfile, urllib.request, concurrent.futures
from pathlib import Path
from PIL import Image

D = Path('.godot/la-inputs')
SCAG = 'https://rdp.scag.ca.gov/mapping/rest/services/Housing/2019_Annual_Land_Use_NAD83/MapServer'
BLOCKS = 'https://www2.census.gov/geo/tiger/TIGER2024/TABBLOCK20/tl_2024_06_tabblock20.zip'
JOBS = 'https://lehd.ces.census.gov/data/lodes/LODES8/ca/wac/ca_wac_S000_JT01_2019.csv.gz'

def regions():
    for j in range(-2,3):
        for i in range(-3,4):
            west,south = -118.4+i*.6,33.9+j*.6
            # Include the corners of the tilted grid, plus a margin for split blocks.
            dx = max(0, abs(west+.3+118.095625)-.3)
            dy = max(0, abs(south+.3-34.186246)-.3)
            if dx/1.51 + dy/1.26 < 1.17:
                yield D/f'land_{i}_{j}.png',west,south

def fetch(path,url):
    if path.exists():
        return
    for attempt in range(3):
        try:
            tmp=path.with_suffix('.part')
            with urllib.request.urlopen(url,timeout=140) as response, tmp.open('wb') as f:
                while data:=response.read(1<<20):
                    f.write(data)
            if path.suffix=='.png':
                with Image.open(tmp) as img:
                    assert img.size==(1800,1800)
                    img.verify()
            tmp.replace(path)
            print(path,flush=True)
            return
        except Exception as e:
            print(path,e,flush=True)
            if attempt==2: raise
            time.sleep(3)

def land(region):
    path,x,y=region
    bbox=f'{x:.1f},{y:.1f},{x+.6:.1f},{y+.6:.1f}'
    fetch(path,SCAG+f'/export?bbox={bbox}&bboxSR=4326&imageSR=4326&size=1800,1800&format=png32&transparent=true&f=image')

if __name__=='__main__':
    D.mkdir(parents=True,exist_ok=True)
    fetch(D/'jobs.csv.gz',JOBS)
    fetch(D/'blocks.zip',BLOCKS)
    with zipfile.ZipFile(D/'blocks.zip') as z:
        for ext in ['shp','dbf','shx','prj','cpg']:
            name='tl_2024_06_tabblock20.'+ext
            if not (D/name).exists(): z.extract(name,D)
    fetch(D/'scaglayer.json',SCAG+'/0?f=json')
    with concurrent.futures.ThreadPoolExecutor(3) as pool:
        list(pool.map(land,regions()))
