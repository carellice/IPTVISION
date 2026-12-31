// "Visti": what was watched to the end, kept like an album of memories. The same rules as the native apps
// (data/Seen.kt, ViewModels/Seen.cs).

export type Seen<T> = { title: T; name: string; year: string | null; /** When it was watched, ms (0 = before the apps kept it). */ at: number }

const decade = (year: string | null) => {
  const n = parseInt(year ?? '', 10)
  return n >= 1900 ? Math.floor(n / 10) * 10 : 0
}

/** Month by month, the last watched first. What has no date closes the page, by decade of release and from A to Z. */
export function seenGroups<T>(list: Seen<T>[]): { name: string; titles: T[] }[] {
  const groups = new Map<string, T[]>()
  for (const s of [...list].sort((a, b) => b.at - a.at || decade(b.year) - decade(a.year) || a.name.localeCompare(b.name, 'it'))) {
    const month = new Date(s.at).toLocaleDateString('it-IT', { month: 'long', year: 'numeric' })
    const name = s.at > 0 ? month[0].toUpperCase() + month.slice(1) : `Visti in passato · ${decade(s.year) ? `Anni ${decade(s.year)}` : 'Senza anno'}`
    const g = groups.get(name)
    if (g) g.push(s.title)
    else groups.set(name, [s.title])
  }
  return [...groups].map(([name, titles]) => ({ name, titles }))
}
