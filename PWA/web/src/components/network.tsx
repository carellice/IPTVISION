import { useEffect, useState } from 'react'
import { type NetworkInfo, deviceNetwork, onNetwork } from '../lib/network.ts'

// How this device goes out to the Internet: through the VPN or not, country and address.

let last: NetworkInfo | null = null

function useNetwork(): NetworkInfo | null {
  const [info, setInfo] = useState(last)
  useEffect(() => {
    let alive = true
    const load = () => {
      if (document.visibilityState !== 'visible') return
      deviceNetwork().then((n) => { last = n; if (alive) setInfo(n) }).catch(() => { /* next time */ })
    }
    // Any answer (also the VPN check's) shows up here at once.
    const off = onNetwork((n) => { last = n; if (alive) setInfo(n) })
    load()
    // Every 5 seconds: the VPN going on or off shows up at once (with "Solo con la VPN" the same answer serves both).
    const t = setInterval(load, 5_000)
    const conn = (navigator as Navigator & { connection?: EventTarget }).connection
    document.addEventListener('visibilitychange', load)
    window.addEventListener('online', load)
    conn?.addEventListener('change', load)
    return () => { alive = false; off(); clearInterval(t); document.removeEventListener('visibilitychange', load); window.removeEventListener('online', load); conn?.removeEventListener('change', load) }
  }, [])
  return info
}

export const vpnColor = (vpn: boolean | null) => (vpn === true ? '#3DDC97' : vpn === false ? 'var(--danger)' : 'var(--text3)')

/** A dot (green VPN on, red VPN off) and the line about this device's network. */
export function NetworkStatus({ detail = false }: { detail?: boolean }) {
  const n = useNetwork()
  if (!n) return null
  return (
    <div style={{ display: 'flex', alignItems: 'flex-start', gap: 8, minWidth: 0 }}>
      <div style={{ width: 8, height: 8, borderRadius: '50%', background: vpnColor(n.vpn), flexShrink: 0, marginTop: 8 }} />
      <div style={{ minWidth: 0 }}>
        <div style={{ color: 'var(--text2)', fontSize: 12, lineHeight: '24px' }}>{n.label}</div>
        {detail && (n.city || n.isp) && (
          <div style={{ color: 'var(--text3)', fontSize: 12, lineHeight: '16px' }}>{[n.city, n.isp].filter(Boolean).join(' · ')}</div>
        )}
      </div>
    </div>
  )
}
