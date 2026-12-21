"""Lane world-signs: the signed-distance glyph atlas the world's sign lettering is drawn with (WorldSigns.cs, GameSystems signage).

    python tools/signs/sign_atlas.py            write Assets/OpenCity/Session/Resources/OpenCitySigns/SignAtlas.bytes and SignFont.json
    python tools/signs/sign_atlas.py --check    build in memory and compare with the committed files (exit 1 on drift)

One 1024 x 512 atlas of printable ASCII and the sign punctuation (· – — ’ é) in Fira Sans Bold (SIL OFL-1.1, The Mozilla
Foundation and Telefonica S.A.), the font build_signs.py already paints the look stub's signs with, from google/fonts at the same
pinned commit. The font file is fetched into .cache/fonts (never committed; the OFL does not cover rendered text); only the
rendered atlas is.

Each glyph is drawn at 512 px to the em, its signed distance taken there (scipy's exact Euclidean transform, inside and outside),
and box-filtered down to 64 px to the em with a spread of 8 px (a quarter em of padding round the outline at 512 px): the alpha is
0.5 + distance / (2 x spread), 0.5 on the outline. The game draws it with URP Lit and alpha clipping at 0.5 (an alpha-tested
distance field: crisp edges under magnification, mipmaps stay usable). RGB is white; the material's base colour tints it.

The atlas is a PNG stored as a .bytes TextAsset (ImageConversion.LoadImage at runtime, mipmaps built then), so no texture importer
settings are involved. SignFont.json (schema gamesystems.sign-font.v1) holds the metrics in em units: ascender, descender, line
height, cap height, and per glyph its advance, its quad (left, bottom, right, top from the pen on the baseline) and its atlas
rectangle in UV (v up), plus the font's pair kerning for the glyphs in the atlas (GPOS pair adjustments of the latin default).
Deterministic: same font, same bytes.
"""
import argparse
import hashlib
import io
import json
import os
import sys
import urllib.request

import numpy as np
from PIL import Image, ImageDraw, ImageFont
from scipy import ndimage

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, '..', '..'))
OUT_DIR = os.path.join(ROOT, 'Assets', 'OpenCity', 'Session', 'Resources', 'OpenCitySigns')
ATLAS = os.path.join(OUT_DIR, 'SignAtlas.bytes')
METRICS = os.path.join(OUT_DIR, 'SignFont.json')
FONT_COMMIT = '413dae4776d9fd4fdda7651041994200d1d87a76'
FONT_URL = 'https://raw.githubusercontent.com/google/fonts/' + FONT_COMMIT + '/ofl/firasans/'
FONT = 'FiraSans-Bold.ttf'
FONT_SHA = 'a4d8e149ecdd4874a0726eb0af894488b3b31c423d6b0017c8f415ed1b795b45'

SIZE = 1024          # atlas width (px)
HEIGHT = 512         # atlas height (px)
EM = 64              # px to the em in the atlas
SCALE = 8            # drawn at EM * SCALE, then box-filtered down
SPREAD = 8           # px of distance either side of the outline at EM (0.125 em)
GAP = 4              # empty px between cells, so the mips (to 8 x 8 texels) do not bleed one glyph's ink into the next
CHARS = [chr(c) for c in range(32, 127)] + ['·', '–', '—', '’', 'é']


def font_path():
    folder = os.path.join(ROOT, '.cache', 'fonts', 'firasans-' + FONT_COMMIT[:8])
    path = os.path.join(folder, FONT)
    if not os.path.exists(path):
        os.makedirs(folder, exist_ok=True)
        req = urllib.request.Request(FONT_URL + FONT, headers={'User-Agent': 'opencity-build-tool'})
        with urllib.request.urlopen(req, timeout=60) as r:
            data = r.read()
        with open(path, 'wb') as f:
            f.write(data)
    with open(path, 'rb') as f:
        got = hashlib.sha256(f.read()).hexdigest()
    if got != FONT_SHA:
        sys.exit(f'sign_atlas: {path} sha256 {got} is not the pinned {FONT_SHA}')
    return path


