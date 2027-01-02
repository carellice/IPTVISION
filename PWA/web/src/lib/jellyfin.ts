import type { Episode, Movie, Series, SeriesInfo, VodInfo } from '../../../shared/model.ts'
import type { Positions } from '../../../shared/positions.ts'
import { initials, joinMeta, normalize, stars } from '../../../shared/text.ts'
import { api } from './api.ts'
import { app, emit } from './app.ts'
import type { ListSort } from './library.ts'
import { type Title, type Tmdb, type TmdbRow, isSaga } from './tmdb.ts'

// The user's Jellyfin, through the home server (/jellyfin/-/): its films and series become the titles of the app,
// so cards, details and player are the usual ones. Their keys start with "j:" (episodes "e:j:").
// Positions, watched titles and favorites live in Jellyfin: here there is only a copy of them, never sent to the
// home server. Every device, and the other Jellyfin apps, find them where they were left.

export const isJellyfin = (key: string) => /^(e:)?j:/.test(key)
/** The id on Jellyfin of a title or an episode. */
const guid = (key: string) => key.slice(key.lastIndexOf(':') + 1)

type UserData = { PlaybackPositionTicks?: number; Played?: boolean; IsFavorite?: boolean; LastPlayedDate?: string }
type Stream = {
  Type: string; Index: number; Codec?: string; DisplayTitle?: string; Title?: string; Language?: string; IsTextSubtitleStream?: boolean
  Width?: number; Height?: number
}
type Item = {
  Id: string; Name: string; Type: string; Overview?: string; Genres?: string[]; CommunityRating?: number; ProductionYear?: number
  RunTimeTicks?: number; DateCreated?: string; DateLastMediaAdded?: string; UserData?: UserData; CollectionType?: string; LocationType?: string
  ImageTags?: Record<string, string>; BackdropImageTags?: string[]
  SeriesId?: string; IndexNumber?: number; ParentIndexNumber?: number; ProviderIds?: Record<string, string>
  People?: { Name: string; Type: string }[]
  MediaSources?: { Id: string; MediaStreams?: Stream[]; DefaultAudioStreamIndex?: number; DefaultSubtitleStreamIndex?: number }[]
}
type Items = { Items: Item[] }

/** A row of the page: a library of Jellyfin or a genre. */
export type Shelf = { id: string; title: string; query: string }
export type Subtitle = { index: number; label: string; url: (startMs: number) => string }

const empty = (): Positions => ({ positions: {}, watched: new Set(), lastEpisode: {} })

export const jf = {
  pos: empty(),
  favorites: new Set<string>(),
  /** What changes while watching, on any device: asked again every time the page opens. */
  resume: [] as Title[],
  mine: [] as Title[],
  recent: [] as Title[],
  shelves: null as Shelf[] | null,
  /** The titles of the rows already seen. */
  rows: {} as Record<string, Title[]>,
  /** The collections of TMDB with more than one title here. */
  sagas: [] as { row: TmdbRow; shelf: Shelf; count: number }[],
  sagasAt: 0,
  grid: null as { id: string; sort: ListSort; titles: Title[]; loading: boolean } | null,
  similar: { key: '', titles: [] as Title[] },
  error: null as string | null,
}

/** Another Jellyfin, or none: nothing of the one before stays. */
export function resetJellyfin() {
  Object.assign(jf, { pos: empty(), favorites: new Set(), resume: [], mine: [], recent: [], shelves: null, rows: {}, sagas: [], sagasAt: 0, grid: null, similar: { key: '', titles: [] }, error: null })
  playing = null
}

const enc = encodeURIComponent
function get<T>(path: string, params: Record<string, string | number | boolean> = {}): Promise<T> {
  const q = Object.entries({ userId: (app.jellyfin?.userId ?? ''), ...params }).map(([k, v]) => `${k}=${enc(v)}`).join('&')
  return api<T>(`/jellyfin/-${path}${path.includes('?') ? '&' : '?'}${q}`)
}
const send = (method: 'POST' | 'DELETE', path: string, json?: unknown) => api(`/jellyfin/-${path}`, { method, json, keepalive: true })

