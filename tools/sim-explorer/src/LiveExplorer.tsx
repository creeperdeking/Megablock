import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { count, Inspector, PolicyPanel, Scorecard, standard } from './Diagnostics'
import { LiveMapCanvas } from './LiveMapCanvas'
import { EraCurvesView } from './EraCurvesView'
import { GrowthCharts } from './GrowthCharts'
import type {
  ApiEraCurvesDto, ApiGrowthResponse, ApiGrowthStartRequest, ApiGrowthStepRequest, ApiHealthDto,
  ApiMapSlotDto, ApiSolveRequest, ApiSolveResponse, ApiZoneDto, CityPolicy, GrowthPreset,
} from './liveTypes'

type Result = ApiSolveResponse
type Tab = 'Inspect' | 'Policy' | 'Growth' | 'Eras'
const presets = { historical_la:'Historical LA', historical_control:'Historical Control', sandbox:'Sandbox', transit_first:'Transit-First' }
const decades = Array.from({length:21},(_,i) => 1860+i*10)

async function request<T>(url: string, body?: object, signal?: AbortSignal): Promise<T> {
  const response = await fetch(url, body ? {
    method:'POST', headers:{ 'Content-Type':'application/json' }, body:JSON.stringify(body), signal,
  } : { signal, cache:'no-store' })
  if (!response.ok) throw Error((await response.json().catch(() => null))?.error || 'HTTP ' + response.status)
  return response.json()
}

