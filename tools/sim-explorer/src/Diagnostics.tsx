import { tiers, type ApiSolveResponse, type ApiZoneDto, type CityPolicy } from './liveTypes'

export const count = (n: number) => Math.round(n).toLocaleString('en-US')
const percent = (n: number) => (n*100).toFixed(2) + '%'
const modes = ['Walk','Bike','Car','Bus','Urban rail','Commuter rail']
const colors = ['#52dccc','#a9dc77','#fbad65','#69afff','#b293ff','#ff86ab']
type Result = ApiSolveResponse

export function Scorecard({ data, base }: { data: Result; base?: Result }) {
  function row(name: string, read: (s: Result) => number | null | undefined, unit = '', digits = 0, color?: string) {
    const n = read(data)
    if (n == null) return null
    const old = base && read(base)
    const k = unit === '%' ? 100 : 1
    const d = old == null ? undefined : Number(((n-old)*k).toFixed(digits))
    const fmt = (v: number) => v.toLocaleString('en-US',{ minimumFractionDigits:digits, maximumFractionDigits:digits })
    return <tr key={name}>
      <td>{color && <i style={{background:color}}/>}{name}</td>
      <td>{fmt(n*k)}{unit}</td>
      {base && <td className={d == null || !d ? '' : d > 0 ? 'up' : 'down'}>
        {d == null ? '—' : (d>0 ? '+' : '') + fmt(d) + (unit === '%' ? ' pp' : '')}
      </td>}
    </tr>
  }
  const heading = (s: string) => <tr><th colSpan={base ? 3 : 2}>{s}</th></tr>
  return <section>
    <h2>Metro scorecard</h2>
    {base && <p>Δ vs {base.mapName} · {base.year} · {base.zones.length} zones<br/>
      <span className="up">Increase</span> / <span className="down">Decrease</span> · pp = percentage points</p>}
    <table><thead><tr><th>Metric</th><th>Current</th>{base && <th>Δ</th>}</tr></thead>
      <tbody>
        {row('Commute',s => s.meanCommuteMin,' min',2)}
        {row('Distance',s => s.meanCommuteKm,' km',2)}
        {row('Car ownership',s => s.metroCarOwnership,'%',2)}
        {row('Rent · $/room/mo',s => s.meanRent,'',2)}
        {row('Welfare',s => s.meanWelfare,'',3)}
        {heading('Vehicle miles traveled')}
        {row('Highway',s => s.highwayVmtShare,'%',2)}
        {row('Arterial',s => s.arterialVmtShare,'%',2)}
        {row('Local',s => s.localVmtShare,'%',2)}
        {heading('Commute mode shares')}
        {modes.map((m,i) => row(m,s => s.modeShares[i],'%',2,colors[i]))}
        {heading('Auto exits · veh/h')}
        {row('1,800',s => s.exitCounts.cap1800)}
        {row('3,600',s => s.exitCounts.cap3600)}
        {row('Total exits',s => s.exitCounts.total)}
        {heading('Stations & depots')}
        {row('Commuter rail',s => s.stationCounts.commuter)}
        {row('Light rail',s => s.stationCounts.light)}
        {row('Metro',s => s.stationCounts.subway)}
        {row('Freight rail',s => s.stationCounts.freight)}
        {row('Rail depots',s => s.stationCounts.depots)}
        {data.pumaValidation && <>
          {heading('PUMA validation')}
          {row('Rent r',s => s.pumaValidation?.rentLogR,'',3)}
          {row('Val r',s => s.pumaValidation?.valLogR,'',3)}
          {row('Car r',s => s.pumaValidation?.carR,'',3)}
          {row('Car MAE',s => s.pumaValidation?.carMae,'%',2)}
          {row('Matched PUMAs',s => s.pumaValidation?.matchedPumas)}
        </>}
      </tbody>
    </table>
  </section>
}

