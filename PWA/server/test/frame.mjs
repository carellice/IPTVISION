// The picture shown while picking another point of a film: it comes as a JPEG of the right moment, and the IPTV
// server never sees two connections at once. Needs ffmpeg.
// Run: node test/frame.mjs (in PWA/server).
import { spawn, spawnSync } from 'node:child_process'
import { createServer } from 'node:http'
import { createReadStream, mkdtempSync, rmSync, statSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'

const dir = mkdtempSync(join(tmpdir(), 'iptvision-test-'))
const film = join(dir, 'film.mkv')
// Black for 30 seconds, then white; big enough for the conversion to still be reading it when the picture is asked.
if (spawnSync('ffmpeg', ['-v', 'error', '-f', 'lavfi', '-i', 'color=black:s=320x180:r=10:d=30', '-f', 'lavfi', '-i', 'color=white:s=320x180:r=10:d=30', '-filter_complex', '[0][1]concat,noise=alls=40:allf=t', '-c:v', 'libx264', '-preset', 'ultrafast', '-crf', '5', '-g', '20', film]).status !== 0) {
  console.log('skip: ffmpeg missing'); rmSync(dir, { recursive: true, force: true }); process.exit(0)
}
const size = statSync(film).size
let open = 0, most = 0
const provider = createServer((req, res) => {
  if (req.url.startsWith('/player_api.php')) { res.end(JSON.stringify({ user_info: { auth: 1, status: 'Active', exp_date: null }, server_info: {} })); return }
  // A client hanging up to read elsewhere is seen a moment later: only what overlaps for longer counts.
  open++
  const count = setTimeout(() => { most = Math.max(most, open) }, 300)
  res.on('close', () => { open--; clearTimeout(count) })
  const from = Number(/bytes=(\d+)/.exec(req.headers.range ?? '')?.[1] ?? 0)
  res.writeHead(from ? 206 : 200, { 'Content-Type': 'video/x-matroska', 'Accept-Ranges': 'bytes', 'Content-Length': size - from, ...(from ? { 'Content-Range': `bytes ${from}-${size - 1}/${size}` } : {}) })
  createReadStream(film, { start: from }).on('error', () => res.destroy()).pipe(res)
}).listen(0)
const P = `http://localhost:${provider.address().port}`

const port = 20000 + Math.floor(Math.random() * 1000)
const server = spawn(process.execPath, ['--disable-warning=ExperimentalWarning', join(import.meta.dirname, '..', 'src', 'main.ts')],
  { env: { ...process.env, DATA_DIR: dir, PORT: String(port) }, stdio: 'ignore' })
const B = `http://localhost:${port}`
for (let i = 0; i < 50; i++) { try { await fetch(B + '/api/session'); break } catch { await new Promise((r) => setTimeout(r, 100)) } }

let failed = false
const assert = (c, m) => { console.log(c ? 'ok  ' : 'FAIL', m); if (!c) failed = true }
const post = (path, body, tok) => fetch(B + path, { method: 'POST', headers: { 'Content-Type': 'application/json', ...(tok ? { Authorization: 'Bearer ' + tok } : {}) }, body: JSON.stringify(body) })
/** The average brightness of a JPEG, 0-255. */
const light = (jpeg) => spawnSync('ffmpeg', ['-v', 'error', '-i', 'pipe:0', '-vf', 'scale=1:1', '-pix_fmt', 'gray', '-f', 'rawvideo', 'pipe:1'], { input: jpeg }).stdout[0]
try {
  const { token } = await (await post('/api/device/login', { username: 'mario', password: 'secret12', register: true, device: 'test' })).json()
  await post('/api/xtream', { server: P, username: 'real', password: 'pw' }, token)
  const get = (path) => fetch(B + path, { headers: { Authorization: 'Bearer ' + token } })
  // A film being watched: the browser reads its start and waits.
  const watching = (await get('/api/play/movie/50?ext=mkv&start=0&audio=0')).body.getReader()
  await watching.read()
  assert(open === 1, 'watching takes one connection')
  for (const [at, dark] of [[10, true], [50, false]]) {
    const r = await get(`/api/frame/movie/50?ext=mkv&at=${at}`)
    const picture = Buffer.from(await r.arrayBuffer())
    assert(r.status === 200 && r.headers.get('content-type') === 'image/jpeg' && light(picture) < 128 === dark, `the picture at ${at} seconds`)
  }
  assert((await get('/api/frame/movie/50?ext=mkv&at=900')).status === 404, 'no picture past the end')
  assert(most <= 1, 'never two connections at once')
  await watching.cancel().catch(() => {})
  const hls = '/api/hls/movie/50?ext=mkv&start=0&audio=0&s='
  assert((await get(hls + 1)).status === 200, 'Safari watches')
  await get('/api/frame/movie/50?ext=mkv&at=10')
  assert((await get(hls + 1)).status === 404 && (await get(hls + 2)).status === 200, 'its closed stream does not start again by itself, a new one does')
} finally {
  server.kill(); provider.close(); provider.closeAllConnections()
  await new Promise((r) => server.once('exit', r))
  rmSync(dir, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 })
}
process.exit(failed ? 1 : 0)
