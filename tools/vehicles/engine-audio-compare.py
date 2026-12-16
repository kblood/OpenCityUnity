"""Offline old-vs-new engine sound comparison (no speakers: waveforms and spectra only).

    python tools/vehicles/engine-audio-compare.py <old engine-loop.wav> <old mc_engine_low.wav> <out.png>

The old car loop is written by `node tools/vehicles/engine-audio.mjs <path>`; the old motorcycle loop is in git history
(`git show 52d6cec:Assets/OpenCity/TwoWheel/Resources/TwoWheelAudio/mc_engine_low.wav`). Rows: the car (old synthesised loop vs
the recorded idle), the motorcycle (old synthetic twin vs the recorded low loop): 120 ms of waveform and the long-term
spectrum; then a full-throttle sweep 850 -> 6000 rpm rendered offline the way the game mixes it (old: one loop at
clamp(rpm/820, .8, 7)/4; new: CarEngineAudio's layers, equal-power in log rpm, pitch clamped to the table) as spectrograms
(each instant scaled to its peak), with engine orders 2 (the 4-cylinder firing rate rpm/30), 4 and 8 drawn over them.
"""
import json
import sys
from pathlib import Path

import numpy as np
import soundfile as sf
from scipy import signal

ROOT = Path(__file__).resolve().parents[2]
CAR = ROOT / 'Assets/OpenCity/Vehicles/Resources/CarAudio'
MC = ROOT / 'Assets/OpenCity/TwoWheel/Resources/TwoWheelAudio'
SR = 48000
OLD, NEW = '#f47230', '#257de0'  # dataviz default categorical slots 2 and 1
INK, INK2 = '#191919', '#666666'


def mono(path):
    x, sr = sf.read(str(path), always_2d=True)
    x = x.mean(axis=1)
    return x if sr == SR else signal.resample_poly(x, SR, sr)


def play(loop, pitch_per_sample, start=0.0):
    """A looping clip read at a varying rate (an AudioSource whose pitch follows the rpm)."""
    pos = (start + np.cumsum(pitch_per_sample)) % len(loop)
    i = np.floor(pos).astype(int)
    f = pos - i
    return loop[i] * (1 - f) + loop[(i + 1) % len(loop)] * f


def chain(rpm, natives):
    w = np.zeros((len(natives), len(rpm)))
    lr, ln = np.log(rpm), np.log(natives)
    for k in range(len(rpm)):
        if lr[k] <= ln[0]: w[0, k] = 1; continue
        if lr[k] >= ln[-1]: w[-1, k] = 1; continue
        i = np.searchsorted(ln, lr[k]) - 1
        x = (lr[k] - ln[i]) / (ln[i + 1] - ln[i])
        w[i, k], w[i + 1, k] = np.cos(x * np.pi / 2), np.sin(x * np.pi / 2)
    return w


def sweep(old_loop, secs=8.0, lo=850.0, hi=6000.0):
    n = int(secs * SR)
    rpm = lo * (hi / lo) ** (np.arange(n) / n)
    gain = 0.5  # (0.23 + 0.27 * load) at full load
    old = gain * play(old_loop, np.clip(rpm / 820, 0.8, 7) / 4)
    table = json.loads((CAR / 'car-engine.json').read_text())
    lo_p, hi_p = table['pitchClamp']
    idle = next(l for l in table['idle'] if l['clip'] == table['cars']['mote_hatch']['idle'])
    layers = [idle] + table['on']
    w = chain(rpm[::256], np.array([l['nativeRpm'] for l in layers], float))
    new = np.zeros(n)
    for j, l in enumerate(layers):
        loop = mono(CAR / (l['clip'] + '.ogg'))
        wj = np.repeat(w[j], 256)[:n]
        new += gain * wj * play(loop, np.clip(rpm / l['nativeRpm'], lo_p, hi_p))
    return rpm, old, new


def spectrum(x):
    f, p = signal.welch(x, SR, nperseg=8192)
    return f, 10 * np.log10(p / p.max() + 1e-12)


