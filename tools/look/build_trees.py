"""U2 look street trees: the browser's street tree models (EZ-Tree oak and conifer, OpenCity public/tree-assets) for the Unity kit.

    python tools/look/build_trees.py --opencity <OpenCity checkout>
    python tools/look/build_trees.py --opencity <OpenCity checkout> --check     compare with the committed files (exit 1 on drift)

Reads <opencity>/public/tree-assets/{oak,conifer}-lod1.glb (MIT: EZ-Tree geometry by Daniel Greenheck, OpenCity's own bark and
foliage textures; CREDITS.md there) and writes Assets/OpenCity/Look/Resources/OpenCityLook/Trees/:
  oak.bytes / conifer.bytes   the meshes in the browser frame (right-handed, y up, metres), pruned exactly as the browser
                              prunes them (src/game/city/street-trees.js pruneTree: a street tree is limbed up to 5.9 model
                              metres), as LOD0 (every leaf card) and LOD1 (one card in three, grown 1.6x about its centre, the
                              way the browser fattens its impostor bake), each with a bark part and a leaf part
  trees_albedo.png            sRGB RGBA strip imported as a Texture2DArray: bark, oak leaves, conifer leaves (1024 px each,
                              colour bled into the cut-out so mips do not darken the card edges)
  trees_nrm.png               linear RGB strip, the same slices: the tangent normals (OpenGL, +y up)
  LICENSE-EZ-TREE-MIT.txt     the EZ-Tree notice, which stays with the geometry
Leaf normals are bent 65% towards the crown's centre (soft, even crown light from both sides of a card), and the leaves carry
an occlusion term (vertex colour red) that darkens the inside of the crown.

Binary layout (little endian): 'OCTR', u32 version (1), u32 part count, then per part: u8 lod, u8 leaf, u16 slice,
u32 vertex count, u32 index count, f32[6] bounds (min, max), f32[3n] positions, f32[3n] normals, f32[2n] uvs (glTF, v down),
f32[n] occlusion, u32[m] indices (counter-clockwise seen from the front in the browser frame).
"""
import argparse
import hashlib
import io
import json
import os
import struct
import sys

import numpy as np
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.abspath(os.path.join(HERE, '..', '..'))
OUT = os.path.join(ROOT, 'Assets', 'OpenCity', 'Look', 'Resources', 'OpenCityLook', 'Trees')
SIZE = 1024
# street-trees.js TREE_MODELS: model height and the limb-up cut (model metres).
MODELS = {'oak': {'file': 'oak-lod1.glb', 'cut': 5.9, 'slice': 1}, 'conifer': {'file': 'conifer-lod1.glb', 'cut': 5.9, 'slice': 2}}
BEND = 0.65
LOD1_KEEP, LOD1_GROW = 3, 1.6


def read_glb(path):
    data = open(path, 'rb').read()
    magic, version, length = struct.unpack_from('<4sII', data, 0)
    assert magic == b'glTF' and version == 2, path
    jlen, jtype = struct.unpack_from('<I4s', data, 12)
    doc = json.loads(data[20:20 + jlen])
    blen, btype = struct.unpack_from('<I4s', data, 20 + jlen)
    assert btype == b'BIN\x00'
    binary = data[28 + jlen:28 + jlen + blen]
    return doc, binary


def accessor(doc, binary, index):
    acc = doc['accessors'][index]
    view = doc['bufferViews'][acc['bufferView']]
    width = {'SCALAR': 1, 'VEC2': 2, 'VEC3': 3, 'VEC4': 4}[acc['type']]
    dtype = {5126: np.float32, 5125: np.uint32, 5123: np.uint16, 5121: np.uint8}[acc['componentType']]
    start = view.get('byteOffset', 0) + acc.get('byteOffset', 0)
    stride = view.get('byteStride', 0)
    count = acc['count']
    if stride and stride != width * np.dtype(dtype).itemsize:
        raw = np.frombuffer(binary, dtype=np.uint8, count=stride * count, offset=start).reshape(count, stride)
        return raw[:, :width * np.dtype(dtype).itemsize].copy().view(dtype).reshape(count, width)
    return np.frombuffer(binary, dtype=dtype, count=count * width, offset=start).reshape(count, width).copy()


def image(doc, binary, index):
    view = doc['bufferViews'][doc['images'][index]['bufferView']]
    start = view.get('byteOffset', 0)
    return Image.open(io.BytesIO(binary[start:start + view['byteLength']]))


