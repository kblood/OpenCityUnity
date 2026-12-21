"""The body as capsules fitted to its skin, the cars as surface samples, and how deep one is in the other."""

import os, time, torch
from scipy.spatial import cKDTree
from rig import *
from scipy.interpolate import BSpline

torch.set_num_threads(int(os.environ.get("U5E_THREADS", "1")))
FPS = 60
WK = int(os.environ.get("U5E_THREADS", "1"))


def sample(tri, h=0.012):
    out = []
    a, b, c = tri[:, 0], tri[:, 1], tri[:, 2]
    n = np.maximum(
        1, np.ceil(np.maximum.reduce([np.linalg.norm(b - a, axis=1), np.linalg.norm(c - b, axis=1), np.linalg.norm(a - c, axis=1)]) / h)
    ).astype(int)
    for k in np.unique(n):
        m = n == k
        i, j = np.meshgrid(range(k + 1), range(k + 1))
        s = i + j <= k
        u = (i[s] / k)[None, :, None]
        v = (j[s] / k)[None, :, None]
        out.append((a[m][:, None] * (1 - u - v) + b[m][:, None] * u + c[m][:, None] * v).reshape(-1, 3))
    p = np.concatenate(out)
    _, k = np.unique(np.round(p / 0.004).astype(int), axis=0, return_index=True)
    return p[k]


LIMB = {
    "LeftUpperArm": 2,
    "LeftLowerArm": 2,
    "RightUpperArm": 2,
    "RightLowerArm": 2,
    "LeftUpperLeg": 3,
    "RightUpperLeg": 3,
    "LeftLowerLeg": 2,
    "RightLowerLeg": 2,
}


def capsules():
    """(bone, a, b, r) in the armature's rest frame, from the skinned vertices"""
    pts = skin_points()
    out = []
    for b, p in pts.items():
        M = RW[IDX[BONES[b]]]
        w = (M[:3, :3] @ p.T).T + M[:3, 3]
        if b in ("Hips", "Spine", "Chest", "UpperChest"):
            lo, hi = np.percentile(w, 2, axis=0), np.percentile(w, 98, axis=0)
            r = (hi[2] - lo[2]) / 2
            hw = max(0, (hi[0] - lo[0]) / 2 - r)
            c = (lo + hi) / 2
            out.append((b, c - [hw, 0, 0], c + [hw, 0, 0], r))
        elif b in LIMB:
            # slices across the bone's own axis, from joint to joint
            ch = {"UpperArm": "lowerarm", "LowerArm": "hand", "UpperLeg": "calf", "LowerLeg": "foot"}[
                b.replace("Left", "").replace("Right", "")
            ] + ("_l" if "Left" in b else "_r")
            A = M[:3, 3]
            E = RW[IDX[ch]][:3, 3]
            L = np.linalg.norm(E - A)
            ax = (E - A) / L
            t = (w - A) @ ax / L
            n = LIMB[b]
            for k in range(n):
                m = (t >= k / n - (0.15 if k == 0 else 0.02)) & (t <= (k + 1) / n + (0.15 if k == n - 1 else 0.02))
                q = w[m]
                tt = (q - A) @ ax
                e = q - A - np.outer(tt, ax)
                lo = np.percentile(e, 5, axis=0)
                hi = np.percentile(e, 95, axis=0)
                cc = (lo + hi) / 2
                r = np.percentile(np.linalg.norm(e - cc, axis=1), 85)
                out.append((b, A + ax * L * k / n + cc, A + ax * L * (k + 1) / n + cc, r))
        else:
            c, ax, r, L = fit(p)
            c = M[:3, :3] @ c + M[:3, 3]
            ax = M[:3, :3] @ ax
            h = max(0, L / 2 - r)
            out.append((b, c - ax * h, c + ax * h, r))
    return out


