"""U2 look textures: the facade layers and the street surfaces at 1024 px from CC0 ambientCG sources, plus the room cards.

    python tools/look/build_textures.py --cache <dir> --facade-assets <OpenCity public/facade-assets or GameSystems export/facades>

Writes Assets/OpenCity/Look/Resources/OpenCityLook/Textures/ (each strip is imported as a Texture2DArray, one slice per layer, top slice first):
  facade_albedo.jpg / ground_albedo.jpg   sRGB albedo, the source's AO baked in by the layer's `ao` (the browser atlas does the same)
  facade_nrm.jpg / ground_nrm.jpg         linear: R,G = tangent normal x,y (OpenGL, +y up), B = roughness (the browser atlas packing)
  rooms.jpg         the 13 room cards stacked vertically (512 px each)
  textures.json     the layer table the kit reads: metres per tile, tint share, normal strength, metalness, mean linear albedo
Every source is CC0-1.0 (ambientCG; the room cards are GameSystems' own CC0 renders). Missing downloads are fetched into
--cache (kept outside the repo). The ledger (asset-ledger.json) lists each output with its source and processing.
"""
import argparse
import hashlib
import io
import json
import os
import sys
import urllib.request
import zipfile

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, '..', '..'))
OUT = os.path.join(ROOT, 'Assets', 'OpenCity', 'Look', 'Resources', 'OpenCityLook', 'Textures')
SIZE = 1024
AGENT = 'Mozilla/5.0 (asset-build)'

# The facade layers in the browser atlas order (GameSystems extensions/facades materials.js LAYERS; tools/facades/build_atlas.py
# has the same numbers). The trim sheet is not used by the real-scale kit (its walls are texture-only), so it is left out.
FACADE = [
    {'id': 'stucco', 'source': 'Plaster003', 'metres': [2.4, 2.4], 'tint': 1.0, 'ao': 0.5, 'normal': 0.9},
    {'id': 'concrete', 'source': 'Concrete034', 'metres': [3.0, 3.0], 'tint': 1.0, 'ao': 0.5, 'normal': 0.55},
    {'id': 'brick', 'source': 'Bricks085', 'metres': [1.1, 1.1], 'tint': 0.35, 'ao': 0.8, 'normal': 1.0},
    {'id': 'block', 'source': 'Bricks066', 'metres': [1.8, 1.8], 'tint': 1.0, 'ao': 0.8, 'normal': 1.0},
    {'id': 'metal-rib', 'source': 'CorrugatedSteel007A', 'metres': [1.8, 1.8], 'tint': 1.0, 'ao': 0.6, 'normal': 1.0, 'metal': 0.35},
    {'id': 'siding', 'source': 'WoodSiding009', 'metres': [1.2, 1.2], 'tint': 1.0, 'ao': 0.7, 'normal': 1.0},
    {'id': 'membrane', 'source': 'Concrete036', 'metres': [4.0, 4.0], 'tint': 0.85, 'ao': 0.4, 'normal': 0.6},
    {'id': 'roof-tile', 'source': 'RoofingTiles006', 'metres': [2.0, 2.0], 'tint': 0.3, 'ao': 0.9, 'normal': 1.0},
]
# Street surfaces (new for Unity: the browser draws roads and sidewalks in flat colours).
GROUND = [
    {'id': 'asphalt', 'source': 'Asphalt026C', 'metres': [5.0, 5.0], 'tint': 0.0, 'ao': 0.6, 'normal': 0.8},
    {'id': 'sidewalk', 'source': 'Concrete031', 'metres': [6.0, 6.0], 'tint': 0.0, 'ao': 0.5, 'normal': 0.7},
    {'id': 'grass', 'source': 'Grass004', 'metres': [2.5, 2.5], 'tint': 0.0, 'ao': 0.6, 'normal': 1.0},
    {'id': 'soil', 'source': 'Ground037', 'metres': [2.0, 2.0], 'tint': 0.0, 'ao': 0.6, 'normal': 1.0},
]


def fetch(cache, asset_id, offline):
    os.makedirs(cache, exist_ok=True)
    path = os.path.join(cache, f'{asset_id}_1K-JPG.zip')
    url = f'https://ambientcg.com/get?file={asset_id}_1K-JPG.zip'
    if not os.path.exists(path):
        if offline:
            sys.exit(f'missing {path} (offline)')
        request = urllib.request.Request(url, headers={'User-Agent': AGENT})
        with urllib.request.urlopen(request, timeout=120) as response, open(path, 'wb') as f:
            f.write(response.read())
    data = open(path, 'rb').read()
    return url, hashlib.sha256(data).hexdigest(), zipfile.ZipFile(io.BytesIO(data))


def member(z, suffix):
    for name in z.namelist():
        if name.endswith(suffix):
            return Image.open(io.BytesIO(z.read(name)))
    return None


def srgb_to_linear(c):
    return np.where(c <= 0.04045, c / 12.92, ((c + 0.055) / 1.055) ** 2.4)


