import { type ReactNode, useEffect, useState } from 'react'
import { ActionButton, Clickable, Dialog, Pill, SectionTitle, Switch, TextButton, TextField, toast } from '../components/ui.tsx'
import { api } from '../lib/api.ts'
import { NetworkStatus } from '../components/network.tsx'
import { type Skin, type Theme, setSkin, setTheme, useSkin, useTheme } from '../lib/skin.ts'
import { type XtreamList, addXtreamList, app, clearCache, logoutXtream, refreshAll, setGroupQualities, setHideAdult, setSingleChannelList, setRequireVpn, setTmdb, updateSettings, useApp, switchXtreamList } from '../lib/app.ts'
import { checkKey, hasTmdb } from '../lib/tmdb.ts'
import { ProfilesSettings } from './Profiles.tsx'

// SettingsSection (ui/SearchSettings.kt) plus what the browser version adds: the account on the
// home server, the devices connected to it and how to use it from the IPTVISION apps.

type Device = { id: string; device: string; createdAt: number; lastSeen: number; current: boolean }

const dateFmt = new Intl.DateTimeFormat('it-IT', { day: 'numeric', month: 'long', year: 'numeric' })
const seenFmt = new Intl.DateTimeFormat('it-IT', { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' })

export function SettingsSection() {
  useApp()
  const [expires, setExpires] = useState<string | null>(null)
  const [devices, setDevices] = useState<Device[] | null>(null)
  const [lists, setLists] = useState<XtreamList[]>([])
  const [passwordOpen, setPasswordOpen] = useState(false)
  const [deleteOpen, setDeleteOpen] = useState(false)
  const [update, setUpdate] = useState<string | null>(null)
  const skin = useSkin()
  const theme = useTheme()

  useEffect(() => {
    api<{ expiresAt: number | null }>('/api/xtream/info')
      .then((i) => setExpires(i.expiresAt ? dateFmt.format(i.expiresAt * 1000) : 'Nessuna'))
      .catch(() => setExpires(null))
      // After /info: it has just written the expiry of the active list.
      .finally(() => api<XtreamList[]>('/api/xtream/lists').then(setLists).catch(() => {}))
    api<Device[]>('/api/devices').then(setDevices).catch(() => setDevices([]))
  }, [])

  const disconnect = async (d: Device) => {
    try { setDevices(await api<Device[]>(`/api/devices/${d.id}`, { method: 'DELETE' })) } catch (e) { toast((e as Error).message) }
  }

  const removeList = async (l: XtreamList) => {
    if (!confirm(`Rimuovere la lista "${l.alias}"?`)) return
    try { setLists(await api<XtreamList[]>(`/api/xtream/lists/${l.index}`, { method: 'DELETE' })) } catch (e) { toast((e as Error).message); return }
    if (l.active) await logoutXtream()
  }

  const logout = async () => {
    try { await api('/api/logout', { method: 'POST' }) } catch { /* the cookie goes anyway */ }
    location.reload()
  }

  const checkUpdates = async () => {
    setUpdate('Controllo in corso…')
    const reg = await navigator.serviceWorker?.getRegistration().catch(() => undefined)
    if (!reg) { setUpdate(`Versione del server ${app.serverVersion}. Gli aggiornamenti arrivano da soli ogni notte.`); return }
    await reg.update().catch(() => {})
    await new Promise((r) => setTimeout(r, 1500))
    if (reg.waiting) {
      navigator.serviceWorker.addEventListener('controllerchange', () => location.reload())
      reg.waiting.postMessage('skipWaiting')
      setUpdate('Nuova versione: la applico…')
    } else setUpdate(`Hai già l'ultima versione (${app.serverVersion}).`)
  }

  const address = location.origin
  return (
    <div className="scroll" style={{ flex: 1 }}>
      <div style={{ maxWidth: 760 }}>
        <SectionTitle title="Impostazioni" />
        {/* The sections in page order: a tap brings each one to the top. */}
        <Row>
          {groups.map((g) => <Pill key={g} text={g} selected={false} onClick={() => document.getElementById(groupId(g))?.scrollIntoView({ behavior: 'smooth', block: 'start' })} />)}
        </Row>

        <Group title="Account IPTV" />
        <Info label="Server" value={app.xtream?.server ?? ''} />
        <Info label="Utente" value={app.xtream?.username ?? ''} />
        {expires && <Info label="Scadenza" value={expires} />}
        <Sub title="Liste IPTV" />
        {lists.length > 0 && (
          <div style={{ display: 'flex', flexDirection: 'column', gap: 6, margin: '4px 0' }}>
            {lists.map((l) => (
              <div key={l.index} style={{ display: 'flex', alignItems: 'center', background: 'var(--surface)', borderRadius: 12, padding: '10px 14px' }}>
                <div style={{ flex: 1, minWidth: 0 }}>
                  <div className="ellipsis" style={{ color: 'var(--text)', fontSize: 15 }}>{l.alias}{l.active ? ' · in uso' : ''}</div>
                  <div className="ellipsis" style={{ color: 'var(--text3)', fontSize: 12 }}>
                    {l.username} · {l.server} · {l.expiresAt ? `scade il ${dateFmt.format(l.expiresAt * 1000)}` : 'nessuna scadenza'}
                  </div>
                </div>
                {!l.active && <TextButton text="Usa" color="var(--accent2)" onClick={() => switchXtreamList(l.index)} />}
                <TextButton text="Rimuovi" color="var(--danger)" onClick={() => removeList(l)} />
              </div>
            ))}
          </div>
        )}
        <Row><ActionButton text="Aggiungi lista" icon="list" onClick={addXtreamList} /></Row>

        <Row><ActionButton text="Esci dall'account IPTV" icon="logout" onClick={logoutXtream} /></Row>

        <Group title="Server di casa" />
        <Info label="Accesso" value={app.username} />
        <div style={{ padding: '6px 0' }}><NetworkStatus detail /></div>
        <Text>
          Per guardare dalle app IPTVISION di Android, Windows o dei TV LG e Samsung passando da questo server, apri nelle loro
          impostazioni "Server di casa" e scrivi <b style={{ color: 'var(--text)' }}>{address}</b> (oppure l'indirizzo IP del server
          con la porta), poi accedi con questo stesso account.
        </Text>
        {devices && devices.length > 0 && (
          <div style={{ display: 'flex', flexDirection: 'column', gap: 6, margin: '8px 0' }}>
            {devices.map((d) => (
              <div key={d.id} style={{ display: 'flex', alignItems: 'center', background: 'var(--surface)', borderRadius: 12, padding: '10px 14px' }}>
                <div style={{ flex: 1, minWidth: 0 }}>
                  <div className="ellipsis" style={{ color: 'var(--text)', fontSize: 15 }}>{d.device}{d.current ? ' · questo' : ''}</div>
                  <div style={{ color: 'var(--text3)', fontSize: 12 }}>Ultimo uso {seenFmt.format(d.lastSeen)}</div>
                </div>
                {!d.current && <TextButton text="Scollega" color="var(--danger)" onClick={() => disconnect(d)} />}
              </div>
            ))}
          </div>
        )}
        <Sub title="Profili" />
        <ProfilesSettings />
        <Sub title="Il tuo accesso al server" />
        <Row>
          <ActionButton text="Cambia password" icon="lock_reset" onClick={() => setPasswordOpen(true)} />
          <ActionButton text="Esci dal server" icon="logout" onClick={logout} />
          <ActionButton text="Elimina account" icon="delete" onClick={() => setDeleteOpen(true)} />
        </Row>

        <Toggle title="Solo con la VPN" subtitle="Senza la VPN del server di casa l'app non carica niente dalla lista e si aprono solo le Impostazioni."
          checked={app.settings.requireVpn} onChange={setRequireVpn} />

        <Group title="TV in diretta" />
        <Toggle title="Riparti dall'ultimo canale" subtitle="All'apertura riprende il canale che stavi guardando."
          checked={app.settings.autoPlayLast} onChange={(v) => updateSettings({ autoPlayLast: v })} />
        <Toggle title="Elenco unico dei canali" subtitle="Come il digitale terrestre: niente categorie, ogni canale una volta sola."
          checked={app.settings.singleChannelList} onChange={setSingleChannelList} />
        <Toggle title="Un canale per tutte le qualità" subtitle={'"Rai 1 FHD" e "Rai 1 HD" diventano "Rai 1"; la qualità si sceglie nel player da Audio e sottotitoli.'}
          checked={app.settings.groupQualities} onChange={setGroupQualities} />

        <Group title="Riproduzione" />
        <Toggle title="Qualità automatica" subtitle="Misura la connessione del server di casa e di questo dispositivo e sceglie la qualità che regge: canali, film ed episodi."
          checked={app.settings.speedTest} onChange={(v) => updateSettings({ speedTest: v })} />

        <Group title="Film e serie" />
        <Sub title="Copertine e tendenze (TMDB)" />
        <TmdbKey />

        <Group title="Contenuti" />
        <Toggle title="Nascondi XXX" subtitle="Toglie canali, film e serie delle categorie con XXX nel nome, anche da Tutti e dalla ricerca."
          checked={app.hideAdult} onChange={setHideAdult} />

        <Group title="Aspetto" />
        <Text>Stile grafico di questo dispositivo.</Text>
        <Row>
          {skins.map(([s, label]) => <Pill key={s} text={label} selected={skin === s} onClick={() => setSkin(s)} />)}
        </Row>
        <Text>{skinNotes[skin]}</Text>
        {skin === 'dueffe' && <Row>
          {themes.map(([t, label]) => <Pill key={t} text={label} selected={theme === t} onClick={() => setTheme(t)} />)}
        </Row>}

        <Group title="App" />
        <Info label="Versione" value={app.serverVersion} />
        {update && <div style={{ color: 'var(--text2)', fontSize: 13, padding: '6px 0' }}>{update}</div>}
        <Row>
          <ActionButton text="Cerca aggiornamenti" icon="system_update" onClick={checkUpdates} />
          <ActionButton text="Aggiorna liste e guida" icon="refresh" onClick={() => { refreshAll(); toast('Aggiorno liste e guida…') }} />
          <ActionButton text="Svuota cache" icon="delete" onClick={() => { clearCache(); toast('Cache svuotata') }} />
        </Row>
        <div style={{ height: 8 }} />
        <div style={{ color: 'var(--text3)', fontSize: 12 }}>
          IPTVISION è solo un lettore e non contiene canali. Va usato con un servizio IPTV a cui si ha diritto di accedere.
        </div>
        <div style={{ height: 24 }} />
      </div>
      <PasswordDialog open={passwordOpen} onClose={() => setPasswordOpen(false)} />
      <DeleteDialog open={deleteOpen} onClose={() => setDeleteOpen(false)} />
    </div>
  )
}

const skins: [Skin, string][] = [['classic', 'Moderno'], ['skeuo', 'Skeuomorfico'], ['metro', 'Modern UI'], ['dueffe', 'Dueffe'], ['nothing', 'Nothing']]
const themes: [Theme, string][] = [['auto', 'Automatico'], ['light', 'Chiaro'], ['dark', 'Scuro']]
const skinNotes: Record<Skin, string> = {
  classic: 'Lo stile di sempre: scuro, arrotondato, menu in basso o di lato.',
  skeuo: 'Pelle, lino, metallo spazzolato e pulsanti lucidi.',
  metro: 'Lo stile di Windows Phone: nero, piatto, angoli vivi, titoli grandi e sezioni da scorrere in alto.',
  dueffe: 'Superfici calde, avorio e oro, angoli morbidi e pulsanti che rimbalzano, chiaro o scuro.',
  nothing: 'Nero OLED, bianco e un solo rosso, caratteri a matrice di punti e monospazio, linee sottili al posto delle ombre.',
}

/** The TMDB key of this device: with it films and series become one screen with artwork, trends and genres. */
function TmdbKey() {
  const [value, setValue] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const save = async () => {
    if (value.trim() === '') return
    setBusy(true)
    setError(null)
    try {
      await checkKey(value)
      setTmdb(value)
      setValue('')
      toast('Chiave TMDB salvata: trovi tutto in "Film e serie"')
    } catch (e) { setError((e as Error).message) } finally { setBusy(false) }
  }
  return (
    <>
      <Text>
        Con una chiave di themoviedb.org ("Chiave API" o "Token di accesso in lettura", nel tuo profilo TMDB alla voce API)
        film e serie diventano una sola schermata, con copertine, tendenze e generi. Vale per tutto l'account, anche per le app collegate.
      </Text>
      {hasTmdb() ? (
        <>
          <Info label="Chiave" value="Inserita" />
          <Row><ActionButton text="Rimuovi chiave" icon="delete" onClick={() => setTmdb('')} /></Row>
        </>
      ) : (
        <>
          <TextField value={value} onChange={setValue} label="Chiave API o token TMDB" type="password" autoComplete="off" onDone={save} style={{ maxWidth: 520, marginTop: 6 }} />
          {error && <div style={{ color: 'var(--danger)', fontSize: 14, paddingTop: 6 }}>{error}</div>}
          <Row><ActionButton text={busy ? 'Controllo…' : 'Salva chiave'} icon="check" primary disabled={busy} onClick={save} /></Row>
        </>
      )}
    </>
  )
}

/** The sections of the page, in order: the buttons at the top jump to each. */
const groups = ['Account IPTV', 'Server di casa', 'TV in diretta', 'Riproduzione', 'Film e serie', 'Contenuti', 'Aspetto', 'App']
const groupId = (title: string) => `set-${groups.indexOf(title)}`

/** Start of a section: a line above and a bigger title, so sections stand apart at a glance. */
function Group({ title }: { title: string }) {
  return (
    <div id={groupId(title)} style={{ marginTop: 26, paddingTop: 16, paddingBottom: 8, borderTop: '1px solid var(--stroke-strong, rgba(255,255,255,0.12))', scrollMarginTop: 8 }}>
      <div style={{ color: 'var(--text)', fontSize: 19, fontWeight: 600 }}>{title}</div>
    </div>
  )
}

/** Small heading inside a section (Liste IPTV, Profili, TMDB). */
function Sub({ title }: { title: string }) {
  return <div style={{ paddingTop: 12, paddingBottom: 6, color: 'var(--text3)', fontSize: 12, fontWeight: 700, letterSpacing: 1 }}>{title.toUpperCase()}</div>
}

function Row({ children }: { children: ReactNode }) {
  return <div style={{ display: 'flex', flexWrap: 'wrap', gap: 10, padding: '6px 0' }}>{children}</div>
}

function Text({ children }: { children: ReactNode }) {
  return <div style={{ color: 'var(--text2)', fontSize: 13, lineHeight: '20px', padding: '4px 0', userSelect: 'text' }}>{children}</div>
}

function Info({ label, value }: { label: string; value: string }) {
  return (
    <div style={{ display: 'flex', padding: '6px 0', minWidth: 0 }}>
      <div style={{ color: 'var(--text2)', minWidth: 160, flexShrink: 0 }}>{label}</div>
      <div className="ellipsis" style={{ color: 'var(--text)' }}>{value}</div>
    </div>
  )
}

function Toggle({ title, subtitle, checked, onChange }: { title: string; subtitle?: string; checked: boolean; onChange: (v: boolean) => void }) {
  return (
    <Clickable onClick={() => onChange(!checked)} style={{ display: 'flex', alignItems: 'center', padding: '10px 14px', margin: '3px 0' }}>
      <div style={{ flex: 1, minWidth: 0 }}>
        <div style={{ color: 'var(--text)', fontSize: 15 }}>{title}</div>
        {subtitle && <div style={{ color: 'var(--text3)', fontSize: 12 }}>{subtitle}</div>}
      </div>
      <div style={{ width: 10 }} />
      <Switch checked={checked} />
    </Clickable>
  )
}

function FormDialog({ open, onClose, title, children }: { open: boolean; onClose: () => void; title: string; children: ReactNode }) {
  return (
    <Dialog open={open} onDismiss={onClose} width={420}>
      <div style={{ borderRadius: 18, background: 'var(--panel)', padding: 20, display: 'flex', flexDirection: 'column', gap: 14 }}>
        <div style={{ color: 'var(--text)', fontSize: 20, fontWeight: 700 }}>{title}</div>
        {children}
      </div>
    </Dialog>
  )
}

function PasswordDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const [current, setCurrent] = useState('')
  const [password, setPassword] = useState('')
  const [repeat, setRepeat] = useState('')
  const [error, setError] = useState<string | null>(null)
  const save = async () => {
    if (password !== repeat) { setError('Le due password non coincidono.'); return }
    try {
      await api('/api/account/password', { method: 'POST', json: { current, password } })
      toast('Password cambiata')
      setCurrent(''); setPassword(''); setRepeat(''); setError(null)
      onClose()
    } catch (e) { setError((e as Error).message) }
  }
  return (
    <FormDialog open={open} onClose={onClose} title="Cambia password">
      <TextField value={current} onChange={setCurrent} label="Password attuale" type="password" autoComplete="current-password" />
      <TextField value={password} onChange={setPassword} label="Nuova password" type="password" autoComplete="new-password" />
      <TextField value={repeat} onChange={setRepeat} label="Ripeti la nuova password" type="password" autoComplete="new-password" onDone={save} />
      {error && <div style={{ color: 'var(--danger)', fontSize: 14 }}>{error}</div>}
      <ActionButton text="Salva" primary onClick={save} style={{ width: '100%' }} />
    </FormDialog>
  )
}

function DeleteDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const remove = async () => {
    try {
      await api('/api/account/delete', { method: 'POST', json: { password } })
      location.reload()
    } catch (e) { setError((e as Error).message) }
  }
  return (
    <FormDialog open={open} onClose={onClose} title="Elimina account">
      <div style={{ color: 'var(--text2)', fontSize: 14, lineHeight: '20px' }}>
        Vanno via account, preferiti, Continua a guardare e account IPTV salvato. Le app collegate a questo account si scollegano.
      </div>
      <TextField value={password} onChange={setPassword} label="Password" type="password" autoComplete="current-password" onDone={remove} />
      {error && <div style={{ color: 'var(--danger)', fontSize: 14 }}>{error}</div>}
      <Clickable onClick={remove} radius={10} background="var(--danger)" style={{ padding: '12px 18px', textAlign: 'center' }}>
        <span style={{ color: '#fff', fontWeight: 600, fontSize: 15 }}>Elimina per sempre</span>
      </Clickable>
    </FormDialog>
  )
}
