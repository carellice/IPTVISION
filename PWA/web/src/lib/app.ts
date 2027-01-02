import { useSyncExternalStore } from 'react'
import type { Category, Channel, CompactLive, CompactMovies, CompactSeries, Episode, Jellyfin, Movie, Op, Playlist, Programme, Series, SeriesInfo, UserState, VodInfo } from '../../../shared/model.ts'
import { creditsMs, episodeAfter, episodeToResume, type Positions, positionOp, progress as progressOf, resumeMs as resumeOf, AGAIN_ID, AGAIN_NAME, MAX_POSITIONS } from '../../../shared/positions.ts'
import { listFor, nowNext } from '../../../shared/epg.ts'
import * as quiz from '../../../shared/quiz.ts'
import { type Entry, episodeLabel, groupVariants, pickByRank, pickBySpeed, qualityChoices, qualityLabels, qualityRank, variantKey, withoutQuality } from '../../../shared/text.ts'
import { ApiError, api } from './api.ts'
import {
  ALL_ID, CONTINUE_ID, FAVORITES_ID, MYLIST_ID, PLAYLIST_ID, type CategoryHit, type Library, type ListSort, type SearchScope, type Section,
  groupChannels, joinedCategories, library, search as searchLib, sortChannels, sortMovies, sortSeries, toChannels, toMovies, toSeries,
} from './library.ts'
import * as jf from './jellyfin.ts'
import { PlayerController } from './player.ts'
import { SAGAS, hasTmdb, setTmdbKey, tmdbKey } from './tmdb.ts'
import { toast } from '../components/ui.tsx'

// AppViewModel.kt for the browser: navigation, catalog, favorites and positions, playback.
// One module-level state read by the screens with useApp(); every change calls emit().

export type Screen =
  | { kind: 'Login' }
  | { kind: 'Home' }
  | { kind: 'MovieDetail'; movie: Movie }
  | { kind: 'SeriesDetail'; series: Series }
  | { kind: 'Player' }

export type Playing =
  | { kind: 'Live'; channel: Channel; playlist: Channel[] }
  | { kind: 'Film'; movie: Movie }
  | { kind: 'Ep'; series: Series; episode: Episode; episodes: Episode[] }


/** With a TMDB key films and series become one screen, "Film e serie". */
// Films and series always on one page like streaming apps (as on Android); TMDB only adds trends and artwork.
// Jellyfin is there only once it has been set in Impostazioni.
export const sectionList = (): Section[] => ['Discover', 'Series', 'Movies', 'Live', 'Categories', 'New', ...(app.jellyfin ? ['Jellyfin' as const] : []), 'Seen', 'MyList']

// --- per device settings (SharedPreferences "settings" of the phone) ---------------------------------

type DeviceSettings = {
  autoPlayLast: boolean
  /** Live TV like digital terrestrial: one list, no categories. */
  singleChannelList: boolean
  /** The same channel in several qualities shows once; the quality is chosen in the player. */
  groupQualities: boolean
  /** Before every live channel, a quick speed test picks the quality the connection carries. */
  speedTest: boolean
  lastStreamId: number | null
  lastCategoryId: string | null
  sorts: Partial<Record<Section, ListSort>>
  grids: Partial<Record<Section, boolean>>
}

const settingsKey = (user: string) => `iptvision.settings.${user.toLowerCase()}`

function loadSettings(user: string): DeviceSettings {
  const defaults: DeviceSettings = { autoPlayLast: false, singleChannelList: false, groupQualities: true, speedTest: false, lastStreamId: null, lastCategoryId: null, sorts: {}, grids: {} }
  try { return { ...defaults, ...JSON.parse(localStorage.getItem(settingsKey(user)) ?? '{}') } } catch { return defaults }
}

// --- lists saved in the browser (IndexedDB): the app is ready at once, even if the provider is slow ---

let dbp: Promise<IDBDatabase> | null = null
function idb(): Promise<IDBDatabase> {
  dbp ??= new Promise((resolve, reject) => {
    const r = indexedDB.open('iptvision', 1)
    r.onupgradeneeded = () => r.result.createObjectStore('lists')
    r.onsuccess = () => resolve(r.result)
    r.onerror = () => reject(r.error)
  })
  return dbp
}
function idbDo<T>(mode: IDBTransactionMode, work: (s: IDBObjectStore) => IDBRequest<T>): Promise<T | null> {
  return idb().then((d) => new Promise<T>((resolve, reject) => {
    const t = d.transaction('lists', mode)
    const req = work(t.objectStore('lists'))
    t.oncomplete = () => resolve(req.result)
    t.onerror = t.onabort = () => reject(t.error)
  })).catch(() => null)
}
const cacheGet = <T>(key: string) => idbDo<T>('readonly', (s) => s.get(key) as IDBRequest<T>)
const cachePut = (key: string, v: unknown) => idbDo('readwrite', (s) => s.put(v, key))
const cacheClear = () => idbDo('readwrite', (s) => s.clear())

// --- state ----------------------------------------------------------------------------------------

type Raw<T> = { categories: Category[]; items: T[] }

export type CategoryKind = 'Movies' | 'Series' | 'Live'

export const app = {
  version: 0,
  username: '',
  serverVersion: '',
  inviteRequired: false,
  settings: loadSettings(''),

  stack: [{ kind: 'Home' }] as Screen[],
  section: 'Discover' as Section,
  open: {} as Partial<Record<Section, string | null>>,
  /** Page "Categorie": what is being browsed; the category open there is "Movies:<id>", "Series:<id>" or "Live:<id>". */
  categoryKind: 'Movies' as CategoryKind,
  lastCategory: {} as Partial<Record<Section, string>>,

  status: null as string | null,
  error: null as string | null,
  loginBusy: false,
  loginError: null as string | null,

  xtream: null as UserState['xtream'],
  /** The Jellyfin of this profile, the same on every device; its titles are in jellyfin.ts. */
  jellyfin: null as Jellyfin | null,
  hideAdult: true,
  favorites: new Set<number>(),
  /** "La mia lista": films ("m:{id}") and series ("s:{id}") with when they were added. */
  myList: {} as Record<string, number>,
  /** Playlists made by the user, by id, in the order they were made. */
  playlists: {} as Record<string, Playlist>,
  /** The dialog that puts this title or channel in the playlists is open. */
  playlistFor: null as Listed | null,
  /** The dialog to rename or delete this playlist is open. */
  playlistEdit: null as string | null,
  /** The dialog "Segna come" is open for this title or episode. */
  markFor: null as Marked | null,
  /** The quality is being asked before this starts: the choices are qualityRanks, best first. */
  qualityFor: null as { name: string; choices: { rank: number; label: string }[]; start: () => void } | null,
  pos: { positions: {}, watched: new Set(), lastEpisode: {} } as Positions,
  revision: -1,
  positionsVersion: 0,

  rawLive: null as Raw<Channel> | null,
  rawMovies: null as Raw<Movie> | null,
  rawSeries: null as Raw<Series> | null,
  live: null as Library<Channel> | null,
  movies: null as Library<Movie> | null,
  series: null as Library<Series> | null,
  moviesLoading: false,
  seriesLoading: false,

  epg: {} as Record<string, Programme[]>,
  shortEpg: {} as Record<number, Programme[]>,
  epgVersion: 0,

  playing: null as Playing | null,
  vodInfo: null as VodInfo | null,
  seriesInfo: null as SeriesInfo | null,
  seriesInfoLoading: false,
  nextEpisodeCountdown: null as number | null,

  searchQuery: '',
  searchScope: 'All' as SearchScope,
  quizOpen: false,
  /** The dialog is "Mi sento fortunato": two questions and one title at random. */
  quizLucky: false,
  /** Answers and draw live here: closing the detail of a suggestion brings the dialog back as it was. */
  quizStep: 0,
  quizRound: 0, // "Altri consigli": a new draw
  quizAnswers: {} as Record<string, string>,

  /** Profiles of the account: each has its own favorites, positions and lists. */
  profiles: [] as Profile[],
  profile: 0,
  /** "Chi guarda?" over the app: at start when there are several profiles, or from Impostazioni. */
  /** "start" cannot be dismissed: whoever opens the app picks a profile (and its PIN). */
  choosingProfile: false as false | 'start' | 'switch',
}

export const player = new PlayerController()

const listeners = new Set<() => void>()
export function emit() {
  app.version++
  listeners.forEach((l) => l())
  syncHistory()
}

const subscribe = (l: () => void) => { listeners.add(l); return () => { listeners.delete(l) } }

/** Re-renders the caller whenever the state changes; read the fields from `app`. */
export function useApp(): number {
  return useSyncExternalStore(subscribe, () => app.version)
}

/** Re-renders the caller only when what it reads changes: for the cards, which are hundreds. */
export function useAppValue<T>(read: () => T): T {
  return useSyncExternalStore(subscribe, read)
}

player.onChange = emit

export const screen = () => app.stack[app.stack.length - 1]

function saveSettings() {
  try { localStorage.setItem(settingsKey(app.username), JSON.stringify(app.settings)) } catch { /* private mode */ }
}

export function updateSettings(patch: Partial<DeviceSettings>) {
  app.settings = { ...app.settings, ...patch }
  saveSettings()
  emit()
}

// --- navigation, mirrored on the browser history (back gesture, back button) -------------------------

