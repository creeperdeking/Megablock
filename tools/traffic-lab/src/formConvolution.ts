// All direct travel kernels are even along both axes. The real Hartley
// transform therefore diagonalises their convolution, just like the Fourier
// transform. Applying it twice in each direction scales by side².
function transform2d(side: number, mirror = false) {
  const reversed = new Int32Array(side)
  const order = new Int32Array(side)
  const plus = new Float64Array(side), minus = new Float64Array(side)
  const cos = new Float64Array(side)
  const sin = new Float64Array(side)
  for (let k = 0; k < side; k++) {
    reversed[k] = (reversed[k >> 1] >> 1) + (k & 1) * (side >> 1)
    cos[k] = Math.cos(2 * Math.PI * k / side)
    sin[k] = Math.sin(2 * Math.PI * k / side)
    // For a reflected half-row, use a cosine transform (DCT-II). Reorder
    // even samples then reversed odd samples and rotate the frequencies.
    order[k] = k < side / 2 ? 2 * k : 2 * (side - k) - 1
    const theta = Math.PI * k / (2 * side)
    plus[k] = Math.cos(theta) + Math.sin(theta)
    minus[k] = Math.cos(theta) - Math.sin(theta)
  }
  const line = new Float64Array(side)
  const scratch = new Float64Array(side * side)

  function rows(source: Float64Array, target: Float64Array, inverse: boolean) {
    for (let y = 0; y < side; y++) {
      const start = y * side
      if (!mirror) {
        for (let x = 0; x < side; x++) line[x] = source[start + reversed[x]]
      } else if (inverse) {
        line[0] = source[start]
        for (let x = 1; x < side; x++) line[reversed[x]] =
          minus[x] * source[start + x] + plus[x] * source[start + side - x]
      } else {
        for (let x = 0; x < side; x++) line[x] = source[start + order[reversed[x]]]
      }
      for (let half = 1; half < side; half *= 2) {
        const step = side / (2 * half)
        for (let i = 0; i < side; i += 2 * half) {
          const j = i + half
          const a = line[i], b = line[j]
          line[i] = a + b
          line[j] = a - b
          // Combine opposite frequencies together before overwriting either.
          for (let k = 1; k <= half / 2; k++) {
            const l = half - k
            const c = cos[k * step], s = sin[k * step]
            const p = line[i + k], q = line[i + l]
            const u = c * line[j + k] + s * line[j + l]
            const v = s * line[j + k] - c * line[j + l]
            line[i + k] = p + u
            line[j + k] = p - u
            line[i + l] = q + v
            line[j + l] = q - v
          }
        }
      }
      if (!mirror) {
        for (let x = 0; x < side; x++) target[x * side + y] = line[x]
      } else if (inverse) {
        for (let x = 0; x < side; x++) target[order[x] * side + y] = line[x]
      } else {
        target[y] = line[0]
        for (let x = 1; x < side; x++) target[x * side + y] =
          (minus[x] * line[x] + plus[x] * line[side - x]) / 2
      }
    }
  }

  return (field: Float64Array, inverse = false) => {
    rows(field, scratch, inverse)
    rows(scratch, field, inverse)
  }
}

export function convolution(stride: number, mirror: boolean) {
  const side = mirror ? stride / 2 : stride
  const transform = transform2d(side, mirror)
  const spectrum = mirror ? transform2d(stride) : transform
  return {
    prepare(kernel: Float64Array) {
      spectrum(kernel)
      for (let y = 0; y < side; y++) {
        for (let x = 0; x < side; x++) kernel[y * side + x] = kernel[y * stride + x] / (side * side)
      }
    },
    apply(kernel: Float64Array, field: Float64Array, out: Float64Array) {
      out.set(field)
      transform(out)
      for (let i = 0; i < out.length; i++) out[i] *= kernel[i]
      transform(out, true)
      return out
    },
  }
}
