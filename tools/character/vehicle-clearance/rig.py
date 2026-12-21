"""The player skeleton, the raw takes (tools/character/bake-vehicle-clips.mjs) and the car models, all in the glTF car frame
(+Z forward, +Y up, driver door at -X).
"""

import json, os, pickle, numpy as np, glb
from pathlib import Path

OCU = str(Path(__file__).resolve().parents[3]).replace("\\", "/") + "/"
CACHE = OCU + ".cache/character/"
WORK = CACHE + "clearance/"
os.makedirs(WORK, exist_ok=True)
J, B = glb.load(CACHE + "player-cc.glb")
JV, BV = glb.load(CACHE + "player-vehicles.glb")
NAMES = [n.get("name") for n in J["nodes"]]
IDX = {n: i for i, n in enumerate(NAMES)}
RW, PAR = glb.worlds(J)
ORDER = []


def depth(i):
    return 0 if PAR[i] is None else 1 + depth(PAR[i])


ORDER = sorted([i for i in range(54)], key=depth)
REST_T = np.array([J["nodes"][i].get("translation", [0, 0, 0]) for i in range(54)], float)
REST_Q = np.array([J["nodes"][i].get("rotation", [0, 0, 0, 1]) for i in range(54)], float)
META = json.load(open(OCU + ".cache/character/player-vehicles.raw.json", encoding="utf-8"))
CL = {c["name"]: c for c in META["clips"]}
CARS = ("mote_hatch", "vireo_coupe", "halden_suv", "linden_saloon", "skarv_gt", "tolvan_box")
# the takes' short names (veh_<short>_*, bake-vehicle-clips.mjs CARS)
CID = {c.split("_")[0]: c for c in CARS}
BONES = {
    "Hips": "pelvis",
    "Spine": "spine_01",
    "Chest": "spine_02",
    "UpperChest": "spine_03",
    "Neck": "neck_01",
    "Head": "head",
    "LeftUpperArm": "upperarm_l",
    "LeftLowerArm": "lowerarm_l",
    "LeftHand": "hand_l",
    "RightUpperArm": "upperarm_r",
    "RightLowerArm": "lowerarm_r",
    "RightHand": "hand_r",
    "LeftUpperLeg": "thigh_l",
    "LeftLowerLeg": "calf_l",
    "LeftFoot": "foot_l",
    "RightUpperLeg": "thigh_r",
    "RightLowerLeg": "calf_r",
    "RightFoot": "foot_r",
}


# Takes played on another clock than the bake's: (take's time, raw take's time) knots, the same clock before the first and after
# the last, monotone cubic between them. The Tolvan's door must stand full open for the climb (solve.WIDE) and its swing is held
# to the game's door speed: 0.95 of it comes at 1.85 s at best, and CarEntry.OpenAt holds a carjack's pull-out there. The raw take
# is on its first step by then (1.5 s), so its enter waits on the ground from 1.3 s to 1.95 s while the door swings, then climbs
# up to 1.4 times as fast to 4.0 s
RETIME = {f"veh_tolvan_enter_{s}": ((1.3, 1.3), (1.55, 1.43), (1.95, 1.48), (2.25, 1.8), (4.0, 4.0)) for s in "dp"}


def clock(name):
    """the raw take's time at each of the take's frames (None: the same)"""
    k = RETIME.get(name)
    if not k:
        return None
    from scipy.interpolate import CubicHermiteSpline, PchipInterpolator

    c = _raw[name]
    a, b = np.array(k, float).T
    d = PchipInterpolator(a, b).derivative()(a)
    d[0] = d[-1] = 1.0  # meets the bake's clock with its speed
    t = np.arange(c["frames"]) / META["fps"]
    return np.where((t <= a[0]) | (t >= a[-1]), t, np.clip(CubicHermiteSpline(a, b, d)(t), b[0], b[-1]))


def retime(name):
    """a raw take's time (s) on the take's own clock: its keys (takes.EDIT, CFG) are written against the raw take"""
    u = clock(name)
    if u is None:
        return lambda t: t
    s = np.arange(len(u)) / META["fps"]
    return lambda t: float(np.interp(t, u, s)) if np.ndim(t) == 0 else np.interp(t, u, s)


def _at(v, u, fps, quat=False):
    """a track (frames x k) at the raw times u: linear, or nlerp for quaternions"""
    i = np.clip(np.floor(u * fps).astype(int), 0, len(v) - 1)
    j = np.minimum(i + 1, len(v) - 1)
    w = (u * fps - i)[:, None]
    a, b = v[i], v[j]
    if quat:
        b = b * np.where((a * b).sum(1, keepdims=True) < 0, -1, 1)
        q = a + (b - a) * w
        return q / np.linalg.norm(q, axis=1, keepdims=True)
    return a + (b - a) * w


