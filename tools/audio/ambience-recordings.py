#!/usr/bin/env python3
"""City ambience loops, thunder one-shots and car horns from real CC0 recordings (BigSoundBank: Joseph Sardin, Axeline T.,
DenisChardonnet; CC0 1.0), for CityAmbience.cs and CarHorn.cs (lane audio-mix, BACKLOG 33/34).

  python tools/audio/ambience-recordings.py      # fetch (cached, sha256-checked), cut, write the clips

Every source is fetched by plain HTTPS from its BigSoundBank page's direct file link (no account) into a cache outside the
repo (OPENCITY_AUDIO_CACHE, default <temp>/opencity-ambience-recordings) and must match the sha256 pinned below. Nothing of
the originals is committed; asset-ledger.json records each source page, author, licence, fetch date and what was cut.

Editing only, no synthesis:
  loops     a steady stretch, its seam crossfaded (equal power: the content is noise-like) so the end runs into the start;
            the traffic is low-passed at 5 kHz (a distant hum: the near passing cars' hiss goes) and the runtime closes a
            low-pass further in a car; mono except the birds (stereo width); 48 kHz; RMS per layer (the runtime sets levels).
  thunder   from the onset to the tail's end, a 10 ms fade in and a 1.5 s fade out, peak -1 dBFS.
  horns     the steady middle of one blast, cut where the seam correlates best (a tonal sound: a sample-aligned crossfade of
            30 ms), so a held key holds the note; the runtime adds the attack and the release (GameSystems HornEnvelope).
Output names say what a clip is for (no place or brand names).
"""
import hashlib, os, tempfile, urllib.request, uuid
from pathlib import Path
import numpy as np
import soundfile as sf
from scipy import signal

ROOT = Path(__file__).resolve().parents[2]
OUT = ROOT / 'Assets/OpenCity/Audio/Resources/OpenCityAudio'
SR = 48000
UA = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0 Safari/537.36'

# Each page states "CC0 (public domain): Free and royalty-free" (checked 2026-12-18).
SARDIN, AXELINE, DENIS = 'Joseph Sardin', 'Joseph Sardin & Axeline T.', 'DenisChardonnet'
SOURCES = {
    '1289': ('rain-on-concrete-s1289', 'Rain on concrete', SARDIN, 'e4876e37514c40728637c6caaed6068209c00f77b80557752f237bb02c7bdbef'),
    '3575': ('birds-in-the-city-1-s3575', 'Birds in the City #1', SARDIN, '3e0a866b1d85a3d715221e26305a5e0eff185a9c1e67f558c62584ac4368c3cb'),
    '1020': ('field-cricket-s1020', 'Field cricket', SARDIN, '1a5d7f026c9fbc3bd56d2e4d4e4accfafdc6846db8e4698d896afc02744850f6'),
    '1080': ('parisian-ring-road-s1080', 'Ring road #1 (title names a real city; not shipped)', SARDIN, '3077a3b7c45725572bc735d302a3c5ed9968a64752d621571967ad5a08c69211'),
    '2718': ('thunder-s2718', 'Thunder #1', SARDIN, '09269be64e0a13da0361e20c1ad14612b995d4211b8cd346b698e6d277bc8168'),
    '3114': ('thunder-3-s3114', 'Thunder #3', AXELINE, '448d45edf4022a0ac979a076e997321abcef3807cc8f41dcae2be2e317360255'),
    '3115': ('thunder-4-s3115', 'Thunder #4', AXELINE, '97c045a16f104b89b3c50e012f349e3ab5c92e31b02b40f9bdd6aef510bf9895'),
    '3116': ('thunder-5-s3116', 'Thunder #5', AXELINE, '3e4c46af957b7dc625617e7701a5ff98986f2b5c0b6fadcb7b4701f0a97c16a6'),
    '3179': ('thunder-6-s3179', 'Thunder #6', AXELINE, '1fdd78bec376bd36c13ad2463f05356ce83fdcf4d1fecbc18d421fcfa5aa51f2'),
    '0258': ('recent-car-horn-2-s0258', 'Recent Car Horn #2', DENIS, 'a5875adfc2f935df5f93da49f7c86aa0d2c9980f6e05d76089cd74f6be0dbdd7'),
    '0969': ('recent-car-horn-7-s0969', 'Recent Car Horn #7', SARDIN, '4da16e5d856050e3081541ce1260af54fd6a56c3e8f18406d9d58d2170c6a432'),
    '0850': ('recent-car-horn-5-s0850', 'Recent car horn #5', SARDIN, '223c07120e067c2bc38141d5d76d40efb9c1158c38b3cbe76752024647fc3ec1'),
}