def hands():
    """palm and fingers: (joint, a, b, r) in the rest frame, radii from the skin"""
    sk = J["skins"][0]
    jn = sk["joints"]
    ibm = glb.acc(J, B, sk["inverseBindMatrices"]).reshape(-1, 4, 4).transpose(0, 2, 1)
    m = next(m for m in J["meshes"] if m["name"] == "Body")["primitives"][0]
    v = glb.acc(J, B, m["attributes"]["POSITION"]).astype(float)
    js = glb.acc(J, B, m["attributes"]["JOINTS_0"])
    ws = glb.acc(J, B, m["attributes"]["WEIGHTS_0"])
    dom = np.array(jn)[js[np.arange(len(v)), ws.argmax(1)]]
    w = np.zeros_like(v)
    for n in np.unique(dom):
        M = RW[n] @ ibm[jn.index(n)]
        w[dom == n] = (M @ np.c_[v[dom == n], np.ones((dom == n).sum())].T).T[:, :3]
    out = []
    for s in "lr":
        p = lambda n: RW[IDX[n + "_" + s]][:3, 3]
        H = p("hand")
        for f in ("index", "middle", "ring", "pinky"):
            K = p(f + "_01")
            out.append(("hand_" + s, H + (K - H) * 0.25, K, 0.015))
        for f in ("index", "middle", "ring", "pinky", "thumb"):
            for a, b in (("01", "02"), ("02", "03")):
                out.append((f"{f}_{a}_{s}", p(f"{f}_{a}"), p(f"{f}_{b}"), None))
            n = IDX[f"{f}_03_{s}"]
            q = w[dom == n]
            A = p(f + "_03")
            d = A - p(f + "_02")
            d /= np.linalg.norm(d)
            L = ((q - A) @ d).max()
            out.append((f"{f}_03_{s}", A, A + d * (L - 0.007), None))
    res = []
    seg = lambda q, a, b: np.linalg.norm(q - a - np.outer(np.clip(((q - a) @ (b - a)) / ((b - a) @ (b - a)), 0, 1), b - a), axis=1)
    for k, (n, a, b, r) in enumerate(out):
        mine = [i for i, o in enumerate(out) if o[0] == n]
        q = w[dom == IDX[n]]
        D = np.stack([seg(q, out[i][1], out[i][2]) for i in mine])
        near = D.argmin(0) == mine.index(k)
        d = D[mine.index(k)][near]
        res.append((n, a, b, float(np.percentile(d, 70))))
    return res


def cover(caps, limit=0.008, most=160):
    """balls that touch the skin from inside wherever it stands out of the capsules by more than limit (the upper chest, the
    jacket's hem and pockets, the head)"""
    V, N, O, mesh = skin_rest()
    tree = {m: cKDTree(V[mesh == m]) for m in np.unique(mesh)}
    d = np.full(len(V), 9.0)

    def put(a, e, r):
        v = e - a
        t = np.clip(((V - a) @ v) / max(1e-9, v @ v), 0, 1)
        np.minimum(d, np.linalg.norm(V - a - np.outer(t, v), axis=1) - r, out=d)

    for _, a, e, r in caps:
        put(a, e, r)
    out = []
    while d.max() > limit and len(out) < most:
        i = d.argmax()
        for R in (0.09, 0.075, 0.06, 0.05, 0.04, 0.03, 0.022, 0.015, 0.01, 0.007):
            c = V[i] - N[i] * R
            if tree[mesh[i]].query(c)[0] > R - 0.004:
                break
        out.append((NAMES[O[i]], c, c, R))
        put(c, c, R)
        d[i] = min(d[i], 0)
    return out


