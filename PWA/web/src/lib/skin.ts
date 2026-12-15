// Graphic style: always Dueffe now; the other skins stay in styles.css (html[data-skin]).
import { useSyncExternalStore } from 'react'

export type Skin = 'classic' | 'skeuo' | 'metro' | 'dueffe' | 'nothing'

/** One look only: Dueffe, light or dark like the system (styles.css). */
export function applySkin() {
  document.documentElement.dataset.skin = 'dueffe'
}

export const getSkin = (): Skin => (document.documentElement.dataset.skin as Skin | undefined) ?? 'classic'

const listeners = new Set<() => void>()

/** The skin as React state: Modern UI also changes the layout (pivot instead of the bars). */
export const useSkin = () => useSyncExternalStore((l) => { listeners.add(l); return () => listeners.delete(l) }, getSkin)
