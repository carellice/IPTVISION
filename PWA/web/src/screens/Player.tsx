import { type CSSProperties, type ReactNode, type RefObject, useCallback, useEffect, useRef, useState } from 'react'
import { AnimatePresence, motion } from 'framer-motion'
import type { Channel, Series } from '../../../shared/model.ts'
import { progressAt, timeRange } from '../../../shared/epg.ts'
import { episodeDuration, episodeLabel, episodeTitle, formatTime, seasonName, withoutQuality } from '../../../shared/text.ts'
import { ChannelLogo, Pic } from '../components/cards.tsx'
import { Clickable, Icon, type IconName, Spinner } from '../components/ui.tsx'
import { api } from '../lib/api.ts'
import {
  addBackHandler, app, back, cancelCountdown, guideOf, liveQualities, liveQualityIndex, nextEpisode, nextEpisodeSoon, previousEpisode, playChannel, playChannelNumber, playEpisode, playEpisodeOffset, player, progress, setLiveQuality,
  toggleFavorite, useApp, zap,
} from '../lib/app.ts'
import { cardOf } from '../lib/jellyfin.ts'
import { hasTmdb, img, useLookup } from '../lib/tmdb.ts'

// Full screen video with the controls of the streaming players: the bar with the time left, everything on one line under it,
// the panels (episodes or channels, audio, speed) above their button, "Stai guardando" when it stays in pause.

type Pop = 'next' | 'list' | 'audio' | 'speed' | null
const VOLUME = 'iptvision.volume'

/** Outline controls, drawn for this screen: the icon font has only the filled ones. */
const ten = '<text x="12" y="15.4" text-anchor="middle" font-size="9" font-weight="700" fill="currentColor" stroke="none">10</text>'
const speaker = '<path d="M1.2 8.4h4.5L11.2 3.6v16.8l-5.5-4.8H1.2z"/>'
const glyphs: Partial<Record<IconName, string>> = {
  play_arrow: '<path fill="currentColor" d="M5 3.6v16.8L20 12z"/>',
  pause: '<path stroke="none" fill="currentColor" d="M3.8 2.7h6.5v18.6H3.8zM13.7 2.7h6.5v18.6h-6.5z"/>',
  replay_10: '<path d="M3 7.2A10 10 0 1 0 8 2.9M2.6 1.4v5.8h5.8"/>' + ten,
  forward_10: '<path d="M21 7.2A10 10 0 1 1 16 2.9M21.4 1.4v5.8h-5.8"/>' + ten,
  volume_up: speaker + '<path d="M14 8.8a4.6 4.6 0 0 1 0 6.4M17 6.2a8.4 8.4 0 0 1 0 11.6M20 3.6a12 12 0 0 1 0 16.8"/>',
  volume_off: speaker + '<path d="M14.6 8.6l6.8 6.8M21.4 8.6l-6.8 6.8"/>',
  skip_next: '<path d="M2.8 3.8v16.4L16.6 12zM20.9 2.8v18.4"/>',
  skip_previous: '<path d="M21.2 3.8v16.4L7.4 12zM3.1 2.8v18.4"/>',
  video_library: '<path d="M1.2 12h14.6v8.6H1.2zM5 8.4V8h14.6v8.4h-.4M8.6 4.4V4h14.2v8.6h-.4"/>',
  subtitles: '<path d="M1.6 3.4h20.8v14.4h-4.2v3.6l-4.4-3.6H1.6zM5 8.6h6M13 8.6h6M5 12.6h3.4M10.4 12.6H19"/>',
  speed: '<path d="M5.2 20.4a10.6 10.6 0 1 1 13.6 0M12 13.6l4.8-4.8"/>',
  fullscreen: '<path d="M1.2 8.4V3.6h6M16.8 3.6h6v4.8M22.8 15.6v4.8h-6M7.2 20.4h-6v-4.8"/>',
  fullscreen_exit: '<path d="M7.2 3.6v4.8h-6M22.8 8.4h-6V3.6M16.8 20.4v-4.8h6M1.2 15.6h6v4.8"/>',
  arrow_back: '<path d="M21.4 12H3.4M10.6 4.4L3 12l7.6 7.6"/>',
  info_outline: '<circle cx="12" cy="12" r="10"/><path d="M12 10.6v6.6M12 6.4v2.2"/>',
  keyboard_arrow_up: '<path d="M3.6 16.4L12 8l8.4 8.4"/>',
  keyboard_arrow_down: '<path d="M3.6 7.6L12 16l8.4-8.4"/>',
  list: '<path d="M1.6 5h20.8M1.6 12h20.8M1.6 19h20.8"/>',
}
const Glyph = ({ name }: { name: IconName }) => glyphs[name]
  ? <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2.1" aria-hidden dangerouslySetInnerHTML={{ __html: glyphs[name] }} />
  : <Icon name={name} />

