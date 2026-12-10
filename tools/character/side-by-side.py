"""Side-by-side sheet, browser | Unity, one row per pose, for one tier (U7a city walk).

usage: python tools/character/side-by-side.py <browser dir> <unity dir> <tier> <out.jpg> [--width 720] [--crop 0.7] [--names a,b,c]

Browser files are <tier>-<name>.png (tools/character/browser-walk-shots.mjs), Unity files <tier>-<name>.png (the
player-city smoke's shots, --shot <tier>). Both are cropped to the centre --crop of their width and the matching height
(the chase camera keeps the player there), scaled to --width and labelled with the pose. A missing shot leaves its cell grey.
"""
import argparse
import os
from PIL import Image, ImageDraw

NAMES = ['idle', 'walk-1', 'walk-2', 'walk-3', 'kerb-down', 'crossing', 'kerb-up', 'sprint-1', 'sprint-2', 'sprint-3', 'stop',
         'stop-settled', 'turn-180', 'turn-settled', 'plaza-idle', 'plaza-walk', 'plaza-stop', 'plaza-settled']

ap = argparse.ArgumentParser()
ap.add_argument('browser')
ap.add_argument('unity')
ap.add_argument('tier')
ap.add_argument('out')
ap.add_argument('--width', type=int, default=720)
ap.add_argument('--crop', type=float, default=0.7)
ap.add_argument('--names', default=','.join(NAMES))
a = ap.parse_args()

W = a.width
H = round(W * 9 / 16)
LABEL = 20


def cell(path):
    if not os.path.exists(path):
        return None
    im = Image.open(path).convert('RGB')
    w = im.width * a.crop
    h = w * 9 / 16
    cx, cy = im.width / 2, im.height / 2
    box = (round(cx - w / 2), round(cy - h / 2), round(cx + w / 2), round(cy + h / 2))
    return im.crop(box).resize((W, H), Image.LANCZOS)


rows = []
for name in a.names.split(','):
    b = cell(os.path.join(a.browser, f'{a.tier}-{name}.png'))
    u = cell(os.path.join(a.unity, f'{a.tier}-{name}.png'))
    if b is None and u is None:
        continue
    row = Image.new('RGB', (W * 2 + 6, H + LABEL), (24, 24, 24))
    for k, (im, who) in enumerate(((b, 'browser'), (u, 'unity'))):
        x = k * (W + 6)
        if im is None:
            ImageDraw.Draw(row).rectangle((x, LABEL, x + W - 1, LABEL + H - 1), fill=(90, 90, 90))
        else:
            row.paste(im, (x, LABEL))
        ImageDraw.Draw(row).text((x + 6, 4), f'{who} {a.tier} {name}', fill=(255, 255, 255))
    rows.append(row)
if not rows:
    raise SystemExit('no shots found')
sheet = Image.new('RGB', (rows[0].width, sum(r.height for r in rows)), (0, 0, 0))
y = 0
for r in rows:
    sheet.paste(r, (0, y))
    y += r.height
os.makedirs(os.path.dirname(os.path.abspath(a.out)), exist_ok=True)
sheet.save(a.out, quality=84)
print('wrote', a.out, sheet.size)