def kerning(path, chars):
    """Pair kerning in em units for the atlas's glyphs: GPOS PairPos (formats 1 and 2) of every lookup the kern feature uses."""
    from fontTools.ttLib import TTFont
    tt = TTFont(path)
    upem = tt['head'].unitsPerEm
    cmap = tt.getBestCmap()
    names = {c: cmap.get(ord(c)) for c in chars if ord(c) in cmap}
    by_name = {}
    for c, n in names.items():
        by_name.setdefault(n, []).append(c)
    pairs = {}
    if 'GPOS' not in tt:
        return pairs, upem
    gpos = tt['GPOS'].table
    lookups = set()
    for fr in gpos.FeatureList.FeatureRecord:
        if fr.FeatureTag == 'kern':
            lookups.update(fr.Feature.LookupListIndex)
    for li in sorted(lookups):
        lookup = gpos.LookupList.Lookup[li]
        subtables = lookup.SubTable
        if lookup.LookupType == 9:
            subtables = [s.ExtSubTable for s in subtables]
        for st in subtables:
            if getattr(st, 'LookupType', 2) != 2 and lookup.LookupType not in (2, 9):
                continue
            if not hasattr(st, 'Format'):
                continue
            cov = st.Coverage.glyphs
            if st.Format == 1:
                for i, first in enumerate(cov):
                    if first not in by_name:
                        continue
                    for pvr in st.PairSet[i].PairValueRecord:
                        v = getattr(pvr.Value1, 'XAdvance', 0) if pvr.Value1 else 0
                        if v and pvr.SecondGlyph in by_name:
                            for a in by_name[first]:
                                for b in by_name[pvr.SecondGlyph]:
                                    pairs.setdefault((a, b), v)
            elif st.Format == 2:
                c1 = st.ClassDef1.classDefs if st.ClassDef1 else {}
                c2 = st.ClassDef2.classDefs if st.ClassDef2 else {}
                for first in cov:
                    if first not in by_name:
                        continue
                    k1 = c1.get(first, 0)
                    row = st.Class1Record[k1].Class2Record
                    for second, cs in by_name.items():
                        k2 = c2.get(second, 0)
                        rec = row[k2]
                        v = getattr(rec.Value1, 'XAdvance', 0) if rec.Value1 else 0
                        if v:
                            for a in by_name[first]:
                                for b in cs:
                                    pairs.setdefault((a, b), v)
    return {k: v / upem for k, v in pairs.items()}, upem


