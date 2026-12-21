#!/usr/bin/env python3
"""Engine loops from real CC0 recordings (BigSoundBank: Joseph Sardin, and DenisChardonnet for 0290/0291; CC0 1.0), for the cars, the box truck's idle and the motorcycle.

  python tools/vehicles/engine-recordings.py            # fetch (cached, sha256-checked), cut, write the loops + tables
  python tools/vehicles/engine-recordings.py --plots D  # also write per-layer diagnostic spectrograms to folder D

Every source is fetched by plain HTTPS from its BigSoundBank page's direct file link (no account) into a cache outside the
repo (OPENCITY_AUDIO_CACHE, default <temp>/opencity-engine-recordings) and must match the sha256 pinned below. Nothing of the
originals is committed; asset-ledger.json records each source page, author, licence, fetch date and what was cut.

How a loop is cut (no synthesis, only editing):
  1. a harmonic line of the engine is followed through a rev ramp (guided ridge track: the peak within 5 % of a hand-drawn
     guide, refined by parabolic interpolation, smoothed over 50 ms); rpm(t) = rpmPerHz * line(t);
  2. the part of the ramp within +/-12 % (+/-20 % for the layers short of material) of the layer's native rpm is time-warped so the engine turns at exactly that rpm
     (resampled along the integrated phase), i.e. the ramp is flattened into a steady note;
  3. grains of several ramps are joined (crossfades of up to 40 ms at the best-correlated offset within one engine cycle);
  4. the loop is a whole number of engine cycles (720 degrees) with its seam crossfaded over 60 ms;
  5. 25 Hz high-pass, 16 kHz low-pass, mono, 48 kHz, equal RMS (-14 dBFS, about as loud as the old synthesised loops sounded) per layer so crossfades hold level, peak <= -1 dBFS,
     Ogg Vorbis.
rpm calibration: a 4-cylinder's firing rate is rpm / 30; the steady idles show it as the comb spacing (Saxo idle 27.4 Hz =
822 rpm, its strongest line 82.3 Hz is order 6); the rev recording's lowest strong line is taken as the firing rate (its
odd half-orders sit at 2.5x). Motorcycle numbers are chosen to fit the game bike's range (the recording's rpm is unknown).
"""
import argparse, hashlib, json, os, sys, tempfile, urllib.request
from pathlib import Path
import numpy as np
import soundfile as sf
from scipy import signal
from scipy.signal import savgol_filter

ROOT = Path(__file__).resolve().parents[2]
CAR_OUT = ROOT / 'Assets/OpenCity/Vehicles/Resources/CarAudio'
MC_OUT = ROOT / 'Assets/OpenCity/TwoWheel/Resources/TwoWheelAudio'
TABLE_OUT = ROOT / 'tools/vehicles/engine-recordings.out.json'
SR = 48000
UA = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36'