// --- from the items of Jellyfin to the titles of the app ----------------------------------------------------

const TYPES = 'Movie,Series,Video,MusicVideo'
const CARD = { fields: 'Overview,Genres,DateCreated,DateLastMediaAdded', enableImageTypes: 'Primary,Backdrop,Logo,Thumb', imageTypeLimit: 1, enableTotalRecordCount: false }

/** Films and series count with numbers in the app: here negative ones, good until the page is closed. */
const numbers = new Map<string, number>()
function numberOf(id: string) {
  let n = numbers.get(id)
  if (!n) numbers.set(id, (n = -1 - numbers.size))
  return n
}

/** The card of every title met, with the artwork of Jellyfin in place of TMDB's. */
const cards = new Map<string, Tmdb>()
export const cardOf = (key: string) => cards.get(key)

const image = (id: string, kind: string, tag: string | undefined) => (tag ? `/jellyfin/-/Items/${id}/Images/${kind}?tag=${tag}&quality=90` : null)
const sized = (path: string | null, width: number) => path && `${path}&maxWidth=${width}`
const seconds = (date: string | undefined) => (date ? Math.floor(Date.parse(date) / 1000) || 0 : 0)
const ms = (ticks: number | undefined) => Math.round((ticks ?? 0) / 10_000)

/** Where it was left, watched or not, favorite or not: as Jellyfin has it. */
function remember(key: string, i: Item) {
  const u = i.UserData
  if (!u) return
  const p = ms(u.PlaybackPositionTicks)
  if (p > 0) jf.pos.positions[key] = { p, d: ms(i.RunTimeTicks), u: Date.parse(u.LastPlayedDate ?? '') || 0 }
  else delete jf.pos.positions[key]
  // Watched once and started again: it is halfway.
  if (u.Played && p === 0) jf.pos.watched.add(key)
  else jf.pos.watched.delete(key)
  if (u.IsFavorite) jf.favorites.add(key)
  else jf.favorites.delete(key)
}

function toTitle(i: Item): Title {
  const key = `j:${i.Id}`
  const tv = i.Type === 'Series'
  const year = i.ProductionYear ? String(i.ProductionYear) : null
  const rating = i.CommunityRating ?? 0
  const poster = image(i.Id, 'Primary', i.ImageTags?.Primary)
  const card: Tmdb = {
    id: numberOf(i.Id), type: tv ? 'tv' : 'movie', title: i.Name, year, overview: i.Overview ?? '', vote: rating, genres: i.Genres?.slice(0, 3), keys: [],
    poster, backdrop: image(i.Id, 'Backdrop/0', i.BackdropImageTags?.[0]),
    art: { card: image(i.Id, 'Thumb', i.ImageTags?.Thumb), logo: image(i.Id, 'Logo', i.ImageTags?.Logo), bare: null },
  }
  cards.set(key, card)
  if (!tv) remember(key, i)
  else if (i.UserData?.IsFavorite) jf.favorites.add(key)
  else jf.favorites.delete(key)
  const common = { name: i.Name, categoryId: null, year, rating, searchKey: normalize(i.Name), initials: initials(i.Name), key }
  if (tv) {
    const item: Series = { ...common, seriesId: numberOf(i.Id), cover: sized(poster, 400), plot: i.Overview ?? null, genre: i.Genres?.join(', ') ?? null, meta: joinMeta(year, stars(rating)) }
    return { kind: 'tv', entry: { item, variants: [item] }, tmdb: card }
  }
  const item: Movie = { ...common, streamId: numberOf(i.Id), poster: sized(poster, 400), ext: 'mkv', added: seconds(i.DateCreated), meta: joinMeta(year, stars(rating)) }
  return { kind: 'movie', entry: { item, variants: [item] }, tmdb: card }
}

function toEpisode(i: Item, seriesId: number): Episode {
  const id = `j:${i.Id}`
  remember(`e:${id}`, i)
  return {
    id, seriesId, season: i.ParentIndexNumber ?? 1, number: i.IndexNumber ?? 0, title: i.Name, extension: 'mkv', durationSecs: ms(i.RunTimeTicks) / 1000,
    plot: i.Overview ?? null, image: sized(image(i.Id, 'Primary', i.ImageTags?.Primary), 400), added: seconds(i.DateCreated),
  }
}