function push(s: Screen) {
  app.stack = [...app.stack, s]
}

/** Things Back closes, in the order of AppViewModel.back(). */
function depth(): number {
  let d = 0
  if (app.quizOpen) d++
  if (app.markFor) d++
  if (app.qualityFor) d++
  if (app.playlistFor) d++
  if (app.playlistEdit) d++
  d += app.stack.length - 1
  if (screen().kind === 'Home' && app.open[app.section] != null) d++
  if (screen().kind === 'Home' && app.section !== 'Discover') d++
  return d
}

let pushed = 0
let ignorePops = 0
/** Screens with panels of their own (the player) take Back first, like BackHandler. */
const backHandlers: (() => boolean)[] = []

function syncHistory() {
  const want = depth()
  while (pushed < want) { history.pushState({ iptv: ++pushed }, ''); }
  if (pushed > want) {
    ignorePops++
    history.go(want - pushed)
    pushed = want
  }
}

window.addEventListener('popstate', () => {
  if (ignorePops > 0) { ignorePops--; return }
  pushed = Math.max(0, pushed - 1)
  // These dialogs are over everything, the card of a channel too.
  if (app.qualityFor || app.playlistEdit || app.playlistFor || app.markFor) { back(); return }
  for (let i = backHandlers.length - 1; i >= 0; i--) {
    if (backHandlers[i]()) { history.pushState({ iptv: ++pushed }, ''); return }
  }
  back()
})

export function addBackHandler(h: () => boolean): () => void {
  backHandlers.push(h)
  return () => {
    const i = backHandlers.indexOf(h)
    if (i >= 0) backHandlers.splice(i, 1)
  }
}

/** Returns false when there is nothing to close. */
export function back(): boolean {
  if (app.qualityFor) { app.qualityFor = null; emit(); return true }
  if (app.playlistEdit) { app.playlistEdit = null; emit(); return true }
  if (app.playlistFor) { app.playlistFor = null; emit(); return true }
  if (app.markFor) { app.markFor = null; emit(); return true }
  if (app.quizOpen) { app.quizOpen = false; emit(); return true }
  if (app.stack.length > 1) {
    const top = app.stack[app.stack.length - 1]
    app.stack = app.stack.slice(0, -1)
    if (top.kind === 'Player') leavePlayer()
    // From a title opened from the suggestions, Back returns to the suggestions, not to the start.
    if (top === quizReturn) { quizReturn = null; app.quizOpen = true }
    emit()
    return true
  }
  if (screen().kind === 'Home' && app.open[app.section] != null) { leaveCategory(app.section); return true }
  // On the phone "Visti" is opened from "Il mio D Vision".
  if (screen().kind === 'Home' && app.section === 'Seen' && matchMedia('(max-width: 719px)').matches) { setSection('MyList'); return true }
  if (screen().kind === 'Home' && app.section !== 'Discover') { setSection('Discover'); return true }
  return false
}

/** Where each page was: found again coming back from a category or the player, forgotten on changing section. */
export const pageScroll = new Map<Section, number>()

export function setSection(s: Section) {
  if (s !== app.section) pageScroll.clear()
  if (s === 'Search' && s !== app.section) app.open = { ...app.open, Search: null }
  app.section = s
  if (s === 'Movies') ensureMovies()
  if (s === 'Series') ensureSeries()
  if (s === 'Discover' || s === 'Categories' || s === 'New' || s === 'MyList' || s === 'Seen') { ensureMovies(); ensureSeries() }
  // Films and series: "Continua a guardare" with the positions just saved by the other devices.
  if (s === 'Movies' || s === 'Series' || s === 'Discover' || s === 'New' || s === 'MyList' || s === 'Seen') void flush().then(pull)
  if (s === 'Jellyfin') void jf.refreshJellyfin()
  emit()
}

/** The TMDB key is the account's: saved on the server, so every device gets it. */
export function setTmdb(key: string) {
  applyTmdb(key)
  queue({ op: 'tmdbKey', key: tmdbKey() }, true)
}

function applyTmdb(key: string) {
  setTmdbKey(key)
  app.open = { ...app.open, Discover: null }
  emit()
}

export function openCategory(s: Section, id: string) {
  app.lastCategory[s] = id
  // Single list: "Tutti i canali" is the page itself.
  app.open = { ...app.open, [s]: s === 'Live' && id === ALL_ID && app.settings.singleChannelList ? null : id }
  if (s === 'Live') updateSettings({ lastCategoryId: id })
  emit()
}

export function setCategoryKind(kind: CategoryKind) {
  app.categoryKind = kind
  app.open = { ...app.open, Categories: null }
  pageScroll.delete('Categories')
  emit()
}

export function closeCategory(s: Section) {
  app.open = { ...app.open, [s]: null }
  emit()
}

/** Back: from a collection opened from the list of all, to the list. */
export function leaveCategory(s: Section) {
  app.open = { ...app.open, [s]: app.open[s]?.startsWith(SAGAS + '/') ? SAGAS : null }
  emit()
}

export const sortOf = (s: Section): ListSort => app.settings.sorts[s] ?? 'Default'
export const setSort = (s: Section, v: ListSort) => updateSettings({ sorts: { ...app.settings.sorts, [s]: v } })
/** Without a choice: grid for films and series, list for channels. */
export const isGrid = (s: Section) => app.settings.grids[s] ?? true
export const setGrid = (s: Section, v: boolean) => updateSettings({ grids: { ...app.settings.grids, [s]: v } })

// --- session and account ---------------------------------------------------------------------------

export type Profile = { id: number; name: string; hasPin: boolean; pinLength?: number; avatar?: string }
type ProfilesView = { current: number; profiles: Profile[] }

export async function loadProfiles(): Promise<ProfilesView> {
  const r = await api<ProfilesView>('/api/profiles')
  app.profiles = r.profiles
  app.profile = r.current
  emit()
  return r
}

/** Switches this browser to another profile; throws with the message to show (e.g. "PIN sbagliato"). */
export async function switchProfile(id: number, pin = '', stay = false) {
  await flush()
  const r = await api<ProfilesView & { state: UserState }>(`/api/profiles/${id}/use`, { method: 'POST', json: { pin } })
  app.profiles = r.profiles
  app.profile = r.current
  if (!stay) app.choosingProfile = false
  app.revision = -1
  applyState(r.state)
  emit()
}

/** Picture of a profile ("" for the letter), on every device of the account. */
export async function setAvatar(id: number, avatar: string) {
  app.profiles = (await api<ProfilesView>(`/api/profiles/${id}/avatar`, { method: 'POST', json: { avatar } })).profiles
  emit()
}

export function chooseProfile(open: boolean) {
  app.choosingProfile = open ? 'switch' : false
  emit()
}

/** After the PWA login: this account's settings, its data, its IPTV account. */
export async function start(username: string) {
  app.username = username
  app.settings = loadSettings(username)
  app.stack = [{ kind: 'Home' }]
  started = false
  emit()
  await boot()
}

let started = false

/** The account's state, the profiles and the list, at start. */
async function boot() {
  if (started) return
  started = true
  try {
    applyState(await api<UserState>('/api/state'))
  } catch (e) {
    app.error = (e as Error).message
  }
  // Several profiles: "Chi guarda?" first, and no channel starting behind it.
  try { app.choosingProfile = (await loadProfiles()).profiles.length > 1 ? 'start' : false } catch { /* older server: no profiles */ }
  if (!app.xtream) {
    app.stack = [{ kind: 'Login' }]
    emit()
    return
  }
  openAccount(app.settings.autoPlayLast && !app.choosingProfile)
}

function applyState(s: UserState & { unchanged?: boolean }) {
  if (s.unchanged) return
  if (pendingOps.length > 0) return // ours first: the next answer brings them back
  const hideChanged = app.hideAdult !== s.hideAdult
  app.revision = s.revision
  app.xtream = s.xtream
  if (s.profiles) app.profiles = s.profiles
  applyJellyfin(s.jellyfin || null)
  app.hideAdult = s.hideAdult
  app.favorites = new Set(s.favorites)
  app.myList = s.myList ?? {}
  app.playlists = s.playlists ?? {}
  // Deleted from another device while its card was open here.
  if (app.playlistEdit && !app.playlists[app.playlistEdit]) app.playlistEdit = null
  app.pos = { positions: s.positions, watched: new Set(s.watched), watchedAt: s.watchedAt, lastEpisode: s.lastEpisode }
  app.positionsVersion++
  if (hideChanged) rebuildLibraries()
  // The server never had a key: this device's one becomes the account's.
  if (s.tmdbKey === undefined) { if (hasTmdb()) queue({ op: 'tmdbKey', key: tmdbKey() }, true) }
  else if (s.tmdbKey !== tmdbKey()) applyTmdb(s.tmdbKey)
  emit()
  checkNewEpisodes()
}

/** Set, changed or removed, here or on another device: its page comes and goes. */
function applyJellyfin(j: Jellyfin | null) {
  const id = (x: Jellyfin | null) => x && x.url + x.userId
  if (id(j) === id(app.jellyfin)) return
  app.jellyfin = j
  jf.resetJellyfin()
  app.open = { ...app.open, Jellyfin: null }
  if (app.section !== 'Jellyfin') return
  if (j) void jf.refreshJellyfin()
  else app.section = 'Discover'
}

