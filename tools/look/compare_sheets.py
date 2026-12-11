#!/usr/bin/env python3
"""Comparison sheets for the U2 follow-ups: browser | before | after, one row per shot (docs/evidence/u2/followup, and
followup2, followup3 and followup4 for the f2-*, f3-* and f4-* sheets).

    python tools/look/compare_sheets.py --browser-day DIR --browser-night DIR --before-day DIR --before-night DIR \
        --after-day DIR --after-night DIR [--before-wide-day FILE] [--before-wide-night FILE] --out docs/evidence/u2/followup

Each DIR holds the HIGH shots as high-<anchor>.png (the Unity look route's names, and OpenCity scripts/u2-anchor-shots.mjs's).
A DIR may be a comma list, searched in order, and a tier's shots may sit in DIR/<tier>/ (a smoke run's output root): a
row may name a tier (follow-up 3's rows do; the default is HIGH), found as <tier>-<anchor>.png.
A row may crop all three pictures to the same rectangle (fractions of the frame), to zoom on one window. Pictures of
different sizes (the browser shoots 1920x1080, the player 2560x1440) are scaled to one panel width: the frames share the
camera, so the crops line up.
"""
import argparse
import os
import sys

from PIL import Image, ImageDraw, ImageFont

PANEL = 760          # panel width (px)
LABEL = 26           # label strip height (px)
GAP = 6