export function LiveExplorer({ active, showCards }: { active: boolean; showCards: () => void }) {
  const [cache,setCache] = useState<Result>()
  const [cachedCurves,setCachedCurves] = useState<ApiEraCurvesDto>()
  const [curves,setCurves] = useState<ApiEraCurvesDto>()
  const [health,setHealth] = useState<ApiHealthDto>()
  const [maps,setMaps] = useState<ApiMapSlotDto[]>([])
  const [mapId,setMapId] = useState<string>()
  const [live,setLive] = useState<Result>()
  const data = live ?? cache
  const [tab,setTab] = useState<Tab>('Inspect')
  const [zone,setZone] = useState<ApiZoneDto>()
  const [baseline,setBaseline] = useState<Result>()
  const [target,setTarget] = useState<400 | 1200>(400)
  const [year,setYear] = useState(2019)
  const [override,setOverride] = useState(false)
  const [draft,setDraft] = useState<CityPolicy>()
  const policy = draft ?? data?.policy ?? standard
  const [preset,setPreset] = useState<GrowthPreset>('historical_la')
  const [growthMap,setGrowthMap] = useState('')
  const [growthZones,setGrowthZones] = useState(256)
  const [custom,setCustom] = useState(false)
  const [session,setSession] = useState<ApiGrowthResponse>()
  const snapshotCache = useRef(new Map<string, ApiSolveResponse>())
  const pendingSnapshots = useRef(new Map<string, Promise<ApiSolveResponse>>())
  const [playing,setPlaying] = useState(false)
  const [requestedYear,setRequestedYear] = useState<number>()
  const [pin,setPin] = useState<Pick<ApiGrowthResponse,'timeline'|'preset'>>()
  const [busy,setBusy] = useState('')
  const [error,setError] = useState('')
  const [refreshing,setRefreshing] = useState(true)
  const [cacheError,setCacheError] = useState(false)
  const [eraError,setEraError] = useState(false)
  const [running,setRunning] = useState(false)
  const [stopping,setStopping] = useState(false)
  const stop = useRef(false)
  const scroll = useRef<HTMLDivElement>(null)
  const select = useCallback((z?: ApiZoneDto) => {
    setZone(z)
    if (z) {
      setTab('Inspect')
      scroll.current?.scrollTo(0,0)
    }
  },[])
  const disabled = !health || !!busy || refreshing
  const activeSlot = maps.find(m => m.id === data?.mapId)
  const latest = session?.latest.year ?? 2060
  const snapshots = useMemo(() => session?.timeline
    .filter((t,i) => !i || t.year%10 === 0 || t.year === latest).map(t => t.year) ?? [],[session,latest])
  const snapshotIndex = snapshots.indexOf(requestedYear ?? data?.year ?? latest)
  const watching = active && tab === 'Growth' && !busy
  const era = curves ?? cachedCurves

  async function refresh(signal?: AbortSignal) {
    setRefreshing(true)
    setError('')
    try {
      const [info,slots] = await Promise.all([
        request<ApiHealthDto>('/api/health',undefined,signal), request<ApiMapSlotDto[]>('/api/maps',undefined,signal),
      ])
      if (signal?.aborted) return
      setHealth(info)
      setMaps(slots)
      setMapId(id => id === '' || slots.some(m => m.id === id) ? id : slots.find(m => m.name === 'Los Angeles 2019')?.id ?? '')
      setGrowthMap(id => slots.some(m => m.id === id) ? id : '')
      const next = await request<ApiEraCurvesDto>('/api/era-curves',undefined,signal).catch(() => undefined)
      if (!signal?.aborted) setCurves(next)
    } catch {
      if (!signal?.aborted) setHealth(undefined)
    } finally {
      if (!signal?.aborted) setRefreshing(false)
    }
  }

  useEffect(() => {
    const controller = new AbortController()
    const { signal } = controller
    request<Result>('./live-la2019.json',undefined,signal).then(setCache).catch(() => { if (!signal.aborted) setCacheError(true) })
    request<ApiEraCurvesDto>('./live-era-curves.json',undefined,signal).then(setCachedCurves).catch(() => { if (!signal.aborted) setEraError(true) })
    refresh(signal)
    return () => controller.abort()
  },[])

  async function run(label: string, operation: () => Promise<void>) {
    setPlaying(false)
    setRequestedYear(undefined)
    setBusy(label)
    setError('')
    try { await operation() }
    catch (e) {
      setError(e instanceof Error ? e.message : String(e))
      if (e instanceof TypeError || e instanceof SyntaxError) setHealth(undefined)
    } finally { setBusy('') }
  }

  function display(next: Result) {
    setLive(next)
    setZone(undefined)
  }
  function solve(withPolicy: boolean, nextMapId?: string, label = 'Solving…') {
    const chosen = nextMapId !== undefined ? nextMapId : mapId
    const useOverride = nextMapId === undefined && override
    const body: ApiSolveRequest = {
      mapId:chosen || undefined, useLiveCityJson:!chosen, targetZones:target,
      yearOverride:useOverride ? year : null, policy:withPolicy ? policy : undefined,
    }
    run(label,async () => {
      const result = await request<Result>('/api/solve',body)
      display(result)
      snapshotCache.current = new Map()
      setSession(undefined)
      setYear(result.year)
      if (nextMapId !== undefined) {
        setOverride(false)
        setDraft(undefined)
      } else if (withPolicy) {
        setDraft(current => current === policy ? undefined : current)
      }
      if (nextMapId === undefined) {
        setTab('Inspect')
        scroll.current?.scrollTo(0,0)
      }
    })
  }
  function switchMap(nextId: string) {
    setMapId(nextId)
    if (!health) return
    const name = maps.find(m => m.id === nextId)?.name ?? 'city.json'
    solve(false, nextId, 'Loading ' + name + '…')
  }
  function start() {
    const body: ApiGrowthStartRequest = {
      preset, mapId:growthMap || undefined, targetZones:growthZones,
      policy:custom ? { ...policy, transitStationUpzoning:preset === 'transit_first' || policy.transitStationUpzoning } : undefined,
    }
    run('Starting growth…',async () => {
      const response = await request<ApiGrowthResponse>('/api/growth/start',body)
      snapshotCache.current = new Map()
      record(response)
    })
  }
  function advance(until: number) {
    if (!session) return
    stop.current = false
    setRunning(true)
    run('Growing…',async () => {
      try {
        let current = latest
        // The server commits each request atomically. Stop between batches to keep the client in sync.
        while (!stop.current && current < until) {
          const turns = Math.min(5,Math.ceil((until-current)/2))
          const body: ApiGrowthStepRequest = { sessionId:session.sessionId, turns }
          setBusy('Growing from ' + current + ' to ' + until + '…')
          const response = await request<ApiGrowthResponse>('/api/growth/step',body)
          if (response.latest.year <= current) throw Error('Growth did not advance.')
          record(response,current)
          current = response.latest.year
        }
      } finally {
        setRunning(false)
        setStopping(false)
      }
    })
  }
  function record(response: ApiGrowthResponse, previous?: number) {
    const { sessionId, latest } = response
    // Intermediate non-decade endpoints expire when the next batch arrives.
    if (previous != null && previous !== response.timeline[0].year && previous % 10 !== 0) {
      snapshotCache.current.delete(`${sessionId}:${previous}`)
    }
    snapshotCache.current.set(`${sessionId}:${latest.year}`,latest)
    setSession(response)
    display(latest)
  }

  function loadSnapshot(sessionId: string, year: number) {
    const key = `${sessionId}:${year}`
    const cached = snapshotCache.current.get(key)
    if (cached) return Promise.resolve(cached)
    const pending = pendingSnapshots.current.get(key)
    if (pending) return pending
    const params = new URLSearchParams({ sessionId, year:String(year) })
    const cache = snapshotCache.current
    const result = request<Result>('/api/growth/snapshot?' + params)
      .then(frame => {
        cache.set(key,frame)
        return frame
      })
      .finally(() => pendingSnapshots.current.delete(key))
    pendingSnapshots.current.set(key,result)
    return result
  }

  // A step can cross a decade without returning its map. Warm those frames once.
  useEffect(() => {
    if (!session) return
    for (const year of snapshots) {
      if (!snapshotCache.current.has(`${session.sessionId}:${year}`)) {
        loadSnapshot(session.sessionId,year).catch(() => {}) // Retry on selection.
      }
    }
  },[session,snapshots])

  useEffect(() => {
    if (!watching || !session) {
      setPlaying(false)
      setRequestedYear(undefined)
      return
    }
    if (requestedYear == null) return
    let current = true
    loadSnapshot(session.sessionId,requestedYear).then(frame => {
      if (!current) return
      display(frame)
      setRequestedYear(undefined)
    }).catch(e => {
      if (!current) return
      setError(String(e))
      setPlaying(false)
      setRequestedYear(undefined)
    })
    return () => { current = false }
  },[watching,session,requestedYear])

  useEffect(() => {
    if (!playing || !watching) return
    if (snapshots.length < 2) {
      setPlaying(false)
      return
    }
    if (requestedYear != null) return
    const timer = window.setTimeout(() => {
      setRequestedYear(snapshots[(snapshotIndex + 1) % snapshots.length])
    },850)
    return () => window.clearTimeout(timer)
  },[playing,watching,requestedYear,snapshotIndex,snapshots])

  function snapshot(y: number) {
    setPlaying(false)
    setError('')
    setRequestedYear(y)
  }

  return <main className="workbench">
    <header>
      <div className="row spread mast">
        <div className="row">
          <strong className="wordmark">Megablock</strong>
          <span className={'status ' + (health ? 'up' : 'down')}>{health ? 'Live C# ' + health.engineVersion : refreshing ? 'Connecting…' : 'Cached Offline'}</span>
        </div>
        <nav className="row"><button aria-current="page">Live Engine (4C)</button>
          <button onClick={showCards}>Model Cards &amp; 4-City Benchmarks</button></nav>
      </div>
      <div className="row spread overview">
        <div className="row">
          <select aria-label="Map to solve" value={health ? mapId ?? '' : 'cache'} disabled={disabled}
            onChange={e => switchMap(e.target.value)}>
            {!health && <option value="cache">Los Angeles 2019</option>}
            {maps.map(m => <option key={m.id} value={m.id}>{m.name}</option>)}
            <option value="">Working city.json</option>
          </select>
          <button disabled={refreshing || !!busy} onClick={() => refresh()}>Refresh maps</button>
        </div>
        {data && <div className="metrics">
          {Object.entries({ Year:String(data.year), Pop:count(data.population), Homes:count(data.homes), Jobs:count(data.jobs), 'Built blocks':count(data.builtBlocks) })
            .map(([k,v]) => <div key={k}><small>{k}</small><strong>{v}</strong></div>)}
        </div>}
      </div>
    </header>
    <div className="workspace">
      <div className="map-column">
        {data ? <LiveMapCanvas data={data} baseline={baseline} selected={zone} onSelect={select} slot={activeSlot}/>
          : <div className="loading">{cacheError ? 'Cached map unavailable. Connect the API and solve.' : 'Loading LA 2019…'}</div>}
        <div className="map-footer row spread" aria-live="polite">
          {data && <span>{live ? session ? presets[session.preset] : 'Live solve' : 'Cached'} · {data.mapName} · {data.year}</span>}
          {busy ? <b>{stopping ? 'Stopping after this batch…' : busy}</b> : data && <span>{data.zones.length} zones · {count(data.solveMs)} ms · 768 m/block</span>}
        </div>
      </div>
      <aside>
        <nav>{(['Inspect','Policy','Growth','Eras'] as Tab[]).map(t =>
          <button key={t} aria-pressed={tab === t} onClick={() => { setTab(t); scroll.current?.scrollTo(0,0) }}>{t}</button>)}</nav>
        <div ref={scroll} className="diagnostics">
          {!health && !refreshing && <p className="notice">API offline. Run start.ps1 and refresh maps to reconnect.</p>}
          {error && <p role="alert">{error}</p>}
          {tab === 'Inspect' && <>
            {zone && <Inspector zone={zone} clear={() => select()}/>}
            <section>
              <div className="row spread">
                <label>Target zones<select value={target} onChange={e => setTarget(Number(e.target.value) as 400 | 1200)}>
                  <option value="400">400z Fast</option><option value="1200">1200z Full</option>
                </select></label>
                <button className="primary" disabled={disabled} onClick={() => solve(false)}>Solve</button>
              </div>
              <label><input type="checkbox" checked={override} onChange={e => setOverride(e.target.checked)}/>Year override {override && <b>{year}</b>}</label>
              {override && <input aria-label="Year override" type="range" min="1860" max="2060" value={year} onChange={e => setYear(Number(e.target.value))}/>}
              <p>Solve uses the selected map’s saved policy. Use Policy to test edits.{session && ' Solving ends the active growth run.'}</p>
              <div className="row">
                <button disabled={!data || !!busy} onClick={() => setBaseline(data)}>Pin Baseline</button>
                <button disabled={!baseline} onClick={() => setBaseline(undefined)}>Clear Baseline</button>
              </div>
            </section>
            {!zone && <Inspector clear={() => select()}/>}
            {data && <Scorecard data={data} base={baseline}/>}
          </>}
          {tab === 'Policy' && <PolicyPanel policy={policy} update={setDraft} disabled={disabled} solve={() => solve(true)}/>}
          {tab === 'Growth' && <>
            <section>
              <h2>Growth runner</h2>
              <fieldset disabled={disabled}>
                <label className="row spread">Preset
                  <select value={preset} onChange={e => setPreset(e.target.value as GrowthPreset)}>
                    {Object.entries(presets).map(([id,name]) => <option key={id} value={id}>{name}</option>)}
                  </select>
                </label>
                <label className="row spread">Start map
                  <select value={growthMap} onChange={e => setGrowthMap(e.target.value)}>
                    <option value="">Auto · LA 1860 or current</option>
                    {maps.map(m => <option key={m.id} value={m.id}>{m.name}</option>)}
                  </select>
                </label>
                <label className="row spread">Target zones
                  <select value={growthZones} onChange={e => setGrowthZones(Number(e.target.value))}>
                    {[128,256,400].map(v => <option key={v}>{v}</option>)}
                  </select>
                </label>
                <label><input type="checkbox" checked={custom} onChange={e => setCustom(e.target.checked)}/>Apply Policy tab settings at start</label>
                <div className="row">
                  <button className="primary" onClick={start}>Start</button>
                  {[2,10].map(n => <button key={n} disabled={latest >= 2060} onClick={() => advance(Math.min(2060,latest+n))}>+{n} yr</button>)}
                  {[2020,2060].map(y => <button key={y} disabled={latest >= y} onClick={() => advance(y)}>Run to {y}</button>)}
                </div>
              </fieldset>
              <div className="row">
                <button disabled={!running || stopping} onClick={() => { stop.current = true; setStopping(true) }}>Cancel</button>
                <button disabled={!session || !!busy} onClick={() => session && setPin({ timeline:session.timeline,preset:session.preset })}>Pin Run</button>
                <button disabled={!pin} onClick={() => setPin(undefined)}>Clear Pin</button>
              </div>
              {running && <p>{stopping ? 'Stopping after this batch…' : 'Cancel stops after the current batch of up to five turns.'}</p>}
              {pin && <p>Dashed · {presets[pin.preset]} through {pin.timeline.at(-1)?.year}</p>}
            </section>
            <section>
              <h2>Saved snapshots</h2>
              {session && <>
                <div className="row spread">
                  <button disabled={!!busy || snapshots.length < 2} onClick={() => {
                    setError('')
                    setPlaying(!playing)
                  }}>{playing ? '⏸ Pause' : '▶ Play'}</button>
                  <strong>{requestedYear != null ? 'Loading ' + requestedYear + '…' : data?.year}</strong>
                  <span>{presets[session.preset]} · latest {latest}</span>
                </div>
                <input aria-label="Saved snapshot year" type="range" min={0} max={Math.max(0,snapshots.length-1)}
                  value={Math.max(0,snapshotIndex)} aria-valuetext={String(snapshots[snapshotIndex])}
                  disabled={!!busy || snapshots.length < 2} onChange={e => snapshot(snapshots[Number(e.target.value)])}/>
              </>}
              <div className="years">{[...new Set([...decades,...snapshots])].sort((a,b) => a-b).map(y =>
                <button key={y} aria-pressed={!!session && y === data?.year} disabled={!!busy || !snapshots.includes(y)} onClick={() => snapshot(y)}>{y}</button>)}</div>
              <p>Choose a saved year or a gold chart dot to inspect the map. Stepping continues from the latest turn.</p>
            </section>
            {session && <GrowthCharts turns={session.timeline} pinned={pin?.timeline} activeYear={data!.year}
              snapshots={snapshots} onPick={busy ? undefined : snapshot}/>}
          </>}
          {tab === 'Eras' && (era ? <>
            {!curves && <p>Cached engine curves</p>}
            <EraCurvesView curves={era} activeYear={data?.year ?? year}/>
          </> : <p>{eraError ? 'Era curves unavailable.' : 'Loading curves…'}</p>)}
        </div>
      </aside>
    </div>
  </main>
}
