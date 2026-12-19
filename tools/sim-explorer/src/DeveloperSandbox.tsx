import { useState } from 'react'
import type { BuildingTypology, ZoneRecord } from './types'

interface Props {
  typologies: BuildingTypology[]
  zone: ZoneRecord
  maxDu: number
  onChangeMaxDu: (v: number) => void
}

const CAP_RATE = 0.055
const VACANT_RESERVE = 400_000

export function DeveloperSandbox({ typologies, zone, maxDu, onChangeMaxDu }: Props) {
  const [minDu, setMinDu] = useState(0)
  const [existingNoi, setExistingNoi] = useState(0) // $/ha/yr
  const [demoCost, setDemoCost] = useState(2_000_000) // $/ha
  const [rentOverride, setRentOverride] = useState<number | null>(null)

  const rent = rentOverride ?? zone.rent
  const existingVal = existingNoi / CAP_RATE
  const hurdle = existingVal > 0 ? existingVal + demoCost : VACANT_RESERVE

  const rows = typologies.map((t) => {
    const rooms = t.DwellingsPerHa * t.RoomsPerDwelling
    const annualNoi = rooms * Math.max(0, 12 * rent - t.AnnualOpExPerRoom)
    const grossVal = annualNoi / CAP_RATE
    const buildCost = rooms * t.BuildCostPerRoom
    const rlv = grossVal - buildCost
    const permitted = t.DwellingsPerHa <= maxDu && t.DwellingsPerHa >= minDu
    return { t, rooms, grossVal, buildCost, rlv, permitted }
  })

  const bestAny = rows.reduce((a, b) => (b.rlv > a.rlv ? b : a), rows[0])
  const permittedRows = rows.filter((r) => r.permitted)
  const bestPerm = permittedRows.length ? permittedRows.reduce((a, b) => (b.rlv > a.rlv ? b : a), permittedRows[0]) : null

  let action: 'Build' | 'Redevelop' | 'Wait' = 'Wait'
  let reason = ''
  if (bestPerm && bestPerm.rlv > hurdle) {
    action = existingVal > 0 ? 'Redevelop' : 'Build'
    reason = `Residual land value ($${(bestPerm.rlv / 1e6).toFixed(2)}M/ha) beats hurdle ($${(hurdle / 1e6).toFixed(2)}M/ha).`
  } else if (bestAny.rlv <= VACANT_RESERVE) {
    reason = `Weak demand: rent $${rent.toFixed(0)}/rm/mo cannot cover construction cost (best RLV $${(bestAny.rlv / 1e6).toFixed(2)}M/ha).`
  } else if (!bestPerm || bestPerm.rlv <= VACANT_RESERVE) {
    reason = `Binding zoning (${minDu}–${maxDu} du/ha): site wants ${bestAny.t.Name} (${bestAny.t.DwellingsPerHa} du/ha).`
  } else {
    reason = `Redevelopment too costly: best permitted RLV ($${(bestPerm.rlv / 1e6).toFixed(2)}M/ha) <= existing value ($${(existingVal / 1e6).toFixed(2)}M) + demolition ($${(demoCost / 1e6).toFixed(2)}M/ha).`
  }

  return (
    <div className="dev-box">
      <div className="dev-presets">
        <span className="muted">Presets (3-station test):</span>
        <button onClick={() => { setRentOverride(null); onChangeMaxDu(120); setMinDu(0); setExistingNoi(0) }}>
          Use clicked zone (${zone.rent}/rm)
        </button>
        <button onClick={() => { setRentOverride(626); onChangeMaxDu(120); setMinDu(0); setExistingNoi(0) }}>
          Station 1: Vacant core
        </button>
        <button onClick={() => { setRentOverride(550); onChangeMaxDu(120); setMinDu(0); setExistingNoi(550_000); setDemoCost(2_000_000) }}>
          Station 2: Occupied workshops
        </button>
        <button onClick={() => { setRentOverride(215); onChangeMaxDu(120); setMinDu(0); setExistingNoi(0) }}>
          Station 3: Weak fringe
        </button>
      </div>

      <div className="sliders-grid">
        <label>
          <span>Rent ($/room/mo): <b>${rent.toFixed(0)}</b> {rentOverride === null ? `(Zone #${zone.id})` : '(preset)'}</span>
          <input type="range" min={160} max={780} step={5} value={rent} onChange={(e) => setRentOverride(+e.target.value)} />
        </label>
        <label>
          <span>Max zoning density: <b>{maxDu} du/ha</b></span>
          <input type="range" min={15} max={400} step={5} value={maxDu} onChange={(e) => onChangeMaxDu(+e.target.value)} />
        </label>
        <label>
          <span>Min zoning density: <b>{minDu} du/ha</b></span>
          <input type="range" min={0} max={200} step={10} value={minDu} onChange={(e) => setMinDu(+e.target.value)} />
        </label>
        <label>
          <span>Existing income ($/ha/yr): <b>${(existingNoi / 1000).toFixed(0)}k</b> (val ${(existingVal / 1e6).toFixed(1)}M)</span>
          <input type="range" min={0} max={1_200_000} step={50_000} value={existingNoi} onChange={(e) => setExistingNoi(+e.target.value)} />
        </label>
      </div>

      <div className={`verdict verdict-${action.toLowerCase()}`}>
        <div className="verdict-head">
          <span className="badge">{action}</span>
          <strong>{action === 'Wait' ? 'No project starts' : bestPerm?.t.Name}</strong>
          <span className="muted">Unconstrained preference: {bestAny.rlv > VACANT_RESERVE ? `${bestAny.t.Name} (${bestAny.t.DwellingsPerHa} du/ha)` : 'None'}</span>
        </div>
        <p>{reason}</p>
      </div>

      <table className="mini-table">
        <thead>
          <tr>
            <th>Typology</th>
            <th>du/ha</th>
            <th>Build $/rm</th>
            <th>Gross Val</th>
            <th>Build Cost</th>
            <th>RLV / ha</th>
            <th>Status</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((r) => {
            const isChosen = action !== 'Wait' && bestPerm?.t.Name === r.t.Name
            return (
              <tr key={r.t.Name} className={isChosen ? 'row-hi' : !r.permitted ? 'row-dim' : ''}>
                <td>{r.t.Name}</td>
                <td>{r.t.DwellingsPerHa}</td>
                <td>${(r.t.BuildCostPerRoom / 1000).toFixed(0)}k</td>
                <td>${(r.grossVal / 1e6).toFixed(1)}M</td>
                <td>${(r.buildCost / 1e6).toFixed(1)}M</td>
                <td className={r.rlv > hurdle ? 'pos' : 'neg'}>${(r.rlv / 1e6).toFixed(2)}M</td>
                <td>{!r.permitted ? 'Blocked' : isChosen ? 'Chosen' : r.rlv > hurdle ? 'Viable' : 'Below hurdle'}</td>
              </tr>
            )
          })}
        </tbody>
      </table>
    </div>
  )
}
