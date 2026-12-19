import { growthFrame, growthRuns } from './growth'
import { EnvironmentReadout } from './environment'
import { useEffect, useMemo, useState } from 'react'
import type { CompareCityId, ExplorerData, GrowthData, GrowthPolicyId, MainTab, MapLayer, MultiModeData, MultiModeScenarioId, NycCompareData } from './types'
import { LaMapCanvas } from './LaMapCanvas'
import { NycMapCanvas } from './NycMapCanvas'
import { ModelCards } from './ModelCards'
import { DeveloperSandbox } from './DeveloperSandbox'

const LAYER_OPTIONS: { id: MapLayer; label: string; group: string }[] = [
  { id: 'traffic_vc', label: 'Freeway v/c & Surface Load', group: 'Transport' },
  { id: 'i405_diff', label: 'I-405 Closure Diversion', group: 'Transport' },
  { id: 'commute_origins', label: 'Zone: Where Workers Live', group: 'Commutes' },
  { id: 'commute_dests', label: 'Zone: Where Residents Work', group: 'Commutes' },
  { id: 'mm_car_own', label: 'Endogenous Car Ownership (%)', group: 'Multi-Mode & Rail' },
  { id: 'mm_car_real', label: 'Real ACS 2019 Car Ownership (%)', group: 'Multi-Mode & Rail' },
  { id: 'mm_car_resid', label: 'Car Ownership Residual (Model − Real)', group: 'Multi-Mode & Rail' },
  { id: 'mm_transit', label: 'Transit Share (Bus/Streetcar + Rail)', group: 'Multi-Mode & Rail' },
  { id: 'mm_rail', label: 'Rail Share & Station Network', group: 'Multi-Mode & Rail' },
  { id: 'freight_access', label: 'Industrial Freight Access', group: 'Multi-Mode & Rail' },
  { id: 'mm_walkbike', label: 'Walk + Bike Commute Share (%)', group: 'Multi-Mode & Rail' },
  { id: 'gr_homes', label: '1860→2020 Grown Homes / Block', group: 'Growth Time-Lapse' },
  { id: 'gr_jobs', label: '1860→2020 Grown Jobs / Block', group: 'Growth Time-Lapse' },
  { id: 'gr_rent', label: '1860→2020 Market & Shadow Rent', group: 'Growth Time-Lapse' },
  { id: 'gr_car_own', label: '1860→2020 Endogenous Car Own (%)', group: 'Growth Time-Lapse' },
  { id: 'gr_nuisance', label: '1860→2020 Pollution & Noise', group: 'Growth Time-Lapse' },
  { id: 'gr_desirability', label: '1860→2020 Desirability', group: 'Growth Time-Lapse' },
  { id: 'nuisance', label: 'Pollution & Noise (4A Wind Plume)', group: 'Housing' },
  { id: 'desirability', label: 'Desirability (Hills + Coast + Nuisance)', group: 'Housing' },
  { id: 'shop_time', label: 'Local Shopping Travel Time (min)', group: 'Shopping' },
  { id: 'shop_footfall', label: 'Commercial Footfall Density', group: 'Shopping' },
  { id: 'rent_pred', label: 'Model Rent/Room', group: 'Housing' },
  { id: 'rent_real', label: 'Real ACS 2019 Rent/Room', group: 'Housing' },
  { id: 'rent_residual', label: 'Rent Residual (Model − Real)', group: 'Housing' },
  { id: 'rent_nocoast', label: 'Model Rent (No Coast)', group: 'Housing' },
  { id: 'cf_core_diff', label: '+500k Core Homes: Rent Δ%', group: 'Counterfactuals' },
  { id: 'cf_fringe_diff', label: '+500k Fringe Homes: Rent Δ%', group: 'Counterfactuals' },
  { id: 'dev_rlv', label: 'Developer: Best Typology (Vacant)', group: 'Developers' },
]

const compareLayers = new Set<MapLayer>([
  'traffic_vc', 'nuisance', 'desirability', 'freight_access', 'rent_pred', 'rent_real', 'rent_residual',
  'mm_car_own', 'mm_car_real', 'mm_car_resid', 'mm_transit', 'mm_rail', 'mm_walkbike',
])

