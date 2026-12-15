"""The truth the capsules stand for: the player's real skin (body and clothes, blended over the joints as the game skins them)
against the car's real triangles.

  python tools/character/vehicle-clearance/skin.py            every solved take: skin into the car, hands from what they hold
  python tools/character/vehicle-clearance/skin.py vireo enter d

A vertex is in the car when a sheet lies between it and the middle of its limb; how deep is measured along the sheet's normal.
"""

import sys, pickle
import numba as nb
from cars import *

SHEETS = EXT + ("Metal_Bright", "Trim_SatinBlack")


def sheet(m):
    return m in SHEETS or m.startswith(("Glass", "Lens_", "Lamp_"))


def _load():
    sk = J["skins"][0]
    jn = np.array(sk["joints"])
    ibm = glb.acc(J, B, sk["inverseBindMatrices"]).reshape(-1, 4, 4).transpose(0, 2, 1).astype(float)
    V, N, W, U, M = [], [], [], [], []
    for m in J["meshes"]:
        if m["name"].startswith(("Teeth", "Tongue", "Eye", "Hair")):
            continue
        for pr in m["primitives"]:
            v = glb.acc(J, B, pr["attributes"]["POSITION"]).astype(float)
            V.append(v)
            N.append(jn[glb.acc(J, B, pr["attributes"]["JOINTS_0"]).astype(int)])
            w = glb.acc(J, B, pr["attributes"]["WEIGHTS_0"]).astype(float)
            W.append(w / w.sum(1, keepdims=True))
            M += [m["name"]] * len(v)
    V, N, W = np.concatenate(V), np.concatenate(N), np.concatenate(W)
    back = np.zeros((54, 4, 4))
    for k, n in enumerate(jn):
        if n < 54:
            back[n] = ibm[k]
    return V, N, W, back, np.array(M)


SV, SJ, SW, IBM, SM = _load()
OWN = SJ[np.arange(len(SV)), SW.argmax(1)]
# skinning: every vertex in the frames of its (up to four) joints, offline
LOC = np.einsum("vkij,vj->vki", IBM[SJ][..., :3, :], np.c_[SV, np.ones(len(SV))])
# each vertex' place on the line through its limb
_P = RW_P = np.array([m[:3, 3] for m in RW[:54]])
_rest = np.einsum("vk,vki->vi", SW, np.einsum("vkij,vkj->vki", np.array([m[:3, :3] for m in RW[:54]])[SJ], LOC) + _P[SJ])
AXB = np.full(len(SV), -1)
AXS = np.zeros(len(SV))
for b in range(54):
    mine = np.flatnonzero(OWN == b)
    best = np.full(len(mine), 9.0)
    for c in range(54):
        if PAR[c] != b or np.linalg.norm(_P[c] - _P[b]) < 3e-3:
            continue
        d = _P[c] - _P[b]
        t = np.clip((_rest[mine] - _P[b]) @ d / (d @ d), 0, 1)
        e = np.linalg.norm(_rest[mine] - _P[b] - t[:, None] * d, axis=1)
        k = e < best
        best[k] = e[k]
        AXB[mine[k]] = c
        AXS[mine[k]] = t[k]
MID = np.zeros((len(SV), 3))
for b in range(54):
    mine = np.flatnonzero((OWN == b) & (AXB < 0))
    if len(mine):
        MID[mine] = (_rest[mine].mean(0) - _P[b]) @ np.array(RW[b][:3, :3])


def verts(P, Q, pick=slice(None)):
    """the skin, frames x vertices x 3"""
    j, w, l = SJ[pick], SW[pick], LOC[pick]
    out = 0
    for k in range(j.shape[1]):
        out = out + w[None, :, k, None] * (qrot(Q[:, j[:, k]], np.broadcast_to(l[None, :, k], (len(P),) + l[:, k].shape)) + P[:, j[:, k]])
    return out