def main(old_car, old_mc, out):
    import matplotlib
    matplotlib.use('Agg')
    import matplotlib.pyplot as plt
    plt.rcParams.update({'font.size': 9, 'axes.edgecolor': INK2, 'axes.labelcolor': INK, 'xtick.color': INK2, 'ytick.color': INK2,
                         'axes.spines.top': False, 'axes.spines.right': False, 'axes.grid': True, 'grid.color': '#e6e6e6', 'grid.linewidth': 0.6})
    oc = mono(old_car)
    oc_idle = play(oc, np.full(SR * 2, 0.25))  # the old loop as the game played it at 820 rpm (rate 1 / ClipRateScale 4)
    pairs = [('Car idle (~820 rpm)', oc_idle, 'old: 3 sines (engine-loop.wav at 820 rpm)', mono(CAR / 'car_idle_a.ogg'), 'new: recorded idle (car_idle_a)'),
             ('Motorcycle on throttle', mono(old_mc), 'old: synthetic twin (mc_engine_low.wav)', mono(MC / 'mc_engine_low.ogg'), 'new: recorded 75 cm3 (mc_engine_low)')]
    fig = plt.figure(figsize=(13, 11), dpi=110)
    gs = fig.add_gridspec(3, 2, height_ratios=[1, 1, 1.25], hspace=0.45, wspace=0.18)
    for r, (title, a, la, b, lb) in enumerate(pairs):
        ax = fig.add_subplot(gs[r, 0])
        t = np.arange(int(0.12 * SR)) / SR * 1000
        for y, off, col, lab in ((a, 1.1, OLD, la), (b, -1.1, NEW, lb)):
            seg = y[:len(t)] / (np.abs(y[:len(t)]).max() + 1e-9)
            ax.plot(t, seg + off, color=col, lw=1.0)
            ax.text(t[-1], off + 0.75, lab, ha='right', va='bottom', color=INK, fontsize=8)
        ax.set_yticks([]); ax.set_xlabel('ms'); ax.set_title(f'{title}: waveform, 120 ms (each scaled to its peak)', loc='left', color=INK)
        ax = fig.add_subplot(gs[r, 1])
        for y, col, lab in ((a, OLD, la), (b, NEW, lb)):
            f, p = spectrum(y)
            ax.semilogx(f[1:], p[1:], color=col, lw=1.5, label=lab)
        ax.set_xlim(20, 12000); ax.set_ylim(-80, 3); ax.set_xlabel('Hz'); ax.set_ylabel('dB (re peak)')
        ax.set_title(f'{title}: long-term spectrum', loc='left', color=INK); ax.legend(frameon=False, fontsize=8, loc='lower left')
    rpm, old, new = sweep(oc)
    for c, (y, lab) in enumerate(((old, 'old: one synthesised loop'), (new, 'new: recorded layers (mote_hatch)'))):
        ax = fig.add_subplot(gs[2, c])
        f, tt, S = signal.spectrogram(y, SR, nperseg=8192, noverlap=7680)
        keep = f <= 1000
        S = S[keep] / (S[keep].max(axis=0, keepdims=True) + 1e-20)  # each instant scaled to its own peak: the harmonic pattern shows
        ax.grid(False)
        ax.pcolormesh(tt, f[keep], 10 * np.log10(S + 1e-10), vmin=-40, vmax=0, cmap='Blues', shading='auto', rasterized=True)
        tr = np.arange(len(rpm)) / SR
        for order, ls in ((2, '--'), (4, ':'), (8, '-.')):
            ax.plot(tr[::480], rpm[::480] / 60 * order, ls, color='#e76624', lw=1.0)
        ax.text(tr[-1] * 0.98, rpm[-1] / 30 + 8, 'firing rate rpm/30 (orders 2, 4, 8 dashed)', ha='right', va='bottom', color=INK, fontsize=8,
                bbox=dict(facecolor='white', edgecolor='none', alpha=0.8, pad=1))
        ax.set_ylim(0, 1000); ax.set_xlabel(f's (sweep 850 -> 6000 rpm, full throttle)'); ax.set_ylabel('Hz')
        ax.set_title(f'Car rpm sweep, {lab}', loc='left', color=INK)
    fig.suptitle('Engine audio, old (synthesised) vs new (CC0 recordings) - offline analysis, nothing played aloud', x=0.06, ha='left', color=INK, fontsize=12)
    fig.savefig(out, bbox_inches='tight')
    print(f'engine-audio-compare: {out}')


if __name__ == '__main__':
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    main(*args)
