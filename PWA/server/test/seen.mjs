// "Visti": the groups of the page, and the server that keeps when a film was watched. Databases made before
// the date existed get it without losing anything. Run: node test/seen.mjs (in PWA/server).
import { spawn } from 'node:child_process'
import { mkdtempSync, rmSync } from 'node:fs'
import { DatabaseSync } from 'node:sqlite'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { seenGroups } from '../../shared/seen.ts'

let failed = false
const assert = (c, m) => { console.log(c ? 'ok  ' : 'FAIL', m); if (!c) failed = true }

const s = (name, at, year = null) => ({ title: name, name, at: at ? new Date(at).getTime() : 0, year })
const groups = seenGroups([s('Zeta', 0, '1999'), s('Alfa', '2026-11-03T21:00'), s('Beta', '2026-12-02T21:00'), s('Senza', 0), s('Gamma', '2026-12-30T21:00'), s('Eco', 0, '1994-05-01'), s('Delta', '2025-12-30T21:00'), s('Iota', 0, '2015')])
assert(groups.map((g) => `${g.name}: ${g.titles}`).join(' | ') ===
  'Dicembre 2026: Gamma,Beta | Novembre 2026: Alfa | Dicembre 2025: Delta | Visti in passato · Anni 2010: Iota | Visti in passato · Anni 1990: Eco,Zeta | Visti in passato · Senza anno: Senza',
'by month from the last one, then by decade what has no date')

const dir = mkdtempSync(join(tmpdir(), 'iptvision-test-'))
const port = 22000 + Math.floor(Math.random() * 1000)
const B = `http://localhost:${port}`
let server
const start = async () => {
  server = spawn(process.execPath, ['--disable-warning=ExperimentalWarning', join(import.meta.dirname, '..', 'src', 'main.ts')], { env: { ...process.env, DATA_DIR: dir, PORT: String(port) }, stdio: 'ignore' })
  for (let i = 0; i < 50; i++) { try { await fetch(B + '/api/session'); break } catch { await new Promise((r) => setTimeout(r, 100)) } }
}
const stop = async () => { server.kill(); await new Promise((r) => server.once('exit', r)) }
const call = async (path, method = 'GET', body, tok) =>
  (await fetch(B + path, { method, headers: { 'Content-Type': 'application/json', ...(tok ? { Authorization: 'Bearer ' + tok } : {}) }, body: body ? JSON.stringify(body) : undefined })).json()
try {
  await start()
  const { token: t } = await call('/api/device/login', 'POST', { username: 'mario', password: 'secret12', register: true, device: 'test' })
  const ops = (...ops) => call('/api/ops', 'POST', { ops }, t)
  const before = Date.now()
  let st = await ops({ op: 'watched', key: 'm:1' }, { op: 'watched', key: 'e:5' })
  const first = st.watchedAt['m:1']
  assert(first >= before && first <= Date.now() && !('e:5' in st.watchedAt), 'a film has its date, an episode does not need one')
  st = await ops({ op: 'watched', key: 'm:1' })
  assert(st.watchedAt['m:1'] === first, 'told twice, it keeps the first date')
  st = await ops({ op: 'position', key: 'm:1', p: 60000, d: 6000000 })
  assert(!('m:1' in st.watchedAt), 'being watched again')

  await call('/api/import-native', 'POST', { watched: ['m:2', 'm:3'], watchedAt: { 'm:2': 1700000000000, 'm:3': 'x', 'm:9': 5 } }, t)
  st = await call('/api/state', 'GET', undefined, t)
  assert(st.watchedAt['m:2'] === 1700000000000 && st.watched.includes('m:3') && !('m:3' in st.watchedAt) && !st.watched.includes('m:9'), 'the dates an app already had')

  await stop()
  const db = new DatabaseSync(join(dir, 'users', '1', 'iptvision.db'))
  db.exec('ALTER TABLE watched DROP COLUMN u')
  db.close()
  await start()
  st = await call('/api/state', 'GET', undefined, t)
  assert(st.watched.includes('m:2') && Object.keys(st.watchedAt).length === 0, 'a database of before: everything is still there, without dates')
  st = await ops({ op: 'watched', key: 'm:4' })
  assert(st.watchedAt['m:4'] > 0, 'and from now on the dates are kept')
} finally {
  await stop()
  rmSync(dir, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 })
}
process.exit(failed ? 1 : 0)
