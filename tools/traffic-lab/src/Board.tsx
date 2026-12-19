import { useLayoutEffect, useRef, useState } from 'react'
import type { KeyboardEvent, MouseEvent } from 'react'
import { Icon } from './icons'
import { SIDE, cellAt, xOf, yOf } from './model'
import type { Centres, Tool } from './model'
import type { SettlementResult } from './settlement'

// Keep absolute time colours stable as the budget or origin changes.
const bands = [
  { limit: 15, fill: '#087572' },
  { limit: 30, fill: '#2eb2a0' },
  { limit: 45, fill: '#81d8bf' },
  { limit: 60, fill: '#b2e6c6' },
  { limit: 90, fill: '#d8efc5' },
]
const outside = '#dce3eb'
// Fixed staff shares. Equal distances along the colour scale double the share
// beyond 0.005%. This keeps the outskirts visible when switching workplaces.
const staffScale = [
  ['0%', '#f1f5fa'], ['0.005%', '#d2e8f4'], ['0.01%', '#90d8df'], ['0.02%', '#45b9bc'],
  ['0.04%', '#148a9f'], ['0.08%', '#175981'], ['0.16%+', '#152957'],
]
const occupancyScale = [
  ['0%', '#edf1f5'], ['20%', '#c6e8e4'], ['40%', '#83d7c6'],
  ['60%', '#3eb7ac'], ['80%', '#16898d'], ['100%', '#075066'],
]
const commuteScale = [
  ['0', '#0c8278'], ['15', '#6bc9a9'], ['30', '#e3eeb4'], ['45', '#ffcc76'],
  ['60', '#f28254'], ['75', '#cf4d40'], ['90+', '#842648'],
]
function gradient(scale: string[][]) {
  const colours = scale.map(([, hex]) => [1,3,5].map(i => parseInt(hex.slice(i,i+2),16)))
  return (value: number) => {
    const index = Math.floor(value)
    if (index >= colours.length - 1) return scale.at(-1)![1]
    const rgb = colours[index].map((c, channel) =>
      Math.round(c + (colours[index + 1][channel] - c) * (value - index)))
    return 'rgb(' + rgb.join(',') + ')'
  }
}
const staffColour = gradient(staffScale)
const occupancyColour = gradient(occupancyScale)
const commuteColour = gradient(commuteScale)
type Housing = {
  layer: 'occupancy' | 'commutes' | 'staff'
  result?: SettlementResult | null
  hidePins: boolean
}
const staffShare = (value: number) => value < 0.000001 ? '<0.0001%' : (100 * value).toFixed(4) + '%'
const ticks = [1, 10, 20, 30, 40, 50, 60, 70]
const percent = (index: number) => ((index + 0.5) * 100 / SIDE) + '%'
const position = (cell: number) => ({ left: percent(xOf(cell)), top: percent(yOf(cell)) })
const clamp = (v: number) => Math.min(SIDE - 1, Math.max(0, v))

function draw(canvas: HTMLCanvasElement, times: Float64Array, reachable: Uint8Array, staff?: Float64Array | null, housing?: Housing) {
  const ratio = window.devicePixelRatio || 1
  const extent = Math.round(canvas.getBoundingClientRect().width * ratio)
  if (!extent) return
  canvas.width = canvas.height = extent
  const ctx = canvas.getContext('2d')!
  const edge = (i: number) => Math.round(i * extent / SIDE)
  for (let i = 0; i < times.length; i++) {
    const x = xOf(i), y = yOf(i)
    if (staff) {
      const units = staff[i] / 0.00005
      ctx.fillStyle = staffColour(units <= 1 ? units : 1 + Math.log2(units))
    } else if (housing?.result && housing.layer !== 'staff') {
      const { occupancy, minutes } = housing.result
      ctx.fillStyle = housing.layer === 'occupancy' ? occupancyColour(occupancy[i] * 5)
        : occupancy[i] ? commuteColour(minutes[i] / 15) : outside
    } else {
      ctx.fillStyle = !housing && staff === undefined && reachable[i]
        ? bands.find(b => b.limit >= times[i])!.fill : outside
    }
    ctx.fillRect(edge(x), edge(y), edge(x+1) - edge(x), edge(y+1) - edge(y))
  }
  const stroke = Math.max(1, Math.round(ratio))
  for (let i = 1; i < SIDE; i++) {
    const p = edge(i) - Math.floor(stroke/2)
    ctx.fillStyle = i % 10 === 0 ? '#21445426' : staff || housing ? '#ffffff47' : '#ffffff87'
    ctx.fillRect(p, 0, stroke, extent)
    ctx.fillRect(0, p, extent, stroke)
  }
}

