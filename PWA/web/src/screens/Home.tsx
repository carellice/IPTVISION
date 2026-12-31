import { useEffect, useRef, useState } from 'react'
import { PreviewHost, useOutside } from '../components/cards.tsx'
import { Icon, type IconName, toast, useWide } from '../components/ui.tsx'
import { app, back, chooseProfile, sectionList, setQuery, setSection, switchProfile, useApp } from '../lib/app.ts'
import { type Section, sectionTitle } from '../lib/library.ts'
import { LiveSection } from './Browse.tsx'
import { CategoriesSection, DiscoverSection, KindChips, KindSection, MyListSection, NewSection, SeenSection } from './Discover.tsx'
import { JellyfinSection } from './Jellyfin.tsx'
import { Avatar, manageProfiles } from './Profiles.tsx'
import { SearchSection } from './Search.tsx'
import { SettingsSection, logout } from './Settings.tsx'

// The frame of the app: header over the page (transparent on the top of it, then black), or the bar at the bottom on the phone.

/** The section already open goes back to its top, or out of the category open in it. */
const pick = (s: Section) => {
  if (s !== app.section) { setSection(s); return }
  if (app.open[s]) { back(); return }
  document.querySelector<HTMLElement>('[data-page]')?.scrollTo({ top: 0, behavior: 'smooth' })
}

export function Home() {
  useApp()
  const wide = useWide()
  const [solid, setSolid] = useState(false)
  useEffect(() => { setSolid((document.querySelector('[data-page]')?.scrollTop ?? 0) > 0) }, [app.section, app.open[app.section]])
  return (
    <div className="nx nx-shell" onScrollCapture={(e) => { const t = e.target as HTMLElement; if (t.hasAttribute('data-page')) setSolid(t.scrollTop > 0) }}>
      {wide ? <Header solid={solid} /> : <PhoneHeader solid={solid} />}
      <Content />
      {!wide && <BottomBar />}
      {wide && <PreviewHost />}
      {app.status && <div role="status" style={{ position: 'absolute', left: 'var(--pad)', bottom: wide ? 16 : 74, zIndex: 25, padding: '8px 14px', borderRadius: 8, background: 'var(--surfaceHover)', color: 'var(--soft)', fontSize: 13 }}>{app.status}</div>}
    </div>
  )
}

function Content() {
  switch (app.section) {
    case 'Live': return <LiveSection />
    case 'Movies': return <KindSection kind="movie" />
    case 'Series': return <KindSection kind="tv" />
    case 'Categories': return <CategoriesSection />
    case 'New': return <NewSection />
    case 'Seen': return <SeenSection />
    case 'MyList': return <MyListSection />
    case 'Jellyfin': return <JellyfinSection />
    case 'Search': return <SearchSection />
    case 'Settings': return <SettingsSection />
    default: return <DiscoverSection />
  }
}

const Logo = () => <button type="button" className="nx-logo" onClick={() => pick('Discover')} aria-label="D Vision, home">D Vision</button>

function Header({ solid }: { solid: boolean }) {
  return (
    <header className={'nx-head' + (solid ? ' solid' : '')}>
      <Logo />
      <nav className="nx-tabs">
        {sectionList().map((s) => <button type="button" key={s} className={'nx-tab' + (app.section === s ? ' on' : '')} aria-current={app.section === s ? 'page' : undefined} onClick={() => pick(s)}>{sectionTitle[s]}</button>)}
      </nav>
      <div className="nx-tools"><SearchBox /><Account /></div>
    </header>
  )
}

/** The lens that opens into the search field. */
function SearchBox() {
  const open = app.section === 'Search'
  const input = useRef<HTMLInputElement>(null)
  useEffect(() => { if (open) input.current?.focus() }, [open])
  return (
    <div className={'nx-search' + (open ? ' open' : '')}>
      <button type="button" aria-label="Cerca" title="Cerca" style={{ display: 'flex' }} onClick={() => (open ? input.current?.focus() : setSection('Search'))}><Icon name="search" /></button>
      <input ref={input} type="search" value={app.searchQuery} tabIndex={open ? 0 : -1} placeholder="Titoli, canali, generi" aria-label="Cerca titoli, canali e generi" onChange={(e) => setQuery(e.target.value)}
        onKeyDown={(e) => { if (e.key === 'Escape') { setQuery(''); back() } }} />
      <button type="button" aria-label="Chiudi la ricerca" tabIndex={open ? 0 : -1} style={{ display: 'flex' }} onClick={() => { if (app.searchQuery) { setQuery(''); input.current?.focus() } else back() }}><Icon name="close" size={22} /></button>
    </div>
  )
}

