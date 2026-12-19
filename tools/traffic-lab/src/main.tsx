import { StrictMode, useEffect, useMemo, useState } from 'react'
import { createRoot } from 'react-dom/client'
import Board from './Board'
import { Commutes, JobBalance, useEmployment } from './Employment'
import Settlement from './SettlementView'
import { Movement } from './Controls'
import CitySize, { sizeDefaults } from './CitySizeView'
import CityForms, { formDefaults } from './CityFormsView'
import { defaults, jobPattern } from './settlement'
import { Icon, Logo } from './icons'
import {
  BLOCKS, BLOCK_METRES, DEFAULT_BUDGET, DEFAULT_ORIGIN, FREE_FLOW_KMH, SIDE, SPEED_KMH,
  SPEED_PRIOR, countCentres, coverage, edit, travelTimes, uniformEmployment, xOf, yOf,
} from './model'
import type { Centres, Geometry, Tool } from './model'
import './style.css'
import './settlement.css'
import './citySize.css'
import './cityForms.css'

const tools: { key: Tool, name: string }[] = [
  { key: 'inspect', name: 'Inspect' },
  { key: 'commercial', name: 'Commercial' },
  { key: 'employment', name: 'Employment' },
  { key: 'erase', name: 'Erase' },
]
const number = (n: number) => n.toLocaleString('en-US')
const empty: Centres = new Map()
const uniform = uniformEmployment()
const downtown = jobPattern(1)
const activeMap = () => window.location.hash === '#settlement' ? 'settlement'
  : window.location.hash === '#city-size' ? 'size'
  : window.location.hash === '#city-forms' ? 'forms'
  : window.location.hash === '#uniform-employment' ? 'uniform' : 'sandbox'

function useCentreEdits(initial: Centres) {
  const [history, setHistory] = useState<Centres[]>([initial])
  const [index, setIndex] = useState(0)
  const centres = history[index]
  function record(next: Centres) {
    if (next === centres) return
    const updated = [...history.slice(0, index + 1), next].slice(-101)
    setHistory(updated)
    setIndex(updated.length - 1)
  }
  return { centres, record, history, index, setIndex, restore: () => record(initial) }
}

