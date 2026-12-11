#!/usr/bin/env python3
"""Frame-time plot of look-route streaming walks (walk-frames.csv), one strip per walk, for the U2 evidence sheets.

    python tools/look/walk_plot.py --out docs/evidence/u2/followup3/f3-item7-walk.jpg LABEL=walk-frames.csv ...

Each strip plots every frame's time (ms, clipped at 100) against the walk's x (browser frame), with the 16.7 and 33.3 ms
lines and a tick under every tile load. When the CSV has the player-loop phase columns (follow-up 3 on), the frames over
33 ms are labelled with their slowest phase (with the slowest player-loop system when the CSV names it). --over sets that
limit (the perf lane's 20 ms), --clip the strip's top, and --lines the guide lines.
"""
import argparse
import csv
import sys

from PIL import Image, ImageDraw, ImageFont

W, STRIP, PAD, TOP = 1800, 230, 50, 44
CLIP = 100.0
OVER = 33.3


def font(size):
    for name in ('arial.ttf', 'DejaVuSans.ttf', 'LiberationSans-Regular.ttf'):
        try:
            return ImageFont.truetype(name, size)
        except OSError:
            continue
    return ImageFont.load_default()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--out', required=True)
    ap.add_argument('--title', default='Streaming walk on HIGH: frame time against x')
    ap.add_argument('--over', type=float, default=OVER, help='frames over this many ms are circled and counted')
    ap.add_argument('--clip', type=float, default=CLIP, help='the strip top (ms)')
    ap.add_argument('--lines', default='16.7,33.3', help='guide lines (ms), comma separated')
    ap.add_argument('walks', nargs='+', help='LABEL=path/to/walk-frames.csv')
    a = ap.parse_args()
    over_ms, clip = a.over, a.clip
    guides = [float(v) for v in a.lines.split(',') if v.strip()]
    runs = []
    for w in a.walks:
        label, path = w.split('=', 1)
        with open(path, newline='') as fh:
            rows = list(csv.DictReader(fh))
        runs.append((label, rows))
    xs = [float(r['x']) for _, rows in runs for r in rows]
    x0, x1 = min(xs), max(xs)
    f, fs, ft = font(18), font(15), font(22)
    img = Image.new('RGB', (W, TOP + len(runs) * (STRIP + 54)), (14, 14, 14))
    d = ImageDraw.Draw(img)
    d.text((12, 10), a.title, fill=(255, 255, 255), font=ft)
    phases = ['init_ms', 'early_ms', 'fixed_ms', 'pre_ms', 'update_ms', 'prelate_ms', 'postlate_ms']
    for i, (label, rows) in enumerate(runs):
        top = TOP + i * (STRIP + 54) + 26
        left, right = PAD, W - 20
        def px(x):
            return left + (x - x0) / max(x1 - x0, 1e-6) * (right - left)
        def py(ms):
            return top + STRIP - min(ms, clip) / clip * STRIP
        d.rectangle((left, top, right, top + STRIP), outline=(70, 70, 70))
        for ms in guides:
            colour = (140, 60, 60) if ms >= over_ms else (60, 90, 60)
            d.line((left, py(ms), right, py(ms)), fill=colour)
            d.text((4, py(ms) - 9), f'{ms:g}', fill=colour, font=fs)
        times = [float(r['frame_ms']) for r in rows]
        over = sum(1 for t in times if t > over_ms)
        worst = max(times) if times else 0
        srt = sorted(times)
        p99 = srt[int(0.99 * (len(srt) - 1))] if srt else 0
        d.text((left, top - 24), f'{label}: {len(times)} frames, p99 {p99:.1f} ms, max {worst:.1f} ms, {over} over {over_ms:g} ms',
               fill=(230, 230, 230), font=f)
        prev = None
        for r in rows:
            x, ms = float(r['x']), float(r['frame_ms'])
            p = (px(x), py(ms))
            if prev:
                d.line((prev, p), fill=(120, 180, 240))
            prev = p
            if int(r.get('tile_loads') or 0) > 0:
                d.line((p[0], top + STRIP, p[0], top + STRIP - 10), fill=(240, 200, 80), width=2)
            if ms > over_ms:
                d.ellipse((p[0] - 4, p[1] - 4, p[0] + 4, p[1] + 4), outline=(250, 90, 90), width=2)
                if r.get('worst_system'):
                    d.text((p[0] + 6, max(top, p[1] - 8)), f"x {x:.0f}: {ms:.0f} ms ({r['worst_system']} {float(r['worst_system_ms']):.0f})",
                           fill=(250, 140, 140), font=fs)
                elif all(k in r for k in phases):
                    worst_phase = max(phases, key=lambda k: float(r[k]))
                    d.text((p[0] + 6, max(top, p[1] - 8)), f'x {x:.0f}: {ms:.0f} ms ({worst_phase[:-3]} {float(r[worst_phase]):.0f})',
                           fill=(250, 140, 140), font=fs)
        d.text((left, top + STRIP + 2), f'x {x0:.0f}', fill=(150, 150, 150), font=fs)
        d.text((right - 60, top + STRIP + 2), f'x {x1:.0f}', fill=(150, 150, 150), font=fs)
    img.save(a.out, quality=88)
    print('walk_plot:', a.out, img.size)
    return 0


if __name__ == '__main__':
    sys.exit(main())
