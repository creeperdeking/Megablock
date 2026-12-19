import { useEffect, useMemo, useRef, useState } from 'react'
import { layers, ramp, raster, stopLabel, unpack } from './liveLayers'
import type { ApiMapSlotDto, ApiNetworkDto, ApiRoad, ApiSolveResponse, ApiZoneDto, LiveLayerId, RailMode, VectorLayerToggles } from './liveTypes'
import { Infrastructure, rail } from './infraStyle'
import { InfraSwatch } from './InfraSwatch'

const gatewayColors = { Seaport: '#428aff', Airport: '#4defff', BorderPortal: '#ffdc63', RailDepot: '#e49064' }
const labels = {
  highways: 'Highways', autoExits: 'Auto Exits', arterials: 'Boulevards', rail: 'Rail',
  stations: 'Stations', gateways: 'Gateways & Depots', farmland: 'Farmland Tint',
}
const defaults: VectorLayerToggles = {
  highways: true, autoExits: false, arterials: true, rail: false, stations: false, gateways: true, farmland: false,
}

function vectors(net: ApiNetworkDto, visible: VectorLayerToggles, traffic: boolean) {
  // Batch paths in block space so panning only changes the canvas transform.
  const infrastructure = new Infrastructure()
  const paths = new Map<string, { path: Path2D; color: string; width: number; priority: number }>()
  function link(l: Pick<ApiRoad,'x0'|'y0'|'x1'|'y1'>, color: string, width: number, priority: number) {
    const key = color + '/' + width
    if (!paths.has(key)) paths.set(key, { path: new Path2D(), color, width, priority })
    const { path } = paths.get(key)!
    path.moveTo(l.x0 / 256, l.y0 / 256)
    path.lineTo(l.x1 / 256, l.y1 / 256)
  }
  const vc = ramp(layers.traffic_vc)
  const roads: ApiRoad[] = []
  function roadLayer(links: ApiRoad[], highway: boolean) {
    // Collapse opposite directions before drawing and hit testing.
    const segments = new Map<string,ApiRoad>()
    for (const r of links) {
      const a = r.x0 + ',' + r.y0, b = r.x1 + ',' + r.y1
      const key = a < b ? a + '/' + b : b + '/' + a
      const previous = segments.get(key)
      if (!previous || previous.vc < r.vc) segments.set(key,r)
    }
    for (const r of segments.values()) {
      const ratio = Math.min(1.5, Math.round(r.vc * 100) / 100)
      if (traffic) {
        roads.push(r)
        link(r, 'rgb(' + vc(ratio).join(',') + ')', highway ? 1.8 : 1.2, ratio)
      } else infrastructure.road(r, highway ? 'Highway' : 'Boulevard')
    }
  }
  if (visible.arterials) roadLayer(net.arterials, false)
  if (visible.highways) roadLayer(net.highways, true)
  if (visible.rail) net.rail.forEach(r => infrastructure.track(r, r.mode, r.lineCount))
  const markers = new Map<string,{ color: string; radius: number; points: [number,number][] }>()
  function marker(x: number,y: number,radius: number,color: string) {
    const key = color + radius
    if (!markers.has(key)) markers.set(key,{ color,radius,points:[] })
    markers.get(key)!.points.push([x/256,y/256])
  }
  if (visible.autoExits) for (const e of net.autoExits) {
    const large = e.ramps?.entry === 3600
    marker(e.x,e.y,large ? 3 : 2,large ? '#ffda66' : '#3ee5ce')
  }
  if (visible.stations) for (const s of net.stations) infrastructure.station(s.xCells, s.yCells, s.mode, s.isHub)
  const drawInfrastructure = infrastructure.renderer()
  const ordered = [...paths.values()].sort((a,b) => a.priority - b.priority)
  return {
    nearest(x: number, y: number, radius: number) {
      let best = radius * radius, hit: ApiRoad | undefined
      for (const r of roads) {
        const dx = r.x1-r.x0, dy = r.y1-r.y0, u = x*256-r.x0, v = y*256-r.y0
        const t = Math.max(0, Math.min(1, (u*dx+v*dy) / (dx*dx+dy*dy || 1)))
        const d = (u-t*dx)**2 + (v-t*dy)**2
        if (d < best - 1e-6 || (Math.abs(d-best) < 1e-6 && r.vc > (hit?.vc ?? 0))) {
          hit = r
          best = d
        }
      }
      return hit ? hit.vc.toFixed(3) + ' V/C · ' + Math.round(hit.peakFlow) + ' veh/h · ' + hit.speedKmh.toFixed(1) + ' km/h' : '—'
    },
    draw(ctx: CanvasRenderingContext2D, scale: number) {
      ctx.lineCap = 'round'
      const weight = Math.min(2, Math.max(0.75, Math.sqrt(scale / 4)))
      for (const l of ordered) {
        ctx.strokeStyle = l.color
        ctx.lineWidth = l.width * weight / scale
        ctx.stroke(l.path)
      }
      // Switch from block units to CSS pixels at the same map origin.
      ctx.save()
      ctx.scale(1 / scale, 1 / scale)
      drawInfrastructure(ctx, scale / 256)
      ctx.restore()
      ctx.lineWidth = 1 / scale
      ctx.strokeStyle = '#0a1522'
      for (const {color,radius,points} of markers.values()) {
        const r = radius * weight / scale
        ctx.beginPath()
        for (const [x,y] of points) {
          ctx.moveTo(x+r,y)
          ctx.arc(x,y,r,0,Math.PI*2)
        }
        ctx.fillStyle = color
        ctx.fill()
        ctx.stroke()
      }
      if (visible.gateways) for (const g of net.gateways) {
        const r = 5 / scale
        ctx.save()
        ctx.translate(g.x/256, g.y/256)
        ctx.beginPath()
        if (g.kind === 'BorderPortal') {
          ctx.moveTo(0,-1.3*r)
          ctx.lineTo(1.2*r,r)
          ctx.lineTo(-1.2*r,r)
          ctx.closePath()
        } else {
          if (g.kind === 'Airport') ctx.rotate(Math.PI/4)
          ctx.rect(-r,-r,2*r,2*r)
        }
        ctx.fillStyle = gatewayColors[g.kind]
        ctx.fill()
        ctx.stroke()
        if (g.kind === 'RailDepot') {
          ctx.fillStyle = '#301d19'
          ctx.beginPath()
          ctx.arc(0,0,2/scale,0,Math.PI*2)
          ctx.fill()
        }
        ctx.restore()
      }
    },
  }
}

