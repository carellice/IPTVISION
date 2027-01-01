import { useEffect, useRef, useState } from 'react'
import * as quiz from '../../../shared/quiz.ts'
import { ActionButton, AlertDialog, Artwork, Clickable, Dialog, Icon, IconButton, type IconName, Pill, Spinner, TextButton, TextField, toast } from '../components/ui.tsx'
import {
  type Listed, type Mark, type Marked, MAX_PLAYLIST_NAME, addToPlaylist, answerQuiz, app, back, choosePlaylists, chooseQuality, deletePlaylist, editPlaylist, inPlaylist, isChannel, markOf, nextQuizRound, openPick, playlistsFor, quizResult, renamePlaylist, restartQuiz, toggleMark, togglePlaylist, useApp,
} from '../lib/app.ts'
import { isJellyfin } from '../lib/jellyfin.ts'
import { episodeLabel, episodeTitle } from '../../../shared/text.ts'
import { FormDialog } from './Profiles.tsx'

// QuizDialog (ui/Quiz.kt), the playlists and the marks (ui/Playlists.kt).

/** In which playlists a title or a channel goes, the card to rename or delete one of them, "Segna come" and the quality to start with. */
export function PlaylistDialogs() {
  useApp()
  const { playlistFor: item, playlistEdit: id, markFor, qualityFor } = app
  const open = item != null || id != null || markFor != null || qualityFor != null
  useEffect(() => {
    if (!open) return
    // Esc closes these and not the card of the title under them.
    const key = (e: KeyboardEvent) => { if (e.key === 'Escape') { e.stopPropagation(); back() } }
    window.addEventListener('keydown', key, true)
    return () => window.removeEventListener('keydown', key, true)
  }, [open])
  return (
    <>
      <FormDialog open={qualityFor != null} onClose={back} title="Scegli la qualità">{qualityFor && <ChooseQuality {...qualityFor} />}</FormDialog>
      <FormDialog open={markFor != null} onClose={back} title="Segna come">{markFor && <ChooseMark t={markFor} />}</FormDialog>
      <FormDialog open={item != null} onClose={back} title="Aggiungi a una playlist">{item && <ChoosePlaylists item={item} />}</FormDialog>
      <FormDialog open={id != null && id in app.playlists} onClose={back} title="Modifica playlist">{id && app.playlists[id] && <EditPlaylist key={id} id={id} />}</FormDialog>
    </>
  )
}

function ChooseQuality({ name, choices }: { name: string; choices: { rank: number; label: string }[] }) {
  const list = useRef<HTMLDivElement>(null)
  useEffect(() => { list.current?.querySelector<HTMLElement>('[role=button]')?.focus() }, [])
  const option = (q: number | 'auto', label: string, about?: string) => (
    <Clickable key={q} onClick={() => chooseQuality(q)} title={label} style={{ padding: '12px 14px', flexShrink: 0 }}>
      <div style={{ color: 'var(--text)', fontSize: 15, fontWeight: 600 }}>{label}</div>
      {about && <div style={{ color: 'var(--text2)', fontSize: 12 }}>{about}</div>}
    </Clickable>
  )
  return (
    <>
      <div className="clamp2" style={{ color: 'var(--text2)', fontSize: 14, marginTop: -8 }}>{name}</div>
      <div ref={list} className="scroll" style={{ maxHeight: '60dvh', display: 'flex', flexDirection: 'column', gap: 6 }}>
        {option('auto', 'Automatica', 'La sceglie dalla velocità della connessione')}
        {choices.map((c) => option(c.rank, c.label))}
      </div>
      <div style={{ display: 'flex', justifyContent: 'flex-end' }}><TextButton text="Annulla" color="var(--text2)" onClick={back} /></div>
    </>
  )
}

const MARKS: [Mark, IconName, string][] = [['seen', 'check_circle', 'Visto'], ['todo', 'bookmark', 'Da vedere'], ['again', 'event_repeat', 'Da rivedere']]