# BigSoundBank pages state "CC0 (public domain): Free and royalty-free" (checked 2026-12-16). Brand names in titles are not
# shipped: output files are named by role.
SOURCES = {
    '0187': dict(page='https://bigsoundbank.com/car-arrival-stop-departure-s0187.html', file='https://bigsoundbank.com/UPLOAD/bwf-en/0187.wav',
                 title='Car (Arrival, Stop, Departure)', sha256='6aa3301ee38260ed25f94624cb0f85debde5b441d99b939fe58da1fa24b23ebd'),
    '0189': dict(page='https://bigsoundbank.com/car-starting-and-departure-s0189.html', file='https://bigsoundbank.com/UPLOAD/bwf-en/0189.wav',
                 title='Car, Starting and Departure', sha256='0c357b9a202f292fb54ba794a25f242963cc11a042a3ec846205c02416419a0a'),
    '0291': dict(page='https://bigsoundbank.com/car-engine-2-s0291.html', file='https://bigsoundbank.com/UPLOAD/bwf-en/0291.wav',
                 title='Car Engine #2', sha256='e4f9d8c586198f9ab743328a68b8d153294c64c904e560749fd836beb196dcda'),
    '0290': dict(page='https://bigsoundbank.com/motor-car-1-s0290.html', file='https://bigsoundbank.com/UPLOAD/bwf-en/0290.wav',
                 title='Motor car #1', sha256='7b318c16bf306c6d14398c2206c09d6b7921b228c140b731ec55953f02fed2c6'),
    '0674': dict(page='https://bigsoundbank.com/damaged-muffler-2-parked-car-s0674.html', file='https://bigsoundbank.com/UPLOAD/bwf-en/0674.wav',
                 title='Damaged muffler #2 (parked car)', sha256='5e5434c2f8e02e86b51207ea3cb2a9b8e68682a2e76fb90c502cd0aeefb6fd8c'),
    '0966': dict(page='https://bigsoundbank.com/small-gasoline-engine-s0966.html', file='https://bigsoundbank.com/UPLOAD/flac/0966.flac',
                 title='Small gasoline engine', sha256='93abcde1285d3d255d1cec28006b6735d0bc3d7dc536a1400360b3be130577fe'),
    '0603': dict(page='https://bigsoundbank.com/75-cm3-motorcycle-acceleration-s0603.html', file='https://bigsoundbank.com/UPLOAD/bwf-en/0603.wav',
                 title='75 cm3 Motorcycle Acceleration', sha256='8f4e365afd25258bd32e19f269e2b6125020da7f4cf54e1eda1a56b47299d468'),
    '0884': dict(page='https://bigsoundbank.com/starting-a-motorcycle-s0884.html', file='https://bigsoundbank.com/UPLOAD/bwf-en/0884.wav',
                 title='Starting a motorcycle', sha256='1531f26805bd726075944e39e68032bd250d4fcedfd26ad45b857a5b945ece35'),
    # lane night-manifest (2026-12-21): a parked truck's diesel at idle ("moteur de camion a l'arret": the truck stands, the engine
    # runs), steady over its 14.6 s; its comb is 28.6 Hz (lines 57 and 86 Hz are orders 2 and 3)
    '1442': dict(page='https://bigsoundbank.com/truck-engine-1-s1442.html', file='https://bigsoundbank.com/UPLOAD/bwf-en/1442.wav',
                 title='Truck engine #1', sha256='0a4d978f7daa370eb89f96161dd1577592416e98b938ee33f38be9f57ec2631d'),
}
AUTHOR = 'Joseph Sardin (BigSoundBank / LaSonotheque)'
AUTHORS = {'0290': 'DenisChardonnet (BigSoundBank / LaSonotheque)', '0291': 'DenisChardonnet (BigSoundBank / LaSonotheque)'}  # per the sound pages

# Rev ramps of two recordings of the same engine (0291, 0290). On load (throttle opening) the clearest line is order 4 (twice
# the firing rate, rpm = 15 * Hz); the closed-throttle fall (off load) is tracked on the firing rate itself (rpm = 30 * Hz).
R0291_A = [[0.6, 158], [1.0, 184], [1.3, 220], [1.6, 262]]
R0291_B = [[2.75, 205], [3.0, 222], [3.25, 247], [3.5, 286], [3.76, 323]]
R0290_A = [[0.3, 162], [0.6, 225], [0.85, 252], [1.0, 246], [1.3, 300], [1.6, 400]]
R0291_C = [[3.9, 160], [4.3, 130], [4.7, 105], [5.1, 85]]
# 0603 (motorcycle in the street): the strongest line; on-throttle ramps and two closed-throttle falls
M0603_ON = [[[0.3, 145], [0.6, 192], [0.75, 200]], [[2.0, 175], [2.4, 215], [2.5, 220]], [[2.95, 165], [3.5, 190], [4.05, 225]],
            [[4.7, 190], [5.0, 225]]]
M0603_OFF = [[[0.8, 200], [1.2, 190], [1.9, 172]], [[4.1, 222], [4.4, 195], [4.6, 182]]]
MC_RPM_PER_HZ = 20.0  # chosen: the 75 cm3 bike's line 180 Hz -> 3600 rpm (its true rpm is unknown)