// --- the page -------------------------------------------------------------------------------------------------

/** Why each series is in "Continua a guardare": the episode started, even for a moment, or the next one suggested by Jellyfin. */
const upNext = new Map<string, { ep: string; started: boolean }>()

type Prefs = { CustomPrefs?: Record<string, string> }
const PREFS = '/DisplayPreferences/dvision'
/** The next episodes taken out of "Continua a guardare" ("series:episode"): in the preferences of the user on Jellyfin, so they hold on every device. */
const hidden = () => get<Prefs>(PREFS, { client: 'dvision' }).then((p) => p.CustomPrefs?.hidden?.split(',') ?? [])

/** Started films, started episodes and the next ones of the series being followed, each series once. */
async function loadResume(): Promise<Title[]> {
  const [started, next, gone] = await Promise.all([
    get<Items>('/UserItems/Resume', { mediaTypes: 'Video', limit: 40, ...CARD }),
    // Like the page of Jellyfin: a series left more than a year ago does not come up again.
    get<Items>('/Shows/NextUp', { limit: 40, enableResumable: false, enableTotalRecordCount: false, nextUpDateCutoff: new Date(Date.now() - 365 * 86400_000).toISOString() }),
    hidden().catch(() => [] as string[]),
  ])
  const all = [...started.Items, ...next.Items.filter((i) => !gone.includes(`${i.SeriesId}:${i.Id}`))]
  const ids = [...new Set(all.flatMap((i) => (i.SeriesId ? [i.SeriesId] : [])))]
  const series = new Map(ids.length ? (await get<Items>('/Items', { ids: ids.join(','), ...CARD })).Items.map((i) => [i.Id, toTitle(i)]) : [])
  const seen = new Set<string>()
  return all.flatMap((i) => {
    const t = i.SeriesId ? series.get(i.SeriesId) : i.Type === 'Episode' ? undefined : toTitle(i)
    if (!t || seen.has(t.entry.item.key)) return []
    seen.add(t.entry.item.key)
    if (t.kind === 'tv') {
      upNext.set(t.entry.item.key, { ep: i.Id, started: !!i.UserData?.PlaybackPositionTicks })
      const e = toEpisode(i, t.entry.item.seriesId)
      jf.pos.lastEpisode[String(e.seriesId)] = { id: e.id, u: Date.parse(i.UserData?.LastPlayedDate ?? '') || 0 }
    }
    return [t]
  })
}

/** Films by when they were added, series by their newest episode. */
async function loadRecent(): Promise<Title[]> {
  const of = (types: string, sortBy: string) => get<Items>('/Items', { recursive: true, includeItemTypes: types, sortBy, sortOrder: 'Descending', limit: 30, ...CARD })
  const [films, series] = await Promise.all([of('Movie', 'DateCreated'), of('Series', 'DateLastContentAdded,DateCreated')])
  const at = (i: Item) => Math.max(seconds(i.DateCreated), seconds(i.DateLastMediaAdded))
  return [...films.Items, ...series.Items].sort((a, b) => at(b) - at(a)).slice(0, 40).map(toTitle)
}

async function loadShelves(): Promise<Shelf[]> {
  const [views, genres] = await Promise.all([
    get<Items>('/UserViews'),
    get<Items>('/Genres', { recursive: true, includeItemTypes: 'Movie,Series', sortBy: 'SortName', enableTotalRecordCount: false }),
  ])
  const video = views.Items.filter((v) => [undefined, null, '', 'mixed', 'movies', 'tvshows', 'homevideos', 'musicvideos'].includes(v.CollectionType))
  return [...video.map((v) => ({ id: v.Id, title: v.Name, query: `parentId=${v.Id}` })), ...genres.Items.map((g) => ({ id: g.Id, title: g.Name, query: `genreIds=${g.Id}` }))]
}

let loading: Promise<void> | null = null