def cores(P, Q, pick=slice(None)):
    """the middle of each vertex' limb"""
    o, c, s = OWN[pick], AXB[pick], AXS[pick][None, :, None]
    a = P[:, o]
    b = np.where((c >= 0)[None, :, None], P[:, np.maximum(c, 0)], a)
    m = a + qrot(Q[:, o], np.broadcast_to(MID[pick], a.shape))
    return np.where((c >= 0)[None, :, None], a + (b - a) * s, m)


@nb.njit(cache=True)
def _grid(tri, lo, h, n):
    cnt = np.zeros(n[0] * n[1] * n[2] + 1, np.int64)
    for rnd in range(2):
        if rnd == 1:
            s = 0
            for i in range(len(cnt)):
                c = cnt[i]
                cnt[i] = s
                s += c
            idx = np.zeros(s, np.int32)
            at = cnt.copy()
        for t in range(len(tri)):
            a = np.zeros(3, np.int64)
            b = np.zeros(3, np.int64)
            for k in range(3):
                a[k] = max(0, min(n[k] - 1, int((min(tri[t, 0, k], tri[t, 1, k], tri[t, 2, k]) - lo[k]) / h)))
                b[k] = max(0, min(n[k] - 1, int((max(tri[t, 0, k], tri[t, 1, k], tri[t, 2, k]) - lo[k]) / h)))
            for i in range(a[0], b[0] + 1):
                for j in range(a[1], b[1] + 1):
                    for l in range(a[2], b[2] + 1):
                        c = (i * n[1] + j) * n[2] + l
                        if rnd == 0:
                            cnt[c] += 1
                        else:
                            idx[at[c]] = t
                            at[c] += 1
    return cnt, idx


@nb.njit(cache=True, parallel=False)
def _pierce(tri, lo, h, n, start, idx, A, V):
    """per segment A->V the first sheet it meets: depth of V behind it along the normal, and the triangle"""
    out = np.zeros(len(A))
    who = np.full(len(A), -1, np.int32)
    for r in range(len(A)):
        a, v = A[r], V[r]
        d = v - a
        L = np.sqrt((d * d).sum())
        if L < 1e-4:
            continue
        best = 2.0
        i0 = np.zeros(3, np.int64)
        i1 = np.zeros(3, np.int64)
        ok = True
        for k in range(3):
            i0[k] = int(np.floor((min(a[k], v[k]) - lo[k]) / h))
            i1[k] = int(np.floor((max(a[k], v[k]) - lo[k]) / h))
            if i1[k] < 0 or i0[k] >= n[k]:
                ok = False
            i0[k] = max(0, i0[k])
            i1[k] = min(n[k] - 1, i1[k])
        if not ok:
            continue
        for i in range(i0[0], i1[0] + 1):
            for j in range(i0[1], i1[1] + 1):
                for l in range(i0[2], i1[2] + 1):
                    c = (i * n[1] + j) * n[2] + l
                    for q in range(start[c], start[c + 1]):
                        t = idx[q]
                        p0 = tri[t, 0]
                        e1 = tri[t, 1] - p0
                        e2 = tri[t, 2] - p0
                        px = d[1] * e2[2] - d[2] * e2[1]
                        py = d[2] * e2[0] - d[0] * e2[2]
                        pz = d[0] * e2[1] - d[1] * e2[0]
                        det = e1[0] * px + e1[1] * py + e1[2] * pz
                        if abs(det) < 1e-12:
                            continue
                        s = a - p0
                        u = (s[0] * px + s[1] * py + s[2] * pz) / det
                        if u < 0 or u > 1:
                            continue
                        qx = s[1] * e1[2] - s[2] * e1[1]
                        qy = s[2] * e1[0] - s[0] * e1[2]
                        qz = s[0] * e1[1] - s[1] * e1[0]
                        w = (d[0] * qx + d[1] * qy + d[2] * qz) / det
                        if w < 0 or u + w > 1:
                            continue
                        f = (e2[0] * qx + e2[1] * qy + e2[2] * qz) / det
                        if 0 < f < 1 and f < best:
                            best = f
                            nx = e1[1] * e2[2] - e1[2] * e2[1]
                            ny = e1[2] * e2[0] - e1[0] * e2[2]
                            nz = e1[0] * e2[1] - e1[1] * e2[0]
                            m = np.sqrt(nx * nx + ny * ny + nz * nz)
                            out[r] = (1 - f) * abs(d[0] * nx + d[1] * ny + d[2] * nz) / m
                            who[r] = t
    return out, who