const coarse = () => matchMedia('(pointer: coarse)').matches

export function Player() {
  useApp()
  const p = app.playing
  const video = useRef<HTMLVideoElement>(null)
  const [ui, setUi] = useState(true)
  const [touched, setTouched] = useState(0)
  const [pop, setPop] = useState<Pop>(null)
  const [info, setInfo] = useState(false)
  const [digits, setDigits] = useState('')
  const [flash, setFlash] = useState<{ n: number; icon: IconName } | null>(null)
  const [full, setFull] = useState(!!document.fullscreenElement)
  const [volume, setVolume] = useState(() => Math.min(1, Math.max(0, Number(localStorage.getItem(VOLUME) ?? 1) || 0)))
  const [speed, setSpeed] = useState(1)
  const overPop = useRef(false)
  const live = p?.kind === 'Live'
  const paused = player.state === 'Paused'

  const show = useCallback(() => { setUi(true); setTouched((n) => n + 1) }, [])
  const hide = useCallback(() => { setUi(false); setPop(null) }, [])
  const blink = useCallback((icon: IconName) => setFlash((f) => ({ n: (f?.n ?? 0) + 1, icon })), [])
  const toggle = useCallback(() => { blink(player.state === 'Paused' ? 'play_arrow' : 'pause'); player.togglePause(); show() }, [blink, show])
  const skip = useCallback((s: number) => { player.seekBy(s * 1000); if (Math.abs(s) === 10) blink(s < 0 ? 'replay_10' : 'forward_10'); show() }, [blink, show])

  useEffect(() => {
    player.attach(video.current)
    return () => player.attach(null)
  }, [])
  useEffect(() => { if (video.current) video.current.volume = volume; localStorage.setItem(VOLUME, String(volume)) }, [volume])
  // A new source puts the rate back to the default one: both are set.
  useEffect(() => { const v = video.current; if (v) { v.defaultPlaybackRate = live ? 1 : speed; v.playbackRate = live ? 1 : speed } }, [speed, live])

  // Phone: landscape and full screen while watching, like the native player.
  useEffect(() => {
    const el = document.documentElement
    if (matchMedia('(pointer: coarse)').matches && !document.fullscreenElement) {
      el.requestFullscreen?.().then(() => (screen.orientation as { lock?: (o: string) => Promise<void> }).lock?.('landscape')).catch(() => { /* not allowed */ })
    }
    const onFull = () => setFull(!!document.fullscreenElement)
    document.addEventListener('fullscreenchange', onFull)
    let lock: { release: () => Promise<void> } | null = null
    ;(navigator as { wakeLock?: { request: (t: string) => Promise<{ release: () => Promise<void> }> } }).wakeLock?.request('screen').then((l) => { lock = l }).catch(() => {})
    return () => {
      document.removeEventListener('fullscreenchange', onFull)
      lock?.release().catch(() => {})
      try { screen.orientation.unlock() } catch { /* not supported */ }
      if (document.fullscreenElement) document.exitFullscreen().catch(() => {})
    }
  }, [])

  // In the background the TV must not keep playing.
  useEffect(() => {
    let resume = false
    const on = () => {
      if (document.visibilityState === 'hidden') {
        resume = player.state !== 'Paused'
        if (resume) player.togglePause()
      } else if (resume) {
        resume = false
        player.togglePause()
      }
    }
    document.addEventListener('visibilitychange', on)
    return () => document.removeEventListener('visibilitychange', on)
  }, [])

  // The controls show at every change of channel or episode and go away by themselves.
  const itemKey = p?.kind === 'Live' ? `c${p.channel.streamId}` : p?.kind === 'Film' ? p.movie.key : p?.kind === 'Ep' ? p.episode.id : ''
  useEffect(show, [itemKey, show])
  useEffect(() => { if (player.state === 'Reconnecting') show() }, [player.state, show])
  useEffect(() => {
    if (!ui || (player.state !== 'Playing' && player.state !== 'Paused')) return
    const t = setInterval(() => { if (!overPop.current) hide() }, player.state === 'Paused' ? 6000 : 3500)
    return () => clearInterval(t)
  }, [ui, touched, player.state, pop, hide])
  useEffect(() => { if (!pop) overPop.current = false }, [pop])
  useEffect(() => {
    if (!digits) return
    const t = setTimeout(() => {
      const n = parseInt(digits, 10)
      if (!Number.isNaN(n)) playChannelNumber(n)
      setDigits('')
    }, 1500)
    return () => clearTimeout(t)
  }, [digits])

  // Back closes the panels first, then the player.
  const open = useRef({ pop, info })
  open.current = { pop, info }
  useEffect(() => addBackHandler(() => {
    if (open.current.info) { setInfo(false); return true }
    if (open.current.pop) { setPop(null); return true }
    return false
  }), [])

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      const k = e.key
      const t = e.target as HTMLElement
      if (k === 'Escape') { e.preventDefault(); history.back(); return }
      // A key already used, or meant for the choice of the quality over the player.
      if (e.defaultPrevented || app.qualityFor || open.current.info || t.tagName === 'INPUT') return
      // The focused button keeps its own keys.
      if ((k === 'Enter' || k === ' ') && t.closest('button')) { show(); return }
      const run = (f: () => void) => { e.preventDefault(); f() }
      if (k === 'ArrowUp') run(() => (live ? zap(+1) : skip(60)))
      else if (k === 'ArrowDown') run(() => (live ? zap(-1) : skip(-60)))
      else if (k === 'PageUp' || k === 'MediaTrackNext') run(() => (live ? zap(+1) : playEpisodeOffset(+1)))
      else if (k === 'PageDown' || k === 'MediaTrackPrevious') run(() => (live ? zap(-1) : playEpisodeOffset(-1)))
      else if (k === 'ArrowLeft') run(() => { if (live) { show(); setPop('list') } else skip(-10) })
      else if (k === 'ArrowRight') run(() => (live ? show() : skip(10)))
      else if (k === 'Enter') run(show)
      else if (k === ' ' || k === 'MediaPlayPause') run(toggle)
      else if (k === 'i' || k === 'I') run(() => setUi((o) => !o))
      else if (k === 'm' || k === 'M') run(() => { setVolume((v) => (v > 0 ? 0 : 1)); show() })
      else if (k === 'f' || k === 'F') run(toggleFull)
      else if (/^[0-9]$/.test(k) && live) run(() => setDigits((d) => (d.length < 5 ? d + k : d)))
      else if (k === 'Tab') show()
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [live, show, skip, toggle])

  if (!p) return null
  // Idle: the speed is being measured, or the versions looked up, before the stream opens.
  const busy = (player.state === 'Idle' && app.nextEpisodeCountdown == null) || player.state === 'Connecting' || player.state === 'Buffering' || player.state === 'Reconnecting'
  const touch = coarse()
  const button = (icon: IconName, title: string, run: () => void, on = false) => <button type="button" className={'ib' + (on ? ' on' : '')} title={title} aria-label={title} onClick={() => { run(); setTouched((n) => n + 1) }}><Glyph name={icon} /></button>
  /** The panels open under the pointer, or with a touch. */
  const popButton = (id: Exclude<Pop, null>, icon: IconName, title: string) => <span data-pop onPointerEnter={(e) => { if (e.pointerType === 'mouse') setPop(id) }}>{button(icon, title, () => setPop(touch && pop === id ? null : id), pop === id)}</span>
  const close = () => setPop(null)

  return (
    <div className={'nx player nx-player' + (ui ? '' : ' idle')} onPointerMove={(e) => { if (e.pointerType === 'mouse') show() }}
      onClick={() => { if (pop) close(); else if (touch) { if (ui) hide(); else show() } else toggle() }} onDoubleClick={() => { if (!touch) toggleFull() }}>
      <video ref={video} playsInline />

      <AnimatePresence>
        {paused && !ui && !live && app.nextEpisodeCountdown == null && (
          <motion.div key="idle" className="nx-idle" initial={{ opacity: 0 }} animate={{ opacity: 1 }} exit={{ opacity: 0 }} transition={{ duration: 0.4 }}>
            <small>Stai guardando</small>
            <b>{withoutQuality(p.kind === 'Film' ? p.movie.name : p.series.name)}</b>
            {p.kind === 'Ep' && <><small style={{ color: '#fff' }}>{`${seasonName(p.episode.season)}: Ep. ${p.episode.number} · ${episodeTitle(p.episode)}`}</small>{p.episode.plot && <p className="clamp4">{p.episode.plot}</p>}</>}
          </motion.div>
        )}
      </AnimatePresence>

      {busy && (
        <div style={{ position: 'absolute', inset: 0, display: 'flex', flexDirection: 'column', alignItems: 'center', justifyContent: 'center', pointerEvents: 'none' }}>
          <Spinner size={72} />
          {player.state === 'Reconnecting' && <div style={{ marginTop: 16, background: '#00000099', borderRadius: 4, padding: '6px 12px' }}>Riconnessione… tentativo {player.attempt}</div>}
        </div>
      )}
      {flash && !busy && <div key={flash.n} className="nx-flash"><Glyph name={flash.icon} /></div>}
      {digits && <div style={{ position: 'absolute', top: 28, right: 28, fontSize: 48, lineHeight: '56px', fontWeight: 700, background: '#000000AA', borderRadius: 4, padding: '6px 18px', pointerEvents: 'none' }}>{digits}</div>}

      <AnimatePresence>
        {ui && (
          <motion.div key="ui" className="ui" initial={{ opacity: 0 }} animate={{ opacity: 1 }} exit={{ opacity: 0 }} transition={{ duration: 0.25 }}
            // The pointer leaves no focus on the buttons: Space keeps meaning play and pause.
            onMouseDown={(e) => { if ((e.target as HTMLElement).closest('button')) e.preventDefault() }}>
            <div className="top" onClick={(e) => e.stopPropagation()} onDoubleClick={(e) => e.stopPropagation()}>
              {button('arrow_back', 'Indietro', () => back())}
              {button('info_outline', 'Informazioni tecniche', () => setInfo(true))}
            </div>
            {touch && !busy && (
              <div className="nx-center">
                {live ? button('keyboard_arrow_down', 'Canale precedente', () => zap(-1)) : button('replay_10', 'Indietro 10 secondi', () => skip(-10))}
                <span className="main">{button(paused ? 'play_arrow' : 'pause', paused ? 'Riproduci' : 'Pausa', toggle)}</span>
                {live ? button('keyboard_arrow_up', 'Canale successivo', () => zap(+1)) : button('forward_10', 'Avanti 10 secondi', () => skip(10))}
              </div>
            )}
            <div className="bottom" onClick={(e) => e.stopPropagation()} onDoubleClick={(e) => e.stopPropagation()}>
              {/* An open panel covers the bar: it keeps its place, hidden. */}
              <div style={{ visibility: pop ? 'hidden' : undefined }}>{p.kind === 'Live' ? <LiveBar ch={p.channel} /> : <Seek video={video} onAny={show} />}</div>
              <div className="ctl" onPointerOver={(e) => { if (e.pointerType === 'mouse' && (e.target as HTMLElement).closest('button:not([data-pop] *)')) close() }}>
                <div>
                  {!touch && <>
                    {button(paused ? 'play_arrow' : 'pause', paused ? 'Riproduci' : 'Pausa', toggle)}
                    {!live && button('replay_10', 'Indietro 10 secondi', () => skip(-10))}
                    {!live && button('forward_10', 'Avanti 10 secondi', () => skip(10))}
                    {live && button('keyboard_arrow_down', 'Canale precedente', () => zap(-1))}
                    {live && button('keyboard_arrow_up', 'Canale successivo', () => zap(+1))}
                    <div className="nx-vol">
                      {button(volume > 0 ? 'volume_up' : 'volume_off', volume > 0 ? 'Disattiva audio' : 'Attiva audio', () => setVolume(volume > 0 ? 0 : 1))}
                      {/* The pointer leaves no focus here either: the arrows go back to skipping 10 seconds. */}
                      <div className="v"><input type="range" aria-label="Volume" onPointerUp={(e) => e.currentTarget.blur()} style={{ '--v': `${volume * 100}%` } as CSSProperties} min={0} max={1} step={0.05} value={volume} onChange={(e) => { setVolume(Number(e.target.value)); show() }} /></div>
                    </div>
                  </>}
                </div>
                <div className="what">
                  {p.kind === 'Live' ? <><b>{p.channel.name}</b>{guideOf(p.channel)[0]?.title}</> : p.kind === 'Film' ? <b>{withoutQuality(p.movie.name)}</b>
                    : <><b>{withoutQuality(p.series.name)}</b>{episodeLabel(p.episode)}<span>{episodeTitle(p.episode)}</span></>}
                </div>
                <div>
                  {p.kind === 'Live' && button(app.favorites.has(p.channel.streamId) ? 'star' : 'star_border', 'Preferito', () => toggleFavorite(p.channel))}
                  {p.kind === 'Ep' && previousEpisode() && button('skip_previous', 'Episodio precedente', () => { close(); playEpisodeOffset(-1) })}
                  {p.kind === 'Ep' && nextEpisode() && <span data-pop onPointerEnter={(e) => { if (e.pointerType === 'mouse') setPop('next') }}>{button('skip_next', 'Episodio successivo', () => { close(); playEpisodeOffset(+1) }, pop === 'next')}</span>}
                  {p.kind !== 'Film' && popButton('list', p.kind === 'Live' ? 'list' : 'video_library', p.kind === 'Live' ? 'Canali' : 'Episodi')}
                  {popButton('audio', 'subtitles', p.kind === 'Live' ? 'Qualità e audio' : 'Audio e sottotitoli')}
                  {p.kind !== 'Live' && popButton('speed', 'speed', 'Velocità')}
                  {button(full ? 'fullscreen_exit' : 'fullscreen', full ? 'Esci da schermo intero' : 'Schermo intero', toggleFull)}
                </div>
              </div>
            </div>
            {pop && (
              <div className="nx-pp" onClick={(e) => e.stopPropagation()} onPointerEnter={() => { overPop.current = true }} onPointerLeave={() => { overPop.current = false }}>
                {pop === 'next' && <NextPreview close={close} />}
                {pop === 'list' && (p.kind === 'Live' ? <ChannelList close={close} /> : <EpisodeList close={close} />)}
                {pop === 'audio' && <Tracks close={close} />}
                {pop === 'speed' && <div className="cols"><div><h4>Velocità di riproduzione</h4>{[0.5, 0.75, 1, 1.25, 1.5].map((v) => <Option key={v} label={v === 1 ? '1x (normale)' : `${v}x`} on={v === speed} onClick={() => { setSpeed(v); close() }} />)}</div></div>}
              </div>
            )}
          </motion.div>
        )}
      </AnimatePresence>

      {info && <InfoPanel close={() => setInfo(false)} />}
      {app.nextEpisodeCountdown != null ? <NextEpisode /> : p.kind === 'Ep' && !pop && <NextSoon key={p.episode.id} />}
    </div>
  )
}

