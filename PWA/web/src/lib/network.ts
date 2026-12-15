// How this device goes out to the Internet: through the VPN or not, country and address.
// The VPN is the device's job, not the home server's: the check runs from the browser.
// Surfshark's endpoint also says whether the address is one of its servers; if it doesn't
// answer, ipwho.is gives at least address and country. Both allow calls from any page (CORS).

export type NetworkInfo = { vpn: boolean | null; label: string; ip: string | null; isp: string | null; city: string | null }

const countries = new Intl.DisplayNames(['it'], { type: 'region' })
const str = (v: unknown) => (typeof v === 'string' && v.trim() ? v.trim() : null)

function countryName(code: string | null, fallback: string | null): string | null {
  if (code && /^[A-Z]{2}$/i.test(code)) {
    try { return countries.of(code.toUpperCase()) ?? fallback } catch { /* unknown code */ }
  }
  return fallback
}

async function getJson(url: string): Promise<Record<string, unknown>> {
  // A new address every time: no cache on the way can answer with the network from before the VPN.
  const r = await fetch(`${url}${url.includes('?') ? '&' : '?'}t=${Date.now()}`, { headers: { Accept: 'application/json' }, cache: 'no-store', signal: AbortSignal.timeout(8000) })
  if (!r.ok) throw new Error(`HTTP ${r.status}`)
  return (await r.json()) as Record<string, unknown>
}

async function lookup(): Promise<NetworkInfo> {
  let n: Omit<NetworkInfo, 'label'> & { country: string | null }
  try {
    const o = await getJson('https://surfshark.com/api/v1/server/user')
    const code = str(o.countryCode)
    n = { ip: str(o.ip), country: countryName(code, str(o.country)), city: str(o.city), isp: str(o.isp), vpn: typeof o.secured === 'boolean' ? o.secured : null }
  } catch {
    try {
      const o = await getJson('https://ipwho.is/?fields=ip,success,country,country_code,city,connection')
      if (o.success === false) throw new Error('Servizio non disponibile')
      const conn = (o.connection ?? {}) as Record<string, unknown>
      n = { ip: str(o.ip), country: countryName(str(o.country_code), str(o.country)), city: str(o.city), isp: str(conn.isp), vpn: null }
    } catch {
      return { ip: null, city: null, isp: null, vpn: null, label: 'Questo dispositivo non raggiunge Internet' }
    }
  }
  const place = [n.country, n.ip].filter(Boolean).join(' · ')
  const label = n.vpn === true ? `VPN attiva · ${place}` : n.vpn === false ? `VPN non attiva · ${place}` : [place, n.isp].filter(Boolean).join(' · ')
  return { ip: n.ip, city: n.city, isp: n.isp, vpn: n.vpn, label }
}

let cached: { n: NetworkInfo; at: number } | null = null
let pending: Promise<NetworkInfo> | null = null
const listeners = new Set<(n: NetworkInfo) => void>()
let asked = 0
let answered = 0

/** Every new answer, whoever asked it (the VPN check too): the network line changes at once. */
export function onNetwork(f: (n: NetworkInfo) => void): () => void {
  listeners.add(f)
  return () => { listeners.delete(f) }
}

/** Asked at most once every 30 seconds; fresh skips the cache and never reuses a request already on its way
 *  (it may have left before the VPN went on). */
export function deviceNetwork(fresh = false): Promise<NetworkInfo> {
  if (!fresh && cached && Date.now() - cached.at < 30_000) return Promise.resolve(cached.n)
  if (!fresh && pending) return pending
  const id = ++asked
  const p: Promise<NetworkInfo> = lookup().then((n) => {
    // An older request that arrives late does not overwrite a newer answer.
    if (id > answered) { answered = id; cached = { n, at: Date.now() }; listeners.forEach((f) => f(n)) }
    return n
  }).finally(() => { if (pending === p) pending = null })
  pending = p
  return p
}
