import type { ReactNode } from 'react'
import { growthFrame, growthRuns } from './growth'
import { PopulationComparison } from './PopulationComparison'
import type { CompareCityId, ExplorerData, GrowthData, GrowthSeriesPoint, GrowthPolicyId, MainTab, MapLayer, MultiModeData, MultiModeScenarioId, NycCompareData } from './types'

function ValBox({ model, real, isPct, skip, children }: { model: number; real: number; isPct?: boolean; skip?: boolean; children: ReactNode }) {
  if (skip || !Number.isFinite(model) || !Number.isFinite(real) || real <= 0) return <>{children}</>
  if (isPct && model < 1 && real < 1) return <>{children}</>
  const rel = Math.abs(model - real) / real
  if (rel <= 0.25) return <>{children}</>
  const pct = Math.round(((model - real) / real) * 100)
  const cls = rel > 0.50 ? 'err-box err-box-red' : 'err-box err-box-orange'
  const tier = rel > 0.50 ? '>50%' : '>25%'
  return (
    <span className={cls} title={`Model vs Real: ${pct >= 0 ? '+' : ''}${pct}% (${tier})`}>
      {children}
    </span>
  )
}

function ProvBadge({ kind, tip }: { kind: 'est' | 'od'; tip: string }) {
  return (
    <span className={`prov-badge ${kind === 'od' ? 'prov-od' : 'prov-est'}`} title={tip}>
      {kind === 'od' ? '~OD' : 'est.'}
    </span>
  )
}

interface Props {
  tab: MainTab
  data: ExplorerData
  multiMode: MultiModeData | null
  mmScenario: MultiModeScenarioId
  onChangeMmScenario: (s: MultiModeScenarioId) => void
  growth: GrowthData | null
  growthPolicy: GrowthPolicyId
  growthSnapIdx: number
  isPlaying: boolean
  onChangeGrowthPolicy: (p: GrowthPolicyId) => void
  onChangeGrowthSnap: (idx: number) => void
  onTogglePlay: () => void
  nyc: NycCompareData | null
  dfw: NycCompareData | null
  london: NycCompareData | null
  compareCity: CompareCityId
  nycUseTimetable: boolean
  onChangeCompareCity: (c: CompareCityId) => void
  onToggleNycTimetable: () => void
  onJumpLayer: (layer: MapLayer) => void
}

const trajectories: [keyof GrowthSeriesPoint, string, string][] = [
  ['commMin', 'Mean commute', 'min'],
  ['commKm', 'Commute distance', 'km'],
  ['popM', 'Metro population', 'millions'],
  ['carOwn', 'Car ownership', '%'],
  ['oxnardHomes', 'Oxnard Homes', 'homes'],
  ['palmdaleHomes', 'Palmdale Homes', 'homes'],
]

function GrowthChart({ metric, runs, activeYear }: {
  metric: typeof trajectories[number]
  runs: ReturnType<typeof growthRuns>
  activeYear: number
}) {
  const [field, title, unit] = metric
  const lines = runs.map(({ id, color, label, run }) => ({
    id, color, label, points: run.series.flatMap(p => {
      const v = p[field]
      return v == null ? [] : [{ year: p.year, v }]
    }),
  })).filter(line => line.points.length)
  if (!lines.length) return null
  const max = Math.max(1, ...lines.flatMap(line => line.points.map(p => p.v)))
  const step = 10 ** Math.floor(Math.log10(max) - 0.3)
  const yMax = unit === '%' ? 100 : Math.ceil(max / step) * step
  const W = 260, H = 96, padL = 36, padR = 12, padT = 10, padB = 18
  const xOf = (yr: number) => padL + ((yr - 1860) / 160) * (W - padL - padR)
  const yOf = (v: number) => H - padB - (Math.min(yMax, Math.max(0, v)) / Math.max(1e-6, yMax)) * (H - padT - padB)
  const toPath = (pts: { year: number; v: number }[]) =>
    pts.map((p, i) => `${i === 0 ? 'M' : 'L'}${xOf(p.year).toFixed(1)},${yOf(p.v).toFixed(1)}`).join(' ')
  const ax = xOf(activeYear)

  return (
    <div style={{ background: '#faf9f5', border: '1px solid #e5e2d8', borderRadius: 6, padding: '6px 8px' }}>
      <div style={{ fontSize: 11, fontWeight: 700, marginBottom: 2, display: 'flex', justifyContent: 'space-between' }}>
        <span>{title}</span>
        <span className="muted" style={{ fontWeight: 400 }}>{unit}</span>
      </div>
      <svg viewBox={`0 0 ${W} ${H}`} style={{ width: '100%', height: 96, display: 'block' }}>
        {[0, 0.5, 1].map((f) => {
          const y = yOf(yMax * f)
          return (
            <g key={f}>
              <line x1={padL} y1={y} x2={W - padR} y2={y} stroke="#e5e2d8" strokeWidth="0.7" />
              <text x={padL - 3} y={y + 3} fontSize="8" fill="#6b7280" textAnchor="end">
                {(yMax * f).toLocaleString('en-US', { maximumFractionDigits: 1 })}
              </text>
            </g>
          )
        })}
        {[1860, 1900, 1940, 1980, 2020].map((yr) => (
          <text key={yr} x={xOf(yr)} y={H - 4} fontSize="8" fill="#6b7280" textAnchor="middle">{yr}</text>
        ))}
        <line x1={ax} y1={padT} x2={ax} y2={H - padB} stroke="#111827" strokeWidth="1" strokeDasharray="2 2" opacity="0.55" />
        {lines.map(({ id, label, color, points }) => (
          <path key={id} d={toPath(points)} fill="none" stroke={color} strokeWidth="1.9"
            strokeDasharray={id === 'control' ? '4 3' : undefined}>
            <title>{label}</title>
          </path>
        ))}
      </svg>
    </div>
  )
}