function toggleFull() {
  if (document.fullscreenElement) document.exitFullscreen().catch(() => {})
  else document.documentElement.requestFullscreen?.().catch(() => {})
}

/** The picture at [url], one at a time: who moves fast skips some, and the last one stays until the next comes. */
function useFrame(url: string | null) {
  const [shown, setShown] = useState<string | null>(null)
  const want = useRef(url)
  const busy = useRef(false)
  want.current = url
  useEffect(() => {
    if (!url) { setShown(null); return }
    if (busy.current) return
    const load = (u: string) => {
      busy.current = true
      const next = (ok: boolean) => {
        busy.current = false
        if (ok && want.current) setShown(u)
        if (want.current && want.current !== u) load(want.current)
      }
      const i = new Image()
      i.onload = () => next(true)
      i.onerror = () => next(false)
      i.src = u
    }
    load(url)
  }, [url])
  return url && shown
}

/** The bar to move in the film, with the time and the picture under the pointer and the time left at its end. */
function Seek({ video, onAny }: { video: RefObject<HTMLVideoElement>; onAny: () => void }) {
  const [drag, setDrag] = useState<number | null>(null)
  const [over, setOver] = useState<number | null>(null)
  const track = useRef<HTMLDivElement>(null)
  const dur = player.durationMs
  const value = drag ?? (dur > 0 ? Math.min(1, player.positionMs / dur) : 0)
  // How far it is downloaded, counted from the playing point: a stream converted by the server starts its own clock at 0.
  const v = video.current
  let ahead = 0
  if (v) for (let i = 0; i < v.buffered.length; i++) if (v.buffered.start(i) <= v.currentTime + 0.5) ahead = Math.max(ahead, v.buffered.end(i) - v.currentTime)
  const loaded = dur > 0 ? Math.min(1, (player.positionMs + ahead * 1000) / dur) : 0
  const at = (x: number) => {
    const r = track.current!.getBoundingClientRect()
    return Math.min(1, Math.max(0, (x - r.left) / r.width))
  }
  const tip = drag ?? over
  const picture = useFrame(tip != null && dur > 0 ? player.frame(tip * dur) : null)
  return (
    <div className="bar">
      <div ref={track} className="nx-seek" role="slider" aria-label="Posizione" aria-valuemin={0} aria-valuemax={Math.round(dur / 1000)} aria-valuenow={Math.round((value * dur) / 1000)} aria-valuetext={formatTime(value * dur)}
        onPointerDown={(e) => { if (dur <= 0) return; e.currentTarget.setPointerCapture(e.pointerId); setDrag(at(e.clientX)); onAny() }}
        onPointerMove={(e) => { const v = at(e.clientX); if (e.pointerType === 'mouse') setOver(v); if (drag != null && v !== drag) { setDrag(v); player.scrub(v * dur); onAny() } }}
        onPointerLeave={() => setOver(null)}
        onPointerUp={() => { if (drag != null) player.seekTo(drag * dur); setDrag(null) }}
        onPointerCancel={() => { player.cancelScrub(); setDrag(null) }}>
        <div className="t"><i className="b" style={{ width: `${loaded * 100}%` }} /><i style={{ width: `${value * 100}%` }} /></div>
        <div className="k" style={{ left: `${value * 100}%` }} />
        {tip != null && dur > 0 && <div className="tip" style={{ left: picture ? `clamp(122px, ${tip * 100}%, calc(100% - 122px))` : `${tip * 100}%` }}>{picture && <img src={picture} alt="" />}{formatTime(tip * dur)}</div>}
      </div>
      <span>{dur > 0 ? formatTime(dur * (1 - value)) : '--:--'}</span>
    </div>
  )
}