function App() {
  const [origin, setOrigin] = useState(DEFAULT_ORIGIN)
  const [budget, setBudget] = useState(DEFAULT_BUDGET)
  const [geometry, setGeometry] = useState<Geometry>('direct')
  const [zoom, setZoom] = useState(1)
  const [tool, setTool] = useState<Tool>('inspect')
  const [map, setMap] = useState(activeMap)
  const uniformMap = map === 'uniform'
  const settlement = map === 'settlement'
  const sizeTest = map === 'size'
  const formTest = map === 'forms'
  const comparison = sizeTest || formTest
  const [sizeSettings, setSizeSettings] = useState(sizeDefaults)
  const [formSettings, setFormSettings] = useState(formDefaults)
  const [settings, setSettings] = useState(defaults)
  const [resetCount, setResetCount] = useState(0)
  const [showEmployees, setShowEmployees] = useState(true)
  const sandboxEdits = useCentreEdits(empty)
  const uniformEdits = useCentreEdits(uniform)
  const settlementEdits = useCentreEdits(downtown)
  const { centres, record, history, index, setIndex, restore } =
    settlement ? settlementEdits : uniformMap ? uniformEdits : sandboxEdits
  const times = useMemo(() => travelTimes(origin, geometry), [origin, geometry])
  const { count, reachable } = useMemo(() => coverage(times, budget), [times, budget])
  const workplace = centres.get(origin) === 'employment'
  const inspecting = !settlement && !comparison && workplace && showEmployees
  const { allocation, employer } = useEmployment(centres, geometry, times, inspecting)
  const totals = countCentres(centres, reachable)
  const share = (100 * count / BLOCKS).toFixed(1) + '%'
  function choose(cell: number) {
    if (tool === 'inspect') {
      setOrigin(cell)
      setShowEmployees(true)
    } else record(edit(centres, cell, tool))
  }
  function reset() {
    if (formTest) {
      setFormSettings({ ...formDefaults })
      return
    }
    if (sizeTest) {
      setSizeSettings(sizeDefaults)
      setGeometry('direct')
      return
    }
    setOrigin(DEFAULT_ORIGIN)
    setBudget(DEFAULT_BUDGET)
    setGeometry('direct')
    setZoom(1)
    setTool('inspect')
    setShowEmployees(true)
    if (settlement) {
      setSettings(defaults)
      setResetCount(count => count + 1)
    }
    restore()
  }
  useEffect(() => {
    function switchMap() {
      setMap(activeMap())
      setTool('inspect')
      setShowEmployees(true)
    }
    window.addEventListener('hashchange', switchMap)
    return () => window.removeEventListener('hashchange', switchMap)
  }, [])
  useEffect(() => {
    if (comparison) return
    function shortcut(e: KeyboardEvent) {
      if (e.key === 'Escape') setTool('inspect')
      if (!(e.metaKey || e.ctrlKey)) return
      const key = e.key.toLowerCase()
      if (key !== 'z' && key !== 'y') return
      e.preventDefault()
      const change = e.shiftKey || key === 'y' ? 1 : -1
      setIndex(i => Math.max(0, Math.min(history.length - 1, i + change)))
    }
    window.addEventListener('keydown', shortcut)
    return () => window.removeEventListener('keydown', shortcut)
  }, [history, setIndex, comparison])

  const toolbar = <div className="toolbar" role="group" aria-label="Map tools">
    {tools.map(({key, name}) => <button key={key} className={'tool ' + key} aria-pressed={tool===key}
      onClick={() => setTool(key)}><Icon name={key}/>{name}</button>)}
    <div className="history">
      <button title="Undo centre edit (Ctrl+Z)" aria-label="Undo centre edit" disabled={index === 0}
        onClick={() => setIndex(index-1)}><Icon name="undo"/></button>
      <button title="Redo centre edit (Ctrl+Y)" aria-label="Redo centre edit" disabled={index === history.length-1}
        onClick={() => setIndex(index+1)}><Icon name="redo"/></button>
    </div>
  </div>
  return <>
    <header>
      <div className="top">
        <div className="brand"><Logo/>Megablock</div>
        <h1>Traffic lab</h1>
        <nav className="maps" aria-label="City map">
          <a href="#sandbox" aria-current={map === 'sandbox' ? 'page' : undefined}>Sandbox</a>
          <a href="#uniform-employment" aria-current={uniformMap ? 'page' : undefined}>Uniform employment</a>
          <a href="#settlement" aria-current={settlement ? 'page' : undefined}>Settlement</a>
          <a href="#city-size" aria-current={sizeTest ? 'page' : undefined}>City size</a>
          <a href="#city-forms" aria-current={formTest ? 'page' : undefined}>City forms</a>
        </nav>
        <span className="city-size"><Icon name="city" size={16}/> {sizeTest ? 'Square cities' : formTest ? 'City forms' : SIDE+' × '+SIDE+' blocks'} <span>·</span> {BLOCK_METRES} m per block</span>
        <button className="reset" onClick={reset} title="Reset the map, travel time and movement settings">
          <Icon name="reset" size={16}/> Reset
        </button>
      </div>
    </header>
    {formTest ? <CityForms settings={formSettings} setSettings={setFormSettings}/>
    : sizeTest ? <CitySize {...{geometry, setGeometry}} settings={sizeSettings} setSettings={setSizeSettings}/>
    : settlement ? <Settlement key={resetCount} {...{toolbar, origin, centres, record, tool, settings, setSettings,
      zoom, setZoom, geometry, setGeometry, choose, reachable, budget}}/> : <main>
      <section className={'panel map' + (uniformMap ? ' uniform-map' : '')} aria-label="Interactive city">
        {toolbar}
        <Board {...{origin, centres, tool, times, budget, reachable, zoom, setZoom}} onChoose={choose}
          staff={inspecting ? employer?.shares ?? null : undefined}/>
      </section>
      <aside>
        <section className="panel controls">
          <div className="row">
            <h2>{workplace ? 'Employment centre' : 'Reachability'}</h2>
            <span className="coords" title="Origin coordinates"><Icon name="target" size={16}/>
              X {xOf(origin)+1} &nbsp;Y {yOf(origin)+1}</span>
          </div>
          {workplace && <div className="modes views" role="group" aria-label="Map layer">
            <button onClick={()=>setShowEmployees(true)} aria-pressed={inspecting}>Employee origins</button>
            <button onClick={()=>setShowEmployees(false)} aria-pressed={!inspecting}>Reachability</button>
          </div>}
          {inspecting ? <Commutes employer={employer} allocation={allocation}/> : <>
          <div className="metric row" aria-live="polite">
            <div><strong>{number(count)}</strong> <span>of {number(BLOCKS)} blocks</span></div>
            <b>{share}</b>
          </div>
          <div className="progress"><div style={{width: share}}/></div>
          <div className="row budget">
            <label htmlFor="minutes">One-way time budget</label>
            <output htmlFor="minutes">{budget} min</output>
          </div>
          <input type="range" id="minutes" min="5" max="90" step="5" value={budget}
            aria-valuetext={budget+' minutes'} onChange={e => setBudget(e.target.valueAsNumber)}
            style={{ backgroundSize: (budget - 5) / 85 * 100 + '% 5px, 100% 5px' }}/>
          <div className="row limits"><span>5 min</span><span>90 min</span></div>
          </>}
          <div className="movement">
            <h3>Movement</h3>
            <Movement {...{geometry, setGeometry}}/>
            <p>{geometry === 'direct' ? 'Straight-line travel in any direction.' : 'Travel along rows and columns only.'}</p>
          </div>
        </section>
        {inspecting ? allocation && employer && <JobBalance allocation={allocation} employer={employer}/> : <>
        <section className="panel centres">
          <div className="row"><h2>Centres</h2><span className="caption">In reach / total</span></div>
          {(['commercial','employment'] as const).map(kind =>
            <div key={kind} className={'row centre-row ' + kind}>
              <span className="symbol"><Icon name={kind} size={19}/></span>
              <span className="capitalize">{kind}</span>
              <span className="counts"><b>{number(totals[kind].inside)}</b> / {number(totals[kind].total)}</span>
            </div>
          )}
          {!workplace && <p>{totals.employment.total ? 'Inspect an employer to see where its staff live.' : 'Add an employer to explore employee origins.'}</p>}
        </section>
        <section className="panel assumptions">
          <div className="row"><h2>Model inputs</h2><span className="tag">Iteration 1</span></div>
          <dl>
            <div><dt>Population</dt><dd>Uniform</dd></div>
            <div><dt>Free-flow speed</dt><dd>{FREE_FLOW_KMH} km/h</dd></div>
            <div><dt>Speed prior</dt><dd>{SPEED_PRIOR*100}%</dd></div>
            <div><dt>Expected speed</dt><dd>{SPEED_KMH} km/h</dd></div>
          </dl>
          <p>Equal, independent capacity in every direction.</p>
        </section>
        </>}
      </aside>
    </main>}
  </>
}

createRoot(document.getElementById('root')!).render(<StrictMode><App/></StrictMode>)
