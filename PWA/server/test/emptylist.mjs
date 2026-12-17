// A provider that answers "[]" for a moment: the empty list must not stay for 12 hours nor wipe a good one.
// Run: node test/emptylist.mjs (in PWA/server).
import { spawn } from 'node:child_process'
import { createServer } from 'node:http'
import { mkdtempSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'

let movies = []
const provider = createServer((req, res) => {
  const action = new URL(req.url, 'http://x').searchParams.get('action')
  const body = { get_vod_streams: movies, get_vod_categories: [{ category_id: '1', category_name: 'Cat' }] }[action]
  res.end(JSON.stringify(body ?? { user_info: { auth: 1, status: 'Active' }, server_info: {} }))
}).listen(0)
const P = `http://localhost:${provider.address().port}`

const dir = mkdtempSync(join(tmpdir(), 'iptvision-test-'))
const port = 19000 + Math.floor(Math.random() * 1000)
const server = spawn(process.execPath, ['--disable-warning=ExperimentalWarning', join(import.meta.dirname, '..', 'src', 'main.ts')],
  { env: { ...process.env, DATA_DIR: dir, PORT: String(port) }, stdio: 'ignore' })
const B = `http://localhost:${port}`
for (let i = 0; i < 50; i++) { try { await fetch(B + '/api/session'); break } catch { await new Promise((r) => setTimeout(r, 100)) } }

let failed = false
const assert = (c, m) => { console.log(c ? 'ok  ' : 'FAIL', m); if (!c) failed = true }
const call = async (path, method = 'GET', body, tok) => {
  const r = await fetch(B + path, { method, headers: { 'Content-Type': 'application/json', ...(tok ? { Authorization: 'Bearer ' + tok } : {}) }, body: body ? JSON.stringify(body) : undefined })
  return [r.status, await r.json()]
}
const film = (id) => ({ stream_id: id, name: `Film ${id}`, category_id: '1' })
try {
  const [, u] = await call('/api/device/login', 'POST', { username: 'mario', password: 'secret12', register: true, device: 'test' })
  const t = u.token
  await call('/api/xtream', 'POST', { server: P, username: 'real', password: 'pw' }, t)
  let [, l] = await call('/api/lists/movies', 'GET', null, t); assert(l.items.length === 0, 'the empty answer arrives once')
  movies = [film(1), film(2)]
  ;[, l] = await call('/api/lists/movies', 'GET', null, t); assert(l.items.length === 2, 'the next request downloads again, not 12 hours later')
  movies = []
  ;[, l] = await call('/api/lists/movies?force=1', 'GET', null, t); assert(l.items.length === 2, 'an empty answer keeps the good list')
} finally {
  server.kill(); provider.close()
  await new Promise((r) => server.once('exit', r))
  rmSync(dir, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 })
}
process.exit(failed ? 1 : 0)
