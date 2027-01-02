// TMDB (themoviedb.org): artwork, trends and genres for the "Film e serie" screen.
// The key is the account's (saved on the server, cached here); the catalog stays the provider's, TMDB only picks and dresses it.
import { useEffect, useState } from 'react'
import type { Movie, Series } from '../../../shared/model.ts'
import { type Entry, groupVariants, variantKey } from '../../../shared/text.ts'

const KEY = 'iptvision.tmdb'

let key = (() => { try { return localStorage.getItem(KEY) ?? '' } catch { return '' } })()

export const tmdbKey = () => key
export const hasTmdb = () => key !== ''

export function setTmdbKey(k: string) {
  key = k.trim()
  try { if (key) localStorage.setItem(KEY, key); else localStorage.removeItem(KEY) } catch { /* private mode */ }
  cache.clear()
}

// --- requests ----------------------------------------------------------------------------------------

// shortcut: answers cached in memory only (a reload asks again, ~60 requests), add IndexedDB if TMDB starts throttling.
const cache = new Map<string, Promise<unknown>>()

function request<T>(k: string, path: string, params: Record<string, string | number> = {}): Promise<T> {
  // v4 read access tokens are JWTs ("eyJ..."), v3 API keys are 32 hex characters.
  const bearer = k.startsWith('eyJ')
  const q = new URLSearchParams({ language: 'it-IT', ...Object.fromEntries(Object.entries(params).map(([a, b]) => [a, String(b)])) })
  if (!bearer) q.set('api_key', k)
  const url = `https://api.themoviedb.org/3/${path}?${q}`
  let p = cache.get(url) as Promise<T> | undefined
  if (!p) {
    p = slot(() => fetchJson<T>(url, bearer ? { Authorization: `Bearer ${k}` } : {}))
    p.catch(() => cache.delete(url))
    cache.set(url, p)
  }
  return p
}

async function fetchJson<T>(url: string, headers: Record<string, string>, tries = 3): Promise<T> {
  let r: Response
  try { r = await fetch(url, { headers, signal: AbortSignal.timeout(10_000) }) } catch { throw new Error('TMDB non raggiungibile.') }
  // Too many requests at once: wait as TMDB says (or a second) and try again.
  if (r.status === 429 && tries > 0) {
    await new Promise((ok) => setTimeout(ok, (Number(r.headers.get('Retry-After')) || 1) * 1000))
    return fetchJson(url, headers, tries - 1)
  }
  if (r.status === 401) throw new Error('Chiave TMDB non valida.')
  if (!r.ok) throw new Error(`TMDB: errore ${r.status}`)
  return r.json() as Promise<T>
}

// At most 6 requests at a time: the home asks ~60 lists and TMDB answers 429 to bursts.
let running = 0
const waiting: (() => void)[] = []
async function slot<T>(work: () => Promise<T>): Promise<T> {
  if (running >= 6) await new Promise<void>((ok) => waiting.push(ok))
  running++
  try { return await work() } finally {
    running--
    // The last asked first: after a fast scroll those are the cards on screen, the others went by.
    waiting.pop()?.()
  }
}

const get = <T>(path: string, params?: Record<string, string | number>) => request<T>(key, path, params)

/** Throws with the reason if the key doesn't work. */
export const checkKey = (k: string) => request(k.trim(), 'configuration').then(() => undefined)

/** The artwork of a Jellyfin title is on that server, in the size asked for. */
export const img = (path: string | null | undefined, size: 'w185' | 'w342' | 'w500' | 'w780' | 'w1280' | 'original' = 'w342') =>
  !path ? null : path.startsWith('/jellyfin/') ? `${path}&maxWidth=${size === 'original' ? 1920 : size.slice(1)}` : `https://image.tmdb.org/t/p/${size}${path}`

// --- titles --------------------------------------------------------------------------------------------

export type Kind = 'movie' | 'tv'