/** Throws with the reason if Jellyfin does not let us in. */
export async function connectJellyfin(url: string, username: string, password: string) {
  applyState(await api<UserState>('/api/jellyfin', { method: 'POST', json: { url, username, password } }))
}

export async function disconnectJellyfin() {
  applyState(await api<UserState>('/api/jellyfin', { method: 'DELETE' }))
}

export async function loginXtream(server: string, username: string, password: string, alias = '') {
  if (server.trim() === '' && username.trim() === '') { app.loginError = 'Inserisci server e nome utente, oppure il link M3U completo.'; emit(); return }
  app.loginBusy = true
  app.loginError = null
  emit()
  try {
    const r = await api<{ server: string; username: string }>('/api/xtream', { method: 'POST', json: { server, username, password, alias } })
    app.xtream = { server: r.server, username: r.username }
    app.stack = [{ kind: 'Home' }]
    app.section = 'Live'
    resetCatalog()
    openAccount(false)
  } catch (e) {
    app.loginError = (e as Error).message
  } finally {
    app.loginBusy = false
    emit()
  }
}

/** A saved IPTV list (Impostazioni → Liste IPTV); the password stays on the server. */
export type XtreamList = { index: number; alias: string; server: string; username: string; expiresAt: number | null; active: boolean }

/** Opens the login screen over the app to add one more list (Indietro goes back). */
export function addXtreamList() {
  app.loginError = null
  push({ kind: 'Login' })
}

/** Switches to another saved list: lists, guide and player start again from that account. */
export async function switchXtreamList(index: number) {
  player.stop()
  app.playing = null
  let s: UserState
  try { s = await api<UserState>(`/api/xtream/lists/${index}/use`, { method: 'POST' }) } catch (e) { toast((e as Error).message, true); return }
  applyState(s)
  app.xtream = s.xtream
  updateSettings({ lastStreamId: null, lastCategoryId: null })
  app.stack = [{ kind: 'Home' }]
  app.section = 'Live'
  resetCatalog()
  openAccount(false)
  emit()
}

export async function logoutXtream() {
  player.stop()
  app.playing = null
  try { await api('/api/xtream', { method: 'DELETE' }) } catch (e) { toast((e as Error).message, true); return }
  app.xtream = null
  updateSettings({ lastStreamId: null, lastCategoryId: null })
  resetCatalog()
  await cacheClear()
  app.stack = [{ kind: 'Login' }]
  emit()
}

function resetCatalog() {
  app.rawLive = app.rawMovies = app.rawSeries = null
  app.live = app.movies = app.series = null
  app.epg = {}
  app.shortEpg = {}
  app.open = {}
  app.error = null
}

const cacheKey = (kind: string) => `${app.username.toLowerCase()}|${app.xtream?.server}|${app.xtream?.username}|${kind}`

function rebuildLibraries() {
  const h = app.hideAdult
  if (app.rawLive) {
    const { singleChannelList: single, groupQualities } = app.settings
    const lib = library(app.rawLive.categories, single ? app.rawLive.items : groupChannels(app.rawLive.items, app.favorites, false, groupQualities), (c) => c.categoryId, h)
    // Single list: the categories stay whole, a channel is in those of all its versions.
    const items = single ? groupChannels(lib.items, app.favorites, true, groupQualities) : lib.items
    app.live = single ? { ...lib, items, byCategory: joinedCategories(lib.byCategory, items) } : lib
  }
  if (app.rawMovies) app.movies = library(app.rawMovies.categories, app.rawMovies.items, (m) => m.categoryId, h)
  if (app.rawSeries) app.series = library(app.rawSeries.categories, app.rawSeries.items, (s) => s.categoryId, h)
}

async function openAccount(autoPlay: boolean) {
  // First the saved list: the app is ready at once, even when the server is slow.
  const cached = await cacheGet<CompactLive>(cacheKey('live'))
  if (cached) {
    app.rawLive = toChannels(cached)
    rebuildLibraries()
    if (autoPlay) autoPlayLast()
    loadEpg(false)
  }
  // The home opens on films and series: both are needed at once.
  ensureMovies()
  ensureSeries()
  app.status = cached ? null : 'Caricamento canali…'
  emit()
  try {
    const fresh = await api<CompactLive>('/api/lists/live')
    cachePut(cacheKey('live'), fresh)
    app.rawLive = toChannels(fresh)
    rebuildLibraries()
    if (!cached) {
      if (autoPlay) autoPlayLast()
      loadEpg(false)
    }
    app.status = null
  } catch (e) {
    app.status = null
    const auth = e instanceof ApiError && e.status === 403
    if (!cached || auth) app.error = (e as Error).message
  }
  emit()
}

export function refreshAll() {
  // Films and series stay on screen: the new lists come in the background and the news are announced.
  const m = app.movies != null || app.section === 'Movies' || app.section === 'Discover' || app.section === 'MyList' || app.section === 'Seen'
  const s = app.series != null || app.section === 'Series' || app.section === 'Discover' || app.section === 'MyList' || app.section === 'Seen'
  ;(async () => {
    try {
      const fresh = await api<CompactLive>('/api/lists/live?force=1')
      cachePut(cacheKey('live'), fresh)
      app.rawLive = toChannels(fresh)
      rebuildLibraries()
      emit()
    } catch (e) { toast((e as Error).message, true) }
    loadEpg(true)
  })()
  if (m) ensureMovies(true)
  if (s) ensureSeries(true)
  emit()
}

export async function clearCache() {
  try { await api('/api/cache/clear', { method: 'POST' }) } catch (e) { toast((e as Error).message, true) }
  await cacheClear()
  refreshAll()
}

async function loadEpg(force: boolean) {
  try {
    app.epg = await api<Record<string, Programme[]>>(`/api/epg${force ? '?force=1' : ''}`)
    app.epgVersion++
    emit()
  } catch { /* no guide: the lists work without it */ }
}

/** A list older than this is refreshed when the app is opened or comes back in front. */
const LIST_MAX_AGE = 3600_000
/** When the lists on screen were downloaded, and the kinds being refreshed now. */
const listAt = { movies: 0, series: 0 }
const refreshing = new Set<string>()

/**
 * Films and series: the browser's copy shows at once, even when old; when it has more than an hour (or on
 * "Aggiorna") the server's comes in the background, without a word: only "Aggiorna" tells how many titles
 * are new. The wait with the loading screen is only the very first time.
 */
function loadCatalog<C, T>(
  kind: 'movies' | 'series', force: boolean, convert: (c: C) => Raw<T>, current: () => Raw<T> | null, set: (r: Raw<T>) => void,
  id: (t: T) => number, one: string, many: string, loadingFlag: 'moviesLoading' | 'seriesLoading', failed: string,
) {
  // Only the first time there is something to wait for.
  if (!current()) app[loadingFlag] = true
  const key = cacheKey(kind)
  refreshing.add(key)
  emit()
  ;(async () => {
    try {
      // A saved empty list (the provider answered [] for a moment) counts as none: it is asked again.
      const saved = await cacheGet<C & { at: number; items: unknown[] }>(key)
      const cached = saved?.items?.length ? saved : null
      if (cached && !current()) { set(convert(cached)); listAt[kind] = cached.at; rebuildLibraries(); emit() }
      if (cached && !force && Date.now() - cached.at < LIST_MAX_AGE) return
      const load = (query: string) => api<C>(`/api/lists/${kind}${query}`).then((r) => { listAt[kind] = Date.now(); cachePut(key, { ...r, at: listAt[kind] }); return r })
      if (!current()) {
        const r = await load(force ? '?force=1' : '')
        if (key === cacheKey(kind)) { set(convert(r)); rebuildLibraries() }
        return
      }
      app[loadingFlag] = false
      emit()
      await load(force ? '?force=1' : '?fresh=1').then((r) => {
        // Meanwhile the IPTV list may have changed.
        if (key !== cacheKey(kind)) return
        const seen = new Set(current()?.items.map(id))
        const fresh = convert(r)
        const n = fresh.items.filter((t) => !seen.has(id(t))).length
        set(fresh)
        rebuildLibraries()
        if (force && n > 0) toast(n === 1 ? `1 ${one}` : `${n} ${many}`)
      }).catch(() => { /* the saved list stays */ })
    } catch (e) {
      app.error = (e as Error).message || failed
      toast(app.error, true)
    } finally {
      app[loadingFlag] = false
      refreshing.delete(key)
      emit()
      if (kind === 'series') checkNewEpisodes()
    }
  })()
}

/** Back in front of the app: the lists older than an hour are refreshed behind the ones on screen. */
function refreshOldLists() {
  if (app.movies && Date.now() - listAt.movies > LIST_MAX_AGE) loadMovies(false)
  if (app.series && Date.now() - listAt.series > LIST_MAX_AGE) loadSeries(false)
}

export function ensureMovies(force = false) {
  if (!app.movies || force) loadMovies(force)
}

function loadMovies(force: boolean) {
  if (!app.xtream || refreshing.has(cacheKey('movies'))) return
  loadCatalog<CompactMovies, Movie>('movies', force, toMovies, () => app.rawMovies, (r) => { app.rawMovies = r }, (m) => m.streamId,
    'film nuovo', 'film nuovi', 'moviesLoading', 'Impossibile caricare i film.')
}

export function ensureSeries(force = false) {
  if (!app.series || force) loadSeries(force)
}

