import { growthFrame } from './growth'
import { EnvironmentReadout, environmentMap, lerp, rgb, warmRamp } from './environment'
import { useEffect, useMemo, useRef, useState } from 'react'
import { Infrastructure, classicRail, classicRoads } from './infraStyle'
import { ClassicKey } from './InfraSwatch'
import type { RailMode } from './liveTypes'
import type { ExplorerData, GrowthData, GrowthPolicyId, MapLayer, MultiModeData, MultiModeScenarioId, ZoneRecord } from './types'

const RAIL_MODES: readonly RailMode[] = ['Subway', 'LightRail', 'CommuterRail', 'FreightRail']

interface Props {
  data: ExplorerData
  multiMode: MultiModeData | null
  mmScenario: MultiModeScenarioId
  growth: GrowthData | null
  growthPolicy: GrowthPolicyId
  growthSnapIdx: number
  layer: MapLayer
  selectedZone: number
  odSource: 'sim' | 'real'
  arterialView: 'corridors' | 'quadtree'
  devMaxDu: number
  onSelectZone: (zoneId: number) => void
}

function blueRamp(t: number): string {
  const c = Math.max(0, Math.min(1, t))
  return rgb(lerp(236, 21, c), lerp(244, 78, c), lerp(250, 168, c))
}

// Diverging blue (-) / white (0) / orange-red (+)
function divergingRamp(val: number, maxAbs: number): string {
  const t = Math.max(-1, Math.min(1, val / Math.max(1e-6, maxAbs)))
  if (t < 0) {
    const k = -t
    return rgb(lerp(245, 29, k), lerp(245, 104, k), lerp(245, 196, k))
  }
  return rgb(lerp(245, 217, t), lerp(245, 72, t), lerp(245, 38, t))
}

// Car ownership ramp: teal (car-light urban) -> pale yellow (mixed) -> warm amber/rust (car-dependent)
function carOwnRamp(pct: number): string {
  // Maps 30% -> 0.0, 100% -> 1.0 (or 0% -> 0.0 for 1860/1925)
  const c = Math.max(0, Math.min(1, pct))
  if (c < 0.5) {
    const k = c / 0.5
    return rgb(lerp(18, 244, k), lerp(148, 232, k), lerp(136, 178, k))
  }
  const k = (c - 0.5) / 0.5
  return rgb(lerp(244, 198, k), lerp(232, 82, k), lerp(178, 52, k))
}

// Freeway v/c color: green -> amber -> red -> dark magenta
function vcColor(vc: number): string {
  if (vc < 0.6) return '#2f9e44'
  if (vc < 0.95) return '#f08c00'
  if (vc < 1.35) return '#e03131'
  return '#862e9c'
}

