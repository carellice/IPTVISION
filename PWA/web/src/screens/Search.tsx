import { useEffect, useMemo, useState } from 'react'
import type { Channel } from '../../../shared/model.ts'
import { searchSagas } from '../../../shared/text.ts'
import { ChannelCard, TitleCard, useBack } from '../components/cards.tsx'
import { Empty, Icon, IconButton, Pill, TextField, toast, useWide } from '../components/ui.tsx'
import { app, changeScope, moviesFor, openCategoryHit, openQuiz, search, seriesFor, setQuery, useApp } from '../lib/app.ts'
import { findSagas, jf, searchJellyfin } from '../lib/jellyfin.ts'
import { ALL_ID, type SearchScope, scopeLabel } from '../lib/library.ts'
import { type Kind, SAGA_JELLYFIN, type Title } from '../lib/tmdb.ts'
import { ChannelDetail } from './Browse.tsx'
import { type Saga, SagaCard, SagaPage, useSagas, useTmdbRows } from './Discover.tsx'
import { JellyfinSection } from './Jellyfin.tsx'

// One search for channels, films and series together: the field is in the header, here are the results as cards.

type Recognition = { lang: string; interimResults: boolean; onresult: (e: { results: { 0: { transcript: string } }[] }) => void; onerror: () => void; start: () => void }

/** Voice search: RecognizerIntent with it-IT on the phone, the Web Speech API here. */
function voiceSearch() {
  const W = window as unknown as { SpeechRecognition?: new () => Recognition; webkitSpeechRecognition?: new () => Recognition }
  const Ctor = W.SpeechRecognition ?? W.webkitSpeechRecognition
  if (!Ctor) { toast('Ricerca vocale non disponibile su questo dispositivo'); return }
  try {
    const r = new Ctor()
    r.lang = 'it-IT'
    r.interimResults = false
    r.onresult = (e) => { const t = e.results[0]?.[0]?.transcript; if (t) setQuery(t) }
    r.onerror = () => toast('Ricerca vocale non disponibile su questo dispositivo')
    r.start()
    toast('Cosa vuoi guardare?')
  } catch {
    toast('Ricerca vocale non disponibile su questo dispositivo')
  }
}

/** The answers all in one grid, films and series one after the other as they come. */
const mix = (a: Title[], b: Title[]) => Array.from({ length: Math.max(a.length, b.length) }, (_, i) => [a[i], b[i]]).flat().filter((t) => t != null)

/** What the user's Jellyfin has, asked when the typing stops. */
function useJellyfin(q: string, scope: SearchScope): Title[] {
  const [found, setFound] = useState<Title[]>([])
  const server = app.jellyfin
  useEffect(() => {
    if (!server || q.length < 2 || scope === 'Channels') { setFound([]); return }
    let alive = true
    const t = setTimeout(() => searchJellyfin(q, scope === 'Movies' ? 'Movie' : scope === 'Series' ? 'Series' : undefined).catch(() => []).then((r) => { if (alive) setFound(r) }), 300)
    return () => { alive = false; clearTimeout(t) }
  }, [server, q, scope])
  return found
}

/** The collections that answer: the ones of the list, then the ones of Jellyfin. */
function useFoundSagas(q: string, scope: SearchScope): (Saga & { open: string })[] {
  const { sagas: rows } = useTmdbRows()
  const kind: Kind | undefined = scope === 'Movies' ? 'movie' : scope === 'Series' ? 'tv' : undefined
  const list = useSagas(rows, kind)
  const own = jf.sagas
  const asking = q.length > 1 && scope !== 'Channels'
  const server = app.jellyfin
  useEffect(() => { if (asking && server) void findSagas(rows) }, [asking, server, rows])
  return useMemo(() => (asking ? searchSagas([
    ...list.map((s) => ({ ...s, open: s.row.id })),
    ...own.filter((s) => !kind || s.row.items.filter((t) => t.type === kind).length > 1).map((s) => ({ ...s, open: SAGA_JELLYFIN + s.row.id })),
  ], q, (s) => s.row.title) : []), [asking, list, own, kind, q])
}

export function SearchSection() {
  useApp()
  const open = app.open.Search
  return !open ? <Results /> : open.startsWith(SAGA_JELLYFIN) ? <JellyfinSection section="Search" /> : <SagaPage section="Search" open={open} />
}