# name -> how to cut it. native: the rpm the loop plays at pitch 1. idle layers are steady stretches (still flattened, so the
# drift goes); 'oneshot' layers are a plain cut with fades.
LAYERS = [
    dict(name='car_idle_a', out='car', kind='idle', src='0187', ramps=[[[22.0, 82.3], [28.0, 82.3]]], perHz=10, native=820, maxLen=3.0,
         note='neutral idle of a 1.1 l 4-cylinder petrol hatchback, 22.0-28.0 s of the recording'),
    dict(name='car_idle_b', out='car', kind='idle', src='0674', ramps=[[[19.0, 181], [27.0, 180]]], perHz=6, native=1080, maxLen=3.0,
         note='idle of a petrol car with a holed silencer (throaty), 19-27 s; line 180 Hz is order 10 of a 36 Hz firing rate'),
    dict(name='truck_idle', out='car', kind='idle', src='1442', ramps=None, cut=[1.0, 13.0], native=858, maxLen=3.0,
         note='idle of a parked truck diesel, 1-13 s; steady (28.6 Hz comb, taken as a 4-cylinder firing rate: 858 rpm), cut on its own 720-degree cycle, not flattened'),
    dict(name='car_on_low', out='car', kind='on', src=['0291', '0291', '0290'], ramps=[R0291_A, R0291_B, R0290_A], perHz=15, native=2500, maxLen=1.2, window=0.2),
    dict(name='car_on_mid', out='car', kind='on', src=['0291', '0291', '0290'], ramps=[R0291_A, R0291_B, R0290_A], perHz=15, native=3500, maxLen=1.2),
    dict(name='car_on_high', out='car', kind='on', src=['0291', '0290', '0291'], ramps=[R0291_B, R0290_A, R0291_A], perHz=15, native=4800, maxLen=1.2, window=0.2),
    dict(name='car_off_low', out='car', kind='off', src='0291', ramps=[R0291_C], perHz=30, native=2700, maxLen=1.2, window=0.2),
    dict(name='car_off_mid', out='car', kind='off', src='0291', ramps=[R0291_C], perHz=30, native=3600, maxLen=1.2, window=0.2),
    dict(name='car_off_high', out='car', kind='off', src='0291', ramps=[R0291_C], perHz=30, native=4500, maxLen=1.2, window=0.2),
    dict(name='car_starter', out='car', kind='oneshot', src='0189', cut=[0.0, 1.55], fade=[0.003, 0.35],
         note='starter motor, catch and settle of the same hatchback as car_idle_a, 0.0-1.55 s'),
    dict(name='car_shutdown', out='car', kind='oneshot', src='0966', cut=[47.7, 50.6], fade=[0.15, 0.4],
         note='ignition off of a 1.0 l 3-cylinder petrol car, 47.7-50.6 s'),
    dict(name='mc_engine_idle', out='mc', kind='idle', src='0884', ramps=None, cut=[4.0, 30.0], native=1250, maxLen=3.0,
         note='idle of a 90-degree V-twin, 4-30 s; steady, cut on its own 720-degree cycle (autocorrelation), not flattened'),
    dict(name='mc_engine_low', out='mc', kind='on', src='0603', ramps=M0603_ON, perHz=MC_RPM_PER_HZ, native=3600, maxLen=1.2),
    dict(name='mc_engine_high', out='mc', kind='on', src='0603', ramps=M0603_ON, perHz=MC_RPM_PER_HZ, native=4250, maxLen=1.2),
    dict(name='mc_engine_overrun', out='mc', kind='off', src='0603', ramps=M0603_OFF, perHz=MC_RPM_PER_HZ, native=3800, maxLen=1.5),
]


# The runtime table (Resources/CarAudio/car-engine.json, read by CarEngineAudio.cs). Per car: which idle it has and a pitch
# scale (sim rpm * pitchScale = the rpm the layers are matched against), so the models sound apart from one source engine.
PITCH_CLAMP = [0.77, 1.3]  # a layer is never played more than 23 % slower or 30 % faster than it was recorded
CAR_PROFILES = {
    'mote_hatch': dict(idle='car_idle_a', pitchScale=1.0),   # the small hatch: the Saxo-like idle as recorded
    'halden_suv': dict(idle='car_idle_a', pitchScale=0.9),   # the SUV: same engine family, a tone lower
    'vireo_coupe': dict(idle='car_idle_b', pitchScale=1.0),  # the coupe: the throaty idle (holed silencer)
    # BACKLOG 24 (no recordings of their own yet; the browser's 'truck' sample is not here). The browser's ENGINE_GAIN
    # (catalog.js: linden_saloon 0.55) is not in this table: it comes with the car data (CarData engineGain, PlayerCar.EngineGain).
    'linden_saloon': dict(idle='car_idle_a', pitchScale=0.9),  # the luxury saloon: smooth and low, like the SUV
    'skarv_gt': dict(idle='car_idle_b', pitchScale=1.1),       # the mid-engine GT: the throaty idle, revved a tone higher
    # the box truck (lane night-manifest): its own CC0 diesel idle (truck_idle, 858 rpm native: the sim's 650 rpm idle x 1.3 plays it as
    # recorded); its 650-2250 rpm range lands between the car loops' low and mid layers, which it borrows a transposition lower
    # (pitch 0.85: CarEngineAudio applies it to the borrowed on/off loops and the starter and shutdown, not to its own idle)
    'tolvan_box': dict(idle='truck_idle', pitchScale=1.3, pitch=0.85),
}