/** Everything on the page but its long rows, which come when they are near the screen; [again] when something has just changed. */
export async function refreshJellyfin(again = false): Promise<void> {
  if (again) await loading
  if (!app.jellyfin) return
  const who = app.jellyfin
  loading ??= (async () => {
    try {
      const [resume, mine, recent, shelves] = await Promise.all([
        loadResume(),
        get<Items>('/Items', { recursive: true, isFavorite: true, includeItemTypes: TYPES, sortBy: 'SortName', limit: 200, ...CARD }).then((r) => r.Items.map(toTitle)),
        loadRecent(), jf.shelves ?? loadShelves(),
      ])
      if (app.jellyfin !== who) return
      Object.assign(jf, { resume, mine, recent, shelves, error: null })
    } catch (e) {
      if (app.jellyfin === who) jf.error = (e as Error).message
    } finally {
      loading = null
      app.positionsVersion++
      emit()
    }
  })()
  return loading
}

/** Which collections are here too: Jellyfin knows the TMDB code of every title. */
export async function findSagas(rows: TmdbRow[]) {
  // Like libraries and genres on the other apps, asked again after an hour.
  if (!rows.length || Date.now() - jf.sagasAt < 3600_000) return
  jf.sagasAt = Date.now()
  const who = app.jellyfin
  const r = await get<Items>('/Items', { recursive: true, includeItemTypes: 'Movie,Series', fields: 'ProviderIds', enableImages: false, enableUserData: false, enableTotalRecordCount: false }).catch(() => null)
  if (app.jellyfin !== who) return
  if (!r) { jf.sagasAt = 0; return }
  const own = new Map(r.Items.map((i) => [`${i.Type === 'Series' ? 'tv' : 'movie'}${i.ProviderIds?.Tmdb}`, i.Id]))
  jf.sagas = rows.flatMap((row) => {
    const ids = row.items.flatMap((t) => own.get(t.type + t.id) ?? [])
    return ids.length > 1 ? [{ row, shelf: { id: row.id, title: row.title, query: `ids=${ids.join(',')}` }, count: ids.length }] : []
  })
  emit()
}

const asked = new Set<string>()
/** The titles of one row: some at random, a different choice every time the app opens. */
export function loadRow(s: Shelf) {
  if (jf.rows[s.id] || asked.has(s.id)) return
  asked.add(s.id)
  get<Items>(`/Items?${s.query}`, { recursive: true, includeItemTypes: TYPES, sortBy: 'Random', limit: 36, ...CARD })
    .then((r) => { jf.rows = { ...jf.rows, [s.id]: r.Items.map(toTitle) } }).catch(() => { jf.rows = { ...jf.rows, [s.id]: [] } })
    .finally(() => { asked.delete(s.id); emit() })
}

const SORTS: Partial<Record<ListSort, [string, string]>> = {
  Recent: ['DateCreated,SortName', 'Descending'], NameDesc: ['SortName', 'Descending'], Year: ['ProductionYear,SortName', 'Descending'], Rating: ['CommunityRating,SortName', 'Descending'],
}

/** Every title of a library or a genre, a page after the other: the first ones are on screen at once. */
export async function loadGrid(s: Shelf, sort: ListSort) {
  const g: NonNullable<typeof jf.grid> = (jf.grid = { id: s.id, sort, titles: [], loading: true })
  const [sortBy, sortOrder] = isSaga(s.id) ? ['PremiereDate,SortName', 'Ascending'] : SORTS[sort] ?? ['SortName', 'Ascending']
  const size = 200
  try {
    for (let n = 0; jf.grid === g; n += size) {
      const { Items: page } = await get<Items>(`/Items?${s.query}`, { recursive: true, includeItemTypes: TYPES, sortBy, sortOrder, startIndex: n, limit: size, ...CARD })
      g.titles = [...g.titles, ...page.map(toTitle)]
      if (page.length < size) break
      if (jf.grid === g) emit()
    }
  } catch (e) { jf.error = (e as Error).message }
  g.loading = false
  if (jf.grid === g) emit()
}