function GradientLegend({ layer }: { layer: Housing['layer'] }) {
  const [title, scale] = layer === 'occupancy' ? ['Occupied homes per block', occupancyScale] as const
    : layer === 'commutes' ? ['Mean one-way commute from home (min)', commuteScale] as const
    : ['Share of this centre’s staff per home block', staffScale] as const
  return <div className="staff-legend">
    <b>{title}</b>
    <div style={{ background: 'linear-gradient(to right,' + scale.map(s => s[1]).join(',') + ')' }}/>
    <div className="scale" style={{gridTemplateColumns: 'repeat(' + (scale.length-1) + ',1fr) 0'}}>
      {scale.map(([label]) => <span key={label}>{label}</span>)}
    </div>
  </div>
}

function TimeLegend({ budget }: { budget: number }) {
  return <div className="legend" aria-label="One-way travel time in minutes">
    {bands.map(({limit, fill}, i) => {
      const start = bands[i-1]?.limit ?? 0
      return budget > start && <span key={limit}>
        <i style={{ backgroundColor: fill }} />{start}–{Math.min(limit, budget)} min
      </span>
    })}
    <span><i style={{ backgroundColor: outside }} />Out of reach</span>
  </div>
}

type Props = {
  origin: number
  tool: Tool
  centres: Centres
  times: Float64Array
  budget: number
  reachable: Uint8Array
  staff?: Float64Array | null
  housing?: Housing
  zoom: number
  setZoom: (scale: number) => void
  onChoose: (cell: number) => void
}