function compass(ctx: CanvasRenderingContext2D, slot?: ApiMapSlotDto) {
  const dx = slot?.windDx ?? 0.895, dy = slot?.windDy ?? 0.446
  ctx.save()
  ctx.fillStyle = '#0b1524e8'
  ctx.beginPath()
  ctx.roundRect(10,10,140,56,7)
  ctx.fill()
  function arrow(x: number, angle: number, color: string) {
    ctx.save()
    ctx.translate(x,31)
    ctx.rotate(angle)
    ctx.fillStyle = color
    ctx.beginPath()
    ctx.moveTo(16,0)
    ctx.lineTo(-12,6)
    ctx.lineTo(-6,0)
    ctx.lineTo(-12,-6)
    ctx.fill()
    ctx.restore()
  }
  arrow(37,-41*Math.PI/180,'#f5f8ff')
  if (dx || dy) arrow(100,Math.atan2(dy,dx),'#56e4cd')
  ctx.font = '600 11px system-ui'
  ctx.textAlign = 'center'
  ctx.fillStyle = '#f5f8ff'
  ctx.fillText('N 49°',37,58)
  ctx.fillStyle = '#56e4cd'
  ctx.fillText(slot?.windLabel ?? 'WSW → ENE',100,58,87)
  ctx.restore()
}