# Sheet name -> (title, rows); a row is (anchor, day|night, crop or None, note[, tier]).
SHEETS = {
    'item1-shop-glass': ('1. Shop glass and interiors by business hours', [
        ('plaza-centre', 'night', None, 'hour 0'),
        ('plaza-centre', 'day', None, 'hour 12'),
        ('police-station', 'night', None, 'hour 0'),
    ]),
    'item2-market-window': ('2. Wren Corner Market window at night', [
        ('plaza-centre', 'night', (0.12, 0.12, 0.66, 0.50), 'hour 0, window crop'),
        ('plaza-centre', 'night', None, 'hour 0'),
    ]),
    'item3-garage-stair': ('3. garage-ledger stair core', [
        ('garage-ledger', 'day', None, 'hour 12'),
        ('garage-ledger', 'day', (0.36, 0.22, 0.62, 0.72), 'hour 12, stair door crop'),
        ('garage-ledger', 'night', None, 'hour 0'),
    ]),
    'item4-police-sign': ('4. police-station sign panel', [
        ('police-station', 'day', None, 'hour 12'),
        ('police-station', 'night', None, 'hour 0'),
    ]),
    'item5-shelter-panes': ('5. Bus shelter panes', [
        ('bus-stop-2', 'night', None, 'hour 0'),
        ('bus-stop-2', 'day', None, 'hour 12'),
        ('bus-stop-2', 'night', (0.36, 0.30, 0.72, 0.66), 'hour 0, shelter crop'),
    ]),
    'item6-light-pools': ('6. Forecourt light pools', [
        ('plaza-centre', 'night', (0.08, 0.30, 0.56, 0.64), 'hour 0, storefront pavement crop'),
        ('garage-ledger', 'night', None, 'hour 0, deck pools'),
        ('bus-stop-2', 'night', None, 'hour 0, tower forecourt pool'),
    ]),
    'item8-context-ring': ('8. The core next to the context ring', [
        ('wide', 'day', None, 'hour 12'),
        ('wide', 'night', None, 'hour 0'),
    ]),
    # Follow-up 2 (docs/evidence/u2/followup2; --only f2-...).
    'f2-item1-ring-buildings': ('F2-1. Context-ring buildings', [
        ('wide', 'day', None, 'hour 12'),
        ('wide', 'day', (0.0, 0.3, 0.5, 0.75), 'hour 12, ring crop'),
    ]),
    'f2-item2-horizon': ('F2-2. Sea, coastline and the far horizon (wide anchor)', [
        ('wide', 'day', None, 'hour 12'),
        ('wide', 'day', (0.0, 0.24, 0.62, 0.56), 'hour 12, sea and islands crop'),
        ('wide', 'night', None, 'hour 0'),
        ('wide', 'night', (0.0, 0.24, 0.62, 0.56), 'hour 0, horizon lights crop'),
    ]),
    'f2-item3-lamp-pools': ('F2-3. Street lamp pools at night', [
        ('downtown-street', 'night', None, 'hour 0'),
        ('bus-stop-2', 'night', None, 'hour 0'),
        ('wide', 'night', (0.0, 0.5, 0.7, 1.0), 'hour 0, pools crop'),
    ]),
    'f2-item4-tune': ('F2-4. Night ground, plaza windows, fridge row, police glass', [
        ('plaza-centre', 'night', None, 'hour 0, wet ground and upper windows'),
        ('plaza-centre', 'night', (0.18, 0.22, 0.54, 0.5), 'hour 0, fridge row crop'),
        ('police-station', 'day', None, 'hour 12'),
    ]),
    'f2-item5-baked-dressing': ('F2-5. Dressing baked into the tile scenes (same look)', [
        ('downtown-street', 'day', None, 'hour 12'),
        ('garage-ledger', 'night', None, 'hour 0'),
    ]),
    'f2-item6-clouds': ("F2-6. Clouds by the weather kit's cloud cover", [
        ('wide', 'day', (0.0, 0.0, 1.0, 0.42), 'hour 12 clear, sky crop'),
        ('wide', 'night', (0.0, 0.0, 1.0, 0.42), 'hour 0 rain, sky crop'),
        ('downtown-street', 'night', None, 'hour 0 rain'),
    ]),
    # Follow-up 3 (docs/evidence/u2/followup3; --only f3-...). Night shots are hour 0 in rain (--night 1 --wet 1).
    'f3-item1-lamp-pools': ('F3-1. Street-level lamp pools (fixture-yard), night in rain', [
        ('fixture-yard', 'night', None, 'hour 0', 'high'),
        ('fixture-yard', 'night', (0.0, 0.55, 1.0, 1.0), 'hour 0, pool crop', 'high'),
        ('wide', 'night', (0.0, 0.5, 0.7, 1.0), 'hour 0, wide pools crop', 'high'),
        ('fixture-yard', 'night', None, 'hour 0', 'medium'),
        ('fixture-yard', 'night', None, 'hour 0', 'low'),
        ('fixture-yard', 'night', None, 'hour 0', 'minimal'),
    ]),
    'f3-item2-pavement': ('F3-2. Clean pale paving (no grit by default)', [
        ('downtown-street', 'day', None, 'hour 12', 'high'),
        ('plaza-centre', 'day', (0.0, 0.55, 1.0, 1.0), 'hour 12, paving crop', 'high'),
        ('fixture-yard', 'day', None, 'hour 12', 'high'),
        ('plaza-centre', 'night', (0.0, 0.55, 1.0, 1.0), 'hour 0 rain, wet paving crop', 'high'),
        ('downtown-street', 'day', None, 'hour 12', 'medium'),
        ('downtown-street', 'day', None, 'hour 12', 'low'),
        ('downtown-street', 'day', None, 'hour 12', 'minimal'),
    ]),
    'f3-item3-rain': ('F3-3. Rain streaks (weather kit budget per tier; none on MINIMAL)', [
        ('downtown-street', 'night', None, 'hour 0 rain', 'high'),
        ('fixture-yard', 'night', (0.0, 0.0, 0.6, 0.6), 'hour 0 rain, streak crop', 'high'),
        ('downtown-street', 'night', None, 'hour 0 rain', 'medium'),
        ('downtown-street', 'night', None, 'hour 0 rain', 'low'),
        ('downtown-street', 'night', None, 'hour 0 rain', 'minimal'),
    ]),
    'f3-item4-light-levels': ('F3-4. House pools, forecourt pools, fuel canopy, island tower at night', [
        ('wide', 'night', None, 'hour 0', 'high'),
        ('wide', 'night', (0.0, 0.45, 0.55, 0.8), 'hour 0, house pools crop', 'high'),
        ('wide', 'night', (0.45, 0.55, 0.95, 1.0), 'hour 0, fuel canopy crop', 'high'),
        ('wide', 'night', (0.0, 0.25, 0.6, 0.5), 'hour 0, horizon towers crop', 'high'),
        ('garage-ledger', 'night', None, 'hour 0, forecourt and deck pools', 'high'),
        ('bus-stop-2', 'night', None, 'hour 0, tower forecourt pool', 'high'),
        ('wide', 'night', None, 'hour 0', 'medium'),
        ('wide', 'night', None, 'hour 0', 'low'),
    ]),
    'f3-item5-police-day': ('F3-5. Police station glass and interior by day', [
        ('police-station', 'day', None, 'hour 12', 'high'),
        ('police-station', 'day', (0.15, 0.1, 0.85, 0.75), 'hour 12, glass crop', 'high'),
        ('police-station', 'day', None, 'hour 12', 'medium'),
        ('police-station', 'day', None, 'hour 12', 'low'),
        ('police-station', 'day', None, 'hour 12', 'minimal'),
    ]),
    'f3-item6-minimal-sky': ('F3-6. MINIMAL night sky', [
        ('wide', 'night', None, 'hour 0 rain', 'minimal'),
        ('downtown-street', 'night', None, 'hour 0 rain', 'minimal'),
        ('plaza-centre', 'night', None, 'hour 0 rain', 'minimal'),
        ('wide', 'night', None, 'hour 0 rain (HIGH for reference)', 'high'),
    ]),
    # Follow-up 4 (docs/evidence/u2/followup4; --only f4-...). Night shots are hour 0 in rain (--night 1 --wet 1).
    'f4-item1-pools': ('F4-1. Street pools: bus-stop-2 sidewalk and fixture-yard, night in rain', [
        ('bus-stop-2', 'night', None, 'hour 0', 'high'),
        ('bus-stop-2', 'night', None, 'hour 0', 'medium'),
        ('bus-stop-2', 'night', None, 'hour 0', 'low'),
        ('bus-stop-2', 'night', None, 'hour 0', 'minimal'),
        ('fixture-yard', 'night', None, 'hour 0', 'high'),
        ('fixture-yard', 'night', None, 'hour 0', 'medium'),
        ('fixture-yard', 'night', None, 'hour 0', 'low'),
        ('fixture-yard', 'night', None, 'hour 0', 'minimal'),
        ('wide', 'night', (0.0, 0.5, 0.7, 1.0), 'hour 0, wide pools crop', 'minimal'),
    ]),
    'f4-item2-police-day': ('F4-2. Police station by day: sky-blue interior, neutral glass, open door', [
        ('police-station', 'day', None, 'hour 12', 'high'),
        ('police-station', 'day', (0.3, 0.3, 0.58, 0.95), 'hour 12, doorway crop', 'high'),
        ('police-station', 'day', None, 'hour 12', 'medium'),
        ('police-station', 'day', None, 'hour 12', 'low'),
        ('police-station', 'day', None, 'hour 12', 'minimal'),
    ]),
    'f4-item3-night-sky': ('F4-3. Rainy night clouds and horizon (night fog)', [
        ('wide', 'night', (0.0, 0.0, 1.0, 0.5), 'hour 0 rain, sky crop', 'high'),
        ('wide', 'night', (0.0, 0.0, 1.0, 0.5), 'hour 0 rain, sky crop', 'medium'),
        ('wide', 'night', (0.0, 0.0, 1.0, 0.5), 'hour 0 rain, sky crop', 'low'),
        ('wide', 'night', (0.0, 0.0, 1.0, 0.5), 'hour 0 rain, sky crop', 'minimal'),
    ]),
    'f4-item4-paving': ('F4-4. Downtown paving: plain, no joints, no grit (the browser\'s sidewalks stay plain)', [
        ('downtown-street', 'day', None, 'hour 12', 'high'),
        ('downtown-street', 'day', (0.55, 0.7, 1.0, 1.0), 'hour 12, plain paving crop', 'high'),
        ('downtown-street', 'day', None, 'hour 12', 'medium'),
        ('downtown-street', 'day', None, 'hour 12', 'low'),
        ('downtown-street', 'day', None, 'hour 12', 'minimal'),
    ]),
    'f4-item6-rain': ('F4-6. Rain streaks from the GameSystems weather kit (PrecipitationLayer; none on MINIMAL)', [
        ('downtown-street', 'night', None, 'hour 0 rain', 'high'),
        ('fixture-yard', 'night', (0.0, 0.0, 0.6, 0.6), 'hour 0 rain, streak crop', 'high'),
        ('downtown-street', 'night', None, 'hour 0 rain', 'medium'),
        ('downtown-street', 'night', None, 'hour 0 rain', 'low'),
        ('downtown-street', 'night', None, 'hour 0 rain', 'minimal'),
    ]),
}


