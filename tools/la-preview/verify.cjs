// Exercise the generated offline map and its controls without launching a browser.
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const html = fs.readFileSync(__dirname + '/out/explore.html','utf8');
const script = html.split('<script>')[1].split('</script>')[0];
let squares=0;
const ctx=new Proxy({clearRect(){squares=0},fillRect(){squares++}},{
    get(target,key){return target[key]??(()=>{})}
});
const elements = {};
function element(key){
    return elements[key]??={selectedIndex:0,style:{},clientWidth:960,clientHeight:800,
        getContext:()=>ctx,setPointerCapture(){}};
}
const sandbox={
    document:{getElementById:element,querySelector:element,createElement:()=>element('layer')},
    Image:class{naturalWidth=1536},ResizeObserver:class{observe(){}},window:{devicePixelRatio:1}
};
// Chrome reserves window.top, even on a standalone file opened outside an iframe.
Object.defineProperty(sandbox,'top',{value:sandbox,configurable:false});
const run=code=>vm.runInNewContext(code,sandbox);
run(script);
run('img.onload()');
const trials=run('d.trials');
assert.equal(run('d.rows.length'),65536);
for (const [limit,,count] of trials){
    element('cut').value=String(limit);
    element('cut').onchange();
    assert.equal(squares,count);
    assert.equal(element('legend').innerHTML.match(/<button/g).length,17);
}
for (let i=0;i<7;i++) {
    element('mode').selectedIndex=i;
    element('mode').onchange();
    assert.equal(squares,trials.at(-1)[2]);
}
element('reset').onclick();
assert.equal(squares,12726);
for (const [variant,total] of ['6,260,767','5,758,647','5,536,247'].entries()){
    element('pass').selectedIndex=variant;
    element('pass').onchange();
    assert.ok(element('stats').innerHTML.includes(total));
    assert.equal(element('legend').innerHTML.match(/<button/g).length,variant===0?17:14);
    assert.equal(squares,12726);
    element('mode').selectedIndex=6;
    element('mode').onchange();
    assert.ok(run('d.rows.every(r=>!keep(r)||added(r,design(r))>=0)'));
}
element('reset').onclick();
element('plus').onclick();
assert.ok(run('zoom>1'));
element('minus').onclick();
const event={offsetX:396,offsetY:395,pointerId:1};
element('canvas').onpointerdown(event);
element('canvas').onpointerup(event);
assert.match(element('detail').innerHTML,/Downtown/);
assert.match(element('detail').innerHTML,/98,684/);
element('legend').onclick({target:{closest:()=>({dataset:{i:14}})}});
assert.equal(run('highlight'),14);
element('all').onclick();
assert.equal(run('highlight'),-1);
console.log('Verified 65,536 tiles, three passes, nine cutoffs, seven layers, legend, zoom and downtown selection.');
