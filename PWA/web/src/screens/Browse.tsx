import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import type { Channel } from '../../../shared/model.ts'
import { listFor, progressAt, timeRange } from '../../../shared/epg.ts'
import { ChannelCard, ChannelLogo, DropMenu, LazyRow, Modal, Row, RoundButton, RowSkeleton, useBack } from '../components/cards.tsx'
import { AlertDialog, Artwork, Clickable, Empty, Icon, IconButton, LongText, Menu, MenuItem, ProgressLine, toast, useWide } from '../components/ui.tsx'
import { VirtualGrid } from '../components/virtual.tsx'
import {
  app, categoryOf, channelPlaylists, channelsFor, choosePlaylists, closeCategory, editPlaylist, ensureShortEpg, guideOf, isGrid, liveLocked, openCategory, pageScroll, playChannel, refreshAll, setGrid, setSection, setSort, sortOf, toggleFavorite, useApp,
} from '../lib/app.ts'
import { ALL_ID, FAVORITES_ID, PLAYLIST_ID, type Section, sortLabel, sortOptions } from '../lib/library.ts'

// Live channels in the look of the films: a big channel on top with what is on now, rows of cards for every
// category, and the channel's card with its guide laid out like the episodes of a series.

const nowSec = () => Date.now() / 1000

export function SortButton({ section, compact }: { section: Section; compact: boolean }) {
  const [open, setOpen] = useState(false)
  const anchor = useRef<HTMLDivElement>(null)
  const current = sortOf(section)
  return (
    <div ref={anchor}>
      <Clickable onClick={() => setOpen(true)} radius={10} title="Ordina" style={{ display: 'flex', alignItems: 'center', padding: '9px 12px' }}>
        <Icon name="sort" size={18} color="var(--text2)" />
        {!compact && <div style={{ marginLeft: 8, color: 'var(--text)', fontSize: 13, whiteSpace: 'nowrap' }}>{sortLabel[current]}</div>}
      </Clickable>
      <Menu open={open} anchor={anchor.current} onDismiss={() => setOpen(false)}>
        <div style={{ color: 'var(--text3)', fontSize: 12, fontWeight: 700, padding: '6px 16px' }}>Ordina per</div>
        {sortOptions(section).map((s) => (
          <MenuItem key={s} text={sortLabel[s]} color={s === current ? 'var(--accent2)' : 'var(--text)'}
            leading={s === current ? <Icon name="check" color="var(--accent2)" /> : null}
            onClick={() => { setSort(section, s); setOpen(false) }} />
        ))}
      </Menu>
    </div>
  )
}

/** On phones and tablets the channels are only a grid. */
const touchOnly = () => matchMedia('(pointer: coarse)').matches

function ViewToggle({ section }: { section: Section }) {
  const grid = isGrid(section)
  return (
    <div style={{ display: 'flex', gap: 4, padding: 1, borderRadius: 10 }}>
      {([[false, 'view_list'], [true, 'grid_view']] as const).map(([g, icon]) => {
        const sel = g === grid
        return (
          <Clickable key={icon} onClick={() => setGrid(section, g)} radius={10} title={g ? 'Griglia' : 'Elenco'}
            background={sel ? 'var(--accentSoft)' : 'var(--surface)'} style={{ padding: 9 }}>
            <Icon name={icon} size={20} color={sel ? 'var(--accent)' : 'var(--text2)'} />
          </Clickable>
        )
      })}
    </div>
  )
}

// --- Canali live -----------------------------------------------------------------------------------

type Info = { ch: Channel; playlist: Channel[] }
type OnInfo = (ch: Channel, playlist: Channel[]) => void

/** [open] and [section] come from the page "Categorie", which shows the same grid. */
export function LiveSection({ section = 'Live', id }: { section?: Section; id?: string }) {
  useApp()
  const lib = app.live
  const [info, setInfo] = useState<Info | null>(null)
  useBack(info != null, () => setInfo(null))
  const open = id ?? app.open.Live ?? (liveLocked('Live') ? ALL_ID : null)
  const onInfo = useCallback((ch: Channel, playlist: Channel[]) => setInfo({ ch, playlist }), [])
  if (!lib) return <div className="nx-page live">{app.error ? <Empty text={app.error} /> : <><div className="nx-title"><h1>Canali live</h1></div><RowSkeleton /><RowSkeleton /><RowSkeleton /></>}</div>
  return (
    <>
      {open ? <ChannelGrid key={open} section={section} id={open} onInfo={onInfo} /> : <LiveHome onInfo={onInfo} />}
      {info && <ChannelDetail {...info} onClose={() => setInfo(null)} />}
    </>
  )
}

