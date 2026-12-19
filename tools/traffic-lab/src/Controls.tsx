import type { Geometry } from './model'
import { Icon } from './icons'

export function Movement({ geometry, setGeometry }: {
  geometry: Geometry, setGeometry: (geometry: Geometry) => void
}) {
  return <div className="modes" role="group" aria-label="Movement geometry">
    <button onClick={()=>setGeometry('direct')} aria-pressed={geometry==='direct'}><Icon name="direct" size={16}/>Direct</button>
    <button onClick={()=>setGeometry('grid')} aria-pressed={geometry==='grid'}><Icon name="grid" size={16}/>Street grid</button>
  </div>
}

export function Slider({ name, label, value, min, max, step = 1, unit, onChange }: {
  name: string, label: string, value: number, min: number, max: number, step?: number,
  unit: string, onChange: (value: number) => void
}) {
  const display = (step < 1 ? value.toFixed(2) : value) + unit
  return <div className="adjust">
    <div className="row"><label htmlFor={name}>{label}</label><output htmlFor={name}>{display}</output></div>
    <input id={name} type="range" min={min} max={max} value={value} step={step} aria-valuetext={display}
      style={{backgroundSize: (value-min)/(max-min)*100+'% 5px, 100% 5px'}}
      onChange={event => onChange(event.target.valueAsNumber)}/>
  </div>
}
