"""U2 look sign lettering: paints the look stub's sign atlas the way the browser paints its own (OpenCity
src/vendor/extensions/buildings/signs.js paintAtlas), so every shop, office and apartment sign reads its name, and the bus
stop pane atlas the way the browser's shelter view paints its own (src/vendor/extensions/transit/shelter-view.js
SHELTER_ART), so the shelters' network maps, adverts, stop flags and timetables show their drawings.

    python tools/look/build_signs.py            paint Assets/OpenCity/Look/Resources/OpenCityLook/Signs/signs.png and panes.png
    python tools/look/build_signs.py --check    paint in memory and compare with the committed files (exit 1 on drift)

The layout (which face sits where, at what density) is the browser's own layoutAtlas, run by tools/look/look-stub.mjs into
the stub's signAtlas; this script only paints it. Per face, as paintAtlas: the panel in the background colour at alpha 0.5,
a 'box' sign's border (white at 0.35, 5% of the height, inset by its width), the lettering opaque and centred, sized to
0.64 (box) / 0.58 (neon) / 0.82 (glyph) of the face height and narrowed to 0.9 of its width. The alpha is the glow mask:
a lit sign glows mostly in its lettering. Colours stay straight (not premultiplied), as the browser's upload un-premultiplies.

Font: Fira Sans (SIL Open Font License 1.1, The Mozilla Foundation and Telefonica S.A.), from google/fonts at a pinned
commit, ExtraBold for box signs (the browser's weight 800), Bold for neon (700), Black for glyphs (900). The browser asks
for Trebuchet MS, which cannot ship; Fira Sans is an open humanist sans of the same build. The fonts are fetched into
.cache/fonts (never committed); only the painted atlas is.

Pane atlas: the stub's paneAtlas (8 columns of 128 x 176 px cells, which cell each pane uses: look-stub.mjs runs the
browser's own serial over every stop). Each cell is SHELTER_ART's drawing ported line for line (the same mulberry32 draws,
so maps and adverts match the browser's), painted at 4x and box-filtered down for the canvas's anti-aliasing. The browser
asks for Arial and Arial Narrow; Fira Sans Bold stands in (narrowed to fit, as fitText does).
"""
import math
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
PANES_OUT = os.path.join(ROOT, 'Assets', 'OpenCity', 'Look', 'Resources', 'OpenCityLook', 'Signs', 'panes.png')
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


# ---- bus stop panes (transit/shelter-view.js SHELTER_ART) ------------------------------------------------------------------
SS = 4  # supersampling: the canvas anti-aliases its shapes and strokes


def mulberry(seed):
    """mulberry32, as shelter-view.js (uint32 arithmetic)."""
    a = [int(seed) & 0xffffffff]

    def imul(x, y):
        return (x * y) & 0xffffffff

    def random():
        a[0] = (a[0] + 0x6d2b79f5) & 0xffffffff
        t = a[0]
        t = imul(t ^ (t >> 15), t | 1)
        t ^= (t + imul(t ^ (t >> 7), t | 61)) & 0xffffffff
        return ((t ^ (t >> 14)) & 0xffffffff) / 4294967296
    return random