/** Live: the same bar shows how far the programme is. */
function LiveBar({ ch }: { ch: Channel }) {
  const [now, next] = guideOf(ch)
  const v = now ? progressAt(now, Date.now() / 1000) : 1
  return (
    <>
      {(now || next) && <div style={{ display: 'flex', justifyContent: 'space-between', gap: 20, fontSize: 14, color: 'var(--soft)' }}><span>{now && timeRange(now)}</span>{next && <span className="ellipsis">{`Dopo: ${timeRange(next).split(' ')[0]} ${next.title}`}</span>}</div>}
      <div className="bar"><div className="nx-seek live"><div className="t"><i style={{ width: `${v * 100}%` }} /></div>{now && <div className="k" style={{ left: `${v * 100}%` }} />}</div><span className="nx-livedot">IN DIRETTA</span></div>
    </>
  )
}

const Option = ({ label, on, onClick }: { label: string; on: boolean; onClick: () => void }) => <button type="button" className={'opt' + (on ? ' on' : '')} aria-pressed={on} onClick={onClick}>{on && <Icon name="check" />}{label}</button>

function Tracks({ close }: { close: () => void }) {
  const audio = player.audioTracks
  const qualities = liveQualities()
  const current = liveQualityIndex()
  const col = (title: string, children: ReactNode) => <div><h4>{title}</h4>{children}</div>
  return (
    <div className="cols">
      {qualities.length > 0 && col('Qualità', qualities.map((q) => <Option key={q.index} label={q.label} on={q.index === current} onClick={() => { setLiveQuality(q.index, q.label); close() }} />))}
      {col('Audio', audio.length > 1 ? audio.map((t) => <Option key={t.index} label={t.label} on={t.selected} onClick={() => { player.selectAudio(t.index); close() }} />) : <Option label={audio[0]?.label || 'Originale'} on onClick={close} />)}
      {col('Sottotitoli', [{ index: -1, label: 'Disattivati' }, ...player.subtitles].map((s) => <Option key={s.index} label={s.label} on={s.index === player.subtitle} onClick={() => { player.selectSubtitle(s.index); close() }} />))}
    </div>
  )
}