export default function Board({origin, tool, centres, times, budget, reachable, staff, housing, zoom, setZoom, onChoose}: Props) {
  const grid = useRef<HTMLCanvasElement>(null)
  const viewport = useRef<HTMLDivElement>(null)
  const [hover, setHover] = useState<number | null>(null)
  const [focus, setFocus] = useState<number | null>(null)
  const cursor = hover ?? focus
  const type = cursor === null ? undefined : centres.get(cursor)
  const pickPin = tool === 'erase' || tool === 'inspect'

  useLayoutEffect(() => {
    const canvas = grid.current!
    const redraw = () => draw(canvas, times, reachable, staff, housing)
    redraw()
    const observer = new ResizeObserver(redraw)
    observer.observe(canvas)
    return () => observer.disconnect()
  }, [times, reachable, staff, housing])

  const zoomTarget = useRef(origin)
  zoomTarget.current = origin
  useLayoutEffect(() => {
    const box = viewport.current!
    const cell = zoomTarget.current
    const step = grid.current!.clientWidth / SIDE
    box.scrollLeft = (xOf(cell) + 0.5) * step - box.clientWidth / 2
    box.scrollTop = (yOf(cell) + 0.5) * step - box.clientHeight / 2
    setHover(null)
  }, [zoom])

  function hit(event: MouseEvent) {
    const bounds = grid.current!.getBoundingClientRect()
    const x = Math.floor((event.clientX - bounds.left) * SIDE / bounds.width)
    const y = Math.floor((event.clientY - bounds.top) * SIDE / bounds.height)
    return cellAt(clamp(x), clamp(y))
  }
  function keyboard(event: KeyboardEvent) {
    const current = focus ?? origin
    let x = xOf(current), y = yOf(current)
    switch (event.key) {
      case 'ArrowLeft': x--; break
      case 'ArrowRight': x++; break
      case 'ArrowDown': y++; break
      case 'ArrowUp': y--; break
      case 'Enter': case ' ': onChoose(current); event.preventDefault(); return
      case 'Escape': grid.current!.blur(); return
      default: return
    }
    event.preventDefault()
    setHover(null)
    const next = cellAt(clamp(x), clamp(y))
    setFocus(next)
    const box = viewport.current!
    const step = grid.current!.clientWidth / SIDE
    const px = (xOf(next) + .5) * step, py = (yOf(next) + .5) * step
    box.scrollLeft = Math.min(px - step, Math.max(box.scrollLeft, px + step - box.clientWidth))
    box.scrollTop = Math.min(py - step, Math.max(box.scrollTop, py + step - box.clientHeight))
  }

  return <>
    <div className="map-frame">
      {zoom === 1 && ticks.map(t => <span key={t}>
        <span className="axis axis-x" style={{left: percent(t - 1)}}>{t}</span>
        <span className="axis axis-y" style={{top: percent(t - 1)}}>{t}</span>
      </span>)}
      <div className="viewport" ref={viewport} onScroll={() => setHover(null)}>
        <div className="surface" style={{width: zoom * 100 + '%'}}>
          <canvas ref={grid} tabIndex={0} role="application"
            aria-label="70 by 70 city. Use arrow keys to select a block, then Enter to apply the selected tool."
            onFocus={e => { if (e.currentTarget.matches(':focus-visible')) setFocus(origin) }}
            onBlur={() => setFocus(null)}
            onKeyDown={keyboard}
            onClick={e => { setFocus(null); onChoose(hit(e)) }}
            onPointerMove={e => { if (e.pointerType !== 'touch') setHover(hit(e)) }}
            onPointerLeave={() => setHover(null)}
          />
          {Array.from(centres, ([cell, kind]) => housing?.hidePins && cell !== origin ? null :
            <span key={cell} style={{...position(cell), pointerEvents: pickPin ? 'auto' : 'none'}} aria-hidden="true"
              onPointerMove={e => { if (e.pointerType !== 'touch') setHover(cell) }}
              onPointerLeave={() => setHover(null)}
              onClick={() => { setFocus(null); onChoose(cell) }}
              className={'pin ' + kind + (cell === origin ? ' selected' : '')}>
              <Icon name={kind} size={15}/>
            </span>
          )}
          {!centres.has(origin) && <span className="origin" style={position(origin)} />}
          {cursor !== null && <span className="cursor" style={position(cursor)} />}
        </div>
      </div>
      {cursor !== null && <div className="readout" role="status" style={{
        bottom: yOf(cursor) > SIDE / 2 ? 'auto' : '10px',
        top: yOf(cursor) > SIDE / 2 ? '10px' : 'auto',
      }}>
        <span>X {xOf(cursor)+1} &nbsp; Y {yOf(cursor)+1}</span>
        {type && <span className="capitalize">{type}</span>}
        {housing && housing.layer !== 'staff' ? housing.result && <>
          <b>{(100 * housing.result.occupancy[cursor]).toFixed(1)}% occupied</b>
          {!!housing.result.occupancy[cursor] && <span>{housing.result.minutes[cursor].toFixed(1)} min</span>}
          {type === 'employment' && <span>{(100 * housing.result.filled[cursor]).toFixed(1)}% staffed</span>}
        </> : <>
          <b>{times[cursor].toFixed(1)} min</b>
          {staff === undefined ? <span>{reachable[cursor] ? 'In reach' : 'Out of reach'}</span>
            : staff && <span>{staffShare(staff[cursor])} of staff</span>}
        </>}
      </div>}
    </div>
    <div className="map-foot">
      {housing || staff !== undefined ? <GradientLegend layer={housing?.layer ?? 'staff'}/> : <TimeLegend budget={budget}/>}
      <div className="zoom">
        <button aria-label="Zoom out" disabled={zoom === 1} onClick={() => setZoom(zoom / 2)}><Icon name="minus" size={15}/></button>
        <button aria-label="Fit city" title="Fit city" onClick={() => setZoom(1)}>{zoom}×</button>
        <button aria-label="Zoom in" disabled={zoom === 4} onClick={() => setZoom(zoom * 2)}><Icon name="plus" size={15}/></button>
      </div>
    </div>
    <div className="tool-hint" role="status">
      {tool === 'inspect' ? housing && housing.layer !== 'staff'
        ? 'Click a block to inspect housing or a purple dot to see its employees.'
        : staff === undefined
        ? 'Click an employer for staff origins or another block for reachability.'
        : 'Hover to inspect a home. Click another employer to compare.'
        : tool === 'erase' ? 'Click a centre to remove it. Press Esc to return to Inspect.'
        : 'Click blocks to add ' + tool + ' centres. Press Esc to return to Inspect.'}
    </div>
  </>
}