function loadSeries(force: boolean) {
  if (!app.xtream || refreshing.has(cacheKey('series'))) return
  loadCatalog<CompactSeries, Series>('series', force, toSeries, () => app.rawSeries, (r) => { app.rawSeries = r }, (s) => s.seriesId,
    'serie nuova', 'serie nuove', 'seriesLoading', 'Impossibile caricare le serie.')
}

/** Live TV with the single list, on "Tutti": nowhere to go back to. */
export function liveLocked(s: Section): boolean {
  return s === 'Live' && app.settings.singleChannelList && app.open.Live == null
}

export function setGroupQualities(value: boolean) {
  app.settings = { ...app.settings, groupQualities: value }
  saveSettings()
  delete app.open.Live
  rebuildLibraries()
  emit()
}

/** Qualities of the live channel to choose by hand; empty when there is only one. */
export function liveQualities(): { index: number; label: string }[] {
  const p = app.playing
  if (p?.kind !== 'Live' || !app.settings.groupQualities) return []
  const ch = p.channel
  if (!ch.ranks || ch.ranks.length !== (ch.alternates?.length ?? 0) + 1) return []
  const q = qualityChoices(ch.ranks)
  return q.length > 1 ? q : []
}

/** The version of the live channel playing now, to tick it in the list. */
export function liveQualityIndex(): number {
  const p = app.playing
  if (p?.kind !== 'Live') return -1
  return [p.channel.streamId, ...(p.channel.alternates ?? [])].indexOf(player.liveId ?? -1)
}

/** Switches by hand to version i of the live channel; the others stay as fallback if the stream stalls. */
export function setLiveQuality(i: number, label: string) {
  const p = app.playing
  if (p?.kind !== 'Live') return
  const ids = [p.channel.streamId, ...(p.channel.alternates ?? [])]
  speedRun++
  wanted = p.channel.ranks?.[i] ?? null
  player.play({ kind: 'live', id: ids[i], alternates: ids.filter((_, j) => j !== i) })
  toast(label)
  emit()
}

export function setSingleChannelList(value: boolean) {
  app.settings = { ...app.settings, singleChannelList: value }
  saveSettings()
  delete app.open.Live
  rebuildLibraries()
  emit()
}

export function setHideAdult(value: boolean) {
  app.hideAdult = value
  app.open = {}
  rebuildLibraries()
  queue({ op: 'hideAdult', on: value }, true)
  emit()
}

// --- favorites and positions: applied here at once, sent to the server in batches ---------------------

let pendingOps: Op[] = []
let flushTimer: number | undefined

function queue(op: Op, now = false) {
  pendingOps.push(op)
  clearTimeout(flushTimer)
  flushTimer = window.setTimeout(flush, now ? 0 : 15_000)
}

export async function flush() {
  clearTimeout(flushTimer)
  if (pendingOps.length === 0) return
  const ops = pendingOps
  pendingOps = []
  try {
    applyState(await api<UserState>('/api/ops', { method: 'POST', json: { ops } }))
  } catch {
    // Offline: they are sent again with the next ones.
    pendingOps = [...ops, ...pendingOps]
    flushTimer = window.setTimeout(flush, 30_000)
  }
}

export async function pull() {
  if (!app.username || pendingOps.length) return
  try { applyState(await api<UserState>(`/api/state?since=${app.revision}`)) } catch { /* next time */ }
}

document.addEventListener('visibilitychange', () => {
  if (document.visibilityState === 'hidden') { savePosition(true); flush() } else { pull(); refreshOldLists(); pullJellyfin() }
})
window.setInterval(() => {
  // Programmes in progress move on, positions are saved, other devices' changes arrive.
  app.epgVersion++
  savePosition()
  if (document.visibilityState === 'visible') { pull().then(checkNewEpisodes); pullJellyfin() }
  emit()
}, 30_000)

/** On the page of Jellyfin: what has been watched meanwhile on the other devices. */
function pullJellyfin() {
  if (app.section === 'Jellyfin' && screen().kind === 'Home') void jf.refreshJellyfin()
}

/** The positions of a title: those of Jellyfin are its own. */
const posOf = (key: string) => (jf.isJellyfin(key) ? jf.jf.pos : app.pos)
export const resumeMs = (key: string) => resumeOf(posOf(key), key)
export const progress = (key: string) => progressOf(posOf(key), key)
export const isWatched = (key: string) => posOf(key).watched.has(key)
export const positionOf = (key: string) => posOf(key).positions[key]
/** The series of Jellyfin have negative numbers. */
export const lastEpisode = (seriesId: number) => (seriesId < 0 ? jf.jf.pos : app.pos).lastEpisode[String(seriesId)] ?? null

function recordPosition(key: string, p: number, d: number): boolean {
  const op = positionOp(key, p, d)
  if (jf.isJellyfin(key)) {
    const over = op?.op === 'watched'
    jf.progressed(key, p, d, player.state === 'Paused', over)
    if (over) jf.markWatched(key)
    else if (op?.op === 'position') { jf.jf.pos.positions[key] = { p: op.p, d: op.d, u: Date.now() }; jf.jf.pos.watched.delete(key) }
    return over
  }
  if (!op) return false
  if (op.op !== 'position') {
    markWatched(key)
    return true
  }
  app.pos.positions = { ...app.pos.positions, [key]: { p: op.p, d: op.d, u: Date.now() } }
  app.pos.watched.delete(key)
  const keys = Object.keys(app.pos.positions)
  if (keys.length > MAX_POSITIONS) {
    keys.sort((a, b) => app.pos.positions[a].u - app.pos.positions[b].u)
    for (const k of keys.slice(0, keys.length - MAX_POSITIONS)) delete app.pos.positions[k]
  }
  queue(op)
  return false
}

function markWatched(key: string) {
  if (jf.isJellyfin(key)) { jf.markWatched(key); return }
  const { [key]: _gone, ...rest } = app.pos.positions
  app.pos.positions = rest
  app.pos.watched.add(key)
  app.pos.watchedAt = { ...app.pos.watchedAt, [key]: Date.now() }
  queue({ op: 'watched', key }, true)
}

function setLastEpisode(seriesId: number, id: string, u?: number) {
  if (seriesId < 0) { jf.jf.pos.lastEpisode[String(seriesId)] = { id, u: Date.now() }; return }
  app.pos.lastEpisode = { ...app.pos.lastEpisode, [String(seriesId)]: { id, u: u ?? Date.now() } }
  queue({ op: 'lastEpisode', seriesId, id, u })
}

/** "Continua a guardare" follows the series playing: this episode or, once it is over, the next one. */
function followSeries(over: boolean) {
  const p = app.playing
  if (p?.kind !== 'Ep') return
  const next = over ? nextEpisode() : null
  const id = (next ?? p.episode).id
  if (lastEpisode(p.series.seriesId)?.id === id) return
  // Watching the series again: the next one is to watch once more.
  if (next && isWatched(`e:${id}`)) {
    posOf(`e:${id}`).watched.delete(`e:${id}`)
    if (!jf.isJellyfin(id)) queue({ op: 'position', key: `e:${id}`, p: 0, d: next.durationSecs * 1000 })
  }
  setLastEpisode(p.series.seriesId, id)
}

/** The started series, the last watched first; "over" when the last episode opened is finished. */
const startedSeries = () => (app.series?.items ?? []).flatMap((s) => {
  const le = lastEpisode(s.seriesId)
  return le ? [{ s, le, key: variantKey(s.name), over: isWatched(`e:${le.id}`) }] : []
}).sort((a, b) => b.le.u - a.le.u)

/** Of a title in several versions, the one watched last. */
const lastVersions = (started: ReturnType<typeof startedSeries>) => {
  const seen = new Set<string>()
  return started.filter((x) => !seen.has(x.key) && seen.add(x.key))
}

/** When to look again for the episode after this one (by id): in an hour, or in 5 minutes if the provider didn't answer. */
const nextCheck = new Map<string, number>()
let checking = false

/** A series with nothing left to watch is not in "Continua a guardare": it comes back when the next episode is out. */
async function checkNewEpisodes() {
  if (checking) return
  checking = true
  try {
    for (const { s, le } of lastVersions(startedSeries()).filter((x) => x.over && (nextCheck.get(x.le.id) ?? 0) <= Date.now())) {
      const info = await api<SeriesInfo>(`/api/series/${s.seriesId}`).catch(() => null)
      nextCheck.set(le.id, Date.now() + (info ? 3600_000 : 300_000))
      const next = info && episodeAfter(info.episodes, le.id, app.pos.watched)
      // Meanwhile the series may have gone on, here or on another device.
      if (!next || lastEpisode(s.seriesId)?.id !== le.id || !isWatched(`e:${le.id}`)) continue
      setLastEpisode(s.seriesId, next.id, Math.min(Date.now(), Math.max(le.u, next.added * 1000)))
      app.positionsVersion++
      emit()
    }
  } finally { checking = false }
}

/** In which categories of the list the channel, film or series is: for a title, those of all its versions. */
export function categoryOf(item: Channel | Movie | Series): string {
  const lib: Library<Channel | Movie | Series> | null = 'seriesId' in item ? app.series : 'ext' in item ? app.movies : app.live
  const key = 'epgId' in item ? null : variantKey(item.name)
  const ids = [item.categoryId, ...(key == null ? [] : (lib?.items ?? []).filter((o) => variantKey(o.name) === key).map((o) => o.categoryId))]
  const names = [...new Set(ids)].map((id) => lib?.categories.find((c) => c.id === id)?.name).filter((n): n is string => !!n)
  return names.length ? names.join(', ') : 'Nessuna categoria'
}

