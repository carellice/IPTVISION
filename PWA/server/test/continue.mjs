// "Continua a guardare" moves to the next episode at the closing credits, and a background refresh gets the
// new list instead of the server's old copy. Run: node test/continue.mjs (in PWA/server).
import { spawn } from 'node:child_process'
import { createServer } from 'node:http'
import { mkdtempSync, readdirSync, rmSync, utimesSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import { episodeAfter, episodeToResume, positionOp } from '../../shared/positions.ts'

let failed = false
const assert = (c, m) => { console.log(c ? 'ok  ' : 'FAIL', m); if (!c) failed = true }

const min = 60_000
assert(positionOp('e:1', 42.5 * min, 45 * min).op === 'watched', '45 minutes: over 2 and a half minutes from the end, with "Prossimo episodio" on screen')
assert(positionOp('e:1', 41 * min, 45 * min).op === 'position', '45 minutes: not over 4 minutes from the end')
assert(positionOp('e:1', 20 * min, 22 * min).op === 'position', '22 minutes: not over 2 minutes from the end')
assert(positionOp('e:1', 20.6 * min, 22 * min).op === 'watched', '22 minutes: over 84 seconds from the end')
assert(positionOp('m:1', 115 * min, 120 * min).op === 'watched', 'films as before: over at 95%')

const eps = ['1', '2', '3'].map((id) => ({ id }))
assert(episodeAfter(eps, '1', new Set(['e:1']))?.id === '2', 'the next episode')
assert(episodeAfter(eps, '1', new Set(['e:1', 'e:2']))?.id === '3', 'the ones already watched are skipped')
assert(episodeAfter(eps, '3', new Set(['e:3'])) === null, 'nothing after the last one')
assert(episodeAfter(eps, '9', new Set()) === null, 'an episode no longer in the list brings nothing back')

const resume = (last, ...seen) => episodeToResume(eps, last, new Set(seen))?.id
assert(resume(undefined) === '1' && resume(undefined, 'e:1', 'e:2') === '3', 'never opened: from the first one not marked as watched')
assert(resume('2') === '2' && resume('1', 'e:1', 'e:2') === '3', 'the last one opened, or the next to watch')
assert(resume('1', 'e:1', 'e:2', 'e:3') === '2' && resume('3', 'e:3') === '3' && resume(undefined, 'e:1', 'e:2', 'e:3') === '1', 'all watched: there is always one to play')
assert(episodeToResume([], undefined, new Set()) === null, 'no episodes')

let movies = [1]
const provider = createServer((req, res) => {
  const action = new URL(req.url, 'http://x').searchParams.get('action')
  const body = { get_vod_streams: movies.map((id) => ({ stream_id: id, name: `Film ${id}`, category_id: '1' })), get_vod_categories: [{ category_id: '1', category_name: 'Cat' }] }[action]
  res.end(JSON.stringify(body ?? { user_info: { auth: 1, status: 'Active' }, server_info: {} }))
}).listen(0)
const dir = mkdtempSync(join(tmpdir(), 'iptvision-test-'))
const port = 20000 + Math.floor(Math.random() * 1000)
const server = spawn(process.execPath, ['--disable-warning=ExperimentalWarning', join(import.meta.dirname, '..', 'src', 'main.ts')],
  { env: { ...process.env, DATA_DIR: dir, PORT: String(port) }, stdio: 'ignore' })
const B = `http://localhost:${port}`
for (let i = 0; i < 50; i++) { try { await fetch(B + '/api/session'); break } catch { await new Promise((r) => setTimeout(r, 100)) } }
const call = async (path, method = 'GET', body, tok) =>
  (await fetch(B + path, { method, headers: { 'Content-Type': 'application/json', ...(tok ? { Authorization: 'Bearer ' + tok } : {}) }, body: body ? JSON.stringify(body) : undefined })).json()
/** The server's copies become two hours old. */
const age = () => {
  const cache = join(dir, 'cache')
  const old = Date.now() / 1000 - 7200
  for (const a of readdirSync(cache)) for (const f of readdirSync(join(cache, a))) utimesSync(join(cache, a, f), old, old)
}
try {
  const { token: t } = await call('/api/device/login', 'POST', { username: 'mario', password: 'secret12', register: true, device: 'test' })
  const before = Date.now()
  let st = await call('/api/ops', 'POST', { ops: [{ op: 'lastEpisode', seriesId: 7, id: '2', u: 1000 }, { op: 'lastEpisode', seriesId: 8, id: '5' }, { op: 'lastEpisode', seriesId: 9, id: '6', u: before + 1e9 }] }, t)
  assert(st.lastEpisode['7'].u === 1000 && st.lastEpisode['8'].u >= before, 'a series that comes back keeps its time, one opened now is the latest')
  assert(st.lastEpisode['9'].u <= Date.now(), 'never in the future')

  await call('/api/xtream', 'POST', { server: `http://localhost:${provider.address().port}`, username: 'real', password: 'pw' }, t)
  const ids = (l) => l.items.map((x) => x[0]).join()
  const native = async (q) => (await call(`/player_api.php?username=mario&password=${t}&action=get_vod_streams${q}`)).map((x) => x.stream_id).join()
  assert(ids(await call('/api/lists/movies', 'GET', null, t)) === '1', 'first list')
  movies = [1, 2]
  assert(ids(await call('/api/lists/movies?fresh=1', 'GET', null, t)) === '1', 'a recent copy is enough for a background refresh')
  age()
  assert(ids(await call('/api/lists/movies?fresh=1', 'GET', null, t)) === '1,2', 'browser: with an old copy it waits for the new list')
  movies = [1, 2, 3]
  age()
  assert(await native('&fresh=1') === '1,2,3', 'native apps: the same')
  movies = [1, 2, 3, 4]
  age()
  assert(await native('') === '1,2,3', 'without "fresh" the old copy answers at once')
} finally {
  server.kill(); provider.close()
  await new Promise((r) => server.once('exit', r))
  rmSync(dir, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 })
}
process.exit(failed ? 1 : 0)
