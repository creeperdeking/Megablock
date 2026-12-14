// Run the actual standalone script with stub canvas operations, as in ../verify.cjs.
const fs=require('node:fs'), vm=require('node:vm'), assert=require('node:assert/strict');
const html=fs.readFileSync(__dirname+'/../out/quadtree.html','utf8');
const elements={};
const ctx=new Proxy({},{get:(target,k)=>target[k]??(()=>{})});
function element(k){
  return elements[k]??={selectedIndex:0,value:'4',style:{},checked:true,clientWidth:960,clientHeight:800,
    getContext:()=>ctx,setPointerCapture(){}};
}
const sandbox={document:{querySelector:element,getElementById:element,createElement:()=>element('raster')},
    window:{devicePixelRatio:1},Image:class{naturalWidth=1536},ResizeObserver:class{observe(){}}};
Object.defineProperty(sandbox,'top',{value:sandbox,configurable:false});
const run=code=>vm.runInNewContext(code,sandbox);
run(html.split('<script>')[1].split('</script>')[0]);
run('terrain.onload()');
for(const [size,count] of [[1,12726],[2,6395],[4,5638]]){
  element('compare').value=String(size);
  element('compare').onchange();
  assert.equal(run('groups.length'),count);
  assert.equal(run('Object.keys(owners).length'),size===1?12726:12903);
  assert.equal(run('new Set(Object.keys(owners).map(k=>data.tiles[k].parent??+k)).size'),12726);
  assert.equal(run('groups.filter(g=>g.size===.5).length'),size===1?0:236);
  assert.equal(run("groups.filter(g=>g.size===.5).every(g=>{const b=data.tiles[g.cells[0]],p=data.tiles[b.parent];return ['r','j','homes',...data.sectors].every(key=>g[key]*4===p[key])&&Math.abs(g.seconds-60)<1e-10})"),true);
  assert.equal(run('groups.every(g=>g.missing===0 && g.longest<=600)'),true);
  assert.equal(run('groups.every(g=>g.cells.every(i=>g.cells.every(j=>{const t=data.tiles[i].times[data.tiles[j].slot];return Number.isFinite(t)&&t<=600})))'),true);
  const merged=run('groups.filter(g=>g.cells.length>1)');
  if(merged.length){
    const mean=merged.reduce((s,g)=>s+g.r,0)/merged.length;
    if(size===4)assert.ok(Math.abs(mean-4000)<2);
    assert.ok(element('stats').innerHTML.includes(Math.round(mean).toLocaleString('en-US')+' residents per merged area'));
  }else assert.ok(!element('stats').innerHTML.includes('per merged area'));
  for(let i=0;i<5;i++){
    element('layer').selectedIndex=i;
    element('layer').onchange();
    assert.ok(element('key').innerHTML.length);
  }
}
assert.equal(run('data.lines.streets.length'),118);
// Every open end must have its own visible exit, including map edges.
const degree=new Map();
for(const [x,y,u,v] of run('data.lines.Highway')){
  for(const key of [String([x,y]),String([u,v])]) degree.set(key,(degree.get(key)??0)+1);
}
const tips=[...degree].filter(([,n])=>n===1).map(([key])=>key);
const exits=new Set(run('data.lines.exits').map(String));
assert.equal(tips.length,31);
assert.equal(exits.size,838);
for(const tip of tips) assert.ok(exits.has(tip),'Missing terminal ramp at '+tip);
element('dense').onclick();
assert.match(element('detail').innerHTML,/exactly 25%/);
const original=run('data.tiles[selected].parent');
for(let q=0;q<4;q++){
  const e=run('({offsetX:width/2+scale*('+q+'%2-.5)/2,offsetY:height/2+scale*(Math.floor('+q+'/2)-.5)/2,pointerId:1})');
  element('canvas').onpointerdown(e);
  element('canvas').onpointerup(e);
  assert.equal(run('data.tiles[selected].parent'),original);
  assert.equal(run('data.tiles[selected].slot'),q);
}
element('compare').value='1';
element('compare').onchange();
assert.equal(run('selected'),original);
assert.equal(run('owners[selected].size'),1);
element('compare').value='4';
element('compare').onchange();
assert.equal(run('data.tiles[selected].parent'),original);
element('reset').onclick();
element('example').onclick();
assert.equal(run('owners[selected].size'),4);
assert.ok(run('zoom>1'));
element('detail').onclick({target:{dataset:{worst:'true'}}});
assert.equal(run('owners[selected].longest===Math.max(...groups.map(g=>g.longest))'),true);
assert.match(element('detail').innerHTML,/9m 48s/);
element('reset').onclick();
assert.equal(run('zoom'),1);
const e={offsetX:396,offsetY:395,pointerId:1};
element('canvas').onpointerdown(e);
element('canvas').onpointerup(e);
assert.match(element('detail').innerHTML,/Downtown/);
console.log('Verified all three views, five layers, LA stock shares, quarter selection, detour inspection, zoom and downtown selection.');
