import { type ReactNode, memo, useEffect, useMemo, useRef, useState, useSyncExternalStore } from 'react'
import { AnimatePresence, animate, motion } from 'framer-motion'
import type { Channel, Movie, Series } from '../../../shared/model.ts'
import { progressAt, timeRange } from '../../../shared/epg.ts'
import {
  addBackHandler, app, bestVariant, choosePlaylists, ensureShortEpg, entryProgress, guideOf, inMyList, lastEpisode, openMovieEntry, openSeriesEntry, playChannel, playMovie, playSeries, toggleFavorite, toggleMyList, useApp, useAppValue,
} from '../lib/app.ts'
import { isJellyfin } from '../lib/jellyfin.ts'
import { type Title, type Tmdb, img, tmdbKey, useArt, useLookup } from '../lib/tmdb.ts'
import { haptic } from './motion.ts'
import { Icon, type IconName, useLongPress, useWide } from './ui.tsx'

// The pieces of the streaming look (netflix.css): 16:9 cards, the preview that grows out of a card, rows that turn page, the modal.

export const pageEase: [number, number, number, number] = [0.5, 0, 0.1, 1]

export const keyOf = (t: Title) => t.entry.item.key
export const nameOf = (t: Title) => t.entry.item.name
// La locandina della lista vince su quella di TMDB: la ricerca per nome a volte trova il titolo sbagliato.
export const posterOf = (t: Title) => (t.kind === 'movie' ? t.entry.item.poster : t.entry.item.cover)
/** The same poster at the size of a card: lists often link TMDB's 600x900, four times the pixels to decode while scrolling. */
const cardPoster = (t: Title, tm: Tmdb | null | undefined) => posterOf(t)?.replace(/(\/\/image\.tmdb\.org\/t\/p\/)[^/]+\//, '$1w342/') || img(tm?.poster)
const progressOf = (t: Title) => (t.kind === 'movie' ? entryProgress(t.entry) : 0)
const nowSec = () => Date.now() / 1000

/** Where the card was when its title was opened: the modal grows from there. */
let origin: DOMRect | null = null
export const takeOrigin = () => { const o = origin; origin = null; return o }

export function openTitle(t: Title, from?: DOMRect | null) {
  origin = from ?? null
  closePreview()
  if (t.kind === 'movie') openMovieEntry(t.entry)
  else openSeriesEntry(t.entry)
}

/** Starts at once, from where it was left. */
export function playTitle(t: Title) {
  closePreview()
  if (t.kind === 'movie') playMovie(bestVariant(t.entry))
  else playSeries(bestVariant(t.entry))
}

/** One observer for all the elements of a scroller: with one each, every frame measured the scroller again for all of them. */
const observers = new WeakMap<Node, Map<string, { io: IntersectionObserver; tell: Map<Element, (near: boolean) => void> }>>()

function observe(el: Element, margin: string, tell: (near: boolean) => void) {
  // The margin only counts from the element that scrolls: from the window, what is outside it is never "near".
  const root = el.parentElement!.closest('.scroll, .nx-page, .nx-modal')
  const mine = observers.get(root ?? document) ?? new Map()
  observers.set(root ?? document, mine)
  let o = mine.get(margin)
  if (!o) {
    const all = new Map<Element, (near: boolean) => void>()
    o = { tell: all, io: new IntersectionObserver((l) => l.forEach((x) => all.get(x.target)?.(x.isIntersecting)),
      // scrollMargin: also the next cards of a row that scrolls sideways (browsers without it load them as they come in).
      { root, rootMargin: margin, scrollMargin: margin } as IntersectionObserverInit) }
    mine.set(margin, o)
  }
  o.tell.set(el, tell)
  o.io.observe(el)
  return () => { o.io.unobserve(el); o.tell.delete(el) }
}

/** True once the element has come near the screen: cards ask for their artwork only then. With `leaves`, false again when it goes away. */
export function useNear<T extends HTMLElement>(margin = '250px', leaves = false) {
  const ref = useRef<T>(null)
  const [near, setNear] = useState(false)
  const done = near && !leaves
  useEffect(() => {
    if (!done && ref.current) return observe(ref.current, margin, setNear)
  }, [done, margin])
  return [ref, near] as const
}

export function RoundButton({ icon, title, onClick, play }: { icon: IconName; title: string; onClick: () => void; play?: boolean }) {
  return <button type="button" className={'nx-round' + (play ? ' play' : '')} title={title} aria-label={title} onClick={(e) => { e.stopPropagation(); onClick() }}><Icon name={icon} size={play ? 26 : 22} /></button>
}

/** The + that turns into a check, like Netflix: its two strokes rotate and stretch into place. */
export function ListMark({ on, size = 22 }: { on: boolean; size?: number }) {
  const t = { type: 'spring', stiffness: 320, damping: 19 } as const
  return (
    <svg viewBox="0 0 24 24" width={size} height={size} fill="none" stroke="currentColor" strokeWidth={2} strokeLinecap="round" style={{ flexShrink: 0, display: 'block' }} aria-hidden>
      <motion.path initial={false} transition={t} animate={{ d: on ? 'M 4.2 12.8 L 9 17.6' : 'M 5 12 L 19 12' }} />
      <motion.path initial={false} transition={t} animate={{ d: on ? 'M 9 17.6 L 20 6.6' : 'M 12 19 L 12 5' }} />
    </svg>
  )
}

/** Holding the + (or right click) opens the playlists; a tap is "La mia lista". Titles of Jellyfin are only in their own list. */
export const usePlaylistPress = (item: Movie | Series) => useLongPress(isJellyfin(item.key) ? undefined : () => { closePreview(); choosePlaylists(item) })

export function ListButton({ item }: { item: Movie | Series }) {
  const mine = inMyList(item)
  const title = mine ? 'Togli dalla mia lista' : 'Aggiungi alla mia lista'
  const press = usePlaylistPress(item)
  return <button type="button" className="nx-round" title={isJellyfin(item.key) ? title : title + ' (tieni premuto per le playlist)'} aria-label={title} {...press} onClick={(e) => { e.stopPropagation(); haptic(); toggleMyList(item) }}><ListMark on={mine} /></button>
}

/** An image that disappears if it can't be loaded, leaving what is under it. */
export function Pic({ src, className }: { src: string | null | undefined; className?: string }) {
  const [bad, setBad] = useState<string | null>(null)
  if (!src || bad === src) return null
  return <img src={src} className={className} alt="" loading="lazy" decoding="async" draggable={false} referrerPolicy="no-referrer" onError={() => setBad(src)} />
}

/** The picture of a title: the scene with the title on it, else the scene, else the poster over its own blur. */
function TitlePicture({ t, tm, near }: { t: Title; tm: Tmdb | null | undefined; near: boolean }) {
  const art = useArt(tm, near)
  const poster = cardPoster(t, tm)
  const scene = art?.card ? img(art.card, 'w500') : art || !tm ? img(tm?.backdrop, 'w500') : null
  // Until the artwork answers the card stays plain: no picture that changes under the eyes.
  if (!near) return null
  return (
    <>
      {scene ? <Pic src={scene} /> : (art || tm === null) && <><Pic src={poster} className="blur" /><Pic src={poster} className="fit" /></>}
      {!art?.card && <div className="name clamp3">{tm?.title || nameOf(t)}</div>}
    </>
  )
}

type CardProps = { t: Title; known?: Tmdb | null; badge?: string | null; top?: boolean; play?: boolean; still?: boolean; onLong?: () => void }

/** One title. The pointer resting on it opens the preview; on the phone it is a poster. */
export const TitleCard = memo(function TitleCard({ t, known, badge, top, play, still, onLong }: CardProps) {
  const wide = useWide()
  const [ref, near] = useNear<HTMLDivElement>()
  useAppValue(tmdbKey)
  // On the phone the card is the poster of the list: TMDB is asked only when there is none.
  const tm = useLookup(t.kind, nameOf(t), t.entry.item.year, known ?? t.tmdb, near && (wide || !posterOf(t)))
  const p = useAppValue(() => progressOf(t))
  const press = useLongPress(onLong && (() => { closePreview(); onLong() }))
  const hover = useHover(() => ({ kind: 'title', t, tm, onLong }))
  const go = () => (play ? playTitle(t) : openTitle(t, ref.current?.getBoundingClientRect()))
  return (
    <div ref={ref} className={'nx-card' + (wide ? '' : ' poster')} role="button" tabIndex={0} aria-label={nameOf(t)}
      onClick={(e) => { e.stopPropagation(); go() }} onKeyDown={(e) => { if (e.key === 'Enter') go() }} {...press} {...(still ? {} : hover)}>
      {wide ? <TitlePicture t={t} tm={tm} near={near} />
        : near && (cardPoster(t, tm) ? <Pic src={cardPoster(t, tm)} /> : <div className="name clamp3">{nameOf(t)}</div>)}
      {top && <div className="nx-top10">TOP<b>10</b></div>}
      {badge && !(p > 0) && <div className="nx-ribbon">{badge}</div>}
      {p > 0 && p < 1 && <div className="nx-line"><i style={{ width: `${p * 100}%` }} /></div>}
    </div>
  )
})

/** Top 10: the big outlined number with the poster next to it. */
export const RankCard = memo(function RankCard({ t, n }: { t: Title; n: number }) {
  const ref = useRef<HTMLDivElement>(null)
  const hover = useHover(() => ({ kind: 'title', t, tm: t.tmdb }))
  const go = () => openTitle(t, ref.current?.getBoundingClientRect())
  return (
    <div ref={ref} className="nx-rank" role="button" tabIndex={0} aria-label={`${n}. ${nameOf(t)}`} onClick={go} onKeyDown={(e) => { if (e.key === 'Enter') go() }} {...hover}>
      <svg viewBox="0 0 100 114" preserveAspectRatio="xMaxYMid meet" aria-hidden>
        <text x="96" y="110" textAnchor="end" fontSize="148" fontWeight="900" letterSpacing={n === 10 ? -22 : -6} fill="var(--bg)" stroke="var(--text3)" strokeWidth="2.5" textLength={n === 10 ? 118 : undefined} lengthAdjust="spacingAndGlyphs">{n}</text>
      </svg>
      <div className="nx-card"><Pic src={cardPoster(t, t.tmdb)} /></div>
    </div>
  )
})

// --- live channels ------------------------------------------------------------------------------------

export function ChannelLogo({ ch }: { ch: Channel }) {
  return <div className="logo"><span>{ch.initials}</span>{ch.logo && <LogoOver src={ch.logo} />}</div>
}

/** The logo hides the initials under it only once it is there. */
function LogoOver({ src }: { src: string }) {
  return <img src={src} alt="" loading="lazy" draggable={false} referrerPolicy="no-referrer" style={{ position: 'absolute', inset: 0, width: '100%', height: '100%' }}
    onLoad={(e) => { const s = e.currentTarget.previousElementSibling as HTMLElement | null; if (s) s.style.visibility = 'hidden' }} onError={(e) => { e.currentTarget.style.display = 'none' }} />
}

export const ChannelCard = memo(function ChannelCard({ ch, playlist, onInfo }: { ch: Channel; playlist: Channel[]; onInfo: (ch: Channel, playlist: Channel[]) => void }) {
  useAppValue(() => app.epgVersion)
  const on = useAppValue(() => ch.streamId === app.settings.lastStreamId)
  const fav = useAppValue(() => app.favorites.has(ch.streamId))
  const [now] = guideOf(ch)
  const hover = useHover(() => ({ kind: 'channel', ch, playlist, onInfo }))
  const go = () => { closePreview(); playChannel(ch, playlist) }
  const press = useLongPress(() => { closePreview(); onInfo(ch, playlist) })
  return (
    <div className={'nx-card nx-channel' + (on ? ' now' : '')} role="button" tabIndex={0} aria-label={ch.name}
      onClick={go} onKeyDown={(e) => { if (e.key === 'Enter') go() }} {...press} {...hover}>
      <ChannelLogo ch={ch} />
      {ch.num > 0 && <div className="num">{ch.num}</div>}
      {fav && <Icon name="star" size={16} color="var(--star)" style={{ position: 'absolute', right: 8, top: 8 }} />}
      <div className="what"><b className="ellipsis">{ch.name}</b><span className="ellipsis">{now?.title ?? 'In diretta'}</span></div>
      {now && <div className="nx-line"><i style={{ width: `${progressAt(now, nowSec()) * 100}%` }} /></div>}
    </div>
  )
})

// --- preview: 420 ms on a card and it grows to 1.5 times, over the others --------------------------------

type Preview =
  | { kind: 'title'; t: Title; tm: Tmdb | null | undefined; onLong?: () => void }
  | { kind: 'channel'; ch: Channel; playlist: Channel[]; onInfo: (ch: Channel, playlist: Channel[]) => void }
let preview: (Preview & { rect: DOMRect }) | null = null
let timer: number | undefined
const subs = new Set<() => void>()
const setPreview = (p: typeof preview) => { preview = p; subs.forEach((s) => s()) }
export function closePreview() { clearTimeout(timer); if (preview) setPreview(null) }

/** The page under the preview. */
let under: Element | null = null
/**
 * The preview is outside the page that scrolls: the wheel turned on it is passed to the page. preventDefault, or
 * Chrome keeps the whole turn of the wheel on the preview, even after it is gone, until the mouse moves.
 */
function wheelUnder(e: WheelEvent) {
  if (e.ctrlKey) return // zoom
  e.preventDefault()
  under?.scrollBy(0, e.deltaY)
}

function useHover(make: () => Preview) {
  const last = useRef(make)
  last.current = make
  return {
    onPointerEnter: (e: React.PointerEvent<HTMLElement>) => {
      if (e.pointerType !== 'mouse') return
      const el = e.currentTarget
      clearTimeout(timer)
      // A card that has gone away meanwhile must not open its preview.
      timer = window.setTimeout(() => {
        if (!el.isConnected) return
        under = el.closest('.scroll, .nx-page')
        setPreview({ ...last.current(), rect: el.getBoundingClientRect() })
      }, 420)
    },
    onPointerLeave: () => clearTimeout(timer),
  }
}

export function PreviewHost() {
  const p = useSyncExternalStore((l) => { subs.add(l); return () => subs.delete(l) }, () => preview)
  useApp()
  const box = useRef<HTMLDivElement | null>(null)
  // On the element and not in the effect: it must last while the preview closes.
  const attach = useRef((el: HTMLDivElement | null) => { box.current = el; el?.addEventListener('wheel', wheelUnder, { passive: false }) }).current
  useEffect(() => {
    if (!p) return
    const move = (e: PointerEvent) => {
      const r = box.current?.getBoundingClientRect()
      // Not closePreview: the card just entered has already started its own timer.
      if (r && (e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom)) setPreview(null)
    }
    window.addEventListener('pointermove', move)
    window.addEventListener('wheel', closePreview, { passive: true })
    window.addEventListener('resize', closePreview)
    return () => { window.removeEventListener('pointermove', move); window.removeEventListener('wheel', closePreview); window.removeEventListener('resize', closePreview) }
  }, [p])
  useEffect(() => closePreview, [])
  let style = {}
  if (p) {
    const w = Math.max(280, p.rect.width * 1.5)
    const h = w * 0.5625 + 150
    const pad = parseFloat(getComputedStyle(document.documentElement).getPropertyValue('--pad')) || 48
    const edge = Math.min(pad, p.rect.left > 0 ? p.rect.left : pad)
    const left = Math.min(Math.max(p.rect.left + p.rect.width / 2 - w / 2, edge), innerWidth - w - edge)
    style = { width: w, left, top: Math.min(Math.max(p.rect.top + p.rect.height / 2 - h / 2, 8), innerHeight - h - 8) }
  }
  return (
    <AnimatePresence>
      {p && (
        <motion.div key={p.kind === 'title' ? keyOf(p.t) : p.ch.streamId} ref={attach} className="nx nx-pop" style={style}
          initial={{ scale: 0.667, opacity: 0 }} animate={{ scale: 1, opacity: 1 }} exit={{ scale: 0.667, opacity: 0, transition: { duration: 0.16 } }}
          transition={{ scale: { duration: 0.3, ease: [0.2, 0.6, 0.2, 1] }, opacity: { duration: 0.05 } }}>
          {p.kind === 'title' ? <TitlePreview p={p} box={box} /> : <ChannelPreview p={p} />}
        </motion.div>
      )}
    </AnimatePresence>
  )
}

function TitlePreview({ p, box }: { p: Extract<Preview, { kind: 'title' }>; box: React.RefObject<HTMLDivElement | null> }) {
  const { t, tm } = p
  const it = t.entry.item
  const done = progressOf(t)
  const open = () => openTitle(t, box.current?.getBoundingClientRect())
  const tags = tm?.genres?.length ? tm.genres : t.kind === 'tv' && t.entry.item.genre ? t.entry.item.genre.split(/[,/]/).slice(0, 3).map((g) => g.trim()) : []
  return (
    <>
      <div className="nx-card" onClick={open}><TitlePicture t={t} tm={tm} near /></div>
      <div className="body">
        <div className="ctl">
          <RoundButton play icon="play_arrow" title="Riproduci" onClick={() => playTitle(t)} />
          <ListButton item={it} />
          {p.onLong && <RoundButton icon="close" title="Rimuovi dalla riga" onClick={() => { closePreview(); p.onLong?.() }} />}
          <div style={{ flex: 1 }} />
          <RoundButton icon="keyboard_arrow_down" title="Altre info" onClick={open} />
        </div>
        {done > 0 && done < 1 && <div className="nx-line" style={{ position: 'static', marginBottom: 12 }}><i style={{ width: `${done * 100}%` }} /></div>}
        <div className="nx-meta" style={{ marginBottom: 12 }}>
          <span>{t.kind === 'movie' ? 'Film' : 'Serie'}</span>
          {it.rating > 0 && <span className="nx-box">★ {it.rating.toFixed(1)}</span>}
          {it.year && <span>{it.year.slice(0, 4)}</span>}
          {t.entry.variants.length > 1 && <span className="nx-hd">{t.entry.variants.length} versioni</span>}
        </div>
        {tags.length > 0 && <div className="nx-dots" style={{ flexWrap: 'nowrap', overflow: 'hidden', whiteSpace: 'nowrap' }}>{tags.map((g) => <span key={g}>{g}</span>)}</div>}
      </div>
    </>
  )
}

function ChannelPreview({ p }: { p: Extract<Preview, { kind: 'channel' }> }) {
  const { ch, playlist } = p
  useEffect(() => ensureShortEpg(ch), [ch])
  const [now, next] = guideOf(ch)
  const fav = app.favorites.has(ch.streamId)
  const info = () => { closePreview(); p.onInfo(ch, playlist) }
  const play = () => { closePreview(); playChannel(ch, playlist) }
  return (
    <>
      <div className="nx-card nx-channel" onClick={play}><ChannelLogo ch={ch} />
        <div className="nx-ribbon">In diretta</div>
      </div>
      <div className="body">
        <div className="ctl">
          <RoundButton play icon="play_arrow" title="Guarda" onClick={play} />
          <RoundButton icon={fav ? 'check' : 'add'} title={fav ? 'Togli dai preferiti' : 'Aggiungi ai preferiti'} onClick={() => toggleFavorite(ch)} />
          <RoundButton icon="playlist_add" title="Aggiungi a una playlist" onClick={() => { closePreview(); choosePlaylists(ch) }} />
          <div style={{ flex: 1 }} />
          <RoundButton icon="keyboard_arrow_down" title="Guida del canale" onClick={info} />
        </div>
        <div className="nx-meta" style={{ marginBottom: 8, flexWrap: 'nowrap' }}><span className="ellipsis">{ch.name}</span>{now && <span className="nx-box" style={{ whiteSpace: 'nowrap' }}>{timeRange(now)}</span>}</div>
        {now ? <div className="clamp2" style={{ fontWeight: 600, lineHeight: '20px' }}>{now.title}</div> : next && <div className="ellipsis" style={{ color: 'var(--text2)' }}>Dopo: {next.title}</div>}
      </div>
    </>
  )
}

// --- rows ------------------------------------------------------------------------------------------------

/** How far each row was scrolled, to find it again coming back. */
const rowX = new Map<string, number>()

export function Row({ id, title, onAll, tool, children }: { id: string; title: string; onAll?: () => void; tool?: ReactNode; children: ReactNode[] }) {
  const ref = useRef<HTMLDivElement>(null)
  const [at, setAt] = useState({ start: true, fits: true })
  // Only the cards on screen until the row is touched: scrolling the page brings in a row every few frames, and most go by unseen.
  const [all, setAll] = useState(() => (rowX.get(id) ?? 0) > 0)
  const wake = () => { setAll(true); measure() }
  const measure = () => {
    const el = ref.current
    if (!el) return
    const s = { start: el.scrollLeft < 4, fits: el.scrollWidth <= el.clientWidth + 4 }
    setAt((a) => (a.start === s.start && a.fits === s.fits ? a : s))
  }
  useEffect(() => { const x = rowX.get(id); if (ref.current && x) ref.current.scrollLeft = x }, [id])
  // The arrows show with the mouse on the row: measuring at every render made the browser lay out the page once more per row.
  useEffect(() => { if (all) measure() }, [all])
  /** A page of whole cards; after the last page it starts again. */
  const page = (d: number) => {
    const el = ref.current
    const first = el?.firstElementChild as HTMLElement | null
    if (!el || !first) return
    closePreview()
    const step = first.offsetWidth + 8
    const by = Math.max(1, Math.round((el.clientWidth - 2 * first.offsetLeft) / step)) * step
    const max = el.scrollWidth - el.clientWidth
    const to = d > 0 && el.scrollLeft >= max - 4 ? 0 : Math.min(max, Math.max(0, Math.round((el.scrollLeft + d * by) / step) * step))
    animate(el.scrollLeft, to, { duration: 0.75, ease: pageEase, onUpdate: (v) => { el.scrollLeft = v } })
  }
  return (
    <section className="nx-row" onPointerEnter={wake} onPointerDown={wake} onFocus={wake}>
      <header><h2>{title}</h2>{tool}{onAll && <button type="button" className="nx-all" onClick={onAll}>Esplora tutti<Icon name="chevron_right" size={20} /></button>}</header>
      <div className="nx-track">
        <div ref={ref} className="nx-slider" onScroll={(e) => { rowX.set(id, e.currentTarget.scrollLeft); measure() }}>{all ? children : children.slice(0, 8)}</div>
        {!at.start && <button type="button" className="nx-arrow" style={{ left: 'calc(var(--pad) - 14px)' }} aria-label="Indietro" onClick={() => page(-1)}><Icon name="chevron_left" /></button>}
        {!at.fits && <button type="button" className="nx-arrow" style={{ right: 'calc(var(--pad) - 14px)' }} aria-label="Avanti" onClick={() => page(1)}><Icon name="chevron_right" /></button>}
      </div>
    </section>
  )
}

/** `still`: without the pulse, for the rows off screen. A hundred of them pulsing kept the processor at 100% even with the page still. */
export function RowSkeleton({ still }: { still?: boolean }) {
  return <section className="nx-row"><header /><div className="nx-slider" style={{ overflow: 'clip' }}>{Array.from({ length: 6 }, (_, i) => <div key={i} className="nx-skel" style={still ? { animation: 'none' } : { animationDelay: `${i * 0.2}s` }} />)}</div></section>
}

/**
 * Keeps its row only while it is near the screen: a list can have a hundred categories of 36 cards. The skeleton
 * is as tall as the row, so nothing moves. The row is built again when `deps` change, not at every change of the app.
 */
export function LazyRow({ children, deps }: { children: () => ReactNode; deps: unknown[] }) {
  const [ref, near] = useNear<HTMLDivElement>('700px', true)
  const row = useMemo(() => (near ? children() : null), [near, ...deps])
  return <div ref={ref}>{row ?? <RowSkeleton still />}</div>
}

// --- menu and modal -----------------------------------------------------------------------------------------

export function DropMenu({ label, items, right, onPick }: { label: string; items: { id: string; name: string; on?: boolean }[]; right?: boolean; onPick: (id: string) => void }) {
  const [open, setOpen] = useState(false)
  const ref = useRef<HTMLDivElement>(null)
  useOutside(ref, open, () => setOpen(false))
  return (
    <div ref={ref} className={'nx-menu' + (open ? ' open' : '') + (right ? ' right' : '')}>
      <button type="button" aria-expanded={open} onClick={() => setOpen(!open)}>{label}<Icon name="arrow_drop_down" /></button>
      {open && <div className="nx-drop">{items.map((i) => <button type="button" key={i.id} style={i.on ? { color: 'var(--accent)' } : undefined} onClick={() => { setOpen(false); onPick(i.id) }}>{i.name}</button>)}</div>}
    </div>
  )
}

export function useOutside(ref: React.RefObject<HTMLElement | null>, active: boolean, close: () => void) {
  const c = useRef(close)
  c.current = close
  useEffect(() => {
    if (!active) return
    const down = (e: PointerEvent) => { if (!ref.current?.contains(e.target as Node)) c.current() }
    const key = (e: KeyboardEvent) => { if (e.key === 'Escape') { e.stopPropagation(); c.current() } }
    window.addEventListener('pointerdown', down)
    window.addEventListener('keydown', key, true)
    return () => { window.removeEventListener('pointerdown', down); window.removeEventListener('keydown', key, true) }
  }, [active, ref])
}

/** The card of a title over the page: grows from the card that was clicked. */
export function Modal({ label, onClose, children }: { label: string; onClose: () => void; children: ReactNode }) {
  const wide = useWide()
  const [from] = useState(takeOrigin)
  const box = useRef<HTMLDivElement>(null)
  const close = useRef(onClose)
  close.current = onClose
  useEffect(() => {
    box.current?.focus({ preventScroll: true })
    const key = (e: KeyboardEvent) => { if (e.key === 'Escape') close.current() }
    window.addEventListener('keydown', key)
    return () => window.removeEventListener('keydown', key)
  }, [])
  const w = Math.min(856, innerWidth - 48)
  const start = !wide ? { y: 60, opacity: 0 } : from
    ? { opacity: 0.4, scale: from.width / w, x: from.left + from.width / 2 - innerWidth / 2, y: from.top - 32 }
    : { opacity: 0, scale: 0.9 }
  return (
    <motion.div className="nx nx-modal" onClick={onClose} initial={{ backgroundColor: 'rgba(0,0,0,0)' }} animate={{ backgroundColor: wide ? 'rgba(0,0,0,.7)' : '#050505' }} exit={{ opacity: 0 }} transition={{ duration: 0.25 }}>
      <motion.div ref={box} role="dialog" aria-modal aria-label={label} tabIndex={-1} className="nx-detail" style={{ transformOrigin: '50% 0', outline: 'none' }} onClick={(e) => e.stopPropagation()}
        initial={start} animate={{ opacity: 1, scale: 1, x: 0, y: 0 }} exit={wide ? { opacity: 0, scale: 0.92 } : { opacity: 0, y: 60 }} transition={{ duration: 0.4, ease: pageEase, opacity: { duration: 0.2 } }}>
        <button type="button" className="nx-close" aria-label="Chiudi" onClick={onClose}><Icon name="close" /></button>
        {children}
      </motion.div>
    </motion.div>
  )
}

/** Browser Back closes a panel that is not a screen of the app. */
export function useBack(active: boolean, close: () => void) {
  const c = useRef(close)
  c.current = close
  useEffect(() => (active ? addBackHandler(() => { c.current(); return true }) : undefined), [active])
}

export const watchedAt = (t: Title) => (t.kind === 'tv' ? lastEpisode(t.entry.item.seriesId)?.u ?? 0 : Math.max(...t.entry.variants.map((m) => app.pos.positions[m.key]?.u ?? 0)))
