import type { RailMode } from './liveTypes'

// Widths and radii are in CSS pixels, matching InfrastructureStyle.cs.
export const roads = {
  Highway: { color: '#D26121', width: 6.2, divider: 1.2 },
  Boulevard: { color: '#E3AD43', width: 3, casing: 0.7 },
  Local: { color: '#E2E6EC', width: 1.4 },
}
export const rail = {
  CommuterRail: { label: 'Commuter rail', color: '#7546AC', width: 4.2, radius: 3.4, square: true },
  Subway: { label: 'Metro', color: '#1264B0', width: 3, radius: 3.4, square: false },
  LightRail: { label: 'Light rail', color: '#00846C', width: 1.8, radius: 2.4, square: false },
  FreightRail: { label: 'Freight rail', color: '#535964', width: 1.8, radius: 2.6, square: true },
}
export const hub = { color: '#FFFFFF', radius: 5.2, square: false }
export const outline = '#101C2B'
export const casing = '#2D2820'
export const ties = { length: 8, width: 1.4, spacing: 9 }
export type RoadKind = keyof typeof roads
export type SymbolKind = RoadKind | RailMode | 'Hub'
type Link = { x0: number; y0: number; x1: number; y1: number }
type Stroke = { path: Path2D; color: string; width: number; order: number; sleepers: boolean }

export function railWidth(mode: RailMode, lines: number) {
  return rail[mode].width + (mode === 'FreightRail' ? 0 : 0.25 * Math.min(3, Math.max(0, lines - 1)))
}

// Keep geometry in map coordinates. A wide, short dash across the freight
// centerline makes a perpendicular sleeper without enumerating ticks on zoom.
export class Infrastructure {
  private batches = new Map<string, Stroke>()
  private stations = new Map<RailMode | 'Hub', { path: Path2D; points: [number, number][] }>()
  readonly symbols = new Set<SymbolKind>()

  private stroke(l: Link, color: string, width: number, order: number, sleepers = false) {
    const key = [color, width, order].join('/')
    let batch = this.batches.get(key)
    if (!batch) {
      batch = { path: new Path2D(), color, width, order, sleepers }
      this.batches.set(key, batch)
    }
    batch.path.moveTo(l.x0, l.y0)
    batch.path.lineTo(l.x1, l.y1)
  }

  road(l: Link, kind: RoadKind, lanesPerDirection?: number) {
    this.symbols.add(kind)
    if (kind === 'Highway') {
      const width = lanesPerDirection == null ? roads.Highway.width : 5 + 0.4 * lanesPerDirection
      this.stroke(l, roads.Highway.color, width, 3)
      this.stroke(l, casing, roads.Highway.divider, 4)
    } else if (kind === 'Boulevard') {
      const { color, width, casing: edge } = roads.Boulevard
      this.stroke(l, casing, width + 2 * edge, 1)
      this.stroke(l, color, width, 2)
    } else this.stroke(l, roads.Local.color, roads.Local.width, 0)
  }

  track(l: Link, mode: RailMode, lines = 1) {
    this.symbols.add(mode)
    this.stroke(l, rail[mode].color, railWidth(mode, lines), 5)
    if (mode === 'FreightRail') this.stroke(l, rail[mode].color, ties.length, 6, true)
  }

  station(x: number, y: number, mode: RailMode, isHub: boolean) {
    const key = isHub ? 'Hub' : mode
    this.symbols.add(key)
    let group = this.stations.get(key)
    if (!group) {
      const { radius: r, square } = isHub ? hub : rail[mode]
      const path = new Path2D()
      if (square) path.rect(-r, -r, 2*r, 2*r)
      else path.arc(0, 0, r, 0, 2*Math.PI)
      group = { path, points: [] }
      this.stations.set(key, group)
    }
    group.points.push([x, y])
  }

  renderer() {
    const strokes = [...this.batches.values()].sort((a,b) => a.order - b.order)
    const markers = [...this.stations].sort(([a],[b]) => Number(a === 'Hub') - Number(b === 'Hub'))
    return (ctx: CanvasRenderingContext2D, scale: number, x = 0, y = 0) => {
      ctx.save()
      ctx.translate(x, y)
      ctx.scale(scale, scale)
      ctx.lineCap = 'round'
      for (const { path, width, color, sleepers } of strokes) {
        ctx.lineWidth = width / scale
        ctx.strokeStyle = color
        if (sleepers) {
          ctx.lineCap = 'butt'
          const gap = (ties.spacing - ties.width) / scale
          ctx.setLineDash([ties.width / scale, gap])
          ctx.lineDashOffset = -gap / 2
        }
        ctx.stroke(path)
      }
      ctx.restore()
      if (!markers.length) return
      ctx.save()
      ctx.translate(x, y)
      ctx.strokeStyle = outline
      ctx.lineWidth = 2.2
      for (const [mode, { path, points }] of markers) {
        ctx.fillStyle = mode === 'Hub' ? hub.color : rail[mode].color
        for (const [px, py] of points) {
          ctx.translate(px * scale, py * scale)
          ctx.stroke(path)
          ctx.fill(path)
          ctx.translate(-px * scale, -py * scale)
        }
      }
      ctx.restore()
    }
  }
}

type ClassicRoads = { highways: number[][]; arterialRoads?: number[][]; arterials?: number[][] }
export function classicRoads(map: ClassicRoads, showHighways: boolean) {
  const net = new Infrastructure()
  for (const [x0,y0,x1,y1,lanes] of map.arterialRoads ?? map.arterials ?? []) {
    net.road({ x0,y0,x1,y1 }, map.arterialRoads && lanes === 1 ? 'Local' : 'Boulevard')
  }
  if (showHighways) for (const [x0,y0,x1,y1,lanes] of map.highways)
    net.road({ x0,y0,x1,y1 }, 'Highway', lanes)
  return net
}

// Classic exports contain block links, not stop coordinates. Infer only
// terminals, branches and shared nodes, never a stop at every geometry bend.
export function classicRail(net: Infrastructure, links: number[][], synthetic: number[][] = []) {
  const nodes = new Map<string, { x: number; y: number; mode: RailMode; hub: boolean; neighbors: Set<string> }>()
  function endpoint(x: number, y: number, other: string, mode: RailMode, lines: number) {
    const key = x + ',' + y
    let node = nodes.get(key)
    if (!node) {
      node = { x, y, mode, hub: false, neighbors: new Set() }
      nodes.set(key, node)
    }
    node.hub ||= mode !== node.mode || lines > 1
    node.neighbors.add(other)
  }
  function segment(x0: number, y0: number, x1: number, y1: number, mode: RailMode, lines = 1) {
    net.track({ x0, y0, x1, y1 }, mode, lines)
    endpoint(x0, y0, x1 + ',' + y1, mode, lines)
    endpoint(x1, y1, x0 + ',' + y0, mode, lines)
  }
  const modes: RailMode[] = ['Subway', 'LightRail', 'CommuterRail', 'FreightRail']
  for (const [x0,y0,x1,y1,kind,lines] of links) {
    if (modes[kind]) segment(x0+.5,y0+.5,x1+.5,y1+.5,modes[kind],lines)
  }
  // Radial LA services use zone coordinates and a separate kind encoding.
  for (const [x0,y0,x1,y1,kind] of synthetic)
    segment(x0,y0,x1,y1,kind === 3 ? 'Subway' : 'CommuterRail')
  for (const {x,y,mode,neighbors,hub} of nodes.values()) {
    if (neighbors.size !== 2 || hub) net.station(x,y,mode,hub || neighbors.size >= 3)
  }
}
