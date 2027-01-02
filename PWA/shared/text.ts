// TextHelpers of the native app (data/Models.kt), line by line.

/** Lowercase, no accents nor punctuation: search doesn't tell "Città" from "citta". */
export function normalize(s: string): string {
  // Σ apart: lowercased inside a word it depends on its place, the native apps do one letter at a time.
  return s.normalize('NFD').replace(/\p{Mn}+/gu, '').replace(/[^\p{L}\p{N}]+/gu, ' ').replaceAll('Σ', 'σ').toLowerCase().trim()
}

/**
 * The collections that answer a search, by name or by initials ("mcu"). "Saga di Harry Potter" looks for Harry Potter, "collezioni" gives them all;
 * otherwise 12 at most: they come before films and series.
 */
export function searchSagas<T>(all: T[], q: string, title: (t: T) => string): T[] {
  const asked = normalize(q)
  if (asked.length < 2) return []
  const words = asked.replace(/\b(collezion[ei]|saga)( di)?\b/g, ' ').split(' ').filter((w) => w !== '')
  if (!words.length) return all
  return all.filter((s) => {
    const name = normalize(title(s))
    const key = `${name} ${name.split(' ').map((w) => w[0]).join('')}`
    return words.every((w) => key.includes(w))
  }).slice(0, 12)
}

const letterOrDigit = (c: string) => /[\p{L}\p{N}]/u.test(c)

export function initials(name: string): string {
  const parts = name.split(/[ \-_|:]/).filter((p) => [...p].some(letterOrDigit))
  if (parts.length === 0) return 'TV'
  if (parts.length === 1) return [...parts[0]].filter(letterOrDigit).slice(0, 2).join('').toUpperCase()
  return parts.slice(0, 2).map((p) => [...p].find(letterOrDigit)!.toUpperCase()).join('')
}

const pad = (n: number) => String(n).padStart(2, '0')

export function formatTime(ms: number): string {
  const t = Math.floor(Math.max(0, ms) / 1000)
  const h = Math.floor(t / 3600)
  const m = Math.floor((t % 3600) / 60)
  const s = t % 60
  return h > 0 ? `${h}:${pad(m)}:${pad(s)}` : `${m}:${pad(s)}`
}

export function clock(unixSec: number): string {
  const d = new Date(unixSec * 1000)
  return `${pad(d.getHours())}:${pad(d.getMinutes())}`
}

export function joinMeta(...parts: (string | null | undefined)[]): string {
  return parts.filter((p) => p != null && p.trim() !== '').join('  ·  ')
}

// Quality, codec and language tags that panels add to titles ("Film (2020) FHD", "Film 4K HDR").
const qualityTags = new Set([
  '4k', 'uhd', '2160p', 'fhd', '1080p', '1080i', 'hd', '720p', 'sd', '576p', '480p',
  'hdr', 'hdr10', 'dv', 'hevc', 'h265', 'x265', 'h264', 'x264', '10bit',
  '3d', 'ita', 'eng', 'subita', 'multisub', 'bluray', 'bdrip', 'webdl', 'webrip', 'dvdrip',
])
const langPrefix = /^\s*[[(|]?\s*[A-Z]{2,3}\s*[\])|:-]\s*/

const variantKeys = new Map<string, string>()

/** Key that recognizes the same title published more than once. Kept once found: the same names are grouped again at every row and page. */
export function variantKey(name: string): string {
  let key = variantKeys.get(name)
  if (key === undefined) {
    const words = normalize(name.replace(langPrefix, '')).split(' ').filter((w) => w !== '' && !qualityTags.has(w))
    key = words.length === 0 ? normalize(name) : words.join(' ')
    variantKeys.set(name, key)
  }
  return key
}

// Only video quality tags: other languages and audio stay separate channels.
const channelQualityTags = new Set([
  '4k', 'uhd', '2160p', 'fhd', 'full', '1080p', '1080i', 'hd', '720p', 'sd', '576p', '576i', '480p',
  'hdr', 'hevc', 'h265', 'h264', '50fps', '60fps', 'hq', 'lq',
])

/** Key that recognizes the same channel in different qualities ("Rai 1 FHD", "Rai 1 4K"). */
export function channelKey(name: string): string {
  const n = normalize(name)
  const words = n.split(' ').filter((w) => w !== '' && !channelQualityTags.has(w))
  return words.length === 0 ? n : words.join(' ')
}

