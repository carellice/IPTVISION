import { type ReactNode, useEffect, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { ActionButton, Dialog, Icon, TextButton, TextField, toast } from '../components/ui.tsx'
import { api } from '../lib/api.ts'
import { type Profile, app, chooseProfile, loadProfiles, setAvatar, switchProfile, useApp } from '../lib/app.ts'

// Profiles of the home server account: "Chi vuole guardare D Vision?" at start and the list in Impostazioni.

/** "Gestisci i profili": the picker opens with the pencils on. */
let managing = false
export function manageProfiles() { managing = true; chooseProfile(true) }

/** Full screen picker: a tile per profile, the PIN asked for the locked ones. */
export function ProfilePicker() {
  useApp()
  return app.choosingProfile ? <Picker /> : null
}

function Picker() {
  const [manage, setManage] = useState(managing)
  const [locked, setLocked] = useState<Profile | null>(null)
  const [adding, setAdding] = useState(false)
  const [editing, setEditing] = useState<Profile | null>(null)
  useEffect(() => { managing = false }, [])
  // Only the profile in use can be edited: the one touched comes in use, then its card opens.
  const enter = async (p: Profile, pin?: string) => {
    if (!(p.id === app.profile && manage)) await switchProfile(p.id, pin, manage)
    if (manage) { setLocked(null); setEditing(p) }
  }
  const pick = (p: Profile) => {
    if (p.hasPin && !(manage && p.id === app.profile)) setLocked(p)
    else enter(p).catch((e: Error) => toast(e.message))
  }
  return (
    <div className="nx nx-gate safe">
      <div className="nx-logo">D Vision</div>
      {locked ? <PinScreen profile={locked} onClose={() => setLocked(null)} onPin={(pin) => enter(locked, pin)} /> : (
        <div className="mid" key="list">
          <h1>{manage ? 'Gestisci i profili' : 'Chi vuole guardare D Vision?'}</h1>
          <div className="list">
            {app.profiles.map((p) => (
              <button type="button" key={p.id} className="nx-who" onClick={() => pick(p)} aria-label={manage ? `Modifica ${p.name}` : p.name}>
                <Avatar profile={p} size={128}>{manage && <div style={{ position: 'absolute', inset: 0, background: 'rgba(0,0,0,.55)', color: 'var(--text)', display: 'flex', alignItems: 'center', justifyContent: 'center' }}><Icon name="edit" size={38} /></div>}</Avatar>
                <span><span className="ellipsis">{p.name}</span>{p.hasPin && <Icon name="lock_reset" size={16} />}</span>
              </button>
            ))}
            <button type="button" className="nx-who" onClick={() => setAdding(true)}><div className="plus"><Icon name="add" size={48} /></div><span>Aggiungi profilo</span></button>
          </div>
          <button type="button" className="nx-manage" onClick={() => setManage(!manage)}>{!manage && <Icon name="edit" size={18} />}{manage ? 'Fine' : 'Gestisci i profili'}</button>
          {app.choosingProfile === 'switch' && <TextButton text="Annulla" color="var(--text2)" onClick={() => chooseProfile(false)} />}
        </div>
      )}
      <EditDialog open={adding} profile={null} onClose={() => setAdding(false)} />
      <EditDialog open={editing != null} profile={editing} onClose={() => setEditing(null)} />
    </div>
  )
}

/** The PIN over the whole screen: one box per digit, it confirms by itself at the last one. */
function PinScreen({ profile, onClose, onPin }: { profile: Profile; onClose: () => void; onPin: (pin: string) => Promise<void> }) {
  const len = profile.pinLength || 4
  const [pin, setPin] = useState('')
  const [error, setError] = useState<string | null>(null)
  const input = useRef<HTMLInputElement>(null)
  const busy = useRef(false)
  const change = async (v: string) => {
    const digits = v.replace(/\D/g, '').slice(0, len)
    if (busy.current) return
    setPin(digits)
    if (digits.length < len) return
    busy.current = true
    try { await onPin(digits) } catch (e) { setPin(''); setError((e as Error).message) } finally { busy.current = false }
  }
  return (
    <div className="mid" key="pin" onClick={() => input.current?.focus()}>
      <div style={{ color: 'var(--soft)', fontSize: 16 }}>Il blocco profilo è attivo.</div>
      <h1>Inserisci il PIN di {profile.name}.</h1>
      <div style={{ position: 'relative' }}>
        <input ref={input} autoFocus aria-label="PIN" type="password" inputMode="numeric" autoComplete="off" value={pin} onChange={(e) => change(e.target.value)} onKeyDown={(e) => { if (e.key === 'Escape') onClose() }}
          style={{ position: 'absolute', inset: 0, width: '100%', height: '100%', opacity: 0, fontSize: 16 }} />
        <div className="nx-pin" aria-hidden>{Array.from({ length: len }, (_, i) => <i key={i} className={i === pin.length ? 'at' : ''}>{i < pin.length ? '•' : ''}</i>)}</div>
      </div>
      <div role="alert" style={{ color: 'var(--danger)', minHeight: 22 }}>{error}</div>
      <TextButton text="Indietro" color="var(--text2)" onClick={onClose} />
    </div>
  )
}

/** One color of the palette for each profile. */
const avatarColors = ['linear-gradient(135deg,#ffd84d,#ffb800)', 'linear-gradient(135deg,#ff9b85,#ff7a5c)', 'linear-gradient(135deg,#fffaf0,#d8c9a4)', 'linear-gradient(135deg,#b8aa8d,#7e7461)', 'linear-gradient(135deg,#ffb800,#c97a1a)']

export function Avatar({ profile, size = 88, children }: { profile?: Profile; size?: number; children?: ReactNode }) {
  const i = Math.max(0, app.profiles.findIndex((p) => p.id === profile?.id))
  return <div className="nx-avatar" style={{ width: size, height: size, borderRadius: size > 60 ? 12 : 4, background: avatarColors[i % avatarColors.length], fontSize: size * 0.5 }}>{(profile?.name || app.username || 'D').slice(0, 1).toUpperCase()}{profile?.avatar && <img key={profile.avatar} src={avatarUrl(profile.avatar)} alt="" onError={(e) => { e.currentTarget.hidden = true }} />}{children}</div>
}

const avatarUrl = (id: string) => `/avatars/${id}.jpg`

type AvatarGroup = { name: string; avatars: { id: string; name: string }[] }

/** "Scegli l'immagine del profilo": a row per film, series or franchise, the character's name under each picture. */
function AvatarPicker({ profile, onClose }: { profile: Profile; onClose: () => void }) {
  const [groups, setGroups] = useState<AvatarGroup[] | null>(null)
  const [busy, setBusy] = useState(false)
  const root = useRef<HTMLDivElement>(null)
  useEffect(() => {
    root.current?.focus()
    fetch('/avatars/index.json').then((r) => r.json()).then(setGroups).catch(() => { toast('Immagini non disponibili: controlla il collegamento al server.'); onClose() })
  }, [])
  const choose = async (id: string) => {
    if (busy) return
    setBusy(true)
    try { await setAvatar(profile.id, id); onClose() } catch (e) { toast((e as Error).message) } finally { setBusy(false) }
  }
  return createPortal(
    <div className="nx nx-gate nx-faces safe" ref={root} tabIndex={-1} role="dialog" aria-modal="true" aria-label="Scegli l'immagine del profilo" onKeyDown={(e) => { if (e.key === 'Escape') { e.stopPropagation(); onClose() } }}>
      <header>
        <button type="button" onClick={onClose} aria-label="Indietro"><Icon name="arrow_back" size={30} /></button>
        <div><h1>Scegli l'immagine</h1><span className="ellipsis">{profile.name}</span></div>
        <Avatar profile={profile} size={56} />
      </header>
      {profile.avatar && <button type="button" className="nx-manage" onClick={() => choose('')}>Torna alla lettera</button>}
      {groups?.map((g) => (
        <section key={g.name}>
          <h2>{g.name}</h2>
          <div className="faces">
            {g.avatars.map((a) => (
              <button type="button" key={a.id} className={a.id === profile.avatar ? 'on' : ''} aria-pressed={a.id === profile.avatar} disabled={busy} onClick={() => choose(a.id)}>
                <img src={avatarUrl(a.id)} alt="" loading="lazy" /><span>{a.name}</span>
              </button>
            ))}
          </div>
        </section>
      ))}
    </div>, document.body)
}

/** Asks the PIN and confirms it by itself at the last digit (Invio for PINs whose length the server doesn't know yet);
 *  [onPin] throws on a wrong one and the message is shown. */
function PinDialog({ profile, onClose, onPin, title }: { profile: Profile | null; onClose: () => void; onPin: (pin: string) => Promise<void>; title?: string }) {
  const [pin, setPin] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const close = () => { setPin(''); setError(null); onClose() }
  const done = async (value = pin) => {
    if (busy || value === '') return
    setBusy(true)
    try { await onPin(value); setPin(''); setError(null) } catch (e) { setPin(''); setError((e as Error).message) } finally { setBusy(false) }
  }
  const change = (v: string) => {
    // PINs are 4 digits; older longer ones keep their known length.
    const len = profile?.pinLength || 4
    const digits = v.replace(/\D/g, '').slice(0, len)
    setPin(digits)
    if (digits.length === len) done(digits)
  }
  return (
    <FormDialog open={profile != null} onClose={close} title={title ?? `PIN di ${profile?.name ?? ''}`}>
      <TextField value={pin} onChange={change} label="PIN" type="password" inputMode="numeric" autoComplete="off" onDone={() => done()} autoFocus />
      {error && <div style={{ color: 'var(--danger)', fontSize: 14 }}>{error}</div>}
    </FormDialog>
  )
}

export function FormDialog({ open, onClose, title, children }: { open: boolean; onClose: () => void; title: string; children: React.ReactNode }) {
  return (
    <Dialog open={open} onDismiss={onClose} width={420}>
      <div style={{ borderRadius: 12, background: 'var(--panel)', padding: 20, display: 'flex', flexDirection: 'column', gap: 14 }}>
        <div style={{ color: 'var(--text)', fontSize: 20, fontWeight: 700 }}>{title}</div>
        {children}
      </div>
    </Dialog>
  )
}

/** Impostazioni → Profili: who is watching, add, edit the profile in use, remove the others. */
export function ProfilesSettings() {
  useApp()
  const [adding, setAdding] = useState(false)
  const [editing, setEditing] = useState<Profile | null>(null)
  const [removing, setRemoving] = useState<Profile | null>(null)
  const [face, setFace] = useState<Profile | null>(null)

  const remove = async (p: Profile, pin = '') => {
    await api(`/api/profiles/${p.id}/delete`, { method: 'POST', json: { pin } })
    await loadProfiles()
    setRemoving(null)
    toast(`Profilo ${p.name} eliminato`)
  }
  const askRemove = (p: Profile) => {
    if (p.hasPin) { setRemoving(p); return }
    if (confirm(`Eliminare il profilo "${p.name}" con i suoi preferiti, Continua a guardare e La mia lista?`)) remove(p).catch((e) => toast((e as Error).message))
  }

  return (
    <>
      <div style={{ color: 'var(--text2)', fontSize: 13, lineHeight: '20px', padding: '4px 0' }}>
        Ogni profilo ha i suoi preferiti, Continua a guardare, La mia lista e "Nascondi XXX". Con più profili, all'apertura compare la scelta del profilo.
      </div>
      <div style={{ display: 'flex', flexDirection: 'column', gap: 6, margin: '4px 0' }}>
        {app.profiles.map((p) => {
          const current = p.id === app.profile
          return (
            <div key={p.id} style={{ display: 'flex', alignItems: 'center', gap: 12, background: 'var(--surface)', borderRadius: 12, padding: '10px 14px' }}>
              <button type="button" onClick={() => p.hasPin && !current ? toast(`Per cambiare l'immagine di ${p.name} entra prima nel suo profilo.`) : setFace(p)} aria-label={`Cambia immagine di ${p.name}`}><Avatar profile={p} size={44} /></button>
              <div style={{ flex: 1, minWidth: 0 }}>
                <div className="ellipsis" style={{ color: 'var(--text)', fontSize: 15 }}>{p.name}{current ? ' · in uso' : ''}</div>
                <div style={{ color: 'var(--text3)', fontSize: 12 }}>{p.hasPin ? 'Con PIN' : 'Senza PIN'}{p.id === 0 ? ' · principale' : ''}</div>
              </div>
              {current
                ? <TextButton text="Modifica" color="var(--accent2)" onClick={() => setEditing(p)} />
                : p.id !== 0 && <TextButton text="Elimina" color="var(--danger)" onClick={() => askRemove(p)} />}
            </div>
          )
        })}
      </div>
      <div style={{ display: 'flex', flexWrap: 'wrap', gap: 10, padding: '6px 0' }}>
        {app.profiles.length > 1 && <ActionButton text="Cambia profilo" icon="person" onClick={() => chooseProfile(true)} />}
        <ActionButton text="Aggiungi profilo" icon="add" onClick={() => setAdding(true)} />
      </div>
      <EditDialog open={adding} profile={null} onClose={() => setAdding(false)} />
      <EditDialog open={editing != null} profile={editing} onClose={() => setEditing(null)} />
      {face && <AvatarPicker profile={face} onClose={() => setFace(null)} />}
      <PinDialog profile={removing} title={`Elimina ${removing?.name ?? ''}`} onClose={() => setRemoving(null)} onPin={(pin) => remove(removing!, pin)} />
    </>
  )
}

/** New profile ([profile] null) or name and PIN of the one in use. */
function EditDialog({ open, profile, onClose }: { open: boolean; profile: Profile | null; onClose: () => void }) {
  const [name, setName] = useState('')
  const [pin, setPin] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [shown, setShown] = useState(false)
  const [picking, setPicking] = useState(false)
  // The picture is saved at once: [profile] is from when the card was opened.
  const live = app.profiles.find((p) => p.id === profile?.id)
  if (open && !shown) { setShown(true); setName(profile?.name ?? ''); setPin(''); setError(null) }
  if (!open && shown) setShown(false)

  const send = async (pinValue: string | undefined) => {
    try {
      if (profile) await api(`/api/profiles/${profile.id}`, { method: 'POST', json: { name, ...(pinValue !== undefined ? { pin: pinValue } : {}) } })
      else await api('/api/profiles', { method: 'POST', json: { name, pin } })
      await loadProfiles()
      onClose()
    } catch (e) { setError((e as Error).message) }
  }
  return (
    <FormDialog open={open} onClose={onClose} title={profile ? 'Modifica profilo' : 'Nuovo profilo'}>
      {live && <button type="button" className="nx-face" onClick={() => setPicking(true)} aria-label="Cambia immagine"><Avatar profile={live} size={96} /><i><Icon name="edit" size={18} /></i></button>}
      {live && picking && <AvatarPicker profile={live} onClose={() => setPicking(false)} />}
      <TextField value={name} onChange={setName} label="Nome" autoComplete="off" autoFocus={!profile} />
      <TextField value={pin} onChange={(v) => setPin(v.replace(/\D/g, '').slice(0, 4))} label={profile?.hasPin ? 'Nuovo PIN (vuoto: resta quello di prima)' : 'PIN (facoltativo, 4 cifre)'}
        type="password" autoComplete="new-password" onDone={() => send(pin || undefined)} />
      {error && <div style={{ color: 'var(--danger)', fontSize: 14 }}>{error}</div>}
      <ActionButton text="Salva" primary onClick={() => send(pin || undefined)} style={{ width: '100%' }} />
      {profile?.hasPin && <TextButton text="Togli il PIN" color="var(--danger)" onClick={() => send('')} />}
    </FormDialog>
  )
}