/** Brings the row playing now to the middle of its list. */
function useCurrentInView() {
  const ref = useRef<HTMLDivElement>(null)
  useEffect(() => {
    const box = ref.current?.parentElement
    const on = ref.current?.querySelector<HTMLElement>('.on')
    if (box && on) box.scrollTop = on.offsetTop - box.clientHeight / 2
  }, [])
  return ref
}

function ChannelList({ close }: { close: () => void }) {
  const ref = useCurrentInView()
  const p = app.playing
  if (p?.kind !== 'Live') return null
  return (
    <div className="nx-list">
      <h3>Canali</h3>
      <div className="rows"><div ref={ref}>
        {p.playlist.map((ch) => {
          const [now] = guideOf(ch)
          return (
            <button type="button" key={ch.streamId} className={'it ch' + (ch.streamId === p.channel.streamId ? ' on' : '')} onClick={() => { playChannel(ch, p.playlist); close() }}>
              <div className="im nx-channel"><ChannelLogo ch={ch} /></div>
              <div className="tx"><b className="ellipsis">{(ch.num > 0 ? `${ch.num}  ` : '') + ch.name}</b><span className="ellipsis">{now?.title ?? 'In diretta'}</span></div>
              {now && <Line v={progressAt(now, Date.now() / 1000)} />}
            </button>
          )
        })}
      </div></div>
    </div>
  )
}