export function LaMapCanvas({ data, multiMode, mmScenario, growth, growthPolicy, growthSnapIdx, layer, selectedZone, odSource, arterialView, devMaxDu, onSelectZone }: Props) {
  const canvasRef = useRef<HTMLCanvasElement | null>(null)
  const [zoom, setZoom] = useState(1.15)
  const [pan, setPan] = useState({ x: -20, y: -15 }) // in block units offset from center
  const [hoverZone, setHoverZone] = useState<number | null>(null)
  const [show, setShow] = useState({ highways: true, boulevards: true, rail: true, labels: true })
  const dragRef = useRef<{ dragging: boolean; sx: number; sy: number; px: number; py: number; moved: boolean }>({
    dragging: false, sx: 0, sy: 0, px: 0, py: 0, moved: false,
  })

  // Lookup grid [by * 256 + bx] -> zoneId for instant click/hover hit-testing
  const gridLookup = useMemo(() => {
    const arr = new Int16Array(256 * 256).fill(-1)
    for (const [bx, by, zid] of data.blocks) {
      arr[by * 256 + bx] = zid
    }
    return arr
  }, [data.blocks])

  // Precompute per-zone colors for the active layer
  const { id: policy, label, snap } = growthFrame(growth, growthPolicy, growthSnapIdx)
  const { zoneColors, legend } = useMemo(() => {
    const n = data.zones.length
    const colors = new Array<string>(n)
    const od = odSource === 'sim' ? data.simOd : data.realOd

    if (layer === 'nuisance' || layer === 'desirability') {
      return environmentMap(layer, data.zones.map(z => z[layer]), 'LA', data.meta.windLabel)
    }

    if (layer === 'traffic_vc') {
      for (let i = 0; i < n; i++) colors[i] = '#e7e5de'
      return {
        zoneColors: colors,
        legend: { title: '3-Tier Roads: Highways (bold) & Major Arterials (thin)', items: [
          { color: '#2f9e44', label: 'v/c < 0.6' },
          { color: '#f08c00', label: '0.6–0.95' },
          { color: '#e03131', label: '0.95–1.35' },
          { color: '#862e9c', label: '> 1.35' },
        ]},
      }
    }

    if (layer === 'i405_diff') {
      for (let i = 0; i < n; i++) colors[i] = '#eae8e1'
      return {
        zoneColors: colors,
        legend: { title: 'I-405 Sepulveda Closure: Flow Change', items: [
          { color: '#1d68c4', label: 'Less traffic (closed / relieved)' },
          { color: '#d94826', label: 'Diverted traffic (+surface / +101)' },
          { color: '#111827', label: 'Closed I-405 links' },
        ]},
      }
    }

    if (layer === 'commute_origins' || layer === 'commute_dests') {
      const vals = new Float64Array(n)
      let maxV = 1
      for (let i = 0; i < n; i++) {
        const v = layer === 'commute_origins' ? od[i * n + selectedZone] : od[selectedZone * n + i]
        vals[i] = v
        if (v > maxV) maxV = v
      }
      for (let i = 0; i < n; i++) {
        const t = Math.pow(vals[i] / maxV, 0.45)
        colors[i] = vals[i] > 0 ? blueRamp(t) : '#eeece6'
      }
      return {
        zoneColors: colors,
        legend: {
          title: `${odSource === 'sim' ? 'Model' : 'Real LODES 2019'}: ${layer === 'commute_origins' ? 'Where workers here LIVE' : 'Where residents here WORK'}`,
          items: [
            { color: blueRamp(0.15), label: 'Few trips' },
            { color: blueRamp(0.55), label: 'Moderate' },
            { color: blueRamp(0.95), label: `Peak (${Math.round(maxV).toLocaleString()})` },
          ],
        },
      }
    }

    if (layer === 'rent_pred' || layer === 'rent_real' || layer === 'rent_nocoast') {
      for (let i = 0; i < n; i++) {
        const z = data.zones[i]
        const r = layer === 'rent_pred' ? z.rent : layer === 'rent_real' ? z.realRentRm : z.rentNoCoast
        colors[i] = r > 0 ? warmRamp((r - 220) / 460) : '#ddd'
      }
      return {
        zoneColors: colors,
        legend: {
          title: layer === 'rent_real' ? 'Real ACS 2019 Median Rent / Room' : layer === 'rent_nocoast' ? 'Model Rent / Room (No Coast)' : 'Model Rent / Room',
          items: [
            { color: warmRamp(0.05), label: '$240/rm' },
            { color: warmRamp(0.42), label: '$415 (LA median)' },
            { color: warmRamp(0.95), label: '$660+/rm' },
          ],
        },
      }
    }

    if (layer === 'rent_residual') {
      for (let i = 0; i < n; i++) {
        const z = data.zones[i]
        const diff = z.realRentRm > 0 ? z.rent - z.realRentRm : 0
        colors[i] = divergingRamp(diff, 220)
      }
      return {
        zoneColors: colors,
        legend: {
          title: 'Model Residual (Predicted − Real ACS Rent/Room)',
          items: [
            { color: divergingRamp(-200, 220), label: 'Under-predicted (real LA pricier)' },
            { color: '#f5f5f5', label: 'Close match' },
            { color: divergingRamp(200, 220), label: 'Over-predicted (real LA cheaper)' },
          ],
        },
      }
    }

    if (layer === 'cf_core_diff' || layer === 'cf_fringe_diff') {
      for (let i = 0; i < n; i++) {
        const z = data.zones[i]
        const after = layer === 'cf_core_diff' ? z.rentCore : z.rentFringe
        const pct = z.rent > 0 ? ((after - z.rent) / z.rent) * 100 : 0
        colors[i] = divergingRamp(pct, 40)
      }
      return {
        zoneColors: colors,
        legend: {
          title: layer === 'cf_core_diff' ? '+500k Core Homes: Rent Change (%)' : '+500k Fringe Homes: Rent Change (%)',
          items: [
            { color: divergingRamp(-35, 40), label: '−35% cheaper' },
            { color: '#f5f5f5', label: '0% change' },
            { color: divergingRamp(20, 40), label: '+20% pricier' },
          ],
        },
      }
    }

    if (layer === 'shop_time') {
      for (let i = 0; i < n; i++) {
        const t = data.zones[i].shopMin ?? 14
        colors[i] = warmRamp((t - 6) / 14)
      }
      return {
        zoneColors: colors,
        legend: {
          title: 'Mean Local Shopping Trip Time (min, one-way)',
          items: [
            { color: warmRamp(0.05), label: '7 min (mixed-use core)' },
            { color: warmRamp(0.45), label: '12 min (suburban)' },
            { color: warmRamp(0.95), label: '20+ min (shop desert)' },
          ],
        },
      }
    }

    if (layer === 'shop_footfall') {
      let maxDens = 1
      const dens = new Float64Array(n)
      for (let i = 0; i < n; i++) {
        const d = (data.zones[i].footfall ?? 0) / Math.max(1, data.zones[i].blocks)
        dens[i] = d
        if (d > maxDens) maxDens = d
      }
      for (let i = 0; i < n; i++) {
        const t = Math.pow(dens[i] / maxDens, 0.45)
        colors[i] = dens[i] > 0 ? blueRamp(t) : '#eeece6'
      }
      return {
        zoneColors: colors,
        legend: {
          title: 'Commercial Footfall Density (AM peak shoppers / block)',
          items: [
            { color: blueRamp(0.15), label: 'Low retail' },
            { color: blueRamp(0.55), label: 'Local center' },
            { color: blueRamp(0.95), label: `Peak (${Math.round(maxDens)}/blk)` },
          ],
        },
      }
    }

    if (layer === 'mm_car_own' || layer === 'mm_car_real' || layer === 'mm_car_resid' || layer === 'mm_transit' || layer === 'mm_rail' || layer === 'mm_walkbike' || layer === 'freight_access') {
      const sc = multiMode?.scenarios[mmScenario]
      if (!multiMode || !sc) {
        for (let i = 0; i < n; i++) colors[i] = '#e7e5de'
        return { zoneColors: colors, legend: { title: 'Loading multi-mode dataset…', items: [] } }
      }

      if (layer === 'mm_car_own' || layer === 'mm_car_real') {
        const arr = layer === 'mm_car_real' ? multiMode.realCarOwn : sc.carOwn
        const isHistoric = layer === 'mm_car_own' && (mmScenario === 'era1925' || mmScenario === 'era1860')
        const lo = isHistoric ? 0 : 40
        const hi = isHistoric ? 75 : 100
        for (let i = 0; i < n; i++) {
          const v = arr[i] ?? 0
          colors[i] = layer === 'mm_car_real' && v <= 0 ? '#ddd' : carOwnRamp((v - lo) / (hi - lo))
        }
        return {
          zoneColors: colors,
          legend: {
            title: layer === 'mm_car_real' ? 'Real ACS 2019 Household Car Ownership (%)' : `${sc.shortName}: Endogenous Car Ownership (%)`,
            items: [
              { color: carOwnRamp(0.05), label: `${lo}% (car-light)` },
              { color: carOwnRamp(0.5), label: `${Math.round((lo + hi) / 2)}%` },
              { color: carOwnRamp(0.95), label: `${hi}% (auto-dependent)` },
            ],
          },
        }
      }

      if (layer === 'mm_car_resid') {
        const laSc = multiMode.scenarios.la2019
        for (let i = 0; i < n; i++) {
          const real = multiMode.realCarOwn[i] ?? 0
          const pred = laSc.carOwn[i] ?? 0
          colors[i] = real > 0 ? divergingRamp(pred - real, 15) : '#ddd'
        }
        return {
          zoneColors: colors,
          legend: {
            title: 'Car Ownership Residual: Model LA 2019 − Real ACS (pp)',
            items: [
              { color: divergingRamp(-12, 15), label: '−12 pp (model lower)' },
              { color: '#f5f5f5', label: 'Close match' },
              { color: divergingRamp(12, 15), label: '+12 pp (model higher)' },
            ],
          },
        }
      }

      if (layer === 'freight_access') {
        const faArr = sc.freightAccess ?? []
        for (let i = 0; i < n; i++) {
          const fa = faArr[i] ?? 1.0
          colors[i] = warmRamp(Math.max(0, Math.min(1, (fa - 0.35) / 1.85)))
        }
        return {
          zoneColors: colors,
          legend: {
            title: `${sc.shortName}: Industrial Freight Access (Median = 1.0×)`,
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
        const arr = layer === 'mm_transit' ? sc.transitPct : layer === 'mm_rail' ? sc.railPct : sc.walkBikePct
        const cap = layer === 'mm_rail'
          ? (mmScenario === 'highTransit' ? 18 : 10)
          : layer === 'mm_walkbike'
            ? (mmScenario === 'era1860' ? 35 : 15)
            : (mmScenario === 'la2019' ? 22 : mmScenario === 'highTransit' ? 50 : 85)
        for (let i = 0; i < n; i++) {
          const t = Math.pow(Math.min(1, (arr[i] ?? 0) / cap), 0.72)
          colors[i] = (arr[i] ?? 0) > 0.2 ? blueRamp(t) : '#eeece6'
        }
        return {
          zoneColors: colors,
          legend: {
            title: `${sc.shortName}: ${layer === 'mm_transit' ? 'Transit Share (Bus/Streetcar + Rail)' : layer === 'mm_rail' ? 'Rail Share (Metro + Commuter Rail)' : 'Walk + Bike Share'}`,
            items: [
              { color: blueRamp(0.15), label: `${Math.round(cap * 0.15)}%` },
              { color: blueRamp(0.55), label: `${Math.round(cap * 0.55)}%` },
              { color: blueRamp(0.95), label: `${cap}%+` },
            ],
          },
        }
      }
    }

    if (layer.startsWith('gr_')) {
      if (!growth || !snap) {
        colors.fill('#e7e5de')
        return { zoneColors: colors, legend: { title: 'Loading growth time-lapse…', items: [] } }
      }
      const context = `${snap.year} · ${label}`
      if (layer === 'gr_nuisance' || layer === 'gr_desirability') {
        const field = layer === 'gr_nuisance' ? 'nuisance' : 'desirability'
        const values = field === 'nuisance' ? snap.nuisanceZ : snap.desirabilityZ
        return environmentMap(field, data.zones.map(z => values?.[growth.map1200To350[z.id]]), context)
      }
      const map350 = growth.map1200To350
      const blk350 = growth.z350Blocks

      if (layer === 'gr_homes' || layer === 'gr_jobs') {
        const arr = layer === 'gr_homes' ? snap.homes : snap.jobs
        const cap = layer === 'gr_homes' ? 4500 : 5000
        for (let i = 0; i < n; i++) {
          const z3 = map350[i] ?? 0
          const dens = (arr[z3] ?? 0) / Math.max(1, blk350[z3] ?? 1)
          if (dens < 8) colors[i] = '#eeece6'
          else colors[i] = layer === 'gr_homes' ? warmRamp(Math.pow(Math.min(1, dens / cap), 0.45)) : blueRamp(Math.pow(Math.min(1, dens / cap), 0.45))
        }
        return {
          zoneColors: colors,
          legend: {
            title: `${context}: ${layer === 'gr_homes' ? 'Grown Homes / Block' : 'Grown Jobs / Block'}`,
            items: [
              { color: '#eeece6', label: 'Virgin land (<8/blk)' },
              { color: layer === 'gr_homes' ? warmRamp(0.35) : blueRamp(0.35), label: 'Suburban (~500/blk)' },
              { color: layer === 'gr_homes' ? warmRamp(0.75) : blueRamp(0.75), label: 'Urban (~2.5k/blk)' },
              { color: layer === 'gr_homes' ? warmRamp(0.98) : blueRamp(0.98), label: `Dense (${cap}+/blk)` },
            ],
          },
        }
      }

      if (layer === 'gr_rent') {
        for (let i = 0; i < n; i++) {
          const z3 = map350[i] ?? 0
          const r = snap.rents[z3] ?? 220
          colors[i] = warmRamp((r - 220) / 520)
        }
        return {
          zoneColors: colors,
          legend: {
            title: `${context}: Market & Shadow Bid-Rent ($/room/mo)`,
            items: [
              { color: warmRamp(0.05), label: '$240 (low)' },
              { color: warmRamp(0.42), label: '$440 (mid)' },
              { color: warmRamp(0.95), label: '$740+ (scarce)' },
            ],
          },
        }
      }

      // gr_car_own
      const isEarly = snap.year < 1935
      const lo = isEarly ? 0 : 25
      const hi = isEarly ? 65 : 100
      for (let i = 0; i < n; i++) {
        const z3 = map350[i] ?? 0
        const h = snap.homes[z3] ?? 0
        const v = snap.carOwnZ[z3] ?? 0
        colors[i] = h < 15 ? '#eeece6' : carOwnRamp((v - lo) / (hi - lo))
      }
      return {
        zoneColors: colors,
        legend: {
          title: `${context}: Endogenous Car Ownership (%)`,
          items: [
            { color: '#eeece6', label: 'Unsettled' },
            { color: carOwnRamp(0.08), label: `${lo}% (car-light)` },
            { color: carOwnRamp(0.5), label: `${Math.round((lo + hi) / 2)}%` },
            { color: carOwnRamp(0.95), label: `${hi}% (auto)` },
          ],
        },
      }
    }

    // dev_rlv: Show best permitted typology profitable on a vacant site at this zone's rent
    for (let i = 0; i < n; i++) {
      const r = data.zones[i].rent
      let bestRlv = -1e9
      let bestIdx = -1
      data.typologies.forEach((t, idx) => {
        if (t.DwellingsPerHa > devMaxDu) return
        const rooms = t.DwellingsPerHa * t.RoomsPerDwelling
        const noi = rooms * Math.max(0, 12 * r - t.AnnualOpExPerRoom)
        const rlv = noi / 0.055 - rooms * t.BuildCostPerRoom
        if (rlv > bestRlv) { bestRlv = rlv; bestIdx = idx }
      })
      if (bestRlv <= 400_000) colors[i] = '#d6d3cb' // Wait (unprofitable)
      else colors[i] = ['#74c0fc', '#339af0', '#2b8a3e', '#e8590c', '#862e9c'][bestIdx] ?? '#999'
    }
    return {
      zoneColors: colors,
      legend: {
        title: `Best Profitable Typology on Vacant Land (Max ${devMaxDu} du/ha)`,
        items: [
          { color: '#d6d3cb', label: 'Wait (unprofitable)' },
          { color: '#74c0fc', label: 'Detached (15)' },
          { color: '#339af0', label: 'Townhouse (40)' },
          { color: '#2b8a3e', label: 'Low-rise (90)' },
          { color: '#e8590c', label: 'Mid-rise (180)' },
          { color: '#862e9c', label: 'High-rise (360)' },
        ],
      },
    }
  }, [data, multiMode, mmScenario, growth, label, snap, layer, selectedZone, odSource, devMaxDu])

  const network = useMemo(() => {
    if (layer === 'traffic_vc' || layer === 'i405_diff') return null
    const mm = layer.startsWith('mm_')
    const gr = layer.startsWith('gr_')
    const scenario = multiMode?.scenarios[mmScenario]
    const year = snap?.year ?? 2020
    const transitFirst = policy === 'transitFirst'

    // Exact corridor-by-corridor historical rollout when GrowthData includes the 4C network schedule.
    if (gr && growth?.network) {
      const net = new Infrastructure()
      if (show.boulevards) {
        for (const [x0, y0, x1, y1, open] of growth.network.boulevards) {
          if (open < year) net.road({ x0, y0, x1, y1 }, 'Boulevard')
        }
      }
      if (show.highways && !transitFirst) {
        for (const [x0, y0, x1, y1, open] of growth.network.highways) {
          if (open < year) net.road({ x0, y0, x1, y1 }, 'Highway')
        }
      }
      if (show.rail) {
        for (const [x0, y0, x1, y1, code, open] of growth.network.rail) {
          const mode = RAIL_MODES[code]
          if (!mode) continue
          const openAt = transitFirst && code <= 1 ? 1950 : open
          if (openAt < year) net.track({ x0, y0, x1, y1 }, mode)
        }
        if (transitFirst && growth.network.transitRadials) {
          for (const [x0, y0, x1, y1, code, open] of growth.network.transitRadials) {
            const mode = RAIL_MODES[code]
            if (mode && open < year) net.track({ x0, y0, x1, y1 }, mode)
          }
        }
      }
      return { net, draw: net.renderer() }
    }

    // Fallback for static 2019 cards and legacy datasets without per-link opening years.
    const hideHighways = !show.highways || (mm && scenario && !scenario.hasHighways) || (gr && (year <= 1940 || transitFirst))
    const hideBoulevards = !show.boulevards || (gr && year <= 1900)
    const roads = hideBoulevards ? { ...data, arterialRoads: [], arterials: [] } : data
    const net = classicRoads(roads, !hideHighways)
    if (show.rail && (mm || gr || layer === 'freight_access') && multiMode) {
      const showUrban = gr
        ? year > (transitFirst ? 1950 : 1990)
        : mmScenario === 'la2019' || mmScenario === 'highTransit' || layer === 'mm_car_real' || layer === 'mm_car_resid'
      const showComm = !gr || year > 1890
      const showSynth = (mm && mmScenario === 'highTransit' && layer !== 'mm_car_real' && layer !== 'mm_car_resid')
        || (gr && transitFirst && year > 1940)
      const links = multiMode.railLines.filter(([, , , , kind]) => kind >= 2 ? showComm : showUrban)
      const synthetic = showSynth ? multiMode.syntheticRail.filter(link => !gr || year > 1950 || link[4] === 3) : []
      classicRail(net, links, synthetic)
    }
    return { net, draw: net.renderer() }
  }, [data, multiMode, mmScenario, growth, snap, policy, layer, show.highways, show.boulevards, show.rail])

  // Draw the LA map onto HTML5 canvas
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
    ctx.fillStyle = '#dce8f2' // Ocean backdrop
    ctx.fillRect(0, 0, w, h)

    const scale = (Math.min(w, h) / 235) * zoom
    const toScreenX = (bx: number) => w * 0.5 + (bx - 128 - pan.x) * scale
    const toScreenY = (by: number) => h * 0.5 + (by - 128 - pan.y) * scale

    // 1. 64x64 terrain backdrop (land vs ocean + subtle elevation shading)
    const cellPx = 4 * scale
    for (let gy = 0; gy < 64; gy++) {
      for (let gx = 0; gx < 64; gx++) {
        const elev = data.terrain64[gy * 64 + gx]
        if (elev <= 1) continue
        const shade = Math.min(1, elev / 1800)
        ctx.fillStyle = rgb(lerp(245, 214, shade), lerp(243, 210, shade), lerp(236, 200, shade))
        ctx.fillRect(toScreenX(gx * 4), toScreenY(gy * 4), cellPx + 0.6, cellPx + 0.6)
      }
    }

    // 2. Placed blocks colored by zone or surface traffic delta
    const bPx = Math.max(1.2, scale + 0.45)
    for (const [bx, by, zid, baseSurf, closedSurf] of data.blocks) {
      const sx = toScreenX(bx)
      const sy = toScreenY(by)
      if (sx < -bPx || sy < -bPx || sx > w + bPx || sy > h + bPx) continue
      if (layer === 'i405_diff') {
        const delta = closedSurf - baseSurf
        if (Math.abs(delta) > 80) {
          ctx.fillStyle = divergingRamp(delta, 1800)
        } else {
          ctx.fillStyle = '#eae8e1'
        }
      } else if (layer === 'traffic_vc') {
        const intensity = Math.min(1, baseSurf / 5500)
        ctx.fillStyle = intensity > 0.15 ? rgb(lerp(232, 185, intensity), lerp(230, 175, intensity), lerp(223, 155, intensity)) : '#e9e7e0'
      } else {
        ctx.fillStyle = zoneColors[zid]
      }
      ctx.fillRect(sx, sy, bPx, bPx)
    }

    // 2a. Optional Quadtree cell outlines when viewing the solver graph
    if (arterialView === 'quadtree' && data.quadCells && (layer === 'traffic_vc' || layer === 'i405_diff')) {
      ctx.strokeStyle = 'rgba(100, 116, 139, 0.25)'
      ctx.lineWidth = 0.7
      for (const [qx, qy, qsize] of data.quadCells) {
        const sx = toScreenX(qx), sy = toScreenY(qy)
        const sPx = qsize * scale
        if (sx + sPx < 0 || sy + sPx < 0 || sx > w || sy > h) continue
        ctx.strokeRect(sx, sy, sPx, sPx)
      }
    }

    // 2b. Major Arterials overlay: either crisp Map Corridors or the actual Quadtree Solver Graph
    if (layer === 'traffic_vc' || layer === 'i405_diff') {
      ctx.lineCap = 'round'
      if (arterialView === 'corridors' && data.arterialRoads) {
        for (const seg of data.arterialRoads) {
          const [x0, y0, x1, y1, lanes, isTrunk, bFlow, bVc, cFlow] = seg
          const sx0 = toScreenX(x0), sy0 = toScreenY(y0)
          const sx1 = toScreenX(x1), sy1 = toScreenY(y1)
          if (Math.max(sx0, sx1) < -10 || Math.min(sx0, sx1) > w + 10 || Math.max(sy0, sy1) < -10 || Math.min(sy0, sy1) > h + 10)
            continue
          ctx.beginPath()
          ctx.moveTo(sx0, sy0)
          ctx.lineTo(sx1, sy1)
          if (layer === 'traffic_vc') {
            ctx.strokeStyle = bVc < 0.55 ? 'rgba(71, 128, 168, 0.58)' : bVc < 0.9 ? 'rgba(232, 137, 12, 0.78)' : 'rgba(214, 48, 49, 0.88)'
            ctx.lineWidth = Math.max(0.75, (0.45 + lanes * 0.22 + isTrunk * 0.35) * Math.sqrt(zoom))
          } else {
            const delta = cFlow - bFlow
            if (Math.abs(delta) < 120) {
              ctx.strokeStyle = 'rgba(148, 163, 184, 0.22)'
              ctx.lineWidth = 0.6
            } else {
              ctx.strokeStyle = divergingRamp(delta, 1400)
              ctx.lineWidth = Math.max(1.1, Math.min(2.4, (Math.abs(delta) / 1000) * 1.5) * Math.sqrt(zoom))
            }
          }
          ctx.stroke()
        }
      } else if (data.arterials) {
        for (const art of data.arterials) {
          const [x0, y0, x1, y1, bFlow, bVc, cFlow] = art
          if (bFlow < 350 && cFlow < 350) continue
          const sx0 = toScreenX(x0), sy0 = toScreenY(y0)
          const sx1 = toScreenX(x1), sy1 = toScreenY(y1)
          if (Math.max(sx0, sx1) < -10 || Math.min(sx0, sx1) > w + 10 || Math.max(sy0, sy1) < -10 || Math.min(sy0, sy1) > h + 10)
            continue
          ctx.beginPath()
          ctx.moveTo(sx0, sy0)
          ctx.lineTo(sx1, sy1)
          if (layer === 'traffic_vc') {
            ctx.strokeStyle = bVc < 0.55 ? 'rgba(71, 128, 168, 0.55)' : bVc < 0.9 ? 'rgba(232, 137, 12, 0.72)' : 'rgba(214, 48, 49, 0.85)'
            ctx.lineWidth = Math.max(0.8, Math.min(2.2, (bFlow / 2500) * 1.4) * Math.sqrt(zoom))
          } else {
            const delta = cFlow - bFlow
            if (Math.abs(delta) < 120) continue
            ctx.strokeStyle = divergingRamp(delta, 1400)
            ctx.lineWidth = Math.max(1.2, Math.min(2.6, (Math.abs(delta) / 1000) * 1.6) * Math.sqrt(zoom))
          }
          ctx.stroke()
        }
      }
    }

    if (network) {
      network.draw(ctx, scale, toScreenX(0), toScreenY(0))
    } else {
      // Retain the diagnostic ramps for V/C and the I-405 closure comparison.
      for (const hw of data.highways) {
        const [x0, y0, x1, y1, lanes, baseFlow, baseVc, , closedFlow, , , , , isSep] = hw
        const sx0 = toScreenX(x0), sy0 = toScreenY(y0)
        const sx1 = toScreenX(x1), sy1 = toScreenY(y1)
        if (Math.max(sx0, sx1) < -10 || Math.min(sx0, sx1) > w + 10 || Math.max(sy0, sy1) < -10 || Math.min(sy0, sy1) > h + 10)
          continue

        ctx.beginPath()
        ctx.moveTo(sx0, sy0)
        ctx.lineTo(sx1, sy1)
        if (layer === 'traffic_vc') {
          ctx.strokeStyle = vcColor(baseVc)
          ctx.lineWidth = Math.max(1.2, (0.55 + lanes * 0.35) * Math.sqrt(zoom))
        } else if (layer === 'i405_diff') {
          if (isSep) {
            ctx.strokeStyle = '#111827'
            ctx.lineWidth = Math.max(2.8, 3.2 * Math.sqrt(zoom))
          } else {
            const delta = closedFlow - baseFlow
            ctx.strokeStyle = Math.abs(delta) < 120 ? 'rgba(130,130,130,0.45)' : divergingRamp(delta, 2500)
            ctx.lineWidth = Math.abs(delta) < 120 ? 1.1 : Math.max(2.0, 2.5 * Math.sqrt(zoom))
          }
        }
        ctx.stroke()
      }
    }

    // 4. Selected zone highlight ring
    const sel = data.zones[selectedZone]
    if (sel) {
      const sx = toScreenX(sel.cx)
      const sy = toScreenY(sel.cy)
      ctx.beginPath()
      ctx.arc(sx, sy, Math.max(6, 4.5 * zoom), 0, Math.PI * 2)
      ctx.fillStyle = 'rgba(17, 24, 39, 0.18)'
      ctx.fill()
      ctx.lineWidth = 2.4
      ctx.strokeStyle = '#111827'
      ctx.stroke()
    }

    // Draw Seaport, Airport & Border Portal gateway markers on Freight Access layer
    if (layer === 'freight_access' && multiMode?.gateways) {
      for (const gw of multiMode.gateways) {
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

    // Subtle landmark labels
    if (show.labels) {
      const landmarks: [string, number, number][] = [
        ['DTLA', 102, 128],
        ['Westside', 84, 113],
        ['SFV', 95, 88],
        ['I-405 Pass', 90, 105],
        ['Orange Co.', 100, 182],
        ['Inland Empire', 165, 198],
        ['South Bay', 80, 148],
        ['Palmdale', 180, 72],
        ['Oxnard', 44, 29],
      ]
      ctx.font = '600 11px system-ui, -apple-system, sans-serif'
      ctx.textAlign = 'center'
      for (const [name, lx, ly] of landmarks) {
        const sx = toScreenX(lx), sy = toScreenY(ly)
        if (sx < 15 || sx > w - 15 || sy < 15 || sy > h - 15) continue
        ctx.lineWidth = 3
        ctx.strokeStyle = 'rgba(255,255,255,0.85)'
        ctx.strokeText(name, sx, sy)
        ctx.fillStyle = '#1f2937'
        ctx.fillText(name, sx, sy)
      }
    }
  }, [data, multiMode, mmScenario, growth, growthPolicy, growthSnapIdx, layer, zoom, pan, zoneColors, selectedZone, arterialView, network, show.labels])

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

  const hoverRec: ZoneRecord | null = hoverZone !== null && hoverZone >= 0 ? data.zones[hoverZone] : null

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
          {layer !== 'traffic_vc' && layer !== 'i405_diff' && (
            <div style={{ display: 'flex', gap: 10, flexWrap: 'wrap', alignItems: 'center', marginTop: 4, fontSize: 11, color: '#334155' }}>
              <strong style={{ color: '#64748b' }}>Show:</strong>
              {([
                ['highways', 'Highways'],
                ['boulevards', 'Boulevards'],
                ['rail', 'Rail'],
                ['labels', 'Labels'],
              ] as const).map(([key, text]) => (
                <label key={key} style={{ display: 'inline-flex', alignItems: 'center', gap: 3, cursor: 'pointer', userSelect: 'none' }}>
                  <input
                    type="checkbox"
                    checked={show[key]}
                    onChange={() => setShow(s => ({ ...s, [key]: !s[key] }))}
                  />
                  {text}
                </label>
              ))}
            </div>
          )}
        </div>
        <div className="zoom-btns">
          <button onClick={() => setZoom((z) => Math.min(5, +(z * 1.3).toFixed(2)))} title="Zoom in">+</button>
          <button onClick={() => setZoom((z) => Math.max(0.8, +(z / 1.3).toFixed(2)))} title="Zoom out">−</button>
          <button
            onClick={() => {
              if (layer === 'i405_diff') { setZoom(2.8); setPan({ x: -34, y: -22 }) }
              else { setZoom(1.15); setPan({ x: -20, y: -15 }) }
            }}
          >
            {layer === 'i405_diff' ? 'Zoom I-405' : 'Fit LA'}
          </button>
        </div>
      </div>

      <div className="canvas-wrap">
        <canvas
          ref={canvasRef}
          className="la-canvas"
          onWheel={(e) => {
            e.preventDefault()
            setZoom((z) => Math.max(0.8, Math.min(5.5, z * (e.deltaY < 0 ? 1.15 : 0.87))))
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
              const dx = e.clientX - d.sx
              const dy = e.clientY - d.sy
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
            <strong>Zone #{hoverRec.id} · {hoverRec.basin}</strong>
            <div className="muted">{hoverRec.pumaName.slice(0, 56)}</div>
            {layer.startsWith('gr_') && growth && snap ? (() => {
              const z3 = growth.map1200To350[hoverRec.id]
              const blks = Math.max(1, growth.z350Blocks[z3] ?? 1)
              return (
                <div className="tt-grid">
                  <strong style={{ gridColumn: '1 / -1' }}>{label} · {snap.year}</strong>
                  <EnvironmentReadout nuisance={snap.nuisanceZ?.[z3]} desirability={snap.desirabilityZ?.[z3]} />
                  <span>Homes: <b>{Math.round(snap.homes[z3] / blks)}/blk</b></span>
                  <span>Jobs: <b>{Math.round(snap.jobs[z3] / blks)}/blk</b></span>
                  <span>Rent: <b>${Math.round(snap.rents[z3])}/rm</b></span>
                  <span>Car Own / Transit: <b>{snap.carOwnZ[z3]}% / {snap.transitZ[z3]}%</b></span>
                </div>
              )
            })() : layer.startsWith('mm_') && multiMode?.scenarios[mmScenario] ? (
              <div className="tt-grid">
                <span>Car Own ({multiMode.scenarios[mmScenario].shortName}): <b>{multiMode.scenarios[mmScenario].carOwn[hoverRec.id]}%</b></span>
                <span>Real ACS 2019: <b>{multiMode.realCarOwn[hoverRec.id] || '—'}%</b></span>
                <span>Transit / Rail: <b>{multiMode.scenarios[mmScenario].transitPct[hoverRec.id]}% / {multiMode.scenarios[mmScenario].railPct[hoverRec.id]}%</b></span>
                <span>Walk+Bike: <b>{multiMode.scenarios[mmScenario].walkBikePct[hoverRec.id]}%</b></span>
              </div>
            ) : (
              <div className="tt-grid">
                <EnvironmentReadout {...hoverRec} />
                <span>Model rent: <b>${hoverRec.rent}/rm</b></span>
                <span>Real ACS: <b>${hoverRec.realRentRm}/rm</b></span>
                <span>Commute: <b>{hoverRec.commuteMin}m</b></span>
                <span>Homes/Jobs: <b>{(hoverRec.homes / 1000).toFixed(1)}k / {(hoverRec.jobs / 1000).toFixed(1)}k</b></span>
              </div>
            )}
          </div>
        )}
      </div>
    </div>
  )
}