def runtime_table(layers):
    # the car idles first (Idle[0] is the fallback of a car with no profile), then the truck's
    def chain(kind): return [dict(clip=l['name'], nativeRpm=l['native']) for l in sorted((l for l in layers if l['kind'] == kind and l['out'] == 'car'), key=lambda l: (l['name'].startswith('truck'), l['native']))]
    return {'schema': 'opencity-unity.car-engine.v1', 'note': 'written by tools/vehicles/engine-recordings.py; CC0 recordings, see asset-ledger.json',
            'pitchClamp': PITCH_CLAMP, 'idle': chain('idle'), 'on': chain('on'), 'off': chain('off'),
            'starter': 'car_starter', 'shutdown': 'car_shutdown', 'starterCatchS': 0.55, 'cars': CAR_PROFILES}


def cache_dir():
    d = Path(os.environ.get('OPENCITY_AUDIO_CACHE') or Path(tempfile.gettempdir()) / 'opencity-engine-recordings')
    d.mkdir(parents=True, exist_ok=True)
    return d


def fetch(sid):
    s = SOURCES[sid]
    p = cache_dir() / (sid + Path(s['file']).suffix)
    if not p.exists():
        req = urllib.request.Request(s['file'], headers={'User-Agent': UA, 'Referer': 'https://bigsoundbank.com/'})
        with urllib.request.urlopen(req, timeout=120) as r:
            p.write_bytes(r.read())
    sha = hashlib.sha256(p.read_bytes()).hexdigest()
    if sha != s['sha256']:
        raise SystemExit(f'{sid}: sha256 {sha} is not the pinned {s["sha256"]} ({s["file"]}); check the page and the licence again')
    x, sr = sf.read(str(p), always_2d=True)
    return x.mean(1), sr


