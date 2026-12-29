import { useEffect, useState } from 'react'
import { AnimatePresence } from 'framer-motion'
import { Dialog, ToastHost, Loading } from './components/ui.tsx'
import { api, authEvents } from './lib/api.ts'
import { app, screen, start, useApp } from './lib/app.ts'
import { Gate } from './screens/Gate.tsx'
import { Login } from './screens/Login.tsx'
import { Home } from './screens/Home.tsx'
import { MovieDetail, SeriesDetail } from './screens/Details.tsx'
import { Player } from './screens/Player.tsx'
import { PlaylistDialogs, QuizDialog } from './screens/Dialogs.tsx'
import { ProfilePicker } from './screens/Profiles.tsx'

type Session = { loggedIn: boolean; username: string | null; version: string; inviteRequired: boolean }

/** App gate: the PWA account first, then the screens of the Android app (MainActivity). */
export function App() {
  const [session, setSession] = useState<'loading' | 'out' | 'in'>('loading')
  const [down, setDown] = useState(false)
  useApp()

  useEffect(() => {
    let mounted = true, opened = false, checking = false
    /** Opening the app needs the server: until it answers, the notice stays and this tries again. */
    const check = async () => {
      if (checking) return
      checking = true
      for (;;) {
        try {
          const s = await api<Session>('/api/session', { signal: AbortSignal.timeout(8000) })
          if (typeof s?.loggedIn !== 'boolean') throw new Error('not D Vision')
          if (!mounted) return
          setDown(false)
          if (!opened) {
            opened = true
            app.serverVersion = s.version
            app.inviteRequired = s.inviteRequired
            if (s.loggedIn && s.username) {
              setSession('in')
              start(s.username)
            } else setSession('out')
          }
          break
        } catch {
          if (!mounted) return
          setDown(true)
          await new Promise((r) => setTimeout(r, 3000))
        }
      }
      checking = false
    }
    check()
    // Back to the app from the phone's home screen: it is opened again, unless something is playing.
    const visible = () => { if (!document.hidden && !app.playing) check() }
    document.addEventListener('visibilitychange', visible)
    const out = () => setSession('out')
    authEvents.addEventListener('logout', out)
    return () => { mounted = false; document.removeEventListener('visibilitychange', visible); authEvents.removeEventListener('logout', out) }
  }, [])

  return <>
    <Screens session={session} setSession={setSession} />
    <ServerDown open={down} />
  </>
}

/** The home server does not answer: cannot be dismissed, it goes away by itself when the server is back. */
function ServerDown({ open }: { open: boolean }) {
  return (
    <Dialog open={open} onDismiss={() => {}} width={400}>
      <div role="alertdialog" aria-label="Server non raggiungibile" style={{ background: 'var(--panel)', borderRadius: 12, padding: 24 }}>
        <div style={{ color: 'var(--text)', fontSize: 24, lineHeight: '32px' }}>Server non raggiungibile</div>
        <div style={{ color: 'var(--text2)', fontSize: 14, lineHeight: '20px', marginTop: 16 }}>
          D Vision non riesce a collegarsi al server di casa ({location.host}). Controlla che sia acceso e che questo dispositivo sia nella stessa rete o su Tailscale.
        </div>
        <div style={{ color: 'var(--text2)', fontSize: 14, lineHeight: '20px', marginTop: 12 }}>
          Riprovo da solo ogni pochi secondi: appena il server risponde, questo avviso si chiude.
        </div>
      </div>
    </Dialog>
  )
}

function Screens({ session, setSession }: { session: 'loading' | 'out' | 'in'; setSession: (s: 'in') => void }) {
  if (session === 'loading') return <div className="app" style={{ background: 'var(--bg)' }}><Loading /></div>
  if (session === 'out') {
    return (
      <div className="app">
        <Gate onIn={(username) => { setSession('in'); start(username) }} />
        <ToastHost />
      </div>
    )
  }
  const s = screen()
  return (
    <div className="app" style={{ background: 'var(--bg)' }}>
      {s.kind === 'Login' && <Login />}
      {/* The card of a title opens over the page it comes from. */}
      {(s.kind === 'Home' || s.kind === 'MovieDetail' || s.kind === 'SeriesDetail') && <Home />}
      <AnimatePresence>
        {s.kind === 'MovieDetail' && <MovieDetail key={s.movie.key} movie={s.movie} />}
        {s.kind === 'SeriesDetail' && <SeriesDetail key={s.series.key} series={s.series} />}
      </AnimatePresence>
      {s.kind === 'Player' && <Player />}
      <QuizDialog />
      <PlaylistDialogs />
      <ProfilePicker />
      <ToastHost />
    </div>
  )
}
