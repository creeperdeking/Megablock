import { benchmark } from './cityForms.ts'
import type { FormRequest } from './cityForms.ts'

self.onmessage = ({ data }: MessageEvent<FormRequest>) => {
  self.postMessage(benchmark(data))
}
