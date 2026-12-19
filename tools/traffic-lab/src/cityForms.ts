import { convolution } from './formConvolution.ts'

export const forms = ['linear', 'circular', 'polycentric', 'monocentric', 'uniform'] as const
export type Form = typeof forms[number]
export type Settings = {
  side: number, speed: number, tau: number,
  rule: 'balanced' | 'surplus' | 'uncapped',
  settlement: 'fixed' | 'housing',
}
export type FormRequest = Settings & {
  km: number,
  layouts: Record<Form, { homes: number[][], jobs: number[][] }>,
}
export type Stats = {
  minutes: number, over45: number, population: number, access: number, noAccess: number,
  profile?: ReturnType<typeof downtownProfile>,
}
export type Results = {
  closed: Record<Form, Stats>, repeated: Record<Form, Stats>,
  continuous: { aligned: number, shifted: number },
}

const total = (a: Float64Array) => a.reduce((sum, v) => sum + v, 0)
function dot(a: Float64Array, b: Float64Array) {
  let sum = 0
  for (let i = 0; i < a.length; i++) sum += a[i] * b[i]
  return sum
}

// Inspect the closed downtown before and after the local housing cap. Each
// quantity is a share of the initial workforce, except for distances and times.
function downtownProfile(side: number, km: number, mirror: boolean, homes: Float64Array,
  demand: Float64Array | undefined, residents: Float64Array, counts: Float64Array,
  factors: Float64Array, weightedMinutes: Float64Array) {
  const initial = total(homes)
  const width = mirror ? side / 2 : side
  const offset = mirror ? 0 : side / 2
  const step = 10 * side / 256
  const bands = Array.from({ length: 5 }, (_, i) => ({
    from: i * step, capacity: 0, demand: 0, population: 0, minutes: 0,
  }))
  let within30 = 0
  for (let i = 0; i < homes.length; i++) {
    if (!homes[i]) continue
    // Mirrored fields start next to the centre. Full fields start at a corner.
    const r = km * Math.hypot(i % width + .5 - offset, Math.floor(i / width) + .5 - offset)
    const band = bands[Math.min(bands.length - 1, Math.floor(r / step))]
    band.capacity += homes[i] / initial
    if (demand) band.demand += homes[i] * demand[i] / initial
    band.population += residents[i] / initial
    band.minutes += factors[i] * weightedMinutes[i] / initial
    if (counts[i] >= .5) within30 += homes[i] / initial
  }
  for (const band of bands) if (band.population) band.minutes /= band.population
  return { within30, bands }
}