CLIPS = [
    dict(name='ambience/rain_loop', kind='loop', src='1289', cut=[20.0, 60.0], xfade=2.0, rms=-20,
         note='steady rain on concrete, 20-60 s'),
    dict(name='ambience/birds_day', kind='loop', src='3575', cut=[8.0, 52.0], xfade=2.5, rms=-24, stereo=True,
         note='songbirds in a city park with faint distant traffic, 8-52 s, stereo'),
    dict(name='ambience/insects_night', kind='loop', src='1020', cut=[0.0, 21.5], xfade=1.5, rms=-26,
         note='a field cricket chirping, 0-21.5 s (before its long pause)'),
    dict(name='ambience/traffic_hum', kind='loop', src='1080', cut=[33.5, 72.5], xfade=3.0, rms=-22, lowpass=5000,
         note='a busy urban ring road heard from beside it, 33.5-72.5 s (after a close pass-by), low-passed at 5 kHz'),
    dict(name='thunder/thunder_1', kind='oneshot', src='2718', note='thunder roll'),
    dict(name='thunder/thunder_2', kind='oneshot', src='3114', note='thunder roll'),
    dict(name='thunder/thunder_3', kind='oneshot', src='3115', note='thunder clap and roll'),
    dict(name='thunder/thunder_4', kind='oneshot', src='3116', note='long thunder roll'),
    dict(name='thunder/thunder_5', kind='oneshot', src='3179', note='thunder clap'),
    dict(name='horns/horn_dual', kind='horn', src='0258', cut=[0.3, 1.25], note='dual-tone car horn, steady part 0.3-1.25 s'),
    dict(name='horns/horn_high', kind='horn', src='0969', cut=[1.5, 1.85], note='bright small-car horn, steady part of the second blast 1.5-1.85 s'),
    dict(name='horns/horn_deep', kind='horn', src='0850', cut=[4.5, 6.4], note='car horn, steady part of the long blast 4.5-6.4 s (played lower for the SUV)'),
]


def cache_dir():
    d = Path(os.environ.get('OPENCITY_AUDIO_CACHE') or Path(tempfile.gettempdir()) / 'opencity-ambience-recordings')
    d.mkdir(parents=True, exist_ok=True)
    return d


def file_url(sid): return f'https://bigsoundbank.com/UPLOAD/bwf-en/{sid}.wav'
def page_url(sid): return f'https://bigsoundbank.com/{SOURCES[sid][0]}.html'