export function toggleFavorite(ch: Channel) {
  const on = !app.favorites.has(ch.streamId)
  const next = new Set(app.favorites)
  if (on) next.add(ch.streamId)
  else next.delete(ch.streamId)
  app.favorites = next
  queue({ op: 'favorite', streamId: ch.streamId, on }, true)
  emit()
}

// --- "La mia lista" (AppViewModel.kt) ----------------------------------------------------------------

const seriesKey = (s: Series) => `s:${s.seriesId}`

/** The keys of every version of the same title: one of them in the list is enough. */
const movieKeys = (m: Movie) => [...new Set([...(app.movies?.items.filter((x) => x.name === m.name).map((x) => x.key) ?? []), m.key])]
const seriesKeys = (s: Series) => [...new Set([...(app.series?.items.filter((x) => x.name === s.name).map(seriesKey) ?? []), seriesKey(s)])]

/** What goes in a playlist. */
export type Listed = Movie | Series | Channel
export const isChannel = (item: Listed): item is Channel => 'epgId' in item
const channelKeys = (c: Channel) => [c.streamId, ...(c.alternates ?? [])].map((id) => `c:${id}`)
const versionKeys = (item: Listed) => (isChannel(item) ? channelKeys(item) : 'streamId' in item ? movieKeys(item) : seriesKeys(item))

/** For a title of Jellyfin "La mia lista" is its favorites, on its own page. */
export const inMyList = (item: Movie | Series) => (jf.isJellyfin(item.key) ? jf.jf.favorites.has(item.key) : versionKeys(item).some((k) => k in app.myList))

function setMyList(keys: string[], key: string, on: boolean) {
  const next = { ...app.myList }
  for (const k of on ? [key] : keys) {
    if (on === k in next) continue
    if (on) next[k] = Date.now()
    else delete next[k]
    queue({ op: 'myList', key: k, on }, true)
  }
  app.myList = next
  emit()
  // The rows of the page under the card are rebuilt when the animation of the + is over.
  clearTimeout(listTimer)
  listTimer = setTimeout(() => { app.positionsVersion++; emit() }, 600)
}
let listTimer: ReturnType<typeof setTimeout> | undefined

export function toggleMyList(item: Movie | Series) {
  if (jf.isJellyfin(item.key)) { jf.toggleFavorite(item.key).catch((e: Error) => toast(e.message, true)); return }
  const on = !inMyList(item)
  if ('streamId' in item) setMyList(movieKeys(item), item.key, on)
  else setMyList(seriesKeys(item), seriesKey(item), on)
}

/** The titles of the list, the last added first. */
const inListOrder = <T>(items: T[], key: (t: T) => string) =>
  items.filter((it) => key(it) in app.myList).sort((a, b) => app.myList[key(b)] - app.myList[key(a)])

/** A film watched to the end, or the last episode of a series, leaves "La mia lista" and "Da rivedere". */
function leaveMyListIfFinished() {
  const p = app.playing
  // A favorite of Jellyfin stays one.
  if (p && p.kind !== 'Live' && jf.isJellyfin(p.kind === 'Film' ? p.movie.key : p.series.key)) return
  if (p?.kind === 'Film') { setMyList(movieKeys(p.movie), p.movie.key, false); setAgain(p.movie, false) }
  if (p?.kind === 'Ep') setAgain(p, false)
  if (p?.kind === 'Ep' && !nextEpisode()) {
    // Only with every episode of the series at hand.
    const all = app.seriesInfo?.episodes ?? []
    const last = all.reduce<Episode | null>((a, e) => (!a || e.season > a.season || (e.season === a.season && e.number > a.number) ? e : a), null)
    if (last?.id === p.episode.id) { setMyList(seriesKeys(p.series), seriesKey(p.series), false); setAgain(p.series, false) }
  }
}

// --- playlists: made by the user, apart from "La mia lista" ----------------------------------------------

export const MAX_PLAYLIST_NAME = 40

export function choosePlaylists(item: Listed) { app.playlistFor = item; emit() }
export function editPlaylist(id: string) { app.playlistEdit = id; emit() }

const playlistNamed = (name: string) => Object.keys(app.playlists).find((id) => app.playlists[id].name.toLowerCase() === name.toLowerCase())

const hasChannels = (p: Playlist) => Object.keys(p.items).some((k) => k.startsWith('c:'))

/** The playlists to offer for this item: those of channels for a channel, the others for a title, the empty ones for both. */
export const playlistsFor = (item: Listed) => Object.entries(app.playlists).filter(([id, p]) =>
  (Object.keys(p.items).length === 0 ? id !== AGAIN_ID || !isChannel(item) : isChannel(item) ? hasChannels(p) : Object.keys(p.items).some((k) => !k.startsWith('c:'))))

/** The playlists of channels, as categories of the channels. */
export const channelPlaylists = () => Object.entries(app.playlists).filter(([, p]) => hasChannels(p)).map(([id, p]) => ({ id: PLAYLIST_ID + id, name: p.name }))

export const inPlaylist = (id: string, item: Listed) => versionKeys(item).some((k) => k in app.playlists[id].items)

function setItems(id: string, keys: string[], on: boolean) {
  const items = { ...app.playlists[id].items }
  for (const key of keys) {
    if (on === key in items) continue
    if (on) items[key] = Date.now()
    else delete items[key]
    queue({ op: 'playlistItem', id, key, on }, true)
  }
  app.playlists = { ...app.playlists, [id]: { ...app.playlists[id], items } }
  emit()
}

export function togglePlaylist(id: string, item: Listed) {
  const on = !inPlaylist(id, item)
  setItems(id, on ? [isChannel(item) ? `c:${item.streamId}` : item.key] : versionKeys(item), on)
}

function makePlaylist(id: string, name: string) {
  queue({ op: 'playlist', id, name }, true)
  app.playlists = { ...app.playlists, [id]: { name, u: Date.now(), items: {} } }
}

/** Makes the playlist with this title in it; if there is already one with this name, the title goes there. */
export function addToPlaylist(rawName: string, item: Listed) {
  const name = rawName.trim().slice(0, MAX_PLAYLIST_NAME)
  if (!name) return
  let id = playlistNamed(name)
  if (!id) {
    // Not crypto.randomUUID: at home the page is served over plain http, where browsers do not have it.
    id = 'p' + Date.now().toString(36) + Math.random().toString(36).slice(2, 8)
    makePlaylist(id, name)
  }
  if (!inPlaylist(id, item)) togglePlaylist(id, item)
}

/** False if the name is empty or already taken. */
export function renamePlaylist(id: string, rawName: string): boolean {
  const name = rawName.trim().slice(0, MAX_PLAYLIST_NAME)
  if (!name || (playlistNamed(name) ?? id) !== id) return false
  queue({ op: 'playlist', id, name }, true)
  app.playlists = { ...app.playlists, [id]: { ...app.playlists[id], name } }
  emit()
  return true
}

export function deletePlaylist(id: string) {
  const { [id]: _gone, ...rest } = app.playlists
  app.playlists = rest
  queue({ op: 'playlistDelete', id }, true)
  emit()
}

/** The channels of a playlist, in the order they were added. */
export function channelsIn(keys: Record<string, number>): Channel[] {
  const at = (c: Channel) => Math.min(...channelKeys(c).map((k) => keys[k] ?? Infinity))
  return (app.live?.items ?? []).filter((c) => at(c) < Infinity).sort((a, b) => at(a) - at(b))
}

export const moviesIn = (keys: Record<string, number>) => groupVariants((app.movies?.items ?? []).filter((m) => m.key in keys), (m) => m.name)
export const seriesIn = (keys: Record<string, number>) => groupVariants((app.series?.items ?? []).filter((s) => s.key in keys), (s) => s.name)

// --- marked by hand: "Visto", "Da vedere", "Da rivedere" ------------------------------------------------

/** A film, a series, or an episode of a series. */
export type Marked = Movie | Series | { series: Series; episode: Episode }
export type Mark = 'seen' | 'todo' | 'again'

export function chooseMark(t: Marked) { app.markFor = t; emit() }

const isEpisode = (t: Marked): t is { series: Series; episode: Episode } => 'episode' in t
const epKey = (e: Episode) => `e:${e.id}`
/** The keys of the title, or of the episode, in "Da rivedere". */
const againKeys = (t: Marked) => (isEpisode(t) ? [epKey(t.episode)] : versionKeys(t))
/** The episodes of the series open in the card: none until they are loaded. */
function cardEpisodes(s: Series): Episode[] {
  const top = screen()
  return (top.kind === 'SeriesDetail' && top.series.key === s.key && app.seriesInfo?.episodes) || []
}
/** What is watched with this: the film in all its versions, or the episodes. */
const watchKeys = (t: Marked) =>
  (isEpisode(t) ? [epKey(t.episode)] : 'streamId' in t ? (jf.isJellyfin(t.key) ? [t.key] : movieKeys(t)) : cardEpisodes(t).map(epKey))