def to48k(x, sr):
    if sr == SR: return x
    from math import gcd
    g = gcd(SR, sr)
    return signal.resample_poly(x, SR // g, sr // g)


def track(x, sr, keys, hop=0.004, win=0.07, tol=0.05):
    keys = np.array(keys, float)
    times = np.arange(keys[0, 0], keys[-1, 0], hop)
    guide = np.exp(np.interp(times, keys[:, 0], np.log(keys[:, 1])))
    n = int(win * sr); N = 1 << int(np.ceil(np.log2(n)) + 3); w = np.hanning(n); f = np.zeros(len(times))
    for j, t in enumerate(times):
        i = int(t * sr - n / 2); i = max(0, min(len(x) - n, i))
        L = np.log(np.abs(np.fft.rfft(x[i:i + n] * w, N)) + 1e-12)
        lo = int(guide[j] * (1 - tol) * N / sr); hi = int(guide[j] * (1 + tol) * N / sr) + 1
        k = lo + int(np.argmax(L[lo:hi])); a, b, c = L[k - 1], L[k], L[k + 1]; den = a - 2 * b + c
        d = 0.5 * (a - c) / den if den < 0 else 0.0
        f[j] = (k + max(-0.5, min(0.5, d))) * sr / N
    return times, savgol_filter(f, max(5, int(0.05 / hop) | 1), 2)


def flatten(x, sr, times, rpm, target, window=0.12):
    """The part of x (rate sr) where rpm(t) is within +/-window of target, time-warped to turn at exactly target rpm, at SR."""
    inside = np.abs(rpm / target - 1) <= window
    if not inside.any(): return None
    # the longest run inside the window
    runs, start = [], None
    for i, v in enumerate(inside):
        if v and start is None: start = i
        if (not v or i == len(inside) - 1) and start is not None:
            runs.append((start, i if not v else i + 1)); start = None
    a, b = max(runs, key=lambda r: r[1] - r[0])
    if b - a < 5: return None
    t, r = times[a:b], rpm[a:b]
    rev = np.concatenate([[0], np.cumsum((r[1:] + r[:-1]) / 2 * np.diff(t))]) / 60.0  # revolutions turned since t[0]
    dur = rev[-1] / (target / 60.0)
    u = np.arange(int(dur * SR)) / SR
    src_t = np.interp(u * target / 60.0, rev, t)  # input time at which the engine has turned as far as at output time u
    up = 4  # band-limited x4 oversampling, then linear interpolation
    xu = signal.resample_poly(x[max(0, int(t[0] * sr) - 64):int(t[-1] * sr) + 64], up, 1)
    off = max(0, int(t[0] * sr) - 64)
    return np.interp((src_t * sr - off) * up, np.arange(len(xu)), xu)


def level(y, hz=6.0):
    """y with its slow loudness swell (a rev ramp gets louder as it climbs) evened out: divided by its RMS envelope (low-passed
    at hz), the correction kept within x0.5..x2."""
    env = np.sqrt(np.maximum(signal.sosfiltfilt(signal.butter(2, hz, 'lp', fs=SR, output='sos'), y ** 2), 1e-12))
    return y / np.clip(env / np.median(env), 0.5, 2.0)


def join(grains, cycle):
    out = grains[0]
    for g in grains[1:]:
        X = int(min(0.04 * SR, len(g) / 4, len(out) / 4))
        tail = out[-X:]
        best, bo = -1e9, 0
        for o in range(0, min(int(cycle), len(g) - 2 * X)):
            c = float(np.dot(tail, g[o:o + X])) / (np.linalg.norm(g[o:o + X]) + 1e-9)
            if c > best: best, bo = c, o
        g = g[bo:]
        fade = np.linspace(0, 1, X)
        out = np.concatenate([out[:-X], out[-X:] * (1 - fade) + g[:X] * fade, g[X:]])
    return out


def loop(y, cycle, max_len):
    X = int(min(0.06 * SR, len(y) * 0.15))
    usable = min(len(y) - 2 * X, int(max_len * SR))
    L = int(int(usable / cycle) * cycle)
    if L < cycle: raise SystemExit('grain shorter than one engine cycle')
    body = y[X:X + L].copy()
    fade = np.linspace(0, 1, X)
    body[:X] = y[X:2 * X] * fade + y[X + L:2 * X + L] * (1 - fade)  # the tail beyond the loop end fades into the head
    return body


def finish(y, rms_db=-14.0):
    y = signal.sosfiltfilt(signal.butter(2, 25, 'hp', fs=SR, output='sos'), y)
    y = signal.sosfiltfilt(signal.butter(4, 16000, 'lp', fs=SR, output='sos'), y)
    y = y - y.mean()
    y *= 10 ** (rms_db / 20) / (np.sqrt(np.mean(y ** 2)) + 1e-12)
    peak = np.max(np.abs(y))
    if peak > 10 ** (-1 / 20): y *= 10 ** (-1 / 20) / peak  # quieter rather than clipped
    return y


def autocorr_cycle(y, lo_s, hi_s):
    ac = np.fft.irfft(np.abs(np.fft.rfft(y, 2 * len(y))) ** 2)[:len(y)]
    lo, hi = int(lo_s * SR), int(hi_s * SR)
    return lo + int(np.argmax(ac[lo:hi]))


def build(layer, plots=None):
    srcs = layer['src'] if isinstance(layer['src'], list) else [layer['src']]
    x, sr = fetch(srcs[0])
    if layer['kind'] == 'oneshot':
        a, b = layer['cut']
        y = to48k(x[int(a * sr):int(b * sr)], sr)
        fi, fo = (int(v * SR) for v in layer['fade'])
        y[:fi] *= np.linspace(0, 1, fi); y[-fo:] *= np.linspace(1, 0, fo) ** 2
        return finish(y, -18.0), dict(seconds=len(y) / SR, cut=layer['cut'])
    native = layer['native']
    cycle = 120.0 / native * SR  # samples per 720 degrees at the native rpm
    if layer['ramps'] is None:  # steady recording: whole cycles by autocorrelation, no warping
        a, b = layer['cut']
        y = to48k(x[int(a * sr):int(b * sr)], sr)
        c = autocorr_cycle(y[:SR * 4], 0.04, 0.2)
        X = int(0.06 * SR)
        L = int(int(min(layer['maxLen'] * SR, len(y) - 2 * X) / c) * c)
        body = y[X:X + L].copy(); fade = np.linspace(0, 1, X)
        body[:X] = y[X:2 * X] * fade + y[X + L:2 * X + L] * (1 - fade)
        return finish(body), dict(seconds=L / SR, cut=layer['cut'], cycleMs=1000 * c / SR)
    grains, used = [], []
    for i, keys in enumerate(layer['ramps']):
        x, sr = fetch(srcs[i] if len(srcs) > 1 else srcs[0])
        t, f = track(x, sr, keys)
        g = flatten(x, sr, t, f * layer['perHz'], native, layer.get('window', 0.12))
        if g is not None and len(g) > cycle:
            grains.append(level(g)); used.append([srcs[i] if len(srcs) > 1 else srcs[0], round(keys[0][0], 2), round(keys[-1][0], 2), round(len(g) / SR, 3)])
        if plots: plots.append((layer['name'], t, f * layer['perHz']))
    if not grains: raise SystemExit(f'{layer["name"]}: no ramp passes {native} rpm')
    y = join(grains, cycle)
    body = loop(y, cycle, layer['maxLen'])
    return finish(body), dict(seconds=len(body) / SR, grains=used, cycles=int(round(len(body) / cycle)))


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--plots', help='folder for diagnostic PNGs')
    args = ap.parse_args()
    table = {'schema': 'opencity-unity.engine-recordings.v1', 'note': 'written by tools/vehicles/engine-recordings.py', 'sampleRate': SR,
             'sources': {k: dict(page=v['page'], file=v['file'], title=v['title'], author=AUTHORS.get(k, AUTHOR), licence='CC0-1.0', sha256=v['sha256'])
                         for k, v in SOURCES.items()},
             'layers': []}
    for layer in LAYERS:
        y, info = build(layer)
        folder = CAR_OUT if layer['out'] == 'car' else MC_OUT
        folder.mkdir(parents=True, exist_ok=True)
        path = folder / (layer['name'] + '.ogg')
        sf.write(str(path), y.astype(np.float32), SR, format='OGG', subtype='VORBIS')
        entry = dict(name=layer['name'], kind=layer['kind'], source=sorted(set(layer['src'] if isinstance(layer['src'], list) else [layer['src']])), file=str(path.relative_to(ROOT)).replace('\\', '/'),
                     nativeRpm=layer.get('native'), rpmPerHz=layer.get('perHz'), note=layer.get('note'),
                     sha256=hashlib.sha256(path.read_bytes()).hexdigest(), **info)
        table['layers'].append({k: v for k, v in entry.items() if v is not None})
        print(f"{layer['name']}: {info.get('seconds'):.3f} s {info}")
    TABLE_OUT.write_text(json.dumps(table, indent=2) + '\n')
    (CAR_OUT / 'car-engine.json').write_text(json.dumps(runtime_table(LAYERS), indent=2) + '\n')
    if args.plots:
        plot(args.plots)


def plot(folder):
    import matplotlib; matplotlib.use('Agg'); import matplotlib.pyplot as plt
    os.makedirs(folder, exist_ok=True)
    for layer in LAYERS:
        folder_ = CAR_OUT if layer['out'] == 'car' else MC_OUT
        y, sr = sf.read(str(folder_ / (layer['name'] + '.ogg')))
        yy = np.concatenate([y, y])
        f, t, Z = signal.stft(yy, sr, nperseg=4096, noverlap=4096 - 240)
        S = 20 * np.log10(np.abs(Z) + 1e-9); m = f <= 600
        fig, ax = plt.subplots(2, 1, figsize=(12, 6), gridspec_kw={'height_ratios': [1, 3]})
        ax[0].plot(np.arange(len(yy)) / sr, yy, lw=0.3); ax[0].axvline(len(y) / sr, color='g')
        ax[1].pcolormesh(t, f[m], S[m], vmin=S[m].max() - 60, vmax=S[m].max(), shading='auto', cmap='magma'); ax[1].axvline(len(y) / sr, color='g')
        ax[0].set_title(f"{layer['name']} played twice (green: loop seam)")
        fig.tight_layout(); fig.savefig(os.path.join(folder, layer['name'] + '.png'), dpi=60); plt.close(fig)


if __name__ == '__main__':
    main()
