// Playlists hold channels and episodes too, and what is marked by hand ("Visto", "Da vedere", "Da rivedere")
// goes through the operations there already were. Run: node test/playlists.mjs (in PWA/server).
import { spawn } from 'node:child_process'
import { mkdtempSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'

let failed = false
const assert = (c, m) => { console.log(c ? 'ok  ' : 'FAIL', m); if (!c) failed = true }

const dir = mkdtempSync(join(tmpdir(), 'iptvision-test-'))
const port = 21000 + Math.floor(Math.random() * 1000)
const server = spawn(process.execPath, ['--disable-warning=ExperimentalWarning', join(import.meta.dirname, '..', 'src', 'main.ts')],
  { env: { ...process.env, DATA_DIR: dir, PORT: String(port) }, stdio: 'ignore' })
const B = `http://localhost:${port}`
for (let i = 0; i < 50; i++) { try { await fetch(B + '/api/session'); break } catch { await new Promise((r) => setTimeout(r, 100)) } }
const call = async (path, method = 'GET', body, tok) =>
  (await fetch(B + path, { method, headers: { 'Content-Type': 'application/json', ...(tok ? { Authorization: 'Bearer ' + tok } : {}) }, body: body ? JSON.stringify(body) : undefined })).json()
try {
  const { token: t } = await call('/api/device/login', 'POST', { username: 'mario', password: 'secret12', register: true, device: 'test' })
  const ops = (...ops) => call('/api/ops', 'POST', { ops }, t)
  let st = await ops(
    { op: 'playlist', id: 'p-calcio', name: 'Calcio' },
    { op: 'playlistItem', id: 'p-calcio', key: 'c:12', on: true },
    { op: 'playlistItem', id: 'p-calcio', key: 'c:x', on: true },
    { op: 'playlist', id: 'p-rivedere', name: 'Da rivedere' },
    { op: 'playlistItem', id: 'p-rivedere', key: 'e:5', on: true },
    { op: 'playlistItem', id: 'p-rivedere', key: 'm:7', on: true },
    { op: 'myList', key: 'c:12', on: true },
    { op: 'watched', key: 'c:12' },
  )
  assert(st.playlistAny === true, 'the apps know that channels are accepted')
  assert(Object.keys(st.playlists['p-calcio'].items).join() === 'c:12', 'a playlist of channels, without what is not a channel')
  assert(Object.keys(st.playlists['p-rivedere'].items).sort().join() === 'e:5,m:7', '"Da rivedere" takes episodes too')
  assert(!('c:12' in st.myList) && !st.watched.includes('c:12'), 'a channel is not a title')

  st = await ops({ op: 'watched', key: 'e:5' })
  assert(st.watched.includes('e:5'), 'watched')
  st = await ops({ op: 'position', key: 'e:5', p: 0, d: 0 }, { op: 'forgetPosition', key: 'e:5' })
  assert(!st.watched.includes('e:5') && !('e:5' in st.positions), 'back to be watched, with no position left')

  st = await ops(...Array.from({ length: 1200 }, (_, i) => ({ op: 'watched', key: `e:${1000 + i}` })))
  assert(st.watched.length === 1200, 'a very long series, all watched at once')

  st = await call('/api/import-native', 'POST', { playlists: { 'p-tv': { name: 'TV', u: 1, items: { 'c:3': 1, 'c:4': 2 } } } }, t)
  st = await call('/api/state', 'GET', undefined, t)
  assert(Object.keys(st.playlists['p-tv'].items).join() === 'c:3,c:4', 'the playlists of channels an app already had')
} finally {
  server.kill()
  await new Promise((r) => server.once('exit', r))
  rmSync(dir, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 })
}
process.exit(failed ? 1 : 0)