function isSeen(t: Marked): boolean {
  if (isEpisode(t) || 'streamId' in t) return watchKeys(t).some(isWatched)
  const all = cardEpisodes(t)
  const regular = all.filter((e) => e.season !== 0)
  return all.length > 0 && (regular.length ? regular : all).every((e) => isWatched(epKey(e)))
}

/** An episode is to watch when its series is in "La mia lista". */
export function markOf(t: Marked): Mark | null {
  const again = app.playlists[AGAIN_ID]?.items ?? {}
  if (againKeys(t).some((k) => k in again)) return 'again'
  if (isEpisode(t)) return isSeen(t) ? 'seen' : inMyList(t.series) ? 'todo' : null
  // A favorite of Jellyfin stays one once watched.
  if (jf.isJellyfin(t.key) && isSeen(t)) return 'seen'
  return inMyList(t) ? 'todo' : isSeen(t) ? 'seen' : null
}

function setAgain(t: Marked, on: boolean) {
  if (!app.playlists[AGAIN_ID]) {
    if (!on) return
    makePlaylist(AGAIN_ID, AGAIN_NAME)
  }
  setItems(AGAIN_ID, on ? [isEpisode(t) ? epKey(t.episode) : t.key] : againKeys(t), on)
}

/** Not watched any more, and from the start. The servers of before know these two operations. */
function unwatch(key: string) {
  if (!isWatched(key) && !positionOf(key)) return
  const { [key]: _gone, ...rest } = app.pos.positions
  app.pos.positions = rest
  app.pos.watched.delete(key)
  queue({ op: 'position', key, p: 0, d: 0 }, true)
  queue({ op: 'forgetPosition', key }, true)
}

function setSeen(t: Marked, on: boolean) {
  const item = isEpisode(t) ? t.series : t
  const keys = watchKeys(t)
  if (jf.isJellyfin(item.key)) jf.setPlayed(isEpisode(t) ? keys[0] : item.key, on, keys).catch((e: Error) => toast(e.message, true))
  else for (const k of keys) { if (!on) unwatch(k); else if (!isWatched(k)) markWatched(k) }
  if ('streamId' in item) return
  // "Continua a guardare" follows: on to the next episode, out when there are none, back when one comes out.
  const all = cardEpisodes(item)
  const last = lastEpisode(item.seriesId)
  if (!isEpisode(t)) {
    const end = all.filter((e) => e.season !== 0).at(-1) ?? all.at(-1)
    if (on && end) setLastEpisode(item.seriesId, end.id)
    else if (!on && last) forgetSeries(item.seriesId)
  } else if (on && last?.id === t.episode.id) {
    const next = episodeAfter(all, last.id, posOf(keys[0]).watched)
    if (next) setLastEpisode(item.seriesId, next.id, last.u)
  }
}

function forgetSeries(seriesId: number) {
  const pos = seriesId < 0 ? jf.jf.pos : app.pos
  const { [String(seriesId)]: _gone, ...rest } = pos.lastEpisode
  pos.lastEpisode = rest
  if (seriesId >= 0) queue({ op: 'forgetSeries', seriesId }, true)
}

/** Marks the title or the episode, or takes the mark off if it already has it. A title started and marked "Da vedere" keeps its place. */
export function toggleMark(t: Marked, to: Mark) {
  const was = markOf(t)
  const on = was !== to
  const item = isEpisode(t) ? t.series : t
  if (to === 'seen' && watchKeys(t).length === 0) { toast(app.seriesInfoLoading ? 'Carico gli episodi: riprova tra un attimo.' : 'Episodi non disponibili.'); return }
  if (was === 'again' || to === 'again') setAgain(t, on && to === 'again')
  if (to === 'seen') setSeen(t, on)
  else if (to === 'todo' && on && (isEpisode(t) || isSeen(t))) setSeen(t, false)
  // The series of an episode stays in the list, whatever is watched of it.
  const listed = to === 'todo' ? on : isEpisode(t) || !on || jf.isJellyfin(item.key) ? inMyList(item) : false
  if (listed !== inMyList(item)) toggleMyList(item)
  flush()
  app.positionsVersion++
  emit()
}

/** Removes a film from "Continua a guardare" (every version of the same title). */
export function removeMovieFromContinue(e: Entry<Movie>) {
  if (jf.isJellyfin(e.item.key)) { leaveJellyfin(jf.forget(e.item.key)); return }
  const positions = { ...app.pos.positions }
  for (const m of e.variants) {
    delete positions[m.key]
    pendingOps.push({ op: 'forgetPosition', key: m.key })
  }
  app.pos.positions = positions
  app.positionsVersion++
  flush()
  emit()
}

export function removeSeriesFromContinue(e: Entry<Series>) {
  if (jf.isJellyfin(e.item.key)) { leaveJellyfin(jf.dropSeries(e.item.key)); return }
  const last = { ...app.pos.lastEpisode }
  for (const s of e.variants) {
    delete last[String(s.seriesId)]
    pendingOps.push({ op: 'forgetSeries', seriesId: s.seriesId })
  }
  app.pos.lastEpisode = last
  app.positionsVersion++
  flush()
  emit()
}

function leaveJellyfin(done: Promise<void>) {
  done.catch((e: Error) => toast(e.message, true))
  app.positionsVersion++
  emit()
}

// --- lists ------------------------------------------------------------------------------------------

export function channelsFor(categoryId: string): Channel[] {
  const l = app.live
  if (!l) return []
  const list = categoryId === ALL_ID ? l.items : categoryId === FAVORITES_ID ? l.items.filter((c) => app.favorites.has(c.streamId))
    : categoryId.startsWith(PLAYLIST_ID) ? channelsIn(app.playlists[categoryId.slice(PLAYLIST_ID.length)]?.items ?? {}) : l.byCategory.get(categoryId) ?? []
  const sorted = sortChannels(list, sortOf('Live'))
  if (categoryId !== ALL_ID || !app.settings.singleChannelList) return sorted
  // Single list: favorites stay on top, in the chosen order.
  const fav = (c: Channel) => app.favorites.has(c.streamId) || (c.alternates ?? []).some((id) => app.favorites.has(id))
  return [...sorted.filter(fav), ...sorted.filter((c) => !fav(c))]
}

export function moviesFor(categoryId: string): Entry<Movie>[] {
  const l = app.movies
  if (!l) return []
  const list = categoryId === ALL_ID ? l.items
    : categoryId === CONTINUE_ID ? l.items.filter((m) => resumeMs(m.key) > 0).sort((a, b) => (app.pos.positions[b.key]?.u ?? 0) - (app.pos.positions[a.key]?.u ?? 0))
      : categoryId === MYLIST_ID ? inListOrder(l.items, (m) => m.key)
        : l.byCategory.get(categoryId) ?? []
  return groupVariants(sortMovies(list, sortOf('Movies')), (m) => m.name)
}

/** Every version of the titles with an episode to watch: the version watched last decides. */
function seriesToContinue(): Series[] {
  const started = startedSeries()
  const open = new Set(lastVersions(started).filter((x) => !x.over).map((x) => x.key))
  return started.filter((x) => open.has(x.key)).map((x) => x.s)
}

export function seriesFor(categoryId: string): Entry<Series>[] {
  const l = app.series
  if (!l) return []
  const list = categoryId === ALL_ID ? l.items
    : categoryId === CONTINUE_ID ? seriesToContinue()
      : categoryId === MYLIST_ID ? inListOrder(l.items, seriesKey)
        : l.byCategory.get(categoryId) ?? []
  return groupVariants(sortSeries(list, sortOf('Series')), (s) => s.name)
}

/** "Visti": films watched and series with nothing left to watch, in any of their versions. Those of Jellyfin are on its page. */
export const seenEntries = () => ({
  movies: groupVariants((app.movies?.items ?? []).filter((m) => isWatched(m.key)), (m) => m.name).map((entry) => ({ entry, at: Math.max(...entry.variants.map((m) => app.pos.watchedAt?.[m.key] ?? 0)) })),
  series: lastVersions(startedSeries()).filter((x) => x.over).map((x) => ({ entry: { item: x.s, variants: [x.s] }, at: x.le.u })),
})

/** Progress of a grouped title: the furthest of its versions. */
export const entryProgress = (e: Entry<Movie>) => Math.max(...e.variants.map((m) => progress(m.key)))

/** A title in several versions (FHD, 4K…): the best quality opens, the version to watch is picked on Play. */
export const bestVariant = <T extends { name: string }>(e: Entry<T>) => e.variants.reduce((a, v) => (qualityRank(v.name) > qualityRank(a.name) ? v : a))

export function openMovieEntry(e: Entry<Movie>) {
  openMovie(bestVariant(e))
}

export function openSeriesEntry(e: Entry<Series>) {
  openSeries(bestVariant(e))
}

// --- guide ------------------------------------------------------------------------------------------

export const guideOf = (ch: Channel, nowSec = Date.now() / 1000) => nowNext(listFor(ch, app.epg, app.shortEpg), nowSec)

const shortAsked = new Map<number, number>()

/** If xmltv doesn't cover the channel, the short EPG is asked (at most every 20 minutes). */
export function ensureShortEpg(ch: Channel) {
  if (guideOf(ch)[0]) return
  const now = Date.now()
  if (now - (shortAsked.get(ch.streamId) ?? 0) < 20 * 60_000) return
  shortAsked.set(ch.streamId, now)
  api<Programme[]>(`/api/epg/short/${ch.streamId}`).then((list) => {
    app.shortEpg = { ...app.shortEpg, [ch.streamId]: list }
    if (list.length) { app.epgVersion++; emit() }
  }).catch(() => { /* none */ })
}

