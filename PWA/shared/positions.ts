import type { Episode, Op, PositionEntry } from './model.ts'

// PositionStore of the native apps (data/Store.kt): where films and episodes were left, which were
// watched and the last episode opened of each series. Keys: "m:{id}" films, "e:{id}" episodes.

export type Positions = {
  positions: Record<string, PositionEntry>
  watched: Set<string>
  /** When a film was watched, ms. */
  watchedAt?: Record<string, number>
  lastEpisode: Record<string, { id: string; u: number }>
}

/** Where to resume from (0 = from the start). Never the first 30 s nor the last 90 s. */
export function resumeMs(s: Positions, key: string): number {
  const e = s.positions[key]
  if (!e) return 0
  return e.p > 30_000 && (e.d <= 0 || e.d - e.p > 90_000) ? e.p : 0
}

export function progress(s: Positions, key: string): number {
  if (s.watched.has(key)) return 1
  const e = s.positions[key]
  return e && e.d > 0 ? Math.min(0.99, Math.max(0, e.p / e.d)) : 0
}

/** How long before the end "Prossimo episodio" shows: 3 minutes, less in short episodes (22 minutes: about one and a half). */
export const creditsMs = (d: number) => Math.min(180_000, d * 0.07)

/** The first episode still to watch after [id]; null while none is out (or the list no longer has [id]). */
export function episodeAfter(episodes: Episode[], id: string, watched: Set<string>): Episode | null {
  const i = episodes.findIndex((e) => e.id === id)
  return i < 0 ? null : episodes.slice(i + 1).find((e) => !watched.has(`e:${e.id}`)) ?? null
}

/**
 * The episode to resume from: the last opened if not finished, else the first one still to watch after it, else the next one.
 * With none opened, the first still to watch: some may be marked as watched by hand.
 */
export function episodeToResume(episodes: Episode[], last: string | undefined, watched: Set<string>): Episode | null {
  const i = episodes.findIndex((e) => e.id === last)
  const over = (e: Episode) => watched.has(`e:${e.id}`)
  if (i >= 0 && !over(episodes[i])) return episodes[i]
  return episodes.slice(i + 1).find((e) => !over(e)) ?? episodes[i + 1] ?? episodes[i] ?? null
}

/** The rule of PositionStore.update: what a reached position becomes (null = nothing to record). Over from the closing credits on. */
export function positionOp(key: string, p: number, d: number): Op | null {
  if (d <= 0 || p <= 0) return null
  if (p >= d * 0.95 || d - p < Math.max(90_000, creditsMs(d))) return { op: 'watched', key }
  if (p < 30_000) return null
  return { op: 'position', key, p: Math.round(p), d: Math.round(d) }
}

/** The playlist "Da rivedere": films, series and episodes marked by hand. The same id in every app, whatever it is renamed to. */
export const AGAIN_ID = 'p-rivedere'
export const AGAIN_NAME = 'Da rivedere'

export const MAX_POSITIONS = 600
