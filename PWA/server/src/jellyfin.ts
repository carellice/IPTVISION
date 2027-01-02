import { createHash, randomUUID } from 'node:crypto'
import { readFileSync } from 'node:fs'
import type { IncomingMessage, ServerResponse } from 'node:http'
import { join } from 'node:path'
import { Readable } from 'node:stream'
import type { JellyfinAccount } from './db.ts'

// Jellyfin: the user's own media server. D Vision is only one of its clients: this server keeps the
// access (the token, never the password) and passes the requests of the browser and of the native apps on
// to it, so every device of the profile sees the same library, even away from home or over https.
// Positions, watched titles and favorites stay in Jellyfin.

const VERSION = JSON.parse(readFileSync(join(import.meta.dirname, '..', 'package.json'), 'utf8')).version as string

export class JellyfinError extends Error {}

const EXPIRED = 'Accesso a Jellyfin scaduto: ricollegalo dalle impostazioni.'

/** The name of the device never changes, or Jellyfin would rewrite its record at every request; the id tells the sessions apart. */
const authorization = (deviceId: string, token?: string) =>
  `MediaBrowser Client="D Vision", Device="D Vision", DeviceId="${deviceId}", Version="${VERSION}"${token ? `, Token="${token}"` : ''}`

/** What the user may have meant: "192.168.1.10", "casa.example.com/jellyfin", the address of the web page. */
export function candidates(input: string): string[] {
  const text = input.trim().replace(/[?#].*$/, '').replace(/\/web(\/.*)?$/i, '').replace(/\/+$/, '')
  if (!text) return []
  const scheme = /^https?:\/\//i.exec(text)?.[0].toLowerCase()
  const rest = text.slice(scheme?.length ?? 0)
  const [host, ...path] = rest.split('/')
  const tail = path.length ? '/' + path.join('/') : ''
  const port = /:\d+$/.test(host)
  const list = scheme
    ? [`${scheme}${rest}`, ...(port || scheme === 'https://' ? [] : [`http://${host}:8096${tail}`])]
    : port ? [`http://${rest}`, `https://${rest}`] : [`http://${host}:8096${tail}`, `https://${rest}`, `http://${rest}`]
  return list.filter((u) => URL.canParse(u))
}

type PublicInfo = { ProductName?: string; ServerName?: string; Version?: string }
type JellyfinUser = { Id: string; Name: string }

async function call<T>(url: string, init: RequestInit = {}): Promise<T> {
  let r: Response
  try {
    r = await fetch(url, { ...init, signal: AbortSignal.timeout(15_000) })
  } catch {
    throw new JellyfinError('Jellyfin non raggiungibile.')
  }
  if (r.status === 401) throw new JellyfinError(EXPIRED)
  if (!r.ok) throw new JellyfinError(`Jellyfin: errore ${r.status}.`)
  return (await r.json()) as T
}

/** The Jellyfin server at that address, with the address that really answers (after redirects). */
async function find(input: string): Promise<{ url: string; name: string }> {
  // All together, and the first of the list that answers wins.
  const tries = candidates(input).map(async (base) => {
    try {
      const r = await fetch(`${base}/System/Info/Public`, { signal: AbortSignal.timeout(6_000) })
      const info = (await r.json()) as PublicInfo
      return info.ProductName === 'Jellyfin Server' ? { info, url: r.url.replace(/\/System\/Info\/Public.*$/i, '') } : null
    } catch { return null }
  })
  for (const t of tries) {
    const hit = await t
    if (!hit) continue
    const [major, minor] = (hit.info.Version ?? '').split('.').map(Number)
    if (major < 10 || (major === 10 && minor < 9)) throw new JellyfinError(`Aggiorna Jellyfin: serve la versione 10.9 o successiva, lì c'è la ${hit.info.Version}.`)
    return { url: hit.url, name: hit.info.ServerName || 'Jellyfin' }
  }
  throw new JellyfinError(/^(https?:\/\/)?(localhost|127\.)/i.test(input.trim())
    ? 'Jellyfin non trovato: serve l\'indirizzo IP del computer dove gira, non "localhost".'
    : 'Jellyfin non trovato a questo indirizzo: controlla che sia acceso e che la porta sia giusta (di solito 8096).')
}

export type Login = { url?: string; username?: string; password?: string; token?: string }

/** Signs in with user and password, or takes over the access of a native app that had its own ("token"). */
export async function connect(input: Login): Promise<JellyfinAccount> {
  const username = String(input.username ?? '').trim()
  const token = String(input.token ?? '')
  if (!String(input.url ?? '').trim() || (!token && !username)) throw new JellyfinError('Inserisci indirizzo e nome utente di Jellyfin.')
  if (token && !/^[\w-]{8,128}$/.test(token)) throw new JellyfinError('Accesso non valido.')
  const { url, name } = await find(String(input.url))
  const headers = { 'Content-Type': 'application/json', Authorization: authorization(`dvision-${randomUUID()}`, token) }
  if (token) {
    const me = await call<JellyfinUser>(`${url}/Users/Me`, { headers })
    return { url, token, userId: me.Id, username: me.Name, serverName: name, shared: true }
  }
  const r = await call<{ User: JellyfinUser; AccessToken: string }>(`${url}/Users/AuthenticateByName`, {
    method: 'POST', headers, body: JSON.stringify({ Username: username, Pw: String(input.password ?? '') }),
  }).catch((e: Error) => { throw e.message === EXPIRED ? new JellyfinError('Nome utente o password di Jellyfin sbagliati.') : e })
  return { url, token: r.AccessToken, userId: r.User.Id, username: r.User.Name, serverName: name }
}

/** Ends the access on Jellyfin too; not the one shared by an app, which still uses it when it leaves this server. */
export function signOut(a: JellyfinAccount | null) {
  if (!a || a.shared) return
  fetch(`${a.url}/Sessions/Logout`, { method: 'POST', headers: { Authorization: authorization('dvision-server', a.token) }, signal: AbortSignal.timeout(10_000) })
    .then((r) => r.body?.cancel()).catch(() => { /* off: the token stays in its list of devices */ })
}

/** The file as it is, for ffmpeg and for the browser that can read it. */
export const sourceUrl = (a: JellyfinAccount, id: string) => `${a.url}/Videos/${id}/stream?static=true&ApiKey=${a.token}`

// What the apps need and nothing else: whoever uses the profile of another user of the house must not be
// able to delete films from the library or to touch the settings of Jellyfin.
const id = '[\\w-]+'
const ALLOWED: Record<string, RegExp> = {
  GET: /^\/((UserViews|Items|UserItems|Shows|Genres|Videos)(\/|$)|DisplayPreferences\/dvision$)/i,
  POST: new RegExp(`^/(Items/${id}/PlaybackInfo|DisplayPreferences/dvision|Sessions/Playing(/Progress|/Stopped)?|UserPlayedItems/${id}|UserFavoriteItems/${id})$`, 'i'),
  DELETE: new RegExp(`^/(UserPlayedItems/${id}|UserFavoriteItems/${id}|Videos/ActiveEncodings)$`, 'i'),
}
ALLOWED.HEAD = ALLOWED.GET

export const allowed = (method: string, path: string) => /^[\w./-]+$/.test(path) && !path.includes('..') && ALLOWED[method]?.test(path) === true

const fail = (res: ServerResponse, status: number, error: string) => {
  if (res.headersSent) { res.destroy(); return }
  res.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store' })
  res.end(JSON.stringify({ error }))
}

/** Passes one request on to Jellyfin; [owner] is the session of the device that asks. */
export async function proxy(req: IncomingMessage, res: ServerResponse, a: JellyfinAccount, owner: string, path: string, search: string, body?: Buffer) {
  const controller = new AbortController()
  const device = `dvision-${createHash('sha256').update(owner).digest('hex').slice(0, 24)}`
  // Not compressed: the length announced must be that of what goes out from here.
  const headers: Record<string, string> = { Authorization: authorization(device, a.token), 'Accept-Encoding': 'identity' }
  for (const h of ['range', 'if-range', 'if-none-match', 'accept', 'content-type']) {
    const v = req.headers[h]
    if (typeof v === 'string') headers[h] = v
  }
  // Only until the answer starts: the first piece of a conversion can take a while, a film lasts hours.
  const timer = setTimeout(() => controller.abort(), 60_000)
  res.on('close', () => controller.abort())
  let r: Response
  try {
    r = await fetch(a.url + path + search, { method: req.method, headers, body: body?.length ? new Uint8Array(body) : undefined, signal: controller.signal })
  } catch {
    fail(res, 502, 'Jellyfin non raggiungibile: controlla che sia acceso.')
    return
  } finally { clearTimeout(timer) }
  // Not 401: for the apps it means that the access to this server is over.
  if (r.status === 401) { await r.body?.cancel(); fail(res, 409, EXPIRED); return }
  const type = r.headers.get('content-type') ?? ''
  if (/mpegurl/i.test(type) || /\/PlaybackInfo$/i.test(path)) {
    // Playlists carry the token in their addresses: it stays here, the pieces come through this proxy anyway.
    const text = (await r.text()).replaceAll(a.token, '-')
    res.writeHead(r.status, { 'Content-Type': type, 'Cache-Control': 'no-store' })
    res.end(text)
    return
  }
  const out: Record<string, string> = { 'cache-control': r.ok && /\/Images\//i.test(path) ? 'private, max-age=604800' : 'no-store' }
  for (const h of ['content-type', 'content-length', 'content-range', 'accept-ranges', 'last-modified', 'etag']) {
    const v = r.headers.get(h)
    if (v) out[h] = v
  }
  res.writeHead(r.status, out)
  if (!r.body || req.method === 'HEAD') { res.end(); return }
  Readable.fromWeb(r.body as never).on('error', () => res.destroy()).pipe(res)
}