def fetch(sid, stereo=False):
    p = cache_dir() / f'{sid}.wav'
    if not p.exists():
        req = urllib.request.Request(file_url(sid), headers={'User-Agent': UA, 'Referer': 'https://bigsoundbank.com/'})
        with urllib.request.urlopen(req, timeout=120) as r:
            p.write_bytes(r.read())
    sha = hashlib.sha256(p.read_bytes()).hexdigest()
    if sha != SOURCES[sid][3]:
        raise SystemExit(f'{sid}: sha256 {sha} is not the pinned {SOURCES[sid][3]}; check the page and the licence again')
    x, sr = sf.read(str(p), always_2d=True)
    if not stereo: x = x.mean(1, keepdims=True)
    elif x.shape[1] == 1: x = np.repeat(x, 2, 1)
    if sr != SR:
        from math import gcd
        g = gcd(SR, sr)
        x = signal.resample_poly(x, SR // g, sr // g, axis=0)
    return x


def filt(y, kind, hz, order=4):
    return signal.sosfiltfilt(signal.butter(order, hz, kind, fs=SR, output='sos'), y, axis=0)


def level(y, rms_db=None, peak_db=-1.0):
    y = y - y.mean(0)
    if rms_db is not None: y = y * 10 ** (rms_db / 20) / (np.sqrt(np.mean(y ** 2)) + 1e-12)
    peak = np.max(np.abs(y))
    if rms_db is None or peak > 10 ** (peak_db / 20): y = y * 10 ** (peak_db / 20) / peak
    return y


def loop(c):
    x = fetch(c['src'], c.get('stereo', False))
    a, b = (int(v * SR) for v in c['cut'])
    X = int(c['xfade'] * SR)
    y = filt(x[a:b + X], 'hp', 30, 2)
    if c.get('lowpass'): y = filt(y, 'lp', c['lowpass'])
    L = b - a
    t = np.linspace(0, np.pi / 2, X)[:, None]
    body = y[:L].copy()
    body[:X] = y[:X] * np.sin(t) + y[L:L + X] * np.cos(t)  # the tail past the end fades into the head (equal power)
    return level(body, c['rms']), dict(seconds=L / SR, cut=c['cut'], crossfadeS=c['xfade'])


def oneshot(c):
    x = fetch(c['src'])[:, 0]
    hop = int(0.01 * SR)
    env = np.array([np.sqrt(np.mean(x[i:i + hop] ** 2)) for i in range(0, len(x) - hop, hop)]) + 1e-12
    db = 20 * np.log10(env); top = db.max()
    on = max(0, int(np.argmax(db > top - 35)) - 3) * hop
    off = (len(db) - int(np.argmax(db[::-1] > top - 55))) * hop
    y = filt(x[on:off], 'hp', 25, 2)
    fi, fo = int(0.01 * SR), min(int(1.5 * SR), len(y) // 3)
    y[:fi] *= np.linspace(0, 1, fi); y[-fo:] *= np.linspace(1, 0, fo) ** 2
    return level(y[:, None]), dict(seconds=len(y) / SR, cut=[round(on / SR, 2), round(off / SR, 2)])


def horn(c):
    x = fetch(c['src'])[:, 0]
    a, b = (int(v * SR) for v in c['cut'])
    y = filt(x, 'hp', 60, 2)[a:b]
    X = int(0.03 * SR)
    # the loop length (over the last 45 % of the stretch) whose seam matches best: the X samples after the end against the head
    best, bestL = -2, len(y) - X
    for L in range(int(0.55 * len(y)), len(y) - X):
        p, q = y[L:L + X], y[:X]
        r = float(np.dot(p, q) / (np.linalg.norm(p) * np.linalg.norm(q) + 1e-12))
        if r > best: best, bestL = r, L
    L = bestL
    body = y[:L].copy()
    f = np.linspace(0, 1, X)
    body[:X] = y[:X] * f + y[L:L + X] * (1 - f)
    return level(body[:, None], -12), dict(seconds=L / SR, cut=c['cut'], seamCorrelation=round(best, 4))


def write_ogg(path, y):
    # in blocks: libsndfile's Vorbis encoder crashes on one long write
    with sf.SoundFile(str(path), 'w', SR, y.shape[1], format='OGG', subtype='VORBIS') as f:
        for i in range(0, len(y), 16384): f.write(y[i:i + 16384].astype(np.float32))


META = """fileFormatVersion: 2
guid: {guid}
AudioImporter:
  externalObjects: {{}}
  serializedVersion: 8
  defaultSettings:
    serializedVersion: 2
    loadType: {load}
    sampleRateSetting: 0
    sampleRateOverride: 48000
    compressionFormat: 1
    quality: {quality}
    conversionMode: 0
    preloadAudioData: 1
  platformSettingOverrides: {{}}
  forceToMono: 0
  normalize: 0
  loadInBackground: 0
  ambisonic: 0
  3D: 0
  userData:
  assetBundleName:
  assetBundleVariant:
"""


def main():
    for c in CLIPS:
        y, info = {'loop': loop, 'oneshot': oneshot, 'horn': horn}[c['kind']](c)
        path = OUT / (c['name'] + '.ogg')
        path.parent.mkdir(parents=True, exist_ok=True)
        write_ogg(path, y)
        meta = Path(str(path) + '.meta')
        if not meta.exists():  # loops and thunder stay compressed in memory; the short horns decompress on load
            meta.write_text(META.format(guid=uuid.uuid4().hex, load=0 if c['kind'] == 'horn' else 1,
                                        quality=0.7 if c['kind'] == 'horn' else 0.5), newline='\n')
        sha = hashlib.sha256(path.read_bytes()).hexdigest()
        print(f"{c['name']}: {info} {path.stat().st_size // 1024} KiB sha256 {sha}")
    for d in sorted({Path(c['name']).parent for c in CLIPS} | {Path('.')}):
        folder = OUT / d
        for p in [folder] + list(folder.parents):
            if p == ROOT / 'Assets': break
            m = Path(str(p) + '.meta')
            if not m.exists(): m.write_text(f'fileFormatVersion: 2\nguid: {uuid.uuid4().hex}\nfolderAsset: yes\nDefaultImporter:\n  externalObjects: {{}}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n', newline='\n')


if __name__ == '__main__':
    main()
