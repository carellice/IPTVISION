// Direct streaming end to end: with the device's switch on, a stream is a redirect to the provider;
// off, it goes through the server as before. A fake provider answers the login and the stream.
// Run: node test/direct.mjs (in PWA/server).
import { spawn } from 'node:child_process'
import { createServer } from 'node:http'
import { mkdtempSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'

const provider = createServer((req, res) => {
  if (req.url.startsWith('/player_api.php')) { res.end(JSON.stringify({ user_info: { auth: 1, status: 'Active', exp_date: null }, server_info: {} })); return }
  res.writeHead(200, { 'Content-Type': 'video/mp2t' }); res.end('TS')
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
try {
  const [, u] = await call('/api/device/login', 'POST', { username: 'mario', password: 'secret12', register: true, device: 'test' })
  const t = u.token
  let [s] = await call('/api/xtream', 'POST', { server: P, username: 'real', password: 'pw' }, t); assert(s === 200, 'account saved')
  const stream = () => fetch(`${B}/live/mario/${t}/42.ts`, { redirect: 'manual' })
  let r = await stream(); assert(r.status === 200 && (await r.text()) === 'TS', 'off: through the server')
  let d; [s, d] = await call('/api/device/direct', 'POST', { direct: true }, t); assert(s === 200 && d.direct === true, 'switch on')
  r = await stream(); assert(r.status === 302 && r.headers.get('location') === `${P}/live/real/pw/42.ts`, 'on: redirect to the provider')
  ;[, d] = await call('/api/device/direct', 'POST', { direct: false }, t)
  r = await stream(); assert(r.status === 200, 'off again: through the server')
} finally {
  server.kill(); provider.close()
  await new Promise((r) => server.once('exit', r))
  rmSync(dir, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 })
}
process.exit(failed ? 1 : 0)
