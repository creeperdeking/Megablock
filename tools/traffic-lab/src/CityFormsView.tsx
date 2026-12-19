import { useEffect, useState } from 'react'
import FormWorker from './cityForms.worker.ts?worker&inline'
import { forms } from './cityForms.ts'
import type { FormRequest, Results, Settings, Stats } from './cityForms.ts'
import data from '../studies/city_form_inputs.json'

const cases = {
  linear: ['Linear', 'Strip of mixed development'],
  circular: ['Circular', 'Disc of mixed development'],
  polycentric: ['Polycentric', 'Same disc, four job centres'],
  monocentric: ['Monocentric', 'Same disc, one downtown'],
  uniform: ['Uniform', 'Whole map developed'],
}
const hiring = { balanced: '1.0', surplus: '1.2', uncapped: 'No limit' }
const settlements = { fixed: 'Fixed population', housing: 'Housing limits' }
const explanation = {
  fixed: 'All 100,000 workers stay in their starting blocks.',
  housing: 'Workers seek homes near their jobs. Each block can house its starting population. Excess applicants leave without trying another block.',
}
type Rule = keyof typeof hiring
type Settlement = keyof typeof settlements
export const formDefaults: Settings = { side: 256, speed: 35, rule: 'balanced', settlement: 'housing', tau: data.tau }
const count = (n: number) => Math.round(n).toLocaleString('en-US')
const percent = (n: number) => (100 * Math.max(0, n)).toFixed(1) + '%'
const workers = 100000
const distance = (n: number) => (n * data.km).toFixed(1) + ' km'
const boundaries = { closed: 'Closed', repeated: 'Repeated' }

function Downtown({ settings, layout, radius, stats, setTau }: {
  settings: Settings, layout: FormRequest['layouts']['monocentric'], radius: number,
  stats?: Stats, setTau: (tau: number) => void
}) {
  const { side, speed, tau, settlement, rule } = settings
  const housing = settlement === 'housing'
  const profile = stats?.profile
  const [x, y, width, height] = layout.jobs[0]
  const reach = speed / 2 / data.km
  const half = radius / data.km + 1
  const nextTau = tau === 9.4 ? 15 : 9.4
  return <section className="panel downtown" aria-label="Monocentric city details">
    <div className="row">
      <h2>Monocentric city · Closed boundary</h2>
      {side === 256 && speed === 35 && housing && rule === 'balanced' &&
        <button onClick={() => setTau(nextTau)}>Compare at τ = {nextTau} min</button>}
    </div>
    <p>The residential disc has a <strong>{radius.toFixed(1)} km radius</strong>. At {speed} km/h, the trip from the edge to the
      centre takes about <strong>{Math.round(60 * radius / speed)} min</strong>. Downtown is {distance(width)} across.</p>
    <div className="downtown-grid">
      <div className="downtown-map">
        <svg viewBox={[side/2-half, side/2-half, 2*half, 2*half].join(' ')} role="img"
          aria-label="Residential disc, downtown and area within 30 minutes of a downtown job">
          <defs><clipPath id="residential-disc">
            <path d={layout.homes.map(([left, top, w, h]) => 'M'+left+' '+top+'h'+w+'v'+h+'h-'+w+'Z').join('')}/>
          </clipPath></defs>
          <g clipPath="url(#residential-disc)">
            <rect width={side} height={side} fill="#dfe7ef"/>
            {/* Reach extends out from the outer job block centres, not the middle of town. */}
            <rect x={x+.5-reach} y={y+.5-reach} width={width-1+2*reach} height={height-1+2*reach}
              rx={reach} fill="#68bea9"/>
            <rect x={x} y={y} width={width} height={height} fill="#7132ac"/>
          </g>
        </svg>
        <div><span>Downtown jobs</span><span>Within 30 min of a job</span><span>Over 30 min from all jobs</span></div>
      </div>
      <div className="downtown-analysis">
        <p>{stats && profile ? <><strong>{percent(profile.within30)}</strong> of starting homes have a job within 30 minutes.
          {' '}After matching, <strong>{percent(stats.population)}</strong> of workers remain and average <strong>{stats.minutes.toFixed(2)} min</strong> one way.</>
          : 'Waiting for the city calculation…'}</p>
        {profile && <table>
          <caption>Workers by distance from the city centre</caption>
          <thead><tr><th>Radius</th><th>Capacity</th>{housing && <th>Demand</th>}<th>Housed</th>
            <th><span className="full-label">Occupancy</span><span className="mobile-label">Full</span></th><th>Mean trip</th></tr></thead>
          <tbody>{profile.bands.map((band, i) => {
            const end = profile.bands[i+1]?.from ?? Number(radius.toFixed(1))
            const full = band.population / band.capacity
            return <tr key={band.from}>
              <th scope="row">{band.from}–{end} km</th>
              <td>{count(band.capacity * workers)}</td>
              {housing && <td>{count(band.demand * workers)}</td>}
              <td>{count(band.population * workers)}</td>
              <td><span className="occupancy-value"><span className="occupancy-bar"><i style={{width: full * 100+'%'}}/></span>{percent(full)}</span></td>
              <td>{band.minutes.toFixed(1)} min</td>
            </tr>
          })}</tbody>
        </table>}
        <p className="downtown-note">{housing && 'Demand counts workers seeking a home before each block fills. Excess demand leaves even when another block has space. '}
          The 30-minute map measures access. Workers can take longer trips.</p>
      </div>
    </div>
  </section>
}

