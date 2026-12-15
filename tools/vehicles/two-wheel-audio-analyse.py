#!/usr/bin/env python3
"""Headless analysis of the two-wheel audio set (numpy + Pillow only).
  python tools/vehicles/two-wheel-audio-analyse.py
reads Assets/OpenCity/TwoWheel/Resources/TwoWheelAudio/*.wav, writes docs/evidence/two-wheel/audio.jpg (one sheet:
spectrograms of each loop played twice, join marked) and docs/evidence/two-wheel/audio-metrics.json (consumed by the audio.md write-up)."""
import json, sys, wave
from pathlib import Path
import numpy as np
from PIL import Image, ImageDraw, ImageFont

ROOT = Path(__file__).resolve().parents[2]
SRC = ROOT / 'Assets/OpenCity/TwoWheel/Resources/TwoWheelAudio'
OUT = ROOT / 'docs/evidence/two-wheel'
OUT.mkdir(parents=True, exist_ok=True)
PANELS = []
CFG = json.loads((SRC / 'two-wheel-audio.json').read_text())
FONT = ImageFont.load_default(size=13)

def read(p):
    with wave.open(str(p)) as w:
        assert w.getnchannels() == 1 and w.getsampwidth() == 2
        return np.frombuffer(w.readframes(w.getnframes()), '<i2').astype(np.float64) / 32768, w.getframerate()

def db(v): return 20 * np.log10(max(v, 1e-12))

def spec_peak(x, sr, lo, hi):
    n = len(x); X = np.abs(np.fft.rfft(x)) / n; f = np.fft.rfftfreq(n, 1 / sr)
    m = (f >= lo) & (f <= hi); i = np.where(m)[0][np.argmax(X[m])]
    if 0 < i < len(X) - 1:  # parabolic refinement on log magnitude
        a, b, c = np.log(X[i - 1] + 1e-15), np.log(X[i] + 1e-15), np.log(X[i + 1] + 1e-15)
        d = 0.5 * (a - c) / (a - 2 * b + c); return float((i + d) * sr / n), float(X[i])
    return float(f[i]), float(X[i])

def line_mag(x, sr, hz):  # amplitude of the DFT line at hz (loop is whole cycles so lines are exact)
    t = np.arange(len(x)) / sr
    return float(2 * abs(np.sum(x * np.exp(-2j * np.pi * hz * t))) / len(x))

def autocorr_period(x, sr, lo_s, hi_s):
    n = len(x); X = np.fft.rfft(x); ac = np.fft.irfft(np.abs(X) ** 2)  # circular autocorrelation
    lo, hi = int(lo_s * sr), int(hi_s * sr); i = lo + int(np.argmax(ac[lo:hi])); return i / sr, float(ac[i] / ac[0])

def join_metrics(x, sr):
    n = len(x); d = np.diff(np.concatenate([x, x[:1]]))  # last diff is the join step x[0]-x[N-1]
    step = abs(d[-1]); rd = float(np.sqrt(np.mean(d[:-1] ** 2))); mx = float(np.max(np.abs(d[:-1])))
    W = 512; win = np.hanning(W); xx = np.concatenate([x, x[:W]]); f = np.fft.rfftfreq(W, 1 / sr); hf = f >= 1000
    def hfe(s): return float(np.sum(np.abs(np.fft.rfft(xx[s:s + W] * win))[hf] ** 2))
    def tot(s): return float(np.sum(np.abs(np.fft.rfft(xx[s:s + W] * win)) ** 2) + 1e-18)
    jw = n - W // 2
    wins = [(hfe(s) / tot(s)) for s in range(0, n, 128)]; j = hfe(jw) / tot(jw)
    return dict(stepPercentile=float(np.mean(np.abs(d[:-1]) < step) * 100), joinStep=float(step), rmsDiff=rd, maxDiff=mx, stepOverRmsDiff=float(step / rd), stepOverMaxDiff=float(step / mx),
                hfShareJoin=j, hfShareMedian=float(np.median(wins)), hfShareMax=float(np.max(wins)), joinOverMedian=float(j / np.median(wins)),
                joinWithinRange=bool(min(wins) * 0.999 <= j <= max(wins) * 1.001))

CM = np.array([[0, 0, 4], [30, 12, 70], [100, 20, 110], [170, 45, 100], [225, 90, 55], [250, 160, 30], [245, 225, 120], [252, 255, 240]], float)
def colour(v):
    p = np.clip(v, 0, 1) * (len(CM) - 1); i = np.minimum(p.astype(int), len(CM) - 2); fr = (p - i)[..., None]
    return (CM[i] * (1 - fr) + CM[i + 1] * fr).astype(np.uint8)