class Canvas:
    """The few canvas calls SHELTER_ART uses, on a supersampled PIL image (coordinates in cell pixels)."""

    def __init__(self, w, h):
        self.w, self.h = w, h
        self.image = Image.new('RGB', (w * SS, h * SS), (0, 0, 0))
        self.draw = ImageDraw.Draw(self.image)

    def rect(self, x, y, w, h, fill):
        x0, y0, x1, y1 = round(x * SS), round(y * SS), round((x + w) * SS), round((y + h) * SS)
        if x1 > x0 and y1 > y0:
            self.draw.rectangle([x0, y0, x1 - 1, y1 - 1], fill=rgb(fill))

    def circle(self, cx, cy, r, fill=None, stroke=None, width=0):
        if fill:
            self.draw.ellipse([(cx - r) * SS, (cy - r) * SS, (cx + r) * SS, (cy + r) * SS], fill=rgb(fill))
        if stroke:
            # a canvas stroke straddles the path; PIL draws the outline inward from the box
            o = r + width / 2
            self.draw.ellipse([(cx - o) * SS, (cy - o) * SS, (cx + o) * SS, (cy + o) * SS], outline=rgb(stroke), width=max(1, round(width * SS)))

    def polyline(self, points, colour, width):
        pts = [(x * SS, y * SS) for x, y in points]
        self.draw.line(pts, fill=rgb(colour), width=max(1, round(width * SS)), joint='curve')
        r = width * SS / 2
        for x, y in (pts[0], pts[-1]):  # round caps
            self.draw.ellipse([x - r, y - r, x + r, y + r], fill=rgb(colour))

    def text(self, text, x, y, size, colour, align='left', max_width=None):
        """fillText with textBaseline middle; with max_width, fitText's horizontal squeeze."""
        text = str(text)
        if not text:
            return
        font = ImageFont.truetype(font_path('FiraSans-Bold.ttf'), max(1, round(size * SS)))
        width = font.getlength(text)
        scale = max_width * SS / width if max_width and width > max_width * SS else 1.0
        box = font.getbbox(text, anchor='lm')
        layer = Image.new('L', (int(math.ceil(width)) + 4, box[3] - box[1] + 4), 0)
        ImageDraw.Draw(layer).text((2, -box[1] + 2), text, font=font, fill=255, anchor='lm')
        if scale < 1.0:
            layer = layer.resize((max(1, round(layer.width * scale)), layer.height), Image.LANCZOS)
        w = layer.width - 4 * scale
        left = x * SS - (w / 2 if align == 'center' else 0) - 2 * scale
        top = y * SS + box[1] - 2
        self.image.paste(Image.new('RGB', layer.size, rgb(colour)), (round(left), round(top)), layer)

    def result(self):
        return self.image.reduce(SS)


def art_map(g, w, h, seed):
    g.rect(0, 0, w, h, '#f3f1ea')
    g.rect(0, 0, w, h * 0.12, '#1d2a3a')
    g.text('Network', w * 0.06, h * 0.06, round(h * 0.07), '#ffffff')
    random = mulberry(seed * 7919 + 3)
    colours = ['#d23c3c', '#2f6fd0', '#2c9a52', '#e0a21b', '#8a4fc0']
    width = max(2, w * 0.03)
    for line in range(4):
        x = w * (0.1 + random() * 0.2)
        y = h * (0.2 + random() * 0.7)
        points = [(x, y)]
        for k in range(4):
            if (k + line) % 2 == 0:
                x = min(w * 0.92, x + w * (0.15 + random() * 0.25))
            else:
                y = max(h * 0.18, min(h * 0.94, y + h * (random() - 0.5) * 0.5))
            points.append((x, y))
        g.polyline(points, colours[line % len(colours)], width)
    for _ in range(9):
        cx = w * (0.12 + random() * 0.78)
        cy = h * (0.2 + random() * 0.72)
        g.circle(cx, cy, w * 0.025, fill='#ffffff', stroke='#1d2a3a', width=2)


ADVERT_PALETTES = [['#f2e6d0', '#c8452c', '#23303d'], ['#20304a', '#f0c24b', '#f5f1e8'], ['#e7efe9', '#2f7d5b', '#1d2b25'],
                   ['#f6d9d4', '#7b2f4a', '#2a1d23'], ['#dfe8f3', '#2f6fd0', '#16202c'], ['#262626', '#e86a33', '#f2f2f2']]


def art_advert(g, w, h, seed):
    random = mulberry(seed * 104729 + 11)
    paper, accent, ink = ADVERT_PALETTES[seed % len(ADVERT_PALETTES)]
    g.rect(0, 0, w, h, paper)
    shape = seed % 3
    if shape == 0:
        g.circle(w * 0.5, h * 0.4, w * 0.3, fill=accent)
    elif shape == 1:
        g.rect(w * 0.12, h * 0.16, w * 0.76, h * 0.44, accent)
    else:
        g.draw.polygon([(w * 0.15 * SS, h * 0.62 * SS), (w * 0.5 * SS, h * 0.12 * SS), (w * 0.85 * SS, h * 0.62 * SS)], fill=rgb(accent))
    for i in range(3):
        g.rect(w * 0.12, h * (0.7 + i * 0.07), w * (0.76 - random() * 0.3 * i), h * 0.035, ink)


