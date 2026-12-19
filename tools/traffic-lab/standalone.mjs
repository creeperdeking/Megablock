// Vite's normal build is served over HTTP. Inline the single entry and style
// sheet as well so the lab also works by double-clicking a local file.
import { readFile, writeFile } from 'node:fs/promises'

let page = await readFile('dist/index.html', 'utf8')
for (const tag of ['script', 'link']) {
  const asset = page.match(new RegExp('<' + tag + ' [^>]*(?:src|href)="\\./(assets/[^"]+)"[^>]*>(?:</script>)?'))
  if (!asset) throw new Error('Expected one bundled ' + tag)
  const text = await readFile('dist/' + asset[1], 'utf8')
  const inline = tag === 'link' ? '<style>' + text + '</style>'
    : '<script type="module">' + text.replaceAll('</script', '<\\/script') + '</script>'
  page = page.replace(asset[0], () => inline)
}
await writeFile('dist/traffic-lab.html', page)
