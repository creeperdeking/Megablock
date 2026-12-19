import { useMemo, useState } from 'react'
import { REAL_LA_CENSUS_POP_M, realLaPopAt } from './growth'
import type { GrowthPolicyId, GrowthRunData } from './types'

interface RunEntry {
  id: GrowthPolicyId
  label: string
  color: string
  run: GrowthRunData
}

interface Props {
  runs: RunEntry[]
  activePolicy: GrowthPolicyId
  activeYear: number
  onPickYear?: (snapIdx: number) => void
}

function fmtM(v: number, signed = false) {
  const sign = signed && v > 0 ? '+' : v < 0 ? '−' : ''
  const abs = Math.abs(v)
  return abs < 0.1 && abs > 0 ? `${sign}${(abs * 1000).toFixed(0)}k` : `${sign}${abs.toFixed(2)}M`
}

export function PopulationComparison({ runs, activePolicy, activeYear, onPickYear }: Props) {
  const [bottomMode, setBottomMode] = useState<'gap' | 'decadal'>('gap')
  const [hoverYear, setHoverYear] = useState<number | null>(null)

  const active = runs.find(r => r.id === activePolicy) ?? runs[0]

  const rows = useMemo(() => {
    const byYear = new Map(active.run.snapshots.map((s, idx) => [s.year, { popM: s.popM, idx }]))
    return REAL_LA_CENSUS_POP_M.map((c, i) => {
      const sim = byYear.get(c.year)
      const simPop = sim?.popM ?? null
      const gap = simPop != null ? simPop - c.popM : null
      const prevC = i > 0 ? REAL_LA_CENSUS_POP_M[i - 1].popM : null
      const prevS = i > 0 ? byYear.get(REAL_LA_CENSUS_POP_M[i - 1].year)?.popM ?? null : null
      return {
        year: c.year,
        realM: c.popM,
        simM: simPop,
        snapIdx: sim?.idx ?? -1,
        gapM: gap,
        pctDiff: gap != null && c.popM > 0 ? (gap / c.popM) * 100 : null,
        realDeltaM: prevC != null ? c.popM - prevC : 0,
        simDeltaM: prevS != null && simPop != null ? simPop - prevS : 0,
      }
    })
  }, [active])

  const summary = useMemo(() => {
    const valid = rows.filter(r => r.gapM != null)
    const mae = valid.reduce((s, r) => s + Math.abs(r.gapM!), 0) / Math.max(1, valid.length)
    let peakOver = valid[0], peakLag = valid[0]
    for (const r of valid) {
      if (r.gapM! > peakOver.gapM!) peakOver = r
      if (r.gapM! < peakLag.gapM!) peakLag = r
    }
    const end2020 = valid.find(r => r.year === 2020) ?? valid[valid.length - 1]
    return { mae, peakOver, peakLag, end2020 }
  }, [rows])

  const focusYear = hoverYear ?? activeYear
  const focus = useMemo(() => {
    const exact = rows.find(r => r.year === focusYear)
    if (exact) return exact
    const simPt = active.run.series.find(p => p.year === focusYear)
    const realM = realLaPopAt(focusYear) ?? rows[rows.length - 1].realM
    const simM = simPt?.popM ?? null
    const gapM = simM != null ? simM - realM : null
    return {
      year: focusYear,
      realM,
      simM,
      snapIdx: -1,
      gapM,
      pctDiff: gapM != null && realM > 0 ? (gapM / realM) * 100 : null,
      realDeltaM: 0,
      simDeltaM: 0,
    }
  }, [rows, active, focusYear])

  // Shared SVG coordinates
  const W = 520
  const padL = 44, padR = 14
  const plotW = W - padL - padR
  const xFor = (yr: number) => padL + ((yr - 1860) / 160) * plotW

  // Top chart: trajectories + shaded gap
  const H1 = 176, top1 = 14, bot1 = 22
  const innerH1 = H1 - top1 - bot1
  const maxPop = Math.max(
    20,
    ...rows.map(r => r.realM),
    ...runs.flatMap(r => r.run.snapshots.map(s => s.popM)),
  )
  const yMax1 = Math.ceil(maxPop / 5) * 5
  const yPop = (v: number) => top1 + innerH1 * (1 - Math.max(0, Math.min(1, v / yMax1)))

  const realLine = rows.map((r, i) => `${i === 0 ? 'M' : 'L'}${xFor(r.year).toFixed(1)},${yPop(r.realM).toFixed(1)}`).join(' ')
  const simSeriesPath = (run: GrowthRunData) =>
    run.series
      .filter(p => p.year >= 1860 && p.year <= 2020)
      .map((p, i) => `${i === 0 ? 'M' : 'L'}${xFor(p.year).toFixed(1)},${yPop(p.popM).toFixed(1)}`)
      .join(' ')

  // Shaded polygon segments between active sim and real census (colored by sign per decade trapezoid)
  const gapPolygons = useMemo(() => {
    const polys: { points: string; fill: string }[] = []
    for (let i = 1; i < rows.length; i++) {
      const a = rows[i - 1], b = rows[i]
      if (a.simM == null || b.simM == null) continue
      const ga = a.simM - a.realM, gb = b.simM - b.realM
      const xa = xFor(a.year), xb = xFor(b.year)
      if ((ga >= 0 && gb >= 0) || (ga <= 0 && gb <= 0)) {
        const fill = ga + gb >= 0 ? 'rgba(13, 148, 136, 0.20)' : 'rgba(220, 38, 38, 0.16)'
        polys.push({
          points: `${xa.toFixed(1)},${yPop(a.simM).toFixed(1)} ${xb.toFixed(1)},${yPop(b.simM).toFixed(1)} ${xb.toFixed(1)},${yPop(b.realM).toFixed(1)} ${xa.toFixed(1)},${yPop(a.realM).toFixed(1)}`,
          fill,
        })
      } else {
        // Crossing inside decade — split cleanly at zero crossing
        const t = Math.abs(ga) / (Math.abs(ga) + Math.abs(gb))
        const xc = xa + (xb - xa) * t
        const mc = a.realM + (b.realM - a.realM) * t
        const yc = yPop(mc)
        polys.push({
          points: `${xa.toFixed(1)},${yPop(a.simM).toFixed(1)} ${xc.toFixed(1)},${yc.toFixed(1)} ${xa.toFixed(1)},${yPop(a.realM).toFixed(1)}`,
          fill: ga > 0 ? 'rgba(13, 148, 136, 0.20)' : 'rgba(220, 38, 38, 0.16)',
        })
        polys.push({
          points: `${xc.toFixed(1)},${yc.toFixed(1)} ${xb.toFixed(1)},${yPop(b.simM).toFixed(1)} ${xb.toFixed(1)},${yPop(b.realM).toFixed(1)}`,
          fill: gb > 0 ? 'rgba(13, 148, 136, 0.20)' : 'rgba(220, 38, 38, 0.16)',
        })
      }
    }
    return polys
  }, [rows, yMax1])

  // Bottom chart: Gap (Sim - Real) OR Decadal Growth
  const H2 = 114, top2 = 14, bot2 = 22
  const innerH2 = H2 - top2 - bot2
  const maxAbsGap = Math.max(1.5, Math.ceil(Math.max(...rows.map(r => Math.abs(r.gapM ?? 0))) * 2) / 2)
  const yGap = (v: number) => top2 + innerH2 * (0.5 - (v / (2 * maxAbsGap)))
  const yZeroGap = yGap(0)

  const maxDelta = Math.max(3, Math.ceil(Math.max(...rows.map(r => Math.max(r.realDeltaM, r.simDeltaM)))))
  const yDelta = (v: number) => top2 + innerH2 * (1 - Math.max(0, Math.min(1, v / maxDelta)))

  const decades = [1860, 1880, 1900, 1920, 1940, 1960, 1980, 2000, 2020]
  const barStep = plotW / 16

  return (
    <section className="card">
      <div style={{ display: 'flex', alignItems: 'baseline', justifyContent: 'space-between', gap: 8, flexWrap: 'wrap' }}>
        <h3 style={{ marginBottom: 4 }}>Simulated vs. Real Greater LA Population (1860–2020)</h3>
        <div className="btn-row" style={{ margin: 0 }}>
          <button
            aria-pressed={bottomMode === 'gap'}
            style={bottomMode === 'gap' ? { background: '#1e293b', color: '#fff', borderColor: '#1e293b' } : undefined}
            onClick={() => setBottomMode('gap')}
          >
            Gap (Sim − Real)
          </button>
          <button
            aria-pressed={bottomMode === 'decadal'}
            style={bottomMode === 'decadal' ? { background: '#1e293b', color: '#fff', borderColor: '#1e293b' } : undefined}
            onClick={() => setBottomMode('decadal')}
          >
            Decadal Growth
          </button>
        </div>
      </div>

      <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', fontSize: 11, marginBottom: 6, color: '#334155' }}>
        <span><strong style={{ color: '#0f172a' }}>━●━ Real 5-County LA CSA</strong> (US Census)</span>
        <span><strong style={{ color: active.color }}>━━ {active.label}</strong> (active)</span>
        {runs.filter(r => r.id !== active.id).map(r => (
          <span key={r.id} style={{ opacity: 0.7 }}><strong style={{ color: r.color }}>┄ {r.label}</strong></span>
        ))}
        <span style={{ marginLeft: 'auto', color: '#64748b' }}>
          <span style={{ display: 'inline-block', width: 9, height: 9, background: 'rgba(13,148,136,0.35)', borderRadius: 2, marginRight: 3 }} />Sim ahead
          <span style={{ display: 'inline-block', width: 9, height: 9, background: 'rgba(220,38,38,0.30)', borderRadius: 2, marginLeft: 8, marginRight: 3 }} />Sim behind
        </span>
      </div>

      <div
        style={{
          display: 'flex',
          alignItems: 'center',
          justifyContent: 'space-between',
          gap: 10,
          flexWrap: 'wrap',
          background: '#f8f7f3',
          border: '1px solid #e2dfd7',
          borderRadius: 6,
          padding: '5px 9px',
          marginBottom: 6,
          fontSize: 12,
        }}
      >
        <strong>{focus.year}</strong>
        <span>Real Census: <strong>{fmtM(focus.realM)}</strong></span>
        <span style={{ color: active.color }}>{active.label}: <strong>{focus.simM != null ? fmtM(focus.simM) : '—'}</strong></span>
        <span style={{ fontWeight: 700, color: (focus.gapM ?? 0) >= 0 ? '#0f766e' : '#b91c1c' }}>
          Diff: {focus.gapM != null ? fmtM(focus.gapM, true) : '—'}
          {focus.pctDiff != null && focus.realM >= 0.1 ? ` (${focus.pctDiff >= 0 ? '+' : ''}${focus.pctDiff.toFixed(0)}%)` : ''}
        </span>
      </div>

      {/* Top Chart: Simulated vs Real Population Curves */}
      <svg
        viewBox={`0 0 ${W} ${H1}`}
        style={{ width: '100%', height: 'auto', display: 'block', background: '#faf9f5', border: '1px solid #e5e2d9', borderRadius: 6 }}
        onMouseLeave={() => setHoverYear(null)}
      >
        {[0, 0.25, 0.5, 0.75, 1].map(f => {
          const val = yMax1 * f
          const y = yPop(val)
          return (
            <g key={f}>
              <line x1={padL} x2={W - padR} y1={y} y2={y} stroke="#e7e4dc" strokeWidth={1} />
              <text x={padL - 5} y={y + 3.5} textAnchor="end" fontSize={9.5} fill="#64748b">
                {val.toFixed(0)}M
              </text>
            </g>
          )
        })}

        {gapPolygons.map((p, i) => <polygon key={i} points={p.points} fill={p.fill} />)}

        {/* Secondary scenario curves */}
        {runs.filter(r => r.id !== active.id).map(r => (
          <path key={r.id} d={simSeriesPath(r.run)} fill="none" stroke={r.color} strokeWidth={1.3} strokeDasharray="3 3" opacity={0.55} />
        ))}

        {/* Active scenario curve */}
        <path d={simSeriesPath(active.run)} fill="none" stroke={active.color} strokeWidth={2.4} />

        {/* Real 5-County Census curve */}
        <path d={realLine} fill="none" stroke="#0f172a" strokeWidth={2.1} strokeDasharray="5 3" />
        {rows.map(r => (
          <circle key={r.year} cx={xFor(r.year)} cy={yPop(r.realM)} r={r.year === focus.year ? 4 : 2.3} fill="#0f172a" />
        ))}
        {focus.simM != null && (
          <circle cx={xFor(focus.year)} cy={yPop(focus.simM)} r={4.2} fill={active.color} stroke="#fff" strokeWidth={1.3} />
        )}

        {/* Focus / active vertical rule */}
        <line x1={xFor(focus.year)} x2={xFor(focus.year)} y1={top1} y2={H1 - bot1} stroke="#64748b" strokeWidth={1} strokeDasharray="2 2" />

        {decades.map(yr => (
          <text key={yr} x={xFor(yr)} y={H1 - 6} textAnchor="middle" fontSize={9.5} fill="#64748b">{yr}</text>
        ))}

        {/* Invisible decade hit zones for hover + click-to-scrub */}
        {rows.map(r => (
          <rect
            key={r.year}
            x={xFor(r.year) - barStep / 2}
            y={top1}
            width={barStep}
            height={innerH1}
            fill="transparent"
            style={{ cursor: onPickYear && r.snapIdx >= 0 ? 'pointer' : 'crosshair' }}
            onMouseEnter={() => setHoverYear(r.year)}
            onClick={() => { if (onPickYear && r.snapIdx >= 0) onPickYear(r.snapIdx) }}
          />
        ))}
      </svg>

      {/* Bottom Chart: Diverging Gap (Sim - Real) OR Decadal Growth Bars */}
      <svg
        viewBox={`0 0 ${W} ${H2}`}
        style={{ width: '100%', height: 'auto', display: 'block', marginTop: 6, background: '#faf9f5', border: '1px solid #e5e2d9', borderRadius: 6 }}
        onMouseLeave={() => setHoverYear(null)}
      >
        {bottomMode === 'gap' ? (
          <>
            {[-maxAbsGap, -maxAbsGap / 2, 0, maxAbsGap / 2, maxAbsGap].map(v => {
              const y = yGap(v)
              return (
                <g key={v}>
                  <line x1={padL} x2={W - padR} y1={y} y2={y} stroke={v === 0 ? '#94a3b8' : '#ece9e1'} strokeWidth={v === 0 ? 1.2 : 1} />
                  {(v === 0 || Math.abs(v) === maxAbsGap) && (
                    <text x={padL - 5} y={y + 3.5} textAnchor="end" fontSize={9} fill="#64748b">
                      {v === 0 ? '0' : `${v > 0 ? '+' : '−'}${Math.abs(v).toFixed(1)}M`}
                    </text>
                  )}
                </g>
              )
            })}
            {rows.map(r => {
              if (r.gapM == null) return null
              const x = xFor(r.year)
              const y = yGap(r.gapM)
              const top = Math.min(y, yZeroGap)
              const h = Math.max(1.5, Math.abs(y - yZeroGap))
              const bw = Math.max(8, barStep * 0.56)
              const isFocus = r.year === focus.year
              const fill = r.gapM >= 0 ? (isFocus ? '#0f766e' : '#14b8a6') : (isFocus ? '#b91c1c' : '#ef4444')
              return (
                <g key={r.year}>
                  <rect
                    x={x - bw / 2}
                    y={top}
                    width={bw}
                    height={h}
                    rx={2}
                    fill={fill}
                    opacity={isFocus ? 1 : 0.82}
                    style={{ cursor: onPickYear && r.snapIdx >= 0 ? 'pointer' : 'crosshair' }}
                    onMouseEnter={() => setHoverYear(r.year)}
                    onClick={() => { if (onPickYear && r.snapIdx >= 0) onPickYear(r.snapIdx) }}
                  />
                </g>
              )
            })}
            <text x={padL + 4} y={top2 + 9} fontSize={9} fill="#0f766e">Sim − Real (M) · click any decade to jump map</text>
          </>
        ) : (
          <>
            {[0, maxDelta / 2, maxDelta].map(v => {
              const y = yDelta(v)
              return (
                <g key={v}>
                  <line x1={padL} x2={W - padR} y1={y} y2={y} stroke="#ece9e1" strokeWidth={1} />
                  <text x={padL - 5} y={y + 3.5} textAnchor="end" fontSize={9} fill="#64748b">
                    +{v.toFixed(1)}M
                  </text>
                </g>
              )
            })}
            {rows.slice(1).map(r => {
              const x = xFor(r.year)
              const bw = Math.max(4, barStep * 0.34)
              const isFocus = r.year === focus.year
              const yR = yDelta(r.realDeltaM), yS = yDelta(r.simDeltaM), yB = yDelta(0)
              return (
                <g
                  key={r.year}
                  style={{ cursor: onPickYear && r.snapIdx >= 0 ? 'pointer' : 'crosshair' }}
                  onMouseEnter={() => setHoverYear(r.year)}
                  onClick={() => { if (onPickYear && r.snapIdx >= 0) onPickYear(r.snapIdx) }}
                >
                  <rect x={x - bw - 1} y={yR} width={bw} height={Math.max(1, yB - yR)} rx={1.5} fill="#0f172a" opacity={isFocus ? 1 : 0.72} />
                  <rect x={x + 1} y={yS} width={bw} height={Math.max(1, yB - yS)} rx={1.5} fill={active.color} opacity={isFocus ? 1 : 0.82} />
                </g>
              )
            })}
            <text x={padL + 4} y={top2 + 9} fontSize={9} fill="#475569">
              Added residents per decade · Dark = Real Census, Colored = {active.label}
            </text>
          </>
        )}

        <line x1={xFor(focus.year)} x2={xFor(focus.year)} y1={top2} y2={H2 - bot2} stroke="#64748b" strokeWidth={1} strokeDasharray="2 2" />
        {decades.map(yr => (
          <text key={yr} x={xFor(yr)} y={H2 - 6} textAnchor="middle" fontSize={9.5} fill="#64748b">{yr}</text>
        ))}
      </svg>

      <div className="kpi-row" style={{ marginTop: 8 }}>
        <div className="kpi">
          <div className="kpi-val">{summary.end2020?.gapM != null ? fmtM(summary.end2020.gapM, true) : '—'}</div>
          <div className="kpi-lbl">2020 Error</div>
          <div className="kpi-sub">
            {summary.end2020?.pctDiff != null ? `${summary.end2020.pctDiff >= 0 ? '+' : ''}${summary.end2020.pctDiff.toFixed(1)}% vs 18.65M` : '—'}
          </div>
        </div>
        <div className="kpi">
          <div className="kpi-val">{summary.mae.toFixed(2)}M</div>
          <div className="kpi-lbl">Mean Abs Gap</div>
          <div className="kpi-sub">Across 17 decades</div>
        </div>
        <div className="kpi">
          <div className="kpi-val">{summary.peakOver?.gapM != null ? fmtM(summary.peakOver.gapM, true) : '—'}</div>
          <div className="kpi-lbl">Peak Overshoot</div>
          <div className="kpi-sub">Year {summary.peakOver?.year}</div>
        </div>
        <div className="kpi">
          <div className="kpi-val">{summary.peakLag?.gapM != null ? fmtM(summary.peakLag.gapM, true) : '—'}</div>
          <div className="kpi-lbl">Peak Postwar Lag</div>
          <div className="kpi-sub">Year {summary.peakLag?.year}</div>
        </div>
      </div>

      <p className="note" style={{ marginBottom: 0 }}>
        <strong>Reading the curve:</strong> Real 5-County Greater LA (LA + Orange + Riverside + San Bernardino + Ventura, U.S. Decennial Census)
        grew slower before 1920 (pre-aqueduct water &amp; isolation), then exploded during the 1920s oil/Hollywood boom and 1950s–1960s postwar aerospace surge (+2.82M in the 1950s alone),
        before slowing after 1990 as real zoning and coastal scarcity bound. Engine 4C grows smoothly from 1860 without exogenous macro booms and converges to within{' '}
        <strong>{summary.end2020?.pctDiff != null ? `${Math.abs(summary.end2020.pctDiff).toFixed(1)}%` : '—'}</strong> of real 2020 Greater LA.
      </p>
    </section>
  )
}