function useBenchmark(settings: Settings, layouts: FormRequest['layouts']) {
  const [completed, setCompleted] = useState<{ settings: Settings, result: Results | null, seconds: number }>()
  useEffect(() => {
    // Drop intermediate slider positions. Terminating the worker cancels an
    // in-flight solve so an old result cannot appear under new settings.
    let solver: Worker | undefined
    const timer = setTimeout(() => {
      const start = performance.now()
      function finish(result: Results | null) {
        setCompleted({ settings, result, seconds: (performance.now() - start) / 1000 })
        solver?.terminate()
      }
      solver = new FormWorker()
      solver.onmessage = ({ data: result }: MessageEvent<Results>) => finish(result)
      solver.onerror = () => finish(null)
      solver.postMessage({ ...settings, layouts, km: data.km } satisfies FormRequest)
    }, 140)
    return () => {
      clearTimeout(timer)
      solver?.terminate()
    }
  }, [settings, layouts])
  return completed?.settings === settings ? completed : undefined
}

function NumericSetting({ value, label, min, max, onChange }: {
  value: number, label: string, min: number, max: number, onChange: (value: number) => void
}) {
  const [draft, setDraft] = useState<string>()
  return <input type="number" aria-label={label} title={label+' ('+min+'–'+max+')'} min={min} max={max} step={0.1}
    value={draft ?? value} onBlur={() => setDraft(undefined)}
    onKeyDown={e => { if (e.key === 'Enter') e.currentTarget.blur() }}
    onChange={e => {
      const input = e.currentTarget
      setDraft(input.value)
      if (input.validity.valid && input.value !== '') onChange(input.valueAsNumber)
    }}/>
}