function Account() {
  const [open, setOpen] = useState(false)
  const ref = useRef<HTMLDivElement>(null)
  useOutside(ref, open, () => setOpen(false))
  const me = app.profiles.find((p) => p.id === app.profile)
  const item = (icon: IconName, text: string, run: () => void) => <button type="button" onClick={() => { setOpen(false); run() }}><Icon name={icon} color="var(--soft)" />{text}</button>
  return (
    <div ref={ref} className={'nx-account' + (open ? ' open' : '')}
      onPointerEnter={(e) => { if (e.pointerType === 'mouse') setOpen(true) }} onPointerLeave={(e) => { if (e.pointerType === 'mouse') setOpen(false) }}>
      <button type="button" aria-label="Account" aria-expanded={open} onClick={(e) => { if ((e.nativeEvent as PointerEvent).pointerType !== 'mouse') setOpen(!open) }}>
        <Avatar profile={me} size={32} /><Icon name="arrow_drop_down" size={20} />
      </button>
      {open && (
        <div className="nx-drop">
          {app.profiles.filter((p) => p.id !== app.profile).map((p) => (
            <button type="button" key={p.id} onClick={() => { setOpen(false); if (p.hasPin) chooseProfile(true); else switchProfile(p.id).catch((e: Error) => toast(e.message)) }}><Avatar profile={p} size={32} /><span className="ellipsis">{p.name}</span></button>
          ))}
          {item('edit', 'Gestisci i profili', manageProfiles)}
          {item('settings', 'Impostazioni', () => setSection('Settings'))}
          <hr />
          {item('logout', 'Esci da D Vision', logout)}
        </div>
      )}
    </div>
  )
}

function PhoneHeader({ solid }: { solid: boolean }) {
  const { section } = app
  const me = app.profiles.find((p) => p.id === app.profile)
  const kind = section === 'Movies' || section === 'Series' || section === 'Jellyfin'
  return (
    <header className={'nx-head' + (solid ? ' solid' : '')}>
      <div style={{ display: 'flex', alignItems: 'center', gap: 18 }}>
        {section === 'Seen' && <button type="button" aria-label="Indietro" style={{ display: 'flex' }} onClick={() => setSection('MyList')}><Icon name="arrow_back" size={27} /></button>}
        <div className="ellipsis" style={{ flex: 1, fontSize: 22, lineHeight: '30px', fontWeight: 700 }}>
          {section === 'Discover' || kind ? (me && app.profiles.length > 1 ? `Per ${me.name}` : 'D Vision') : sectionTitle[section]}
        </div>
        <button type="button" aria-label="Cerca" style={{ display: 'flex' }} onClick={() => setSection('Search')}><Icon name="search" size={27} /></button>
        <Account />
      </div>
      {section !== 'Seen' && <div className="nx-chips">
        {kind && <button type="button" className="nx-chip" aria-label="Torna alla home" style={{ padding: '0 7px' }} onClick={() => setSection('Discover')}><Icon name="close" size={18} /></button>}
        {section === 'Categories' ? <KindChips /> : (['Series', 'Movies', 'Live', ...(app.jellyfin ? ['Jellyfin'] : [])] as Section[]).filter((s) => !kind || s === section).map((s) => (
          <button type="button" key={s} className={'nx-chip' + (section === s ? ' on' : '')} onClick={() => pick(s)}>{sectionTitle[s]}</button>
        ))}
      </div>}
    </header>
  )
}

function BottomBar() {
  const tabs: [Section, IconName, string][] = [['Discover', 'home', 'Home'], ['Live', 'tv', 'Canali live'], ['Categories', 'category', 'Categorie'], ['New', 'local_fire_department', 'Novità'], ['MyList', 'video_library', 'Il mio D Vision']]
  const at: Section = app.section === 'Movies' || app.section === 'Series' || app.section === 'Jellyfin' ? 'Discover' : app.section === 'Seen' ? 'MyList' : app.section
  return (
    <nav className="nx-bar">
      {tabs.map(([s, icon, text]) => <button type="button" key={s} className={at === s ? 'on' : ''} aria-current={at === s ? 'page' : undefined} onClick={() => pick(s)}><Icon name={icon} />{text}</button>)}
    </nav>
  )
}
