import { useEffect, useState } from 'react'
import { AnimatePresence } from 'framer-motion'
import { ToastHost, Loading } from './components/ui.tsx'
import { api, authEvents } from './lib/api.ts'
import { app, screen, start, useApp } from './lib/app.ts'
import { Gate } from './screens/Gate.tsx'
import { Login } from './screens/Login.tsx'
import { Home } from './screens/Home.tsx'
import { MovieDetail, SeriesDetail } from './screens/Details.tsx'
import { Player } from './screens/Player.tsx'
import { QuizDialog } from './screens/Dialogs.tsx'
import { ProfilePicker } from './screens/Profiles.tsx'

type Session = { loggedIn: boolean; username: string | null; version: string; inviteRequired: boolean }

/** App gate: the PWA account first, then the screens of the Android app (MainActivity). */
export function App() {
  const [session, setSession] = useState<'loading' | 'out' | 'in'>('loading')
  useApp()

  useEffect(() => {
    api<Session>('/api/session').then((s) => {
      app.serverVersion = s.version
      app.inviteRequired = s.inviteRequired
      if (s.loggedIn && s.username) {
        setSession('in')
        start(s.username)
      } else setSession('out')
    }).catch(() => setSession('out'))
    const out = () => setSession('out')
    authEvents.addEventListener('logout', out)
    return () => authEvents.removeEventListener('logout', out)
  }, [])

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
      <ProfilePicker />
      <ToastHost />
    </div>
  )
}
