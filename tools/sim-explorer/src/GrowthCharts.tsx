import { useState } from 'react'
import { TimelineChart, type Trace } from './EraCurvesView'
import { REAL_LA_CENSUS_POP_M } from './growth'
import { transitShare, type ApiGrowthTurn } from './liveTypes'

type Chart = {
  title: string; unit: string; right?: string
  measures: [string, (turn: ApiGrowthTurn) => number][]
}
const charts: Chart[] = [
  { title: 'Metro population & homes', unit: 'M', measures: [
    ['Population',t => t.population/1e6], ['Homes',t => t.homes/1e6],
  ] },
  { title: 'Mean rent & welfare', unit: '$/rm', right: 'Welfare', measures: [
    ['Rent',t => t.meanRent], ['Welfare',t => t.welfare],
  ] },
  { title: 'Car ownership & transit', unit: '%', measures: [
    ['Car ownership',t => t.carOwnership*100], ['Transit share',t => transitShare(t.modeShares)*100],
  ] },
  { title: 'Satellite communities', unit: 'homes', measures: [
    ['Oxnard',t => t.oxnardHomes], ['Palmdale',t => t.palmdaleHomes],
  ] },
]

function bounds(values: number[], unit: string) {
  if (unit === '%') return { min:0, max:100, unit }
  let min = Math.min(...values), max = Math.max(...values)
  if (unit !== 'Welfare') min = Math.min(min,0)
  if (unit === 'Welfare' && max-min < 0.1) { min -= 0.05; max += 0.05 }
  if (min === max) max += 1
  const step = 10 ** Math.floor(Math.log10(max-min)-0.3)
  return { min:Math.floor(min/step)*step, max:Math.ceil(max/step)*step, unit }
}

type Props = {
  turns: ApiGrowthTurn[]; pinned?: ApiGrowthTurn[]; activeYear: number
  snapshots: number[]; onPick?: (year: number) => void
}
export function GrowthCharts({ turns, pinned, activeYear, snapshots, onPick }: Props) {
  const [hover,setHover] = useState<number>()
  return <div className="plot-grid">
    {charts.map(c => {
      const lines: Trace[] = []
      for (const [index,run] of [turns,pinned].entries()) {
        if (!run) continue
        const dashed = index === 1
        c.measures.forEach(([name,measure],i) => lines.push({
          name: (dashed ? 'Pin · ' : '') + name, color:i ? '#ac9bff' : '#52decd',
          years:run.map(t => t.year), values:run.map(measure), dashed, right:!!c.right && i === 1,
        }))
      }
      if (c.title === 'Metro population & homes' && turns.length > 0) {
        const minY = turns[0].year, maxY = Math.max(turns[turns.length - 1].year, pinned?.at(-1)?.year ?? 0)
        const census = REAL_LA_CENSUS_POP_M.filter(p => p.year >= minY && p.year <= maxY)
        if (census.length >= 2) {
          lines.push({
            name: 'Real LA Census', color: '#f5b864',
            years: census.map(p => p.year), values: census.map(p => p.popM), dashed: true, right: false,
          })
        }
      }
      const values = (right: boolean) => lines.filter(s => s.right === right).flatMap(s => s.values).filter(v => v != null)
      return <TimelineChart key={c.title} title={c.title} lines={lines}
        axis={bounds(values(false),c.unit)} right={c.right ? bounds(values(true),c.right) : undefined}
        activeYear={activeYear} hover={hover} onHover={setHover} snapshots={snapshots} onPick={onPick}/>
    })}
  </div>
}
