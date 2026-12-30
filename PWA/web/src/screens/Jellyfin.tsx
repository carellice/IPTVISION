import { useEffect, useMemo, useState } from 'react'
import { DropMenu, LazyRow, Row, RowSkeleton, TitleCard, keyOf } from '../components/cards.tsx'
import { ActionButton, Empty, IconButton, Loading, useWide } from '../components/ui.tsx'
import { VirtualGrid } from '../components/virtual.tsx'
import { app, closeCategory, lastEpisode, openCategory, resumeMs, sortOf, useApp } from '../lib/app.ts'
import { type Shelf, jf, loadGrid, loadRow, refreshJellyfin } from '../lib/jellyfin.ts'
import type { Title } from '../lib/tmdb.ts'
import { SortButton } from './Browse.tsx'
import { Hero, Page, RemoveDialog, type Removing } from './Discover.tsx'

// The page of the user's Jellyfin, there only when it is set in Impostazioni: the same rows, cards and grids of the Home.

export function JellyfinSection() {
  useApp()
  const shelf = jf.shelves?.find((s) => s.id === app.open.Jellyfin)
  return shelf ? <ShelfGrid key={shelf.id} shelf={shelf} /> : <JellyfinPage />
}

const Browse = ({ on }: { on?: string }) => <DropMenu label="Sfoglia" onPick={(id) => openCategory('Jellyfin', id)} items={(jf.shelves ?? []).map((s) => ({ id: s.id, name: s.title, on: s.id === on }))} />

const isRecent = (t: Title) => t.kind === 'movie' && Date.now() / 1000 - t.entry.item.added < 14 * 86400
/** Halfway: an episode still to start is there because Jellyfin suggests it, and cannot be removed. */
const halfway = (t: Title) => resumeMs(t.kind === 'movie' ? keyOf(t) : `e:${lastEpisode(t.entry.item.seriesId)?.id}`) > 0

function JellyfinPage() {
  const [remove, setRemove] = useState<Removing | null>(null)
  const { resume, mine, recent, shelves, rows, error } = jf
  const fresh = useMemo(() => new Set(recent.filter(isRecent).map(keyOf)), [recent])
  const best = useMemo(() => {
    const good = [...recent, ...Object.values(rows).flat()].filter((t) => t.tmdb?.backdrop && t.tmdb.overview)
    return good.length ? good : recent
  }, [recent])
  const heading = <div className="nx-title"><h1 className="dup">Jellyfin</h1>{shelves && shelves.length > 0 && <Browse />}</div>
  if (!shelves) {
    return (
      <Page section="Jellyfin" ready={false}>
        {heading}
        {error ? <><Empty text={error} /><div style={{ display: 'flex', justifyContent: 'center' }}><ActionButton text="Riprova" icon="refresh" onClick={() => { jf.error = null; void refreshJellyfin() }} /></div></>
          : <><div className="nx-hero" style={{ animation: 'nx-pulse 3.6s infinite' }} /><RowSkeleton /><RowSkeleton /></>}
      </Page>
    )
  }
  if (!recent.length && !shelves.length) return <Page section="Jellyfin">{heading}<Empty text="Qui non c'è ancora nessun film e nessuna serie." /></Page>
  return (
    <Page section="Jellyfin" hero>
      {heading}
      <Hero section="Jellyfin" charts={[]} spare={best} recent={fresh} pending={false} />
      {error && <div style={{ color: 'var(--danger)', fontSize: 14, padding: '20px var(--pad) 0' }}>{error}</div>}
      {resume.length > 0 && <Row id="Jellyfin:cont" title="Continua a guardare">{resume.map((t) => <TitleCard key={keyOf(t)} t={t} play onLong={halfway(t) ? () => setRemove({ t, from: 'continue' }) : undefined} />)}</Row>}
      {mine.length > 0 && <Row id="Jellyfin:mine" title="La mia lista">{mine.map((t) => <TitleCard key={keyOf(t)} t={t} onLong={() => setRemove({ t, from: 'list' })} />)}</Row>}
      {recent.length > 0 && <Row id="Jellyfin:recent" title="Aggiunti di recente">{recent.map((t) => <TitleCard key={keyOf(t)} t={t} badge={fresh.has(keyOf(t)) ? 'Aggiunto di recente' : null} />)}</Row>}
      {/* A genre with three titles is not worth a row: it stays in "Sfoglia". */}
      {shelves.filter((s) => (rows[s.id]?.length ?? 9) >= (s.query.startsWith('genre') ? 4 : 1)).map((s) => (
        <LazyRow key={s.id} deps={[rows[s.id]]}>{() => <ShelfRow s={s} titles={rows[s.id]} />}</LazyRow>
      ))}
      <RemoveDialog r={remove} close={() => setRemove(null)} />
    </Page>
  )
}

function ShelfRow({ s, titles }: { s: Shelf; titles: Title[] | undefined }) {
  useEffect(() => loadRow(s), [s])
  if (!titles) return <RowSkeleton />
  return <Row id={`Jellyfin:${s.id}`} title={s.title} onAll={() => openCategory('Jellyfin', s.id)}>{titles.map((t) => <TitleCard key={keyOf(t)} t={t} />)}</Row>
}

/** Every title of a library or of a genre. */
function ShelfGrid({ shelf }: { shelf: Shelf }) {
  const wide = useWide()
  const sort = sortOf('Jellyfin')
  const mine = jf.grid?.id === shelf.id && jf.grid.sort === sort ? jf.grid : null
  useEffect(() => { if (!mine) void loadGrid(shelf, sort) }, [shelf, sort])
  const list = mine?.titles ?? []
  return (
    <div className="nx-page" style={{ display: 'flex', flexDirection: 'column', overflow: 'hidden', paddingBottom: wide ? 0 : undefined }}>
      <div className="nx-title">
        <IconButton icon="arrow_back" title="Indietro" onClick={() => closeCategory('Jellyfin')} />
        <h1 className="ellipsis">{shelf.title}</h1>
        {wide && <Browse on={shelf.id} />}
        <div style={{ flex: 1 }} />
        <SortButton section="Jellyfin" compact={!wide} />
      </div>
      {list.length === 0 ? (!mine || mine.loading ? <Loading text="Caricamento…" /> : <Empty text={jf.error ?? 'Nessun contenuto.'} />) : (
        <VirtualGrid count={list.length} minCell={wide ? 230 : 100} gap={8} rowGap={wide ? 20 : 8} padding={[wide ? 48 : 16, 8]}
          rowHeight={(w) => (wide ? w * 0.5625 : w * 1.5)} keyOf={(i) => keyOf(list[i])} render={(i) => <TitleCard t={list[i]} />} />
      )}
    </div>
  )
}
