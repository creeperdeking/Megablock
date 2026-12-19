export function lerp(a: number, b: number, t: number) {
  return a + (b - a) * Math.max(0, Math.min(1, t))
}

export function rgb(r: number, g: number, b: number) {
  return `rgb(${Math.round(r)},${Math.round(g)},${Math.round(b)})`
}

// Smooth sequential ramp: cream -> amber -> orange -> crimson
export function warmRamp(t: number): string {
  const c = Math.max(0, Math.min(1, t))
  if (c < 0.35) {
    const k = c / 0.35
    return rgb(lerp(244, 253, k), lerp(241, 211, k), lerp(222, 118, k))
  }
  if (c < 0.7) {
    const k = (c - 0.35) / 0.35
    return rgb(lerp(253, 234, k), lerp(211, 108, k), lerp(118, 56, k))
  }
  const k = (c - 0.7) / 0.3
  return rgb(lerp(234, 145, k), lerp(108, 22, k), lerp(56, 38, k))
}

type Field = 'nuisance' | 'desirability'
type Values = Partial<Record<Field, number>>

function desirabilityRamp(value: number) {
  const t = value < 1 ? (1 - value) / 0.2 : (value - 1) / 0.25
  const [r, g, b] = value < 1 ? [181, 33, 75] : [0, 115, 110]
  return rgb(lerp(248, r, t), lerp(246, g, t), lerp(240, b, t))
}

export function environmentMap(field: Field, values: (number | undefined)[], context: string, wind?: string) {
  const pollution = field === 'nuisance'
  const name = pollution ? 'Pollution & Noise' : 'Desirability'
  const title = [context, name, pollution && wind].filter(Boolean).join(' · ')
  const ramp = pollution ? (v: number) => warmRamp(v / 0.25) : desirabilityRamp
  const stops = pollution ? [0, 0.05, 0.10, 0.15, 0.20, 0.25] : [0.8, 0.9, 1, 1.1, 1.25]
  const items = stops.map(v => ({
    color: ramp(v),
    label: pollution ? Math.round(v * 100) + '%' + (v === 0.25 ? '+' : '') : v.toFixed(2) + '×',
  }))
  const missing = '#b7bdc6'
  const zoneColors = values.map(v => v == null ? missing : ramp(v))
  if (values.every(v => v == null)) {
    return { zoneColors, legend: { title: title + ' · unavailable in this export', items: [] } }
  }
  if (values.some(v => v == null)) items.push({ color: missing, label: 'No data' })
  return { zoneColors, legend: { title, items } }
}

export function EnvironmentReadout({ nuisance, desirability, drawer }: Values & { drawer?: boolean }) {
  const metric = (name: string, value: string) => drawer
    ? <div><span className="m-lbl">{name}</span><b>{value}</b></div>
    : <span>{name} <b>{value}</b></span>
  return <>
    {nuisance != null && metric('Nuisance', (100 * nuisance).toFixed(1) + '%')}
    {desirability != null && metric('Desirability', desirability.toFixed(3) + '×')}
  </>
}