export type Tmdb = {
  id: number
  type: Kind
  title: string
  year: string | null
  overview: string
  poster: string | null
  backdrop: string | null
  vote: number
  genres?: string[]
  keys: string[]
  /** Already known, for the titles of Jellyfin: TMDB is not asked. */
  art?: Art
}

type Raw = {
  id: number; media_type?: string; title?: string; name?: string; original_title?: string; original_name?: string
  release_date?: string; first_air_date?: string; overview?: string; poster_path?: string | null; backdrop_path?: string | null; vote_average?: number; genre_ids?: number[]
}
type Page = { results: Raw[] }

const genreNames: Record<number, string> = {
  28: 'Azione', 12: 'Avventura', 16: 'Animazione', 35: 'Commedia', 80: 'Crime', 99: 'Documentario', 18: 'Dramma', 10751: 'Famiglia', 14: 'Fantasy',
  36: 'Storico', 27: 'Horror', 10402: 'Musica', 9648: 'Mistero', 10749: 'Romantico', 878: 'Fantascienza', 53: 'Thriller', 10752: 'Guerra', 37: 'Western',
  10759: 'Azione', 10762: 'Bambini', 10764: 'Reality', 10765: 'Fantascienza', 10766: 'Soap', 10767: 'Talk show', 10768: 'Politico',
}

/** Same title, whatever the panel added: language prefix, quality tags, year. */
export const matchKey = (name: string) => variantKey(name).replace(/\b(19|20)\d\d\b/g, ' ').replace(/\s+/g, ' ').trim()

function toTmdb(r: Raw, type?: Kind): Tmdb | null {
  const t: Kind | undefined = type ?? (r.media_type === 'movie' ? 'movie' : r.media_type === 'tv' ? 'tv' : undefined)
  if (!t) return null
  const title = r.title ?? r.name ?? ''
  const original = r.original_title ?? r.original_name ?? ''
  const date = r.release_date ?? r.first_air_date ?? ''
  return {
    id: r.id, type: t, title, year: date.slice(0, 4) || null, overview: r.overview ?? '',
    poster: r.poster_path ?? null, backdrop: r.backdrop_path ?? null, vote: r.vote_average ?? 0,
    genres: (r.genre_ids ?? []).map((g) => genreNames[g]).filter(Boolean).slice(0, 3),
    keys: [...new Set([matchKey(title), matchKey(original)].filter((k) => k !== ''))],
  }
}

// --- the catalog of the provider, findable by title -----------------------------------------------------

/** A title of the catalog with its TMDB card, when found. */
export type Title =
  | { kind: 'movie'; entry: Entry<Movie>; tmdb: Tmdb | null }
  | { kind: 'tv'; entry: Entry<Series>; tmdb: Tmdb | null }

export type CatalogIndex = { movies: Map<string, Entry<Movie>>; series: Map<string, Entry<Series>> }

export function indexCatalog(movies: Movie[], series: Series[]): CatalogIndex {
  const byKey = <T>(entries: Entry<T>[], name: (t: T) => string) => {
    const m = new Map<string, Entry<T>>()
    for (const e of entries) {
      const k = matchKey(name(e.item))
      if (k && !m.has(k)) m.set(k, e)
    }
    return m
  }
  return { movies: byKey(groupVariants(movies, (m) => m.name), (m) => m.name), series: byKey(groupVariants(series, (s) => s.name), (s) => s.name) }
}

/** Remakes share the title: the years must agree when both are known. */
function yearsClose(a: string | null, b: string | null) {
  const x = parseInt(a ?? '', 10)
  const y = parseInt(b ?? '', 10)
  return Number.isNaN(x) || Number.isNaN(y) || Math.abs(x - y) <= 1
}

export function findInCatalog(t: Tmdb, index: CatalogIndex): Title | null {
  for (const k of t.keys) {
    if (t.type === 'movie') {
      const e = index.movies.get(k)
      if (e && yearsClose(e.item.year, t.year)) return { kind: 'movie', entry: e, tmdb: t }
    } else {
      const e = index.series.get(k)
      if (e && yearsClose(e.item.year, t.year)) return { kind: 'tv', entry: e, tmdb: t }
    }
  }
  return null
}