// Mirror studies/city_forms.py. Closed maps use zero padding. Repeated maps
// add each copy's own time and weight, including beyond the nearest tile.
function travel(stride: number, pitch: number, tau: number, repeated: boolean, city = 0) {
  // The large test maps have mirror symmetry on both axes. Solve a single
  // quadrant. The 64-block disc has asymmetric ties, so keep its full grid.
  const mirror = city >= 128
  const size = stride * stride / (mirror ? 4 : 1)
  const blank = () => new Float64Array(size)
  const kernel = () => new Float64Array(stride * stride)
  const weights = kernel(), minutes = kernel(), long = kernel(), nearby = kernel()
  const extent = Math.ceil(24 * tau / pitch)
  const start = repeated ? -extent : -stride / 2
  const end = repeated ? extent : stride / 2 - 1
  for (let dy = start; dy <= end; dy++) {
    const row = ((dy % stride + stride) % stride) * stride
    for (let dx = start; dx <= end; dx++) {
      const i = row + (dx % stride + stride) % stride
      const t = Math.sqrt(dx * dx + dy * dy) * pitch
      const w = Math.exp(-t / tau)
      weights[i] += w
      minutes[i] += t * w
      if (t > 45) long[i] += w
      if (t <= 30) nearby[i]++
    }
  }
  const fft = convolution(stride, mirror)
  for (const kernel of [weights, minutes, long, nearby]) fft.prepare(kernel)
  const access = (field: Float64Array, kernel = weights) => fft.apply(kernel, field, blank())

  // Factors a and b give trips a[i] * weight[i,j] * b[j]. Work in units
  // of initial housing, keeping job capacities unchanged after departures.
  function match(residents: Float64Array, jobs: Float64Array, ratio: number, balanced: boolean) {
    const a = blank(), b = jobs.slice(), sums = blank()
    const previous = jobs.slice()
    let steps = 0
    for (let pass = 0; pass < 1500; pass++) {
      fft.apply(weights, b, sums)
      for (let i = 0; i < size; i++) a[i] = residents[i] ? residents[i] / sums[i] : 0
      if (!Number.isFinite(ratio)) return { a, b }

      // Identical worker and job distributions admit symmetric factors.
      // Geometric averaging avoids slow alternating updates on large squares.
      const symmetric = balanced && residents === jobs
      if (!symmetric) fft.apply(weights, a, sums)
      // Accelerate slow vacancy updates by carrying the previous step
      // forward. Restart when the residual opposes the direction of travel.
      const momentum = balanced ? 0 : steps / (steps + 3)
      let error = 0, progress = 0
      for (let i = 0; i < size; i++) {
        if (!jobs[i]) continue
        const next = symmetric ? Math.sqrt(b[i] * a[i])
          : jobs[i] * (balanced ? ratio / sums[i] : Math.min(1, ratio / sums[i]))
        error = Math.max(error, Math.abs(next / b[i] - 1))
        const change = next - previous[i]
        progress += change * (next - b[i])
        previous[i] = next
        b[i] = Math.max(.5 * next, next + momentum * change)
      }
      if (error < 1e-8) return { a, b: previous }
      if (progress < 0) {
        b.set(previous)
        steps = 0
      } else steps++
    }
    throw new Error('Job allocation did not converge.')
  }

  function run(homes: Float64Array, jobs: Float64Array, options: Pick<Settings, 'rule' | 'settlement'>,
    inspectKm?: number) {
    const { rule, settlement } = options
    const initial = total(homes), positions = total(jobs)
    const ratio = rule === 'uncapped' ? Infinity : rule === 'surplus' ? 1.2 : 1
    if (jobs !== homes) {
      for (let i = 0; i < size; i++) jobs[i] *= initial / positions
    }
    let residents = homes
    let demand: Float64Array | undefined
    if (settlement === 'housing') {
      // At equal totals all jobs fill on the initial pass.
      let hires = jobs
      if (ratio !== 1) {
        const { a, b } = match(homes, jobs, ratio, false)
        hires = access(a)
        for (let i = 0; i < size; i++) hires[i] *= b[i]
      }
      const perHome = access(homes)
      for (let i = 0; i < size; i++) perHome[i] = jobs[i] ? hires[i] / perHome[i] : 0
      demand = access(perHome)
      residents = inspectKm ? demand.slice() : demand
      for (let i = 0; i < size; i++) residents[i] = homes[i] * Math.min(1, Math.max(0, residents[i]))
    }
    const population = total(residents)
    const { a, b } = match(residents, jobs, ratio, ratio === 1 && population >= initial * (1 - 1e-12))
    const counts = access(jobs, nearby)
    let none = 0
    for (let i = 0; i < size; i++) if (counts[i] < .5) none += residents[i]
    const weightedMinutes = access(b, minutes)
    const result: Stats = {
      minutes: dot(a, weightedMinutes) / population,
      over45: dot(a, access(b, long)) / population,
      population: population / initial,
      access: dot(residents, counts) / population / initial / (mirror ? 4 : 1),
      noAccess: none / population,
    }
    if (inspectKm) result.profile = downtownProfile(city, inspectKm, mirror, homes, demand,
      residents, counts, a, weightedMinutes)
    if (!Number.isFinite(result.minutes)) throw new Error('Invalid travel weights.')
    return result
  }

  function mask(spans: number[][]) {
    const field = new Float64Array(stride * stride)
    for (const [x, y, w, h] of spans) {
      for (let row = y; row < y + h; row++) field.fill(1, row * stride + x, row * stride + x + w)
    }
    if (!mirror) return field
    const quadrant = blank()
    for (let y = 0; y < city / 2; y++) {
      const start = (y + city / 2) * stride + city / 2
      quadrant.set(field.subarray(start, start + city / 2), y * stride / 2)
    }
    return quadrant
  }
  return { run, mask }
}

export function benchmark(request: FormRequest): Results {
  const { side, speed, tau, km, layouts } = request
  const pitch = km * 60 / speed
  const closed = {} as Record<Form, Stats>, repeated = {} as Record<Form, Stats>
  for (const repeat of [true, false]) {
    const full = travel(repeat ? side : 2 * side, pitch, tau, repeat, side)
    // The disc spans at most half the side. Its own empty margins already
    // prevent any wrapped displacement from beating the direct one.
    const disc = repeat ? full : travel(side, pitch, tau, false, side)
    for (const name of forms) {
      const model = name === 'linear' || name === 'uniform' ? full : disc
      const layout = layouts[name], homes = model.mask(layout.homes)
      const jobs = layout.jobs.length ? model.mask(layout.jobs) : homes
      const table = repeat ? repeated : closed
      table[name] = model.run(homes, jobs, request, !repeat && name === 'monocentric' ? km : undefined)
    }
  }

  // The checkerboard repeats every two 32-block districts.
  const region = travel(64, km * 60 / 35, tau, true)
  const homes = Float64Array.from({ length: 64 * 64 }, (_, i) =>
    (i % 64 < 32) === (i < 32 * 64) ? 1 : 9)
  const control = { ...request, rule: 'balanced', settlement: 'fixed' } as const
  const aligned = region.run(homes, homes, control).minutes
  const shifted = region.run(homes, homes.map(v => 10 - v), control).minutes
  return { closed, repeated, continuous: { aligned, shifted } }
}
