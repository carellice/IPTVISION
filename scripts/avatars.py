"""Prepara le immagini profilo del server: python scripts/avatars.py <cartella>

La cartella ha una sottocartella per film, serie o franchise e il nome del personaggio nel nome del file.
Scrive PWA/web/public/avatars/<gruppo>/<personaggio>.jpg e index.json (serve Pillow).
Gli id salvati nei profili sono "gruppo/personaggio": rinominare un file li cambia."""
import json, re, shutil, sys, unicodedata
from pathlib import Path
from PIL import Image

OWN = 'D Vision Esclusivi'
FUNNY = {
    'alieno': 'Zio Zorg', 'astronauta': 'Luna Park', 'cowboy': 'Baffo Bill', 'cuoco': 'Chef Soffritto',
    'detective': 'Ispettor Lentini', 'fantasma': 'Lenzuolino', 'mummia': 'Tutankarton', 'ninja': 'Zitto Zitto',
    'pilota': 'Gino Turbo', 'pirata': 'Capitan Gambacorta', 'regina': 'Regina Margherita', 'robot': 'Bip Bop',
    'strega': 'Strega Comanda Color', 'supereroina': 'Super Pina', 'vampiro': 'Conte Dentini', 'zombie': 'Zombino',
}

def slug(s):
    s = unicodedata.normalize('NFKD', s).encode('ascii', 'ignore').decode().lower()
    return re.sub(r'[^a-z0-9]+', '-', s).strip('-')

src = Path(sys.argv[1])
out = Path(__file__).parent.parent / 'PWA/web/public/avatars'
shutil.rmtree(out, ignore_errors=True)
groups, seen = [], set()
for d in sorted((d for d in src.iterdir() if d.is_dir()), key=lambda d: (d.name != OWN, d.name.lower())):
    items = []
    for f in sorted((f for f in d.iterdir() if f.suffix.lower() in ('.jpg', '.jpeg', '.png', '.webp')), key=lambda f: f.stem.lower()):
        id = f'{slug(d.name)}/{slug(f.stem)}'
        assert id not in seen, f'doppione: {f}'
        seen.add(id)
        im = Image.open(f).convert('RGB')
        side = min(im.size)
        x, y = (im.width - side) // 2, (im.height - side) // 2
        im = im.crop((x, y, x + side, y + side))
        im.thumbnail((400, 400), Image.LANCZOS)
        (out / id).parent.mkdir(parents=True, exist_ok=True)
        im.save(out / f'{id}.jpg', quality=88, optimize=True)
        items.append({'id': id, 'name': FUNNY[f.stem] if d.name == OWN else f.stem})
    # Windows non accetta ":" nei nomi delle cartelle.
    groups.append({'name': d.name.replace(' - ', ': '), 'avatars': items})
(out / 'index.json').write_text(json.dumps(groups, ensure_ascii=False, indent=1), encoding='utf-8')
print(len(groups), 'gruppi,', len(seen), 'immagini')