// --- the rows of the home --------------------------------------------------------------------------------

/** A chart, or a collection (`isSaga`), which has artwork of its own. */
export type TmdbRow = { id: string; title: string; items: Tmdb[]; top?: boolean; poster?: string | null; backdrop?: string | null }

const SAGA = 'saga:'
/** The list of all the collections; one opened from there is "sagas/" and its id, and Back returns to the list. */
export const SAGAS = 'sagas'
/** Before the id of a collection opened from the search with the titles of Jellyfin. */
export const SAGA_JELLYFIN = `${SAGA}jellyfin/`
export const isSaga = (id: string | null | undefined) => id != null && (id.startsWith(SAGA) || id.startsWith(SAGAS))

type Source = [Kind, string, Record<string, string | number>?]

const pages = (s: Source, n: number): Source[] => Array.from({ length: n }, (_, i) => [s[0], s[1], { ...s[2], page: i + 1 }])

const discover = (type: Kind, genre: number): Source => [type, `discover/${type}`, {
  with_genres: genre, sort_by: 'popularity.desc', 'vote_count.gte': type === 'movie' ? 150 : 60,
}]

/** Title, movie genre, tv genre (the two lists of genres of TMDB differ). */
const genres: [string, number | null, number | null][] = [
  ['Azione e avventura', 28, 10759], ['Commedie', 35, 35], ['Fantascienza e fantasy', 878, 10765], ['Crime', 80, 80],
  ['Thriller e mistero', 53, 9648], ['Drammi', 18, 18], ['Animazione', 16, 16], ['Horror', 27, null],
  ['Romantici', 10749, null], ['Per tutta la famiglia', 10751, 10751], ['Documentari', 99, 99],
]

const rowDefs: { id: string; title: string; top?: boolean; sources: Source[] }[] = [
  { id: 'top', title: 'Top 10 di oggi', top: true, sources: pages(['movie', 'trending/all/day'], 3) },
  { id: 'trend', title: 'Di tendenza questa settimana', sources: pages(['movie', 'trending/all/week'], 3) },
  { id: 'popm', title: 'Film popolari', sources: pages(['movie', 'movie/popular'], 3) },
  { id: 'popt', title: 'Serie TV popolari', sources: pages(['tv', 'tv/popular'], 3) },
  { id: 'best', title: 'I più acclamati', sources: [...pages(['movie', 'movie/top_rated'], 3), ...pages(['tv', 'tv/top_rated'], 3)] },
  ...genres.map(([title, m, t]) => ({
    id: `g:${title}`, title,
    sources: [...(m ? pages(discover('movie', m), 2) : []), ...(t ? pages(discover('tv', t), 2) : [])],
  })),
]

/** Movie and tv lists side by side: first of one, first of the other, and so on. */
function interleave<T>(lists: T[][]): T[] {
  const out: T[] = []
  for (let i = 0; lists.some((l) => i < l.length); i++) for (const l of lists) if (i < l.length) out.push(l[i])
  return out
}

const keyHash = (k: string) => [...k].reduce((h, c) => (h * 31 + c.charCodeAt(0)) | 0, 7)

/** Rows read from the browser when they are of this period (`day`), else downloaded, and saved when they are all there. */
async function saved(name: string, day: string, load: () => Promise<{ rows: TmdbRow[]; whole: boolean }>): Promise<TmdbRow[]> {
  const hash = keyHash(key)
  try {
    const c = JSON.parse(localStorage.getItem(name) ?? 'null') as { day: string; key: number; rows: TmdbRow[] } | null
    if (c && c.day === day && c.key === hash) return c.rows
  } catch { /* nothing saved */ }
  const { rows, whole } = await load()
  if (whole) try { localStorage.setItem(name, JSON.stringify({ day, key: hash, rows })) } catch { /* full */ }
  return rows
}

