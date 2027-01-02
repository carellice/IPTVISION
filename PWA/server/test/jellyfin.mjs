// Jellyfin end to end with a fake one: access checked and kept here (never given out), the same for every device
// of a profile and different for each profile, requests passed on with its token, dangerous ones stopped, films read through the server.
// Run: node test/jellyfin.mjs (in PWA/server).
import { spawn } from 'node:child_process'
import { createServer } from 'node:http'
import { mkdtempSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { allowed, candidates } from '../src/jellyfin.ts'

let failed = false
const assert = (c, m) => { console.log(c ? 'ok  ' : 'FAIL', m); if (!c) failed = true }

assert(candidates('192.168.1.10')[0] === 'http://192.168.1.10:8096', 'an IP alone gets the usual port')
assert(candidates(' https://tv.example.com/jellyfin/web/index.html#!/home.html ')[0] === 'https://tv.example.com/jellyfin', 'the address of the web page works too')
assert(candidates('casa:9000')[0] === 'http://casa:9000' && candidates('').length === 0, 'port given, nothing written')
assert(allowed('GET', '/Items') && allowed('GET', '/videos/ab-1/hls1/main/0.ts') && allowed('POST', '/Sessions/Playing/Progress') && allowed('DELETE', '/UserFavoriteItems/ab') && allowed('GET', '/DisplayPreferences/dvision') && allowed('POST', '/DisplayPreferences/dvision'), 'what the apps need passes')
assert(!allowed('DELETE', '/Items/ab') && !allowed('GET', '/Users') && !allowed('POST', '/System/Shutdown') && !allowed('GET', '/Items/../Users') && !allowed('GET', '/Items/%2e%2e/Users') && !allowed('PUT', '/Items/ab') && !allowed('POST', '/DisplayPreferences/usersettings') && !allowed('GET', '/DisplayPreferences/dvision/x'), 'the rest does not')

const TOKEN = 'jellyfintoken1234567890'
const LUCA = 'jellyfintoken0987654321'
const ID = '0123456789abcdef0123456789abcdef'
let version = '10.10.7'
let expired = false
const seen = []
const jf = createServer((req, res) => {
  const auth = req.headers.authorization ?? ''
  const url = new URL(req.url, 'http://x')
  seen.push({ method: req.method, path: url.pathname, search: url.search, auth, range: req.headers.range })
  const json = (o, s = 200) => { res.writeHead(s, { 'Content-Type': 'application/json' }); res.end(JSON.stringify(o)) }
  if (url.pathname === '/System/Info/Public') return json({ ProductName: 'Jellyfin Server', ServerName: 'Salotto', Version: version })
  if (url.pathname === '/Users/AuthenticateByName') {
    let body = ''
    req.on('data', (d) => { body += d }).on('end', () => { const b = JSON.parse(body); if (b.Pw === 'giusta') json(b.Username === 'luca' ? { User: { Id: 'u2', Name: 'luca' }, AccessToken: LUCA } : { User: { Id: 'u1', Name: b.Username }, AccessToken: TOKEN }); else json({}, 401) })
    return
  }
  if (expired || !(auth.includes(`Token="${TOKEN}"`) || auth.includes(`Token="${LUCA}"`) || url.searchParams.get('ApiKey') === TOKEN)) return json({}, 401)
  if (url.pathname === '/Users/Me') return json({ Id: 'u1', Name: 'anna' })
  if (url.pathname === `/Videos/${ID}/stream`) {
    res.writeHead(req.headers.range ? 206 : 200, { 'Content-Type': 'video/mp4', 'Content-Range': 'bytes 2-3/10', 'Content-Length': 2 }); res.end('CD'); return
  }
  if (url.pathname.endsWith('.m3u8')) { res.writeHead(200, { 'Content-Type': 'application/x-mpegURL' }); res.end(`#EXTM3U\nmain.m3u8?ApiKey=${TOKEN}`); return }
  if (url.pathname.includes('/Images/')) { res.writeHead(200, { 'Content-Type': 'image/jpeg' }); res.end('JPG'); return }
  json({ Items: [{ Id: ID }] })
}).listen(0)
const J = `http://127.0.0.1:${jf.address().port}`

const dir = mkdtempSync(join(tmpdir(), 'iptvision-test-'))
const port = 19000 + Math.floor(Math.random() * 1000)
const server = spawn(process.execPath, ['--disable-warning=ExperimentalWarning', join(import.meta.dirname, '..', 'src', 'main.ts')],
  { env: { ...process.env, DATA_DIR: dir, PORT: String(port) }, stdio: 'ignore' })
const B = `http://localhost:${port}`
for (let i = 0; i < 50; i++) { try { await fetch(B + '/api/session'); break } catch { await new Promise((r) => setTimeout(r, 100)) } }

const call = async (path, method = 'GET', body, tok) => {
  const r = await fetch(B + path, { method, headers: { 'Content-Type': 'application/json', ...(tok ? { Authorization: 'Bearer ' + tok } : {}) }, body: body ? JSON.stringify(body) : undefined })
  return [r.status, await r.json()]
}
const loggedOut = () => seen.filter((x) => x.path === '/Sessions/Logout').length
try {
  const tv = (await call('/api/device/login', 'POST', { username: 'mario', password: 'secret12', register: true, device: 'TV' }))[1].token
  const phone = (await call('/api/device/login', 'POST', { username: 'mario', password: 'secret12', device: 'Telefono' }))[1].token
  let [s, d] = await call('/api/state', 'GET', null, tv); assert(d.jellyfin === null, 'never set: null')
  const before = d.revision
  ;[s, d] = await call('/api/jellyfin', 'POST', { url: J, username: 'anna', password: 'no' }, tv); assert(s === 400 && /sbagliati/.test(d.error), 'wrong password')
  version = '10.8.13'
  ;[s, d] = await call('/api/jellyfin', 'POST', { url: J, username: 'anna', password: 'giusta' }, tv); assert(s === 400 && /10\.9/.test(d.error), 'too old')
  version = '10.10.7'
  ;[s, d] = await call('/api/jellyfin', 'POST', { url: `${B}`, username: 'anna', password: 'giusta' }, tv); assert(s === 400 && /non trovato/.test(d.error), 'not a Jellyfin')
  ;[s, d] = await call('/api/jellyfin', 'POST', { url: J + '/web/index.html', username: 'anna', password: 'giusta' }, tv)
  assert(s === 200 && d.jellyfin.serverName === 'Salotto' && d.jellyfin.userId === 'u1' && d.revision > before, 'connected from the TV')
  assert(!JSON.stringify(d).includes(TOKEN), 'the token stays on the server')
  ;[s, d] = await call(`/api/state?since=${before}`, 'GET', null, phone); assert(d.jellyfin?.username === 'anna', 'the phone has it too')

  ;[s, d] = await call(`/jellyfin/${phone}/Items?userId=u1`); const asked = seen.at(-1)
  assert(s === 200 && d.Items[0].Id === ID && asked.auth.includes(`Token="${TOKEN}"`) && asked.search === '?userId=u1', 'requests pass on with the token')
  await call(`/jellyfin/${tv}/Items`); assert(seen.at(-1).auth !== asked.auth, 'every device is a session of its own')
  ;[s] = await call('/jellyfin/-/Items'); assert(s === 401, 'nothing without a session')
  ;[s] = await call(`/jellyfin/${phone}/Items/${ID}`, 'DELETE'); assert(s === 403 && seen.at(-1).method !== 'DELETE', 'nobody deletes films from here')
  let r = await fetch(`${B}/jellyfin/${phone}/videos/${ID}/master.m3u8`); assert(!(await r.text()).includes(TOKEN), 'nor in the playlists')
  r = await fetch(`${B}/jellyfin/${phone}/Items/${ID}/Images/Primary`); assert(/max-age/.test(r.headers.get('cache-control')) && await r.text() === 'JPG', 'pictures stay in the cache')
  r = await fetch(`${B}/jellyfin/${phone}/Videos/${ID}/stream?static=true`, { headers: { Range: 'bytes=2-3' } })
  assert(r.status === 206 && r.headers.get('content-range') === 'bytes 2-3/10' && await r.text() === 'CD' && seen.at(-1).range === 'bytes=2-3', 'films can be seeked')
  r = await fetch(`${B}/api/raw/jellyfin/${ID}`, { headers: { Authorization: 'Bearer ' + phone, Range: 'bytes=2-3' } }); assert(r.status === 206 && await r.text() === 'CD', 'and read by the browser')
  expired = true
  ;[s, d] = await call(`/jellyfin/${phone}/Items`); assert(s === 409 && /scaduto/.test(d.error), 'access over: said, without leaving the server')
  expired = false

  // Every profile has its own: a new one starts without, and never sees the others'.
  ;[, d] = await call('/api/profiles', 'POST', { name: 'Luca' }, phone); const luca = d.profiles.at(-1).id
  ;[, d] = await call(`/api/profiles/${luca}/use`, 'POST', {}, phone); assert(d.state.jellyfin === false, 'a new profile starts without, and asks no app for its own')
  ;[s] = await call(`/jellyfin/${phone}/Items`); assert(s === 409, 'nor does it reach the one of the main profile')
  ;[s, d] = await call('/api/jellyfin', 'POST', { url: J, username: 'luca', password: 'giusta' }, phone); assert(s === 200 && d.jellyfin.userId === 'u2' && loggedOut() === 0, 'it connects its own user')
  await call(`/jellyfin/${phone}/Items`); assert(seen.at(-1).auth.includes(`Token="${LUCA}"`), 'and its requests go with that one')
  ;[, d] = await call('/api/state', 'GET', null, tv); await call(`/jellyfin/${tv}/Items`)
  assert(d.jellyfin?.userId === 'u1' && seen.at(-1).auth.includes(`Token="${TOKEN}"`), 'the main profile keeps its own')
  ;[, d] = await call('/api/profiles/0/use', 'POST', {}, phone); assert(d.state.jellyfin?.userId === 'u1', 'back to the main profile, its own again')
  await call(`/api/profiles/${luca}/use`, 'POST', {}, phone)
  ;[, d] = await call('/api/jellyfin', 'DELETE', null, phone); await new Promise((r) => setTimeout(r, 100))
  assert(d.jellyfin === false && loggedOut() === 1 && seen.at(-1).auth.includes(`Token="${LUCA}"`), 'removed only there, and signed out of that one only')
  ;[, d] = await call('/api/state', 'GET', null, tv); assert(d.jellyfin?.username === 'anna', 'the main profile is not touched')
  ;[s, d] = await call('/api/jellyfin', 'POST', { url: J, token: TOKEN }, phone); assert(s === 200 && d.jellyfin.username === 'anna', 'an app hands over its own access')
  await call('/api/jellyfin', 'DELETE', null, phone); assert(loggedOut() === 1, 'which stays valid for the app')
  ;[, d] = await call('/api/jellyfin', 'DELETE', null, tv); await new Promise((r) => setTimeout(r, 100)); assert(d.jellyfin === false && loggedOut() === 2, 'removed: signed out of Jellyfin too')
} finally {
  server.kill(); jf.closeAllConnections(); jf.close()
  await new Promise((r) => server.once('exit', r))
  rmSync(dir, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 })
}
process.exit(failed ? 1 : 0)
