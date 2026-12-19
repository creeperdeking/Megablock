import { EnvironmentReadout, environmentMap, lerp, rgb, warmRamp } from './environment'
import { useEffect, useMemo, useRef, useState } from 'react'
import { classicRail, classicRoads } from './infraStyle'
import { ClassicKey } from './InfraSwatch'
import type { MapLayer, NycCompareData, NycZoneRecord } from './types'

interface Props {
  nyc: NycCompareData
  cityKey?: 'nyc' | 'dfw' | 'london'
  layer: MapLayer
  useTimetable: boolean
  arterialView: 'corridors' | 'quadtree'
  selectedZone: number
  onSelectZone: (zoneId: number) => void
}

function blueRamp(t: number): string {
  const c = Math.max(0, Math.min(1, t))
  return rgb(lerp(236, 21, c), lerp(244, 78, c), lerp(250, 168, c))
}

function divergingRamp(val: number, maxAbs: number): string {
  const t = Math.max(-1, Math.min(1, val / Math.max(1e-6, maxAbs)))
  if (t < 0) {
    const k = -t
    return rgb(lerp(245, 29, k), lerp(245, 104, k), lerp(245, 196, k))
  }
  return rgb(lerp(245, 217, t), lerp(245, 72, t), lerp(245, 38, t))
}

function carOwnRamp(t: number): string {
  const c = Math.max(0, Math.min(1, t))
  if (c < 0.5) {
    const k = c / 0.5
    return rgb(lerp(18, 244, k), lerp(148, 232, k), lerp(136, 178, k))
  }
  const k = (c - 0.5) / 0.5
  return rgb(lerp(244, 198, k), lerp(232, 82, k), lerp(178, 52, k))
}

function vcColor(vc: number): string {
  if (vc < 0.6) return '#2f9e44'
  if (vc < 0.95) return '#f08c00'
  if (vc < 1.35) return '#e03131'
  return '#862e9c'
}