const Line = ({ v }: { v: number }) => <div className="ln"><i style={{ width: `${Math.min(1, v) * 100}%` }} /></div>

/** One season at a time; the first tap opens an episode, the second plays it. The arrow goes to the seasons. */
function EpisodeList({ close }: { close: () => void }) {
  const ref = useCurrentInView()
  const p = app.playing
  const [season, setSeason] = useState(p?.kind === 'Ep' ? p.episode.season : 0)
  const [open, setOpen] = useState(p?.kind === 'Ep' ? p.episode.id : '')
  const scene = useScene(p?.kind === 'Ep' ? p.series : null)
  const [pick, setPick] = useState<boolean | null>(null)
  if (p?.kind !== 'Ep') return null
  const seasons = [...new Set(p.episodes.map((e) => e.season))].sort((a, b) => (a || 1e6) - (b || 1e6))
  return (
    <div className="nx-list">
      <motion.div key={pick ? 'seasons' : 'episodes'} className="pane" initial={{ x: pick == null ? 0 : pick ? '-100%' : '100%' }} animate={{ x: 0 }} transition={{ duration: 0.25, ease: 'easeOut' }}>
        {pick ? <>
          <h3>{p.series.name}</h3>
          <div className="rows">{seasons.map((n) => <button type="button" key={n} className="it se" onClick={() => { setSeason(n); setPick(false) }}>{n === season && <Icon name="check" />}<b>{seasonName(n)}</b></button>)}</div>
        </> : <>
          {seasons.length > 1 ? <h3><button type="button" onClick={() => setPick(true)} aria-label="Tutte le stagioni"><Glyph name="arrow_back" />{seasonName(season)}</button></h3> : <h3>{p.series.name}</h3>}
          <div className="rows"><div ref={ref}>
            {p.episodes.filter((e) => e.season === season).map((e) => {
              const playing = e.id === p.episode.id
              const on = e.id === open
              return (
                <button type="button" key={e.id} className={'it ep' + (on ? ' on' : '')} aria-expanded={on} onClick={() => { if (!on) { setOpen(e.id); return } if (!playing) playEpisode(p.series, e, p.episodes); close() }}>
                  <div className="hd"><b className="n">{e.number}</b><b className="tt">{episodeTitle(e)}</b><Line v={progress(`e:${e.id}`)} /></div>
                  {on && <div className="bd"><div className="im"><Pic src={e.image || scene} />{playing ? <em>In riproduzione</em> : <Glyph name="play_arrow" />}</div><p style={{ WebkitLineClamp: 'unset' }}>{e.plot || episodeDuration(e)}</p></div>}
                </button>
              )
            })}
          </div></div>
        </>}
      </motion.div>
    </div>
  )
}

