// The catalog as the screens use it, the same fields as the native data classes (data/Models.kt).
// Lists travel from the server as compact arrays (see the server's lists.ts) and become these.

export type Category = { id: string; name: string }

export type Channel = {
  streamId: number
  num: number
  name: string
  logo: string | null
  categoryId: string | null
  epgId: string | null
  searchKey: string
  initials: string
  /** The other qualities of the same channel ("Rai 1 HD", "Rai 1 4K"): tried when the stream stalls. */
  alternates?: number[]
  /** qualityRank of each version, this one first, then the alternates. */
  ranks?: number[]
}

export type Movie = {
  streamId: number
  name: string
  poster: string | null
  categoryId: string | null
  ext: string
  year: string | null
  rating: number
  added: number
  searchKey: string
  initials: string
  key: string
  meta: string
}

export type Series = {
  seriesId: number
  name: string
  cover: string | null
  categoryId: string | null
  year: string | null
  rating: number
  plot: string | null
  genre: string | null
  searchKey: string
  initials: string
  key: string
  meta: string
}

export type Episode = {
  id: string
  seriesId: number
  season: number
  number: number
  title: string
  extension: string
  durationSecs: number
  plot: string | null
  image: string | null
  /** When the provider added it, Unix seconds (0 = unknown). */
  added: number
}

/** Unix seconds. */
export type Programme = { start: number; stop: number; title: string; description: string | null }

export type VodInfo = {
  plot: string | null
  genre: string | null
  year: string | null
  duration: string | null
  director: string | null
  cast: string | null
  /** "4K", "FHD"…, when it is not in the name (Jellyfin). */
  quality?: string
}

export type SeriesInfo = {
  plot: string | null
  genre: string | null
  year: string | null
  cast: string | null
  episodes: Episode[]
}

/** Compact lists sent by GET /api/lists/<kind>: arrays instead of objects, a third of the size. */
export type CompactLive = { categories: [string, string][]; items: [number, number, string, string | null, string | null, string | null][] }
export type CompactMovies = { categories: [string, string][]; items: [number, string, string | null, string | null, string | null, string | null, number, number][] }
export type CompactSeries = { categories: [string, string][]; items: [number, string, string | null, string | null, string | null, number, string | null, string | null][] }

/** Per account data kept on the server: the same shape as the native positions.json, plus favorites. */
export type PositionEntry = { p: number; d: number; u: number }
export type Playlist = {
  name: string
  /** When it was made: the order they are shown in. */
  u: number
  items: Record<string, number>
}

export type UserState = {
  revision: number
  favorites: number[]
  positions: Record<string, PositionEntry>
  watched: string[]
  /** When each film was watched, ms; not there for those watched before it was kept. Absent on servers before 2.57. */
  watchedAt?: Record<string, number>
  lastEpisode: Record<string, { id: string; u: number }>
  /** "La mia lista": films ("m:{id}") and series ("s:{id}") with when they were added. */
  myList: Record<string, number>
  /** Playlists made by the user, by id: same keys as "La mia lista". Absent on servers before 2.52. */
  playlists?: Record<string, Playlist>
  /** Playlists take channels ("c:{id}") and episodes too. Absent on servers before 2.56. */
  playlistAny?: boolean
  hideAdult: boolean
  /** Profiles of the account, with the names and pictures chosen on any device. */
  profiles?: { id: number; name: string; hasPin: boolean; pinLength?: number; avatar?: string }[]
  /** TMDB key of the account, for "Film e serie" on every device; absent if it was never set. */
  tmdbKey?: string
  /** The IPTV account is set (its password never leaves the server). */
  xtream: { server: string; username: string } | null
  /** The user's Jellyfin, whose requests go through /jellyfin/. One per profile. null: never set on the main profile, a native app that has its own hands it over; false: not there; absent on servers before 2.55. */
  jellyfin?: Jellyfin | false | null
}

export type Jellyfin = { url: string; userId: string; username: string; serverName: string }

/** One change sent by a client (POST /api/ops), applied with the native rules. */
export type Op =
  | { op: 'position'; key: string; p: number; d: number }
  | { op: 'watched'; key: string }
  | { op: 'forgetPosition'; key: string }
  /** "u" only when it isn't being opened now: a new episode brings the series back at the time it came out. */
  | { op: 'lastEpisode'; seriesId: number; id: string; u?: number }
  | { op: 'forgetSeries'; seriesId: number }
  | { op: 'favorite'; streamId: number; on: boolean }
  | { op: 'myList'; key: string; on: boolean }
  /** Makes the playlist, or renames it. The id is chosen by the client. */
  | { op: 'playlist'; id: string; name: string }
  | { op: 'playlistDelete'; id: string }
  | { op: 'playlistItem'; id: string; key: string; on: boolean }
  | { op: 'hideAdult'; on: boolean }
  | { op: 'tmdbKey'; key: string }