export function Inspector({ zone:z, clear }: { zone?: ApiZoneDto; clear: () => void }) {
  if (!z) return <section><h2>Zone inspector</h2><p>Select a built block to inspect its zone.</p></section>
  const d = z.devDecision
  function fields(items: Record<string,string>) {
    return <div className="zone-grid">{Object.entries(items).map(([name,value]) =>
      <div key={name}><small>{name}</small><div>{value}</div></div>)}</div>
  }
  return <section>
    <div className="row spread"><h2>Zone #{z.id} · {z.blockCount} blocks</h2><button onClick={clear}>Clear</button></div>
    {fields({
      Population:count(z.residents), Homes:count(z.homes), Jobs:count(z.jobs),
      Office:count(z.office), Retail:count(z.commercial), Industry:count(z.industrial), Services:count(z.services),
      'Rent · $/rm/mo':z.rent.toFixed(2), 'Wage index':z.wage.toFixed(3), Occupancy:percent(z.occupancy),
      'Workers/home':z.workersPerHome.toFixed(2), 'Car ownership':percent(z.carOwnership),
      'Commute':z.commuteMin.toFixed(1)+' min', 'Freight access':z.freightAccess.toFixed(3), 'Airport access':z.airportAccess.toFixed(3),
    })}
    <h3>Commute mode shares</h3>
    <div className="mode-bar">{modes.map((m,i) => <span key={m} style={{width:percent(z.modeShares[i]),background:colors[i]}}/>)}</div>
    <div className="zone-grid">{modes.map((m,i) => <div key={m}><small><i style={{background:colors[i]}}/>{m}</small>{percent(z.modeShares[i])}</div>)}</div>
    <h3>Desirability breakdown</h3>
    {fields({
      Coast:percent(z.coastBonus), Hills:percent(z.hillBonus), 'Parks / green':percent(z.greeneryBonus),
      'Ind. nuisance':percent(-z.indPenalty), 'Hwy noise / exhaust':percent(-z.hwyPenalty),
      'Total desirability':z.desirability.toFixed(3),
    })}
    <h3>Developer decision</h3>
    <strong>{d.action} · {d.chosenTypology || 'No typology'}</strong>
    <p>RLV ${count(d.netLandValuePerHa)} vs hurdle ${count(d.existingValuePerHa)} /ha · {d.preferredDuPerHa} DU/ha</p>
    <p>{d.reason}</p>
  </section>
}

export const standard: CityPolicy = {
  bikeAccessShare:0.18, walkBonus:0, downtownParkingPenalty:0, destParkingCapPerKm2:5500, carCostOffset:0,
  busSpeedFactor:0.58, defaultResidentialTier:'Townhouse42', transitStationUpzoning:false, separateHeavyIndustry:false,
}
const transit: CityPolicy = {
  bikeAccessShare:0.50, walkBonus:0.65, downtownParkingPenalty:0.90, destParkingCapPerKm2:3500, carCostOffset:0.55,
  busSpeedFactor:0.72, defaultResidentialTier:'LowRise90', transitStationUpzoning:true, separateHeavyIndustry:true,
}
type NumericPolicy = { [K in keyof CityPolicy]: CityPolicy[K] extends number ? K : never }[keyof CityPolicy]
type PolicyProps = { policy: CityPolicy; update: (p: CityPolicy) => void; solve: () => void; disabled: boolean }
export function PolicyPanel({ policy, update, solve, disabled }: PolicyProps) {
  function slider(key: NumericPolicy, title: string, min: number, max: number, step: number, unit: string) {
    const factor = unit === '%' ? 100 : 1
    const n = policy[key]*factor
    return <label className="lever">
      <span className="row spread">{title}<b>{step < 1 ? n.toFixed(2) : count(n)}{unit}</b></span>
      <input type="range" min={min} max={max} step={step} value={n}
        onChange={e => update({ ...policy,[key]:Number(e.target.value)/factor })}/>
    </label>
  }
  return <>
    <section>
      <h2>Metropolitan policy</h2>
      <div className="row"><button onClick={() => update(standard)}>US Baseline</button>
        <button onClick={() => update(transit)}>European / Transit</button></div>
      <h3>Zoning rules</h3>
      <label className="row spread">Default residential tier · DU/ha
        <select value={policy.defaultResidentialTier} onChange={e => update({ ...policy,defaultResidentialTier:e.target.value as CityPolicy['defaultResidentialTier'] })}>
          {tiers.map(t => <option key={t} value={t}>{t.replace(/(\d+)/,' $1')}</option>)}
        </select>
      </label>
      <label><input type="checkbox" checked={policy.transitStationUpzoning}
        onChange={e => update({ ...policy,transitStationUpzoning:e.target.checked })}/>Upzone near transit stations</label>
      <label><input type="checkbox" checked={policy.separateHeavyIndustry}
        onChange={e => update({ ...policy,separateHeavyIndustry:e.target.checked })}/>Separate heavy industry</label>
    </section>
    <section>
      <h2>Transport</h2>
      {slider('bikeAccessShare','Bike access',0,100,1,'%')}
      {slider('walkBonus','Walking bonus',0,3,0.05,' pt')}
      {slider('downtownParkingPenalty','Downtown parking penalty',0,5,0.05,' pt')}
      {slider('destParkingCapPerKm2','Destination parking cap',100,30000,100,' cars/km²')}
      {slider('carCostOffset','Car ownership cost offset',-2,5,0.05,' pt')}
      {slider('busSpeedFactor','Bus speed relative to surface cars',10,150,1,'%')}
      <p>Bike access and bus speed shift the era curves relative to modern US levels.</p>
      <button className="primary" disabled={disabled} onClick={solve}>Solve with Policy</button>
      <p>Uses the target map and Inspect settings. Changes stay in memory and never overwrite Godot saves.</p>
    </section>
  </>
}