export const searchJellyfin = (q: string, types = 'Movie,Series') => get<Items>('/Items', { recursive: true, searchTerm: q, includeItemTypes: types, limit: 40, ...CARD }).then((r) => r.Items.map(toTitle))

// --- one title --------------------------------------------------------------------------------------------------

const people = (i: Item, type: string) => i.People?.filter((p) => p.Type === type).slice(0, 12).map((p) => p.Name).join(', ') || null

function similar(key: string) {
  jf.similar = { key, titles: [] }
  get<Items>(`/Items/${guid(key)}/Similar`, { limit: 24, ...CARD })
    .then((r) => { if (jf.similar.key === key) { jf.similar = { key, titles: r.Items.map(toTitle) }; emit() } }).catch(() => { /* none */ })
}

const heights: [number, string][] = [[3000, '4K'], [1800, 'FHD'], [1200, 'HD']]

export async function movieInfo(m: Movie): Promise<VodInfo> {
  similar(m.key)
  const i = await get<Item>(`/Items/${guid(m.key)}`)
  toTitle(i)
  const min = Math.round(ms(i.RunTimeTicks) / 60_000)
  // The width: films in 2.39:1 have fewer lines than their quality says.
  const width = i.MediaSources?.[0]?.MediaStreams?.find((s) => s.Type === 'Video')?.Width ?? 0
  return {
    plot: i.Overview ?? null, genre: i.Genres?.join(', ') ?? null, year: m.year, duration: min > 0 ? (min >= 60 ? `${Math.floor(min / 60)} h ${min % 60} min` : `${min} min`) : null,
    director: people(i, 'Director'), cast: people(i, 'Actor'), quality: heights.find(([w]) => width >= w)?.[1],
  }
}

export async function seriesInfo(s: Series): Promise<SeriesInfo> {
  similar(s.key)
  const [i, eps] = await Promise.all([get<Item>(`/Items/${guid(s.key)}`), get<Items>(`/Shows/${guid(s.key)}/Episodes`, { fields: 'Overview,DateCreated', enableImageTypes: 'Primary', imageTypeLimit: 1 })])
  toTitle(i)
  // Without the ones still to come; the specials (season 0) after everything else.
  const items = eps.Items.filter((e) => e.LocationType !== 'Virtual')
  const last = (n: number | undefined) => (n === 0 ? 1 : 0)
  const episodes = items.map((e) => toEpisode(e, s.seriesId)).sort((a, b) => last(a.season) - last(b.season) || a.season - b.season || a.number - b.number)
  // Where the series is: the last episode opened, here or on another device.
  const at = items.filter((e) => e.UserData?.Played || e.UserData?.PlaybackPositionTicks).reverse().sort((a, b) => (b.UserData!.LastPlayedDate ?? '').localeCompare(a.UserData!.LastPlayedDate ?? ''))[0]
  if (at) jf.pos.lastEpisode[String(s.seriesId)] = { id: `j:${at.Id}`, u: Date.parse(at.UserData!.LastPlayedDate ?? '') || 0 }
  app.positionsVersion++
  return { plot: i.Overview ?? null, genre: i.Genres?.join(', ') ?? null, year: s.year, cast: people(i, 'Actor'), episodes }
}

/** Audio and subtitles of a film or an episode, already on the ones the user prefers in Jellyfin. */
export async function streamsOf(key: string): Promise<{ audio: number; subtitles: Subtitle[]; subtitle: number }> {
  const source = (await get<Item>(`/Items/${guid(key)}`)).MediaSources?.[0]
  const streams = source?.MediaStreams ?? []
  // Pictures (PGS, DVD) cannot become text for the browser.
  const subtitles = streams.filter((s) => s.Type === 'Subtitle' && s.IsTextSubtitleStream).map((s) => ({
    index: s.Index, label: s.DisplayTitle || s.Title || s.Language || 'Sottotitoli',
    url: (start: number) => `/jellyfin/-/Videos/${guid(key)}/${source!.Id}/Subtitles/${s.Index}/${Math.round(start) * 10_000}/Stream.vtt`,
  }))
  return {
    audio: Math.max(0, streams.filter((s) => s.Type === 'Audio').findIndex((s) => s.Index === source?.DefaultAudioStreamIndex)),
    subtitles, subtitle: subtitles.some((s) => s.index === source?.DefaultSubtitleStreamIndex) ? source!.DefaultSubtitleStreamIndex! : -1,
  }
}

