import { transitShare, type ApiSolveResponse, type LiveLayerId } from './liveTypes'

const heat = ['#255181', '#238f9f', '#68cbad', '#f7d476', '#f16c56']
const diff = ['#338ad3', '#6ed0ea', '#655c77', '#ffc777', '#ed6057']
const tiers = ['None', '15', '26', '42', '90', '180', '360', 'Park']
const zones = ['#949cae', '#86d7ee', '#47b5d7', '#4785e2', '#8a69e8', '#c566dc', '#f75892', '#60cf78']
type Scale = { title: string; stops: number[]; colors: string[]; unit: string }
function scale(title: string, stops: number[], unit = '', colors = heat): Scale {
  return { title, stops, colors, unit }
}
export const layers: Record<LiveLayerId, Scale> = {
  rent: scale('Rent · $/room/mo', [200,400,600,800,1000], ' $/room/mo'),
  pollution: scale('Pollution & noise · % penalty', [0,2,5,10,25.5], '%', ['#253746','#637398','#bc7e83','#ff9758','#ff424b']),
  desirability: scale('Desirability · amenity index', [0.5,0.9,1,1.15,1.65]),
  traffic_vc: scale('Traffic V/C · highways & boulevards', [0,0.5,0.8,1,1.5], ' V/C', ['#479cbd','#4ddcaa','#f3d577','#ff8645','#ff4159']),
  car_own: scale('Car ownership · %', [0,50,80,95,100], '%'),
  transit: scale('Transit share · %', [0,5,10,20,40], '%'),
  rail: scale('Rail share · %', [0,1,3,6,12], '%'),
  walk_bike: scale('Walk + bike share · %', [0,2,5,10,25], '%'),
  commute: scale('Mean commute · min', [10,20,30,40,50], ' min'),
  homes_density: scale('Homes / block', [0,250,500,1000,2000], ' homes/block'),
  jobs_density: scale('Jobs / block', [0,250,500,1000,3000], ' jobs/block'),
  freight: scale('Freight access index', [0,0.5,1,1.5,2]),
  farmland: scale('Farmland · fertile valleys', [0,25,50,75,100], '% fertile', ['#283947','#475a48','#74844a','#b3bc55','#f4e980']),
  zoning: scale('Zoning overrides · DU/ha & Parks', [0,1,2,3,4,5,6,7], '', zones),
  rent_diff: scale('Rent Δ · $/room/mo', [-200,-50,0,50,200], ' $/room/mo', diff),
  car_diff: scale('Car ownership Δ · pp', [-10,-2,0,2,10], ' pp', diff),
  pollution_diff: scale('Pollution Δ · pp', [-5,-1,0,1,5], ' pp', diff),
}

export function stopLabel(layer: LiveLayerId, i: number) {
  return layer === 'zoning' ? tiers[i] : String(layers[layer].stops[i])
}

function decode(base64: string) {
  const raw = atob(base64)
  const bytes = new Uint8Array(raw.length)
  for (let i = 0; i < raw.length; i++) bytes[i] = raw.charCodeAt(i)
  return bytes
}
export function unpack({ zones, blockGrids: g }: ApiSolveResponse) {
  const view = new DataView(decode(g.zoneIndexBase64).buffer)
  const index = new Uint16Array(65536)
  for (let i = 0; i < index.length; i++) index[i] = view.getUint16(i * 2, true)
  return {
    index, zones, elevation: decode(g.elevationBase64), pollution: decode(g.pollutionPctBase64),
    desirability: decode(g.desirabilityBase64), farmland: decode(g.farmlandBase64), zoning: decode(g.zoningTierBase64),
  }
}
type Grid = ReturnType<typeof unpack>

// Resolve both snapshots at the same block. Zone IDs change with clustering and growth.
function value(layer: LiveLayerId, i: number, grid: Grid, base?: Grid) {
  const z = grid.zones[grid.index[i]]
  if (!z && !grid.elevation[i] && layer !== 'zoning') return NaN
  switch (layer) {
    case 'pollution': return grid.pollution[i] / 10
    case 'desirability': return 0.5 + grid.desirability[i] / 255 * 1.15
    case 'farmland': return grid.farmland[i] / 255 * 100
    case 'zoning': return grid.zoning[i] === 255 ? NaN : grid.zoning[i]
    case 'traffic_vc': return NaN
    case 'pollution_diff': return base && (base.elevation[i] || base.index[i] !== 65535)
      ? (grid.pollution[i] - base.pollution[i]) / 10 : NaN
  }
  if (!z) return NaN
  const old = base?.zones[base.index[i]]
  switch (layer) {
    case 'rent': return z.rent
    case 'car_own': return z.carOwnership * 100
    case 'transit': return transitShare(z.modeShares) * 100
    case 'rail': return (z.modeShares[4] + z.modeShares[5]) * 100
    case 'walk_bike': return (z.modeShares[0] + z.modeShares[1]) * 100
    case 'commute': return z.commuteMin
    case 'homes_density': return z.homes / z.blockCount
    case 'jobs_density': return z.jobs / z.blockCount
    case 'freight': return z.freightAccess
    case 'rent_diff': return old ? z.rent - old.rent : NaN
    case 'car_diff': return old ? (z.carOwnership - old.carOwnership) * 100 : NaN
  }
}

function rgb(hex: string) {
  const n = parseInt(hex.slice(1), 16)
  return [n >> 16, (n >> 8) & 255, n & 255]
}
export function ramp({ stops, colors }: Scale) {
  const palette = colors.map(rgb)
  return (v: number) => {
    if (v <= stops[0]) return palette[0]
    let k = 1
    while (k < stops.length && v > stops[k]) k++
    if (k === stops.length) return palette[k-1]
    const t = (v - stops[k-1]) / (stops[k] - stops[k-1])
    return palette[k-1].map((c, i) => c + (palette[k][i] - c) * t)
  }
}

export function raster(layer: LiveLayerId, grid: Grid, tint: boolean, base?: Grid) {
  const canvas = document.createElement('canvas')
  canvas.width = canvas.height = 256
  const ctx = canvas.getContext('2d')!
  const image = ctx.createImageData(256, 256)
  const color = ramp(layers[layer])
  const values = new Float64Array(65536)
  for (let i = 0; i < values.length; i++) {
    const v = values[i] = value(layer, i, grid, base)
    const h = grid.elevation[i]
    const shade = h ? Math.sqrt((h - 1) * 8) : 0
    const pixel = Number.isFinite(v) ? color(v) : grid.index[i] !== 65535 ? [61,76,88]
      : h ? [38 + shade, 53 + shade, 64 + shade] : [14,34,52]
    const alpha = tint && grid.index[i] === 65535 && layer !== 'farmland' ? grid.farmland[i] / 400 : 0
    for (let k = 0; k < 3; k++) image.data[i*4+k] = pixel[k] * (1-alpha) + [170,176,69][k] * alpha
    image.data[i*4+3] = 255
  }
  ctx.putImageData(image, 0, 0)
  return { canvas, read(i: number) {
    const v = values[i]
    if (layer === 'zoning') return tiers[v] ? tiers[v] + (v > 0 && v < 7 ? ' DU/ha' : '') : 'No override'
    if (!Number.isFinite(v)) return '—'
    return (layer.endsWith('_diff') && v > 0 ? '+' : '') +
      v.toFixed(layer === 'desirability' || layer === 'freight' ? 3 : layer.includes('pollution') ? 1 : 2) + layers[layer].unit
  } }
}
