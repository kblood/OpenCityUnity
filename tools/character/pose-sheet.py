#!/usr/bin/env python3
"""Side-view stick figures of the player's final (post-IK) pose from a FootIK pose trace (PlayMode `pose-trace-*.csv`).

    python tools/character/pose-sheet.py <pose-trace.csv> <out.jpg> --from-z 61.0 [--frames 24] [--fps 30] [--title T]
    python tools/character/pose-sheet.py <pose-trace.csv> <out.jpg> --segment stairs-down

The trace is written every frame (60 fps in PlayMode); frames are picked at --fps from the first frame at or past --from-z
(or the first frame of --segment), drawn against the LocomotionStub course profile from a fixed side camera (the
player's right, so +z runs left to right). Near (right) limbs red, far (left) limbs blue, trunk and head black. Each panel
is labelled with its index, time, foot states (L locked, S planned swing, T step, F free) and each leg's hip-to-ankle
length over the leg length (1 = straight). A strip under the sheet plots the stance legs' lengths over the sequence.
Needs Pillow. This reads the pose; it does not render the character (the player smokes' sequences do that).
"""
import argparse
import csv
import math

from PIL import Image, ImageDraw

# LocomotionStub (Assets/OpenCity/Runtime/Player/LocomotionStub.cs)
SLOPE_UP_START, SLOPE_UP_END, SLOPE_UP_DEG, PLATEAU_END, SLOPE_DOWN_DEG = 36.0, 44.0, 15.0, 48.0, 25.0
STAIRS_START, RISE, RUN, LANDING, STEPS = 56.0, 0.18, 0.28, 3.0, 8
SLOPE_TOP = (SLOPE_UP_END - SLOPE_UP_START) * math.tan(math.radians(SLOPE_UP_DEG))
SLOPE_DOWN_END = PLATEAU_END + SLOPE_TOP / math.tan(math.radians(SLOPE_DOWN_DEG))
STAIRS_TOP_START = STAIRS_START + STEPS * RUN
STAIRS_DOWN_START = STAIRS_TOP_START + LANDING
STAIRS_END = STAIRS_DOWN_START + STEPS * RUN


def height_at(z):
    if SLOPE_UP_START <= z < SLOPE_UP_END:
        return (z - SLOPE_UP_START) * math.tan(math.radians(SLOPE_UP_DEG))
    if SLOPE_UP_END <= z < PLATEAU_END:
        return SLOPE_TOP
    if PLATEAU_END <= z < SLOPE_DOWN_END:
        return SLOPE_TOP - (z - PLATEAU_END) * math.tan(math.radians(SLOPE_DOWN_DEG))
    if STAIRS_START <= z < STAIRS_TOP_START:
        return RISE * (math.floor((z - STAIRS_START) / RUN) + 1)
    if STAIRS_TOP_START <= z < STAIRS_DOWN_START:
        return RISE * STEPS
    if STAIRS_DOWN_START <= z < STAIRS_END:
        return RISE * (STEPS - 1 - math.floor((z - STAIRS_DOWN_START) / RUN))
    return 0.0


TRUNK = [('Hips', 'Spine'), ('Spine', 'Chest'), ('Chest', 'Neck'), ('Neck', 'Head')]
LEG = [('UpperLeg', 'LowerLeg'), ('LowerLeg', 'Foot'), ('Foot', 'Toes')]
ARM = [('UpperArm', 'LowerArm'), ('LowerArm', 'Hand')]


