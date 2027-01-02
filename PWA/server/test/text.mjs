// The keys that search and group the titles, the same as in the native apps. Run: node test/text.mjs (in PWA/server).
import assert from 'node:assert/strict'
import { fullPlot, groupVariants, normalize, pickByRank, searchSagas, variantKey } from '../../shared/text.ts'

assert.equal(normalize("  [IT] Città d'Oro – È l'ora! "), 'it citta d oro e l ora')
assert.equal(normalize('***'), '')
assert.equal(normalize('ΟΔΟΣ İzmir ½'), 'οδοσ izmir ½')
assert.equal(variantKey('IT - Il Padrino (1972) FHD'), 'il padrino 1972')
assert.equal(variantKey('IT - Il Padrino (1972) FHD'), 'il padrino 1972', 'the kept key is the same')
assert.equal(variantKey('4K'), '4k', 'a title made only of tags keeps them')
assert.deepEqual(groupVariants(['Dune FHD', 'Alien', 'IT | Dune 4K'], (n) => n).map((e) => e.variants.length), [2, 1])
assert.equal(fullPlot('Un uomo perde…', 'Un uomo perde tutto e riparte.'), 'Un uomo perde tutto e riparte.', 'a cut plot leaves the place to a whole one')
assert.equal(fullPlot('Un uomo perde [...]', '', null, 'Un uomo...'), 'Un uomo perde [...]', 'all cut: the longest')
assert.equal(fullPlot(null, ' Tutto intero. ', 'Altro.'), 'Tutto intero.')
assert.equal(fullPlot('', undefined), null)
assert.equal(pickByRank([4, 3, 0], 3), 1, 'the quality chosen')
assert.equal(pickByRank([4, 2, 0], 3), 1, 'missing: the best below it')
assert.equal(pickByRank([4, 3], 0), 1, 'nothing below: the lowest')
const sagas = ['Marvel Cinematic Universe', 'Harry Potter', 'Spider-Man (MCU)', 'Twilight']
const found = (q) => searchSagas(sagas, q, (n) => n)
assert.deepEqual(found('mcu'), ['Marvel Cinematic Universe', 'Spider-Man (MCU)'], 'by initials too')
assert.deepEqual(found('Saga di harry pot'), ['Harry Potter'])
assert.deepEqual(found('twilight saga'), ['Twilight'])
assert.deepEqual(found('Collezioni'), sagas)
assert.deepEqual([...found('a'), ...found('rocky')], [])
console.log('ok   text')