/** The charts change once a day: downloaded at the first open of the day, then read from the browser. */
export const loadRows = () => saved('iptvision.tmdbRows2', new Date().toLocaleDateString('sv'), async () => {
  const rows = await downloadRows()
  // Only when TMDB answered: empty rows (no network) must not stay all day.
  return { rows, whole: rows.some((r) => r.items.length > 0) }
})

/** The collections change rarely: once a week. */
export const loadSagas = () => saved('iptvision.tmdbSagas', `week ${Math.floor(Date.now() / (7 * 86400_000))}`, downloadSagas)

function downloadRows(): Promise<TmdbRow[]> {
  return Promise.all(rowDefs.map(async (d) => {
    const answers = await Promise.all(d.sources.map(([type, path, params]) => get<Page>(path, params)
      // trending/all mixes both: the kind comes with each result.
      .then((p) => p.results.map((r) => toTmdb(r, path.startsWith('trending') ? undefined : type)).filter((t): t is Tmdb => t != null))
      .catch(() => [] as Tmdb[])))
    // Pages of the same kind in a row, then the two kinds side by side.
    const byKind = [answers.filter((_, i) => d.sources[i][0] === 'movie').flat(), answers.filter((_, i) => d.sources[i][0] === 'tv').flat()]
    return { id: d.id, title: d.title, top: d.top, items: d.sources.some(([, p]) => p.startsWith('trending')) ? answers.flat() : interleave(byKind) }
  }))
}

// --- collections: sagas, universes and studios -------------------------------------------------------------

/** The ones that TMDB does not have as a collection, but as a keyword (with films and series) or as the studios that made them. */
const worlds: [string, Record<string, string>][] = [
  ['Marvel Cinematic Universe', { with_keywords: '180547' }],
  ['Universo DC', { with_keywords: '229266|312528' }],
  ['Classici Disney', { with_companies: '3166|171656|6125', with_genres: '16' }],
  ['Pixar', { with_companies: '3', with_genres: '16' }],
  ['DreamWorks Animation', { with_companies: '521', with_genres: '16' }],
]

/** The films that lead to the collections, which TMDB does not list: the sequels (keyword 9663) most voted and of the moment, and the Italian films. */
const seeds: Source[] = [
  ...pages(['movie', 'discover/movie', { with_keywords: 9663, sort_by: 'vote_count.desc' }], 25),
  ...pages(['movie', 'discover/movie', { with_keywords: 9663, sort_by: 'popularity.desc', 'vote_count.gte': 50 }], 3),
  ...pages(['movie', 'discover/movie', { with_original_language: 'it', sort_by: 'vote_count.desc' }], 20),
]

/** "Harry Potter - Collezione" is called Harry Potter. */
export const sagaName = (name: string) => name.replace(/\s*[-–:]?\s*\b(collezione|collection)$/i, '') || name

/** From the first released; the ones without a date yet at the end. */
const inOrder = (films: [Raw, Kind][]) => films
  .sort(([a], [b]) => (a.release_date || a.first_air_date || 'x').localeCompare(b.release_date || b.first_air_date || 'x'))
  .flatMap(([r, k]) => toTmdb(r, k) ?? [])

/**
 * The collections of TMDB with all their titles, the best known first.
 * shortcut: about 800 requests, once a week; a saga without a sequel among the most voted is missing, add pages to `seeds` if it matters.
 */