CAPS = [(BONES[b], a, e, r) for b, a, e, r in capsules() if "Hand" not in b] + hands()
CAPS += cover(CAPS)
LAB = {v: k for k, v in BONES.items()}
SB = []
SO = []
SR = []
SN = []
SC = []
for k, (b, a, e, r) in enumerate(CAPS):
    M = RW[IDX[b]]
    L = np.linalg.norm(e - a)
    n = max(1, int(np.ceil(L / max(0.02, min(0.04, r * 1.2)))) + 1) if L > 1e-3 else 1
    lab = LAB.get(b) or ("LeftFingers" if b.endswith("_l") else "RightFingers")
    for t in np.linspace(0, 1, n):
        SB.append(IDX[b])
        SO.append(M[:3, :3].T @ (a + (e - a) * t - M[:3, 3]))
        SR.append(r)
        SN.append(lab)
        SC.append(k)
SB = np.array(SB)
SO = np.array(SO)
SR = np.array(SR)
SN = np.array(SN)


LEGACY = ("mote_hatch", "vireo_coupe", "halden_suv")


def volume(c, door):
    """the box the solver samples the car in: its low corner and 2 cm cells (x, y, z). The first three cars keep the box they
    were solved in (seats near z -0.1, roofs under 1.6 m); the others get one as far from their driver's seat and as high
    over their roof edge (the Tolvan's cab is 2.4 m forward and its seat 1.3 m higher)"""
    side = -1 if not door or door.endswith("L") else 1
    x = -1.45 if door == "over" else -2.3 if side < 0 else -0.6
    if c in LEGACY:
        return np.array([x, -0.1, -1.3]), np.array([145, 110, 135])
    a = next(q for q in car(c)[1]["seats"] if q["id"] == "driver")["anchors"]
    dx = 0 if door == "over" else round((a["seat"][0] + 0.38) / 0.02) * 0.02 * -side
    ny = max(110, int(np.ceil((a["roofEdge"][1] + 0.7) / 0.02)))
    return np.array([x + dx, -0.1, round((a["seat"][2] - 1.22) / 0.02) * 0.02]), np.array([145, ny, 135])


class Surf:
    def __init__(s, c, door, hard=False):
        o, e = car(c)
        s.c = c
        s.door = door
        s.lo, s.n = volume(c, door)
        pick = lambda p: (p["ext"] or p["mat"] in ("Trim_SatinBlack", "Metal_Bright"))
        if hard:
            pick = lambda p: (not p["ext"]) and p["mat"] in ("Interior_Plastic", "Interior_SoftTouch")
        z0 = s.lo[2]
        near = lambda t: t[(t[..., 2].max(1) > z0) & (t[..., 2].min(1) < z0 + 2.8)]
        st = [near(p["tri"]) for p in o if pick(p) and p["door"] != door]
        s.static = sample(np.concatenate(st))
        s.ks = cKDTree(s.static)
        dr = [p["tri"] for p in o if pick(p) and p["door"] == door]
        s.dr = sample(np.concatenate(dr)) if door and dr else None
        s.kd = cKDTree(s.dr) if s.dr is not None else None

    H = 0.02

    def grid(s):
        """nearest surface sample per 2 cm cell, static and door (door in its closed frame), in the car's volume(). The file keeps
        the box it was made in and is made again when volume() moves it (the first three's files, from before, have none: theirs
        never moves)"""
        fn = WORK + f'grid-{s.c}-{s.door or "none"}.npz'
        if os.path.exists(fn):
            g = np.load(fn)
            if ("lo" in g and np.allclose(g["lo"], s.lo) and (g["n"] == s.n).all()) or ("lo" not in g and s.c in LEGACY):
                s.gs, s.gd = g["s"], (g["d"] if s.kd is not None else None)
                return
        i = np.stack(np.meshgrid(*[np.arange(k) for k in s.n], indexing="ij"), -1).reshape(-1, 3)
        c = s.lo + (i + 0.5) * s.H
        q = lambda k, N: (lambda r: np.where(np.isfinite(r[0]), r[1], -1).astype(np.int32).reshape(s.n))(
            k.query(c, workers=4, distance_upper_bound=0.22)
        )
        s.gs = q(s.ks, 0)
        s.gd = q(s.kd, 0) if s.kd is not None else None
        np.savez(fn, s=s.gs, d=s.gd if s.gd is not None else 0, lo=s.lo, n=s.n)

    def look(s, g, pts, x):
        i = np.floor((x - s.lo) / s.H).astype(int)
        ok = ((i >= 0) & (i < s.n)).all(-1)
        i = np.clip(i, 0, s.n - 1)
        k = g[i[..., 0], i[..., 1], i[..., 2]]
        ok &= k >= 0
        q = pts[np.maximum(k, 0)]
        d = np.where(ok, np.linalg.norm(x - q, axis=-1), np.inf)
        return d, q

    def near(s, x, f, exact=False):
        """nearest surface point (static, door) for x F,N,3 with the door at f (F)"""
        if not exact:
            if not hasattr(s, "gs"):
                s.grid()
            out = [s.look(s.gs, s.static, x)]
            if s.kd is not None:
                d, q = s.look(s.gd, s.dr, doorframe(s.c, s.door, -f[:, None], x))
                out.append((d, doorframe(s.c, s.door, f[:, None], q)))
            return out
        F, N = x.shape[:2]
        d, i = s.ks.query(x.reshape(-1, 3), workers=WK, distance_upper_bound=0.19)
        i = np.minimum(i, len(s.static) - 1)
        q = s.static[i].reshape(F, N, 3)
        d = d.reshape(F, N)
        if s.kd is None:
            return [(d, q)]
        y = doorframe(s.c, s.door, -f[:, None], x)
        e, k = s.kd.query(y.reshape(-1, 3), workers=WK, distance_upper_bound=0.19)
        k = np.minimum(k, len(s.dr) - 1)
        p = doorframe(s.c, s.door, f[:, None], s.dr[k].reshape(F, N, 3))
        return [(d, q), (e.reshape(F, N), p)]