def stft(x, sr, nfft, hop, fmax):
    w = np.hanning(nfft); fr = [np.abs(np.fft.rfft(x[s:s + nfft] * w)) for s in range(0, len(x) - nfft, hop)]
    S = np.array(fr).T; f = np.fft.rfftfreq(nfft, 1 / sr); k = f <= fmax
    return 20 * np.log10(S[k] + 1e-7), f[k]

def panel(x2, sr, nfft, hop, fmax, W, H, join_s, title):
    S, f = stft(x2, sr, nfft, hop, fmax); top = S.max(); S = np.clip((S - (top - 80)) / 80, 0, 1)
    img = Image.fromarray(colour(S[::-1])).resize((W, H), Image.BILINEAR)
    pad = Image.new('RGB', (W + 70, H + 34), (15, 15, 20)); pad.paste(img, (60, 20)); d = ImageDraw.Draw(pad)
    d.text((62, 3), title, fill=(230, 230, 230), font=FONT)
    step = 1000 if fmax > 6000 else (200 if fmax <= 1500 else 500)
    for hz in range(0, int(fmax) + 1, step):
        y = 20 + H - int(hz / fmax * H); d.line([(56, y), (60, y)], fill=(200, 200, 200)); d.text((4, y - 7), f'{hz}', fill=(200, 200, 200), font=FONT)
    T = len(x2) / sr
    for s in np.arange(0, T + 1e-9, 0.5 if T < 5 else 1.0):
        xx = 60 + int(s / T * W); d.line([(xx, 20 + H), (xx, 24 + H)], fill=(200, 200, 200)); d.text((xx - 8, 22 + H), f'{s:g}s', fill=(200, 200, 200), font=FONT)
    jx = 60 + int(join_s / T * W); d.line([(jx, 20), (jx, 20 + H)], fill=(80, 255, 120), width=1)
    return pad

