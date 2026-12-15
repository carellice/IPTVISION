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
  const r = await fetch(url, { headers: { Accept: 'application/json' }, cache: 'no-store', signal: AbortSignal.timeout(8000) })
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

/** Asked at most once every 30 seconds; fresh skips the cache (Riprova). */
export function deviceNetwork(fresh = false): Promise<NetworkInfo> {
  if (!fresh && cached && Date.now() - cached.at < 30_000) return Promise.resolve(cached.n)
  pending ??= lookup().then((n) => { cached = { n, at: Date.now() }; return n }).finally(() => { pending = null })
  return pending
}
