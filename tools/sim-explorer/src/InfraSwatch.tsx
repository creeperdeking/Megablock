import { useEffect, useRef } from 'react'
import { Infrastructure, rail, type RoadKind, type SymbolKind } from './infraStyle'
import type { RailMode } from './liveTypes'

export function InfraSwatch({ kind }: { kind: SymbolKind }) {
  const ref = useRef<HTMLCanvasElement>(null)
  useEffect(() => {
    const ctx = ref.current!.getContext('2d')!
    ctx.setTransform(2, 0, 0, 2, 0, 0)
    ctx.clearRect(0, 0, 32, 14)
    const net = new Infrastructure()
    const line = { x0: 3, y0: 7, x1: 29, y1: 7 }
    if (kind === 'Hub') net.station(16, 7, 'Subway', true)
    else if (kind in rail) {
      net.track(line, kind as RailMode)
      net.station(16, 7, kind as RailMode, false)
    } else net.road(line, kind as RoadKind)
    net.renderer()(ctx, 1)
  }, [kind])
  return <canvas aria-hidden="true" ref={ref} width={64} height={28}
    style={{width:32, height:14, verticalAlign:'middle', display:'inline-block'}}/>
}

export function ClassicKey({ network }: { network: Infrastructure }) {
  return <>{[...network.symbols].map(kind =>
    <span key={kind} className="legend-chip" title={kind in rail || kind === 'Hub'
      ? 'Station symbols inferred from line endpoints and junctions' : undefined}>
      <InfraSwatch kind={kind}/>
      {kind in rail ? rail[kind as RailMode].label : kind === 'Hub' ? 'Interchange' : kind === 'Local' ? 'Local street' : kind}
    </span>)}</>
}