function NextPreview({ close }: { close: () => void }) {
  const p = app.playing
  const e = nextEpisode()
  const scene = useScene(p?.kind === 'Ep' ? p.series : null)
  if (p?.kind !== 'Ep' || !e) return null
  return (
    <div className="nx-list next">
      <h3>Prossimo episodio</h3>
      <button type="button" className="it ep on" onClick={() => { close(); playEpisodeOffset(+1) }}>
        <div className="bd"><div className="im"><Pic src={e.image || scene} /><Glyph name="play_arrow" /></div><p><b>{e.number}<span>{episodeTitle(e)}</span></b>{e.plot || episodeDuration(e)}</p></div>
      </button>
    </div>
  )
}

/** The picture of an episode without its own, like in the series page. */
function useScene(s: Series | null) {
  const tm = useLookup('tv', s?.name ?? '', s?.year ?? null, cardOf(s?.key ?? ''), !!s && hasTmdb())
  return img(tm?.backdrop, 'w500') || s?.cover
}

/** Technical details of the playback, to understand why a film doesn't play on a device. */
function InfoPanel({ close }: { close: () => void }) {
  const [server, setServer] = useState('')
  const [copied, setCopied] = useState(false)
  useEffect(() => {
    const load = () => api<{ ffmpeg: string }>('/api/play/log').then((r) => setServer(r.ffmpeg)).catch((e) => setServer(`non disponibile: ${e instanceof Error ? e.message : e}`))
    load()
    const t = window.setInterval(load, 3000)
    return () => clearInterval(t)
  }, [])
  const rows = player.details()
  const text = [...rows.map(([k, v]) => `${k}: ${v}`), '', 'Registro:', ...player.log, '', `Server: ${server || 'nessun errore'}`].join('\n')
  const copy = () => {
    navigator.clipboard?.writeText(text).then(() => setCopied(true)).catch(() => { /* not allowed: the text can be selected */ })
  }
  const mono: CSSProperties = { fontFamily: 'ui-monospace, Menlo, monospace', fontSize: 12, color: 'var(--text)', whiteSpace: 'pre-wrap', wordBreak: 'break-all', userSelect: 'text' }
  return (
    <div style={{ position: 'absolute', inset: 0, background: '#00000099', display: 'flex', alignItems: 'center', justifyContent: 'center' }}
      onClick={(e) => { e.stopPropagation(); close() }}>
      <div className="scroll" onClick={(e) => e.stopPropagation()}
        style={{ width: 640, maxWidth: 'calc(100% - 32px)', maxHeight: 'calc(100% - 32px)', borderRadius: 16, background: 'var(--panel)', padding: 16, display: 'flex', flexDirection: 'column', gap: 6 }}>
        <div style={{ display: 'flex', alignItems: 'center' }}>
          <div style={{ flex: 1, color: 'var(--text2)', fontWeight: 700, padding: 6 }}>Informazioni tecniche</div>
          <Clickable onClick={copy} background="transparent" style={{ padding: '8px 12px' }}>
            <div style={{ color: 'var(--accent2)', fontWeight: 600 }}>{copied ? 'Copiato' : 'Copia'}</div>
          </Clickable>
          <Clickable onClick={close} title="Chiudi" radius="50%" background="transparent" style={{ padding: 8 }}>
            <Icon name="close" color="var(--text)" />
          </Clickable>
        </div>
        {rows.map(([k, v]) => (
          <div key={k} style={{ display: 'flex', gap: 10, padding: '0 6px' }}>
            <div style={{ width: 120, flexShrink: 0, color: 'var(--text3)', fontSize: 13 }}>{k}</div>
            <div style={mono}>{v}</div>
          </div>
        ))}
        <div style={{ color: 'var(--text2)', fontWeight: 700, padding: '10px 6px 0' }}>Registro</div>
        <div style={{ ...mono, padding: '0 6px' }}>{player.log.join('\n') || 'vuoto'}</div>
        <div style={{ color: 'var(--text2)', fontWeight: 700, padding: '10px 6px 0' }}>Server (ffmpeg)</div>
        <div style={{ ...mono, padding: '0 6px' }}>{server || 'nessun errore'}</div>
      </div>
    </div>
  )
}