def _retimed(c):
    """the clip's metadata on its own clock: tracks resampled, events and contact windows moved"""
    u = clock(c["name"])
    if u is None:
        return c
    fps = META["fps"]
    o = dict(c)
    for k in ("root", "door", "handL", "handR", "handLW", "handRW", "hips"):
        v = np.array(c[k], float)
        n = len(v) // c["frames"]
        o[k] = _at(v.reshape(c["frames"], n), u, fps).ravel().tolist()
    for k in ("handLDoor", "handRDoor"):
        o[k] = [c[k][min(len(c[k]) - 1, int(round(x * fps)))] for x in u]
    t = retime(c["name"])
    d = c["duration"]
    o["events"] = [dict(e, t=round(t(e["t"]), 4)) for e in c["events"]]
    for k in ("contactsLeft", "contactsRight"):
        o[k] = [round(t(x * d) / d, 4) for x in c[k]]
    return o


_raw = dict(CL)
CL = {n: _retimed(c) for n, c in CL.items()}


def anim(name):
    a = next(a for a in JV["animations"] if a["name"] == name)
    rot = {}
    tr = None
    u = clock(name)
    for ch in a["channels"]:
        v = glb.acc(JV, BV, a["samplers"][ch["sampler"]]["output"]).astype(float)
        if u is not None:
            v = _at(v[: _raw[name]["frames"]], u, META["fps"], ch["target"]["path"] == "rotation")
        if ch["target"]["path"] == "rotation":
            rot[ch["target"]["node"]] = v
        else:
            tr = (ch["target"]["node"], v)
    return rot, tr


def qmul(a, b):
    ax, ay, az, aw = np.moveaxis(a, -1, 0)
    bx, by, bz, bw = np.moveaxis(b, -1, 0)
    return np.stack(
        [
            aw * bx + ax * bw + ay * bz - az * by,
            aw * by - ax * bz + ay * bw + az * bx,
            aw * bz + ax * by - ay * bx + az * bw,
            aw * bw - ax * bx - ay * by - az * bz,
        ],
        -1,
    )


def qrot(q, v):
    u = q[..., :3]
    w = q[..., 3:]
    t = 2 * np.cross(u, v)
    return v + w * t + np.cross(u, t)


def fk(name):
    """world (car frame) positions and rotations: frames x 54"""
    rot, (rn, rt) = anim(name)
    c = CL[name]
    F = c["frames"]
    R = np.array(c["root"]).reshape(-1, 4)
    P = np.zeros((F, 54, 3))
    Q = np.zeros((F, 54, 4))
    for i in ORDER:
        q = rot[i][:F] if i in rot else np.broadcast_to(REST_Q[i], (F, 4))
        t = rt[:F] if i == rn else np.broadcast_to(REST_T[i], (F, 3))
        if PAR[i] is None:
            P[:, i] = t
            Q[:, i] = q
        else:
            p = PAR[i]
            P[:, i] = P[:, p] + qrot(Q[:, p], t)
            Q[:, i] = qmul(Q[:, p], q)
    h = R[:, 3] / 2
    y = np.stack([0 * h, np.sin(h), 0 * h, np.cos(h)], -1)[:, None]
    P = qrot(np.broadcast_to(y, Q.shape), P) + R[:, None, :3]
    Q = qmul(np.broadcast_to(y, Q.shape), Q)
    return P, Q


def solved(name):
    """a solved take: as finish.py left it, or as takes.py and across.py did"""
    fn = WORK + name + ".fin.pkl"
    return pickle.load(open(fn if os.path.exists(fn) else WORK + name + ".pkl", "rb"))


def skin_points():
    sk = J["skins"][0]
    jn = sk["joints"]
    ibm = glb.acc(J, B, sk["inverseBindMatrices"]).reshape(-1, 4, 4).transpose(0, 2, 1)
    own = {}
    for b, n in BONES.items():
        own[IDX[n]] = b

    def owner(i):
        while i is not None:
            if i in own:
                return i
            i = PAR[i]

    pts = {b: [] for b in BONES}
    allv = []
    mats = []
    for m in J["meshes"]:
        for pr in m["primitives"]:
            v = glb.acc(J, B, pr["attributes"]["POSITION"]).astype(float)
            js = glb.acc(J, B, pr["attributes"]["JOINTS_0"])
            ws = glb.acc(J, B, pr["attributes"]["WEIGHTS_0"])
            k = ws.argmax(1)
            jb = js[np.arange(len(v)), k]
            for s in np.unique(jb):
                n = jn[s]
                o = owner(n)
                if o is None:
                    continue
                M = RW[n] @ ibm[s]
                w = (M @ np.c_[v[jb == s], np.ones((jb == s).sum())].T).T[:, :3]
                R = np.array(RW[o][:3, :3])
                pts[own[o]].append((w - RW[o][:3, 3]) @ R)  # into the bone's frame
                allv.append(w)
    return {b: np.concatenate(p) for b, p in pts.items()}