def art_flag(g, w, h, stop='', lines=()):
    g.rect(0, 0, w, h, '#f4f4ef')
    g.rect(0, 0, w, h * 0.3, '#1d4f8f')
    # the generic bus symbol: a body with two wheels
    bx, by, bw, bh = w * 0.3, h * 0.06, w * 0.4, h * 0.16
    g.rect(bx, by, bw, bh * 0.8, '#ffffff')
    g.circle(bx + bw * 0.22, by + bh * 0.85, bh * 0.15, fill='#ffffff')
    g.circle(bx + bw * 0.78, by + bh * 0.85, bh * 0.15, fill='#ffffff')
    g.rect(bx + bw * 0.08, by + bh * 0.12, bw * 0.84, bh * 0.3, '#1d4f8f')
    g.text(stop, w * 0.5, h * 0.4, round(h * 0.1), '#16202c', 'center', w * 0.9)
    size, gap = w * 0.36, w * 0.06
    count = min(4, len(lines))
    for i, line in enumerate(lines[:4]):
        col, row = i % 2, i // 2
        x = w / 2 + (col - (0.5 if count > 1 else 0)) * (size + gap) - size / 2
        y = h * 0.52 + row * (size * 0.62 + gap)
        g.rect(x, y, size, size * 0.62, line['color'])
        g.text(line['id'], x + size / 2, y + size * 0.31, round(size * 0.42), '#ffffff', 'center', size * 0.86)


def art_timetable(g, w, h):
    g.rect(0, 0, w, h, '#fbfbf7')
    g.rect(0, 0, w, h * 0.1, '#1d4f8f')
    for i in range(14):
        g.rect(w * 0.08, h * (0.16 + i * 0.058), w * (0.84 if i % 3 else 0.6), h * 0.022, '#5a6068')


def paint_panes(atlas):
    cw, ch, columns = atlas['cellWidth'], atlas['cellHeight'], atlas['columns']
    rows = atlas['rows']
    image = Image.new('RGB', (columns * cw, rows * ch), (0, 0, 0))
    for index, cell in enumerate(atlas['cells']):
        g = Canvas(cw, ch)
        kind = cell['kind']
        if kind == 'map':
            art_map(g, cw, ch, cell['seed'])
        elif kind == 'advert':
            art_advert(g, cw, ch, cell['seed'])
        elif kind == 'flag':
            art_flag(g, cw, ch, cell.get('stop', ''), cell.get('lines', []))
        elif kind == 'timetable':
            art_timetable(g, cw, ch)
        else:
            sys.exit(f'build_signs: pane cell {index}: unknown kind {kind}')
        image.paste(g.result(), ((index % columns) * cw, (index // columns) * ch))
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
    panes = stub.get('paneAtlas')
    if not panes:
        sys.exit('build_signs: the stub has no paneAtlas (rebuild it with tools/look/look-stub.mjs)')
    outputs = [(OUT, encode(paint(atlas)), f'{len(atlas["entries"])} faces, {atlas["width"]}x{atlas["height"]} at {atlas["pixelsPerMetre"]:.0f} px/m'),
               (PANES_OUT, encode(paint_panes(panes)), f'{len(panes["cells"])} pane drawings, {panes["columns"] * panes["cellWidth"]}x{panes["rows"] * panes["cellHeight"]}')]
    if args.check:
        drift = False
        for out, data, _ in outputs:
            have = open(out, 'rb').read() if os.path.exists(out) else b''
            same = have == data
            drift |= not same
            print(f'build_signs: {os.path.relpath(out, ROOT)} ' + ('up to date' if same else 'DRIFTS (rerun without --check)'))
        sys.exit(1 if drift else 0)
    for out, data, what in outputs:
        os.makedirs(os.path.dirname(out), exist_ok=True)
        with open(out, 'wb') as f:
            f.write(data)
        print(f'build_signs: {what}, {len(data) / 1e6:.2f} MB sha256 {hashlib.sha256(data).hexdigest()[:12]} -> {os.path.relpath(out, ROOT)}')


if __name__ == '__main__':
    main()