class Sheets:
    """the car's outside as triangles, the moving door apart (in its closed frame)"""

    def __init__(s, c, door, pick=sheet):
        s.c, s.door = c, door
        parts = [p for p in car(c)[0] if pick(p["mat"])]
        s.sets = []
        for mine in (False, True):
            ps = [p for p in parts if (p["door"] == door and bool(door)) == mine]
            if not ps:
                continue
            tri = np.concatenate([p["tri"] for p in ps])
            lab = np.concatenate([[f"{p['node']}/{p['mat']}"] * len(p["tri"]) for p in ps])
            lo = tri.min((0, 1)) - 0.01
            n = np.ceil((tri.max((0, 1)) + 0.01 - lo) / 0.05).astype(np.int64)
            s.sets.append((mine, tri, lab, lo, n) + _grid(tri, lo, 0.05, n))

    def pierce(s, A, V, f):
        """frames x vertices: how deep, and in what"""
        D = np.zeros(A.shape[:2])
        L = np.full(A.shape[:2], "", dtype=object)
        for mine, tri, lab, lo, n, start, idx in s.sets:
            a, v = A, V
            if mine:
                a, v = (doorframe(s.c, s.door, -f[:, None], x) for x in (A, V))
            d, w = _pierce(tri, lo, 0.05, n, start, idx, a.reshape(-1, 3).copy(), v.reshape(-1, 3).copy())
            d, w = d.reshape(D.shape), w.reshape(D.shape)
            k = d > D
            D[k] = d[k]
            L[k] = lab[w[k]]
        return D, L


HANDV = {
    sd: np.flatnonzero([NAMES[b].endswith("_" + sd) and NAMES[b].startswith(("hand", "index", "middle", "ring", "pinky", "thumb")) for b in OWN])
    for sd in "lr"
}


def takes(name):
    d = solved(name)
    c = CL.get(name)
    return d["P"], d["Q"], np.asarray(d.get("door", np.zeros(len(d["P"])))), c


def check(name, every=2, top=6):
    P, Q, f, c = takes(name)
    cid = {"mote": "mote_hatch", "vireo": "vireo_coupe", "halden": "halden_suv"}[name.split("_")[1]]
    S = Sheets(cid, c["doorNode"] if c else "")
    i = np.arange(0, len(P), every)
    pick = np.arange(0, len(SV), 1)
    D = np.zeros((len(i), len(pick)))
    L = np.full(D.shape, "", dtype=object)
    for k in range(0, len(i), 40):
        j = i[k : k + 40]
        D[k : k + 40], L[k : k + 40] = S.pierce(cores(P[j], Q[j], pick), verts(P[j], Q[j], pick), f[j])
    by = {}
    for b in np.unique(OWN):
        m = OWN[pick] == b
        u = np.unravel_index(D[:, m].argmax(), (len(i), m.sum()))
        v = D[:, m][u]
        if v > 0.003:
            by[NAMES[b]] = (v, i[u[0]] / FPS, L[:, m][u])
    print(f"{name}: skin {D.max()*100:.1f} cm deep, {(D.max(1) > 0.02).sum()} of {len(i)} frames over 2 cm")
    for b, (v, t, l) in sorted(by.items(), key=lambda k: -k[1][0])[:top]:
        print(f"    {b} {v*100:.1f} cm @{t:.2f} {l}")
    return D


if __name__ == "__main__":
    a = sys.argv[1:]
    names = ["veh_" + "_".join(a)] if a else [n[:-4] for n in sorted(os.listdir(WORK)) if n.startswith("veh_") and n.endswith(".pkl") and ".fin" not in n]
    for n in names:
        check(n)