export function ModelCards({
  tab, data, multiMode, mmScenario, onChangeMmScenario,
  growth, growthPolicy, growthSnapIdx, isPlaying,
  onChangeGrowthPolicy, onChangeGrowthSnap, onTogglePlay,
  nyc, dfw, london, compareCity, nycUseTimetable, onChangeCompareCity, onToggleNycTimetable,
  onJumpLayer,
}: Props) {
  const { meta, scenarios, corridors } = data
  const version = tab === 'growth' ? growth?.engineVersion
    : tab === 'multimode' ? multiMode?.engineVersion
    : tab === 'compare' && compareCity !== 'la' ? ({ dfw, london, nyc })[compareCity]?.meta.engineVersion
    : meta.engineVersion
  const engine = version ? <b className="badge">Engine {version}</b> : null

  if (tab === 'overview') {
    return (
      <div className="card-stack">
        <section className="card">
          <h2>How the Current Simulation Fits Together {engine}</h2>
          <p className="lead">
            The <strong>2019 Los Angeles benchmark</strong> covers {meta.blocks.toLocaleString()} blocks,
            {' '}{(meta.totalResidents / 1e6).toFixed(1)}M residents and {(meta.totalJobs / 1e6).toFixed(2)}M primary jobs.
            Compare this fixed city with growth from 1860 in Card 5 and with three other metros in Card 6.
          </p>

          <div className="flow-diagram">
            <div className="flow-box">
              <div className="flow-num">1</div>
              <h4>Transport Network</h4>
              <p>Porous surface grid + explicit highways + BPR congestion</p>
              <span className="flow-io">Outputs: {meta.zones}×{meta.zones} travel times &amp; link v/c</span>
            </div>
            <div className="flow-arrow">⇄</div>
            <div className="flow-box">
              <div className="flow-num">2</div>
              <h4>Housing &amp; Job Market</h4>
              <p>Workers choose (home, job) trading off rent, wages &amp; commute</p>
              <span className="flow-io">Outputs: Rents, wages, crowding, OD flows</span>
            </div>
            <div className="flow-arrow">→</div>
            <div className="flow-box">
              <div className="flow-num">3</div>
              <h4>Developer Decision</h4>
              <p>Residual Land Value vs. existing value + demolition + zoning</p>
              <span className="flow-io">Outputs: Build / Redevelop / Wait + reason</span>
            </div>
          </div>
          <p className="note">
            Transport and housing feed back into one another. Card 3 evaluates a single development decision.
            Card 5 shows how construction, employment and migration change over time.
          </p>
        </section>

        <section className="card">
          <h3>Model scope</h3>
          <div className="scope-grid">
            <div className="scope-col scope-yes">
              <h4>Simulates Today</h4>
              <ul>
                <li>Highways, arterials and local streets carry traffic between {meta.zones} zones. Closing the I-405 changes routes and commute times.</li>
                <li>Shopping trips add local traffic and contribute to neighborhood access.</li>
                <li>Households weigh jobs, rent, wages and travel time. Wind-driven nuisance, hills and the coast affect desirability.</li>
                {multiMode && <li>Card 4 compares {multiMode.modeTaus.length} travel modes and models car ownership.
                  {multiMode.pumaValidation && <> Car ownership has r = {multiMode.pumaValidation.pearsonR} across {multiMode.pumaValidation.count} LA PUMAs.</>}
                </li>}
                <li>Adding 500,000 homes changes metro rent from ${scenarios.baseline.metroRent} per room to ${scenarios.core500k.metroRent} in the core scenario or ${scenarios.fringe500k.metroRent} in the fringe scenario.</li>
                {growth && <li>Card 5 compares {growthRuns(growth).length} growth scenarios using two-year turns.</li>}
              </ul>
            </div>
            <div className="scope-col scope-no">
              <h4>Limits of these comparisons</h4>
              <ul>
                <li>Zone averages hide differences between households and sites within the same zone.</li>
                <li>The 2019 benchmark keeps the building stock fixed during the solve.</li>
                <li>Pollution and noise are combined in one modeled nuisance score. The percentage is not a measured pollutant concentration.</li>
                <li>The growth scenarios change several policies together. Their differences reflect the combined changes.</li>
              </ul>
            </div>
          </div>
        </section>

        <section className="card">
          <h3>Real LA 2019 Validation Scorecard</h3>
          <div className="kpi-row">
            <div className="kpi">
              <div className="kpi-val">{meta.validation.zoneCpcPct}%</div>
              <div className="kpi-lbl">{meta.zones}×{meta.zones} Zone OD Match</div>
              <div className="kpi-sub">vs Real LODES 2019 (R² = {meta.validation.zoneR2})</div>
            </div>
            <div className="kpi">
              <div className="kpi-val">{meta.validation.basinCpcPct}%</div>
              <div className="kpi-lbl">Basin Commute Match</div>
              <div className="kpi-sub">SFV, Westside, DTLA, OC, IE…</div>
            </div>
            <div className="kpi">
              <div className="kpi-val">{scenarios.baseline.meanCommuteMin}m</div>
              <div className="kpi-lbl">Mean One-Way Commute</div>
              <div className="kpi-sub">Real LA ACS 2019: {meta.acsTruth.meanMin}m (med {meta.acsTruth.medianMin}m)</div>
            </div>
            <div className="kpi">
              <div className="kpi-val">r = {meta.validation.pumaHomeValR}</div>
              <div className="kpi-lbl">PUMA Home Value</div>
              <div className="kpi-sub">Rent/room log-r = {meta.validation.pumaRentLogR}</div>
            </div>
          </div>
        </section>
      </div>
    )
  }

  if (tab === 'transport') {
    const p = meta.paramsNet
    return (
      <div className="card-stack">
        <section className="card">
          <h2>Card 1 · Transport Network &amp; Congestion {engine}</h2>
          <p className="lead">
            The LA road network forms
            <strong>one unified directed graph</strong> ({meta.nodes.toLocaleString()} nodes, {meta.edges.toLocaleString()} edges)
            evaluated between <strong>{meta.zones} adaptive quadtree zones</strong>.
          </p>

          <h4>How a Trip Moves</h4>
          <ol className="steps-list">
            <li>Dense districts use smaller zones. Sparse outer valleys group into larger zones.</li>
            <li>Local streets use {p.SurfaceSpeedKmh} km/h. Major arterials carry {p.ArterialLaneCapacity ?? '—'} vehicles per hour per lane.
              Freeways use {p.HighwaySpeedKmh} km/h with a ramp penalty of {p.RampPenaltySeconds ?? '—'} seconds.</li>
            <li>The congestion model uses BPR coefficients of {p.HighwayBprAlpha ?? '—'} for freeways and {p.ArterialBprAlpha ?? '—'} for arterials.
              Peak speeds average {scenarios.baseline.hwSpeedKmh} and {scenarios.baseline.artSpeedKmh ?? '—'} km/h respectively.</li>
            <li>Work and local shopping trips generate traffic. Freeways carry {scenarios.baseline.fwyVmtSharePct}% of vehicle distance
              and arterials carry {scenarios.baseline.artVmtSharePct ?? '—'}%. Daily travel averages {scenarios.baseline.dailyTravelMin ?? '—'} minutes.</li>
          </ol>

          <div className="try-strip">
            <span>Try on the map →</span>
            <button onClick={() => onJumpLayer('traffic_vc')}>Freeway v/c</button>
            <button onClick={() => onJumpLayer('i405_diff')}>I-405 Closure Diversion</button>
            <button onClick={() => onJumpLayer('shop_time')}>Local Shopping Time</button>
            <button onClick={() => onJumpLayer('shop_footfall')}>Commercial Footfall</button>
            <button onClick={() => onJumpLayer('commute_origins')}>Click Zone: Worker Origins</button>
          </div>
        </section>

        <section className="card">
          <h3>Named LA Freeway Corridors (Baseline vs. I-405 Closure)</h3>
          <p className="muted">
            Note: In static BPR, <code>v/c &gt; 1</code> represents peak-period demand pressure (queuing + peak spreading), not instantaneous bumper-to-bumper throughput.
          </p>
          <table className="mini-table">
            <thead>
              <tr>
                <th>Corridor</th>
                <th>Lanes</th>
                <th>Peak Flow</th>
                <th>v/c</th>
                <th>Speed</th>
                <th>I-405 Closed</th>
              </tr>
            </thead>
            <tbody>
              {corridors.map((c) => {
                const diff = c.closedPeak - c.basePeak
                return (
                  <tr key={c.name}>
                    <td>{c.name}</td>
                    <td>{c.lanes}</td>
                    <td>{c.basePeak.toLocaleString()}</td>
                    <td className={c.baseVc > 1.3 ? 'neg' : ''}>{c.baseVc.toFixed(2)}</td>
                    <td>{c.baseSpd.toFixed(0)} km/h</td>
                    <td className={diff < -200 ? 'neg' : diff > 150 ? 'warn' : 'muted'}>
                      {diff === 0 ? '0' : `${diff > 0 ? '+' : ''}${diff.toLocaleString()}`}
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </section>

        <section className="card caveat">
          <h4>Known Limitations in Card 1</h4>
          <ul>
            <li>Commutes under 15 minutes account for {scenarios.baseline.under15Pct}% of modeled trips and {meta.acsTruth.under15Pct}% of observed LA trips.</li>
            <li>Local roads share one speed parameter. The graph aggregates neighborhood streets.</li>
            <li>Card 4 reports the split between driving, walking, cycling, bus and rail.</li>
          </ul>
        </section>
      </div>
    )
  }

  if (tab === 'housing') {
    const h = meta.paramsHousing
    const { baseline, core500k, fringe500k } = scenarios
    return (
      <div className="card-stack">
        <section className="card">
          <h2>Card 2 · Housing Rents, Wages &amp; Crowding {engine}</h2>
          <p className="lead">
            Every worker picks a <code>(home zone i, workplace zone j)</code> pair by trading off{' '}
            <strong>job wage</strong>, <strong>housing rent</strong>, <strong>local amenity</strong>, and <strong>congested commute time</strong>.
            Rents and wages adjust until every neighborhood's housing and labor market clears (~{meta.validation.housingSolveMs} ms).
          </p>

          <h4>Plain-English Mechanism</h4>
          <ol className="steps-list">
            <li><strong>Household utility:</strong> Households spend ~<code>{Math.round(h.HousingShareAlpha * 100)}%</code> of income on housing and dislike commuting with exponential scale <code>τ = {h.TauMinutes} min</code>.</li>
            <li><strong>Rent clears housing scarcity:</strong> Zones with high job access and limited homes see excess demand. Instead of deleting overflow workers, <strong>rent rises</strong> until demand matches local supply.</li>
            <li><strong>Crowding &amp; vacancies (not rigid 1-to-1):</strong> Higher rent increases workers per home gently (elasticity <code>{h.CrowdingElasticity}</code>). If rent falls near the <code>${h.RentFloor}/rm</code> operating floor, vacancies rise (urban decline).</li>
            <li><strong>Wages clear job scarcity:</strong> Job-rich districts with little nearby housing must offer higher relative wages to pull commuters from cheaper outer basins.</li>
            <li>Hills and the coast can raise desirability. The 4A wind plume carries nuisance downwind and reduces the local multiplier.</li>
          </ol>

          <div className="try-strip">
            <span>Try on the map →</span>
            <button onClick={() => onJumpLayer('rent_pred')}>Model Rent/Room</button>
            <button onClick={() => onJumpLayer('nuisance')}>Map: Pollution &amp; Noise</button>
            <button onClick={() => onJumpLayer('desirability')}>Map: Desirability</button>
            <button onClick={() => onJumpLayer('rent_real')}>Real ACS 2019 Rent</button>
            <button onClick={() => onJumpLayer('rent_residual')}>Residuals (What's Missing!)</button>
            <button onClick={() => onJumpLayer('cf_core_diff')}>+500k Core Diff</button>
            <button onClick={() => onJumpLayer('cf_fringe_diff')}>+500k Fringe Diff</button>
          </div>
        </section>

        <section className="card">
          <h3>Counterfactual: +500,000 Homes in Core vs. Fringe</h3>
          <p className="muted">Both runs re-solve congested LA traffic AND housing rents together.</p>
          <table className="mini-table">
            <thead>
              <tr>
                <th>Scenario</th>
                <th>Metro Rent</th>
                <th>Core Rent</th>
                <th>IE Rent</th>
                <th>Crowd</th>
                <th>Fwy VMT</th>
                <th>Welfare</th>
              </tr>
            </thead>
            <tbody>
              <tr>
                <td>Baseline LA 2019</td>
                <td>${baseline.metroRent}</td>
                <td>${baseline.coreRent}</td>
                <td>${baseline.ieRent}</td>
                <td>{baseline.crowding}</td>
                <td>{baseline.fwyVmtM}M</td>
                <td>{baseline.welfare}</td>
              </tr>
              <tr className="row-hi">
                <td>+500k Core (DTLA/West)</td>
                <td className="pos">${core500k.metroRent}</td>
                <td className="pos">${core500k.coreRent}</td>
                <td className="pos">${core500k.ieRent}</td>
                <td className="pos">{core500k.crowding}</td>
                <td className="pos">{core500k.fwyVmtM}M</td>
                <td className="pos">{core500k.welfare}</td>
              </tr>
              <tr>
                <td>+500k Fringe (IE)</td>
                <td>${fringe500k.metroRent}</td>
                <td>${fringe500k.coreRent}</td>
                <td>${fringe500k.ieRent}</td>
                <td>{fringe500k.crowding}</td>
                <td className="neg">{fringe500k.fwyVmtM}M</td>
                <td>{fringe500k.welfare}</td>
              </tr>
            </tbody>
          </table>
        </section>

        <section className="card caveat">
          <h4>Reading the rent residuals</h4>
          <ul>
            <li>LA home values have r = {meta.validation.pumaHomeValR} and log rent per room has r = {meta.validation.pumaRentLogR} across PUMAs.</li>
            <li>Red marks modeled rent above the ACS benchmark. Blue marks rent below it. Compare these gaps with nuisance and desirability to see where local conditions may matter.</li>
          </ul>
        </section>
      </div>
    )
  }

  if (tab === 'multimode') {
    if (!multiMode) {
      return (
        <div className="card-stack">
          <section className="card">
            <h2>Card 4 · Multi-Mode, Rail &amp; Car Ownership {engine}</h2>
            <p className="lead">Loading multi-mode &amp; rail dataset (<code>la-multimode.json</code>)…</p>
          </section>
        </div>
      )
    }

    const sc = multiMode.scenarios[mmScenario]
    const allScenarios: MultiModeScenarioId[] = ['la2019', 'highTransit', 'era1925', 'era1860']
    const acsByMode = Object.fromEntries(multiMode.acsModes.map((m) => [m.mode, m]))
    const pv = multiMode.pumaValidation

    return (
      <div className="card-stack">
        <section className="card">
          <h2>Card 4 · Multi-Mode, Rail &amp; Car Ownership {engine}</h2>
          <p className="lead">
            Workers choose among <strong>{sc.modes.length} travel modes</strong> with different travel time tolerances.
            Transit access, the cost of car ownership and parking pressure influence whether households own a car.
          </p>

          <div className="btn-row" style={{ marginBottom: 10 }}>
            {allScenarios.map((sid) => {
              const item = multiMode.scenarios[sid]
              return (
                <button
                  key={sid}
                  className={mmScenario === sid ? 'active' : ''}
                  style={mmScenario === sid ? { background: '#1c1f24', color: '#fff', borderColor: '#1c1f24' } : undefined}
                  onClick={() => onChangeMmScenario(sid)}
                >
                  {item.shortName}
                </button>
              )
            })}
          </div>
          <p className="note">
            <strong>Active Scenario — {sc.name}:</strong> {sc.eraNote}.
          </p>

          <div className="kpi-row">
            <div className="kpi">
              <div className="kpi-val">{sc.carOwnPct}%</div>
              <div className="kpi-lbl">Car Ownership</div>
              <div className="kpi-sub">Zones: {sc.carOwnMinPct}%–{sc.carOwnMaxPct}%</div>
            </div>
            <div className="kpi">
              <div className="kpi-val">{sc.meanMin}m</div>
              <div className="kpi-lbl">Mean Commute</div>
              <div className="kpi-sub">{sc.meanKm} km one-way</div>
            </div>
            <div className="kpi">
              <div className="kpi-val">{sc.hwVmtM}M</div>
              <div className="kpi-lbl">Freeway VMT</div>
              <div className="kpi-sub">{sc.hasHighways ? `${sc.hwSpeedKmh} km/h peak` : 'No freeways'}</div>
            </div>
            <div className="kpi">
              <div className="kpi-val">
                {sc.stationRent - sc.nonStationRent >= 0 ? '+' : ''}${(sc.stationRent - sc.nonStationRent).toFixed(1)}
              </div>
              <div className="kpi-lbl">Rail Station Premium</div>
              <div className="kpi-sub">${sc.stationRent} vs ${sc.nonStationRent}/rm</div>
            </div>
          </div>

          <div className="btn-row">
            <button onClick={() => onJumpLayer('mm_car_own')}>Map: Car Ownership</button>
            <button onClick={() => onJumpLayer('mm_car_real')}>Map: Real ACS Car Own</button>
            <button onClick={() => onJumpLayer('mm_car_resid')}>Map: Car Own Residual</button>
            <button onClick={() => onJumpLayer('mm_transit')}>Map: Transit Share</button>
            <button onClick={() => onJumpLayer('mm_rail')}>Map: Rail &amp; Stations</button>
            <button onClick={() => onJumpLayer('mm_walkbike')}>Map: Walk + Bike</button>
          </div>
        </section>

        <section className="card">
          <h3>Active Mode Split — {sc.shortName}</h3>
          {(() => {
            const totalPkm = Math.max(1, sc.modes.reduce((s, m) => s + m.commuters * m.meanKm, 0))
            return (
              <>
                <table className="data-table">
                  <thead>
                    <tr>
                      <th>Mode</th>
                      <th>Trip %</th>
                      <th>Pass-km %</th>
                      {mmScenario === 'la2019' && <th>Real Trip %</th>}
                      <th>Mean / Med</th>
                      {mmScenario === 'la2019' && <th>Real Time</th>}
                      <th>Dist</th>
                    </tr>
                  </thead>
                  <tbody>
                    {sc.modes.map((m) => {
                      const acs = acsByMode[m.mode]
                      const pkmPct = (100 * m.commuters * m.meanKm) / totalPkm
                      return (
                        <tr key={m.mode}>
                          <td><strong>{m.mode}</strong></td>
                          <td>{m.sharePct.toFixed(2)}%</td>
                          <td><strong>{pkmPct.toFixed(2)}%</strong></td>
                          {mmScenario === 'la2019' && <td className="muted">{acs ? `${acs.sharePct.toFixed(2)}%` : '—'}</td>}
                          <td>{m.meanMin}m / {m.medMin}m</td>
                          {mmScenario === 'la2019' && <td className="muted">{acs ? `${acs.meanMin}m / ${acs.medMin}m` : '—'}</td>}
                          <td>{m.meanKm} km</td>
                        </tr>
                      )
                    })}
                  </tbody>
                </table>
                <p className="note">
                  Total one-way commute volume: <strong>{(totalPkm / 1e6).toFixed(1)}M passenger-km</strong>.
                  Passenger-kilometres weight each mode by trip distance.
                </p>
              </>
            )
          })()}
        </section>

        <section className="card">
          <h3>All 4 Scenarios Side by Side</h3>
          <table className="data-table">
            <thead>
              <tr>
                <th>Scenario</th>
                <th>Car Own (Min–Max)</th>
                <th>Car (pkm%)</th>
                <th>Transit (pkm%)</th>
                <th>Walk+Bike</th>
                <th>Commute</th>
                <th>Hw VMT</th>
              </tr>
            </thead>
            <tbody>
              {allScenarios.map((sid) => {
                const item = multiMode.scenarios[sid]
                const totPkm = Math.max(1, item.modes.reduce((s, m) => s + m.commuters * m.meanKm, 0))
                const carRow = item.modes.find((m) => m.mode === 'Car')
                const carM = carRow?.sharePct ?? 0
                const carPkm = carRow ? (100 * carRow.commuters * carRow.meanKm) / totPkm : 0
                const trRows = item.modes.filter((m) => ['Bus', 'UrbanRail', 'CommuterRail'].includes(m.mode))
                const trM = trRows.reduce((a, b) => a + b.sharePct, 0)
                const trPkm = (100 * trRows.reduce((a, b) => a + b.commuters * b.meanKm, 0)) / totPkm
                const wbM = item.modes.filter((m) => ['Walk', 'Bike'].includes(m.mode)).reduce((a, b) => a + b.sharePct, 0)
                return (
                  <tr
                    key={sid}
                    onClick={() => onChangeMmScenario(sid)}
                    style={{ cursor: 'pointer', background: mmScenario === sid ? '#f0f4ff' : undefined }}
                  >
                    <td><strong>{item.shortName}</strong></td>
                    <td>{item.carOwnPct}% ({item.carOwnMinPct}–{item.carOwnMaxPct}%)</td>
                    <td>{carM.toFixed(1)}% <span className="muted">({carPkm.toFixed(0)}%)</span></td>
                    <td className="pos">{trM.toFixed(1)}% <span className="muted">({trPkm.toFixed(0)}%)</span></td>
                    <td>{wbM.toFixed(1)}%</td>
                    <td>{item.meanMin}m ({item.meanKm} km)</td>
                    <td>{item.hwVmtM}M</td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </section>

        <section className="card">
          <h3>How Car Ownership &amp; Mode Tolerances Work</h3>
          <ol className="steps-list">
            <li>
                Households compare the job access gained from a car with its cost in this era and the difficulty of parking near home.
            </li>
            <li>
                Car ownership affects which workplaces a household can reach. The selected scenario has {sc.carOwnPct}% car ownership.
            </li>
            <li>
                Walking and feeder buses connect workers to stations. Car owners can also drive to commuter rail.
            </li>
          </ol>

          {pv && (
            <p className="note">
              <strong>{pv.count}-PUMA LA 2019 Car-Ownership Validation ({multiMode.zones} zones):</strong> Predicted{' '}
              <strong>{pv.predPct}%</strong> vs Real ACS <strong>{pv.realPct}%</strong> · Pearson{' '}
              <strong>r = {pv.pearsonR}</strong> · Spearman <strong>ρ = {pv.spearmanRho}</strong> · MAE{' '}
              <strong>{pv.maePp} pp</strong>.
            </p>
          )}

          <h4>Mode-Specific Marchetti Tolerances (τ)</h4>
          <table className="data-table">
            <thead>
              <tr><th>Mode</th><th>τ (min)</th><th>Empirical Meaning</th></tr>
            </thead>
            <tbody>
              {multiMode.modeTaus.map((mt) => (
                <tr key={mt.mode}>
                  <td><strong>{mt.mode}</strong></td>
                  <td>{mt.tauMin}m</td>
                  <td className="muted">{mt.note}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </section>
      </div>
    )
  }

  if (tab === 'growth') {
    if (!growth) {
      return (
        <div className="card-stack">
          <section className="card">
            <h2>Card 5 · 1860 → 2020 Dynamic Growth Loop {engine}</h2>
            <p className="lead">Loading growth simulation dataset (<code>la-growth.json</code>)…</p>
          </section>
        </div>
      )
    }

    const { id, label, run, snap } = growthFrame(growth, growthPolicy, growthSnapIdx)
    if (!run || !snap) return <p>No growth snapshots available.</p>
    const runs = growthRuns(growth)
    const seed = run.series[0] ?? run.snapshots[0]
    const end = (series: GrowthSeriesPoint[]) => series.find(p => p.year === 2020)
    const historical = end(growth.historical.snapshots)
    const transit = end(growth.transitFirst.snapshots)
    const control = end(growth.control?.snapshots ?? [])
    const delta = (value: number, precision = 0) => value.toLocaleString('en-US', {
      signDisplay: 'exceptZero', maximumFractionDigits: precision,
    })
    const outcomes: [string, (s: GrowthSeriesPoint) => ReactNode][] = [
      ['Population', s => s.popM.toFixed(3) + 'M'],
      ['Homes / jobs', s => `${s.homesM}M / ${s.jobsM}M`],
      ['People / home', s => s.pPerH],
      ['Rooms / home', s => s.rmPerH],
      ['Oxnard Homes', s => s.oxnardHomes?.toLocaleString('en-US')],
      ['Oxnard Jobs', s => s.oxnardJobs?.toLocaleString('en-US')],
      ['Palmdale Homes', s => s.palmdaleHomes?.toLocaleString('en-US')],
      ['Palmdale Jobs', s => s.palmdaleJobs?.toLocaleString('en-US')],
      ['Metro / core rent per room', s => `$${s.rent} / $${s.coreRent}`],
      ['Mean commute', s => `${s.commMin} min · ${s.commKm} km`],
      ['Car ownership (mean / min)', s => `${s.carOwn}% / ${s.carOwnMin}%`],
      ['Car / transit / walk + bike', s => `${s.carSh}% / ${s.trSh}% / ${s.wbSh}%`],
      ['Freeway travel', s => `${s.hwVmt}M veh-km`],
      ['Agglomeration wage', s => `${s.agglomWage.toFixed(3)}×`],
    ]
    const correlations = [
      ['Homes', 'homesCorr2019'], ['Jobs', 'jobsCorr2019'],
      ['Office', 'officeCorr2019'], ['Industrial', 'indCorr2019'],
    ] as const
    const eraBanner = snap.year < 1876
      ? 'Isolated pueblo & shallow San Pedro landing (1868 harbor rail), before any transcontinental rail link.'
      : snap.year < 1898
        ? '1876 Southern Pacific & 1886 Santa Fe transcontinental rail portals connect LA to the national economy.'
        : snap.year < 1940
          ? '1898 Coast Line + San Pedro breakwater/Panama Canal port upgrade & staged boulevards' + (id === 'control' ? '.' : ' (Oxnard & Palmdale depots active).')
          : id === 'transitFirst'
            ? 'Radial Metro/RER and station upzoning guide development with zero urban freeways.'
            : id === 'control'
              ? 'Corridor-staged freeways & postwar airports without the Oxnard depot, Port Hueneme or Plant 42.'
              : 'Corridor-staged freeways (1940 Arroyo Seco → 1950s–60s boom → 1992 I-105), jet-age airports & deepwater ports.'

    return (
      <div className="card-stack">
        <section className="card">
          <h2>Card 5 · 1860 → 2020 Growth Time-Lapse {engine}</h2>
          <p className="lead">
            <strong>CityGrowthEngine</strong> starts with {(seed.popM * 1e6).toLocaleString('en-US')} residents
            in the {seed.year} pueblo and San Pedro harbor. Over {(2020 - seed.year) / 2} two-year turns to 2020,
            households and firms respond to changing access, rents and land supply.
          </p>
          {growth.engineVersion === '4C' && <p>
            In Engine 4C, wind carries pollution and noise downwind. Hillsides add amenity, while steep slopes
            raise building costs. <code>FarmlandMap</code> represents agricultural land. Freight shares commuter
            rail through <code>RailDepot</code> hubs in Oxnard and Palmdale. E5 adds automatic freeway exits.
            {growth.control && ' Historical Control omits the Oxnard depot, Port Hueneme and the Plant 42 gateway while retaining the Palmdale depot.'}
          </p>}

          <div className="btn-row" style={{ marginBottom: 8 }}>
            {runs.map(item => (
              <button key={item.id} aria-pressed={id === item.id}
                style={{ borderColor: item.color, color: id === item.id ? '#fff' : item.color,
                  background: id === item.id ? item.color : '#fff' }}
                onClick={() => onChangeGrowthPolicy(item.id)}>{item.label}</button>
            ))}
            <button disabled={run.snapshots.length < 2} onClick={onTogglePlay} style={{ marginLeft: 'auto', fontWeight: 700 }}>
              {isPlaying ? '⏸ Pause' : '▶ Play 1860→2020'}
            </button>
          </div>

          <div style={{ display: 'flex', alignItems: 'center', gap: 6, marginBottom: 6 }}>
            <strong style={{ fontSize: 18, minWidth: 46 }}>{snap.year}</strong>
            <button
              title="Step −2 years"
              disabled={growthSnapIdx <= 0}
              onClick={() => onChangeGrowthSnap(Math.max(0, growthSnapIdx - 1))}
              style={{ padding: '2px 7px' }}
            >
              ◀
            </button>
            <input
              type="range"
              min={0}
              max={run.snapshots.length - 1}
              aria-label="Growth snapshot year"
              aria-valuetext={String(snap.year)}
              value={Math.min(growthSnapIdx, run.snapshots.length - 1)}
              onChange={(e) => onChangeGrowthSnap(Number(e.target.value))}
              style={{ flex: 1 }}
            />
            <button
              title="Step +2 years"
              disabled={growthSnapIdx >= run.snapshots.length - 1}
              onClick={() => onChangeGrowthSnap(Math.min(run.snapshots.length - 1, growthSnapIdx + 1))}
              style={{ padding: '2px 7px' }}
            >
              ▶
            </button>
          </div>
          <p className="note" style={{ marginTop: 0 }}>
            <strong>{label} · {snap.year}</strong> {growth.engineVersion === '4C' ? eraBanner : run.name}
            {!growth.network && ' Network lines show approximate era coverage.'}
          </p>

          <div className="kpi-row">
            <div className="kpi">
              <div className="kpi-val">{snap.popM.toFixed(2)}M</div>
              <div className="kpi-lbl">Population ({snap.year})</div>
              <div className="kpi-sub">
                {snap.homesM.toFixed(2)}M homes
                {snap.pPerH ? ` · ${snap.pPerH.toFixed(2)} p/home (${snap.rmPerH?.toFixed(1)} rm)` : ` · ${snap.jobsM.toFixed(2)}M jobs`}
              </div>
            </div>
            <div className="kpi">
              <div className="kpi-val">{snap.commMin}m</div>
              <div className="kpi-lbl">Mean Commute</div>
              <div className="kpi-sub">{snap.commKm} km one-way</div>
            </div>
            <div className="kpi">
              <div className="kpi-val">${Math.round(snap.rent)}</div>
              <div className="kpi-lbl">Metro Rent / Room</div>
              <div className="kpi-sub">Core ${Math.round(snap.coreRent)} · Outer ${Math.round(snap.outerRent)}</div>
            </div>
            <div className="kpi">
              <div className="kpi-val">{snap.carOwn}%</div>
              <div className="kpi-lbl">Car Ownership</div>
              <div className="kpi-sub">Car {snap.carSh}% · Tr {snap.trSh}% · W+B {snap.wbSh}%</div>
            </div>
          </div>

          <div className="btn-row">
            <button onClick={() => onJumpLayer('gr_homes')}>Map: Housing Density</button>
            <button onClick={() => onJumpLayer('gr_jobs')}>Map: Jobs (3 Sectors)</button>
            <button onClick={() => onJumpLayer('gr_rent')}>Map: Market &amp; Shadow Rent</button>
            <button onClick={() => onJumpLayer('gr_car_own')}>Map: Car Ownership</button>
            <button onClick={() => onJumpLayer('gr_nuisance')}>Map: Pollution &amp; Noise</button>
            <button onClick={() => onJumpLayer('gr_desirability')}>Map: Desirability</button>
          </div>
        </section>

        <PopulationComparison
          runs={runs}
          activePolicy={id}
          activeYear={snap.year}
          onPickYear={onChangeGrowthSnap}
        />

        <section className="card">
          <h3>1860 → 2020 Trajectories</h3>
          <div className="btn-row">
            {runs.map(item => <strong key={item.id} style={{ color: item.color }}>
              {item.id === 'control' ? '┄' : '━'} {item.label}
            </strong>)}
          </div>
          <div style={{ display: 'grid', gridTemplateColumns: '1fr 1fr', gap: 8, marginTop: 8 }}>
            {trajectories.map(metric => <GrowthChart key={metric[0]} metric={metric} runs={runs} activeYear={snap.year} />)}
          </div>
        </section>

        <section className="card">
          <h3>2020 Outcome Divergence</h3>
          <table className="data-table">
            <thead>
              <tr><th>Metric</th>{runs.map(item => <th key={item.id} style={{ color: item.color }}>{item.label}</th>)}</tr>
            </thead>
            <tbody>
              {outcomes.map(([name, format]) => (
                <tr key={name}>
                  <td>{name}</td>
                  {runs.map(item => {
                    const point = end(item.run.snapshots) ?? end(item.run.series)
                    return <td key={item.id}>{point ? format(point) ?? '—' : '—'}</td>
                  })}
                </tr>
              ))}
              <tr><th colSpan={runs.length + 1}>2020 vs 2019 spatial correlation (r)</th></tr>
              {correlations.map(([name, field]) => (
                <tr key={field}>
                  <td>{name}</td>
                  {runs.map(item => <td key={item.id}>{item.run[field]?.toFixed(3) ?? '—'}</td>)}
                </tr>
              ))}
            </tbody>
          </table>
          <p className="note">{growth.correlationMethod ?? `Spatial fit across ${growth.zones350} growth zones. Method unspecified.`}</p>
        </section>

        <section className="card caveat">
          <h4>Honest Diagnostics</h4>
          <ul>
            {historical && transit && <li>
              <strong>Transit-First LA relative to Historical LA in 2020</strong> · {delta(transit.popM - historical.popM, 3)}M residents,
              {' '}{delta(transit.trSh - historical.trSh, 1)} percentage points of transit share and
              {' '}{delta(transit.commMin - historical.commMin, 1)} minutes per commute.
            </li>}
            {historical && control && historical.oxnardHomes != null && control.oxnardHomes != null &&
              historical.palmdaleHomes != null && control.palmdaleHomes != null && <li>
                <strong>Historical LA relative to Historical Control</strong> · {delta(historical.oxnardHomes - control.oxnardHomes)} homes
                within 10 km of Oxnard and {delta(historical.palmdaleHomes - control.palmdaleHomes)} within 20 km of Palmdale in 2020.
                Several gateways change together, so this comparison cannot isolate a single depot’s effect.
              </li>}
            {snap.nuisanceZ?.length ? <li>
              Peak zone nuisance in {label} reaches {(Math.max(...snap.nuisanceZ) * 100).toFixed(1)}% in {snap.year}.
              {snap.desirabilityZ?.length ? <> Desirability ranges from {Math.min(...snap.desirabilityZ).toFixed(3)}×
                to {Math.max(...snap.desirabilityZ).toFixed(3)}×.</> : null}
            </li> : null}
            <li>Spatial correlations measure how closely the distribution matches 2019. They can be high even when citywide totals differ.</li>
          </ul>
        </section>
      </div>
    )
  }

  if (tab === 'compare') {
    if (!nyc) {
      return (
        <div className="card-stack">
          <section className="card">
            <h2>Card 6 · Cross-City Out-of-Sample Validation {engine}</h2>
            <p className="lead">Loading cross-city validation datasets…</p>
          </section>
        </div>
      )
    }

    const nycMod = nycUseTimetable ? nyc.modelTimetable : nyc.modelStrict
    const dfwMod = dfw ? (nycUseTimetable ? dfw.modelTimetable : dfw.modelStrict) : null
    const lonMod = london ? (nycUseTimetable ? london.modelTimetable : london.modelStrict) : null
    const laSc = multiMode?.scenarios.la2019
    const laAcsModes = Object.fromEntries((multiMode?.acsModes ?? []).map((m) => [m.mode, m]))
    const laModModes = Object.fromEntries((laSc?.modes ?? []).map((m) => [m.mode, m]))
    const nycModModes = Object.fromEntries(nycMod.modes.map((m) => [m.mode, m]))
    const dfwModModes = dfwMod ? Object.fromEntries(dfwMod.modes.map((m) => [m.mode, m])) : {}
    const lonModModes = lonMod ? Object.fromEntries(lonMod.modes.map((m) => [m.mode, m])) : {}
    const laTotPkm = Math.max(1, (laSc?.modes ?? []).reduce((s, m) => s + m.commuters * m.meanKm, 0))
    const laPv = multiMode?.pumaValidation

    const laRegions = (() => {
      if (!laSc || !multiMode) return [] as { region: string; predCar: number; realCar: number }[]
      const acc = new Map<string, { pNum: number; pDen: number; rNum: number; rDen: number }>()
      for (let i = 0; i < data.zones.length; i++) {
        const b = data.zones[i].basin
        const h = Math.max(0, data.zones[i].homes)
        if (h <= 0) continue
        const cur = acc.get(b) ?? { pNum: 0, pDen: 0, rNum: 0, rDen: 0 }
        cur.pNum += laSc.carOwn[i] * h
        cur.pDen += h
        const rc = multiMode.realCarOwn[i]
        if (rc > 0) {
          cur.rNum += rc * h
          cur.rDen += h
        }
        acc.set(b, cur)
      }
      return Array.from(acc.entries())
        .map(([region, v]) => ({
          region,
          predCar: v.pDen > 0 ? +(v.pNum / v.pDen).toFixed(1) : 0,
          realCar: v.rDen > 0 ? +(v.rNum / v.rDen).toFixed(1) : 0,
        }))
        .sort((a, b) => a.realCar - b.realCar)
    })()
    const laCore = laRegions.find((r) => r.region === 'DTLA / Central')

    const sliderVal = compareCity === 'dfw' ? 0 : compareCity === 'la' ? 1 : compareCity === 'london' ? 2 : 3
    const activeRegions = {
      dfw: { title: 'DFW car ownership by region', rows: dfwMod?.regions ?? [] },
      la: { title: 'LA car ownership by basin', rows: laRegions },
      london: { title: 'Greater London car ownership by region', rows: lonMod?.regions ?? [] },
      nyc: { title: 'NYC car ownership by region', rows: nycMod.regions },
    }[compareCity]

    return (
      <div className="card-stack">
        <section className="card">
          <h2>Card 6 · 4-City Spectrum (DFW · LA · London · NYC) {engine}</h2>
          <p className="lead">
            Compare the same 4A wind plume and desirability scales across the four cities.
            {nycUseTimetable
              ? ' City policy and headway settings apply to DFW, London and NYC. LA remains the 2019 reference.'
              : ' The strict runs use LA parameters across all four metros.'}
          </p>

          <div
            style={{
              display: 'flex',
              alignItems: 'center',
              gap: 6,
              background: '#f4f2eb',
              border: '1px solid #dedad0',
              borderRadius: 8,
              padding: '8px 10px',
              marginBottom: 10,
            }}
          >
            <button
              onClick={() => onChangeCompareCity('dfw')}
              style={compareCity === 'dfw' ? { background: '#b45309', color: '#fff', borderColor: '#b45309', fontWeight: 700 } : undefined}
            >
              DFW
            </button>
            <button
              onClick={() => onChangeCompareCity('la')}
              style={compareCity === 'la' ? { background: '#d9480f', color: '#fff', borderColor: '#d9480f', fontWeight: 700 } : undefined}
            >
              LA
            </button>
            <input
              type="range"
              min={0}
              max={3}
              step={1}
              value={sliderVal}
              onChange={(e) => {
                const v = Number(e.target.value)
                onChangeCompareCity(v === 0 ? 'dfw' : v === 1 ? 'la' : v === 2 ? 'london' : 'nyc')
              }}
              style={{ flex: 1, cursor: 'pointer' }}
              title="Slide across the 4-city spectrum: DFW → LA → London → NYC"
            />
            <button
              onClick={() => onChangeCompareCity('london')}
              style={compareCity === 'london' ? { background: '#0f766e', color: '#fff', borderColor: '#0f766e', fontWeight: 700 } : undefined}
            >
              London
            </button>
            <button
              onClick={() => onChangeCompareCity('nyc')}
              style={compareCity === 'nyc' ? { background: '#1d4ed8', color: '#fff', borderColor: '#1d4ed8', fontWeight: 700 } : undefined}
            >
              NYC
            </button>
          </div>

          <div className="btn-row" style={{ marginBottom: 8 }}>
            <button
              onClick={() => { if (nycUseTimetable) onToggleNycTimetable() }}
              style={!nycUseTimetable ? { background: '#1c1f24', color: '#fff', borderColor: '#1c1f24' } : undefined}
            >
              Strict Zero-Retuning (100% LA Params)
            </button>
            <button
              onClick={() => { if (!nycUseTimetable) onToggleNycTimetable() }}
              style={nycUseTimetable ? { background: '#1c1f24', color: '#fff', borderColor: '#1c1f24' } : undefined}
            >
              + City Policy / Headways
            </button>
          </div>

          <div className="btn-row">
            <button onClick={() => onJumpLayer('traffic_vc')}>Map: Traffic v/c</button>
            <button onClick={() => onJumpLayer('mm_car_own')}>Map: Car Own</button>
            <button onClick={() => onJumpLayer('mm_car_real')}>Map: Observed Car Ownership</button>
            <button onClick={() => onJumpLayer('mm_car_resid')}>Map: Car Residual</button>
            <button onClick={() => onJumpLayer('mm_transit')}>Map: Transit Share</button>
            <button onClick={() => onJumpLayer('mm_rail')}>Map: Rail Network</button>
            <button onClick={() => onJumpLayer('rent_pred')}>Map: Model Rent</button>
            <button onClick={() => onJumpLayer('rent_real')}>Map: Real Rent</button>
            <button onClick={() => onJumpLayer('freight_access')}>Map: Freight Access</button>
            <button onClick={() => onJumpLayer('nuisance')}>Map: Pollution &amp; Noise</button>
            <button onClick={() => onJumpLayer('desirability')}>Map: Desirability</button>
          </div>
        </section>

        <section className="card">
          <h3>4-City Spectrum Scorecard: Model vs. Real</h3>
          <p className="note" style={{ marginTop: 0, marginBottom: 8 }}>
            <span className="err-box err-box-orange">Orange &gt;25%</span>{' '}
            <span className="err-box err-box-red">Red &gt;50%</span>{' '}
            vs. reference (shares where both &lt;1% unflagged).{' '}
            <span className="prov-badge prov-od" title="Computed from real OD flows × Euclidean detour">~OD</span>{' '}
            <span className="prov-badge prov-est" title="Estimated reference where no direct survey exists">est.</span>{' '}
            mark derived/estimated refs — hover any dotted ref for exact source.
          </p>
          <table className="data-table">
            <thead>
              <tr>
                <th>Metric</th>
                <th>DFW</th>
                <th>LA</th>
                <th>London</th>
                <th>NYC</th>
              </tr>
            </thead>
            <tbody>
              <tr>
                <td><strong>Pop (p/h)</strong></td>
                <td>{dfw ? <><strong>{(dfw.meta.pop / 1e6).toFixed(1)}M</strong> <span className="muted">({dfw.realAcs.peoplePerUnit})</span></> : '—'}</td>
                <td><strong>{(meta.totalResidents / 1e6).toFixed(1)}M</strong> <span className="muted">({(meta.totalResidents / Math.max(1, meta.totalHomes)).toFixed(2)})</span></td>
                <td>{london ? <><strong>{(london.meta.pop / 1e6).toFixed(1)}M</strong> <span className="muted">({london.realAcs.peoplePerUnit})</span></> : '—'}</td>
                <td><strong>{(nyc.meta.pop / 1e6).toFixed(1)}M</strong> <span className="muted">({nyc.realAcs.peoplePerUnit})</span></td>
              </tr>
              <tr>
                <td><strong>Commute</strong></td>
                <td>{dfw && dfwMod ? <><ValBox model={dfwMod.meanMin} real={dfw.realAcs.meanCommuteMin}><strong>{dfwMod.meanMin}m</strong></ValBox><div className="muted" style={{ fontSize: 11 }}><span className="src-tip" title="Measured: 2019 US Census ACS PUMS self-reported commute time across 62 DFW PUMAs">Real {dfw.realAcs.meanCommuteMin.toFixed(1)}m</span></div></> : '—'}</td>
                <td>{laSc ? <><ValBox model={laSc.meanMin} real={meta.acsTruth.meanMin}><strong>{laSc.meanMin}m</strong></ValBox>
                  <div className="muted">ACS {meta.acsTruth.meanMin}m</div></> : '—'}</td>
                <td>{london && lonMod ? <><ValBox model={lonMod.meanMin} real={london.realAcs.meanCommuteMin}><strong>{lonMod.meanMin}m</strong></ValBox><div className="muted" style={{ fontSize: 11 }}><span className="src-tip" title="Measured: UK DfT National Travel Survey NTS0413e (2018–2019), weighted by map region homes: London 42m (36%), South East 31m (39%), East of England 32m (21%), East Midlands 29m (3%)">NTS {london.realAcs.meanCommuteMin.toFixed(1)}m</span></div></> : '—'}</td>
                <td><ValBox model={nycMod.meanMin} real={nyc.realAcs.meanCommuteMin}><strong>{nycMod.meanMin}m</strong></ValBox><div className="muted" style={{ fontSize: 11 }}><span className="src-tip" title="Measured: 2019 US Census ACS PUMS self-reported commute time across 170 NYC PUMAs">Real {nyc.realAcs.meanCommuteMin.toFixed(1)}m</span></div></td>
              </tr>
              <tr>
                <td><strong>Car Own</strong></td>
                <td>{dfw && dfwMod ? <><ValBox isPct model={dfwMod.carOwnMetro} real={dfw.realAcs.carOwnMetroPct}><strong>{dfwMod.carOwnMetro}%</strong></ValBox><div className="muted" style={{ fontSize: 11 }}>Real {dfw.realAcs.carOwnMetroPct.toFixed(1)}%</div></> : '—'}</td>
                <td>{laPv ? <><ValBox isPct model={laPv.predPct} real={laPv.realPct}><strong>{laPv.predPct}%</strong></ValBox>
                  <div className="muted">Real {laPv.realPct}%</div></> : '—'}</td>
                <td>{london && lonMod ? <><ValBox isPct model={lonMod.carOwnMetro} real={london.realAcs.carOwnMetroPct}><strong>{lonMod.carOwnMetro}%</strong></ValBox><div className="muted" style={{ fontSize: 11 }}>Real {london.realAcs.carOwnMetroPct.toFixed(1)}%</div></> : '—'}</td>
                <td><ValBox isPct model={nycMod.carOwnMetro} real={nyc.realAcs.carOwnMetroPct}><strong>{nycMod.carOwnMetro}%</strong></ValBox><div className="muted" style={{ fontSize: 11 }}>Real {nyc.realAcs.carOwnMetroPct.toFixed(1)}%</div></td>
              </tr>
              <tr>
                <td><strong>Core Car</strong></td>
                <td>{dfw && dfwMod ? <>Dal <ValBox isPct model={dfwMod.carOwnManh} real={dfw.realAcs.carOwnManhattanPct}><strong>{dfwMod.carOwnManh}%</strong></ValBox><div className="muted" style={{ fontSize: 11 }}>Real {dfw.realAcs.carOwnManhattanPct.toFixed(1)}%</div></> : '—'}</td>
                <td>{laCore ? <>DTLA <ValBox isPct model={laCore.predCar} real={laCore.realCar}><strong>{laCore.predCar.toFixed(1)}%</strong></ValBox><div className="muted" style={{ fontSize: 11 }}>Real {laCore.realCar.toFixed(1)}%</div></> : '—'}</td>
                <td>{london && lonMod ? <>Cen <ValBox isPct model={lonMod.carOwnManh} real={london.realAcs.carOwnManhattanPct}><strong>{lonMod.carOwnManh}%</strong></ValBox><div className="muted" style={{ fontSize: 11 }}>Real {london.realAcs.carOwnManhattanPct.toFixed(1)}%</div></> : '—'}</td>
                <td>Manh <ValBox isPct model={nycMod.carOwnManh} real={nyc.realAcs.carOwnManhattanPct}><strong>{nycMod.carOwnManh}%</strong></ValBox><div className="muted" style={{ fontSize: 11 }}>Real {nyc.realAcs.carOwnManhattanPct.toFixed(1)}%</div></td>
              </tr>
              <tr>
                <td><strong>Car Fit r</strong></td>
                <td className="pos">{dfwMod ? <><strong>{dfwMod.carR}</strong><div className="muted" style={{ fontSize: 11 }}>MAE {dfwMod.carMaePp}pp</div></> : '—'}</td>
                <td>{laPv ? <><strong>{laPv.pearsonR}</strong><div className="muted">MAE {laPv.maePp}pp</div></> : '—'}</td>
                <td className="pos">{lonMod ? <><strong>{lonMod.carR}</strong><div className="muted" style={{ fontSize: 11 }}>MAE {lonMod.carMaePp}pp</div></> : '—'}</td>
                <td className="pos"><strong>{nycMod.carR}</strong><div className="muted" style={{ fontSize: 11 }}>MAE {nycMod.carMaePp}pp</div></td>
              </tr>
              <tr>
                <td><strong>Price / Rent r</strong></td>
                <td>{dfwMod ? <span className="src-tip" title="2019 US Census ACS PUMS median home value & gross rent per room (62 PUMAs)"><strong>{dfwMod.valLogR} / {dfwMod.rentLogR}</strong></span> : '—'}</td>
                <td><span className="src-tip" title="2019 US Census ACS PUMS median home value & gross rent per room (115 PUMAs)"><strong>{meta.validation.pumaHomeValR} / {meta.validation.pumaRentLogR}</strong></span></td>
                <td className="pos">{lonMod ? <span className="src-tip" title="Measured UK ground truth across 143 Local Authorities: ONS 2019 HPSSA median sale prices (HM Land Registry) / ONS & VOA Apr 2019–Mar 2020 Private Rental Market Statistics (Table 2.7, 502,780 recorded rents)"><strong>{lonMod.valLogR} / {lonMod.rentLogR}</strong></span> : '—'}</td>
                <td className="pos"><span className="src-tip" title="2019 US Census ACS PUMS median home value & gross rent per room (170 PUMAs)"><strong>{nycMod.valLogR} / {nycMod.rentLogR}</strong></span></td>
              </tr>
              <tr>
                <td><strong>Real OD CPC</strong></td>
                <td className="pos">{dfwMod ? <><strong>{dfwMod.zoneCpcPct}%</strong><div className="muted" style={{ fontSize: 11 }}>Reg {dfwMod.regionCpcPct}%</div></> : '—'}</td>
                <td title={`${data.zones.length}x${data.zones.length} LA zones`}><strong>{meta.validation.zoneCpcPct}%</strong><div className="muted" style={{ fontSize: 11 }}>Reg {meta.validation.basinCpcPct}%</div></td>
                <td className="pos">{lonMod ? <><strong>{lonMod.zoneCpcPct}%</strong><div className="muted" style={{ fontSize: 11 }}>Reg {lonMod.regionCpcPct}%</div></> : '—'}</td>
                <td className="pos"><strong>{nycMod.zoneCpcPct}%</strong><div className="muted" style={{ fontSize: 11 }}>Reg {nycMod.regionCpcPct}%</div></td>
              </tr>
            </tbody>
          </table>
        </section>

        <section className="card">
          <h3>Car Travel Breakdown: Highways vs. Arterials vs. Local Roads</h3>
          {(() => {
            const laFwy = laSc?.fwyVmtSharePct ?? scenarios.baseline.fwyVmtSharePct
            const laArt = laSc?.artVmtSharePct ?? scenarios.baseline.artVmtSharePct
            const laLoc = laSc?.localVmtSharePct ?? (laArt == null ? undefined : Math.max(0, 100 - laFwy - laArt))
            // Exact measured 2019 official government tables:
            // US: FHWA Highway Statistics 2019 Table HM-71 (Urbanized Areas DVMT by Functional System)
            // UK: DfT Road Traffic Statistics TRA0203 (2019, London + SE + East of England + E.Midlands weighted by 200km map coverage)
            const realRoad = {
              fwy: { dfw: 49.5, la: 49.7, lon: 20.1, nyc: 43.2 },
              art: { dfw: 32.8, la: 37.8, lon: 46.3, nyc: 35.3 },
              loc: { dfw: 17.7, la: 12.5, lon: 33.6, nyc: 21.5 },
            }
            const roadTips = {
              dfw: 'Measured: FHWA Highway Statistics 2019 Table HM-71 (Dallas-FW-Arlington + Denton-Lewisville + McKinney, 160.5M DVMT). Highways = Interstate + Other Fwy/Exp; Arterials = Principal + Minor Arterial; Local = Collectors + Local.',
              la: 'Measured: FHWA Highway Statistics 2019 Table HM-71 (LA-Long Beach-Anaheim + Riverside-SB + Mission Viejo + Oxnard + Lancaster-Palmdale + Santa Clarita + Thousand Oaks, 361.3M DVMT).',
              lon: 'Measured: UK DfT Road Traffic Statistics TRA0203 (2019). Motorway / A-Road / Minor Road vehicle-km across London (94% in box), South East (94%), East of England (75%), and East Midlands (12%).',
              nyc: 'Measured: FHWA Highway Statistics 2019 Table HM-71 (New York-Newark + Bridgeport-Stamford + New Haven + Poughkeepsie-Newburgh + Trenton, 353.5M DVMT).',
            }
            return (
              <>
                <table className="data-table">
                  <thead>
                    <tr>
                      <th>Road Tier</th>
                      <th>DFW</th>
                      <th>LA</th>
                      <th>London</th>
                      <th>NYC</th>
                    </tr>
                  </thead>
                  <tbody>
                    <tr>
                      <td><strong>Highways</strong></td>
                      <td>
                        {dfwMod?.fwyVmtSharePct != null ? <><ValBox isPct model={dfwMod.fwyVmtSharePct} real={realRoad.fwy.dfw}><strong>{dfwMod.fwyVmtSharePct.toFixed(1)}%</strong></ValBox><div className="muted" style={{ fontSize: 11 }}><span className="src-tip" title={roadTips.dfw}>HM-71 {realRoad.fwy.dfw}%</span></div></> : '—'}
                      </td>
                      <td>
                        <ValBox isPct model={laFwy} real={realRoad.fwy.la}><strong>{laFwy.toFixed(1)}%</strong></ValBox>
                        <div className="muted" style={{ fontSize: 11 }}><span className="src-tip" title={roadTips.la}>HM-71 {realRoad.fwy.la}%</span></div>
                      </td>
                      <td>
                        {lonMod?.fwyVmtSharePct != null ? <><ValBox isPct model={lonMod.fwyVmtSharePct} real={realRoad.fwy.lon}><strong>{lonMod.fwyVmtSharePct.toFixed(1)}%</strong></ValBox><div className="muted" style={{ fontSize: 11 }}><span className="src-tip" title={roadTips.lon}>DfT {realRoad.fwy.lon}%</span></div></> : '—'}
                      </td>
                      <td>
                        {nycMod.fwyVmtSharePct != null ? <><ValBox isPct model={nycMod.fwyVmtSharePct} real={realRoad.fwy.nyc}><strong>{nycMod.fwyVmtSharePct.toFixed(1)}%</strong></ValBox><div className="muted" style={{ fontSize: 11 }}><span className="src-tip" title={roadTips.nyc}>HM-71 {realRoad.fwy.nyc}%</span></div></> : '—'}
                      </td>
                    </tr>
                    <tr>
                      <td><strong>Arterials</strong></td>
                      <td>
                        {dfwMod?.artVmtSharePct != null ? <><ValBox isPct model={dfwMod.artVmtSharePct} real={realRoad.art.dfw}><strong>{dfwMod.artVmtSharePct.toFixed(1)}%</strong></ValBox><div className="muted" style={{ fontSize: 11 }}><span className="src-tip" title={roadTips.dfw}>HM-71 {realRoad.art.dfw}%</span></div></> : '—'}
                      </td>
                      <td>
                        {laArt != null ? <ValBox isPct model={laArt} real={realRoad.art.la}><strong>{laArt.toFixed(1)}%</strong></ValBox> : '—'}
                        <div className="muted" style={{ fontSize: 11 }}><span className="src-tip" title={roadTips.la}>HM-71 {realRoad.art.la}%</span></div>
                      </td>
                      <td>
                        {lonMod?.artVmtSharePct != null ? <><ValBox isPct model={lonMod.artVmtSharePct} real={realRoad.art.lon}><strong>{lonMod.artVmtSharePct.toFixed(1)}%</strong></ValBox><div className="muted" style={{ fontSize: 11 }}><span className="src-tip" title={roadTips.lon}>DfT {realRoad.art.lon}%</span></div></> : '—'}
                      </td>
                      <td>
                        {nycMod.artVmtSharePct != null ? <><ValBox isPct model={nycMod.artVmtSharePct} real={realRoad.art.nyc}><strong>{nycMod.artVmtSharePct.toFixed(1)}%</strong></ValBox><div className="muted" style={{ fontSize: 11 }}><span className="src-tip" title={roadTips.nyc}>HM-71 {realRoad.art.nyc}%</span></div></> : '—'}
                      </td>
                    </tr>
                    <tr>
                      <td><strong>Local Roads</strong></td>
                      <td>
                        {dfwMod?.localVmtSharePct != null ? <><ValBox isPct model={dfwMod.localVmtSharePct} real={realRoad.loc.dfw}><strong>{dfwMod.localVmtSharePct.toFixed(1)}%</strong></ValBox><div className="muted" style={{ fontSize: 11 }}><span className="src-tip" title={roadTips.dfw}>HM-71 {realRoad.loc.dfw}%</span></div></> : '—'}
                      </td>
                      <td>
                        {laLoc != null ? <ValBox isPct model={laLoc} real={realRoad.loc.la}><strong>{laLoc.toFixed(1)}%</strong></ValBox> : '—'}
                        <div className="muted" style={{ fontSize: 11 }}><span className="src-tip" title={roadTips.la}>HM-71 {realRoad.loc.la}%</span></div>
                      </td>
                      <td>
                        {lonMod?.localVmtSharePct != null ? <><ValBox isPct model={lonMod.localVmtSharePct} real={realRoad.loc.lon}><strong>{lonMod.localVmtSharePct.toFixed(1)}%</strong></ValBox><div className="muted" style={{ fontSize: 11 }}><span className="src-tip" title={roadTips.lon}>DfT {realRoad.loc.lon}%</span></div></> : '—'}
                      </td>
                      <td>
                        {nycMod.localVmtSharePct != null ? <><ValBox isPct model={nycMod.localVmtSharePct} real={realRoad.loc.nyc}><strong>{nycMod.localVmtSharePct.toFixed(1)}%</strong></ValBox><div className="muted" style={{ fontSize: 11 }}><span className="src-tip" title={roadTips.nyc}>HM-71 {realRoad.loc.nyc}%</span></div></> : '—'}
                      </td>
                    </tr>
                  </tbody>
                </table>
                <p className="note">
                  Share of car vehicle-km on Motorways/Freeways vs. Major Arterials (A-roads/boulevards) vs. Collectors/Local streets. Measured refs: <strong>FHWA Highway Statistics 2019 Table HM-71</strong> (US) &amp; <strong>UK DfT TRA0203 2019</strong> (London &amp; SE).
                </p>
              </>
            )
          })()}
        </section>

        <section className="card">
          <h3>Commercial &amp; Freight Mix (AM Peak, Same Rules Across All 4 Cities)</h3>
          <table className="data-table">
            <thead>
              <tr>
                <th>Metric</th>
                <th>DFW</th>
                <th>LA</th>
                <th>London</th>
                <th>NYC</th>
              </tr>
            </thead>
            <tbody>
              <tr>
                <td><strong>Commute % PCE</strong></td>
                <td>{dfwMod?.commutePceSharePct != null ? <strong>{dfwMod.commutePceSharePct.toFixed(1)}%</strong> : '—'}</td>
                <td>{laSc?.commutePceSharePct != null ? <strong>{laSc.commutePceSharePct.toFixed(1)}%</strong> : '—'}</td>
                <td>{lonMod?.commutePceSharePct != null ? <strong>{lonMod.commutePceSharePct.toFixed(1)}%</strong> : '—'}</td>
                <td>{nycMod.commutePceSharePct != null ? <strong>{nycMod.commutePceSharePct.toFixed(1)}%</strong> : '—'}</td>
              </tr>
              <tr>
                <td><span className="src-tip" title="Measured UK DfT TRA0204 (2019): Heavy Goods Vehicles = 5.1% of all vehicle-km (~11-12% of PCE-km)"><strong>Heavy Trucks</strong></span></td>
                <td>{dfwMod?.heavyTruckVmtPct != null ? <strong>{dfwMod.heavyTruckVmtPct.toFixed(1)}%</strong> : '—'}</td>
                <td>{laSc?.heavyTruckVmtPct != null ? <strong>{laSc.heavyTruckVmtPct.toFixed(1)}%</strong> : '—'}</td>
                <td>{lonMod?.heavyTruckVmtPct != null ? <strong>{lonMod.heavyTruckVmtPct.toFixed(1)}%</strong> : '—'}</td>
                <td>{nycMod.heavyTruckVmtPct != null ? <strong>{nycMod.heavyTruckVmtPct.toFixed(1)}%</strong> : '—'}</td>
              </tr>
              <tr>
                <td><span className="src-tip" title="Measured UK DfT TRA0204 (2019): Light Commercial Vans = 15.8% of all vehicle-km"><strong>Light Vans</strong></span></td>
                <td>{dfwMod?.lightVanVmtPct != null ? <strong>{dfwMod.lightVanVmtPct.toFixed(1)}%</strong> : '—'}</td>
                <td>{laSc?.lightVanVmtPct != null ? <strong>{laSc.lightVanVmtPct.toFixed(1)}%</strong> : '—'}</td>
                <td>{lonMod?.lightVanVmtPct != null ? <strong>{lonMod.lightVanVmtPct.toFixed(1)}%</strong> : '—'}</td>
                <td>{nycMod.lightVanVmtPct != null ? <strong>{nycMod.lightVanVmtPct.toFixed(1)}%</strong> : '—'}</td>
              </tr>
              <tr>
                <td><strong>Freight Rail Div.</strong></td>
                <td>{dfwMod?.freightRailDivPct != null ? <strong>{dfwMod.freightRailDivPct.toFixed(1)}%</strong> : '—'}</td>
                <td>{laSc?.freightRailDivPct != null ? <strong>{laSc.freightRailDivPct.toFixed(1)}%</strong> : '—'}</td>
                <td>{lonMod?.freightRailDivPct != null ? <strong>{lonMod.freightRailDivPct.toFixed(1)}%</strong> : '—'}</td>
                <td>{nycMod.freightRailDivPct != null ? <strong>{nycMod.freightRailDivPct.toFixed(1)}%</strong> : '—'}</td>
              </tr>
            </tbody>
          </table>
          <p className="note">
            Heavy Trucks &amp; Light Vans reported as % of AM-peak vehicle-km (ref: DfT <code>TRA0204</code> 2019 = <strong>5.1%</strong> HGV / <strong>15.8%</strong> Light Van). Click <strong>Map: Freight Access</strong> above to inspect each city's seaports, airports, border portals, and industrial freight gradient.
          </p>
        </section>

        <section className="card">
          <h3>All 6 Modes: Share % &amp; Daily km/worker</h3>
          {(() => {
            const dfwTotComm = dfwMod ? Math.max(1, dfwMod.modes.reduce((s, m) => s + m.commuters, 0)) : 1
            const dfwDailyKmTot = dfwMod ? (2.0 * dfwMod.modes.reduce((s, m) => s + m.commuters * m.meanKm, 0)) / dfwTotComm : 0
            const laTotComm = Math.max(1, (laSc?.modes ?? []).reduce((s, m) => s + m.commuters, 0))
            const laDailyKmTot = (2.0 * laTotPkm) / laTotComm
            const lonTotComm = lonMod ? Math.max(1, lonMod.modes.reduce((s, m) => s + m.commuters, 0)) : 1
            const lonDailyKmTot = lonMod ? (2.0 * lonMod.modes.reduce((s, m) => s + m.commuters * m.meanKm, 0)) / lonTotComm : 0
            const nycTotComm = Math.max(1, nycMod.modes.reduce((s, m) => s + m.commuters, 0))
            const nycDailyKmTot = (2.0 * nycMod.modes.reduce((s, m) => s + m.commuters * m.meanKm, 0)) / nycTotComm
            const realDailyKm: Record<string, { dfw: number; la: number; nyc: number }> = {
              Car: { dfw: 47.0, la: 42.5, nyc: 27.5 },
              UrbanRail: { dfw: 0.2, la: 0.2, nyc: 4.2 },
              Bus: { dfw: 0.2, la: 0.9, nyc: 0.9 },
              CommuterRail: { dfw: 0.1, la: 0.2, nyc: 2.6 },
              Walk: { dfw: 0.0, la: 0.1, nyc: 0.2 },
              Bike: { dfw: 0.0, la: 0.1, nyc: 0.1 },
            }
            return (
              <>
                <table className="data-table">
                  <thead>
                    <tr>
                      <th>Mode</th>
                      <th>DFW</th>
                      <th>LA</th>
                      <th>London</th>
                      <th>NYC</th>
                    </tr>
                  </thead>
                  <tbody>
                    {(['Car', 'UrbanRail', 'CommuterRail', 'Bus', 'Walk', 'Bike'] as const).map((m) => {
                      const dm = dfwModModes[m]
                      const dr = dfw?.realAcs.modes[m]
                      const lm = laModModes[m]
                      const lr = laAcsModes[m]
                      const lom = lonModModes[m]
                      const lor = london?.realAcs.modes[m]
                      const nm = nycModModes[m]
                      const nr = nyc.realAcs.modes[m]
                      const dfwKmD = dm ? (2.0 * dm.commuters * dm.meanKm) / dfwTotComm : 0
                      const laKmD = lm ? (2.0 * lm.commuters * lm.meanKm) / laTotComm : 0
                      const lonKmD = lom ? (2.0 * lom.commuters * lom.meanKm) / lonTotComm : 0
                      const nycKmD = nm ? (2.0 * nm.commuters * nm.meanKm) / nycTotComm : 0
                      const rdk = realDailyKm[m]
                      return (
                        <tr key={m}>
                          <td><strong>{m === 'UrbanRail' ? 'Tube/Sub' : m === 'CommuterRail' ? 'Rail' : m}</strong></td>
                          <td>
                            {dm ? (
                              <>
                                <ValBox isPct model={dm.tripPct} real={dr?.sharePct ?? 0}><strong>{dm.tripPct.toFixed(1)}%</strong></ValBox>
                                {' · '}
                                <ValBox model={dfwKmD} real={rdk.dfw} skip={dm.tripPct < 1 && (dr?.sharePct ?? 0) < 1}>{dfwKmD.toFixed(1)} km</ValBox>
                              </>
                            ) : '—'}
                            {dr && (
                              <div className="muted" style={{ fontSize: 11 }}>
                                <span className="src-tip" title="Measured: 2019 US Census ACS PUMS mode share (62 DFW PUMAs)">R {dr.sharePct.toFixed(1)}%</span>
                                {' · '}{rdk.dfw} km<ProvBadge kind="est" tip="Estimated daily km/worker: US ACS PUMS reports commute time & mode (not distance), and raw LODES OD has payroll-HQ bias; approximated from ACS mode shares & NHTS typical trip lengths." />
                              </div>
                            )}
                          </td>
                          <td>
                            {lm ? (
                              <>
                                <ValBox isPct model={lm.sharePct} real={lr?.sharePct ?? 0}><strong>{lm.sharePct.toFixed(1)}%</strong></ValBox>
                                {' · '}
                                <ValBox model={laKmD} real={rdk.la} skip={lm.sharePct < 1 && (lr?.sharePct ?? 0) < 1}>{laKmD.toFixed(1)} km</ValBox>
                              </>
                            ) : '—'}
                            {lr && (
                              <div className="muted" style={{ fontSize: 11 }}>
                                <span className="src-tip" title="Measured: 2019 US Census ACS PUMS mode share (115 LA PUMAs)">R {lr.sharePct.toFixed(1)}%</span>
                                {' · '}{rdk.la} km<ProvBadge kind="est" tip="Estimated daily km/worker: US ACS PUMS reports commute time & mode (not distance); approximated from ACS mode shares & NHTS typical trip lengths." />
                              </div>
                            )}
                          </td>
                          <td>
                            {lom ? (
                              <>
                                <ValBox isPct model={lom.tripPct} real={lor?.sharePct ?? 0}><strong>{lom.tripPct.toFixed(1)}%</strong></ValBox>
                                {' · '}
                                <ValBox model={lonKmD} real={lor?.dailyKm ?? 0} skip={lom.tripPct < 1 && (lor?.sharePct ?? 0) < 1}>{lonKmD.toFixed(1)} km</ValBox>
                              </>
                            ) : '—'}
                            {lor && (
                              <div className="muted" style={{ fontSize: 11 }}>
                                <span className="src-tip" title="Measured: UK 2011 pre-COVID Census WU03EW MSOA×MSOA mode share (8.26M commuters)">R {lor.sharePct.toFixed(1)}%</span>
                                {lor.dailyKm != null && <> · {lor.dailyKm} km<ProvBadge kind="od" tip="Derived from UK 2011 Census WU03EW flows by mode and centroid distances." /></>}
                              </div>
                            )}
                          </td>
                          <td>
                            {nm ? (
                              <>
                                <ValBox isPct model={nm.tripPct} real={nr?.sharePct ?? 0}><strong>{nm.tripPct.toFixed(1)}%</strong></ValBox>
                                {' · '}
                                <ValBox model={nycKmD} real={rdk.nyc} skip={nm.tripPct < 1 && (nr?.sharePct ?? 0) < 1}>{nycKmD.toFixed(1)} km</ValBox>
                              </>
                            ) : '—'}
                            {nr && (
                              <div className="muted" style={{ fontSize: 11 }}>
                                <span className="src-tip" title="Measured: 2019 US Census ACS PUMS mode share (170 NYC PUMAs)">R {nr.sharePct.toFixed(1)}%</span>
                                {' · '}{rdk.nyc} km<ProvBadge kind="est" tip="Estimated daily km/worker: US ACS PUMS reports commute time & mode (not distance); approximated from ACS mode shares & NHTS typical trip lengths." />
                              </div>
                            )}
                          </td>
                        </tr>
                      )
                    })}
                    <tr style={{ borderTop: '2px solid #d8d4c8', background: '#faf9f5' }}>
                      <td><strong>Total/d</strong></td>
                      <td>{dfwMod ? <><ValBox model={dfwDailyKmTot} real={47.5}><strong>{dfwDailyKmTot.toFixed(1)} km</strong></ValBox><div className="muted" style={{ fontSize: 11 }}>~47.5 km<ProvBadge kind="est" tip="Estimated US NHTS/ACS daily commute km/worker (raw LODES OD gives 62.0 km/d due to corporate HQ payroll reporting)." /></div></> : '—'}</td>
                      <td>{laSc ? <><ValBox model={laDailyKmTot} real={44.0}><strong>{laDailyKmTot.toFixed(1)} km</strong></ValBox><div className="muted" style={{ fontSize: 11 }}>~44.0 km<ProvBadge kind="est" tip="Estimated US NHTS/ACS daily commute km/worker (US ACS does not record commute distance)." /></div></> : '—'}</td>
                      <td>{lonMod ? <><ValBox model={lonDailyKmTot} real={london?.realAcs.dailyKmTotNts ?? 0}><strong>{lonDailyKmTot.toFixed(1)} km</strong></ValBox>
                        <div className="muted">NTS {london?.realAcs.dailyKmTotNts ?? '—'} km</div></> : '—'}</td>
                      <td><ValBox model={nycDailyKmTot} real={35.5}><strong>{nycDailyKmTot.toFixed(1)} km</strong></ValBox><div className="muted" style={{ fontSize: 11 }}>~35.5 km<ProvBadge kind="est" tip="Estimated US NHTS/ACS daily commute km/worker (raw LODES OD gives 48.7 km/d due to corporate HQ payroll reporting)." /></div></td>
                    </tr>
                  </tbody>
                </table>
                <p className="note">
                  Mode shares (%) are <strong>measured Census ground truth</strong> (2019 ACS PUMS / UK 2011 Census <code>WU03EW</code>). Daily km/worker is measured for London total (<strong>DfT NTS0413</strong>), OD-derived for London per-mode (<span className="prov-badge prov-od">~OD</span>), and estimated for US cities (<span className="prov-badge prov-est">est.</span>).
                </p>
              </>
            )
          })()}
        </section>

        <section className="card">
          <h3>{activeRegions.title}</h3>
          <table className="data-table">
            <thead>
              <tr><th>Region</th><th>Model</th><th>Real</th><th>Error</th></tr>
            </thead>
            <tbody>
              {activeRegions.rows.map((r) => {
                const diff = r.predCar - r.realCar
                return (
                  <tr key={r.region}>
                    <td><strong>{r.region}</strong></td>
                    <td><ValBox isPct model={r.predCar} real={r.realCar}>{r.predCar.toFixed(1)}%</ValBox></td>
                    <td className="muted">{r.realCar.toFixed(1)}%</td>
                    <td className={Math.abs(diff) <= 5 ? 'pos' : Math.abs(diff) <= 12 ? 'warn' : 'neg'}>
                      {diff >= 0 ? '+' : ''}{diff.toFixed(1)} pp
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </section>
      </div>
    )
  }

  return (
    <div className="card-stack">
      <section className="card">
        <h2>Card 3 · Developer Decisions (Build / Redevelop / Wait) {engine}</h2>
        <p className="lead">
          Developers don't auto-fill zoning caps. On any site, they compare what each legally permitted building is worth against
          what it costs to build—and against the value of whatever is already standing there.
        </p>

        <h4>The 3-Line Rule</h4>
        <ol className="steps-list">
          <li><strong>Capitalized value:</strong> <code>GrossValue = (Rooms/ha × (12 × Rent − OpEx)) / 5.5% cap rate</code>.</li>
          <li><strong>Residual Land Value (RLV):</strong> <code>RLV = GrossValue − ConstructionCost</code>. Taller buildings pack more rooms per hectare, but cost more per room to build.</li>
          <li><strong>Hurdle check:</strong> Pick the permitted typology with the highest RLV. Build only if <code>RLV &gt; LandReserve</code> (vacant) or <code>RLV &gt; ExistingValue + Demolition</code> (occupied). Otherwise, <strong>Wait</strong> and tell the player why.</li>
        </ol>

        <p className="note">
          <strong>Click any zone on the LA map</strong> on the right to feed its simulated rent straight into the sandbox below,
          or drag the Max Density slider to watch profitable typologies shift across the entire LA map.
        </p>
      </section>

      <section className="card caveat">
          <h4>How this differs from the growth run</h4>
          <ul>
            <li>The sandbox compares {data.typologies.length} residential building types at the selected zone’s rent. It holds land and construction assumptions fixed as you change density limits.</li>
            <li>Card 5 follows development over time. Terrain slope changes building costs and new homes affect later rents.</li>
        </ul>
      </section>
    </div>
  )
}
