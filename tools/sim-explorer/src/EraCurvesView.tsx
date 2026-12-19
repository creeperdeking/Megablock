import { useState } from 'react'
import type { ApiEraCurvesDto } from './liveTypes'

export type Trace = {
  name: string; color: string; years: number[]; values: (number | null)[]
  unlock?: number | null; dashed?: boolean; right?: boolean
}
export type Axis = { min: number; max: number; unit: string }
type ChartProps = {
  title: string; lines: Trace[]; axis: Axis; right?: Axis; milestones?: number[]
  activeYear: number; hover?: number; onHover: (year?: number) => void
  snapshots?: number[]; onPick?: (year: number) => void
}

const ticks = [1860,1900,1940,1980,2020,2060]
function nearest(years: number[], year: number) {
  return years.reduce((a,b) => Math.abs(a-year) <= Math.abs(b-year) ? a : b)
}
function format(n: number, unit: string, tick = false) {
  if (tick && Math.abs(n) >= 10000) return n.toLocaleString('en-US',{ notation:'compact', maximumSignificantDigits:3 })
  return n.toLocaleString('en-US', { maximumFractionDigits: tick ? 4 : 6 }) + (unit === '%' ? '%' : '')
}

export function TimelineChart({ title, lines, axis, right, milestones, activeYear, hover, onHover, snapshots, onPick }: ChartProps) {
  const end = right ? 319 : 359
  const x = (year: number) => 48 + (year-1860)/200*(end-48)
  const y = (v: number, a: Axis) => 115 - (v-a.min)/(a.max-a.min)*92
  const years = lines.some(s => s.dashed)
    ? [...new Set(lines.flatMap(s => s.years))].sort((a,b) => a-b)
    : lines[0].years
  const year = hover ?? nearest(years, activeYear)
  function cursor(e: React.MouseEvent<SVGSVGElement>) {
    const rect = e.currentTarget.getBoundingClientRect()
    return 1860 + ((e.clientX-rect.left)*380/rect.width-48)/(end-48)*200
  }
  function line(s: Trace, i: number) {
    const a = s.right ? right! : axis
    const points = s.values.map((v,j) => v == null ? null : [x(s.years[j]),y(v,a)])
    const path = points.map((p,j) => p ? (points[j-1] ? 'L' : 'M') + p.join(' ') : '').join('')
    const point = points[s.years.indexOf(year)]
    return <g key={i}>
      <path d={path} fill="none" stroke={s.color} strokeWidth={s.dashed ? 1.6 : 2}
        strokeDasharray={s.dashed ? '5 4' : undefined} opacity={s.dashed ? 0.8 : 1}/>
      {s.unlock != null && <g fill={s.color}>
        <path d={'M' + x(s.unlock) + ' 22 l-4 -5 h8 Z'}/>
        <text x={x(s.unlock)} y={12}>{s.unlock}</text>
      </g>}
      {point && <circle cx={point[0]} cy={point[1]} r="3" stroke={s.color} fill={s.dashed ? '#162332' : s.color}/>}
    </g>
  }
  return <section className="plot">
    <div className="row spread"><strong>{title}</strong><b>{year}</b></div>
    <div className="row spread"><small>{axis.unit}</small>{right && <small>{right.unit}</small>}</div>
    <svg viewBox="0 0 380 141" role="img" aria-label={title} className={onPick ? 'scrub' : ''}
      onMouseMove={e => onHover(nearest(years,cursor(e)))} onMouseLeave={() => onHover()}
      onClick={e => {
        if (!snapshots?.length || !onPick) return
        const target = nearest(snapshots,cursor(e))
        if (Math.abs(target-cursor(e)) <= 5.1) onPick(target)
      }}>
      {[0,0.25,0.5,0.75,1].map(t => {
        const cy = 115-92*t
        return <g key={t}>
          <line x1="48" x2={end} y1={cy} y2={cy} stroke="#344354"/>
          <text x="43" y={cy+4} textAnchor="end">{format(axis.min+(axis.max-axis.min)*t,axis.unit,true)}</text>
          {right && <text x={end+5} y={cy+4} textAnchor="start">{format(right.min+(right.max-right.min)*t,right.unit,true)}</text>}
        </g>
      })}
      {ticks.map(t => <text key={t} x={x(t)} y="134">{t}</text>)}
      {milestones?.map(m => <line key={m} x1={x(m)} x2={x(m)} y1="23" y2="115" stroke="#718097" strokeDasharray="3 4"/>)}
      <line x1={x(activeYear)} x2={x(activeYear)} y1="19" y2="119" stroke="#ffce74" strokeWidth="1.6" strokeDasharray="5 3"/>
      {hover != null && <line x1={x(hover)} x2={x(hover)} y1="21" y2="115" stroke="#dae8f8"/>}
      {lines.map(line)}
      {snapshots?.map(t => <circle key={t} r="2.6" cx={x(t)} cy="116" fill="#ffce74"/>)}
    </svg>
    {lines.map((s,i) => {
      const v = s.values[s.years.indexOf(year)]
      const unit = (s.right ? right! : axis).unit
      return <div key={i} className="trace">
        <span><i style={{borderColor:s.color,borderTopStyle:s.dashed ? 'dashed' : 'solid'}}/>{s.name}</span>
        <span title={v == null ? undefined : String(v)}>{v == null ? '—' : format(v,unit) + (unit === '%' ? '' : ' ' + unit)}</span>
      </div>
    })}
  </section>
}

export function EraCurvesView({ curves, activeYear }: { curves: ApiEraCurvesDto; activeYear: number }) {
  const [hover,setHover] = useState<number>()
  return <>
    <h2>Era assumptions</h2>
    <p>Gold line · {activeYear} &nbsp; / &nbsp; Gray dashes · milestones &nbsp; / &nbsp; ▼ unlock</p>
    <p>Hover to compare the engine’s two-year samples across charts.</p>
    <div className="plot-grid">
      {curves.charts.map(c => {
        const factor = c.unit === '%' ? 100 : 1
        return <TimelineChart key={c.title} title={c.title} activeYear={activeYear} hover={hover} onHover={setHover}
          milestones={c.milestones} axis={{ min:c.minY*factor, max:c.maxY*factor, unit:c.unit }}
          lines={c.series.map(s => ({
            name:s.name, years:curves.years, color:s.hexColor, unlock:s.unlockYear,
            values:s.values.map(v => v == null ? null : v*factor),
          }))}/>
      })}
    </div>
  </>
}