const menuItems = (current?: string) => {
  const lib = app.live!
  return [{ id: FAVORITES_ID, name: 'Preferiti' }, ...channelPlaylists(), { id: ALL_ID, name: 'Tutti i canali' }, ...lib.categories.filter((c) => lib.byCategory.get(c.id)?.length).map((c) => ({ id: c.id, name: c.name }))].map((i) => ({ ...i, on: i.id === current }))
}

function RefreshButton() {
  return <RoundButton icon="refresh" title="Aggiorna la playlist" onClick={() => { refreshAll(); toast('Aggiorno la playlist…') }} />
}

function LiveHome({ onInfo }: { onInfo: (ch: Channel, playlist: Channel[]) => void }) {
  const lib = app.live!
  const ref = useRef<HTMLDivElement>(null)
  useEffect(() => { if (ref.current) ref.current.scrollTop = pageScroll.get('Live') ?? 0 }, [])
  const favs = useMemo(() => channelsFor(FAVORITES_ID), [lib, app.favorites, app.settings.sorts.Live])
  // On top the channel watched last, else a favorite, else the first with a programme on.
  const last = lib.items.find((c) => c.streamId === app.settings.lastStreamId)
  const top = last ?? favs[0] ?? lib.items.find((c) => guideOf(c)[0]) ?? lib.items[0]
  return (
    <div ref={ref} data-page className="nx-page hero live" onScroll={(e) => { if (e.target === e.currentTarget) pageScroll.set('Live', e.currentTarget.scrollTop) }}>
      <div className="nx-title"><h1 className="dup">Canali live</h1><DropMenu label="Categorie" items={menuItems()} onPick={(id) => openCategory('Live', id)} /><div style={{ flex: 1 }} /><RefreshButton /></div>
      {top ? <LiveHero ch={top} playlist={favs.includes(top) ? favs : channelsFor(top.categoryId ?? ALL_ID)} last={top === last} onInfo={onInfo} /> : <Empty text="Nessun canale." />}
      {favs.length > 0 && <Row id="Live:fav" title="I tuoi canali preferiti" onAll={() => openCategory('Live', FAVORITES_ID)}>{favs.map((c) => <ChannelCard key={c.streamId} ch={c} playlist={favs} onInfo={onInfo} />)}</Row>}
      {channelPlaylists().map((p) => <PlaylistRow key={p.id} page="Live" {...p} onInfo={onInfo} />)}
      {lib.categories.filter((c) => lib.byCategory.get(c.id)?.length).map((c) => (
        <LazyRow key={c.id} deps={[lib, app.settings.sorts.Live]}>{() => {
          const list = channelsFor(c.id)
          return <Row id={`Live:${c.id}`} title={c.name} onAll={() => openCategory('Live', c.id)}>{list.slice(0, 40).map((ch) => <ChannelCard key={ch.streamId} ch={ch} playlist={list} onInfo={onInfo} />)}</Row>
        }}</LazyRow>
      ))}
    </div>
  )
}

/** The channels of a playlist: on "Canali live" and in "Il mio D Vision". */
export function PlaylistRow({ page, id, name, onInfo }: { page: Section; id: string; name: string; onInfo: OnInfo }) {
  const list = useMemo(() => channelsFor(id), [app.live, id, app.playlists, app.settings.sorts.Live])
  if (list.length === 0) return null
  const edit = <button type="button" className="nx-tool" title="Modifica playlist" aria-label={`Modifica playlist ${name}`} onClick={() => editPlaylist(id.slice(PLAYLIST_ID.length))}><Icon name="edit" size={18} /></button>
  return <Row id={`${page}:${id}`} title={name} tool={edit} onAll={() => { if (page !== 'Live') setSection('Live'); openCategory('Live', id) }}>{list.map((c) => <ChannelCard key={c.streamId} ch={c} playlist={list} onInfo={onInfo} />)}</Row>
}