def bone(row, name):
    return float(row[f'{name}.x']), float(row[f'{name}.y']), float(row[f'{name}.z'])


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('trace')
    ap.add_argument('out')
    ap.add_argument('--from-z', type=float, default=None)
    ap.add_argument('--segment', default=None)
    ap.add_argument('--frames', type=int, default=24)
    ap.add_argument('--fps', type=float, default=30.0)
    ap.add_argument('--trace-fps', type=float, default=60.0)
    ap.add_argument('--cols', type=int, default=8)
    ap.add_argument('--title', default=None)
    ap.add_argument('--width', type=float, default=None, help='view width in metres (default: the motion plus margins)')
    a = ap.parse_args()

    rows = list(csv.DictReader(open(a.trace, newline='')))
    start = None
    for i, r in enumerate(rows):
        if a.segment is not None and r['segment'] == a.segment:
            start = i
            break
        if a.from_z is not None and float(r['rootZ']) >= a.from_z:
            start = i
            break
    if start is None:
        raise SystemExit('no frame matches --from-z/--segment')
    every = max(1, round(a.trace_fps / a.fps))
    picked = rows[start:start + every * a.frames:every]

    zs = [bone(r, 'Hips')[2] for r in picked]
    z0, z1 = min(zs), max(zs)
    width = a.width or max(2.4, (z1 - z0) + 1.6)
    zc = (z0 + z1) / 2
    zl, zr = zc - width / 2, zc + width / 2
    ys = [bone(r, n)[1] for r in picked for n in ('Head', 'RightToes', 'LeftToes')]
    yb, yt = min(min(ys), min(height_at(zl + k * 0.01) for k in range(int(width * 100)))) - 0.12, max(ys) + 0.22
    pw = 200
    scale = pw / width
    ph = int((yt - yb) * scale)
    cols = min(a.cols, len(picked))
    nrows = (len(picked) + cols - 1) // cols
    head, strip = 26, 120
    sheet = Image.new('RGB', (cols * pw, nrows * ph + head + strip), (250, 250, 248))
    d = ImageDraw.Draw(sheet)
    title = a.title or f'{a.trace}: {len(picked)} frames at {a.fps:g} fps from z {float(picked[0]["rootZ"]):.2f} (side view, right side near)'
    d.rectangle([0, 0, sheet.width, head], fill=(24, 24, 24))
    d.text((6, 7), title, fill=(235, 235, 235))

    def px(ox, oy, z, y):
        return ox + (z - zl) * scale, oy + (yt - y) * scale

    stance = {'L': [], 'R': []}
    for i, r in enumerate(picked):
        ox, oy = (i % cols) * pw, (i // cols) * ph + head
        d.rectangle([ox, oy, ox + pw - 1, oy + ph - 1], outline=(200, 200, 200))
        # ground
        pts = []
        steps = int(width * 200)
        for k in range(steps + 1):
            z = zl + width * k / steps
            pts.append(px(ox, oy, z, height_at(z)))
        poly = pts + [px(ox, oy, zr, yb), px(ox, oy, zl, yb)]
        d.polygon(poly, fill=(214, 190, 150))
        d.line(pts, fill=(120, 95, 60), width=1)
        # tread edges as small ticks
        for name, side, col in (('Left', 'L', (40, 90, 210)), ('Right', 'R', (210, 50, 40))):
            pass
        far, near = ('Left', (60, 110, 220)), ('Right', (215, 50, 40))
        for side, colour in (far, near):
            for b0, b1 in ARM:
                d.line([px(ox, oy, *bone(r, side + b0)[1:][::-1]), px(ox, oy, *bone(r, side + b1)[1:][::-1])], fill=colour, width=2)
        for b0, b1 in TRUNK:
            d.line([px(ox, oy, *bone(r, b0)[1:][::-1]), px(ox, oy, *bone(r, b1)[1:][::-1])], fill=(20, 20, 20), width=3)
        hx, hy = px(ox, oy, *bone(r, 'Head')[1:][::-1])
        d.ellipse([hx - 6, hy - 9, hx + 6, hy + 3], outline=(20, 20, 20), width=2)
        for side, colour in (far, near):
            d.line([px(ox, oy, *bone(r, 'Hips')[1:][::-1]), px(ox, oy, *bone(r, side + 'UpperLeg')[1:][::-1])], fill=(20, 20, 20), width=2)
            for b0, b1 in LEG:
                d.line([px(ox, oy, *bone(r, side + b0)[1:][::-1]), px(ox, oy, *bone(r, side + b1)[1:][::-1])], fill=colour, width=3)
            kx, ky = px(ox, oy, *bone(r, side + 'LowerLeg')[1:][::-1])
            d.ellipse([kx - 2, ky - 2, kx + 2, ky + 2], fill=colour)
        t = (i * 1000 / a.fps)
        d.rectangle([ox, oy, ox + pw - 1, oy + 14], fill=(0, 0, 0))
        d.text((ox + 3, oy + 2), f'{i:02d} {t:.0f}ms  L{r["L.state"]} {float(r["L.stretch"]):.2f}  R{r["R.state"]} {float(r["R.stretch"]):.2f}', fill=(255, 255, 120))
        for s in ('L', 'R'):
            stance[s].append(float(r[f'{s}.stretch']) if r[f'{s}.state'] == 'L' else None)

    # strip: stance leg length over the sequence, with 0.95 and 1.0 lines
    sy0 = nrows * ph + head + 8
    sx0, sx1 = 40, sheet.width - 10
    lo, hi = 0.6, 1.05
    def sp(i, v):
        return sx0 + (sx1 - sx0) * i / max(1, len(picked) - 1), sy0 + (hi - v) / (hi - lo) * (strip - 20)
    for v, col in ((1.0, (200, 0, 0)), (0.95, (0, 150, 0)), (0.8, (180, 180, 180))):
        d.line([sp(0, v), sp(len(picked) - 1, v)], fill=col, width=1)
        d.text((4, sp(0, v)[1] - 6), f'{v:.2f}', fill=col)
    for s, colour in (('L', (60, 110, 220)), ('R', (215, 50, 40))):
        for i, v in enumerate(stance[s]):
            if v is None:
                continue
            x, y = sp(i, v)
            d.ellipse([x - 3, y - 3, x + 3, y + 3], fill=colour)
    d.text((sx0, sy0 + strip - 18), 'stance legs: hip-to-ankle / leg length (L blue, R red; dots only while pinned)', fill=(60, 60, 60))
    sheet.save(a.out, quality=88)
    print(f'{a.out}: {len(picked)} frames, {sheet.width}x{sheet.height}')


if __name__ == '__main__':
    main()