function Results() {
  useApp()
  const wide = useWide()
  const q = app.searchQuery
  const scope = app.searchScope
  const [info, setInfo] = useState<{ ch: Channel; playlist: Channel[] } | null>(null)
  useBack(info != null, () => setInfo(null))
  const results = useMemo(() => search(q, scope), [q, scope, app.live, app.movies, app.series])
  const titles = useMemo(() => mix(results.movies.map((entry) => ({ kind: 'movie', entry, tmdb: null })), results.series.map((entry) => ({ kind: 'tv', entry, tmdb: null }))), [results])
  const empty = q.trim() === ''
  const jellyfin = useJellyfin(q.trim(), scope)
  const sagas = useFoundSagas(q.trim(), scope)
  // Nothing typed yet: something to start from.
  const ideas = useMemo<Title[]>(() => (empty ? mix(moviesFor(ALL_ID).slice(0, 15).map((entry) => ({ kind: 'movie', entry, tmdb: null })), seriesFor(ALL_ID).slice(0, 15).map((entry) => ({ kind: 'tv', entry, tmdb: null }))) : []), [empty, app.movies, app.series])
  const chip = { borderRadius: 6 }
  return (
    <div data-page className="nx-page">
      {!wide && (
        <div style={{ padding: '0 var(--pad) 12px' }}>
          <TextField value={q} onChange={setQuery} placeholder="Titoli, canali, generi" type="search" inputMode="search" autoFocus onDone={() => (document.activeElement as HTMLElement | null)?.blur()}
            leading={<Icon name="search" color="var(--text2)" />} trailing={q ? <IconButton icon="close" title="Cancella" onClick={() => setQuery('')} /> : undefined} />
        </div>
      )}
      <div className="nx-chips" style={{ padding: '12px var(--pad) 4px', flexWrap: wide ? 'wrap' : undefined }}>
        {(Object.keys(scopeLabel) as SearchScope[]).map((s) => <Pill key={s} text={scopeLabel[s]} selected={s === scope} onClick={() => changeScope(s)} style={{ flexShrink: 0 }} />)}
        <Pill text="Cosa guardo?" icon="lightbulb" selected={false} onClick={() => openQuiz()} style={{ flexShrink: 0 }} />
        <Pill text="Mi sento fortunato" icon="casino" selected={false} onClick={() => openQuiz(true)} style={{ flexShrink: 0 }} />
        <Pill text="Voce" icon="mic" selected={false} onClick={voiceSearch} style={{ flexShrink: 0 }} />
      </div>
      {results.categories.length > 0 && (
        <div style={{ display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: 8, padding: '12px var(--pad) 0', fontSize: 16 }}>
          <span style={{ color: 'var(--text3)' }}>Altri titoli da scoprire:</span>
          {results.categories.slice(0, 12).map((c) => <button type="button" key={c.section + c.id} className="nx-tab" style={{ ...chip, background: 'var(--surfaceHover)', padding: '6px 12px' }} onClick={() => openCategoryHit(c)}>{c.name}</button>)}
        </div>
      )}
      {(app.moviesLoading || app.seriesLoading) && scope !== 'Channels' && <div style={{ color: 'var(--text3)', fontSize: 14, padding: '12px var(--pad) 0' }}>Carico anche film e serie…</div>}
      {sagas.length > 0 && <Block title="Collezioni"><div className="nx-grid">{sagas.map((s) => <SagaCard key={s.open} section="Search" saga={s} open={s.open} found />)}</div></Block>}
      {results.channels.length > 0 && <Block title="Canali"><div className="nx-grid wide">{results.channels.map((ch) => <ChannelCard key={ch.streamId} ch={ch} playlist={results.channels} onInfo={(c, playlist) => setInfo({ ch: c, playlist })} />)}</div></Block>}
      {jellyfin.length > 0 && <Block title="Su Jellyfin"><Cards titles={jellyfin} /></Block>}
      {titles.length > 0 && <Block title={sagas.length > 0 || results.channels.length > 0 || jellyfin.length > 0 ? 'Film e serie' : null}><Cards titles={titles} /></Block>}
      {ideas.length > 0 && <Block title="Film e serie consigliati"><Cards titles={ideas} /></Block>}
      {!empty && results.total === 0 && jellyfin.length === 0 && sagas.length === 0 && !app.moviesLoading && !app.seriesLoading && <Empty text={`La ricerca di "${q}" non ha prodotto risultati.`} />}
      {info && <ChannelDetail {...info} onClose={() => setInfo(null)} />}
    </div>
  )
}

const Cards = ({ titles }: { titles: Title[] }) => <div className="nx-grid">{titles.map((t) => <TitleCard key={t.entry.item.key} t={t} />)}</div>

function Block({ title, children }: { title: string | null; children: React.ReactNode }) {
  return <section className="nx-row" style={{ marginTop: 24 }}>{title && <header><h2>{title}</h2></header>}{children}</section>
}
