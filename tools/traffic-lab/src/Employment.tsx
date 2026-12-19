import { useEffect, useMemo, useState } from 'react'
import AllocationWorker from './allocation.worker.ts?worker&inline'
import { ATTRACTION_MINUTES, employeeOrigins, employmentCells, WORKFORCE } from './allocation'
import type { Allocation, Employer } from './allocation'
import type { Centres, Geometry } from './model'
import { SPEED_KMH } from './model'

// Keep the last solution when looking at reachability. Only employer locations
// and movement geometry affect the allocation, so hover and selection are cheap.
export function useEmployment(centres: Centres, geometry: Geometry, times: Float64Array, active: boolean) {
  const key = useMemo(() => active ? JSON.stringify({ jobs: employmentCells(centres), geometry }) : '',
    [centres, geometry, active])
  const [last, setLast] = useState<{ key: string, allocation: Allocation | null }>()
  useEffect(() => {
    if (!key || key === last?.key) return
    const worker = new AllocationWorker()
    worker.onmessage = ({ data }: MessageEvent<Allocation>) => setLast({ key, allocation: data })
    worker.onerror = () => setLast({ key, allocation: null })
    worker.postMessage(JSON.parse(key))
    return () => worker.terminate()
  }, [key, last])
  const allocation = last?.key === key ? last.allocation : undefined
  const employer = useMemo(() => allocation && employeeOrigins(allocation.market, times), [allocation, times])
  return { allocation, employer }
}

const percent = (fraction: number) => (fraction * 100).toFixed(1) + '%'
const labels = ['0–10', '10–20', '20–30', '30–40', '40–50', '50–60', '60+']

export function Commutes({ employer, allocation }: {
  employer?: Employer | null, allocation?: Allocation | null
}) {
  if (!employer || !allocation) return <p className="pending" role="status">
    {allocation === null ? 'Unable to balance employment. Try changing the map.' : 'Allocating workers…'}
  </p>
  const { stats } = employer
  const { city } = allocation
  // Use the same scale for both series. Leave room for unusually concentrated
  // trips on edited maps without clipping any bars.
  const scale = Math.max(0.30, ...stats.bins, ...city.bins)
  return <div className="commutes">
    <h3>Average one-way commute</h3>
    <div className="means" aria-live="polite">
      <div>This centre<strong>{stats.mean.toFixed(1)} <small>min</small></strong></div>
      <div>Citywide<strong>{city.mean.toFixed(1)} <small>min</small></strong></div>
    </div>
    <table aria-label="Share of one-way commutes by duration">
      <thead><tr><th>Minutes</th><th><i className="bar-key"/>This centre</th><th><i className="tick-key"/>Citywide</th></tr></thead>
      <tbody>{labels.map((label, i) => <tr key={label}>
        <th scope="row">{label}</th>
        <td><div className="bin"><div className="track" aria-hidden="true">
          <div style={{ width: percent(stats.bins[i] / scale) }}/>
          <i title="Citywide share" style={{ left: percent(city.bins[i] / scale) }}/>
        </div>{percent(stats.bins[i])}</div></td>
        <td>{percent(city.bins[i])}</td>
      </tr>)}</tbody>
      <tfoot><tr><th scope="row">Over 45</th><td>{percent(stats.over45)}</td><td>{percent(city.over45)}</td></tr></tfoot>
    </table>
  </div>
}

export function JobBalance({ employer, allocation }: { employer: Employer, allocation: Allocation }) {
  return <section className="panel job-balance">
    <div className="row"><h2>Employment</h2><span className="caption">1 job unit per centre</span></div>
    <dl>
      <div><dt>This centre filled</dt><dd>{percent(employer.filled)}</dd></div>
      <div><dt>Citywide workers matched</dt><dd>{allocation.employed} / {WORKFORCE}</dd></div>
      <div><dt>Unmatched workers</dt><dd>{allocation.unmatched}</dd></div>
      <div><dt>Vacant jobs</dt><dd>{allocation.vacancies}</dd></div>
    </dl>
    <p>Uniform population · {SPEED_KMH} km/h · τ = {ATTRACTION_MINUTES} min · No cutoff</p>
  </section>
}
