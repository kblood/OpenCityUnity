"""U2 look sign lettering: paints the look stub's sign atlas the way the browser paints its own (OpenCity
src/vendor/extensions/buildings/signs.js paintAtlas), so every shop, office and apartment sign reads its name.

    python tools/look/build_signs.py            paint Assets/OpenCity/Look/Resources/OpenCityLook/Signs/signs.png
    python tools/look/build_signs.py --check    paint in memory and compare with the committed file (exit 1 on drift)

The layout (which face sits where, at what density) is the browser's own layoutAtlas, run by tools/look/look-stub.mjs into
the stub's signAtlas; this script only paints it. Per face, as paintAtlas: the panel in the background colour at alpha 0.5,
a 'box' sign's border (white at 0.35, 5% of the height, inset by its width), the lettering opaque and centred, sized to
0.64 (box) / 0.58 (neon) / 0.82 (glyph) of the face height and narrowed to 0.9 of its width. The alpha is the glow mask:
a lit sign glows mostly in its lettering. Colours stay straight (not premultiplied), as the browser's upload un-premultiplies.

Font: Fira Sans (SIL Open Font License 1.1, The Mozilla Foundation and Telefonica S.A.), from google/fonts at a pinned
commit, ExtraBold for box signs (the browser's weight 800), Bold for neon (700), Black for glyphs (900). The browser asks
for Trebuchet MS, which cannot ship; Fira Sans is an open humanist sans of the same build. The fonts are fetched into
.cache/fonts (never committed); only the painted atlas is.
"""
import argparse
import gzip
import hashlib
import io
import json
import os
import sys
import urllib.request

from PIL import Image, ImageDraw, ImageFont

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, '..', '..'))
STUB = os.path.join(ROOT, 'Assets', 'OpenCity', 'Look', 'Resources', 'OpenCityLook', 'Stub', 'ledger-heights.stub.bytes')
OUT = os.path.join(ROOT, 'Assets', 'OpenCity', 'Look', 'Resources', 'OpenCityLook', 'Signs', 'signs.png')
FONT_COMMIT = '413dae4776d9fd4fdda7651041994200d1d87a76'
FONT_URL = 'https://raw.githubusercontent.com/google/fonts/' + FONT_COMMIT + '/ofl/firasans/'
FONTS = {
    'FiraSans-Bold.ttf': 'a4d8e149ecdd4874a0726eb0af894488b3b31c423d6b0017c8f415ed1b795b45',
    'FiraSans-ExtraBold.ttf': '0a26cff904d790f7ade2bffaf227b5fecdbeffdac1695fdbd640e086fe4e7152',
    'FiraSans-Black.ttf': '0ab27e9178d7f74898dd26e3a5f10eb7922bb2a88a2903e00796c4f7c7e08cc0',
}
WEIGHT = {'box': 'FiraSans-ExtraBold.ttf', 'neon': 'FiraSans-Bold.ttf', 'glyph': 'FiraSans-Black.ttf'}
SIZE = {'box': 0.64, 'neon': 0.58, 'glyph': 0.82}


def font_path(name):
    folder = os.path.join(ROOT, '.cache', 'fonts', 'firasans-' + FONT_COMMIT[:8])
    path = os.path.join(folder, name)
    if not os.path.exists(path):
        os.makedirs(folder, exist_ok=True)
        req = urllib.request.Request(FONT_URL + name, headers={'User-Agent': 'opencity-build-tool'})
        with urllib.request.urlopen(req, timeout=60) as r:
            data = r.read()
        with open(path, 'wb') as f:
            f.write(data)
    with open(path, 'rb') as f:
        got = hashlib.sha256(f.read()).hexdigest()
    if got != FONTS[name]:
        sys.exit(f'build_signs: {path} sha256 {got} is not the pinned {FONTS[name]}')
    return path


def rgb(hex_colour):
    h = hex_colour.lstrip('#')
    return tuple(int(h[i:i + 2], 16) for i in (0, 2, 4))


def paint(atlas):
    width, height = atlas['width'], atlas['height']
    image = Image.new('RGBA', (width, height), (0, 0, 0, 0))
    fonts = {}
    panel_alpha = round(255 * atlas.get('panelAlpha', 0.5))
    for e in atlas['entries']:
        x, y, w, h, style = e['x'], e['y'], e['w'], e['h'], e['style']
        # Panel.
        layer = Image.new('RGBA', (w, h), rgb(e['background']) + (panel_alpha,))
        if style == 'box':
            border = Image.new('RGBA', (w, h), (0, 0, 0, 0))
            lw = max(1.0, h * 0.05)
            d = ImageDraw.Draw(border)
            # strokeRect(x + lw, y + lw, w - 2 lw, h - 2 lw) with lineWidth lw: the stroke straddles that rectangle.
            x0, y0, x1, y1 = lw * 0.5, lw * 0.5, w - lw * 0.5, h - lw * 0.5
            d.rectangle([round(x0), round(y0), round(x1) - 1, round(y1) - 1], outline=(255, 255, 255, round(255 * 0.35)), width=max(1, round(lw)))
            layer = Image.alpha_composite(layer, border)
        # Lettering, opaque, centred; narrowed to 0.9 of the width.
        name = WEIGHT.get(style, WEIGHT['box'])
        size = h * SIZE.get(style, SIZE['box'])
        font = ImageFont.truetype(fonts.setdefault(name, font_path(name)), max(1, round(size)))
        measured = font.getlength(e['text'])
        fit = w * 0.9
        if measured > fit:
            size *= fit / measured
            font = ImageFont.truetype(fonts[name], max(1, round(size)))
        text = Image.new('RGBA', (w, h), rgb(e['color']) + (0,))
        d = ImageDraw.Draw(text)
        d.text((w / 2, h / 2 + size * 0.04), e['text'], font=font, fill=rgb(e['color']) + (255,), anchor='mm')
        layer = Image.alpha_composite(layer, text)
        image.paste(layer, (x, y))
    return image


def encode(image):
    buf = io.BytesIO()
    image.save(buf, format='PNG', optimize=True)
    return buf.getvalue()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--check', action='store_true')
    args = parser.parse_args()
    with open(STUB, 'rb') as f:
        stub = json.loads(gzip.decompress(f.read()).decode('utf-8'))
    atlas = stub.get('signAtlas')
    if not atlas:
        sys.exit('build_signs: the stub has no signAtlas (rebuild it with tools/look/look-stub.mjs)')
    data = encode(paint(atlas))
    if args.check:
        have = open(OUT, 'rb').read() if os.path.exists(OUT) else b''
        same = have == data
        print(f'build_signs: {os.path.relpath(OUT, ROOT)} ' + ('up to date' if same else 'DRIFTS (rerun without --check)'))
        sys.exit(0 if same else 1)
    os.makedirs(os.path.dirname(OUT), exist_ok=True)
    with open(OUT, 'wb') as f:
        f.write(data)
    print(f'build_signs: {len(atlas["entries"])} faces, {atlas["width"]}x{atlas["height"]} at {atlas["pixelsPerMetre"]:.0f} px/m, '
          f'{len(data) / 1e6:.2f} MB sha256 {hashlib.sha256(data).hexdigest()[:12]} -> {os.path.relpath(OUT, ROOT)}')


if __name__ == '__main__':
    main()
