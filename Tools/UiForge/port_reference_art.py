"""Brings the web build's own UI art into the Unity project. Reads the reference, writes only under Assets/_Aetherfall/UI.

  * the six OFL fonts, WOFF2 -> TTF
  * the frames forged from SVG (9-slices), WEBP -> PNG, with their slice table
  * the forged sprites that are not cut from a painted sheet, and the line glyphs

The painted sheet cuts and the 3D portraits are made by AetherfallUiAssetBuilder.cs. Nothing is read from the purchased packs here:
what little the web build takes from "Fantasy UI RPG" (the ledger and some glyphs) comes over inside its own art.

Run with a Python that has Pillow and a Brotli decoder:  python port_reference_art.py
"""
import json
import pathlib
import re

from PIL import Image

from woff2_to_ttf import convert

REFERENCE = pathlib.Path(r"G:\My Drive\Dunch Website\Aetherfall Source")
BUNDLE = REFERENCE / "public" / "bundles" / "ui"
# The painted sheets are WebP despite their .png names, which Unity cannot read: true PNG copies go beside this script.
PAINTED_SHEETS = pathlib.Path(r"G:\My Drive\Dunch Website\Assets for Claude\UI")
SHEET_COPIES = pathlib.Path(__file__).resolve().parent / "sheets"
OUT = pathlib.Path(__file__).resolve().parents[2] / "Assets" / "_Aetherfall" / "UI"

# cut from the painted sheets or the purchased pack by the C# builder instead
PAINTED_SPRITES = {"ascension_circle", "codex_eye_book", "ascension_ribbon", "ac_shield", "crest_fighter", "crest_rogue", "crest_cleric",
                   "crest_wizard", "corner_tl", "corner_tr", "corner_bl", "corner_br", "crest_wing", "divider_sword", "divider_knot"}
EXTRA_FRAMES = ["fill_arc", "fill_dmg", "fill_gold", "fill_hp", "fill_ok", "fill_temp", "fill_trauma", "fill_ward", "tile_parch", "tile_slate"]


def table(source, name):
    match = re.search(r"export const %s\s*=\s*(\{.*?\})\s*(?:as const)?;" % name, source, re.S)
    return json.loads(match.group(1))


def convert_sheets():
    SHEET_COPIES.mkdir(exist_ok=True)
    for source in sorted(PAINTED_SHEETS.glob("*.png")):
        with Image.open(source) as image:
            image.convert("RGBA").save(SHEET_COPIES / source.name, "PNG")
    return len(list(SHEET_COPIES.glob("*.png")))


def main():
    print("painted sheets %d" % convert_sheets())
    atlas = (REFERENCE / "src" / "ui" / "atlas.ts").read_text(encoding="utf-8")
    nine, sprites, icons, painted = [table(atlas, n) for n in ("NINE", "SPRITES", "ICONS", "PAINTED")]
    for folder in ("Fonts", "Art/Frames", "Art/Sprites", "Art/Glyphs"):
        (OUT / folder).mkdir(parents=True, exist_ok=True)

    for font in sorted((BUNDLE / "fonts").glob("*.woff2")):
        (OUT / "Fonts" / (font.stem + ".ttf")).write_bytes(convert(font.read_bytes()))

    frames = 0
    for name in sorted(set(nine) | set(EXTRA_FRAMES)):
        source = BUNDLE / (name + ".webp")
        if source.exists():
            Image.open(source).convert("RGBA").save(OUT / "Art" / "Frames" / (name + ".png"))
            frames += 1
    # CSS order is top, right, bottom, left
    lines = ["%s %d %d %d %d" % (n, *v["slice"]) for n, v in sorted(nine.items())]
    (OUT / "Art" / "Frames" / "nine.txt").write_text("\n".join(lines) + "\n", encoding="utf-8")

    sheet = Image.open(BUNDLE / "sprites.webp").convert("RGBA")
    cut = 0
    for name, (x, y, w, h) in sprites.items():
        if name not in PAINTED_SPRITES:
            sheet.crop((x, y, x + w, y + h)).save(OUT / "Art" / "Sprites" / (name + ".png"))
            cut += 1

    glyphs = Image.open(BUNDLE / "icons.webp").convert("RGBA")
    cell, columns = glyphs.width // 12, 12
    drawn = 0
    for name, index in icons.items():
        if name not in painted:
            x, y = index % columns * cell, index // columns * cell
            glyphs.crop((x, y, x + cell, y + cell)).save(OUT / "Art" / "Glyphs" / (name + ".png"))
            drawn += 1
    print("fonts 6, frames %d, sprites %d, glyphs %d (cell %d px)" % (frames, cut, drawn, cell))


if __name__ == "__main__":
    main()
