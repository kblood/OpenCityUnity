# OCCAR1 car meshes (tools/traffic/export_cars.py, read by Assets/OpenCity/Traffic/Runtime/Core/CarMeshData.cs): read, write, check and repair.
#
#   python tools/traffic/occar.py check  <file.bytes>...   prints vertices, triangles, zero normals, degenerate triangles; exit 1 on a problem
#   python tools/traffic/occar.py repair <file.bytes>...   rewrites each file repaired (see repair below)
#
# Plain Python (no Blender): export_cars.py imports it to repair what it writes, and the committed files can be repaired in place.
import math, struct, sys

MAGIC = b'OCCAR1\0\0'


def read(path):
    b = open(path, 'rb').read()
    if b[:8] != MAGIC: raise ValueError(f'{path}: not an OCCAR1 car mesh')
    nv, ni = struct.unpack_from('<II', b, 8)
    head = struct.unpack_from('<4f', b, 16)
    o = 32
    verts = []
    for _ in range(nv):
        verts.append(struct.unpack_from('<6fB', b, o)); o += 25
    index = list(struct.unpack_from('<%dH' % ni, b, o))
    return head, verts, index


def write(path, head, verts, index):
    with open(path, 'wb') as f:
        f.write(MAGIC)
        f.write(struct.pack('<II', len(verts), len(index)))
        f.write(struct.pack('<4f', *head))
        for v in verts: f.write(struct.pack('<6fB', *v))
        for i in index: f.write(struct.pack('<H', i))


def face(verts, a, b, c):
    """The face normal times twice the area (OpenCity frame: right-handed, counter-clockwise from the front)."""
    pa, pb, pc = verts[a][:3], verts[b][:3], verts[c][:3]
    u = [pb[k] - pa[k] for k in range(3)]; v = [pc[k] - pa[k] for k in range(3)]
    return (u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0])


def length(n):
    return math.sqrt(sum(x * x for x in n)) if all(math.isfinite(x) for x in n) else float('nan')


def problems(verts, index):
    """Zero (or not finite) vertex normals used by a triangle with area, and triangles without area."""
    zero = {i for i, v in enumerate(verts) if not (length(v[3:6]) > 0.5)}
    flat = drawn = 0
    for t in range(0, len(index), 3):
        a, b, c = index[t:t + 3]
        if not (length(face(verts, a, b, c)) > 1e-10): flat += 1; continue
        if a in zero or b in zero or c in zero: drawn += 1
    return len(zero), drawn, flat


def repair(verts, index):
    """
    Drops the triangles without area (a decimated mesh keeps collapsed ones) and gives a zero normal the area-weighted normal of its
    triangles. A triangle whose corners carry zero normals draws NaN in a shader that normalises the interpolated normal (URP does,
    per pixel); on LOW the NaN went through the bloom as a white blob (lane U6, the decimated Mote far mesh).
    """
    keep = []
    for t in range(0, len(index), 3):
        a, b, c = index[t:t + 3]
        if length(face(verts, a, b, c)) > 1e-10: keep += [a, b, c]
    sums = {}
    for t in range(0, len(keep), 3):
        a, b, c = keep[t:t + 3]
        n = face(verts, a, b, c)
        for i in (a, b, c):
            if not (length(verts[i][3:6]) > 1e-3):
                s = sums.setdefault(i, [0.0, 0.0, 0.0])
                for k in range(3): s[k] += n[k]
    out = list(verts)
    for i, s in sums.items():
        l = length(s)
        n = [x / l for x in s] if l > 1e-20 else [0.0, 1.0, 0.0]
        out[i] = tuple(verts[i][:3]) + tuple(n) + (verts[i][6],)
    # vertices no triangle uses any more stay (indices keep their meaning); a zero normal there is never drawn
    for i, v in enumerate(out):
        l = length(v[3:6])
        if not (l > 1e-3): out[i] = tuple(v[:3]) + (0.0, 1.0, 0.0) + (v[6],)
        elif abs(l - 1) > 1e-3: out[i] = tuple(v[:3]) + tuple(x / l for x in v[3:6]) + (v[6],)  # short normals: unit length
    return out, keep


def main(argv):
    if len(argv) < 2 or argv[0] not in ('check', 'repair'):
        print(__doc__ or 'usage: occar.py check|repair <file.bytes>...'); return 2
    bad = 0
    for path in argv[1:]:
        head, verts, index = read(path)
        if argv[0] == 'repair':
            verts2, index2 = repair(verts, index)
            write(path, head, verts2, index2)
            z, d, f = problems(verts2, index2)
            print(f'{path}: repaired, {len(index) // 3} -> {len(index2) // 3} triangles; zero normals {z}, drawn with a zero normal {d}, without area {f}')
            verts, index = verts2, index2
        z, d, f = problems(verts, index)
        print(f'{path}: {len(verts)} vertices, {len(index) // 3} triangles, zero normals {z}, triangles drawn with a zero normal {d}, without area {f}')
        if z or d or f: bad += 1
    return 1 if bad else 0


if __name__ == '__main__':
    sys.exit(main(sys.argv[1:]))