// --- what the user does ----------------------------------------------------------------------------------------

export function toggleFavorite(key: string) {
  const on = !jf.favorites.has(key)
  if (on) jf.favorites.add(key)
  else jf.favorites.delete(key)
  emit()
  return send(on ? 'POST' : 'DELETE', `/UserFavoriteItems/${guid(key)}?userId=${enc(app.jellyfin?.userId ?? '')}`).then(() => refreshJellyfin(true))
}

export function markWatched(key: string) {
  if (jf.pos.watched.has(key)) return
  delete jf.pos.positions[key]
  jf.pos.watched.add(key)
  send('POST', `/UserPlayedItems/${guid(key)}?userId=${enc(app.jellyfin?.userId ?? '')}`).catch(() => { /* the end of the playback says it too */ })
}

/** Watched or not, said by hand: a series ([key]) with all its episodes, a film or an episode alone. */
export function setPlayed(key: string, on: boolean, keys: string[]) {
  for (const k of keys) {
    delete jf.pos.positions[k]
    if (on) jf.pos.watched.add(k)
    else jf.pos.watched.delete(k)
  }
  return send(on ? 'POST' : 'DELETE', `/UserPlayedItems/${guid(key)}?userId=${enc(app.jellyfin?.userId ?? '')}`).then(() => refreshJellyfin(true))
}

/** A film out of "Continua a guardare": not started any more. */
export function forget(key: string) {
  delete jf.pos.positions[key]
  jf.resume = jf.resume.filter((t) => t.entry.item.key !== key)
  return send('DELETE', `/UserPlayedItems/${guid(key)}?userId=${enc(app.jellyfin?.userId ?? '')}`).then(() => refreshJellyfin(true))
}

/** A series out of "Continua a guardare": its episode left halfway is not started any more, and it stays out until the series moves on. */
export async function dropSeries(key: string) {
  const up = upNext.get(key)
  if (!up) return
  const { ep, started } = up
  const user = `userId=${enc(app.jellyfin?.userId ?? '')}`
  delete jf.pos.positions[`e:j:${ep}`]
  jf.resume = jf.resume.filter((t) => t.entry.item.key !== key)
  const all = [...await hidden(), `${guid(key)}:${ep}`].slice(-100).join(',')
  await send('POST', `${PREFS}?${user}&client=dvision`, { CustomPrefs: { hidden: all } })
  if (started) await send('DELETE', `/UserPlayedItems/${ep}?${user}`)
  return refreshJellyfin(true)
}

/** What Jellyfin knows is playing here: it shows it to its users and keeps the position. */
let playing: { key: string; ms: number; duration: number; over: boolean } | null = null

/** One after the other: a progress that comes in after the stop would leave the title playing on Jellyfin. */
let reports: Promise<unknown> = Promise.resolve()
function report(event: '' | '/Progress' | '/Stopped', p: NonNullable<typeof playing>, paused = false) {
  const json = { ItemId: guid(p.key), PositionTicks: Math.round(event === '/Stopped' && p.over && p.duration ? p.duration : p.ms) * 10_000, CanSeek: true, IsPaused: paused, PlayMethod: 'DirectPlay' }
  return (reports = reports.then(() => send('POST', `/Sessions/Playing${event}`, json)).catch(() => { /* the next one */ }))
}

export function started(key: string, position: number) {
  playing = { key, ms: position, duration: 0, over: false }
  report('', playing)
}

/** [over]: from the closing credits on, watched for the app; Jellyfin has its own rules and is told at the end. */
export function progressed(key: string, position: number, duration: number, paused: boolean, over: boolean) {
  if (playing?.key !== key) return
  Object.assign(playing, { ms: position, duration, over })
  report('/Progress', playing, paused)
}

export function stopped() {
  const p = playing
  playing = null
  if (p) report('/Stopped', p).then(() => refreshJellyfin(true))
}