function ChooseMark({ t }: { t: Marked }) {
  const ep = 'episode' in t
  const item = ep ? t.series : t
  const now = markOf(t)
  const own = isJellyfin(item.key)
  const about: Record<Mark, string> = {
    seen: ep ? 'Come se lo avessi guardato fino alla fine' : 'streamId' in t ? 'Esce da La mia lista e da Continua a guardare' : 'Tutti gli episodi, fino all’ultimo uscito',
    todo: ep ? 'Da capo, con la serie in La mia lista' : 'Va in La mia lista',
    again: ep ? 'Resta segnato nell’elenco degli episodi' : 'Ha la sua riga in Il mio D Vision',
  }
  return (
    <>
      <div className="clamp2" style={{ color: 'var(--text2)', fontSize: 14, marginTop: -8 }}>{ep ? `${item.name} · ${episodeLabel(t.episode)} ${episodeTitle(t.episode)}` : item.name}</div>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
        {/* Jellyfin has no "Da rivedere". */}
        {MARKS.filter(([m]) => m !== 'again' || !own).map(([m, icon, label]) => {
          const on = now === m
          return (
            <Clickable key={m} onClick={() => toggleMark(t, m)} title={on ? `Togli ${label}` : label} style={{ display: 'flex', alignItems: 'center', gap: 14, padding: '12px 14px', boxShadow: on ? 'inset 0 0 0 1.5px var(--accent)' : 'none' }}>
              <Icon name={icon} size={24} color={on ? 'var(--accent)' : 'var(--text2)'} />
              <div style={{ minWidth: 0 }}>
                <div style={{ color: on ? 'var(--accent)' : 'var(--text)', fontSize: 15, fontWeight: 600 }}>{label}</div>
                <div style={{ color: 'var(--text2)', fontSize: 12 }}>{about[m]}</div>
              </div>
            </Clickable>
          )
        })}
      </div>
      <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8 }}>
        {!ep && !own && <TextButton text="Scegli una playlist" color="var(--text2)" onClick={() => { back(); choosePlaylists(item) }} />}
        <ActionButton text="Fatto" primary onClick={back} />
      </div>
    </>
  )
}

function ChoosePlaylists({ item }: { item: Listed }) {
  const [name, setName] = useState('')
  const lists = playlistsFor(item)
  const make = () => { addToPlaylist(name, item); setName('') }
  return (
    <>
      <div className="clamp2" style={{ color: 'var(--text2)', fontSize: 14, marginTop: -8 }}>{item.name}</div>
      {lists.length > 0 && (
        <div className="scroll" style={{ maxHeight: '40dvh', display: 'flex', flexDirection: 'column', gap: 6 }}>
          {lists.map(([id, p]) => {
            const on = inPlaylist(id, item)
            return (
              <div key={id} style={{ display: 'flex', alignItems: 'center', flexShrink: 0 }}>
                <Clickable onClick={() => togglePlaylist(id, item)} title={`${on ? 'Togli da' : 'Aggiungi a'} ${p.name}`} style={{ flex: 1, minWidth: 0, display: 'flex', alignItems: 'center', gap: 12, padding: '12px 14px' }}>
                  <Icon name={on ? 'check_circle' : 'add'} size={22} color={on ? 'var(--accent)' : 'var(--text2)'} />
                  <span className="ellipsis" style={{ color: 'var(--text)', fontSize: 15 }}>{p.name}</span>
                </Clickable>
                <IconButton icon="edit" size={20} color="var(--text2)" title={`Modifica playlist ${p.name}`} onClick={() => editPlaylist(id)} />
              </div>
            )
          })}
        </div>
      )}
      <TextField value={name} onChange={(v) => setName(v.slice(0, MAX_PLAYLIST_NAME))} label="Nuova playlist" placeholder={isChannel(item) ? 'Per esempio: Calcio, Notizie…' : 'Per esempio: Marvel, Horror…'} autoComplete="off" onDone={make} autoFocus={lists.length === 0} />
      <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8 }}>
        <TextButton text="Fatto" color="var(--text2)" onClick={back} />
        <ActionButton text="Crea e aggiungi" icon="add" primary disabled={!name.trim()} onClick={make} />
      </div>
    </>
  )
}

function EditPlaylist({ id }: { id: string }) {
  const p = app.playlists[id]
  const [name, setName] = useState(p.name)
  const [removing, setRemoving] = useState(false)
  const save = () => {
    if (renamePlaylist(id, name)) back()
    else toast(name.trim() ? 'Hai già una playlist con questo nome' : 'Scrivi un nome')
  }
  return (
    <>
      <TextField value={name} onChange={(v) => setName(v.slice(0, MAX_PLAYLIST_NAME))} label="Nome" autoComplete="off" onDone={save} />
      <ActionButton text="Salva" primary onClick={save} style={{ width: '100%' }} />
      <TextButton text="Elimina playlist" color="var(--danger)" onClick={() => setRemoving(true)} />
      <AlertDialog open={removing} title={`Eliminare ${p.name}?`} text="Canali, film e serie restano al loro posto: va via solo la playlist." confirm="Elimina" confirmColor="var(--danger)"
        onDismiss={() => setRemoving(false)} onConfirm={() => { back(); deletePlaylist(id) }} />
    </>
  )
}