def doorframe(c, node, f, pts):
    e = car(c)[1]
    d = next(x for x in e["doors"] if x["node"] == node)
    a = d["openAngle"] * f
    s, co = np.sin(a), np.cos(a)
    h = np.array(d["pivot"])
    q = pts - h
    return np.stack([q[..., 0] * co + q[..., 2] * s, q[..., 1], -q[..., 0] * s + q[..., 2] * co], -1) + h


def played_door(c):
    """the door as the game plays the curve: at most 1/openSeconds per real second"""
    f = np.array(c["door"], float)
    out = np.zeros_like(f)
    cur = 0.0
    for i in range(1, len(f)):
        st = 1 / FPS / c["speed"]
        cur += np.clip(f[i] - cur, -st, st)
        out[i] = cur
    return out


def spheres(P, Q):
    return P[:, SB] + qrot(Q[:, SB], np.broadcast_to(SO, (len(P),) + SO.shape))


def report(name, P, Q, f, surf):
    x = spheres(P, Q)
    w = np.full((len(P), len(SB)), -1.0)
    for d, q in surf.near(x, f, True):
        w = np.maximum(w, SR - d)
    if len(P) > 1:
        # and half way to the next frame, where the game's poses lie too
        m = np.full((len(P) - 1, len(SB)), -1.0)
        for d, q in surf.near((x[1:] + x[:-1]) / 2, (f[1:] + f[:-1]) / 2, True):
            m = np.maximum(m, SR - d)
        w[:-1] = np.maximum(w[:-1], m)
    return w


def worst(name, w, dur, top=10):
    by = {}
    for j in range(w.shape[1]):
        b = SN[j]
        i = w[:, j].argmax()
        if b not in by or w[i, j] > by[b][0]:
            by[b] = (w[i, j], i / FPS)
    print(
        name,
        "max",
        round(w.max() * 100, 1),
        "cm frames>2cm",
        int((w.max(1) > 0.02).sum()),
        " ".join(f"{b}:{v*100:.1f}@{t:.2f}" for b, (v, t) in sorted(by.items(), key=lambda k: -k[1][0])[:top] if v > 0),
    )
