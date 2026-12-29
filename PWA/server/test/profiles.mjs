// Profiles end to end: starts the server on a temporary data folder and checks that every profile
// has its own data, PINs are enforced and the main profile keeps the data from before.
// Run: npm test (in PWA/server).
import { spawn } from 'node:child_process'
import { mkdtempSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'

const dir = mkdtempSync(join(tmpdir(), 'iptvision-test-'))
const port = 18000 + Math.floor(Math.random() * 1000)
const server = spawn(process.execPath, ['--disable-warning=ExperimentalWarning', join(import.meta.dirname, '..', 'src', 'main.ts')],
  { env: { ...process.env, DATA_DIR: dir, PORT: String(port), PUBLIC_DIR: join(import.meta.dirname, '..', '..', 'web', 'public') }, stdio: 'ignore' })
const B = `http://localhost:${port}`
for (let i = 0; i < 50; i++) { try { await fetch(B + '/api/session'); break } catch { await new Promise((r) => setTimeout(r, 100)) } }

let failed = false
const assert = (c, m) => { console.log(c ? 'ok  ' : 'FAIL', m); if (!c) failed = true }
const call = async (path, method = 'GET', body, tok) => {
  const r = await fetch(B + path, { method, headers: { 'Content-Type': 'application/json', ...(tok ? { Authorization: 'Bearer ' + tok } : {}) }, body: body ? JSON.stringify(body) : undefined })
  return [r.status, await r.json()]
}
try {
  let [s,u]=await call('/api/device/login','POST',{username:'mario',password:'secret12',register:true,device:'test'})
  const t=u.token
  // A TV set up from the phone: a session of its own, that stays when the phone's one ends.
  let [ps,tv]=await call('/api/device/pair','POST',{device:'TV'},t); assert(ps===200&&tv.username==='mario'&&tv.token!==t&&tv.hasXtream===false,'paired device gets its own token')
  ;[ps]=await call('/api/device/pair','POST',{device:'TV'}); assert(ps===401,'no pairing without a session')
  let [,phone]=await call('/api/device/pair','POST',{device:'Phone'},t); await call('/api/logout','POST',{},phone.token)
  ;[ps]=await call('/api/device/pair','POST',{},phone.token); assert(ps===401,'no pairing from a device logged out')
  ;[ps]=await call('/api/state','GET',null,tv.token); assert(ps===200,'the paired device stays connected')
  let [,p]=await call('/api/profiles','GET',null,t); assert(p.profiles.length===1&&p.current===0,'main profile only')
  await call('/api/ops','POST',{ops:[{op:'hideAdult',on:false},{op:'favorite',streamId:5,on:true},{op:'myList',key:'m:1',on:true}]},t)
  ;[s,p]=await call('/api/profiles','POST',{name:'Bimbi',pin:'1234'},t); assert(s===200&&p.profiles.length===2&&p.profiles[1].hasPin&&p.profiles[1].pinLength===4,'add with pin')
  ;[s]=await call('/api/profiles','POST',{name:'x',pin:'12'},t); assert(s===400,'bad pin rejected')
  ;[s]=await call('/api/profiles','POST',{name:'x',pin:'12345'},t); assert(s===400,'pin over 4 digits rejected')
  ;[s]=await call('/api/profiles/1/use','POST',{pin:'0000'},t); assert(s===403,'wrong pin')
  ;[s,p]=await call('/api/profiles/1/use','POST',{pin:'1234'},t); assert(s===200&&p.current===1&&p.state.favorites.length===0,'switch: empty state')
  await call('/api/ops','POST',{ops:[{op:'favorite',streamId:9,on:true},{op:'hideAdult',on:true}]},t)
  let [,st]=await call('/api/state','GET',null,t); assert(st.favorites.join()==='9'&&st.hideAdult===true,'profile 1 own data')
  ;[s]=await call('/api/profiles/0','POST',{name:'y'},t); assert(s===403,'edit only current')
  ;[s,p]=await call('/api/profiles/0/use','POST',{},t); assert(p.state.favorites.join()==='5'&&p.state.hideAdult===false&&'m:1' in p.state.myList,'main data intact')
  ;[s,p]=await call('/api/profiles/0','POST',{name:'Papà',pin:'5678'},t); assert(s===200&&p.profiles[0].name==='Papà'&&p.profiles[0].hasPin&&p.profiles[0].pinLength===4,'edit main')
  // Pictures: every profile without a PIN, or the one in use; they reach the other devices with the state.
  ;[,st]=await call('/api/state','GET',null,t); const rev=st.revision
  ;[s,p]=await call('/api/profiles/0/avatar','POST',{avatar:'d-vision-esclusivi/robot'},t); assert(s===200&&p.profiles[0].avatar==='d-vision-esclusivi/robot','avatar set')
  ;[,st]=await call('/api/state?since='+rev,'GET',null,t); assert(st.profiles?.[0].avatar==='d-vision-esclusivi/robot'&&!('pin' in st.profiles[0]),'avatar travels with the state')
  ;[s]=await call('/api/profiles/0/avatar','POST',{avatar:'../icon-192'},t); assert(s===400,'unknown avatar rejected')
  ;[s]=await call('/api/profiles/1/avatar','POST',{avatar:'d-vision-esclusivi/ninja'},t); assert(s===400,'locked profile keeps its avatar')
  ;[s,p]=await call('/api/profiles/0','POST',{name:'Papà'},t); assert(p.profiles[0].avatar==='d-vision-esclusivi/robot','edit keeps the avatar')
  ;[s,p]=await call('/api/profiles/0/avatar','POST',{avatar:''},t); assert(s===200&&!p.profiles[0].avatar,'avatar removed')
  const index=await (await fetch(B+'/avatars/index.json')).json(); const pic=await fetch(B+'/avatars/'+index[0].avatars[0].id+'.jpg'); assert(pic.headers.get('content-type')==='image/jpeg','avatars served')
  // Playlists: made, renamed, filled and deleted; one with the same name coming from a native app is merged.
  const ops=async (...o)=>(await call('/api/ops','POST',{ops:o},t))[1].playlists
  let pl=await ops({op:'playlist',id:'pa',name:' Marvel '},{op:'playlistItem',id:'pa',key:'m:1',on:true},{op:'playlistItem',id:'pa',key:'s:2',on:true},{op:'playlistItem',id:'pa',key:'e:3',on:true},{op:'playlistItem',id:'pzz',key:'m:1',on:true},{op:'playlist',id:'pb',name:'  '},{op:'playlist',id:'__proto__',name:'x'})
  assert(Object.keys(pl).join()==='pa'&&pl.pa.name==='Marvel'&&Object.keys(pl.pa.items).sort().join()==='m:1,s:2','playlist made, bad ids, names and keys ignored')
  pl=await ops({op:'playlist',id:'pa',name:'Eroi'},{op:'playlistItem',id:'pa',key:'m:1',on:false}); assert(pl.pa.name==='Eroi'&&Object.keys(pl.pa.items).join()==='s:2','playlist renamed, title removed')
  ;[s,p]=await call('/api/import-native','POST',{playlists:{px:{name:'eroi',u:5,items:{'m:7':5}},py:{name:'Horror',u:6,items:{'m:8':6}},pz:null}},t); pl=p.playlists??p.state?.playlists
  assert(s===200&&Object.keys(pl).sort().join()==='pa,py'&&'m:7' in pl.pa.items&&'s:2' in pl.pa.items&&'m:8' in pl.py.items,'native playlists merged by name')
  pl=await ops({op:'playlistDelete',id:'pa'}); assert(Object.keys(pl).join()==='py','playlist deleted')
  pl=await ops({op:'playlistItem',id:'pa',key:'m:1',on:true},{op:'playlist',id:'pa',name:'Eroi'}); assert(Object.keys(pl.pa.items).length===0,'deleted titles do not come back')
  ;[s,p]=await call('/api/profiles','POST',{name:'Vuoto'},t); ;[s,p]=await call('/api/profiles/2/use','POST',{},t); assert(s===200&&Object.keys(p.state.playlists).length===0,'playlists belong to the profile')
  await call('/api/profiles/0/use','POST',{pin:'5678'},t); await call('/api/profiles/2/delete','POST',{},t)
  ;[s]=await call('/api/profiles/1/delete','POST',{pin:'1'},t); assert(s===403,'delete wrong pin')
  ;[s,p]=await call('/api/profiles/1/delete','POST',{pin:'1234'},t); assert(s===200&&p.profiles.length===1,'delete')
  ;[s]=await call('/api/profiles/0/delete','POST',{pin:'5678'},t); assert(s===400,'cannot delete current/main')

} finally {
  server.kill()
  await new Promise((r) => server.once('exit', r))
  // Windows may keep the database files locked for a moment after the server exits.
  rmSync(dir, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 })
}
process.exit(failed ? 1 : 0)
