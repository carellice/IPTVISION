import { type ReactNode, useMemo, useState } from 'react'
import type { Episode, Movie, Series } from '../../../shared/model.ts'
import { episodeDuration, episodeLabel, episodeTitle, formatTime, fullPlot, seasonName, variantKey } from '../../../shared/text.ts'
import { DropMenu, ListButton, Modal, Pic, RoundButton, TitleCard, openTitle } from '../components/cards.tsx'
import { Icon, type IconName, LongText, Spinner, toast, useLongPress } from '../components/ui.tsx'
import { type Mark, app, back, categoryOf, chooseMark, markOf, moviesFor, playEpisode, playMovie, positionOf, progress, resumeEpisode, resumeMs, seriesFor, useApp } from '../lib/app.ts'
import { cardOf, isJellyfin, jf } from '../lib/jellyfin.ts'
import { ALL_ID } from '../lib/library.ts'
import { type Title, type Tmdb, hasTmdb, img, useArt, useLookup } from '../lib/tmdb.ts'

// The card of a film or a series over the page: scene, buttons, plot, episodes, similar titles.

function Frame({ item, tm, poster, play, left, meta, plot, facts, children }: {
  item: Movie | Series; tm: Tmdb | null | undefined; poster: string | null; play: ReactNode; left?: ReactNode; meta: ReactNode; plot?: string | null
  facts: [string, string | null | undefined][]; children?: ReactNode
}) {
  const art = useArt(tm)
  const scene = img(tm?.backdrop, 'w1280')
  return (
    <Modal label={item.name} onClose={() => back()}>
      <div className="art">
        {scene ? <Pic src={scene} /> : <><Pic src={poster} className="blur" /><Pic src={poster} className="fit" /></>}
      </div>
      {/* Over the picture on wide screens, under it on the phone. */}
      <div className="nx-over">
        <div className="over">
          {art?.logo && <img className="mark" src={img(art.logo, 'w500')!} alt={item.name} />}
          <h2 className={'big' + (art?.logo ? ' has-logo' : '')}>{tm?.title || item.name}</h2>
          {left}
          <div className="acts">
            {play}
            <ListButton item={item} />
            <RoundButton icon={markIcon(markOf(item))} title="Segna come visto, da vedere o da rivedere" onClick={() => chooseMark(item)} />
            {!isJellyfin(item.key) && <RoundButton icon="folder" title="Categoria" onClick={() => toast('Categoria: ' + categoryOf(item))} />}
          </div>
        </div>
      </div>
      <div className="nx-info">
        <div><div className="nx-meta">{meta}</div>{plot && <p>{plot}</p>}</div>
        <aside>{facts.filter(([, v]) => v).map(([k, v]) => <div key={k}><span>{k}: </span><span className="clamp3" style={{ color: 'inherit', display: 'inline' }}>{v!.length > 160 ? v!.slice(0, 160) + '…' : v}</span></div>)}</aside>
      </div>
      {children}
      <Similar item={item} />
    </Modal>
  )
}

/** "Da vedere" already shows on the button of the list. */
const markIcon = (m: Mark | null): IconName => (m === 'seen' ? 'check_circle' : m === 'again' ? 'event_repeat' : 'checklist')

const Left = ({ p, text }: { p: number; text: string }) => <div className="left"><div><i style={{ width: `${p * 100}%` }} /></div>{text}</div>

export function MovieDetail({ movie: m }: { movie: Movie }) {
  useApp()
  const info = app.vodInfo
  const resume = resumeMs(m.key)
  const tm = useLookup('movie', m.name, m.year, cardOf(m.key), hasTmdb())
  const pos = positionOf(m.key)
  return (
    <Frame item={m} tm={tm} poster={m.poster || img(tm?.poster, 'w500')} plot={fullPlot(info?.plot, tm?.overview)}
      play={<>
        <button type="button" className="go" onClick={() => playMovie(m)}><Icon name="play_arrow" size={26} />{resume > 0 ? 'Riprendi' : 'Riproduci'}</button>
        {resume > 0 && <RoundButton icon="replay" title="Dall'inizio" onClick={() => playMovie(m, true)} />}
      </>}
      left={resume > 0 && pos ? <Left p={progress(m.key)} text={`${formatTime(pos.p)} di ${formatTime(pos.d)}`} /> : null}
      meta={<><span>{(info?.year ?? tm?.year ?? m.year)?.slice(0, 4)}</span>{info?.duration && <span>{info.duration}</span>}{m.rating > 0 && <span className="nx-box">★ {m.rating.toFixed(1)}</span>}<Quality name={info?.quality ?? m.name} /></>}
      facts={[['Cast', info?.cast], ['Generi', info?.genre || tm?.genres?.join(', ')], ['Regia', info?.director]]} />
  )
}

const Quality = ({ name }: { name: string }) => { const q = name.match(/\b(4K|UHD|FHD|HD|SD)\b/i)?.[1]; return q ? <span className="nx-hd">{q.toUpperCase()}</span> : null }