const card = { borderRadius: 18, background: 'var(--panel)', padding: 20, display: 'flex', flexDirection: 'column', minHeight: 0, maxHeight: '100%' } as const

/** "Cosa guardo?": multiple choice questions, then a few films or series to choose from. "Mi sento fortunato": two questions and one title at random. */
export function QuizDialog() {
  useApp()
  const open = app.quizOpen
  return (
    <Dialog open={open} onDismiss={() => history.back()}>
      {open && <QuizBody />}
    </Dialog>
  )
}

function QuizBody() {
  const step = app.quizStep
  const lucky = app.quizLucky
  const questions = lucky ? quiz.luckyQuestions : quiz.questions
  const done = step >= questions.length
  const loading = done && (app.moviesLoading || app.seriesLoading)
  const result = done && !loading ? quizResult() : null
  return (
    <div style={card}>
      <div style={{ color: 'var(--text)', fontSize: 20, fontWeight: 700 }}>{lucky ? 'Mi sento fortunato' : 'Cosa guardo?'}</div>
      <div style={{ color: 'var(--text2)', fontSize: 13 }}>{done ? (lucky ? 'La roulette ha scelto' : 'I nostri consigli') : `Domanda ${step + 1} di ${questions.length}`}</div>
      <div style={{ height: 14 }} />
      {!done ? (
        <>
          <div style={{ color: 'var(--text)', fontSize: 17, fontWeight: 600 }}>{questions[step].text}</div>
          <div style={{ height: 10 }} />
          <div key={step} className="scroll" style={{ maxHeight: 420, display: 'flex', flexDirection: 'column', gap: 6, padding: 4 }}>
            {questions[step].options.map((o) => (
              <Clickable key={o.value} onClick={() => answerQuiz(questions[step].key, o.value)}
                style={{ padding: '12px 14px', flexShrink: 0 }}>
                <div style={{ color: 'var(--text)', fontSize: 15 }}>{o.label}</div>
              </Clickable>
            ))}
          </div>
        </>
      ) : loading || !result ? (
        <div style={{ display: 'flex', alignItems: 'center' }}>
          <Spinner />
          <div style={{ marginLeft: 14, color: 'var(--text2)' }}>Cerco qualcosa per te…</div>
        </div>
      ) : (
        <>
          {result.note && <div style={{ color: 'var(--text2)', fontSize: 13, marginBottom: 8 }}>{result.note}</div>}
          <div key={app.quizRound} className="scroll" style={{ maxHeight: 400, display: 'flex', flexDirection: 'column', gap: 6, padding: 4 }}>
            {result.picks.map((p) => {
              const [poster, initials, meta, kind] = p.kind === 'film'
                ? [p.movie.poster, p.movie.initials, p.movie.meta, 'Film'] : [p.series.cover, p.series.initials, p.series.meta, 'Serie TV']
              return (
                <Clickable key={p.kind + (p.kind === 'film' ? p.movie.streamId : p.series.seriesId)} onClick={() => openPick(p)}
                  style={{ display: 'flex', alignItems: 'center', padding: 10, flexShrink: 0 }}>
                  <Artwork url={poster} initials={initials} fontSize={12} style={{ width: 44, aspectRatio: '2 / 3', borderRadius: 6 }} />
                  <div style={{ flex: 1, minWidth: 0, marginLeft: 12 }}>
                    <div className="clamp2" style={{ color: 'var(--text)', fontWeight: 600, fontSize: 15 }}>{p.name}</div>
                    <div className="ellipsis" style={{ color: 'var(--text2)', fontSize: 12 }}>{[kind, meta || null].filter(Boolean).join(' · ')}</div>
                  </div>
                </Clickable>
              )
            })}
          </div>
          <div style={{ height: 12 }} />
          <div style={{ display: 'flex', gap: 8 }}>
            <Pill text={lucky ? 'Un altro' : 'Altri consigli'} selected onClick={nextQuizRound} />
            <Pill text="Ricomincia" selected={false} onClick={restartQuiz} />
          </div>
        </>
      )}
    </div>
  )
}