def glyph_field(font, ch, big):
    """The glyph's signed distance field at EM: (field as uint8 array, left px, top px from the baseline) or None for a blank."""
    left, top, right, bottom = font.getbbox(ch, anchor='ls')
    if right <= left or bottom <= top:
        return None
    pad = SPREAD * SCALE
    w, h = right - left + 2 * pad, bottom - top + 2 * pad
    # whole cells at EM: round the canvas up to a multiple of SCALE
    w += (-w) % SCALE
    h += (-h) % SCALE
    img = Image.new('L', (w, h), 0)
    ImageDraw.Draw(img).text((pad - left, pad - top), ch, font=font, fill=255, anchor='ls')
    inside = np.asarray(img) >= 128
    d_out = ndimage.distance_transform_edt(~inside)
    d_in = ndimage.distance_transform_edt(inside)
    signed = (d_in - d_out) / SCALE                       # px at EM, + inside
    small = signed.reshape(h // SCALE, SCALE, w // SCALE, SCALE).mean(axis=(1, 3))
    a = np.clip(0.5 + small / (2 * SPREAD), 0.0, 1.0)
    field = np.round(a * 255).astype(np.uint8)
    # the cell's origin: the pen sits pad - left px into the big canvas, the baseline pad - top px down
    return field, (left - pad) / SCALE, (top - pad) / SCALE


def build():
    path = font_path()
    big = ImageFont.truetype(path, EM * SCALE)
    ascent, descent = big.getmetrics()
    cap_top = big.getbbox('H', anchor='ls')[1]
    pairs, _ = kerning(path, CHARS)
    atlas = np.zeros((HEIGHT, SIZE), dtype=np.uint8)
    glyphs = []
    x = y = GAP
    row = 0
    for ch in CHARS:
        advance = big.getlength(ch) / (EM * SCALE)
        made = glyph_field(big, ch, big)
        entry = {'c': ord(ch), 'advance': round(advance, 5)}
        if made is not None:
            field, left, top = made
            h, w = field.shape
            if x + w + GAP > SIZE:
                x, y, row = GAP, y + row + GAP, 0
            if y + h + GAP > HEIGHT:
                sys.exit('sign_atlas: the glyphs do not fit the atlas')
            atlas[y:y + h, x:x + w] = field
            # plane: from the pen on the baseline, em units, y up
            entry['plane'] = [round(left / EM, 5), round(-(top + h) / EM, 5), round((left + w) / EM, 5), round(-top / EM, 5)]
            # atlas rectangle in UV, v up (the PNG's first row is the texture's top); the gaps between cells are 0
            entry['uv'] = [round(x / SIZE, 6), round(1 - (y + h) / HEIGHT, 6), round((x + w) / SIZE, 6), round(1 - y / HEIGHT, 6)]
            x += w + GAP
            row = max(row, h)
        glyphs.append(entry)
    rgba = np.zeros((HEIGHT, SIZE, 4), dtype=np.uint8)
    rgba[..., 0:3] = 255
    rgba[..., 3] = atlas
    buf = io.BytesIO()
    Image.fromarray(rgba).save(buf, format='PNG', optimize=True)
    metrics = {
        'schema': 'gamesystems.sign-font.v1',
        'note': 'Written by tools/signs/sign_atlas.py. Fira Sans Bold (SIL OFL-1.1, The Mozilla Foundation and Telefonica S.A.) '
                'rendered as an alpha-tested signed distance field: em units, y up from the baseline; uv v up.',
        'font': FONT, 'fontSha256': FONT_SHA, 'fontCommit': FONT_COMMIT,
        'atlas': {'width': SIZE, 'height': HEIGHT, 'emPx': EM, 'spreadPx': SPREAD},
        'ascender': round(ascent / (EM * SCALE), 5), 'descender': round(-descent / (EM * SCALE), 5),
        'lineHeight': round((ascent + descent) / (EM * SCALE), 5), 'capHeight': round(-cap_top / (EM * SCALE), 5),
        'glyphs': glyphs,
        'kerning': [[ord(a), ord(b), round(v, 5)] for (a, b), v in sorted(pairs.items(), key=lambda kv: (ord(kv[0][0]), ord(kv[0][1])))],
    }
    text = json.dumps(metrics, indent=1, ensure_ascii=True) + '\n'
    return buf.getvalue(), text


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--check', action='store_true')
    args = parser.parse_args()
    png, text = build()
    if args.check:
        same = os.path.exists(ATLAS) and os.path.exists(METRICS) and open(ATLAS, 'rb').read() == png and open(METRICS, encoding='utf-8').read() == text
        print('sign_atlas: ' + ('matches' if same else 'differs (python tools/signs/sign_atlas.py)'))
        sys.exit(0 if same else 1)
    os.makedirs(OUT_DIR, exist_ok=True)
    with open(ATLAS, 'wb') as f:
        f.write(png)
    with open(METRICS, 'w', encoding='utf-8', newline='\n') as f:
        f.write(text)
    print(f'sign_atlas: {len(png)} bytes -> {ATLAS}; metrics -> {METRICS}')


if __name__ == '__main__':
    main()
