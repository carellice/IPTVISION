import { type ReactNode, useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { Channel, Movie, Series } from '../../../shared/model.ts'
import { AGAIN_ID } from '../../../shared/positions.ts'
import { type Seen, seenGroups } from '../../../shared/seen.ts'
import { groupVariants, normalize, variantKey } from '../../../shared/text.ts'
import { DropMenu, LazyRow, ListMark, Pic, RankCard, Row, RowSkeleton, TitleCard, keyOf, nameOf, openTitle, playTitle, posterOf, useBack, usePlaylistPress, watchedAt } from '../components/cards.tsx'
import { AlertDialog, Empty, Icon, IconButton, Loading, Pill, TextField, useWide } from '../components/ui.tsx'
import { haptic } from '../components/motion.ts'
import { VirtualGrid } from '../components/virtual.tsx'
import {
  type CategoryKind, app, channelPlaylists, channelsIn, closeCategory, editPlaylist, inMyList, leaveCategory, moviesFor, moviesIn, openCategory, openCategoryHit, pageScroll, removeMovieFromContinue, removeSeriesFromContinue, seenEntries, seriesFor, seriesIn, setCategoryKind, setSection, toggleMyList, togglePlaylist, useApp,
} from '../lib/app.ts'
import { ALL_ID, CONTINUE_ID, FAVORITES_ID, type Library, MYLIST_ID, PLAYLIST_ID, type Section } from '../lib/library.ts'
import { type CatalogIndex, type Kind, SAGAS, SAGA_JELLYFIN, type Title, type Tmdb, type TmdbRow, checkKey, findInCatalog, img, indexCatalog, isSaga, loadRows, loadSagas, tmdbKey, useArt, useLookup } from '../lib/tmdb.ts'
import { ChannelDetail, LiveSection, PlaylistRow, SortButton } from './Browse.tsx'

// Home, Serie, Film, Nuovi e popolari and Il mio D Vision: a big title on top and rows of cards under it.
// Rows: continue watching, my list, the TMDB charts found in the catalog, then every category of the provider.

const film = (e: ReturnType<typeof moviesFor>[number]): Title => ({ kind: 'movie', entry: e, tmdb: null })
const serie = (e: ReturnType<typeof seriesFor>[number]): Title => ({ kind: 'tv', entry: e, tmdb: null })

const none: TmdbRow[] = []
let lastRows: { key: string; rows: TmdbRow[] | null; sagas: TmdbRow[] } = { key: '', rows: null, sagas: none }

/** The charts of TMDB, null until they are there, and its collections, which come later. */
export function useTmdbRows() {
  const k = tmdbKey()
  const [rows, setRows] = useState<TmdbRow[] | null>(lastRows.key === k ? lastRows.rows : null)
  const [sagas, setSagas] = useState(lastRows.key === k ? lastRows.sagas : none)
  const [error, setError] = useState<string | null>(null)
  useEffect(() => {
    let alive = true
    setError(null)
    // Without a TMDB key: no charts, the page is made of the catalog's rows.
    if (!k) { setRows([]); setSagas(none); return }
    checkKey(k).catch((e: Error) => { if (alive) setError(e.message) })
    loadRows().then((r) => {
      lastRows = { key: k, rows: r, sagas: lastRows.key === k ? lastRows.sagas : none }
      if (alive) setRows(r)
      // Once per open of the app: they change once a week.
      if (lastRows.sagas.length) { if (alive) setSagas(lastRows.sagas); return }
      return loadSagas().then((s) => { if (lastRows.key === k) lastRows.sagas = s; if (alive) setSagas(s) })
    })
    return () => { alive = false }
  }, [k])
  return { rows, sagas, error }
}

type Matched = { id: string; title: string; top?: boolean; titles: Title[] }
type Match = { out: Matched[]; known: Map<string, Tmdb> }
let matchCache: { m: Library<Movie> | null; s: Library<Series> | null; index: CatalogIndex | null; done: WeakMap<TmdbRow[], Match> } | null = null

/** The TMDB lists turned into titles of the catalog, once for all the pages (the catalog can have 50.000 titles). */
function matchRows(m: Library<Movie> | null, s: Library<Series> | null, rows: TmdbRow[]): Match {
  const cache = matchCache?.m === m && matchCache.s === s ? matchCache : (matchCache = { m, s, index: null, done: new WeakMap() })
  const before = cache.done.get(rows)
  if (before) return before
  const known = new Map<string, Tmdb>()
  const index = rows.length ? (cache.index ??= indexCatalog(m?.items ?? [], s?.items ?? [])) : null
  const out = index ? rows.map((r) => {
    const seen = new Set<string>()
    const titles = r.items.flatMap((t) => {
      const hit = findInCatalog(t, index)
      if (!hit || seen.has(keyOf(hit))) return []
      seen.add(keyOf(hit))
      if (hit.tmdb) known.set(keyOf(hit), hit.tmdb)
      return [hit]
    })
    return { id: r.id, title: r.title, top: r.top, titles }
  }) : []
  const match = { out, known }
  cache.done.set(rows, match)
  return match
}

/** Page that remembers its scroll; ready when it is as long as before. */
export function Page({ section, hero, ready = true, children }: { section: Section; hero?: boolean; ready?: boolean; children: ReactNode }) {
  const ref = useRef<HTMLDivElement>(null)
  const done = useRef(false)
  useEffect(() => {
    if (done.current || !ready || !ref.current) return
    ref.current.scrollTop = pageScroll.get(section) ?? 0
    done.current = true
  }, [ready, section])
  return <div ref={ref} data-page className={'nx-page' + (hero ? ' hero' : '')} onScroll={(e) => { if (e.target === e.currentTarget && done.current) pageScroll.set(section, e.currentTarget.scrollTop) }}>{children}</div>
}

export type Removing = { t: Title; from: 'continue' | 'list'; playlist?: undefined } | { t: Title; playlist: string }
export function RemoveDialog({ r, close }: { r: Removing | null; close: () => void }) {
  const list = r?.playlist !== undefined ? app.playlists[r.playlist]?.name : r?.from === 'list' ? 'La mia lista' : 'Continua a guardare'
  return (
    <AlertDialog open={r != null} title={r?.playlist === undefined && r?.from === 'list' ? 'Rimuovere dalla mia lista?' : `Rimuovere da ${list}?`}
      text={r ? nameOf(r.t) : undefined} confirm="Rimuovi" confirmColor="var(--danger)" onDismiss={close}
      onConfirm={() => {
        close()
        if (!r) return
        if (r.playlist !== undefined) { if (app.playlists[r.playlist]) togglePlaylist(r.playlist, r.t.entry.item) }
        else if (r.from === 'list') toggleMyList(r.t.entry.item)
        else if (r.t.kind === 'movie') removeMovieFromContinue(r.t.entry)
        else removeSeriesFromContinue(r.t.entry)
      }} />
  )
}

const continueTitles = () => [...moviesFor(CONTINUE_ID).map(film), ...seriesFor(CONTINUE_ID).map(serie)].sort((a, b) => watchedAt(b) - watchedAt(a))
const listTitles = () => [...moviesFor(MYLIST_ID).map(film), ...seriesFor(MYLIST_ID).map(serie)].sort((a, b) => (app.myList[keyOf(b)] ?? 0) - (app.myList[keyOf(a)] ?? 0))

/** The titles of a playlist, the last added first. */
const titlesIn = (keys: Record<string, number>) => [...moviesIn(keys).map(film), ...seriesIn(keys).map(serie)].sort((a, b) => (keys[keyOf(b)] ?? 0) - (keys[keyOf(a)] ?? 0))

/** "Visti": films and series watched to the end, each with when. */
const seenTitles = (): Seen<Title>[] => {
  const { movies, series } = seenEntries()
  const seen = (title: Title, at: number) => ({ title, at, name: nameOf(title), year: title.entry.item.year })
  return [...movies.map((m) => seen(film(m.entry), m.at)), ...series.map((s) => seen(serie(s.entry), s.at))]
}

/** The titles that are in none of these playlists, whichever version was put there. */
function outside(titles: Title[], lists: { titles: Title[] }[]) {
  const key = (t: Title) => t.kind + variantKey(nameOf(t))
  const taken = new Set(lists.flatMap((l) => l.titles.map(key)))
  return titles.filter((t) => !taken.has(key(t)))
}

export function DiscoverSection() {
  useApp()
  return isSaga(app.open.Discover) ? <SagaPage section="Discover" open={app.open.Discover!} /> : <TitlesPage section="Discover" />
}

export function KindSection({ kind }: { kind: Kind }) {
  useApp()
  const section: Section = kind === 'movie' ? 'Movies' : 'Series'
  const open = app.open[section]
  if (open && isSaga(open)) return <SagaPage section={section} kind={kind} open={open} />
  return open ? <CategoryGrid key={open} section={section} kind={kind} id={open} /> : <TitlesPage key={kind} section={section} kind={kind} />
}

export type Saga = { row: TmdbRow; count: number }

/** A collection: it opens like a category. Lit up among the results of a search (`found`), not to be taken for a film. */
export function SagaCard({ section, saga: { row, count }, open, found }: { section: Section; saga: Saga; open: string; found?: boolean }) {
  const wide = useWide()
  const art = (kind: 'poster' | 'backdrop') => row[kind] ?? row.items.find((t) => t[kind])?.[kind]
  return (
    <div className={'nx-card' + (wide ? '' : ' poster') + (found ? ' saga' : '')} role="button" tabIndex={0} aria-label={`Collezione ${row.title}, ${count} titoli`}
      onClick={() => openCategory(section, open)} onKeyDown={(e) => { if (e.key === 'Enter') openCategory(section, open) }}>
      <Pic src={wide ? img(art('backdrop'), 'w500') : img(art('poster'))} />
      <div className="name">{row.title}<small>{count} titoli{found && open.startsWith(SAGA_JELLYFIN) && ' su Jellyfin'}</small></div>
    </div>
  )
}

export function SagaRow({ section, sagas }: { section: Section; sagas: Saga[] }) {
  return <Row id={`${section}:sagas`} title="Collezioni" onAll={() => openCategory(section, SAGAS)}>{sagas.slice(0, 40).map((s) => <SagaCard key={s.row.id} section={section} saga={s} open={s.row.id} />)}</Row>
}

/** All the collections from A to Z, on the one just left. */
export function SagaList({ section, sagas }: { section: Section; sagas: Saga[] }) {
  const list = useMemo(() => [...sagas].sort((a, b) => a.row.title.localeCompare(b.row.title)), [sagas])
  const id = (i: number) => `${SAGAS}/${list[i].row.id}`
  return <GridPage key={SAGAS} title="Collezioni" count={list.length} back={() => leaveCategory(section)} empty={<Loading text="Caricamento…" />}
    from={list.findIndex((_, i) => id(i) === app.lastCategory[section])} id={id} card={(i) => <SagaCard section={section} saga={list[i]} open={id(i)} />} />
}

/** The collections with more than one title here; among the series they are few, almost all are of films. */
export function useSagas(rows: TmdbRow[], kind?: Kind): (Saga & { titles: Title[] })[] {
  const { movies, series } = app
  return useMemo(() => (movies || series ? matchRows(movies, series, rows).out : [])
    .flatMap((r, i) => (r.titles.filter((t) => !kind || t.kind === kind).length > 1 ? [{ row: rows[i], count: r.titles.length, titles: r.titles }] : [])), [movies, series, rows, kind])
}

/** The titles of a collection, from the first released, or all the collections. */
export function SagaPage({ section, kind, open }: { section: Section; kind?: Kind; open: string }) {
  const sagas = useSagas(useTmdbRows().sagas, kind)
  const saga = sagas.find((s) => s.row.id === open.split('/').at(-1))
  return saga ? <TitleGrid key={open} title={saga.row.title} list={saga.titles} back={() => leaveCategory(section)} /> : <SagaList section={section} sagas={sagas} />
}

function TitlesPage({ section, kind }: { section: Section; kind?: Kind }) {
  useApp()
  const wide = useWide()
  const { rows, sagas: allSagas, error } = useTmdbRows()
  const [remove, setRemove] = useState<Removing | null>(null)
  const { movies, series } = app
  const pass = (t: Title) => !kind || t.kind === kind

  const cont = useMemo(() => continueTitles().filter(pass), [movies, series, app.positionsVersion, kind])
  const mine = useMemo(() => listTitles().filter(pass), [movies, series, app.positionsVersion, kind])
  const recent = useMemo(() => (movies && kind !== 'tv'
    ? groupVariants([...movies.items].sort((a, b) => b.added - a.added).slice(0, 120), (m) => m.name).slice(0, 40).map(film) : []), [movies, kind])
  const match = useMemo(() => (rows && (movies || series) ? matchRows(movies, series, rows) : null), [movies, series, rows])
  const charts = useMemo(() => (match?.out ?? []).map((r) => ({ ...r, titles: r.titles.filter(pass) })).filter((r) => r.titles.length >= (r.top ? 5 : 4)), [match, kind])
  const sagas = useSagas(allSagas, kind)
  const topKeys = useMemo(() => new Set(charts.find((r) => r.top)?.titles.slice(0, 10).map(keyOf)), [charts])
  const recentKeys = useMemo(() => new Set(recent.filter((t) => t.kind === 'movie' && Date.now() / 1000 - t.entry.item.added < 14 * 86400).map(keyOf)), [recent])
  const cats = useMemo(() => {
    const of = (k: Kind, l: Library<Movie> | Library<Series> | null) => (l?.categories ?? []).map((c) => ({ kind: k, id: c.id, name: c.name, n: l!.byCategory.get(c.id)?.length ?? 0 })).filter((c) => c.n > 0)
    const m = kind === 'tv' ? [] : of('movie', movies)
    const s = kind === 'movie' ? [] : of('tv', series)
    // Home: a category of films, one of series, and so on.
    return Array.from({ length: Math.max(m.length, s.length) }, (_, i) => [m[i], s[i]]).flat().filter((c) => c != null)
  }, [movies, series, kind])

  const card = useCallback((t: Title) => <TitleCard key={keyOf(t)} t={t} known={match?.known.get(keyOf(t))} top={topKeys.has(keyOf(t))} badge={recentKeys.has(keyOf(t)) ? 'Aggiunto di recente' : null} />, [match, topKeys, recentKeys])

  const lib = kind === 'movie' ? movies : kind === 'tv' ? series : movies ?? series
  const loading = kind === 'movie' ? app.moviesLoading : kind === 'tv' ? app.seriesLoading : app.moviesLoading || app.seriesLoading
  const heading = kind && (
    <div className="nx-title">
      <h1 className="dup">{kind === 'movie' ? 'Film' : 'Serie TV'}</h1>
      <DropMenu label="Generi" onPick={(id) => openCategory(section, id)}
        items={[{ id: ALL_ID, name: kind === 'movie' ? 'Tutti i film' : 'Tutte le serie' }, ...byName(cats).map((c) => ({ id: c.id, name: c.name }))]} />
    </div>
  )
  if (!lib) {
    return (
      <Page section={section} ready={false}>
        {heading}
        {loading || !app.error ? <><div className="nx-hero" style={{ animation: 'nx-pulse 3.6s infinite' }} /><RowSkeleton /><RowSkeleton /></> : <Empty text={app.error} />}
      </Page>
    )
  }
  const pending = rows == null && !error
  const id = (s: string) => `${section}:${s}`
  return (
    <Page section={section} hero ready={!pending}>
      {heading}
      <Hero section={section} charts={charts} spare={recent.length ? recent : seriesFor(ALL_ID).slice(0, 12).map(serie)} recent={recentKeys} pending={pending} />
      {error && <div style={{ color: 'var(--danger)', fontSize: 14, padding: '20px var(--pad) 0' }}>{error} Controlla la chiave in Impostazioni → TMDB.</div>}
      {cont.length > 0 && <Row id={id('cont')} title="Continua a guardare">{cont.map((t) => <TitleCard key={keyOf(t)} t={t} known={match?.known.get(keyOf(t))} play onLong={() => setRemove({ t, from: 'continue' })} />)}</Row>}
      {pending && [0, 1].map((n) => <RowSkeleton key={n} />)}
      {charts.slice(0, 2).map((r) => <ChartRow key={r.id} r={r} id={id(r.id)} card={card} kind={kind} />)}
      {sagas.length > 0 && <SagaRow section={section} sagas={sagas} />}
      {mine.length > 0 && <Row id={id('mine')} title="La mia lista">{mine.map((t) => <TitleCard key={keyOf(t)} t={t} known={match?.known.get(keyOf(t))} onLong={() => setRemove({ t, from: 'list' })} />)}</Row>}
      {recent.length > 0 && <Row id={id('recent')} title="Aggiunti di recente" onAll={() => openCategoryHit({ section: 'Movies', id: ALL_ID, name: '', count: 0 })}>{recent.map(card)}</Row>}
      {charts.slice(2).map((r) => <LazyRow key={r.id} deps={[r, card]}>{() => <ChartRow r={r} id={id(r.id)} card={card} kind={kind} />}</LazyRow>)}
      {cats.map((c) => (
        <LazyRow key={c.kind + c.id} deps={[movies, series, app.settings.sorts, card, wide]}>{() => (
          <Row id={id(c.kind + c.id)} title={c.name} onAll={() => openCategoryHit({ section: c.kind === 'movie' ? 'Movies' : 'Series', id: c.id, name: c.name, count: c.n })}>
            {(c.kind === 'movie' ? moviesFor(c.id).slice(0, wide ? 36 : 24).map(film) : seriesFor(c.id).slice(0, wide ? 36 : 24).map(serie)).map(card)}
          </Row>
        )}</LazyRow>
      ))}
      <RemoveDialog r={remove} close={() => setRemove(null)} />
    </Page>
  )
}

function ChartRow({ r, id, card, kind }: { r: Matched; id: string; card: (t: Title) => ReactNode; kind?: Kind }) {
  if (!r.top) return <Row id={id} title={r.title}>{r.titles.slice(0, 40).map(card)}</Row>
  return <Row id={id} title={`Top 10 ${kind === 'movie' ? 'dei film ' : kind === 'tv' ? 'delle serie TV ' : ''}di oggi`}>{r.titles.slice(0, 10).map((t, n) => <RankCard key={keyOf(t)} t={t} n={n + 1} />)}</Row>
}

/** The big title of each page: chosen once, it changes the next time the app opens. */
const heroPick = new Map<Section, string>()

export function Hero({ section, charts, spare, recent, pending }: { section: Section; charts: Matched[]; spare: Title[]; recent: Set<string>; pending: boolean }) {
  const wide = useWide()
  const pool = useMemo(() => {
    const good = charts.slice(0, 3).flatMap((r) => r.titles.slice(0, 12)).filter((t) => t.tmdb?.backdrop && t.tmdb.overview)
    return good.length ? good : spare.slice(0, 12)
  }, [charts, spare])
  const chosen = pool.find((t) => keyOf(t) === heroPick.get(section))
  const t = chosen ?? pool[Math.floor(Math.random() * pool.length)]
  if (t && !pending) heroPick.set(section, keyOf(t))
  if (pending || !t) return <div className="nx-hero" />
  return <HeroCard key={keyOf(t)} t={t} rank={(charts.find((r) => r.top)?.titles.findIndex((x) => keyOf(x) === keyOf(t)) ?? -1) + 1} fresh={recent.has(keyOf(t))} wide={wide} />
}

function HeroCard({ t, rank, fresh, wide }: { t: Title; rank: number; fresh: boolean; wide: boolean }) {
  const it = t.entry.item
  const tm = useLookup(t.kind, nameOf(t), it.year, t.tmdb)
  const art = useArt(tm)
  const poster = (tm?.art && img(tm.poster, 'w780')) || posterOf(t) || img(tm?.poster, 'w780')
  // Phone: a poster without its title, which goes over it; else the usual poster, and no title twice.
  const bare = img(art?.bare, 'w780')
  const scene = wide ? img(tm?.backdrop, 'original') : tm && !art ? null : bare ?? poster
  const titled = !wide && !bare && !!poster
  const plot = tm?.overview || (t.kind === 'tv' ? t.entry.item.plot : '')
  const mine = inMyList(it)
  const press = usePlaylistPress(it)
  return (
    <section className="nx-hero">
      <Pic src={scene ?? (wide ? poster : null)} />
      <div className="shade" />
      <div className="in">
        {titled ? null : art?.logo ? <img className="mark" src={img(art.logo, 'w500')!} alt={nameOf(t)} /> : <h2>{tm?.title || nameOf(t)}</h2>}
        <div className="nx-dots"><span>{t.kind === 'movie' ? 'Film' : 'Serie'}</span>{tm?.genres?.[0] && <span>{tm.genres[0]}</span>}{(tm?.year ?? it.year) && <span>{(tm?.year ?? it.year)!.slice(0, 4)}</span>}{it.rating > 0 && <span>★ {it.rating.toFixed(1)}</span>}</div>
        {plot && <p className="clamp3">{plot}</p>}
        <div className="acts">
          <button type="button" className="nx-btn white" onClick={() => playTitle(t)}><Icon name="play_arrow" size={30} />Riproduci</button>
          {wide ? <button type="button" className="nx-btn" onClick={() => openTitle(t)}>Altre info</button>
            : <button type="button" className="nx-btn" {...press} onClick={() => { haptic(); toggleMyList(it) }}><ListMark on={mine} size={24} />La mia lista</button>}
          {(fresh || rank > 0) && <div className="nx-calls">{fresh && <span>Aggiunto di recente</span>}{rank > 0 && rank <= 10 && <span><b style={{ color: 'var(--accent)' }}>TOP 10</b>Al n° {rank} di oggi</span>}</div>}
        </div>
      </div>
    </section>
  )
}

// --- every title of a category -------------------------------------------------------------------------------

/** A page with its title, the way back, the tools of who opens it and all the titles. */
type GridProps = { title: string; back: () => void; menu?: ReactNode; sort?: Section; empty?: ReactNode }

export const TitleGrid = ({ list, ...p }: GridProps & { list: Title[] }) => <GridPage {...p} count={list.length} id={(i) => keyOf(list[i])} card={(i) => <TitleCard t={list[i]} />} />

function GridPage({ title, back, menu, sort, empty, count, id, card, from = 0 }: GridProps & { count: number; id: (i: number) => string; card: (i: number) => ReactNode; from?: number }) {
  const wide = useWide()
  return (
    <div className="nx-page" style={{ display: 'flex', flexDirection: 'column', overflow: 'hidden', paddingBottom: wide ? 0 : undefined }}>
      <div className="nx-title">
        <IconButton icon="arrow_back" title="Indietro" onClick={back} />
        <h1 className="ellipsis">{title}</h1>
        {wide && menu}
        <div style={{ flex: 1 }} />
        {sort && <SortButton section={sort} compact={!wide} />}
      </div>
      {count === 0 ? empty ?? <Empty text="Nessun contenuto." /> : (
        <VirtualGrid count={count} initialIndex={Math.max(0, from)} minCell={wide ? 230 : 100} gap={8} rowGap={wide ? 20 : 8} padding={[wide ? 48 : 16, 8]}
          rowHeight={(w) => (wide ? w * 0.5625 : w * 1.5)} keyOf={id} render={card} />
      )}
    </div>
  )
}

function CategoryGrid({ section, kind, id }: { section: Section; kind: Kind; id: string }) {
  const own: Section = kind === 'movie' ? 'Movies' : 'Series'
  const lib = kind === 'movie' ? app.movies : app.series
  const all = kind === 'movie' ? 'Tutti i film' : 'Tutte le serie'
  const list = useMemo<Title[]>(() => (kind === 'movie' ? moviesFor(id).map(film) : seriesFor(id).map(serie)), [lib, id, app.positionsVersion, app.settings.sorts])
  if (!lib) return <Loading text="Caricamento…" />
  return <TitleGrid title={id === ALL_ID ? all : lib.categories.find((c) => c.id === id)?.name ?? ''} list={list} back={() => closeCategory(section)} sort={own}
    menu={<DropMenu label="Generi" onPick={(c) => openCategory(section, section === own ? c : `${own}:${c}`)} items={[{ id: ALL_ID, name: all, on: id === ALL_ID }, ...byName(lib.categories).map((c) => ({ id: c.id, name: c.name, on: c.id === id }))]} />} />
}

// --- Categorie ------------------------------------------------------------------------------------------------

const kinds: [CategoryKind, string, string][] = [['Movies', 'Film', 'Tutti i film'], ['Series', 'Serie', 'Tutte le serie'], ['Live', 'Canali', 'Tutti i canali']]

/** Films and series list their categories from A to Z; channels keep the order of the provider. */
const byName = <T extends { name: string }>(l: T[]) => [...l].sort((a, b) => a.name.localeCompare(b.name))

/** What the page "Categorie" shows; on the phone they are in the header. */
export function KindChips() {
  return <>{kinds.map(([k, name]) => <button type="button" key={k} className={'nx-chip' + (k === app.categoryKind ? ' on' : '')} aria-pressed={k === app.categoryKind} onClick={() => setCategoryKind(k)}>{name}</button>)}</>
}

/** Films, series or channels, and under them their categories. */
export function CategoriesSection() {
  useApp()
  const wide = useWide()
  const open = app.open.Categories
  if (open) {
    const at = open.indexOf(':')
    const [k, id] = [open.slice(0, at) as CategoryKind, open.slice(at + 1)]
    return k === 'Live' ? <LiveSection section="Categories" id={id} /> : <CategoryGrid key={open} section="Categories" kind={k === 'Movies' ? 'movie' : 'tv'} id={id} />
  }
  const kind = app.categoryKind
  const lib = kind === 'Live' ? app.live : kind === 'Movies' ? app.movies : app.series
  const tiles = [...(kind === 'Live' ? [{ id: FAVORITES_ID, name: 'Preferiti' }, ...channelPlaylists()] : []), { id: ALL_ID, name: kinds.find(([k]) => k === kind)![2] }, ...(kind === 'Live' ? lib?.categories ?? [] : byName(lib?.categories ?? []))]
  return (
    <Page key={kind} section="Categories" ready={lib != null}>
      {wide && <div className="nx-title"><h1>Categorie</h1><div className="nx-chips"><KindChips /></div></div>}
      {lib ? <div className="nx-cats">{tiles.map((c) => <button type="button" key={c.id} onClick={() => openCategory('Categories', `${kind}:${c.id}`)}><span className="clamp2">{c.name}</span></button>)}</div>
        : app.error ? <Empty text={app.error} /> : <Loading text="Caricamento categorie…" />}
    </Page>
  )
}

// --- Nuovi e popolari, Il mio D Vision ---------------------------------------------------------------------------

export function NewSection() {
  useApp()
  const { rows, error } = useTmdbRows()
  const { movies, series } = app
  const match = useMemo(() => (rows && (movies || series) ? matchRows(movies, series, rows) : null), [movies, series, rows])
  const recent = useMemo(() => (movies ? groupVariants([...movies.items].sort((a, b) => b.added - a.added).slice(0, 160), (m) => m.name).slice(0, 60).map(film) : []), [movies])
  const kindTop = (k: Kind) => { const seen = new Set<string>(); return (match?.out ?? []).filter((r) => ['top', 'trend', k === 'movie' ? 'popm' : 'popt'].includes(r.id)).flatMap((r) => r.titles).filter((t) => t.kind === k && !seen.has(keyOf(t)) && seen.add(keyOf(t))).slice(0, 10) }
  if (!movies && !series) return <Page section="New" ready={false}><RowSkeleton /><RowSkeleton /><RowSkeleton /></Page>
  const more = (match?.out ?? []).filter((r) => ['trend', 'popm', 'popt', 'best'].includes(r.id) && r.titles.length > 3)
  return (
    <Page section="New" ready={rows != null || error != null}>
      {recent.length > 0 && <Row id="New:recent" title="Aggiunti di recente">{recent.map((t) => <TitleCard key={keyOf(t)} t={t} known={match?.known.get(keyOf(t))} badge="Aggiunto di recente" />)}</Row>}
      {rows == null && <><RowSkeleton /><RowSkeleton /></>}
      {(['tv', 'movie'] as Kind[]).map((k) => { const l = kindTop(k); return l.length >= 5 && <Row key={k} id={`New:${k}`} title={k === 'tv' ? 'Top 10 delle serie TV di oggi' : 'Top 10 dei film di oggi'}>{l.map((t, i) => <RankCard key={keyOf(t)} t={t} n={i + 1} />)}</Row> })}
      {more.map((r) => <Row key={r.id} id={`New:${r.id}`} title={r.title}>{r.titles.slice(0, 40).map((t) => <TitleCard key={keyOf(t)} t={t} />)}</Row>)}
    </Page>
  )
}

const countText = (n: number) => (n === 1 ? '1 titolo' : `${n} titoli`)

/** What this profile watched to the end, month by month, with a field that finds a title at every letter. */
export function SeenSection() {
  useApp()
  const wide = useWide()
  const [q, setQ] = useState('')
  const [kind, setKind] = useState<Kind | null>(null)
  const all = useMemo(seenTitles, [app.movies, app.series, app.positionsVersion])
  const groups = useMemo(() => {
    const words = normalize(q).split(' ').filter(Boolean)
    return seenGroups(all.filter(({ title: t }) => (!kind || t.kind === kind) && words.every((w) => t.entry.item.searchKey.includes(w))))
  }, [all, q, kind])
  if (!app.movies && !app.series) return <Page section="Seen" ready={false}><RowSkeleton /><RowSkeleton /></Page>
  if (all.length === 0) return <Page section="Seen"><Empty text="Qui restano i film e le serie che hai finito di guardare, mese per mese." /></Page>
  return (
    <Page section="Seen">
      <div className="nx-title" style={{ flexWrap: 'wrap' }}>
        {wide && <h1>Visti</h1>}
        <TextField value={q} onChange={setQ} placeholder={`Cerca tra ${countText(all.length)}`} inputMode="search" style={{ flex: wide ? '0 1 420px' : '1 1 100%' }} onDone={() => (document.activeElement as HTMLElement | null)?.blur()}
          leading={<Icon name="search" color="var(--text2)" />} trailing={q ? <IconButton icon="close" title="Cancella" onClick={() => setQ('')} /> : undefined} />
        <div className="nx-chips">{([[null, 'Tutti'], ['movie', 'Film'], ['tv', 'Serie']] as const).map(([k, name]) => <Pill key={name} text={name} selected={kind === k} onClick={() => setKind(k)} />)}</div>
      </div>
      {groups.map((g) => (
        <section key={g.name} className="nx-row"><header><h2>{g.name}</h2><span style={{ color: 'var(--text3)', fontSize: 14, whiteSpace: 'nowrap' }}>{countText(g.titles.length)}</span></header>
          <div className="nx-grid">{g.titles.map((t) => <TitleCard key={keyOf(t)} t={t} />)}</div>
        </section>
      ))}
      {groups.length === 0 && <Empty text={q.trim() ? `Tra i titoli visti non c'è "${q.trim()}".` : kind === 'tv' ? 'Nessuna serie finita.' : 'Nessun film visto.'} />}
    </Page>
  )
}

/** What this profile left halfway and saved. */
export function MyListSection() {
  useApp()
  const [remove, setRemove] = useState<Removing | null>(null)
  const [info, setInfo] = useState<{ ch: Channel; playlist: Channel[] } | null>(null)
  useBack(info != null, () => setInfo(null))
  const cont = useMemo(continueTitles, [app.movies, app.series, app.positionsVersion])
  const mine = useMemo(listTitles, [app.movies, app.series, app.positionsVersion])
  const wide = useWide()
  // On the phone there is no tab for "Visti": the way in is here.
  const seen = useMemo(() => (wide ? [] : seenGroups(seenTitles()).flatMap((g) => g.titles)), [wide, app.movies, app.series, app.positionsVersion])
  const lists = useMemo(() => Object.entries(app.playlists).map(([id, p]) => ({ id, name: p.name, titles: titlesIn(p.items), channels: channelsIn(p.items).length > 0 }))
    // Nothing to rewatch, or only episodes: they are on the page of their series.
    .filter((l) => l.id !== AGAIN_ID || l.titles.length > 0 || l.channels), [app.live, app.movies, app.series, app.playlists])
  const rest = useMemo(() => outside(mine, lists), [mine, lists])
  if (!app.movies && !app.series) return <Page section="MyList" ready={false}><RowSkeleton /><RowSkeleton /></Page>
  const nothing = (icon: 'history' | 'add', text: string) => <div style={{ margin: '0 var(--pad)', height: 180, borderRadius: 12, background: 'var(--surface)', display: 'flex', flexDirection: 'column', alignItems: 'center', justifyContent: 'center', gap: 16, color: 'var(--soft)', padding: 20, textAlign: 'center' }}><Icon name={icon} size={52} color="var(--accent)" />{text}</div>
  return (
    <Page section="MyList">
      {cont.length > 0 ? <Row id="MyList:cont" title="Continua a guardare">{cont.map((t) => <TitleCard key={keyOf(t)} t={t} play onLong={() => setRemove({ t, from: 'continue' })} />)}</Row>
        : <section className="nx-row"><header><h2>Continua a guardare</h2></header>{nothing('history', 'Riprendi da dove hai lasciato.')}</section>}
      {seen.length > 0 && <Row id="MyList:seen" title="Visti" onAll={() => setSection('Seen')}>{seen.slice(0, 20).map((t) => <TitleCard key={keyOf(t)} t={t} />)}</Row>}
      {/* With playlists "La mia lista" is the title above them, and the titles in none of them close the page. */}
      {lists.length > 0 && <h2 className="nx-group">La mia lista</h2>}
      {lists.map(({ id, name, titles, channels }) => {
        const edit = <button type="button" className="nx-tool" title="Modifica playlist" aria-label={`Modifica playlist ${name}`} onClick={() => editPlaylist(id)}><Icon name="edit" size={18} /></button>
        const row = channels && <PlaylistRow key={PLAYLIST_ID + id} page="MyList" id={PLAYLIST_ID + id} name={name} onInfo={(ch, playlist) => setInfo({ ch, playlist })} />
        if (titles.length) return [<Row key={id} id={`MyList:${id}`} title={name} tool={edit}>{titles.map((t) => <TitleCard key={keyOf(t)} t={t} onLong={() => setRemove({ t, playlist: id })} />)}</Row>, row]
        return row || <section key={id} className="nx-row"><header><h2>{name}</h2>{edit}</header><div style={{ margin: '0 var(--pad)', color: 'var(--text2)' }}>Ancora vuota: tieni premuto + su un film o una serie, o usa il pulsante playlist di un canale.</div></section>
      })}
      {(rest.length > 0 || lists.length === 0) && <section className="nx-row"><header><h2>{lists.length ? 'Altri titoli' : 'La mia lista'}</h2></header>
        {rest.length ? <div className="nx-grid">{rest.map((t) => <TitleCard key={keyOf(t)} t={t} onLong={() => setRemove({ t, from: 'list' })} />)}</div> : nothing('add', 'Aggiungi film e serie con + dalla loro scheda. Tieni premuto + per dividerli in playlist.')}
      </section>}
      <RemoveDialog r={remove} close={() => setRemove(null)} />
      {info && <ChannelDetail {...info} onClose={() => setInfo(null)} />}
    </Page>
  )
}