def resized(image, mode):
    image = image.convert(mode)
    if image.size != (SIZE, SIZE):
        image = image.resize((SIZE, SIZE), Image.LANCZOS)
    return np.asarray(image, dtype=np.float32) / 255.0


def to_image(array):
    return Image.fromarray((np.clip(array, 0, 1) * 255 + 0.5).astype(np.uint8))


def save_jpg(array, path, quality):
    to_image(array).save(path, 'JPEG', quality=quality, subsampling=0, optimize=True)
    data = open(path, 'rb').read()
    return {'bytes': len(data), 'sha256': hashlib.sha256(data).hexdigest()}


def layer(entry, cache, offline):
    url, sha, z = fetch(cache, entry['source'], offline)
    color, normal, rough, ao = member(z, '_Color.jpg'), member(z, '_NormalGL.jpg'), member(z, '_Roughness.jpg'), member(z, '_AmbientOcclusion.jpg')
    assert color and normal and rough, f'{entry["source"]}: Color, NormalGL and Roughness maps are required'
    albedo = resized(color, 'RGB')
    if ao is not None and entry['ao'] > 0:
        albedo = albedo * (1.0 - entry['ao'] + entry['ao'] * resized(ao, 'L')[..., None])
    n = resized(normal, 'RGB')
    packed = np.dstack([n[..., 0], n[..., 1], resized(rough, 'L')])
    mean = [round(float(v), 5) for v in srgb_to_linear(albedo).reshape(-1, 3).mean(axis=0)]
    record = {'id': entry['id'], 'source': f'https://ambientcg.com/view?id={entry["source"]}', 'download': url, 'downloadSha256': sha,
              'author': 'ambientCG (Lennart Demes)', 'licence': 'CC0-1.0',
              'processing': f'1K JPG: Color x AO (strength {entry["ao"]}) to albedo; NormalGL x,y and Roughness packed into one RGB map'}
    table = {'id': entry['id'], 'metres': entry['metres'], 'tint': entry['tint'], 'normal': entry['normal'], 'metal': entry.get('metal', 0.0),
             'mean': mean, 'source': entry['source']}
    return table, (albedo, packed), record


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--cache', required=True, help='download cache (outside the repo)')
    parser.add_argument('--facade-assets', required=True, help='folder with rooms-512.webp and manifest.json (GameSystems export/facades)')
    parser.add_argument('--offline', action='store_true')
    args = parser.parse_args()
    os.makedirs(OUT, exist_ok=True)
    facade, ground, files, records = [], [], {}, []
    for name, target, entries in (('facade', facade, FACADE), ('ground', ground, GROUND)):
        albedos, normals = [], []
        for slice_index, entry in enumerate(entries):
            table, (albedo, packed), record = layer(entry, args.cache, args.offline)
            table['slice'] = slice_index
            target.append(table)
            albedos.append(albedo)
            normals.append(packed)
            records.append(record)
        # One strip per kind; the importer cuts it into `len(entries)` rows, top row = slice 0.
        files[f'{name}_albedo.jpg'] = save_jpg(np.concatenate(albedos, axis=0), os.path.join(OUT, f'{name}_albedo.jpg'), 90)
        files[f'{name}_nrm.jpg'] = save_jpg(np.concatenate(normals, axis=0), os.path.join(OUT, f'{name}_nrm.jpg'), 90)
        print(name, len(entries), 'slices', {k: v['bytes'] // 1024 for k, v in files.items() if k.startswith(name)}, 'KB')
    # Room cards: GameSystems' CC0 renders (tools/blender/facade_rooms.py), stored bottom-up per card like the material strips.
    # Unity's 2D-array import slices a strip top-down, so the cards are flipped back to top-down order here.
    manifest = json.load(open(os.path.join(args.facade_assets, 'manifest.json')))
    rooms = Image.open(os.path.join(args.facade_assets, 'rooms-512.webp')).convert('RGB')
    w, h = rooms.size
    count = h // w
    cards = [np.asarray(rooms.crop((0, i * w, w, (i + 1) * w)), np.float32) / 255.0 for i in range(count)]
    strip = np.concatenate([np.flipud(c) for c in cards], axis=0)
    files['rooms.jpg'] = save_jpg(strip, os.path.join(OUT, 'rooms.jpg'), 92)
    room_table = [{k: r[k] for k in ('index', 'id', 'kind', 'width', 'height', 'depth', 'exposure') if k in r} for r in manifest['rooms']]
    doc = {'schema': 'opencity-unity.look-textures.v1', 'size': SIZE, 'facade': facade, 'ground': ground, 'rooms': room_table, 'roomCount': count,
           'files': files, 'sources': records, 'generator': 'tools/look/build_textures.py'}
    json.dump(doc, open(os.path.join(OUT, 'textures.json'), 'w', newline='\n'), indent=1)
    print('rooms', count, 'cards,', files['rooms.jpg']['bytes'] // 1024, 'KB')


if __name__ == '__main__':
    main()