// --- search -----------------------------------------------------------------------------------------

export function setQuery(q: string) {
  app.searchQuery = q
  // Typing leaves the collection opened from the results.
  app.open = { ...app.open, Search: null }
  if (q.trim() !== '' && app.searchScope !== 'Channels') { ensureMovies(); ensureSeries() }
  emit()
}

export function changeScope(s: SearchScope) {
  app.searchScope = s
  setQuery(app.searchQuery)
}

export const search = (q: string, scope: SearchScope) => searchLib(q, scope, app.live, app.movies, app.series)

export function openCategoryHit(c: CategoryHit) {
  if (c.section !== 'Live') {
    setSection(c.section)
    openCategory(c.section, c.id)
    return
  }
  app.section = c.section
  openCategory(c.section, c.id)
}

// --- Cosa guardo? -----------------------------------------------------------------------------------

let quizCache: { round: number, result: quiz.Result } | null = null
/** The detail opened from a suggestion: Back from there reopens the dialog. */
let quizReturn: Screen | null = null

export function openQuiz(lucky = false) {
  app.quizLucky = lucky
  restartQuiz()
  app.quizOpen = true
  // The catalog is needed at the end: it loads while answering.
  ensureMovies()
  ensureSeries()
  emit()
}

export function closeQuiz() {
  app.quizOpen = false
  emit()
}

export function restartQuiz() {
  app.quizAnswers = {}
  app.quizStep = 0
  quizCache = null
  emit()
}

export function answerQuiz(key: string, value: string) {
  app.quizAnswers = { ...app.quizAnswers, [key]: value }
  app.quizStep++
  emit()
}

export function nextQuizRound() {
  app.quizRound++
  emit()
}

/** The suggestions of the current draw: the same until another draw is asked for. */
export function quizResult(): quiz.Result {
  if (quizCache?.round !== app.quizRound) quizCache = { round: app.quizRound, result: recommend(app.quizAnswers) }
  return quizCache.result
}

/** Suggestions for the answers; only new titles (films not started, series never opened). */
export const recommend = (answers: Record<string, string>) => app.quizLucky
  ? quiz.lucky(answers, app.movies?.items ?? [], app.series?.items ?? [], isNewPick)
  : quiz.recommend(
    answers,
    app.movies?.items ?? [], app.movies?.categories ?? [],
    app.series?.items ?? [], app.series?.categories ?? [],
    isNewPick,
  )

const isNewPick = (p: quiz.Pick) => (p.kind === 'film' ? progress(p.movie.key) === 0 : lastEpisode(p.series.seriesId) == null)

export function openPick(p: quiz.Pick) {
  app.quizOpen = false
  if (p.kind === 'film') openMovie(p.movie)
  else openSeries(p.series)
  quizReturn = screen()
}

// --- playback ---------------------------------------------------------------------------------------

function autoPlayLast() {
  const id = app.settings.lastStreamId
  if (id == null || app.playing || !app.live) return
  const ch = app.live.items.find((c) => c.streamId === id || c.alternates?.includes(id))
  if (!ch) return
  const list = channelsFor(app.settings.lastCategoryId ?? ALL_ID)
  playChannel(ch, list.includes(ch) ? list : app.live.items)
}

let speedRun = 0

/** Mb/s of a download from the server, counted from the first byte, for at most 1.5 seconds. */
async function downloadSpeed(): Promise<number | null> {
  try {
    const res = await fetch('/api/speedtest/down?bytes=50000000', { credentials: 'same-origin', cache: 'no-store' })
    if (!res.ok || !res.body) return null
    const reader = res.body.getReader()
    let start = 0
    let bytes = 0
    for (;;) {
      const { done, value } = await reader.read()
      if (done) break
      if (!start) start = performance.now()
      else bytes += value.length
      if (performance.now() - start > 1500) break
    }
    reader.cancel().catch(() => { /* already closed */ })
    const seconds = (performance.now() - start) / 1000
    return start && seconds > 0.05 ? (bytes * 8) / seconds / 1e6 : null
  } catch {
    return null
  }
}

/** A measure holds for a few minutes: channels and films after the first start without waiting for the speedtest. */
let speedLast: { at: number; mbps: number } | null = null
/** The last measure to show, both speeds: "Server 80 · qui 45 Mb/s". */
let speedLabel = ''
const speedFresh = () => speedLast != null && Date.now() - speedLast.at < 300_000

/** The speed a live stream gets: the slower of the server's Internet and the way from the server to here. */
async function liveSpeed(): Promise<number | null> {
  if (speedFresh()) return speedLast!.mbps
  const [server, here] = await Promise.all([
    api<{ mbps: number | null }>('/api/speedtest').then((r) => r.mbps).catch(() => null),
    downloadSpeed(),
  ])
  speedLabel = [server == null ? null : `Server ${Math.round(server)}`, here == null ? null : `qui ${Math.round(here)}`].filter(Boolean).join(' · ') + ' Mb/s'
  const known = [server, here].filter((v): v is number => v != null)
  const mbps = known.length ? Math.min(...known) : null
  speedLast = mbps == null ? null : { at: Date.now(), mbps }
  return mbps
}

/** The quality chosen for what is playing, by qualityRank: zapping and the next episode keep it without asking again. */
let wanted: number | 'auto' | null = null

/** With "Qualità automatica" off, what comes in several qualities asks which one before it starts. */
function askQuality(name: string, ranks: number[], start: () => void) {
  const choices = qualityChoices(ranks)
  if (app.settings.speedTest || choices.length < 2) { wanted = null; start(); return }
  app.qualityFor = { name, choices: choices.map(({ index, label }) => ({ rank: ranks[index], label })), start }
  emit()
}

export function chooseQuality(q: number | 'auto') {
  const ask = app.qualityFor
  if (!ask) return
  app.qualityFor = null
  wanted = q
  ask.start()
}

/** The version to start from: what the connection carries, or the quality chosen. Null: something else has started meanwhile. */
async function firstVersion(ranks: number[], still: () => boolean): Promise<number | null> {
  if (new Set(ranks).size < 2) return 0
  if (!app.settings.speedTest && wanted !== 'auto') return wanted == null ? 0 : pickByRank(ranks, wanted)
  if (!speedFresh()) toast('Misuro la velocità…')
  const mbps = await liveSpeed()
  if (!still()) return null
  if (mbps == null) return 0
  const i = pickBySpeed(ranks, mbps)
  toast(`${speedLabel} · ${qualityLabels[ranks[i]]}`)
  return i
}

/** The other versions' info of a series, to find the same episode in them. */
const versionInfo = new Map<number, SeriesInfo>()

/**
 * A film or episode in several versions (FHD, 4K…): it starts from the quality the connection can take or the one
 * chosen, else from the best; the others stay in reserve and the player moves to them if the stream stalls.
 */
function playVersions(p: typeof app.playing, kind: 'movie' | 'series', resume: number, versions: Promise<{ id: string; ext: string; rank: number }[]>) {
  const run = ++speedRun
  // While waiting the previous content doesn't play (its position would end up on this one).
  player.stop()
  const still = () => run === speedRun && app.playing === p
  versions.then(async (found) => {
    const list = found.map((v, i) => ({ ...v, i })).sort((a, b) => b.rank - a.rank || a.i - b.i)
    if (!still() || list.length === 0) return
    const i = await firstVersion(list.map((v) => v.rank), still)
    if (i == null || !still()) return
    player.play({ kind, id: list[i].id, ext: list[i].ext, alternates: list.filter((_, j) => j !== i).map(({ id, ext }) => ({ id, ext })) }, resume)
  })
}

/** A film or an episode of Jellyfin: only that file, with its audio and its subtitles. */
function playJellyfin(p: typeof app.playing, key: string, resume: number) {
  const run = ++speedRun
  player.stop()
  jf.started(key, resume)
  jf.streamsOf(key).catch(() => null).then((s) => {
    if (run === speedRun && app.playing === p) player.play({ kind: 'jellyfin', id: key.slice(key.lastIndexOf(':') + 1), ext: 'mkv', ...s }, resume)
  })
}

export function playChannel(ch: Channel, playlist: Channel[], ask = true) {
  if (ask) { askQuality(ch.name, ch.ranks ?? [], () => playChannel(ch, playlist, false)); return }
  savePosition()
  jf.stopped()
  cancelCountdown()
  app.playing = { kind: 'Live', channel: ch, playlist }
  app.settings = { ...app.settings, lastStreamId: ch.streamId }
  saveSettings()
  const ids = [ch.streamId, ...(ch.alternates ?? [])]
  const run = ++speedRun
  const still = () => run === speedRun && app.playing?.kind === 'Live' && app.playing.channel === ch
  firstVersion(ch.ranks ?? [], still).then((i) => {
    if (i != null && still()) player.play({ kind: 'live', id: ids[i], alternates: ids.filter((_, j) => j !== i) })
  })
  ensureShortEpg(ch)
  if (screen().kind !== 'Player') push({ kind: 'Player' })
  emit()
}