/** Quality from the name, to try the best first: 4K 4, FHD 3, HD 2, no tag 1, SD 0. */
export function qualityRank(name: string): number {
  const words = normalize(name).split(' ')
  const has = (...tags: string[]) => words.some((w) => tags.includes(w))
  return has('4k', 'uhd', '2160p') ? 4 : has('fhd', 'full', '1080p', '1080i') ? 3 : has('hd', '720p') ? 2
    : has('sd', '576p', '576i', '480p') ? 0 : 1
}

/** Mb/s each quality needs to play smoothly, by qualityRank: SD, no tag, HD, FHD, 4K. */
const qualityMbps = [2, 4, 5, 9, 25]
export const qualityLabels = ['SD', 'qualità standard', 'HD', 'FHD', '4K']

/** The qualities to choose from in the player: index in ranks and label, best first, one per quality. */
export function qualityChoices(ranks: number[]): { index: number; label: string }[] {
  const seen = new Set<number>()
  return ranks.map((r, index) => ({ r, index })).filter(({ r }) => !seen.has(r) && !!seen.add(r))
    .sort((a, b) => b.r - a.r)
    .map(({ r, index }) => ({ index, label: qualityLabels[r][0].toUpperCase() + qualityLabels[r].slice(1) }))
}

/** The version to start from with [mbps] of speed: the best quality it carries, else the lowest. */
export function pickBySpeed(ranks: number[], mbps: number): number {
  let pick = -1
  ranks.forEach((r, i) => { if (qualityMbps[r] <= mbps && (pick < 0 || r > ranks[pick])) pick = i })
  return pick >= 0 ? pick : ranks.indexOf(Math.min(...ranks))
}

/** The version in the quality chosen: that one, else the best below it, else the lowest. */
export const pickByRank = (ranks: number[], rank: number) => pickBySpeed(ranks, qualityMbps[rank])

/** "Rai 1 FHD" → "Rai 1": the name shown for a grouped channel. */
export function withoutQuality(name: string): string {
  const s = name.split(' ').filter((w) => { const n = normalize(w); return w !== '' && (n === '' || !channelQualityTags.has(n)) })
    .join(' ').trim().replace(/[\s|:([-]+$/, '')
  return s || name
}

/** The quality tags in the title, to tell the versions apart ("4K HDR", "FHD"). */
export function qualityOf(name: string): string | null {
  const tags = [...new Set(normalize(name).split(' ').filter((w) => qualityTags.has(w)))]
  return tags.length ? tags.map((t) => t.toUpperCase()).join(' ') : null
}

/** A title in the lists: if it is published more than once it collects every version. */
export type Entry<T> = { item: T; variants: T[] }

export const hasVariants = <T>(e: Entry<T>) => e.variants.length > 1
export const variantsText = <T>(e: Entry<T>) => `${e.variants.length} versioni`

/** Groups the copies of the same title; the first in list order stays. */
export function groupVariants<T>(items: T[], name: (t: T) => string): Entry<T>[] {
  const groups = new Map<string, T[]>()
  for (const it of items) {
    const k = variantKey(name(it))
    const g = groups.get(k)
    if (g) g.push(it)
    else groups.set(k, [it])
  }
  return [...groups.values()].map((v) => ({ item: v[0], variants: v }))
}

/** "★ 7.5" like String.format(Locale.ROOT, "%.1f"). */
export const stars = (rating: number) => (rating > 0 ? '★ ' + rating.toFixed(1) : null)

export function episodeLabel(e: { season: number; number: number }) {
  return `S${e.season} E${e.number}`
}

/** Season 0 holds the specials. */
export const seasonName = (n: number) => (n === 0 ? 'Speciali' : `Stagione ${n}`)

/** Many providers cut the plots ("…"): the first whole one wins, or the longest when they are all cut. */
export function fullPlot(...plots: (string | null | undefined)[]): string | null {
  const all = plots.map((p) => p?.trim() ?? '').filter(Boolean)
  return all.find((p) => !/(…|\.{3})[\s"»”)\]]*$/.test(p)) ?? all.sort((a, b) => b.length - a.length)[0] ?? null
}

export function episodeTitle(e: { title: string; number: number }) {
  return e.title.trim() === '' ? `Episodio ${e.number}` : e.title
}

export function episodeDuration(e: { durationSecs: number }) {
  return e.durationSecs > 0 ? `${Math.max(1, Math.round(e.durationSecs / 60))} min` : ''
}