export function SeriesDetail({ series: s }: { series: Series }) {
  useApp()
  const info = app.seriesInfo
  const tm = useLookup('tv', s.name, s.year, cardOf(s.key), hasTmdb())
  const episodes = info?.episodes ?? []
  // In the order of the list, that has the specials at the end.
  const seasons = useMemo(() => [...new Set(episodes.map((e) => e.season))].sort((a, b) => (a || 1e6) - (b || 1e6)), [episodes])
  const next = useMemo(() => resumeEpisode(episodes, s.seriesId), [episodes, app.positionsVersion])
  const [season, setSeason] = useState(-1)
  const current = season < 0 ? next?.season ?? seasons[0] : season
  const shown = episodes.filter((e) => e.season === current)
  const p = next ? progress(`e:${next.id}`) : 0
  const started = next != null && resumeMs(`e:${next.id}`) > 0
  return (
    <Frame item={s} tm={tm} poster={s.cover || img(tm?.poster, 'w500')} plot={fullPlot(info?.plot, s.plot, tm?.overview)}
      play={next && <button type="button" className="go" onClick={() => playEpisode(s, next, episodes)}><Icon name="play_arrow" size={26} />{started ? 'Riprendi' : 'Riproduci'} {episodeLabel(next)}</button>}
      left={started ? <Left p={p} text={episodeTitle(next!)} /> : null}
      meta={<><span>{(info?.year ?? tm?.year ?? s.year)?.slice(0, 4)}</span>{seasons.length > 0 && <span>{seasons.filter(Boolean).length < 2 ? `${episodes.length} episodi` : `${seasons.filter(Boolean).length} stagioni`}</span>}{s.rating > 0 && <span className="nx-box">★ {s.rating.toFixed(1)}</span>}<Quality name={s.name} /></>}
      facts={[['Cast', info?.cast], ['Generi', info?.genre || s.genre || tm?.genres?.join(', ')]]}>
      <div className="eph"><h3>Episodi</h3>
        {seasons.length > 1 ? <DropMenu right label={seasonName(current ?? 1)} onPick={(n) => setSeason(Number(n))} items={seasons.map((n) => ({ id: String(n), name: seasonName(n), on: n === current }))} /> : <span />}
      </div>
      {episodes.length > 0 && <div className="nx-hint">Tieni premuto un episodio (o tasto destro) per segnarlo come visto, da vedere o da rivedere.</div>}
      {!info && app.seriesInfoLoading && <div style={{ display: 'flex', justifyContent: 'center', padding: 40 }}><Spinner /></div>}
      {episodes.length === 0 && !app.seriesInfoLoading && <div style={{ padding: '0 48px', color: 'var(--text2)' }}>{info ? 'Nessun episodio.' : 'Episodi non disponibili.'}</div>}
      {shown.map((ep) => <EpisodeRow key={ep.id} s={s} scene={img(tm?.backdrop, 'w342')} ep={ep} all={episodes} current={ep.id === next?.id} />)}
    </Frame>
  )
}

function EpisodeRow({ s, scene, ep, all, current }: { s: Series; scene: string | null; ep: Episode; all: Episode[]; current: boolean }) {
  const p = progress(`e:${ep.id}`)
  const again = markOf({ series: s, episode: ep }) === 'again'
  const press = useLongPress(() => chooseMark({ series: s, episode: ep }))
  return (
    <button type="button" className={'nx-ep' + (current ? ' on' : '')} {...press} onClick={() => playEpisode(s, ep, all)}>
      <div className="n">{ep.number}</div>
      <div className="th"><Pic src={ep.image || scene || s.cover} /><Icon name="play_arrow" />{p > 0 && p < 1 && <div className="nx-line"><i style={{ width: `${p * 100}%` }} /></div>}</div>
      <div className="tx">
        <div><span>{episodeTitle(ep)}</span><span style={{ display: 'flex', gap: 6, whiteSpace: 'nowrap', fontWeight: 400 }}>{again ? <Icon name="event_repeat" size={18} color="var(--accent)" /> : p >= 1 && <Icon name="check_circle" size={18} color="var(--accent)" />}{episodeDuration(ep).replace(' ', '')}</span></div>
        {ep.plot && <LongText text={ep.plot} />}
      </div>
    </button>
  )
}

/** "Altri titoli simili": the rest of the same category of the provider, or what Jellyfin suggests. */
function Similar({ item }: { item: Movie | Series }) {
  const [n, setN] = useState(9)
  const isFilm = 'streamId' in item
  const list = useMemo<Title[]>(() => {
    if (isJellyfin(item.key)) return jf.similar.key === item.key ? jf.similar.titles : []
    const own = variantKey(item.name)
    const l: Title[] = isFilm ? moviesFor(item.categoryId ?? ALL_ID).map((e) => ({ kind: 'movie', entry: e, tmdb: null })) : seriesFor(item.categoryId ?? ALL_ID).map((e) => ({ kind: 'tv', entry: e, tmdb: null }))
    return l.filter((t) => variantKey(t.entry.item.name) !== own).slice(0, 45)
  }, [item.key, jf.similar])
  if (list.length === 0) return <div style={{ height: 32 }} />
  return (
    <>
      <h3>Altri titoli simili</h3>
      <div className="nx-more">{list.slice(0, n).map((t) => <SimilarCard key={t.entry.item.key} t={t} />)}</div>
      {n < list.length ? <div className="nx-expand"><RoundButton icon="keyboard_arrow_down" title="Mostra altri titoli" onClick={() => setN(n + 9)} /></div> : <div style={{ height: 32 }} />}
    </>
  )
}

function SimilarCard({ t }: { t: Title }) {
  const it = t.entry.item
  const tm = useLookup(t.kind, it.name, it.year, t.tmdb, hasTmdb())
  const plot = fullPlot(t.kind === 'tv' ? t.entry.item.plot : null, tm?.overview)
  return (
    <div className="nx-sim" onClick={() => openTitle(t)}>
      <TitleCard t={t} known={tm} still />
      <div>
        <div className="row"><div className="nx-meta">{it.rating > 0 && <span className="nx-box">★ {it.rating.toFixed(1)}</span>}<span>{it.year?.slice(0, 4)}</span></div>
          <ListButton item={it} /></div>
        <p className="clamp6">{plot || it.name}</p>
      </div>
    </div>
  )
}
