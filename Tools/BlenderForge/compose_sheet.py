"""Lay the catalog thumbnails out as contact sheets (needs Pillow; run with normal Python, not Blender).

renders/catalog_sheet.png holds everything; renders/sheet_<category>.png are larger per-category pages.
"""
import json, os, sys
from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__)); ROOT = os.path.dirname(os.path.dirname(HERE)); THUMB = os.path.join(ROOT, 'Library', 'AetherfallForgeCache', 'thumbs'); OUT = os.path.join(HERE, 'renders')
BG, CARD, INK, DIM = (24, 26, 32), (56, 62, 72), (236, 230, 216), (158, 160, 168)
SECTIONS = [('generated', 'Track B: forged in Blender'), ('chars', 'Characters and creatures'), ('arch', 'Architecture'), ('props', 'Props'), ('wild', 'Wildlands starter slice'), ('weapons', 'Weapons (common, ornate, obsidian, bone)'), ('headwear', 'Headwear'), ('anims', 'Humanoid clips on the fighter'), ('shared', 'Shared tiling materials')]
font = lambda s, b=False: ImageFont.truetype(r'C:\Windows\Fonts\segoeui%s.ttf' % ('b' if b else ''), s)


def page(path, title, sections, assets, width, cell):
    """sections: [(key, heading, cell size)]. Missing thumbnails are drawn as red cards so a gap can never go unnoticed."""
    pad, lab = 8, 17; rows = []; y = 74; missing = 0
    for key, head, c in sections:
        ids = [i for i in assets if assets[i]['category'] == key]; cards = [(i, i) for i in ids] + [(i + '__alt', i + ' (alt)') for i in ids if any(isinstance(m, dict) and m.get('defaultHidden') for m in assets[i].get('meshes', []))]
        cards.sort(); n = max(1, (width - pad) // (c + pad)); rows.append((y, f'{head}  ({len(ids)})', c, n, cards)); y += 42 + ((len(cards) + n - 1) // n) * (c + lab + pad) + 14
    im = Image.new('RGB', (width, y + 10), BG); d = ImageDraw.Draw(im); d.text((pad + 4, 16), title, INK, font(32, True))
    for y0, head, c, n, cards in rows:
        d.text((pad + 4, y0 + 4), head, INK, font(21, True)); f = font(max(9, min(13, c // 11)))
        for k, (t, name) in enumerate(cards):
            x, yy = pad + (k % n) * (c + pad), y0 + 42 + (k // n) * (c + lab + pad); p = os.path.join(THUMB, t + '.png')
            if os.path.exists(p): im.paste(Image.open(p).convert('RGB').resize((c, c), Image.LANCZOS), (x, yy))
            else: d.rectangle((x, yy, x + c, yy + c), (120, 24, 24)); missing += 1
            s = name.split('_', 1)[1] if name.split('_')[0] in ('chr', 'w', 'hw', 'dng', 'wld', 'env', 'int', 'anim') else name
            while f.getlength(s) > c and len(s) > 4: s = s[:-2]
            d.text((x + 1, yy + c + 1), s, DIM, f)
    os.makedirs(OUT, exist_ok=True); im.save(path, optimize=True); print('wrote', path, im.size, f'{missing} missing'); return missing


def main():
    a = json.load(open(os.path.join(ROOT, 'Assets', '_Aetherfall', 'Art', 'asset-catalog.json'), encoding='utf-8'))['assets']; have = [s for s in SECTIONS if any(v['category'] == s[0] for v in a.values())]
    bad = page(os.path.join(OUT, 'catalog_sheet.png'), f'Aetherfall asset catalog: {len(a)} assets', [(k, h, 300 if k == 'generated' else 150 if k == 'chars' else 116) for k, h in have], a, 2500, 0)
    for k, h in have: bad += page(os.path.join(OUT, f'sheet_{k}.png'), h, [(k, h, 480 if k == 'generated' else 240)], a, 1990, 0)
    sys.exit(1 if bad else 0)


main()