def prune(pos, idx, cut, leaf):
    """street-trees.js pruneTree: drop leaf cards below the cut (a card is two triangles, kept or dropped together) and the
    side branches that carried them (bark between 1.8 m and the cut, away from the trunk axis)."""
    y = pos[:, 1]
    if leaf:
        quads = idx[:len(idx) // 6 * 6].reshape(-1, 6)
        keep = y[quads].mean(axis=1) >= cut
        return quads[keep].reshape(-1)
    tris = idx.reshape(-1, 3)
    c = pos[tris].mean(axis=1)
    side = (c[:, 1] > 1.8) & (c[:, 1] < cut) & (np.hypot(c[:, 0], c[:, 2]) > 0.6)
    return tris[~side].reshape(-1)


def compact(idx, *arrays):
    used, inverse = np.unique(idx, return_inverse=True)
    return inverse.astype(np.uint32), [a[used] for a in arrays]


def lod1_leaves(idx, pos):
    """One card in LOD1_KEEP, grown LOD1_GROW times about its own centre (the browser's fattenFoliage idea): the far crown keeps
    its coverage with a third of the cards."""
    quads = idx.reshape(-1, 6)[::LOD1_KEEP]
    new_pos = pos.copy()
    for q in quads:
        verts = np.unique(q)
        centre = pos[verts].mean(axis=0)
        for v in verts:
            new_pos[v] = centre + (pos[v] - centre) * LOD1_GROW
    return quads.reshape(-1), new_pos


def part_bytes(lod, leaf, slice_, pos, nrm, uv, occ, idx):
    n, m = len(pos), len(idx)
    head = struct.pack('<BBHII', lod, leaf, slice_, n, m) + struct.pack('<6f', *pos.min(axis=0), *pos.max(axis=0))
    return (head + pos.astype('<f4').tobytes() + nrm.astype('<f4').tobytes() + uv.astype('<f4').tobytes()
            + occ.astype('<f4').tobytes() + idx.astype('<u4').tobytes())


def build_model(path, spec):
    doc, binary = read_glb(path)
    parts, textures = [], {}
    for prim in doc['meshes'][0]['primitives']:
        mat = doc['materials'][prim['material']]
        leaf = 1 if (mat.get('alphaMode') == 'MASK' or 'Foliage' in mat['name']) else 0
        a = prim['attributes']
        pos = accessor(doc, binary, a['POSITION']).astype(np.float64)
        nrm = accessor(doc, binary, a['NORMAL']).astype(np.float64)
        uv = accessor(doc, binary, a['TEXCOORD_0']).astype(np.float64)
        idx = accessor(doc, binary, prim['indices']).reshape(-1).astype(np.int64)
        assert prim.get('mode', 4) == 4
        idx = prune(pos, idx, spec['cut'], leaf)
        idx, (pos, nrm, uv) = compact(idx, pos, nrm, uv)
        if leaf:
            lo, hi = pos.min(axis=0), pos.max(axis=0)
            centre = (lo + hi) / 2
            radius = np.maximum((hi - lo) / 2, 1e-3)
            out = (pos - centre) / radius
            reach = np.linalg.norm(out, axis=1)
            radial = out / np.maximum(reach[:, None], 1e-6)
            radial[:, 1] = radial[:, 1] * 0.8 + 0.2
            nrm = nrm * (1 - BEND) + radial * BEND
            nrm /= np.maximum(np.linalg.norm(nrm, axis=1, keepdims=True), 1e-6)
            occ = np.clip(0.45 + 0.55 * reach ** 1.5 + 0.12 * (pos[:, 1] - lo[1]) / (hi[1] - lo[1]), 0.45, 1.0)
        else:
            occ = np.ones(len(pos))
        slice_ = spec['slice'] if leaf else 0
        parts.append(part_bytes(0, leaf, slice_, pos, nrm, uv, occ, idx))
        if leaf:
            idx1, pos1 = lod1_leaves(idx, pos)
            idx1, (p1, n1, u1, o1) = compact(idx1, pos1, nrm, uv, occ)
            parts.append(part_bytes(1, leaf, slice_, p1, n1, u1, o1, idx1))
        else:
            parts.append(part_bytes(1, leaf, slice_, pos, nrm, uv, occ, idx))
        pbr = mat['pbrMetallicRoughness']
        textures[leaf] = (image(doc, binary, doc['textures'][pbr['baseColorTexture']['index']]['source']),
                          image(doc, binary, doc['textures'][mat['normalTexture']['index']]['source']))
    blob = b'OCTR' + struct.pack('<II', 1, len(parts)) + b''.join(parts)
    return blob, textures


def bleed(img):
    """Colour into the cut-out: each transparent texel takes the alpha-weighted mean of its neighbourhood (push-pull), so the
    mips of a card fade to leaf colour, not to black."""
    a = np.asarray(img, dtype=np.float64) / 255.0
    rgb, alpha = a[..., :3], a[..., 3:4]
    filled, weight = rgb * alpha, alpha.copy()
    levels = []
    cur_c, cur_w = filled, weight
    while cur_c.shape[0] > 1:
        h, w = cur_c.shape[0] // 2, cur_c.shape[1] // 2
        cur_c = cur_c[:h * 2, :w * 2].reshape(h, 2, w, 2, 3).sum(axis=(1, 3))
        cur_w = cur_w[:h * 2, :w * 2].reshape(h, 2, w, 2, 1).sum(axis=(1, 3))
        levels.append((cur_c, cur_w))
    colour = levels[-1][0] / np.maximum(levels[-1][1], 1e-6)
    for c, w in reversed(levels[:-1]):
        colour = np.repeat(np.repeat(colour, 2, axis=0), 2, axis=1)[:c.shape[0], :c.shape[1]]
        mean = c / np.maximum(w, 1e-6)
        k = np.clip(w, 0, 1)
        colour = mean * k + colour * (1 - k)
    colour = np.repeat(np.repeat(colour, 2, axis=0), 2, axis=1)[:rgb.shape[0], :rgb.shape[1]]
    out = np.where(alpha > 0.02, rgb, colour)
    return Image.fromarray(np.dstack([out, alpha]).clip(0, 1).__mul__(255).round().astype(np.uint8), 'RGBA')


def strips(textures):
    """bark (slice 0), oak leaves (1), conifer leaves (2), SIZE px each, top slice first."""
    albedo = Image.new('RGBA', (SIZE, SIZE * 3))
    normal = Image.new('RGB', (SIZE, SIZE * 3))
    order = [textures['oak'][0], textures['oak'][1], textures['conifer'][1]]
    for i, (base, nrm) in enumerate(order):
        base = base.convert('RGBA').resize((SIZE, SIZE), Image.LANCZOS)
        if i:
            base = bleed(base)
        else:
            base.putalpha(255)
        albedo.paste(base, (0, i * SIZE))
        normal.paste(nrm.convert('RGB').resize((SIZE, SIZE), Image.LANCZOS), (0, i * SIZE))
    return albedo, normal


def png_bytes(img):
    buf = io.BytesIO()
    img.save(buf, 'PNG', optimize=True)
    return buf.getvalue()


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--opencity', required=True)
    parser.add_argument('--check', action='store_true')
    args = parser.parse_args()
    src = os.path.join(args.opencity, 'public', 'tree-assets')
    outputs, textures = {}, {}
    for name, spec in MODELS.items():
        blob, tex = build_model(os.path.join(src, spec['file']), spec)
        outputs[f'{name}.bytes'] = blob
        textures[name] = tex
    albedo, normal = strips(textures)
    outputs['trees_albedo.png'] = png_bytes(albedo)
    outputs['trees_nrm.png'] = png_bytes(normal)
    outputs['LICENSE-EZ-TREE-MIT.txt'] = open(os.path.join(src, 'LICENSE-EZ-TREE-MIT.txt'), 'rb').read()
    drift = []
    for file, data in outputs.items():
        path = os.path.join(OUT, file)
        if args.check:
            old = open(path, 'rb').read() if os.path.exists(path) else None
            if old != data:
                drift.append(file)
            continue
        os.makedirs(OUT, exist_ok=True)
        with open(path, 'wb') as f:
            f.write(data)
        print(f'build_trees: {file} {len(data) / 1e6:.2f} MB sha256 {hashlib.sha256(data).hexdigest()[:12]}')
    if args.check:
        print('build_trees: ' + ('up to date' if not drift else 'DRIFT in ' + ', '.join(drift)))
        sys.exit(1 if drift else 0)


if __name__ == '__main__':
    main()