async function downloadSagas(): Promise<{ rows: TmdbRow[]; whole: boolean }> {
  let whole = true
  const ask = <T>(path: string, params?: Record<string, string | number>) => get<T>(path, params).catch(() => { whole = false; return null })
  const all = async (sources: Source[]) => (await Promise.all(sources.map(async ([k, path, params]) => ((await ask<Page>(path, params))?.results ?? []).map((r): [Raw, Kind] => [r, k])))).flat()

  const made = await Promise.all(worlds.map(async ([title, filter]): Promise<TmdbRow> => {
    const films = pages(['movie', 'discover/movie', { ...filter, sort_by: 'vote_count.desc', 'with_runtime.gte': 40 }], 4)
    const series = filter.with_companies ? [] : pages(['tv', 'discover/tv', { ...filter, sort_by: 'vote_count.desc' }], 2)
    const found = new Map((await all([...films, ...series])).map((f) => [f[1] + f[0].id, f]))
    return { id: SAGA + title, title, items: inOrder([...found.values()]) }
  }))
  const queue = [...new Set((await all(seeds)).map(([r]) => r.id))]
  const known = new Set<number>()
  const found = new Map<number, TmdbRow>()
  // Four at a time, so that the artwork of the pages does not wait; the films of the collections already found are not asked.
  while (queue.length) {
    const some: number[] = []
    while (some.length < 4 && queue.length) { const id = queue.shift()!; if (!known.has(id)) some.push(id) }
    const films = await Promise.all(some.map((id) => ask<{ belongs_to_collection: { id: number } | null }>(`movie/${id}`)))
    const ids = [...new Set(films.flatMap((f) => f?.belongs_to_collection?.id ?? []))].filter((id) => !found.has(id))
    for (const c of await Promise.all(ids.map((id) => ask<{ id: number; name: string; poster_path: string | null; backdrop_path: string | null; parts: Raw[] }>(`collection/${id}`)))) {
      if (!c) continue
      c.parts.forEach((p) => known.add(p.id))
      found.set(c.id, { id: SAGA + c.id, title: sagaName(c.name), items: inOrder(c.parts.map((p) => [p, 'movie'])), poster: c.poster_path, backdrop: c.backdrop_path })
    }
  }
  return { rows: [...made, ...found.values()].filter((r) => r.items.length > 1), whole }
}

/** The TMDB card of one catalog title (continue watching, detail screens), asked once per title. */
export function lookup(type: Kind, name: string, year: string | null): Promise<Tmdb | null> {
  const query = matchKey(name)
  if (!query || !key) return Promise.resolve(null)
  return get<Page>(`search/${type}`, { query }).then((p) => {
    const list = p.results.map((r) => toTmdb(r, type)).filter((t): t is Tmdb => t != null && t.keys.includes(query))
    return list.find((t) => year && t.year === year.slice(0, 4)) ?? list[0] ?? null
  }).catch(() => null)
}

/** The card already known (from the rows), else asked to TMDB: undefined until it answers, null when it has none; nothing when `enabled` is false. */
export function useLookup(type: Kind, name: string, year: string | null, known?: Tmdb | null, enabled = true): Tmdb | null | undefined {
  const [t, setT] = useState<Tmdb | null | undefined>(known ?? undefined)
  useEffect(() => {
    if (known || !enabled) { setT(known ?? undefined); return }
    let alive = true
    setT(undefined)
    lookup(type, name, year).then((r) => { if (alive) setT(r) })
    return () => { alive = false }
  }, [type, name, year, known, enabled, key])
  return t
}

/** Artwork with the title drawn on it (the cards), the title alone and a poster without it (hero and detail), Italian first. */
export type Art = { card: string | null; logo: string | null; bare: string | null }
type Images = Record<'backdrops' | 'logos' | 'posters', { file_path: string; iso_639_1: string | null }[]>

export function useArt(t: Tmdb | null | undefined, enabled = true): Art | null {
  const [a, setA] = useState<Art | null>(null)
  const type = t?.type
  const id = t?.id
  useEffect(() => {
    setA(null)
    if (!type || !id || !enabled || !key || t?.art) return
    let alive = true
    get<Images>(`${type}/${id}/images`, { include_image_language: 'it,en,null' }).then((r) => {
      const pick = (l: Images['logos']) => (l.find((x) => x.iso_639_1 === 'it') ?? l.find((x) => x.iso_639_1 === 'en'))?.file_path ?? null
      if (alive) setA({ card: pick(r.backdrops), logo: pick(r.logos.filter((x) => !x.file_path.endsWith('.svg'))), bare: r.posters.find((x) => !x.iso_639_1)?.file_path ?? null })
    }).catch(() => { if (alive) setA({ card: null, logo: null, bare: null }) })
    return () => { alive = false }
  }, [type, id, enabled])
  return t?.art ?? a
}