def skin_rest():
    """every skinned vertex in the rest pose, its outward normal, the joint that moves it most, its mesh"""
    sk = J["skins"][0]
    jn = np.array(sk["joints"])
    ibm = glb.acc(J, B, sk["inverseBindMatrices"]).reshape(-1, 4, 4).transpose(0, 2, 1)
    bind = np.array([RW[n] for n in jn]) @ ibm
    V, N, O, K = [], [], [], []
    for m in J["meshes"]:
        if m["name"].startswith(("Teeth", "Tongue", "Eye")):
            continue
        for pr in m["primitives"]:
            v = glb.acc(J, B, pr["attributes"]["POSITION"]).astype(float)
            n = glb.acc(J, B, pr["attributes"]["NORMAL"]).astype(float)
            j = glb.acc(J, B, pr["attributes"]["JOINTS_0"]).astype(int)
            w = glb.acc(J, B, pr["attributes"]["WEIGHTS_0"]).astype(float)
            M = np.einsum("vk,vkij->vij", w / w.sum(1, keepdims=True), bind[j])
            V.append(np.einsum("vij,vj->vi", M[:, :3, :3], v) + M[:, :3, 3])
            n = np.einsum("vij,vj->vi", M[:, :3, :3], n)
            N.append(n / np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-9))
            O.append(jn[j[np.arange(len(v)), w.argmax(1)]])
            K += [m["name"]] * len(v)
    return np.concatenate(V), np.concatenate(N), np.concatenate(O), np.array(K)


def fit(q):
    mean = q.mean(0)
    d = q - mean
    w, v = np.linalg.eigh(d.T @ d)
    ax = v[:, -1]
    al = d @ ax
    rad = np.linalg.norm(d - np.outer(al, ax), axis=1)
    rad.sort()
    r = max(0.01, rad[int(np.ceil(0.9 * len(rad))) - 1])
    lo, hi = al.min(), al.max()
    L = max(hi - lo, 2 * r)
    return mean + ax * (lo + hi) / 2, ax, r, L


EXT = ("Paint", "Trim_GlossBlack", "Plastic_Textured", "Metal_Chrome", "Rubber", "Plate", "Cavity_Black", "Headliner")


# per car, more of the outside under other names: the GT and the saloon's window chrome and mirrors; the Tolvan's box, step
# well, chassis and front wheel (its door is over the wheel: the climbing foot passes the tyre)
MORE = dict(
    linden_saloon=("Chrome_Bright", "Mirror_Glass"),
    skarv_gt=("Chrome_Bright", "Mirror_Glass"),
    tolvan_box=("Box_Skin", "Metal_Alu", "Bumper_Steel", "Chassis_Black", "Rubber_Tire", "Wheel_Steel"),
)


def exterior(m, c=None):
    return m in EXT or m.startswith(("Glass", "Lens_", "Lamp_")) or m in MORE.get(c, ())


_cars = {}


def car(c):
    if c in _cars:
        return _cars[c]
    j, b = glb.load(OCU + f"Assets/OpenCity/Imported/Vehicles/Resources/CarModels/{c}.glb")
    W, p = glb.worlds(j)
    out = []
    for i, n in enumerate(j["nodes"]):
        if "mesh" not in n:
            continue
        door = None
        k = i
        while k is not None:
            if j["nodes"][k]["name"].startswith("Door_"):
                door = j["nodes"][k]["name"]
            k = p[k]
        for q in j["meshes"][n["mesh"]]["primitives"]:
            m = j["materials"][q["material"]]["name"]
            v = glb.acc(j, b, q["attributes"]["POSITION"]).astype(float)
            v = (W[i] @ np.c_[v, np.ones(len(v))].T).T[:, :3]
            t = glb.acc(j, b, q["indices"]).reshape(-1, 3)
            out.append(dict(node=n["name"], mat=m, door=door, tri=v[t], ext=exterior(m, c)))
    _cars[c] = (out, json.load(open(OCU + f"Assets/OpenCity/Vehicles/Resources/CarEntry/{c}.json")))
    return _cars[c]