def find(dirs, tier, anchor):
    """The first <tier>-<anchor>.png in a comma list of directories (or in their <tier>/ folder); the first guess when none."""
    name = f'{tier}-{anchor}.png'
    guesses = []
    for d in dirs.split(','):
        for p in (os.path.join(d, name), os.path.join(d, tier, name)):
            if os.path.exists(p):
                return p
            guesses.append(p)
    return guesses[0]


def font(size):
    for name in ('arial.ttf', 'DejaVuSans.ttf', 'LiberationSans-Regular.ttf'):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            continue
    return ImageFont.load_default()


def panel(path, crop, label, f):
    """One picture scaled to PANEL wide (16:9) under a label strip; a grey placeholder when the file is missing."""
    height = PANEL * 9 // 16
    tile = Image.new('RGB', (PANEL, height + LABEL), (24, 24, 24))
    draw = ImageDraw.Draw(tile)
    if path and os.path.exists(path):
        img = Image.open(path).convert('RGB')
        if crop:
            w, h = img.size
            img = img.crop((int(crop[0] * w), int(crop[1] * h), int(crop[2] * w), int(crop[3] * h)))
        img.thumbnail((PANEL, height), Image.LANCZOS)
        tile.paste(img, ((PANEL - img.width) // 2, LABEL + (height - img.height) // 2))
    else:
        draw.text((12, LABEL + height // 2 - 10), 'missing: ' + str(path), fill=(200, 80, 80), font=f)
    draw.text((8, 4), label, fill=(235, 235, 235), font=f)
    return tile


def main():
    ap = argparse.ArgumentParser()
    for side in ('browser', 'before', 'after'):
        for light in ('day', 'night'):
            ap.add_argument(f'--{side}-{light}', required=True)
    ap.add_argument('--before-wide-day')
    ap.add_argument('--before-wide-night')
    ap.add_argument('--out', required=True)
    ap.add_argument('--only', help='comma-separated sheet names')
    a = ap.parse_args()
    os.makedirs(a.out, exist_ok=True)
    f, ft = font(17), font(22)
    names = a.only.split(',') if a.only else list(SHEETS)
    for name in names:
        title, rows = SHEETS[name]
        tiles = []
        for row in rows:
            anchor, light, crop, note = row[:4]
            tier = row[4] if len(row) > 4 else 'high'
            def path(side):
                if anchor == 'wide' and side == 'before' and tier == 'high':
                    explicit = getattr(a, f'before_wide_{light}')
                    if explicit:
                        return explicit
                return find(getattr(a, f'{side}_{light}'), tier, anchor)
            t = '' if len(row) <= 4 else tier.upper() + ' '
            labels = {'browser': f'browser {t}{anchor} {note}', 'before': f'Unity before {t}{anchor} {note}',
                      'after': f'Unity after {t}{anchor} {note}'}
            tiles.append([panel(path(s), crop, labels[s], f) for s in ('browser', 'before', 'after')])
        th = tiles[0][0].height
        sheet = Image.new('RGB', (3 * PANEL + 2 * GAP, 40 + len(tiles) * (th + GAP)), (12, 12, 12))
        tiers = 'HIGH' if all(len(r) <= 4 or r[4] == 'high' for r in rows) else 'tier per row'
        ImageDraw.Draw(sheet).text((10, 8), title + f'  ({tiers}; browser | before | after)', fill=(255, 255, 255), font=ft)
        for r, row in enumerate(tiles):
            for c, t in enumerate(row):
                sheet.paste(t, (c * (PANEL + GAP), 40 + r * (th + GAP)))
        out = os.path.join(a.out, name + '.jpg')
        sheet.save(out, quality=86)
        print('compare_sheets:', out, sheet.size)
    return 0


if __name__ == '__main__':
    sys.exit(main())
