import { useEffect, useMemo, useRef, useState } from 'react'
import type { ReactNode } from 'react'
import SettlementWorker from './settlement.worker.ts?worker&inline'
import { employeeOrigins, employmentCells, WORKFORCE } from './allocation'
import { travelTimes, xOf, yOf } from './model'
import type { Centres, Geometry, Tool } from './model'
import { jobPattern, retention } from './settlement'
import type { Scenario, Settings, SettlementResult } from './settlement'
import Board from './Board'
import { Icon } from './icons'
import { Movement, Slider } from './Controls'

const presets = [1, 2, 3, 4].map(spacing => jobPattern(spacing))
const percent = (v?: number | null) => v == null ? '—' : (100 * v).toFixed(1) + '%'
const minutes = (v?: number | null) => v == null ? '—' : v.toFixed(1) + ' min'
const layers = { occupancy: 'Occupancy', commutes: 'Commute time', staff: 'Employee origins' }
type Layer = keyof typeof layers

function useSettlement(scenario: Scenario) {
  const worker = useRef<Worker | null>(null)
  const serial = useRef(0)
  const [last, setLast] = useState<{ scenario: Scenario, result: SettlementResult | null }>()
  const { jobs, speed, geometry, ratio } = scenario
  // Stop outdated solves when changing the network. A penalty adjustment only
  // needs the second pass, so keep the worker's cached demand for that case.
  useEffect(() => {
    const solver = new SettlementWorker()
    worker.current = solver
    return () => solver.terminate()
  }, [jobs, speed, geometry, ratio])
  useEffect(() => {
    const solver = worker.current!
    const id = ++serial.current
    solver.onmessage = ({ data }) => {
      if (id === data.id) setLast({ scenario, result: data.result })
    }
    solver.onerror = () => setLast({ scenario, result: null })
    const timer = setTimeout(() => solver.postMessage({ id, scenario }), 55)
    return () => clearTimeout(timer)
  }, [scenario])
  // Keep the last consistent numbers and colours while dragging a slider.
  // Never reuse them with a different set of employers.
  return {
    pending: last?.scenario !== scenario,
    displayed: last?.scenario.jobs === jobs ? last.scenario : scenario,
    result: last?.scenario.jobs === jobs ? last.result : undefined,
  }
}

type Props = {
  toolbar: ReactNode
  origin: number
  centres: Centres
  record: (centres: Centres) => void
  tool: Tool
  choose: (cell: number) => void
  zoom: number
  setZoom: (scale: number) => void
  geometry: Geometry
  setGeometry: (g: Geometry) => void
  settings: Settings
  setSettings: (s: Settings) => void
  reachable: Uint8Array
  budget: number
}

