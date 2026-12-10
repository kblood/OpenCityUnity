#!/usr/bin/env python3
"""Contact sheet of a player-walk frame sequence (SHOT-seq-NAME-NN.png, PlayerRoute.Sequence).

    python tools/character/sequence-sheet.py <smoke out dir> <shot base> <sequence name> <out.jpg> [--cols 8] [--scale 0.5]

Frames are laid out left to right, top to bottom, each labelled with its index and its time at 30 fps.
Needs Pillow.
"""
import argparse
import glob
import os
import re

from PIL import Image, ImageDraw


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('dir')
    ap.add_argument('shot')
    ap.add_argument('name')
    ap.add_argument('out')
    ap.add_argument('--cols', type=int, default=8)
    ap.add_argument('--scale', type=float, default=0.5)
    ap.add_argument('--fps', type=float, default=30.0)
    ap.add_argument('--title', default=None)
    a = ap.parse_args()
    pattern = os.path.join(a.dir, f'{a.shot}-seq-{a.name}-*.png')
    files = sorted(glob.glob(pattern), key=lambda f: int(re.search(r'-(\d+)\.png$', f).group(1)))
    if not files:
        raise SystemExit(f'no frames match {pattern}')
    frames = [Image.open(f).convert('RGB') for f in files]
    w, h = int(frames[0].width * a.scale), int(frames[0].height * a.scale)
    cols = min(a.cols, len(frames))
    rows = (len(frames) + cols - 1) // cols
    head = 28
    sheet = Image.new('RGB', (cols * w, rows * h + head), (24, 24, 24))
    d = ImageDraw.Draw(sheet)
    d.text((8, 8), a.title or f'{a.shot} {a.name}: {len(frames)} consecutive frames at {a.fps:g} fps (fixed side camera)', fill=(235, 235, 235))
    for i, im in enumerate(frames):
        x, y = (i % cols) * w, (i // cols) * h + head
        sheet.paste(im.resize((w, h), Image.LANCZOS), (x, y))
        label = f'{i:02d}  {i * 1000 / a.fps:.0f} ms'
        d.rectangle([x, y, x + 92, y + 16], fill=(0, 0, 0))
        d.text((x + 4, y + 2), label, fill=(255, 255, 120))
    os.makedirs(os.path.dirname(os.path.abspath(a.out)), exist_ok=True)
    sheet.save(a.out, quality=85)
    print(f'{a.out}: {len(frames)} frames, {sheet.width}x{sheet.height}')


if __name__ == '__main__':
    main()