/** Next (+1) or previous (-1) channel in the list it was opened from. */
export function zap(delta: number) {
  const p = app.playing
  if (p?.kind !== 'Live' || p.playlist.length === 0) return
  const list = p.playlist
  const i = list.findIndex((c) => c.streamId === p.channel.streamId)
  const n = list.length
  playChannel(list[((((i < 0 ? 0 : i) + delta) % n) + n) % n], list, wanted == null)
}

export function playChannelNumber(num: number): boolean {
  const ch = app.live?.items.find((c) => c.num === num)
  if (!ch) return false
  playChannel(ch, app.playing?.kind === 'Live' ? app.playing.playlist : app.live!.items, wanted == null)
  return true
}

export function openMovie(m: Movie) {
  app.vodInfo = null
  push({ kind: 'MovieDetail', movie: m })
  emit()
  const info = jf.isJellyfin(m.key) ? jf.movieInfo(m) : api<VodInfo | null>(`/api/vod/${m.streamId}`)
  info.then((v) => {
    // A similar title may have been opened over it meanwhile.
    const top = screen()
    if (top.kind === 'MovieDetail' && top.movie === m) { app.vodInfo = v; emit() }
  }).catch(() => { /* no details */ })
}

const loadSeriesInfo = (s: Series) => (jf.isJellyfin(s.key) ? jf.seriesInfo(s) : api<SeriesInfo>(`/api/series/${s.seriesId}`))

export function playMovie(m: Movie, fromStart = false, ask = true) {
  // The other versions of the same film: the position is the furthest among them.
  const key = variantKey(m.name)
  const versions = jf.isJellyfin(m.key) ? [m] : [m, ...(app.movies?.items ?? []).filter((v) => v !== m && variantKey(v.name) === key)]
  if (ask) { askQuality(withoutQuality(m.name), versions.map((v) => qualityRank(v.name)), () => playMovie(m, fromStart, false)); return }
  savePosition()
  jf.stopped()
  cancelCountdown()
  const p = (app.playing = { kind: 'Film', movie: m })
  if (jf.isJellyfin(m.key)) {
    playJellyfin(p, m.key, fromStart ? 0 : resumeMs(m.key))
    if (screen().kind !== 'Player') push({ kind: 'Player' })
    emit()
    return
  }
  const resume = fromStart ? 0 : Math.max(...versions.map((v) => resumeMs(v.key)))
  playVersions(p, 'movie', resume, Promise.resolve(versions.map((v) => ({ id: String(v.streamId), ext: v.ext, rank: qualityRank(v.name) }))))
  if (screen().kind !== 'Player') push({ kind: 'Player' })
  emit()
}

export function openSeries(s: Series) {
  app.seriesInfo = null
  app.seriesInfoLoading = true
  push({ kind: 'SeriesDetail', series: s })
  emit()
  // The other versions of the series are read now, so the episode starts at once without waiting for them.
  const key = variantKey(s.name)
  if (!jf.isJellyfin(s.key)) for (const o of app.series?.items ?? []) {
    if (o !== s && !versionInfo.has(o.seriesId) && variantKey(o.name) === key) {
      api<SeriesInfo>(`/api/series/${o.seriesId}`).then((i) => { versionInfo.set(o.seriesId, i) }).catch(() => { /* found at play time */ })
    }
  }
  loadSeriesInfo(s)
    .then((info) => { app.seriesInfo = info })
    .catch(() => { toast('Impossibile caricare gli episodi.', true) })
    .finally(() => { app.seriesInfoLoading = false; emit() })
}

/** Starts a series at once, from the episode it was left at. */
export async function playSeries(s: Series) {
  try {
    const { episodes } = await loadSeriesInfo(s)
    const ep = resumeEpisode(episodes, s.seriesId)
    if (ep) playEpisode(s, ep, episodes)
    else toast('Nessun episodio.')
  } catch { toast('Impossibile caricare gli episodi.', true) }
}

export const resumeEpisode = (eps: Episode[], seriesId: number) => episodeToResume(eps, lastEpisode(seriesId)?.id, (seriesId < 0 ? jf.jf.pos : app.pos).watched)

/** The same episode (season and number) in every version of the series, this one first; the others if found quickly. */
async function episodeVersions(s: Series, ep: Episode): Promise<{ id: string; ext: string; rank: number }[]> {
  const key = variantKey(s.name)
  const others = (app.series?.items ?? []).filter((o) => o !== s && variantKey(o.name) === key)
  const found = await Promise.all(others.map(async (o) => {
    const info = versionInfo.get(o.seriesId) ?? await Promise.race([
      api<SeriesInfo>(`/api/series/${o.seriesId}`).then((i) => { versionInfo.set(o.seriesId, i); return i }),
      new Promise<null>((r) => setTimeout(() => r(null), 1500)),
    ]).catch(() => null)
    const same = info?.episodes.find((x) => x.season === ep.season && x.number === ep.number)
    return same ? { id: same.id, ext: same.extension, rank: qualityRank(o.name) } : null
  }))
  return [{ id: ep.id, ext: ep.extension, rank: qualityRank(s.name) }, ...found.filter((v) => v != null)]
}

export function playEpisode(s: Series, ep: Episode, episodes: Episode[], fromStart = false, ask = true) {
  if (ask && !app.settings.speedTest && !jf.isJellyfin(s.key)) {
    const at = screen()
    episodeVersions(s, ep).then((v) => {
      if (screen() === at) askQuality(`${withoutQuality(s.name)} · ${episodeLabel(ep)}`, v.map((x) => x.rank), () => playEpisode(s, ep, episodes, fromStart, false))
    })
    return
  }
  savePosition()
  jf.stopped()
  cancelCountdown()
  const p = (app.playing = { kind: 'Ep', series: s, episode: ep, episodes })
  setLastEpisode(s.seriesId, ep.id)
  if (jf.isJellyfin(s.key)) {
    playJellyfin(p, `e:${ep.id}`, fromStart ? 0 : resumeMs(`e:${ep.id}`))
    if (screen().kind !== 'Player') push({ kind: 'Player' })
    emit()
    return
  }
  playVersions(p, 'series', fromStart ? 0 : resumeMs(`e:${ep.id}`), episodeVersions(s, ep))
  if (screen().kind !== 'Player') push({ kind: 'Player' })
  emit()
}

export function nextEpisode(): Episode | null {
  const p = app.playing
  if (p?.kind !== 'Ep') return null
  const i = p.episodes.findIndex((e) => e.id === p.episode.id)
  return p.episodes[i + 1] ?? null
}

export function previousEpisode(): Episode | null {
  const p = app.playing
  if (p?.kind !== 'Ep') return null
  return p.episodes[p.episodes.findIndex((e) => e.id === p.episode.id) - 1] ?? null
}

/** The closing credits of an episode with another one after it: time to offer it. */
export function nextEpisodeSoon(): boolean {
  const d = player.currentDuration()
  const left = d - player.currentPosition()
  return player.isActive && d > 0 && left > 0 && left <= creditsMs(d) && nextEpisode() != null
}

/** Next (+1) or previous (-1) episode of the series playing. */
export function playEpisodeOffset(delta: number) {
  const p = app.playing
  if (p?.kind !== 'Ep') return
  const i = p.episodes.findIndex((e) => e.id === p.episode.id)
  const ep = p.episodes[i + delta]
  if (!ep) return
  const finished = delta > 0 && nextEpisodeSoon()
  playEpisode(p.series, ep, p.episodes, delta > 0, false)
  // Who skips the credits has watched the episode; after playEpisode, that saves its position.
  if (finished) { markWatched(`e:${p.episode.id}`); setAgain(p, false); app.positionsVersion++; emit() }
}

let countdownTimer: number | undefined

player.onEnded = () => {
  const p = app.playing
  if (p?.kind === 'Film') { markWatched(p.movie.key); leaveMyListIfFinished(); app.positionsVersion++; back(); return }
  if (p?.kind === 'Ep') {
    markWatched(`e:${p.episode.id}`)
    leaveMyListIfFinished()
    followSeries(true)
    app.positionsVersion++
    if (!nextEpisode()) { back(); return }
    // At the end of an episode the next one starts after 10 seconds, unless cancelled.
    app.nextEpisodeCountdown = 10
    emit()
    countdownTimer = window.setInterval(() => {
      if (app.nextEpisodeCountdown == null) return
      if (app.nextEpisodeCountdown <= 1) {
        cancelCountdown()
        playEpisodeOffset(+1)
        return
      }
      app.nextEpisodeCountdown--
      emit()
    }, 1000)
  }
}

player.onFailed = () => {
  toast('Impossibile riprodurre il contenuto.', true)
  if (screen().kind === 'Player') back()
}

export function cancelCountdown() {
  clearInterval(countdownTimer)
  countdownTimer = undefined
  if (app.nextEpisodeCountdown != null) { app.nextEpisodeCountdown = null; emit() }
}

export function savePosition(force = false) {
  const p = app.playing
  const key = p?.kind === 'Film' ? p.movie.key : p?.kind === 'Ep' ? `e:${p.episode.id}` : null
  if (key && player.isActive && player.state !== 'Connecting' && player.state !== 'Reconnecting') {
    const over = recordPosition(key, player.currentPosition(), player.currentDuration())
    if (over) { leaveMyListIfFinished(); app.positionsVersion++ }
    followSeries(over)
  }
  if (force) flush()
}

function leavePlayer() {
  savePosition(true)
  jf.stopped()
  app.positionsVersion++
  cancelCountdown()
  player.stop()
  app.playing = null
}