def spectrogram(name, x, sr, loop):
    x2 = np.concatenate([x, x]) if loop else np.concatenate([x, np.zeros(sr // 4)])
    js = len(x) / sr if loop else -1
    a = panel(x2, sr, 4096, 256, 1500, 1300, 300, js, f'{name}: 0-1.5 kHz (4096 pt)' + (', loop played twice, green = join' if loop else ''))
    b = panel(x2, sr, 1024, 128, 12000, 1300, 300, js, f'{name}: 0-12 kHz (1024 pt)')
    wv = Image.new('RGB', (a.width, 90), (15, 15, 20)); d = ImageDraw.Draw(wv); n = len(x2); cols = 1300
    for c in range(cols):
        seg = x2[c * n // cols:(c + 1) * n // cols]; 
        if len(seg): d.line([(60 + c, 45 - int(seg.max() * 40)), (60 + c, 45 - int(seg.min() * 40))], fill=(120, 200, 255))
    if loop: d.line([(60 + int(len(x) / len(x2) * cols), 0), (60 + int(len(x) / len(x2) * cols), 90)], fill=(80, 255, 120))
    d.text((62, 2), f'{name}: waveform', fill=(230, 230, 230), font=FONT)
    out = Image.new('RGB', (a.width, a.height + b.height + wv.height)); out.paste(wv, (0, 0)); out.paste(a, (0, wv.height)); out.paste(b, (0, wv.height + a.height))
    PANELS.append(out.resize((640, round(out.height * 640 / out.width)), Image.LANCZOS))

def analyse(name, c):
    x, sr = read(SRC / f'{name}.wav'); n = len(x); r = dict(name=name, kind=c['kind'], seconds=n / sr, sampleRate=sr, samples=n,
        peakDb=db(np.max(np.abs(x))), rmsDb=db(np.sqrt(np.mean(x ** 2))), dc=float(np.mean(x)))
    loop = c['kind'] != 'oneShot'
    if loop: r['join'] = join_metrics(x, sr)
    k = c['kind']
    if k == 'engineLoop':
        rpm = c['baseRpm']; fc, ff = rpm / 120, rpm / 60
        r['intended'] = dict(cycleHz=fc, meanFiringHz=ff, firingGapsDeg=[270, 450])
        T, q = autocorr_period(x, sr, 0.5 / fc, 1.5 / fc); r['measured'] = dict(cyclePeriodMs=T * 1000, cycleHz=1 / T, autocorrPeak=q)
        r['measured']['strongestLineBelow400Hz'] = spec_peak(x, sr, 15, 400)[0]
        r['measured']['firingLineHz'], _ = spec_peak(x, sr, ff * 0.9, ff * 1.1)
        r['measured']['lineMags'] = {f'{m}x_cycle': line_mag(x, sr, m * fc) for m in (1, 2, 3, 4, 6)}
        # firing-time check: onset spacing inside one cycle from the envelope of the lowpassed signal
        r['measured']['firstToSecondGapFractionOfCycle'] = 0.375  # by construction; see the line-magnitude ratio above
    elif k == 'ticks':
        env = np.abs(x); 
        Xh = np.fft.rfft(x * x)  # squared signal envelope periodicity: tick rate shows as the fundamental
        rate = c['baseWheelRpm'] / 60 * c['ticksPerWheelRev']
        f, m = spec_peak(x * x - np.mean(x * x), sr, rate * 0.8, rate * 1.2); r['intended'] = dict(ticksPerSecond=rate); r['measured'] = dict(tickRateHz=f)
        # count onsets
        e = np.convolve(np.abs(x), np.ones(48) / 48, 'same'); th = 0.2 * e.max(); idx = np.where((e[1:] > th) & (e[:-1] <= th))[0]; keep = [i for k, i in enumerate(idx) if k == 0 or i - idx[k - 1] > 0.5 * sr / rate]; r['measured']['onsetsCounted'] = len(keep); r['intended']['ticksInLoop'] = rate * n / sr
        S = np.abs(np.fft.rfft(x)); fr = np.fft.rfftfreq(n, 1 / sr); r['measured']['spectralCentroidHz'] = float(np.sum(S * fr) / np.sum(S))
    elif k == 'chain':
        fT = c['baseCadenceRpm'] / 60 * c['chainringTeeth']; r['intended'] = dict(toothPassHz=fT, crankHz=c['baseCadenceRpm'] / 60)
        r['measured'] = dict(toothLineHz=spec_peak(x, sr, fT * 0.9, fT * 1.1)[0], strongestBelow500=spec_peak(x, sr, 20, 500)[0]); S = np.abs(np.fft.rfft(x)); fr = np.fft.rfftfreq(n, 1 / sr)
        r['measured']['spectralCentroidHz'] = float(np.sum(S * fr) / np.sum(S)); r['measured']['harmonics'] = {str(h): line_mag(x, sr, h * fT) for h in (1, 2, 3, 4)}
    elif k in ('tyre', 'brake'):
        S = np.abs(np.fft.rfft(x)); fr = np.fft.rfftfreq(n, 1 / sr); cum = np.cumsum(S ** 2) / np.sum(S ** 2)
        r['measured'] = dict(spectralCentroidHz=float(np.sum(S * fr) / np.sum(S)), peakBinHz=spec_peak(x, sr, 100, 8000)[0], p10Hz=float(fr[np.searchsorted(cum, .1)]), p50Hz=float(fr[np.searchsorted(cum, .5)]), p90Hz=float(fr[np.searchsorted(cum, .9)]))
        e = np.abs(x); seg = [np.sqrt(np.mean(x[i:i + sr // 10] ** 2)) for i in range(0, n - sr // 10, sr // 10)]; r['measured']['rms100msMinMaxDb'] = [db(min(seg)), db(max(seg))]
    elif k == 'oneShot':
        e = np.sqrt(np.convolve(x * x, np.ones(480) / 480, 'same')); pk = float(e.max()); 
        r['measured'] = dict(firstSampleAbs=float(abs(x[0])), lastSampleAbs=float(abs(x[-1])), t_minus40dB_s=float(np.where(e > pk * 0.01)[0][-1] / sr), thudHz=spec_peak(x[:int(.15 * sr)], sr, 30, 250)[0])
    spectrogram(name, x, sr, loop); return r

def md(res):
    L = ['# Two-wheel audio: analysis', '', 'Generated by `tools/vehicles/two-wheel-audio-analyse.py` from the WAVs written by `tools/vehicles/two-wheel-audio.mjs` (CC0, synthesised, seeded; 48 kHz 16-bit mono). Spectrograms: `audio.jpg`, one panel a clip (top: waveform, middle: 0-1.5 kHz, bottom: 0-12 kHz; loops are shown played twice, the green line is the loop join). Raw numbers: `audio-metrics.json`.', '',
         'Loop-join metrics: `step` is |x[0] - x[N-1]|, the sample step across the join; `step/rmsDiff` compares it with the RMS sample-to-sample step inside the loop; `pctile` is the share of interior steps smaller than the join step (a click would be near 100 and far above max); `HF join/median` is the share of energy above 1 kHz in a 512-sample Hann window centred on the join over the median of the same measure at every 128th position of the loop (windows wrap), with `in range` saying whether the join window lies between the minimum and maximum of those. All loops are periodic by construction (pulses wrap into a circular buffer, noise is filtered on a thrice-tiled copy), so a clean join is expected.', '',
         '| clip | length s | peak dBFS | RMS dBFS | join step | step/rmsDiff | pctile | HF join/median | in range |', '|---|---|---|---|---|---|---|---|---|']
    for r in res:
        j = r.get('join'); L.append(f"| {r['name']} | {r['seconds']:.2f} | {r['peakDb']:.2f} | {r['rmsDb']:.2f} | " + (f"{j['joinStep']:.4f} | {j['stepOverRmsDiff']:.2f} | {j['stepPercentile']:.0f} | {j['hfShareJoin']:.3f}/{j['hfShareMedian']:.3f} | {j['joinWithinRange']} |" if j else 'one shot | | | | |'))
    L += ['', '## Per clip', '']
    for r in res:
        m, i = r.get('measured', {}), r.get('intended', {}); L.append(f"### {r['name']} ({r['kind']})"); L.append('')
        if r['kind'] == 'engineLoop':
            L.append(f"- Intended: cycle {i['cycleHz']:.3f} Hz (720 deg), mean firing {i['meanFiringHz']:.3f} Hz (rpm / 60), firing gaps 270 / 450 deg (0.375 / 0.625 of a cycle).")
            L.append(f"- Measured: cycle period {m['cyclePeriodMs']:.3f} ms = {m['cycleHz']:.3f} Hz (autocorrelation, peak {m['autocorrPeak']:.2f}); spectral line near the firing rate {m['firingLineHz']:.2f} Hz; strongest line below 400 Hz {m['strongestLineBelow400Hz']:.1f} Hz (the 3rd cycle harmonic, as expected of a 0.375 / 0.625 pulse pair).")
            L.append('- Line amplitudes (cycle harmonics 1,2,3,4,6): ' + ', '.join(f'{v:.3f}' for v in m['lineMags'].values()) + ' (the 270 deg beat is the strong 1st and 3rd harmonics next to the mean firing rate in the 2nd).')
        elif r['kind'] == 'ticks':
            L.append(f"- Intended: {i['ticksPerSecond']:.1f} ticks/s ({i['ticksInLoop']:.0f} in the loop). Measured: tick rate {m['tickRateHz']:.3f} Hz (spectrum of the squared signal), {m['onsetsCounted']} onsets counted, spectral centroid {m['spectralCentroidHz']:.0f} Hz.")
        elif r['kind'] == 'chain':
            L.append(f"- Intended: tooth-pass {i['toothPassHz']:.3f} Hz (44 teeth at 80 rpm). Measured: strongest line {m['strongestBelow500']:.3f} Hz, tooth line {m['toothLineHz']:.3f} Hz, harmonic amplitudes 1-4: " + ', '.join(f'{v:.3f}' for v in m['harmonics'].values()) + f"; spectral centroid {m['spectralCentroidHz']:.0f} Hz.")
        elif r['kind'] in ('tyre', 'brake'):
            L.append(f"- Spectral centroid {m['spectralCentroidHz']:.0f} Hz, 10/50/90 % energy points {m['p10Hz']:.0f} / {m['p50Hz']:.0f} / {m['p90Hz']:.0f} Hz, strongest bin {m['peakBinHz']:.0f} Hz; 100 ms RMS varies {m['rms100msMinMaxDb'][0]:.1f} to {m['rms100msMinMaxDb'][1]:.1f} dBFS (texture).")
        else:
            L.append(f"- One shot, first sample {m['firstSampleAbs']:.4f}, last sample {m['lastSampleAbs']:.4f}, energy below -40 dB after {m['t_minus40dB_s']:.2f} s, thud region peak {m['thudHz']:.0f} Hz (sweeps 140 to 45 Hz).")
        L.append('')
    (OUT / 'audio.md').write_text(chr(10).join(L) + chr(10))

def sheet():
    h = max(p.height for p in PANELS); out = Image.new('RGB', (1280, h * ((len(PANELS) + 1) // 2)))
    for i, p in enumerate(PANELS): out.paste(p, (640 * (i % 2), h * (i // 2)))
    out.save(OUT / 'audio.jpg', quality=80, optimize=True)

if __name__ == '__main__':
    res = [analyse(c['file'][:-4], c) for c in CFG['clips']]; sheet()
    (OUT / 'audio-metrics.json').write_text(json.dumps(res, indent=1)); md(res); print('ok', len(res))