export default function Settlement({ toolbar, origin, centres, record, tool, choose, geometry, setGeometry,
  zoom, setZoom, settings, setSettings, reachable, budget }: Props) {
  const [view, setView] = useState<Layer>('occupancy')
  const [hidePins, setHidePins] = useState(false)
  const workplace = centres.get(origin) === 'employment'
  const layer = view === 'staff' && !workplace ? 'occupancy' : view
  const jobs = useMemo(() => employmentCells(centres), [centres])
  const scenario = useMemo(() => ({ ...settings, jobs, geometry }), [settings, jobs, geometry])
  const { result, displayed, pending } = useSettlement(scenario)
  const times = useMemo(() => travelTimes(origin, displayed.geometry, displayed.speed),
    [origin, displayed.geometry, displayed.speed])
  const employer = useMemo(() => workplace && result
    ? employeeOrigins(result.market, times) : undefined, [workplace, result, times])
  const current = presets.findIndex(pattern => jobs.length === pattern.size && jobs.every(cell => pattern.has(cell)))
  function preset(index: number) {
    if (index === current) return
    const next = new Map(presets[index])
    for (const [cell, kind] of centres) if (kind === 'commercial' && !next.has(cell)) next.set(cell, kind)
    record(next)
    setView('occupancy')
    setHidePins(false)
  }
  function inspect(cell: number) {
    if (tool === 'inspect') {
      if (centres.get(cell) === 'employment' && !hidePins) setView('staff')
      else if (view === 'staff') setView('occupancy')
    }
    choose(cell)
  }
  const expected = jobs.length ? result?.expected[origin] : undefined
  const occupied = result?.occupancy[origin]
  const actualRatio = settings.ratio * jobs.length / WORKFORCE
  const adjust = (changes: Partial<Settings>) => setSettings({ ...settings, ...changes })
  const housing = useMemo(() => ({layer, result, hidePins: hidePins && tool==='inspect'}),
    [layer, result, hidePins, tool])
  return <main className="settlement" aria-busy={pending}>
    <aside className="parameters">
      <section className="panel">
        <div className="row"><h2>Job locations</h2><span className="caption">{jobs.length} centres</span></div>
        <div className="patterns" role="group" aria-label="Employment spacing">
          {['Downtown', '2 blocks', '3 blocks', 'Uniform'].map((name, i) =>
            <button key={name} aria-pressed={i===current} onClick={() => preset(i)}
              title={'Place 289 centres every '+ (i+1) + (i===0 ? ' block' : ' blocks')}>
              <span className="pattern" style={{gap: i+1}} aria-hidden="true">
                {Array.from({ length: 9 }, (_, j) => <i key={j}/>)}
              </span>{name}
            </button>)}
        </div>
        <p>{current < 0 ? 'Custom layout · '+actualRatio.toFixed(2)+' jobs per initial worker'
          : current === 0 ? '17 × 17 centres clustered downtown.' : 'One centre every '+(current+1)+' blocks.'}</p>
        <Slider name="ratio" label={jobs.length === WORKFORCE ? 'Jobs per initial worker' : 'Base ratio at 289 centres'} value={settings.ratio} min={0.5} max={2}
          step={0.05} unit="" onChange={ratio=>adjust({ratio})}/>
      </section>
      <section className="panel">
        <h2>Movement</h2>
        <Movement {...{geometry, setGeometry}}/>
        <Slider name="speed" label="Travel speed" value={settings.speed} min={15} max={50} unit=" km/h"
          onChange={speed=>adjust({speed})}/>
      </section>
      <section className="panel penalty">
        <div className="row">
          <h2><label htmlFor="penalty">Commute penalty</label></h2>
          <input type="checkbox" id="penalty" role="switch" checked={settings.penalty}
            onChange={e=>adjust({penalty:e.target.checked})}/>
        </div>
        <fieldset disabled={!settings.penalty}>
          <Slider name="threshold" label="Starts after" value={settings.threshold} min={10} max={60}
            step={5} unit=" min" onChange={threshold=>adjust({threshold})}/>
          <Slider name="falloff" label="Penalty decay" value={settings.falloff} min={5} max={45}
            step={5} unit=" min" onChange={falloff=>adjust({falloff})}/>
        </fieldset>
        <p>{settings.penalty
          ? 'At a '+(settings.threshold+settings.falloff)+' min average, a block keeps 37% of its capped demand.'
          : 'Only the housing limit applies. Each block can fill up to its starting population.'}</p>
      </section>
    </aside>
    <section className="panel map uniform-map" aria-label="Settlement map">
      {toolbar}
      <div className="map-options">
        <div className="modes" role="group" aria-label="Map layer">
          {(Object.keys(layers) as Layer[]).map(key=>
            <button key={key} disabled={key==='staff' && !workplace} aria-pressed={layer===key}
              onClick={()=>setView(key)}>{layers[key]}</button>)}
        </div>
        <label className="show-jobs"><input type="checkbox" checked={!hidePins}
          onChange={event=>setHidePins(!event.target.checked)}/>Markers</label>
      </div>
      <Board {...{origin, centres, tool, times, budget, reachable, zoom, setZoom}} onChoose={inspect}
        housing={housing}
        staff={layer==='staff' ? employer?.shares ?? null : undefined}/>
    </section>
    <aside className="outcomes">
      <section className="panel results" aria-live="polite" aria-busy={pending}>
        <div className="row"><h2>Citywide</h2><span className="tag">{pending ? 'Calculating…' :
          result === null ? 'Error' : !jobs.length ? 'No jobs' : settings.penalty ? 'Penalty on' : 'Penalty off'}</span></div>
        {result === null && <p role="alert">Couldn’t balance the allocation. Try another layout or speed.</p>}
        {!jobs.length && <p>Place an employment centre to attract residents.</p>}
        <div className="means">
          <div>Residents kept<strong>{percent(result?.population)}</strong></div>
          <div>Mean commute<strong>{result?.mean != null ? result.mean.toFixed(2) : '—'} <small>min</small></strong></div>
        </div>
        <dl>
          <div><dt>Homes vacant</dt><dd>{percent(result && 1-result.population)}</dd></div>
          <div><dt>Jobs filled</dt><dd>{percent(result?.jobFill)}</dd></div>
          <div><dt>Commutes over 45 min</dt><dd>{percent(result?.over45)}</dd></div>
          <div><dt>Outer ring occupied</dt><dd>{percent(result?.outer)}</dd></div>
        </dl>
        <p>The outer ring covers the 10 blocks nearest each edge. All trips are one way.</p>
      </section>
      <section className="panel block">
        <div className="row"><h2>Selected block</h2>
          <span className="coords">X {xOf(origin)+1} &nbsp;Y {yOf(origin)+1}</span></div>
        <dl>
          <div><dt>Housing demand</dt><dd>{percent(result?.demand[origin])}</dd></div>
          <div><dt>After housing limit</dt><dd>{percent(result && Math.min(1,result.demand[origin]))}</dd></div>
          <div><dt>Expected commute</dt><dd>{minutes(expected)}</dd></div>
          <div><dt>Demand retained</dt><dd>{expected == null ? '—' : '× '+percent(retention(expected,displayed))}</dd></div>
          <div><dt>Homes occupied</dt><dd>{percent(occupied)}</dd></div>
        </dl>
        <div className="progress"><div style={{width:percent(occupied ?? 0)}}/></div>
        <p>{occupied ? 'Residents commute '+minutes(result?.minutes[origin])+' on average.' : 'Housing capacity is equal across blocks.'}</p>
        {workplace && <>
          <h3 className="workplace"><Icon name="employment" size={16}/>Employment centre</h3>
          <dl>
            <div><dt>Jobs filled</dt><dd>{percent(result?.filled[origin])}</dd></div>
            <div><dt>Staff commute</dt><dd>{minutes(employer?.stats.mean)}</dd></div>
          </dl>
        </>}
      </section>
    </aside>
  </main>
}