export function NycMapCanvas({ nyc, cityKey = 'nyc', layer, useTimetable, arterialView, selectedZone, onSelectZone }: Props) {
  const isDfw = cityKey === 'dfw'
  const isLon = cityKey === 'london'
  const cityTag = isDfw ? 'DFW' : isLon ? 'London' : 'NYC'
  const canvasRef = useRef<HTMLCanvasElement | null>(null)
  const [zoom, setZoom] = useState(isDfw ? 1.2 : isLon ? 1.45 : 1.35)
  const [pan, setPan] = useState(isDfw ? { x: 4, y: 4 } : isLon ? { x: 0, y: 0 } : { x: 2, y: 12 })
  const [hoverZone, setHoverZone] = useState<number | null>(null)

  useEffect(() => {
    setZoom(isDfw ? 1.2 : isLon ? 1.45 : 1.35)
    setPan(isDfw ? { x: 4, y: 4 } : isLon ? { x: 0, y: 0 } : { x: 2, y: 12 })
  }, [isDfw, isLon])
  const dragRef = useRef<{ dragging: boolean; sx: number; sy: number; px: number; py: number; moved: boolean }>({
    dragging: false, sx: 0, sy: 0, px: 0, py: 0, moved: false,
  })

  const gridLookup = useMemo(() => {
    const arr = new Int16Array(256 * 256).fill(-1)
    for (const [bx, by, zid] of nyc.blocks) arr[by * 256 + bx] = zid
    return arr
  }, [nyc.blocks])

  const network = useMemo(() => {
    if (layer === 'traffic_vc') return null
    const net = classicRoads(nyc, true)
    classicRail(net, nyc.railLines)
    return { net, draw: net.renderer() }
  }, [nyc, layer])

  const { zoneColors, legend } = useMemo(() => {
    const n = nyc.zones.length
    const colors = new Array<string>(n)

    if (layer === 'nuisance' || layer === 'desirability') {
      return environmentMap(layer, nyc.zones.map(z => z[layer]), cityTag, nyc.meta.windLabel)
    }

    if (layer === 'traffic_vc') {
      for (let i = 0; i < n; i++) colors[i] = '#e7e5de'
      return {
        zoneColors: colors,
        legend: {
          title: `${cityTag} 3-Tier Roads: Highways (bold) & Major Arterials (thin)`,
          items: [
            { color: '#2f9e44', label: 'v/c < 0.6' },
            { color: '#f08c00', label: '0.6–0.95' },
            { color: '#e03131', label: '0.95–1.35' },
            { color: '#862e9c', label: '> 1.35' },
          ],
        },
      }
    }

    if (layer === 'mm_car_own' || layer === 'mm_car_real') {
      for (let i = 0; i < n; i++) {
        const z = nyc.zones[i]
        const v = layer === 'mm_car_real' ? z.realCarOwn : (useTimetable ? z.carOwnB : z.carOwnA)
        colors[i] = layer === 'mm_car_real' && v <= 0 ? '#ddd' : carOwnRamp((v - 20) / 80)
      }
      return {
        zoneColors: colors,
        legend: {
          title: layer === 'mm_car_real'
            ? `${cityTag} Real Car Ownership (%)`
            : `${cityTag} Model Car Ownership (${useTimetable ? (isLon ? 'UK Policy' : `${cityTag} Headways`) : 'Strict LA Params'})`,
          items: [
            { color: carOwnRamp(0.05), label: '20% (Core transit)' },
            { color: carOwnRamp(0.5), label: '60% (Mixed urban)' },
            { color: carOwnRamp(0.95), label: '95%+ (Car suburb)' },
          ],
        },
      }
    }

    if (layer === 'mm_car_resid') {
      for (let i = 0; i < n; i++) {
        const z = nyc.zones[i]
        const pred = useTimetable ? z.carOwnB : z.carOwnA
        colors[i] = z.realCarOwn > 0 ? divergingRamp(pred - z.realCarOwn, 20) : '#ddd'
      }
      return {
        zoneColors: colors,
        legend: {
          title: `${cityTag} Car Ownership Residual: Model − ${isLon ? 'UK Census 2011' : 'Real ACS 2019'} (pp)`,
          items: [
            { color: divergingRamp(-15, 20), label: '−15 pp (model lower)' },
            { color: '#f5f5f5', label: 'Close match' },
            { color: divergingRamp(15, 20), label: '+15 pp (model higher)' },
          ],
        },
      }
    }

    if (layer === 'freight_access') {
      for (let i = 0; i < n; i++) {
        const fa = nyc.zones[i].freightAccess ?? 1.0
        const t = Math.max(0, Math.min(1, (fa - 0.35) / 1.85))
        colors[i] = warmRamp(t)
      }
      return {
        zoneColors: colors,
        legend: {
          title: `${cityTag} Industrial Freight Access (Median = 1.0×)`,
          items: [
            { color: warmRamp(0.05), label: '0.4× (remote)' },
            { color: warmRamp(0.35), label: '1.0× (median)' },
            { color: warmRamp(0.95), label: '2.2×+ (port / rail hub)' },
            { color: '#1d4ed8', label: '⚓ Seaport' },
            { color: '#7c3aed', label: '✈ Airport' },
            { color: '#475569', label: '◆ Border Portal' },
          ],
        },
      }
    }

    if (layer === 'mm_transit' || layer === 'mm_rail' || layer === 'mm_walkbike') {
      const cap = layer === 'mm_walkbike' ? (isDfw ? 12 : 25) : (isDfw ? 25 : 70)
      for (let i = 0; i < n; i++) {
        const z = nyc.zones[i]
        const v = layer === 'mm_transit' ? (useTimetable ? z.transitB : z.transitA) : layer === 'mm_rail' ? z.railA : z.walkBikeA
        colors[i] = v > 0.3 ? blueRamp(Math.pow(Math.min(1, v / cap), 0.7)) : '#eeece6'
      }
      return {
        zoneColors: colors,
        legend: {
          title: `${cityTag} ${layer === 'mm_transit' ? 'Transit Share (Rail + Bus)' : layer === 'mm_rail' ? 'Rail Share' : 'Walk + Bike Share'}${useTimetable && layer !== 'mm_transit' ? ' (strict)' : ''}`,
          items: [
            { color: blueRamp(0.15), label: `${Math.round(cap * 0.15)}%` },
            { color: blueRamp(0.55), label: `${Math.round(cap * 0.55)}%` },
            { color: blueRamp(0.95), label: `${cap}%+` },
          ],
        },
      }
    }

    // Rent layers (rent_pred / rent_real / rent_residual)
    const curSym = isLon ? '£' : '$'
    if (layer === 'rent_residual') {
      const rSpan = isDfw ? 110 : isLon ? 160 : 220
      for (let i = 0; i < n; i++) {
        const z = nyc.zones[i]
        colors[i] = z.realRentRm > 0 ? divergingRamp(z.rent - z.realRentRm, rSpan) : '#ddd'
      }
      return {
        zoneColors: colors,
        legend: {
          title: `${cityTag} Rent Residual: Model − ${isLon ? 'ONS/VOA 2019–20 (£/rm/mo)' : 'Real ACS 2019 ($/rm/mo)'}`,
          items: [
            { color: divergingRamp(-rSpan * 0.9, rSpan), label: 'Under-predicted' },
            { color: '#f5f5f5', label: 'Close match' },
            { color: divergingRamp(rSpan * 0.9, rSpan), label: 'Over-predicted' },
          ],
        },
      }
    }

    const isRealRent = layer === 'rent_real'
    const rMin = isDfw ? 120 : isLon ? 140 : 220
    const rRange = isDfw ? 260 : isLon ? 440 : 560
    for (let i = 0; i < n; i++) {
      const z = nyc.zones[i]
      const r = isRealRent ? z.realRentRm : z.rent
      colors[i] = r > 0 ? warmRamp((r - rMin) / rRange) : '#ddd'
    }
    return {
      zoneColors: colors,
      legend: {
        title: isRealRent
          ? (isLon ? `${cityTag} Real ONS/VOA 2019–20 Rent / Room (£/mo)` : `${cityTag} Real ACS 2019 Rent / Room ($/mo)`)
          : `${cityTag} Model Rent / Room (${curSym}/mo)`,
        items: [
          { color: warmRamp(0.05), label: `${curSym}${Math.round(rMin + 0.05 * rRange)}/rm` },
          { color: warmRamp(0.45), label: `${curSym}${Math.round(rMin + 0.45 * rRange)}/rm` },
          { color: warmRamp(0.95), label: `${curSym}${Math.round(rMin + 0.95 * rRange)}+/rm` },
        ],
      },
    }
  }, [nyc, isDfw, isLon, cityTag, layer, useTimetable])

  useEffect(() => {
    const canvas = canvasRef.current
    if (!canvas) return
    const ctx = canvas.getContext('2d')
    if (!ctx) return

    const dpr = window.devicePixelRatio || 1
    const rect = canvas.getBoundingClientRect()
    const w = Math.max(300, Math.round(rect.width))
    const h = Math.max(300, Math.round(rect.height))
    if (canvas.width !== Math.round(w * dpr) || canvas.height !== Math.round(h * dpr)) {
      canvas.width = Math.round(w * dpr)
      canvas.height = Math.round(h * dpr)
    }

    ctx.setTransform(dpr, 0, 0, dpr, 0, 0)
    // Water / empty-land backdrop (Ocean blue for NYC islands; soft pale slate for DFW reservoirs & ranchland)
    ctx.fillStyle = isDfw ? '#e6e8e3' : '#cfe1ef'
    ctx.fillRect(0, 0, w, h)

    const scale = (Math.min(w, h) / 235) * zoom
    const toScreenX = (bx: number) => w * 0.5 + (bx - 128 - pan.x) * scale
    const toScreenY = (by: number) => h * 0.5 + (by - 128 - pan.y) * scale

    // 1. Land blocks colored by zone or porous surface traffic load (identical to LA!)
    const bPx = Math.max(1.2, scale + 0.45)
    for (const blk of nyc.blocks) {
      const bx = blk[0], by = blk[1], zid = blk[2], baseSurf = blk[3] ?? 0
      const sx = toScreenX(bx)
      const sy = toScreenY(by)
      if (sx < -bPx || sy < -bPx || sx > w + bPx || sy > h + bPx) continue
      if (layer === 'traffic_vc') {
        const intensity = Math.min(1, baseSurf / 5500)
        ctx.fillStyle = intensity > 0.15
          ? rgb(lerp(232, 185, intensity), lerp(230, 175, intensity), lerp(223, 155, intensity))
          : '#e9e7e0'
      } else {
        ctx.fillStyle = zoneColors[zid]
      }
      ctx.fillRect(sx, sy, bPx, bPx)
    }

    // 1a. Optional Quadtree cell outlines when viewing solver graph on traffic_vc
    if (layer === 'traffic_vc' && arterialView === 'quadtree' && nyc.quadCells) {
      ctx.strokeStyle = 'rgba(100, 116, 139, 0.25)'
      ctx.lineWidth = 0.7
      for (const [qx, qy, qsize] of nyc.quadCells) {
        const sx = toScreenX(qx), sy = toScreenY(qy)
        const sPx = qsize * scale
        if (sx + sPx < 0 || sy + sPx < 0 || sx > w || sy > h) continue
        ctx.strokeRect(sx, sy, sPx, sPx)
      }
    }

    // 1b. Major Arterials overlay on traffic_vc (matching LA Map Corridors vs Quadtree Graph!)
    if (layer === 'traffic_vc') {
      ctx.lineCap = 'round'
      if (arterialView === 'corridors' && nyc.arterialRoads) {
        for (const seg of nyc.arterialRoads) {
          const [x0, y0, x1, y1, lanes, isTrunk, , bVc] = seg
          const sx0 = toScreenX(x0), sy0 = toScreenY(y0)
          const sx1 = toScreenX(x1), sy1 = toScreenY(y1)
          if (Math.max(sx0, sx1) < -10 || Math.min(sx0, sx1) > w + 10 || Math.max(sy0, sy1) < -10 || Math.min(sy0, sy1) > h + 10) continue
          ctx.beginPath()
          ctx.moveTo(sx0, sy0)
          ctx.lineTo(sx1, sy1)
          ctx.strokeStyle = bVc < 0.55 ? 'rgba(71, 128, 168, 0.58)' : bVc < 0.9 ? 'rgba(232, 137, 12, 0.78)' : 'rgba(214, 48, 49, 0.88)'
          ctx.lineWidth = Math.max(0.75, (0.45 + lanes * 0.22 + isTrunk * 0.35) * Math.sqrt(zoom))
          ctx.stroke()
        }
      } else if (nyc.arterials) {
        for (const art of nyc.arterials) {
          const [x0, y0, x1, y1, bFlow, bVc] = art
          if (bFlow < 350) continue
          const sx0 = toScreenX(x0), sy0 = toScreenY(y0)
          const sx1 = toScreenX(x1), sy1 = toScreenY(y1)
          if (Math.max(sx0, sx1) < -10 || Math.min(sx0, sx1) > w + 10 || Math.max(sy0, sy1) < -10 || Math.min(sy0, sy1) > h + 10) continue
          ctx.beginPath()
          ctx.moveTo(sx0, sy0)
          ctx.lineTo(sx1, sy1)
          ctx.strokeStyle = bVc < 0.55 ? 'rgba(71, 128, 168, 0.55)' : bVc < 0.9 ? 'rgba(232, 137, 12, 0.72)' : 'rgba(214, 48, 49, 0.85)'
          ctx.lineWidth = Math.max(0.8, Math.min(2.2, (bFlow / 2500) * 1.4) * Math.sqrt(zoom))
          ctx.stroke()
        }
      }
    }

    if (network) {
      network.draw(ctx, scale, toScreenX(0), toScreenY(0))
    } else {
      for (const hw of nyc.highways) {
        const [x0, y0, x1, y1, lanes = 3, , baseVc = 0] = hw
        const sx0 = toScreenX(x0), sy0 = toScreenY(y0)
        const sx1 = toScreenX(x1), sy1 = toScreenY(y1)
        if (Math.max(sx0, sx1) < -10 || Math.min(sx0, sx1) > w + 10 || Math.max(sy0, sy1) < -10 || Math.min(sy0, sy1) > h + 10) continue
        ctx.beginPath()
        ctx.moveTo(sx0, sy0)
        ctx.lineTo(sx1, sy1)
        ctx.strokeStyle = vcColor(baseVc)
        ctx.lineWidth = Math.max(1.2, (0.55 + lanes * 0.35) * Math.sqrt(zoom))
        ctx.stroke()
      }
    }

    // 4. Selected zone highlight
    const sel = nyc.zones[selectedZone]
    if (sel) {
      ctx.beginPath()
      ctx.arc(toScreenX(sel.cx), toScreenY(sel.cy), Math.max(6, 4.5 * zoom), 0, Math.PI * 2)
      ctx.fillStyle = 'rgba(17, 24, 39, 0.18)'
      ctx.fill()
      ctx.lineWidth = 2.4
      ctx.strokeStyle = '#111827'
      ctx.stroke()
    }

    // Draw Seaport, Airport & Border Portal gateway markers on Freight Access layer
    if (layer === 'freight_access' && nyc.gateways) {
      for (const gw of nyc.gateways) {
        const sx = toScreenX(gw.x), sy = toScreenY(gw.y)
        if (sx < -20 || sx > w + 20 || sy < -20 || sy > h + 20) continue
        const r = gw.kind === 'seaport' ? 7 : gw.kind === 'airport' ? 6 : 5
        ctx.save()
        ctx.beginPath()
        if (gw.kind === 'borderportal') {
          ctx.moveTo(sx, sy - r)
          ctx.lineTo(sx + r, sy)
          ctx.lineTo(sx, sy + r)
          ctx.lineTo(sx - r, sy)
          ctx.closePath()
          ctx.fillStyle = '#475569'
        } else {
          ctx.arc(sx, sy, r, 0, Math.PI * 2)
          ctx.fillStyle = gw.kind === 'seaport' ? '#1d4ed8' : '#7c3aed'
        }
        ctx.fill()
        ctx.lineWidth = 2
        ctx.strokeStyle = '#ffffff'
        ctx.stroke()
        ctx.font = '700 10px system-ui, -apple-system, sans-serif'
        ctx.textAlign = 'center'
        const lbl = gw.kind === 'seaport' ? `⚓ ${gw.name}` : gw.kind === 'airport' ? `✈ ${gw.name}` : gw.name
        ctx.lineWidth = 3
        ctx.strokeStyle = 'rgba(255,255,255,0.92)'
        ctx.strokeText(lbl, sx, sy - r - 4)
        ctx.fillStyle = gw.kind === 'seaport' ? '#1e3a8a' : gw.kind === 'airport' ? '#5b21b6' : '#334155'
        ctx.fillText(lbl, sx, sy - r - 4)
        ctx.restore()
      }
    }

    // 5. City Landmarks
    const landmarks: [string, number, number][] = isDfw
      ? [
          ['Dallas', 153, 134],
          ['Fort Worth', 88, 137],
          ['Arlington', 115, 140],
          ['DFW Airport', 123, 116],
          ['Plano', 165, 99],
          ['Frisco', 150, 80],
          ['McKinney', 175, 73],
          ['Denton', 112, 71],
          ['Garland', 173, 115],
          ['Irving', 134, 128],
          ['Waxahachie', 147, 191],
          ['Weatherford', 31, 137],
        ]
      : isLon
        ? [
            ['City of London', 128, 127],
            ['West End', 121, 129],
            ['Canary Wharf', 136, 131],
            ['Heathrow', 94, 135],
            ['Croydon', 128, 149],
            ['Reading', 48, 136],
            ['Guildford', 84, 168],
            ['Brighton', 124, 226],
            ['Oxford', 23, 93],
            ['Milton Keynes', 68, 51],
            ['Luton', 101, 74],
            ['Cambridge', 147, 28],
            ['Southend', 198, 124],
            ['Canterbury', 232, 162],
          ]
        : [
            ['Midtown', 128, 146],
            ['Lower Manh.', 129, 155],
            ['Brooklyn', 136, 160],
            ['Queens', 143, 138],
            ['Bronx', 129, 127],
            ['Staten Isl.', 124, 177],
            ['Newark', 111, 159],
            ['White Plains', 130, 99],
            ['Stamford', 150, 85],
            ['Hempstead LI', 167, 133],
            ['New Brunswick', 102, 205],
          ]
    ctx.font = '600 11px system-ui, -apple-system, sans-serif'
    ctx.textAlign = 'center'
    for (const [name, lx, ly] of landmarks) {
      const sx = toScreenX(lx), sy = toScreenY(ly)
      if (sx < 15 || sx > w - 15 || sy < 15 || sy > h - 15) continue
      ctx.lineWidth = 3
      ctx.strokeStyle = 'rgba(255,255,255,0.88)'
      ctx.strokeText(name, sx, sy)
      ctx.fillStyle = '#1f2937'
      ctx.fillText(name, sx, sy)
    }
  }, [nyc, isDfw, isLon, layer, arterialView, zoom, pan, zoneColors, selectedZone, network])

  const screenToBlock = (clientX: number, clientY: number) => {
    const canvas = canvasRef.current
    if (!canvas) return null
    const rect = canvas.getBoundingClientRect()
    const scale = (Math.min(rect.width, rect.height) / 235) * zoom
    const bx = Math.floor(128 + pan.x + (clientX - rect.left - rect.width * 0.5) / scale)
    const by = Math.floor(128 + pan.y + (clientY - rect.top - rect.height * 0.5) / scale)
    if (bx < 0 || bx >= 256 || by < 0 || by >= 256) return null
    return { bx, by, zid: gridLookup[by * 256 + bx] }
  }

  const hoverRec: NycZoneRecord | null = hoverZone !== null && hoverZone >= 0 ? nyc.zones[hoverZone] : null

  return (
    <div className="map-shell">
      <div className="map-toolbar">
        <div className="legend-row">
          <span className="legend-title">{legend.title}</span>
          <div className="legend-items">
            {network && <ClassicKey network={network.net}/>}
            {legend.items.map((it) => (
              <span key={it.label} className="legend-chip">
                <i style={{ background: it.color }} />
                {it.label}
              </span>
            ))}
          </div>
        </div>
        <div className="zoom-btns">
          <button onClick={() => setZoom((z) => Math.min(6, +(z * 1.3).toFixed(2)))} title="Zoom in">+</button>
          <button onClick={() => setZoom((z) => Math.max(0.8, +(z / 1.3).toFixed(2)))} title="Zoom out">−</button>
          <button onClick={() => { setZoom(isDfw ? 2.1 : isLon ? 2.8 : 2.6); setPan(isDfw ? { x: 5, y: 6 } : isLon ? { x: 0, y: 0 } : { x: 3, y: 20 }) }}>{isDfw ? 'DFW Core' : isLon ? 'London Core' : 'NYC Core'}</button>
          <button onClick={() => { setZoom(1.15); setPan(isDfw ? { x: 2, y: 2 } : isLon ? { x: 0, y: 0 } : { x: 2, y: 10 }) }}>Fit Metro</button>
        </div>
      </div>

      <div className="canvas-wrap">
        <canvas
          ref={canvasRef}
          className="la-canvas"
          onWheel={(e) => {
            e.preventDefault()
            setZoom((z) => Math.max(0.8, Math.min(6, z * (e.deltaY < 0 ? 1.15 : 0.87))))
          }}
          onMouseDown={(e) => {
            dragRef.current = { dragging: true, sx: e.clientX, sy: e.clientY, px: pan.x, py: pan.y, moved: false }
          }}
          onMouseMove={(e) => {
            const d = dragRef.current
            if (d.dragging) {
              const canvas = canvasRef.current
              if (!canvas) return
              const rect = canvas.getBoundingClientRect()
              const scale = (Math.min(rect.width, rect.height) / 235) * zoom
              const dx = e.clientX - d.sx, dy = e.clientY - d.sy
              if (Math.hypot(dx, dy) > 4) d.moved = true
              setPan({ x: d.px - dx / scale, y: d.py - dy / scale })
              return
            }
            const hit = screenToBlock(e.clientX, e.clientY)
            setHoverZone(hit && hit.zid >= 0 ? hit.zid : null)
          }}
          onMouseUp={(e) => {
            const d = dragRef.current
            d.dragging = false
            if (!d.moved) {
              const hit = screenToBlock(e.clientX, e.clientY)
              if (hit && hit.zid >= 0) onSelectZone(hit.zid)
            }
          }}
          onMouseLeave={() => { dragRef.current.dragging = false; setHoverZone(null) }}
        />

        {hoverRec && (
          <div className="map-tooltip">
            <strong>{cityTag} Zone #{hoverRec.id} · {hoverRec.region}</strong>
            <div className="muted">{hoverRec.pumaName.slice(0, 56)}</div>
            <div className="tt-grid">
              <EnvironmentReadout {...hoverRec} />
              <span>Model Car Own: <b>{useTimetable ? hoverRec.carOwnB : hoverRec.carOwnA}%</b></span>
              <span>{isLon ? 'UK Census 2011' : 'Real ACS 2019'}: <b>{hoverRec.realCarOwn}%</b></span>
              <span>Transit / Rail{useTimetable && ' (strict rail)'}: <b>{useTimetable ? hoverRec.transitB : hoverRec.transitA}% / {hoverRec.railA}%</b></span>
              <span>Rent (Mod/{isLon ? 'VOA' : 'ACS'}): <b>{isLon ? '£' : '$'}{hoverRec.rent} / {isLon ? '£' : '$'}{hoverRec.realRentRm}</b></span>
              {hoverRec.freightAccess != null && (
                <span>Freight / Air Access: <b>{hoverRec.freightAccess.toFixed(2)}× / {(hoverRec.airportAccess ?? 1).toFixed(2)}×</b></span>
              )}
            </div>
          </div>
        )}
      </div>
    </div>
  )
}