export default function App({ showLive }: { showLive: () => void }) {
  const [data, setData] = useState<ExplorerData | null>(null)
  const [multiMode, setMultiMode] = useState<MultiModeData | null>(null)
  const [growth, setGrowth] = useState<GrowthData | null>(null)
  const [nyc, setNyc] = useState<NycCompareData | null>(null)
  const [dfw, setDfw] = useState<NycCompareData | null>(null)
  const [london, setLondon] = useState<NycCompareData | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [tab, setTab] = useState<MainTab>('overview')
  const [layer, setLayer] = useState<MapLayer>('rent_pred')
  const [mmScenario, setMmScenario] = useState<MultiModeScenarioId>('la2019')
  const [growthPolicy, setGrowthPolicy] = useState<GrowthPolicyId>('historical')
  const [growthSnapIdx, setGrowthSnapIdx] = useState(0)
  const [isPlaying, setIsPlaying] = useState<boolean>(false)
  const [compareCity, setCompareCity] = useState<CompareCityId>('london')
  const [nycUseTimetable, setNycUseTimetable] = useState<boolean>(false)
  const [selectedNycZone, setSelectedNycZone] = useState<number>(0)
  const [selectedDfwZone, setSelectedDfwZone] = useState<number>(0)
  const [selectedLonZone, setSelectedLonZone] = useState<number>(0)
  const [selectedZone, setSelectedZone] = useState<number>(0)
  const [odSource, setOdSource] = useState<'sim' | 'real'>('sim')
  const [arterialView, setArterialView] = useState<'corridors' | 'quadtree'>('corridors')
  const [devMaxDu, setDevMaxDu] = useState<number>(120)

  useEffect(() => {
    fetch('./la-data.json')
      .then((r) => {
        if (!r.ok) throw new Error(`HTTP ${r.status} loading la-data.json`)
        return r.json()
      })
      .then((json: ExplorerData) => {
        setData(json)
        let dtla = 0
        for (let i = 1; i < json.zones.length; i++) {
          if (json.zones[i].jobs > json.zones[dtla].jobs) dtla = i
        }
        setSelectedZone(dtla)
      })
      .catch((e) => setError(String(e)))

    fetch('./la-multimode.json')
      .then((r) => (r.ok ? r.json() : null))
      .then((json: MultiModeData | null) => { if (json) setMultiMode(json) })
      .catch(() => {})

    fetch('./la-growth.json')
      .then((r) => (r.ok ? r.json() : null))
      .then((json: GrowthData | null) => {
        if (json) {
          setGrowth(json)
          setGrowthSnapIdx(json.historical.snapshots.length - 1)
        }
      })
      .catch(() => {})

    fetch('./nyc-compare.json')
      .then((r) => (r.ok ? r.json() : null))
      .then((json: NycCompareData | null) => {
        if (json) {
          setNyc(json)
          let mid = 0
          for (let i = 1; i < json.zones.length; i++) {
            if (json.zones[i].jobs / Math.max(1, json.zones[i].blocks) > json.zones[mid].jobs / Math.max(1, json.zones[mid].blocks)) mid = i
          }
          setSelectedNycZone(mid)
        }
      })
      .catch(() => {})

    fetch('./dfw-compare.json')
      .then((r) => (r.ok ? r.json() : null))
      .then((json: NycCompareData | null) => {
        if (json) {
          setDfw(json)
          let cbd = 0
          for (let i = 1; i < json.zones.length; i++) {
            if (json.zones[i].jobs / Math.max(1, json.zones[i].blocks) > json.zones[cbd].jobs / Math.max(1, json.zones[cbd].blocks)) cbd = i
          }
          setSelectedDfwZone(cbd)
        }
      })
      .catch(() => {})

    fetch('./london-compare.json')
      .then((r) => (r.ok ? r.json() : null))
      .then((json: NycCompareData | null) => {
        if (json) {
          setLondon(json)
          let cbd = 0
          for (let i = 1; i < json.zones.length; i++) {
            if (json.zones[i].jobs / Math.max(1, json.zones[i].blocks) > json.zones[cbd].jobs / Math.max(1, json.zones[cbd].blocks)) cbd = i
          }
          setSelectedLonZone(cbd)
        }
      })
      .catch(() => {})
  }, [])

  const { run, snap, label: policyLabel } = growthFrame(growth, growthPolicy, growthSnapIdx)
  useEffect(() => {
    if (!isPlaying || !run || run.snapshots.length < 2) return
    const n = run.snapshots.length
    const stepMs = n > 30 ? 220 : 850
    const timer = window.setInterval(() => {
      setGrowthSnapIdx((prev) => (prev + 1) % n)
    }, stepMs)
    return () => window.clearInterval(timer)
  }, [isPlaying, run])

  const switchTab = (next: MainTab) => {
    setTab(next)
    if (next !== 'growth') setIsPlaying(false)
    if (next === 'transport' && !['traffic_vc', 'i405_diff', 'commute_origins', 'commute_dests'].includes(layer)) {
      setLayer('traffic_vc')
    } else if (next === 'housing' && !['nuisance', 'desirability', 'rent_pred', 'rent_real', 'rent_residual', 'rent_nocoast', 'cf_core_diff', 'cf_fringe_diff'].includes(layer)) {
      setLayer('rent_pred')
    } else if (next === 'developers') {
      setLayer('dev_rlv')
    } else if (next === 'multimode' && !layer.startsWith('mm_')) {
      setLayer('mm_car_own')
    } else if (next === 'growth' && !layer.startsWith('gr_')) {
      setLayer('gr_homes')
    } else if (next === 'compare') {
      setMmScenario('la2019')
      if (!compareLayers.has(layer)) {
        setLayer('mm_car_own')
      }
    }
  }

  // Compute clicked zone's OD comparison stats (Model vs Real LODES)
  const zoneOdStats = useMemo(() => {
    if (!data) return null
    const n = data.zones.length
    const z = selectedZone
    let simIn = 0, realIn = 0, minIn = 0
    let simOut = 0, realOut = 0, minOut = 0
    for (let i = 0; i < n; i++) {
      const si = data.simOd[i * n + z], ri = data.realOd[i * n + z]
      simIn += si; realIn += ri; minIn += Math.min(si, ri)
      const so = data.simOd[z * n + i], ro = data.realOd[z * n + i]
      simOut += so; realOut += ro; minOut += Math.min(so, ro)
    }
    return {
      simIn, realIn, cpcIn: (simIn + realIn) > 0 ? (2 * minIn) / (simIn + realIn) : 0,
      simOut, realOut, cpcOut: (simOut + realOut) > 0 ? (2 * minOut) / (simOut + realOut) : 0,
    }
  }, [data, selectedZone])

  if (error) {
    return (
      <div className="loading">
        <h2>Could not load LA dataset</h2>
        <p>{error}</p>
        <code>NetworkBench.exe --export-explorer tools/sim-explorer/public/la-data.json</code>
      </div>
    )
  }

  if (!data) {
    return <div className="loading">Loading Megablock LA 2019 simulation data…</div>
  }

  const options = tab === 'compare' ? LAYER_OPTIONS.filter(o => compareLayers.has(o.id)) : LAYER_OPTIONS
  const sel = data.zones[selectedZone] ?? data.zones[0]
  const growthZone = growth?.map1200To350[sel.id]
  const rentDiff = sel.realRentRm > 0 ? sel.rent - sel.realRentRm : 0

  return (
    <div className="app-shell">
      <header className="topbar">
        <div className="brand">
          <strong>Megablock</strong>
          {data.meta.engineVersion && <b className="badge">Engine {data.meta.engineVersion}</b>}
          <span>Simulation Model Cards</span>
        </div>
        <nav className="tabs">
          <button onClick={showLive}>Live Engine (4C)</button>
          {([
            ['overview', 'Overview & Scope'],
            ['transport', 'Card 1: Transport'],
            ['housing', 'Card 2: Housing & Wages'],
            ['developers', 'Card 3: Developers'],
            ['multimode', 'Card 4: Multi-Mode & Rail'],
            ['growth', 'Card 5: 1860→2020 Growth'],
            ['compare', 'Card 6: Cross-City'],
          ] as [MainTab, string][]).map(([id, label]) => (
            <button key={id} className={tab === id ? 'active' : ''} onClick={() => switchTab(id)}>
              {label}
            </button>
          ))}
        </nav>
      </header>

      <main className="split-main">
        <aside className="left-pane">
          <ModelCards
            tab={tab}
            data={data}
            multiMode={multiMode}
            mmScenario={mmScenario}
            onChangeMmScenario={setMmScenario}
            growth={growth}
            growthPolicy={growthPolicy}
            growthSnapIdx={growthSnapIdx}
            isPlaying={isPlaying}
            onChangeGrowthPolicy={setGrowthPolicy}
            onChangeGrowthSnap={(idx) => { setIsPlaying(false); setGrowthSnapIdx(idx) }}
            onTogglePlay={() => setIsPlaying((p) => !p)}
            nyc={nyc}
            dfw={dfw}
            london={london}
            compareCity={compareCity}
            nycUseTimetable={nycUseTimetable}
            onChangeCompareCity={setCompareCity}
            onToggleNycTimetable={() => setNycUseTimetable((v) => !v)}
            onJumpLayer={(l) => setLayer(l)}
          />
          {tab === 'developers' && (
            <div className="card">
              <h3>Interactive Developer Sandbox</h3>
              <DeveloperSandbox typologies={data.typologies} zone={sel} maxDu={devMaxDu} onChangeMaxDu={setDevMaxDu} />
            </div>
          )}
        </aside>

        <section className="right-pane">
          <div className="layer-bar">
            <label className="layer-picker">
              <span>Map layer:</span>
              <select value={layer} onChange={(e) => setLayer(e.target.value as MapLayer)}>
                {['Transport', 'Multi-Mode & Rail', 'Growth Time-Lapse', 'Commutes', 'Shopping', 'Housing', 'Counterfactuals', 'Developers'].filter(grp => options.some(o => o.group === grp)).map((grp) => (
                  <optgroup key={grp} label={grp}>
                    {options.filter((o) => o.group === grp).map((o) => (
                      <option key={o.id} value={o.id}>{o.label}</option>
                    ))}
                  </optgroup>
                ))}
              </select>
            </label>

            {layer.startsWith('gr_') && growth && (
              <div className="seg-toggle">
                {growthRuns(growth).map(({ id, label }) => (
                  <button key={id} className={growthPolicy === id ? 'active' : ''} onClick={() => setGrowthPolicy(id)}>{label}</button>
                ))}
                <button disabled={!run || run.snapshots.length < 2} onClick={() => setIsPlaying(p => !p)}>{isPlaying ? '⏸' : '▶'} {snap?.year}</button>
              </div>
            )}

            {tab === 'compare' && (
              <div className="seg-toggle" style={{ alignItems: 'center', gap: 5, padding: '2px 8px' }}>
                <button className={compareCity === 'dfw' ? 'active' : ''} onClick={() => setCompareCity('dfw')}>DFW</button>
                <button className={compareCity === 'la' ? 'active' : ''} onClick={() => setCompareCity('la')}>LA</button>
                <input
                  type="range"
                  min={0}
                  max={3}
                  step={1}
                  value={compareCity === 'dfw' ? 0 : compareCity === 'la' ? 1 : compareCity === 'london' ? 2 : 3}
                  onChange={(e) => {
                    const v = Number(e.target.value)
                    setCompareCity(v === 0 ? 'dfw' : v === 1 ? 'la' : v === 2 ? 'london' : 'nyc')
                  }}
                  style={{ width: 64, cursor: 'pointer' }}
                />
                <button className={compareCity === 'london' ? 'active' : ''} onClick={() => setCompareCity('london')}>LON</button>
                <button className={compareCity === 'nyc' ? 'active' : ''} onClick={() => setCompareCity('nyc')}>NYC</button>
              </div>
            )}

            {tab !== 'compare' && layer.startsWith('mm_') && layer !== 'mm_car_real' && layer !== 'mm_car_resid' && (
              <div className="seg-toggle">
                {(['la2019', 'highTransit', 'era1925', 'era1860'] as MultiModeScenarioId[]).map((sid) => (
                  <button key={sid} className={mmScenario === sid ? 'active' : ''} onClick={() => setMmScenario(sid)}>
                    {sid === 'la2019' ? 'LA 2019' : sid === 'highTransit' ? 'High-Transit' : sid === 'era1925' ? '1925' : '1860'}
                  </button>
                ))}
              </div>
            )}

            {(layer === 'traffic_vc' || layer === 'i405_diff') && (
              <div className="seg-toggle">
                <button className={arterialView === 'corridors' ? 'active' : ''} onClick={() => setArterialView('corridors')}>Map Corridors</button>
                <button className={arterialView === 'quadtree' ? 'active' : ''} onClick={() => setArterialView('quadtree')}>Quadtree Graph</button>
              </div>
            )}

            {(layer === 'commute_origins' || layer === 'commute_dests') && (
              <div className="seg-toggle">
                <button className={odSource === 'sim' ? 'active' : ''} onClick={() => setOdSource('sim')}>Our Model</button>
                <button className={odSource === 'real' ? 'active' : ''} onClick={() => setOdSource('real')}>Real LODES 2019</button>
              </div>
            )}

            {(tab !== 'compare' || compareCity === 'la') && <div className="quick-jump">
              <span className="muted">Jump:</span>
              {[
                ['DTLA', 102, 128],
                ['Westside', 84, 113],
                ['Compton', 88, 144],
                ['Malibu', 62, 115],
                ['Riverside', 165, 206],
              ].map(([name, bx, by]) => (
                <button
                  key={name as string}
                  onClick={() => {
                    let best = 0, bd = 1e9
                    data.zones.forEach((z, idx) => {
                      const d = Math.hypot(z.cx - (bx as number), z.cy - (by as number))
                      if (d < bd) { bd = d; best = idx }
                    })
                    setSelectedZone(best)
                  }}
                >
                  {name}
                </button>
              ))}
            </div>}
          </div>

          {tab === 'compare' && compareCity === 'dfw' && dfw ? (
            <NycMapCanvas
              nyc={dfw}
              cityKey="dfw"
              layer={layer}
              useTimetable={nycUseTimetable}
              arterialView={arterialView}
              selectedZone={selectedDfwZone}
              onSelectZone={setSelectedDfwZone}
            />
          ) : tab === 'compare' && compareCity === 'london' && london ? (
            <NycMapCanvas
              nyc={london}
              cityKey="london"
              layer={layer}
              useTimetable={nycUseTimetable}
              arterialView={arterialView}
              selectedZone={selectedLonZone}
              onSelectZone={setSelectedLonZone}
            />
          ) : tab === 'compare' && compareCity === 'nyc' && nyc ? (
            <NycMapCanvas
              nyc={nyc}
              cityKey="nyc"
              layer={layer}
              useTimetable={nycUseTimetable}
              arterialView={arterialView}
              selectedZone={selectedNycZone}
              onSelectZone={setSelectedNycZone}
            />
          ) : (
            <LaMapCanvas
              data={data}
              multiMode={multiMode}
              mmScenario={tab === 'compare' ? 'la2019' : mmScenario}
              growth={growth}
              growthPolicy={growthPolicy}
              growthSnapIdx={growthSnapIdx}
              layer={layer}
              selectedZone={selectedZone}
              odSource={odSource}
              arterialView={arterialView}
              devMaxDu={devMaxDu}
              onSelectZone={setSelectedZone}
            />
          )}

          {tab === 'compare' && ((compareCity === 'nyc' && nyc) || (compareCity === 'dfw' && dfw) || (compareCity === 'london' && london)) ? (() => {
            const activeCity = compareCity === 'dfw' ? dfw! : compareCity === 'london' ? london! : nyc!
            const activeTag = compareCity === 'dfw' ? 'DFW' : compareCity === 'london' ? 'London' : 'NYC'
            const currency = compareCity === 'london' ? '£' : '$'
            const nsel = activeCity.zones[compareCity === 'dfw' ? selectedDfwZone : compareCity === 'london' ? selectedLonZone : selectedNycZone] ?? activeCity.zones[0]
            return (
              <div className="inspector-drawer">
                <div className="drawer-head">
                  <div>
                    <strong>{activeTag} Zone #{nsel.id} · {nsel.region}</strong>
                    <span className="muted"> — {nsel.pumaName || `PUMA ${nsel.puma}`} ({nsel.blocks} blocks)</span>
                  </div>
                </div>
                <div className="drawer-metrics">
                  <div>
                    <span className="m-lbl">Homes / Jobs</span>
                    <b>{(nsel.homes / 1000).toFixed(1)}k / {(nsel.jobs / 1000).toFixed(1)}k</b>
                  </div>
                  <div>
                    <span className="m-lbl">Car Ownership (Model vs {compareCity === 'london' ? 'UK Census' : 'ACS'})</span>
                    <b>{nycUseTimetable ? nsel.carOwnB : nsel.carOwnA}% <span className="muted">vs</span> {nsel.realCarOwn}%</b>
                  </div>
                  <div>
                    <span className="m-lbl">Transit / Rail / Walk+Bike{nycUseTimetable && ' (last two strict)'}</span>
                    <b>{nycUseTimetable ? nsel.transitB : nsel.transitA}% / {nsel.railA}% / {nsel.walkBikeA}%</b>
                  </div>
                  <div>
                    <span className="m-lbl">Model vs {compareCity === 'london' ? 'VOA' : 'ACS'} Rent/Rm</span>
                    <b>{currency}{nsel.rent} <span className="muted">vs</span> {currency}{nsel.realRentRm}</b>
                  </div>
                  <EnvironmentReadout {...nsel} drawer />
                </div>
              </div>
            )
          })() : layer.startsWith('gr_') && snap && growthZone != null ? (
            <div className="inspector-drawer">
              <div className="drawer-head">
                <strong>{policyLabel} · {snap.year} · Growth zone #{growthZone} · {sel.basin}</strong>
              </div>
              <div className="drawer-metrics">
                <div>
                  <span className="m-lbl">Homes / Jobs</span>
                  <b>{snap.homes[growthZone].toLocaleString()} / {snap.jobs[growthZone].toLocaleString()}</b>
                </div>
                <div>
                  <span className="m-lbl">Rent per room</span>
                  <b>${snap.rents[growthZone]}/mo</b>
                </div>
                <div>
                  <span className="m-lbl">Car ownership / Transit share</span>
                  <b>{snap.carOwnZ[growthZone]}% / {snap.transitZ[growthZone]}%</b>
                </div>
                <EnvironmentReadout drawer nuisance={snap.nuisanceZ?.[growthZone]} desirability={snap.desirabilityZ?.[growthZone]} />
              </div>
            </div>
          ) : (
          <div className="inspector-drawer">
            <div className="drawer-head">
              <div>
                <strong>Zone #{sel.id} · {sel.basin}</strong>
                <span className="muted"> — {sel.pumaName || `PUMA ${sel.puma}`} ({sel.blocks} blocks, {sel.coastKm} km from coast)</span>
              </div>
              {tab !== 'compare' && <div className="drawer-actions">
                <button onClick={() => setLayer('commute_origins')}>Who works here?</button>
                <button onClick={() => setLayer('commute_dests')}>Where residents work</button>
              </div>}
            </div>

            <div className="drawer-metrics">
              <div>
                <span className="m-lbl">Residents / Homes / Jobs</span>
                <b>{(sel.residents / 1000).toFixed(1)}k / {(sel.homes / 1000).toFixed(1)}k / {(sel.jobs / 1000).toFixed(1)}k</b>
              </div>
              <div>
                <span className="m-lbl">Model vs Real ACS Rent/Rm</span>
                <b>
                  ${sel.rent} <span className="muted">vs</span> ${sel.realRentRm}{' '}
                  <span className={rentDiff > 80 ? 'neg' : rentDiff < -80 ? 'warn' : 'pos'}>
                    ({rentDiff >= 0 ? '+' : ''}{Math.round(rentDiff)})
                  </span>
                </b>
              </div>
              <div>
                <span className="m-lbl">Core / Fringe +500k Rent</span>
                <b>${sel.rentCore} / ${sel.rentFringe}</b>
              </div>
              <div>
                <span className="m-lbl">Rel Wage / Crowding / Occ</span>
                <b>{sel.wage.toFixed(2)}× / {sel.crowd.toFixed(2)} / {(sel.occ * 100).toFixed(0)}%</b>
              </div>
              <div>
                <span className="m-lbl">Work / Local Shopping Trip</span>
                <b>
                  {sel.commuteMin}m work · {sel.shopMin ?? '—'}m shop{' '}
                  <span className={sel.commuteClosedMin - sel.commuteMin > 2 ? 'neg' : 'muted'}>
                    (I-405: {sel.commuteClosedMin}m)
                  </span>
                </b>
              </div>
              <div>
                <span className="m-lbl">Commercial Footfall / OD vs LODES</span>
                <b>
                  {(sel.footfall ?? 0).toLocaleString()} shoppers
                  {zoneOdStats ? ` · OD ${(zoneOdStats.cpcIn * 100).toFixed(0)}%/${(zoneOdStats.cpcOut * 100).toFixed(0)}%` : ''}
                </b>
              </div>
              <EnvironmentReadout {...sel} drawer />
              {multiMode && multiMode.scenarios[mmScenario] && (
                <div>
                  <span className="m-lbl">Car Ownership ({multiMode.scenarios[mmScenario].shortName} vs Real ACS)</span>
                  <b>
                    {multiMode.scenarios[mmScenario].carOwn[sel.id]}% <span className="muted">vs</span>{' '}
                    {multiMode.realCarOwn[sel.id] || '—'}%{' '}
                    <span className="muted">· Transit {multiMode.scenarios[mmScenario].transitPct[sel.id]}% · Walk+Bike {multiMode.scenarios[mmScenario].walkBikePct[sel.id]}%</span>
                  </b>
                </div>
              )}
            </div>
          </div>
          )}
        </section>
      </main>
    </div>
  )
}