function LiveHero({ ch, playlist, last, onInfo }: Info & { last: boolean; onInfo: (ch: Channel, playlist: Channel[]) => void }) {
  useEffect(() => ensureShortEpg(ch), [ch])
  const [now, next] = guideOf(ch)
  return (
    <section className="nx-hero channel">
      {ch.logo && <div className="logo"><img src={ch.logo} alt="" referrerPolicy="no-referrer" onError={(e) => { e.currentTarget.style.display = 'none' }} /></div>}
      <div className="shade" />
      <div className="in">
        <h2 className="clamp3">{now?.title ?? ch.name}</h2>
        <div className="nx-dots"><span className="nx-livedot" style={{ fontSize: 'inherit' }}>In diretta</span><span>{ch.name}</span>{now && <span>{timeRange(now)}</span>}</div>
        {now?.description && <p className="clamp3">{now.description}</p>}
        {now && <ProgressLine progress={progressAt(now, nowSec())} height={4} style={{ width: 'min(580px, 100%)', marginTop: 20 }} />}
        <div className="acts">
          <button type="button" className="nx-btn white" onClick={() => playChannel(ch, playlist)}><Icon name="play_arrow" size={30} />Guarda</button>
          <button type="button" className="nx-btn" onClick={() => onInfo(ch, playlist)}>Altre info</button>
          <div className="nx-calls">{last && <span>L'ultimo che hai visto</span>}{next && <span>Dopo: {next.title}</span>}</div>
        </div>
      </div>
    </section>
  )
}

function ChannelGrid({ section, id, onInfo }: { section: Section; id: string; onInfo: (ch: Channel, playlist: Channel[]) => void }) {
  const wide = useWide()
  const lib = app.live!
  const list = useMemo(() => channelsFor(id), [lib, id, app.favorites, app.playlists, app.settings.sorts.Live])
  const touch = !wide || touchOnly()
  const start = Math.max(0, list.findIndex((c) => c.streamId === app.settings.lastStreamId))
  const name = menuItems().find((i) => i.id === id)?.name ?? ''
  return (
    <div className="nx-page" style={{ display: 'flex', flexDirection: 'column', overflow: 'hidden', paddingBottom: wide ? 0 : undefined }}>
      <div className="nx-title">
        {!liveLocked(section) && <IconButton icon="arrow_back" title="Categorie" onClick={() => closeCategory(section)} />}
        <h1 className="ellipsis">{liveLocked(section) ? 'Canali live' : name}</h1>
        <DropMenu label="Categorie" right={!wide} items={menuItems(id)} onPick={(c) => openCategory(section, section === 'Live' ? c : `Live:${c}`)} />
        <div style={{ flex: 1 }} />
        {wide && <RefreshButton />}
        <SortButton section="Live" compact={!wide} />
        {!touch && <ViewToggle section="Live" />}
      </div>
      {list.length === 0 ? <Empty text={id === FAVORITES_ID ? 'Nessun preferito. Aggiungi un canale con + dalla sua anteprima o dalla sua scheda.' : 'Nessun canale.'} />
        : touch || isGrid('Live') ? (
          <VirtualGrid key="g" count={list.length} minCell={wide ? 230 : 150} gap={8} rowGap={wide ? 20 : 8} padding={[wide ? 48 : 16, 8]} initialIndex={start}
            rowHeight={(w) => w * 0.5625} keyOf={(i) => list[i].streamId} render={(i) => <ChannelCard ch={list[i]} playlist={list} onInfo={onInfo} />} />
        ) : (
          <VirtualGrid key="l" count={list.length} gap={4} padding={[wide ? 48 : 12, 6]} initialIndex={start} rowHeight={() => 75} keyOf={(i) => list[i].streamId}
            render={(i) => <ChannelRow ch={list[i]} playlist={list} current={list[i].streamId === app.settings.lastStreamId} />} />
        )}
    </div>
  )
}

/** The card of a channel: what is on, and the next programmes listed like episodes. */
export function ChannelDetail({ ch, playlist, onClose }: Info & { onClose: () => void }) {
  useEffect(() => ensureShortEpg(ch), [ch])
  const fav = app.favorites.has(ch.streamId)
  const guide = (listFor(ch, app.epg, app.shortEpg) ?? []).filter((p) => p.stop > nowSec()).slice(0, 12)
  const now = guide[0] && guide[0].start <= nowSec() ? guide[0] : null
  return (
    <Modal label={ch.name} onClose={onClose}>
      <div className="art nx-channel"><ChannelLogo ch={ch} />
        <div className="over"><div className="acts">
          <button type="button" className="go" onClick={() => playChannel(ch, playlist)}><Icon name="play_arrow" size={26} />Guarda</button>
          <RoundButton icon={fav ? 'check' : 'add'} title={fav ? 'Togli dai preferiti' : 'Aggiungi ai preferiti'} onClick={() => toggleFavorite(ch)} />
          <RoundButton icon="playlist_add" title="Aggiungi a una playlist" onClick={() => choosePlaylists(ch)} />
        </div></div>
      </div>
      <div className="nx-info">
        <div>
          <div className="nx-meta"><span className="nx-livedot">In diretta</span>{now && <span>{timeRange(now)}</span>}{ch.num > 0 && <span className="nx-box">{ch.num}</span>}</div>
          <p><b>{now?.title ?? ch.name}</b>{now?.description && <><br />{now.description}</>}</p>
        </div>
        <aside><div><span>Canale: </span>{ch.name}</div><div><span>Categoria: </span>{categoryOf(ch)}</div></aside>
      </div>
      <h3>Guida TV</h3>
      {guide.length === 0 && <div style={{ padding: '0 48px 40px', color: 'var(--text2)' }}>Nessuna guida per questo canale.</div>}
      {guide.map((p) => {
        const on = p === now
        return (
          <div key={p.start} className={'nx-ep' + (on ? ' on' : '')} style={{ minHeight: 96, cursor: on ? 'pointer' : 'default' }} onClick={() => { if (on) playChannel(ch, playlist) }}>
            <div className="n" style={{ width: 84, fontSize: 18 }}>{timeRange(p).split(' ')[0]}</div>
            <div className="tx"><div><span>{p.title}</span><span style={{ color: on ? 'var(--accent)' : 'var(--text2)', whiteSpace: 'nowrap' }}>{on ? 'In onda' : `${Math.round((p.stop - p.start) / 60)} min`}</span></div>
              {p.description && <LongText text={p.description} />}{on && <ProgressLine progress={progressAt(p, nowSec())} style={{ marginTop: 10 }} />}</div>
          </div>
        )
      })}
      <div style={{ height: 32 }} />
    </Modal>
  )
}

export function ChannelRow({ ch, playlist, current }: { ch: Channel; playlist: Channel[]; current: boolean }) {
  const [now, next] = guideOf(ch)
  const fav = app.favorites.has(ch.streamId)
  const [menu, setMenu] = useState(false)
  return (
    <Clickable onClick={() => playChannel(ch, playlist)} onLongClick={() => setMenu(true)} background="transparent"
      style={{ display: 'flex', alignItems: 'center', padding: 10, height: '100%' }}>
      {menu && <ChannelMenu ch={ch} onDismiss={() => setMenu(false)} />}
      <Artwork url={ch.logo} initials={ch.initials} fit="contain" fontSize={15} style={{ width: 72, height: 48, borderRadius: 8 }} />
      <div style={{ flex: 1, minWidth: 0, marginLeft: 12 }}>
        <div style={{ display: 'flex', alignItems: 'center' }}>
          {ch.num > 0 && <div style={{ color: 'var(--text3)', fontSize: 13, marginRight: 8 }}>{ch.num}</div>}
          <div className="ellipsis" style={{ color: current ? 'var(--accent2)' : 'var(--text)', fontWeight: 600, fontSize: 15 }}>{ch.name}</div>
        </div>
        {now ? (
          <>
            <div className="ellipsis" style={{ color: 'var(--text2)', fontSize: 13 }}>{now.title}</div>
            <ProgressLine progress={progressAt(now, nowSec())} style={{ width: '60%', marginTop: 4 }} />
          </>
        ) : next ? (
          <div className="ellipsis" style={{ color: 'var(--text3)', fontSize: 13 }}>{`Alle ${timeRange(next).split(' ')[0]}: ${next.title}`}</div>
        ) : null}
      </div>
      <div style={{ display: 'flex' }} onClick={(e) => e.stopPropagation()} onPointerDown={(e) => e.stopPropagation()}>
        <IconButton icon="playlist_add" title="Aggiungi a una playlist" color="var(--text3)" onClick={() => choosePlaylists(ch)} />
        <IconButton icon={fav ? 'star' : 'star_border'} title="Preferito" color={fav ? 'var(--star)' : 'var(--text3)'} onClick={() => toggleFavorite(ch)} />
      </div>
    </Clickable>
  )
}

/** Holding a channel: its category in the list, and the favorite. */
function ChannelMenu({ ch, onDismiss }: { ch: Channel; onDismiss: () => void }) {
  const fav = app.favorites.has(ch.streamId)
  return (
    <AlertDialog open title={ch.name} text={'Categoria: ' + categoryOf(ch)} dismiss="Chiudi"
      confirm={fav ? 'Togli dai preferiti' : 'Aggiungi ai preferiti'} onDismiss={onDismiss} onConfirm={() => { toggleFavorite(ch); onDismiss() }} />
  )
}