export default function CityForms({ settings, setSettings }: {
  settings: Settings, setSettings: (s: Settings) => void
}) {
  const { side, speed, rule, settlement, tau } = settings
  const layouts = data.layouts[String(side) as keyof typeof data.layouts]
  const homeBlocks = layouts.monocentric.homes.reduce((sum, [, , w, h]) => sum + w * h, 0)
  const radius = Math.sqrt(homeBlocks / Math.PI) * data.km
  const completed = useBenchmark(settings, layouts)
  const run = completed?.result
  const jobs = rule === 'surplus' ? 1.2 * workers : workers
  const planeMean = Number((2 * tau).toFixed(1))
  const scale = run && forms.some(k => Math.max(run.closed[k].minutes, run.repeated[k].minutes) > 75) ? 90 : 75
  const setTau = (tau: number) => setSettings({ ...settings, tau })

  return <main className="forms">
    <section className="panel">
      <div className="row"><h2>City forms</h2>
        <div className="form-tau">
          <label htmlFor="form-tau">Direct travel · τ</label>
          <input type="range" id="form-tau" min={5} max={30} step={0.1} value={tau} aria-valuetext={tau+' min'}
            style={{backgroundSize: (tau-5)*4+'% 5px, 100% 5px'}} onChange={e => setTau(e.target.valueAsNumber)}/>
          <NumericSetting label="Attraction decay in minutes" min={5} max={30} value={tau} onChange={setTau}/> min
        </div>
      </div>
      <p>Each map starts with {count(workers)} workers. The first four have {count(homeBlocks)} residential blocks each.
        The uniform map is a control.</p>
      <div className="form-controls">
        <fieldset><legend>Blocks per side · {distance(side)}</legend>
          <div className="modes">{data.sizes.map(n =>
            <button key={n} aria-pressed={side === n} onClick={() => setSettings({ ...settings, side: n })}>{n}</button>)}</div>
        </fieldset>
        <fieldset><legend>Travel speed <NumericSetting label="Travel speed in km/h" min={25} max={50} value={speed}
          onChange={speed => setSettings({ ...settings, speed })}/> km/h</legend>
          <div className="modes">{data.speeds.map(v =>
            <button key={v} aria-pressed={speed === v} onClick={() => setSettings({ ...settings, speed: v })}>{v}</button>)}</div>
        </fieldset>
        <fieldset><legend>Jobs per initial worker</legend>
          <div className="modes">{(Object.keys(hiring) as Rule[]).map(k =>
            <button key={k} aria-pressed={rule === k} onClick={() => setSettings({ ...settings, rule: k })}>{hiring[k]}</button>)}</div>
        </fieldset>
        <fieldset className="form-settlement"><legend>Settlement</legend>
          <div className="modes">{(Object.keys(settlements) as Settlement[]).map(k =>
            <button key={k} aria-pressed={settlement === k} onClick={() => setSettings({ ...settings, settlement: k })}>{settlements[k]}</button>)}</div>
        </fieldset>
        <p className="form-explanation">{explanation[settlement]}</p>
      </div>
      <div className="form-key">
        <span><b>Closed</b> · No places beyond the square</span>
        <span><b>Repeated</b> · The same square continues in all directions</span>
        <span className="form-status" role="status">{!completed ? 'Computing benchmarks…'
          : !run ? 'Calculation failed. Change a setting or reset.'
          : 'Uniform plane ≈ '+planeMean+' min · Computed in '+completed.seconds.toFixed(2)+' s'}</span>
      </div>
      <div className="form-line form-head">
        <span>Layout</span><span>Boundary</span><span>Mean<span className="full-label"> one-way commute</span></span>
        <span>Over 45 min</span><span className="retained">Population kept</span><span className="filled">Jobs filled</span>
        <span>Jobs in 30 min</span><span>None in 30 min</span>
      </div>
      <div aria-live="polite" aria-busy={run === undefined}>
        {forms.map(key => {
          const layout = layouts[key]
          return <div key={key} className="form-case">
            <div className="form-name">
              <svg viewBox={'0 0 '+side+' '+side} aria-hidden="true">
                {layout.homes.map(([x, y, w, h]) =>
                  <rect key={y} className={layout.jobs.length ? 'housing' : 'mixed'} x={x} y={y} width={w} height={h}/>)}
                {layout.jobs.map(([x, y, w, h]) =>
                  <rect key={x+'-'+y} className="job-site" x={x} y={y} width={w} height={h}/>)}
              </svg>
              <div><h3>{cases[key][0]}</h3><span>{cases[key][1]}</span>
                <span>{key === 'linear' ? distance(side)+' × '+distance(homeBlocks / side)
                  : key === 'uniform' ? distance(side)+' per side' : radius.toFixed(1)+' km radius'}</span>
              </div>
            </div>
            {(Object.keys(boundaries) as (keyof typeof boundaries)[]).map(b => {
              const stats = run?.[b][key]
              return <div key={b} className={'form-line '+b}>
                <span>{boundaries[b]}</span>
                <span className="form-time">
                  <span className="form-track" aria-hidden="true">
                    <i style={{width: (stats?.minutes ?? 0) / scale * 100+'%'}}/>
                    <b style={{left: 30 / scale * 100+'%'}}/>
                  </span>
                  <strong>{stats ? stats.minutes.toFixed(2)+' min' : '—'}</strong>
                </span>
                <span>{stats ? percent(stats.over45) : '—'}</span>
                <span className="retained" title={stats && count(stats.population * workers)+' workers remain'}>
                  <span className="mobile-label">Population kept </span>{stats ? percent(stats.population) : '—'}
                </span>
                <span className="filled">
                  <span className="mobile-label">Jobs filled </span>{!stats || rule === 'uncapped' ? '—' : percent(stats.population * workers / jobs)}
                </span>
                <span>{stats ? count(stats.access * jobs) : '—'}</span>
                <span>{stats ? percent(stats.noAccess) : '—'}</span>
              </div>
            })}
          </div>
        })}
      </div>
      <p><span className="scale-hint">Bars show 0–{scale} minutes. The line marks 30. </span>
        Each extra {tau} minutes of travel reduces attraction to 37% of its previous value.{' '}
        {settlement !== 'fixed' && 'After one settlement pass, the remaining workers are matched again to the original jobs. '}
        {rule === 'uncapped' ? 'The 100,000 positions allow unlimited hires, so there is no fill rate.' : 'Each square offers '+count(jobs)+' jobs.'}
        {' '}The last two columns show the average jobs within 30 minutes per resident and the share of residents with none in reach.</p>
    </section>
    <Downtown settings={settings} layout={layouts.monocentric} radius={radius} stats={run?.closed.monocentric} setTau={setTau}/>
    <section className="panel continuous">
      <h2>Can a fully developed city miss {planeMean} minutes?</h2>
      <p>At 35 km/h, repeat a grid of districts where every block has homes and jobs. Alternate high and low densities at a ratio of 9 to 1.
        With one job per worker, the mean is <strong>{run ? run.continuous.aligned.toFixed(2)+' min' : '—'}</strong> when the jobs and homes concentrate in the same districts.
        Shift jobs one district over and it becomes <strong>{run ? run.continuous.shifted.toFixed(2)+' min' : '—'}</strong>.</p>
      <span className="caption">Separate control · 24.6 km districts · Fixed population · τ = {tau} min</span>
    </section>
  </main>
}
