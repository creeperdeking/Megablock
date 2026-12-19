import { useMemo } from 'react'
import { ATTRACTION_MINUTES } from './allocation'
import { cityComparison, MAX_GAP } from './citySize'
import { Movement, Slider } from './Controls'
import { BLOCK_METRES, EMPLOYMENT_SPACING, SIDE, SPEED_KMH } from './model'
import type { Geometry } from './model'

export const sizeDefaults = { side: SIDE, speed: SPEED_KMH, gap: 0 }
const kilometres = (blocks: number) => (blocks * BLOCK_METRES / 1000).toFixed(1) + ' km'
const share = (v: number) => v > 0 && v < .0005 ? '<0.1%' : (100 * v).toFixed(1) + '%'
const bar = (minutes: number) => ({ width: minutes / 90 * 100 + '%' })

export default function CitySize({ geometry, setGeometry, settings, setSettings }: {
  geometry: Geometry, setGeometry: (geometry: Geometry) => void,
  settings: typeof sizeDefaults, setSettings: (s: typeof sizeDefaults) => void
}) {
  const { side, speed, gap } = settings
  const compare = useMemo(() => cityComparison(geometry, speed), [geometry, speed])
  const rows = useMemo(() => compare(gap), [compare, gap])
  const focus = rows.find(row => row.side === side)!
  return <main className="size-test">
    <section className="panel comparison">
      <div className="row"><h2>Mean one-way commute</h2><span className="tag">τ = {ATTRACTION_MINUTES} min</span></div>
      <p>Each square has the same number of residents per block and one employer every {EMPLOYMENT_SPACING} blocks.
        Compare local jobs alone with access to the surrounding region.</p>
      <div className="comparison-key">
        <span className="local">Local jobs only</span><span className="regional">Local + regional jobs</span>
      </div>
      <div className="comparison-row comparison-head">
        <span>City side</span>
        <span className="ruler" aria-hidden="true"><span>0</span><span>30</span><span>60</span><span>90 min</span></span>
        <span>Local<br/>min</span><span>With region<br/>min</span><span>Work<br/>outside</span>
      </div>
      <div role="group" aria-label="Select a city to inspect">
        {rows.map(r => <button key={r.side} className="comparison-row" aria-pressed={side === r.side}
          onClick={() => setSettings({ ...settings, side: r.side })}
          aria-label={r.side+' blocks per side, '+r.local.toFixed(2)+' minutes locally, '+r.regional.toFixed(2)
            +' minutes with the region, '+share(r.outside)+' work outside'}>
          <span>{r.side} blocks<small>{kilometres(r.side)}</small></span>
          <span className="bars" aria-hidden="true">
            <i className="local" style={bar(r.local)}/><i className="regional" style={bar(r.regional)}/>
          </span>
          <span className="local">{r.local.toFixed(2)}</span>
          <span className="regional">{r.regional.toFixed(2)}</span>
          <span>{share(r.outside)}</span>
        </button>)}
      </div>
      <p>Select a row to compare access. The last column counts residents who would work outside the square when the region is available.</p>
    </section>
    <aside>
      <section className="panel">
        <h2>Travel across the boundary</h2>
        <Movement {...{geometry, setGeometry}}/>
        <Slider name="size-speed" label="Travel speed" value={speed} min={10} max={50} step={5}
          unit=" km/h" onChange={speed => setSettings({ ...settings, speed })}/>
        <Slider name="gap" label="Gap to regional jobs" value={gap} min={0} max={MAX_GAP} step={EMPLOYMENT_SPACING}
          unit=" blocks" onChange={gap => setSettings({ ...settings, gap })}/>
        <p>{gap ? 'A '+kilometres(gap)+' belt around the city has no jobs. Beyond it, the same grid of employers resumes.'
          : 'At zero gap, the same grid of employers continues across the boundary. Increase the gap to separate the city from other jobs.'}</p>
      </section>
      <section className="panel" aria-live="polite">
        <div className="row"><h2>{side} × {side} blocks</h2><span className="caption">{focus.employers.toLocaleString('en-US')} local {focus.employers === 1 ? 'centre' : 'centres'}</span></div>
        <p>With regional jobs, {share(focus.outside)} of residents commute outside the city.</p>
        <dl>
          <div><dt>Trips within the city</dt><dd>{focus.withinMean.toFixed(2)} min</dd></div>
          <div><dt>Trips beyond the city</dt><dd>{focus.outsideMean === null ? '—' : focus.outsideMean.toFixed(2)+' min'}</dd></div>
          <div><dt>All residents</dt><dd>{focus.regional.toFixed(2)} min</dd></div>
          <div><dt>Access with region</dt><dd>{(focus.regionalAccess / focus.localAccess).toFixed(2)}× local</dd></div>
        </dl>
        <p>Access sums employer weights per home. Each extra {ATTRACTION_MINUTES} minutes reduces a job’s weight to 37% of its previous value.</p>
      </section>
      <section className="panel">
        <h2>What this measures</h2>
        <p>This estimates trips before hiring limits or moves. Every resident chooses among jobs by travel time. A uniform, continuous plane gives a mean of {2 * ATTRACTION_MINUTES} minutes. The city has no time target.</p>
      </section>
    </aside>
  </main>
}
