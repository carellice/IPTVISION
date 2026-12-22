import { useEffect, useState } from 'react'
import { ActionButton, Loading, TextField } from '../components/ui.tsx'
import { api } from '../lib/api.ts'
import { type XtreamList, app, back, loginXtream, useApp, switchXtreamList } from '../lib/app.ts'

/** LoginScreen.kt: the Xtream Codes account, saved on the server (its password never comes back). */
export function Login() {
  useApp()
  const [server, setServer] = useState('')
  const [user, setUser] = useState('')
  const [pass, setPass] = useState('')
  const [alias, setAlias] = useState('')
  const [lists, setLists] = useState<XtreamList[]>([])
  // Opened from Impostazioni to add a list: the current one is still there to go back to.
  const adding = app.stack.length > 1
  useEffect(() => { if (!adding) api<XtreamList[]>('/api/xtream/lists').then(setLists).catch(() => {}) }, [adding])
  const go = () => loginXtream(server, user, pass, alias)
  return (
    <div className="safe scroll" style={{ height: '100%', background: 'radial-gradient(2012px at 50% -54dvh, #6f5518cc 19%, #38290c66 60%, transparent), var(--bg)', display: 'flex', alignItems: 'center', justifyContent: 'center' }}>
      <div style={{ maxWidth: 450, width: '100%', margin: 'auto', padding: 'clamp(24px, 5vw, 48px)', borderRadius: 8, background: 'rgba(0,0,0,.7)', display: 'flex', flexDirection: 'column', gap: 14 }}>
        <div style={{ display: 'flex', alignItems: 'center' }}>
          <img src="/logo.png" alt="" style={{ width: 52, height: 52, borderRadius: 12 }} />
          <div style={{ marginLeft: 14 }}>
            <div style={{ color: 'var(--text)', fontSize: 28, lineHeight: '36px', fontWeight: 700 }}>D Vision</div>
            <div style={{ color: 'var(--text2)', fontSize: 14, lineHeight: '20px' }}>Accedi al tuo account Xtream Codes</div>
          </div>
        </div>
        <div style={{ height: 6 }} />
        {lists.length > 0 && (
          <>
            <div style={{ color: 'var(--text2)', fontSize: 14 }}>Liste salvate</div>
            {lists.map((l) => <ActionButton key={l.index} text={l.alias} icon="login" onClick={() => switchXtreamList(l.index)} style={{ width: '100%' }} />)}
            <div style={{ color: 'var(--text2)', fontSize: 14, marginTop: 6 }}>Oppure aggiungi una lista</div>
          </>
        )}
        <TextField value={alias} onChange={setAlias} label="Nome della lista (facoltativo)" placeholder="Per esempio: Casa, Sport…" />
        <TextField value={server} onChange={setServer} label="Server o link M3U" placeholder="http://server:porta oppure il link get.php completo" inputMode="url" type="url" />
        <TextField value={user} onChange={setUser} label="Nome utente" />
        <TextField value={pass} onChange={setPass} label="Password" type="password" autoComplete="off" onDone={go} />
        {app.loginError && <div style={{ color: 'var(--danger)', fontSize: 14, lineHeight: '20px' }}>{app.loginError}</div>}
        {app.loginBusy ? <Loading text="Accesso in corso…" style={{ padding: 8, height: 'auto' }} />
          : <ActionButton text="Accedi" icon="login" primary onClick={go} style={{ width: '100%' }} />}
        {adding && !app.loginBusy && <ActionButton text="Annulla" icon="arrow_back" onClick={back} style={{ width: '100%' }} />}
        <div style={{ color: 'var(--text3)', fontSize: 12, lineHeight: '16px' }}>
          Se incolli il link M3U completo, nome utente e password si compilano da soli. D Vision è solo un lettore e non contiene canali.
        </div>
      </div>
    </div>
  )
}