/** During the closing credits: the button to go on at once, without a countdown. */
function NextSoon() {
  const [on, setOn] = useState(nextEpisodeSoon)
  useEffect(() => {
    const t = window.setInterval(() => setOn(nextEpisodeSoon()), 500)
    return () => clearInterval(t)
  }, [])
  if (!on) return null
  return (
    <motion.div className="nx-next" initial={{ opacity: 0, y: 20 }} animate={{ opacity: 1, y: 0 }} onClick={(e) => e.stopPropagation()} onDoubleClick={(e) => e.stopPropagation()}>
      <button type="button" className="go" onClick={() => playEpisodeOffset(+1)}><Icon name="play_arrow" /><span>Prossimo episodio</span></button>
    </motion.div>
  )
}

/** End of an episode: the button fills up and the next one starts. */
function NextEpisode() {
  const next = nextEpisode()
  if (!next) return null
  return (
    <motion.div className="nx-next" initial={{ opacity: 0, y: 20 }} animate={{ opacity: 1, y: 0 }} onClick={(e) => e.stopPropagation()}>
      <button type="button" onClick={() => { cancelCountdown(); back() }}>Torna alla serie</button>
      <button type="button" className="go" title={`${episodeLabel(next)} · ${episodeTitle(next)}`} onClick={() => playEpisodeOffset(+1)}><i /><Icon name="play_arrow" /><span>Prossimo episodio</span></button>
    </motion.div>
  )
}