type Props = {
  data: ApiSolveResponse; baseline?: ApiSolveResponse; slot?: ApiMapSlotDto
  selected?: ApiZoneDto; onSelect: (zone?: ApiZoneDto) => void
}
export function LiveMapCanvas({ data, baseline, slot, selected, onSelect }: Props) {
  const [choice, setChoice] = useState<LiveLayerId>('rent')
  const [visible, setVisible] = useState(defaults)
  const [expanded, setExpanded] = useState(true)
  const layer = !baseline && choice.endsWith('_diff') ? 'rent' : choice
  const grid = useMemo(() => unpack(data), [data])
  const base = useMemo(() => baseline && unpack(baseline), [baseline])
  const image = useMemo(() => raster(layer, grid, visible.farmland, base), [grid, base, layer, visible.farmland])
  const traffic = layer === 'traffic_vc'
  const network = useMemo(() => vectors(data.network, visible, traffic), [data.network, visible, traffic])
  const canvas = useRef<HTMLCanvasElement>(null)
  const readout = useRef<HTMLDivElement>(null)
  const camera = useRef({ x: 128, y: 128, zoom: 1 })
  const reset = useRef(() => {})
  const wasClick = useRef(false)
  useEffect(() => {
    const el = canvas.current!
    const ctx = el.getContext('2d')!
    const cam = camera.current
    let w = 0, h = 0, scale = 1, frame = 0
    let drag: { x: number; y: number; cx: number; cy: number; moved: boolean } | undefined
    let pointer: { x: number; y: number } | undefined
    function block(p: { x: number; y: number }) {
      return { x: (p.x-w/2)/scale+cam.x, y: (p.y-h/2)/scale+cam.y }
    }
    function describe() {
      const out = readout.current!
      const p = pointer && block(pointer)
      if (!p || p.x < 0 || p.y < 0 || p.x >= 256 || p.y >= 256) {
        out.textContent = 'Scroll to zoom · Drag to pan · Click a zone'
        return
      }
      const x = Math.floor(p.x), y = Math.floor(p.y), i = y*256+x
      const zone = grid.zones[grid.index[i]]
      const value = traffic ? network.nearest(p.x,p.y,6*256/scale) : image.read(i)
      out.textContent = 'Block (' + x + ', ' + y + ') · ' + (zone ? 'Zone #' + zone.id : grid.elevation[i] ? 'Unbuilt' : 'Ocean') + ' · ' + value
    }
    function draw() {
      frame = 0
      if (!w || !h) return
      ctx.setTransform(el.width/w,0,0,el.height/h,0,0)
      ctx.clearRect(0,0,w,h)
      ctx.save()
      ctx.translate(w/2-cam.x*scale,h/2-cam.y*scale)
      ctx.scale(scale,scale)
      ctx.imageSmoothingEnabled = false
      ctx.drawImage(image.canvas,0,0)
      network.draw(ctx,scale)
      if (selected) {
        ctx.beginPath()
        ctx.arc(selected.centerXCells/256,selected.centerYCells/256,Math.max(9/scale,0.65),0,2*Math.PI)
        ctx.lineWidth = 5/scale
        ctx.strokeStyle = '#0b3145'
        ctx.stroke()
        ctx.lineWidth = 2.5/scale
        ctx.strokeStyle = '#bfffff'
        ctx.stroke()
      }
      ctx.restore()
      compass(ctx,slot)
      describe()
    }
    function schedule() {
      scale = Math.min(w,h)/256*cam.zoom
      if (!frame) frame = requestAnimationFrame(draw)
    }
    function resize() {
      w = el.clientWidth
      h = el.clientHeight
      el.width = Math.round(w*devicePixelRatio)
      el.height = Math.round(h*devicePixelRatio)
      schedule()
    }
    reset.current = () => {
      Object.assign(cam,{ x:128, y:128, zoom:1 })
      schedule()
    }
    function wheel(e: WheelEvent) {
      e.preventDefault()
      if (drag) return
      pointer = { x:e.offsetX, y:e.offsetY }
      const anchor = block(pointer)
      const delta = e.deltaY * (e.deltaMode === 1 ? 16 : e.deltaMode === 2 ? h : 1)
      cam.zoom = Math.max(0.6,Math.min(64,cam.zoom*Math.exp(-delta*0.0016)))
      schedule()
      const next = block(pointer)
      cam.x += anchor.x-next.x
      cam.y += anchor.y-next.y
    }
    el.onpointerdown = e => {
      if (!e.isPrimary || e.button !== 0) return
      el.setPointerCapture(e.pointerId)
      drag = { x:e.offsetX, y:e.offsetY, cx:cam.x, cy:cam.y, moved:false }
    }
    el.onpointermove = e => {
      if (!e.isPrimary) return
      pointer = { x:e.offsetX, y:e.offsetY }
      if (!drag) return describe()
      const dx = e.offsetX-drag.x, dy = e.offsetY-drag.y
      if (!drag.moved && Math.hypot(dx,dy) <= 4) return
      drag.moved = true
      cam.x = drag.cx-dx/scale
      cam.y = drag.cy-dy/scale
      schedule()
    }
    el.onpointerup = e => {
      if (!drag || !e.isPrimary) return
      wasClick.current = !drag.moved && Math.hypot(e.offsetX-drag.x,e.offsetY-drag.y) <= 4
      if (wasClick.current) {
        const { x,y } = block({ x:e.offsetX,y:e.offsetY })
        onSelect(x>=0 && y>=0 && x<256 && y<256 ? grid.zones[grid.index[Math.floor(y)*256+Math.floor(x)]] : undefined)
      }
      drag = undefined
    }
    el.onlostpointercapture = () => { drag = undefined }
    el.onpointerleave = () => { pointer = undefined; describe() }
    el.ondblclick = () => { if (wasClick.current) reset.current() }
    el.addEventListener('wheel',wheel,{ passive:false })
    const observer = new ResizeObserver(resize)
    observer.observe(el)
    window.addEventListener('resize',resize)
    resize()
    return () => {
      observer.disconnect()
      window.removeEventListener('resize',resize)
      el.removeEventListener('wheel',wheel)
      el.onpointerdown = el.onpointermove = el.onpointerup = el.onlostpointercapture = el.onpointerleave = el.ondblclick = null
      cancelAnimationFrame(frame)
    }
  }, [image, grid, network, selected, slot, onSelect, traffic])

  return <section className="live-map">
    <div className="map-tools row">
      <select aria-label="Diagnostic overlay" value={layer} onChange={e => setChoice(e.target.value as LiveLayerId)}>
        {(Object.keys(layers) as LiveLayerId[]).filter(k => baseline || !k.endsWith('_diff')).map(k =>
          <option value={k} key={k}>{layers[k].title}</option>)}
      </select>
      <button aria-expanded={expanded} onClick={() => setExpanded(!expanded)}>Layers {expanded ? '−' : '+'}</button>
      <button onClick={() => reset.current()}>Reset View</button>
    </div>
    {expanded && <div className="vector-strip row">
      {(Object.keys(labels) as (keyof VectorLayerToggles)[]).map(k =>
        <label key={k}><input type="checkbox" checked={visible[k]} onChange={() => setVisible({ ...visible, [k]: !visible[k] })}/>
          {!traffic && k === 'highways' && <InfraSwatch kind="Highway"/>}
          {!traffic && k === 'arterials' && <InfraSwatch kind="Boulevard"/>}
          {k === 'rail' && <InfraSwatch kind="Subway"/>}
          {k === 'stations' && <InfraSwatch kind="Hub"/>}
          {labels[k]}</label>)}
      <details><summary>Symbol key</summary>
        <div className="row">
          {!traffic && <><span><InfraSwatch kind="Highway"/> Highway</span><span><InfraSwatch kind="Boulevard"/> Boulevard</span></>}
          <span style={{color:'#3ee5ce'}}>• 1,800 veh/h</span><span style={{color:'#ffda66'}}>● 3,600 veh/h</span>
          {(Object.keys(rail) as RailMode[]).map(mode =>
            <span key={mode}><InfraSwatch kind={mode}/> {rail[mode].label}</span>)}
          <span><InfraSwatch kind="Hub"/> Interchange</span>
          {Object.entries(gatewayColors).map(([k,c],i) => <span key={k} style={{color:c}}>{['■','◆','▲','⊡'][i]} {k.replace(/([a-z])([A-Z])/g,'$1 $2')}</span>)}
        </div>
      </details>
    </div>}
    <div className="live-viewport">
      <canvas ref={canvas} aria-label="Interactive city map"/>
      <div className="map-hud">
        <div className="map-scale">
          <strong>{layers[layer].title}</strong>
          <div className="scale-stops">{layers[layer].colors.map((c,i) =>
            <span key={i}><i style={{background:c}}/>{stopLabel(layer,i)}</span>)}</div>
          {traffic && <small>{visible.highways || visible.arterials ? 'Peak directional ratio' : 'Enable highways or boulevards'}</small>}
          {layer === 'zoning' && <small>Terrain · no override</small>}
          {layer.endsWith('_diff') && <small>Current − baseline · gray where unmatched</small>}
        </div>
        <div ref={readout} className="readout"/>
      </div>
    </div>
  </section>
}
