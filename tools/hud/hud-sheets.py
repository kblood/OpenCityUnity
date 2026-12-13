"""U8: side-by-side sheets, one per tier: Unity HUD shot (left) against the browser's (right), one row per state.
usage: python tools/hud/hud-sheets.py <unity smoke dir root> <browser shots dir> <out dir>"""
import sys, os
from PIL import Image, ImageDraw
smoke, browser, out = sys.argv[1:4]
# (Unity shot name, browser shot name)
states = [('hud-02-prompt', 'hud-02-prompt'), ('hud-04-objective-drop', 'hud-04-objective-drop'), ('hud-06-halfway', 'hud-06-halfway'), ('hud-08-passed', 'hud-08-passed')]
W = 800
for tier in ('high', 'medium', 'low', 'minimal'):
    rows = []
    for u, b in states:
        a = Image.open(os.path.join(smoke, f'mission-{tier}', u + '.png')).convert('RGB')
        bp = os.path.join(browser, f'{tier}-{b}.png')
        if not os.path.exists(bp): bp = bp[:-4] + '.jpg'
        c = Image.open(bp).convert('RGB')
        a = a.resize((W, int(a.height * W / a.width))); c = c.resize((W, int(c.height * W / c.width)))
        h = max(a.height, c.height)
        row = Image.new('RGB', (W * 2 + 6, h + 22), (20, 24, 28))
        row.paste(a, (0, 22)); row.paste(c, (W + 6, 22))
        d = ImageDraw.Draw(row); d.text((6, 5), f'Unity {tier.upper()}  {u}', fill=(255, 220, 140)); d.text((W + 12, 5), f'Browser {tier.upper()}  {b}', fill=(160, 220, 255))
        rows.append(row)
    sheet = Image.new('RGB', (rows[0].width, sum(r.height for r in rows)))
    y = 0
    for r in rows: sheet.paste(r, (0, y)); y += r.height
    sheet.save(os.path.join(out, f'compare-{tier}.jpg'), quality=82)
    print(tier, sheet.size)
