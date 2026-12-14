"""The takes of the three cars: what each needs to get round the roof edge, the sill and the door (worked out on the driver's side).

  node tools/character/bake-vehicle-clips.mjs ...          the raw takes into .cache/character
  python tools/character/vehicle-clearance/takes.py all    solves them (.cache/character/clearance, logs next to the results)
  python tools/character/vehicle-clearance/takes.py vireo enter d    or one of them
  python tools/character/vehicle-clearance/grips.py        how the hands lie on the handles and levers
  python tools/character/vehicle-clearance/finish.py       the last pass: hands on them, the whole skin out of the car
  python tools/character/vehicle-clearance/skin.py         checks them: the real skin against the car's triangles
  python tools/character/vehicle-clearance/write.py        writes the game's files

Needs numpy, scipy and torch (CPU). PlayMode CarEntryClearanceTests and CarEntrySkinTests measure the result in Unity.
"""

import sys, os, pickle, subprocess
from solve import *

ID = pickle.load(open(WORK + "idle.pkl", "rb")) if os.path.exists(WORK + "idle.pkl") else {}
#        roof edge x, head joint y crossing, z of the crossing, pelvis over the sill y
CFG = dict(
    mote=dict(sill=0.34, x=-0.64, y=1.11, z=-0.02, py=0.70),
    vireo=dict(sill=0.38, x=-0.68, y=1.03, z=-0.02, py=0.58),
    halden=dict(sill=0.46, zmax=0.3, pz=0.1, lift=0.25, x=-0.72, y=1.38, z=0.12, py=0.86),
)
EDIT = {
    ("mote", "enter"): dict(step=dict(l=(1.86, 2.2, [(1.95, -1.0, 0.17, 0.06), (2.02, -0.98, 0.35, 0.09), (2.08, -0.86, 0.46, 0.085)]))),
    ("halden", "exit"): dict(
        drop=dict(r=[(1.2, 2.3)]),
        move=dict(
            hips=[(1.5, 2.4, (-0.06, 0, 0)), (2.5, 3.1, (-0.08, 0, -0.06))],
            feet=dict(
                r=[(1.2, 1.9, (-0.14, 0, 0)), (2.5, 3.3, (0.0, 0, -0.06))], l=[(1.8, 2.6, (-0.1, 0, 0)), (2.6, 3.1, (-0.04, 0, -0.06))]
            ),
        ),
    ),
    ("mote", "exit"): dict(
        step=dict(l=(2.23, 2.55, [(2.31, -0.8, 0.47, 0.03), (2.37, -0.97, 0.4, 0.11), (2.43, -1.0, 0.2, 0.15)])),
        move=dict(hips=[(2.5, 3.1, (-0.24, 0, -0.12))], feet=dict(r=[(2.5, 3.3, (-0.24, 0, -0.12))], l=[(2.5, 3.1, (-0.24, 0, -0.12))])),
    ),
    ("vireo", "exit"): dict(
        move=dict(hips=[(2.5, 3.1, (-0.13, 0, -0.06))], feet=dict(r=[(2.5, 3.3, (-0.13, 0, -0.06))], l=[(2.5, 3.1, (-0.13, 0, -0.06))]))
    ),
    ("halden", "enter"): dict(
        drop=dict(l=[(2.25, 3.0)]),
        move=dict(
            hips=[(1.4, 1.8, (0, 0, -0.16)), (2.2, 2.9, (0, 0, 0.16))],
            feet=dict(l=[(1.5, 1.95, (0, 0, -0.16)), (2.15, 2.45, (0, 0, 0.16))], r=[(1.3, 1.85, (0, 0, -0.16)), (2.7, 3.5, (0, 0, 0.16))]),
        ),
        step=dict(l=(1.7, 2.36, [(1.86, -1.16, 0.3, 0.06), (1.98, -1.02, 0.62, 0.16), (2.1, -0.86, 0.66, 0.16), (2.22, -0.74, 0.62, 0.2)])),
    ),
    ("vireo", "enter"): dict(drop=dict(l=[(1.4, 2.5)]), move=dict(hips=[(1.5, 1.85, (0, 0, 0.12)), (2.1, 2.6, (0, 0, -0.12))], feet={})),
}
HANDL = {
    ("vireo", "enter"): [
        ((1.45, 2.75), [(1.65, -1.22, 1.1, 0.02), (1.9, -1.08, 1.0, 0.06), (2.2, -0.95, 0.88, 0.08), (2.5, -0.78, 0.84, 0.1)])
    ]
}
HAND = {
    ("vireo", "enter"): [
        (
            (2.3, 3.9),
            [
                (2.6, -1.06, 0.62, -0.2),
                (2.8, -0.91, 0.62, -0.14),
                (3.0, -0.96, 0.72, -0.05),
                (3.1, -0.97, 0.74, -0.08),
                (3.3, -0.77, 0.71, 0.02),
                (3.6, -0.64, 0.68, 0.05),
            ],
        )
    ],
    ("mote", "enter"): [
        (
            (1.5, 3.4),
            [(1.9, -1.28, 0.92, -0.14), (2.2, -1.2, 0.84, 0.0), (2.5, -1.0, 0.76, 0.1), (2.8, -0.74, 0.76, 0.1), (3.1, -0.64, 0.76, 0.08)],
        )
    ],
    ("mote", "exit"): [((2.6, 3.22), [(2.85, -1.5, 0.95, -0.36), (3.0, -1.8, 0.99, -0.34), (3.1, -1.88, 0.97, -0.16)])],
    ("vireo", "exit"): [((2.6, 3.22), [(2.85, -1.5, 0.95, -0.28), (3.0, -1.74, 0.99, -0.26), (3.1, -1.82, 0.96, -0.09)])],
    ("halden", "exit"): [
        ((1.2, 2.5), [(1.55, -0.9, 1.1, 0.22), (1.85, -1.15, 1.05, 0.2), (2.15, -1.3, 1.0, 0.15)]),
        ((2.6, 3.3), [(2.8, -1.67, 0.95, -0.12), (2.95, -1.77, 0.94, -0.1), (3.06, -1.79, 0.97, 0.04), (3.15, -1.75, 1.0, 0.2)]),
    ],
    ("halden", "enter"): [
        (
            (1.3, 3.4),
            [
                (1.5, -1.55, 1.0, -0.22),
                (1.8, -1.45, 0.95, -0.16),
                (2.25, -1.35, 0.97, -0.05),
                (2.7, -1.05, 1.0, 0.14),
                (3.0, -0.8, 0.98, 0.18),
            ],
        )
    ],
}
MIR = [IDX[(n[:-2] + ("_r" if n.endswith("_l") else "_l")) if n[-2:] in ("_l", "_r") else n] for n in NAMES[:54]]


def guides(s, c, kind, S, side=-1):
    # worked out on the driver's side (-X), mirrored for the passenger's
    if side > 0:
        B0 = s.P0[:, MIR] * [-1, 1, 1]
        S = S * np.array([-1, 1, 1])
    else:
        B0 = s.P0
    G = _guides(s, B0, c, kind, S)
    if side > 0:
        G = {
            ((n[:-2] + ("_r" if n.endswith("_l") else "_l")) if n[-2:] in ("_l", "_r") else n): (p * [-1, 1, 1], w)
            for n, (p, w) in G.items()
        }
    return G


def _guides(s, B0, c, kind, S):
    t = np.arange(s.F) / FPS
    g = CFG[c]
    h0 = B0[:, IDX["head"]]
    p0 = B0[:, IDX["pelvis"]]
    if kind == "enter":
        hs = h0[-1] + S + [0, -0.01, -0.03]
        ps = p0[-1] + S
        H = [
            (1.75, *h0[105]),
            (2.15, g["x"] - 0.34, g["y"] + 0.22, g["z"] + 0.02),
            (2.5, g["x"] - 0.22, g["y"] + 0.04, g["z"]),
            (2.85, g["x"], g["y"], g["z"]),
            (3.15, (g["x"] + hs[0]) / 2, g["y"] + 0.02, (g["z"] + hs[2]) / 2),
            (3.5, *hs),
        ]
        P = [
            (1.75, *p0[105]),
            (2.1, g["x"] - 0.28, g["py"] + 0.14, -0.06 + g.get("pz", 0)),
            (2.45, g["x"] - 0.02, g["py"] + 0.02, ps[2] + 0.02 + g.get("pz", 0)),
            (2.8, (ps[0] + g["x"]) / 2 + 0.06, ps[1] + 0.03, ps[2] + 0.6 * g.get("pz", 0)),
            (3.1, *ps),
        ]
        w = lambda a, b: np.clip(np.minimum((t - a) / 0.2, (b - t) / 0.2), 0, 1)
        wh = w(1.75, 3.6)
        wp = w(1.75, 3.2)
    else:
        hs = h0[0] + S + [0, -0.01, -0.03]
        ps = p0[0] + S
        e = int(2.75 * 60)
        H = [
            (1.3, *hs),
            (1.6, (g["x"] + hs[0]) / 2, g["y"] + 0.02, (g["z"] + hs[2]) / 2),
            (1.85, g["x"], g["y"], g["z"]),
            (2.15, g["x"] - 0.22, g["y"] + 0.05, g["z"] + 0.02),
            (2.45, g["x"] - 0.36, g["y"] + 0.24, g["z"] + 0.03),
            (2.75, *h0[e]),
        ]
        P = [
            (1.5, *ps),
            (1.85, (ps[0] + g["x"]) / 2 + 0.06, ps[1] + 0.05, ps[2] + 0.7 * g.get("pz", 0)),
            (2.1, g["x"] - 0.05, g["py"] + 0.04, ps[2] + 0.04 + g.get("pz", 0)),
            (2.4, g["x"] - 0.3, g["py"] + 0.17, -0.04 + 0.6 * g.get("pz", 0)),
            (2.75, *p0[e]),
        ]
        w = lambda a, b: np.clip(np.minimum((t - a) / 0.2, (b - t) / 0.2), 0, 1)
        wh = w(1.2, 2.9)
        wp = w(1.4, 2.9)
    G = {}
    from scipy.ndimage import gaussian_filter1d as gf

    for sd in "lr":
        p = B0[:, IDX["foot_" + sd]].copy()
        v = np.linalg.norm(np.gradient(p, axis=0), axis=1) * FPS
        ax = abs(p[:, 0])
        inw = (ax > 0.5) & (ax < 1.12) & (v > 0.15) & (t > 1.5 if kind == "enter" else t < 2.9)
        need = np.where((ax > 0.52) & (ax < 1.08) & (v > 0.15), np.maximum(0, g["sill"] + g.get("lift", 0.2) - p[:, 1]), 0)
        need = gf(np.array([need[max(0, i - 5) : i + 6].max() for i in range(len(need))]), 3)
        p[:, 1] += need
        zz = gf(np.where((ax > 0.8) & (ax < 1.25), np.maximum(0, p[:, 2] - g.get("zmax", 9.0)), 0), 5)
        p[:, 2] -= zz
        m = gf(inw.astype(float), 4)
        G["foot_" + sd] = (p, m * 1.5)
    hp = B0[:, IDX["hand_r"]]
    hl = B0[:, IDX["hand_l"]]
    for tk, pts in HANDL.get((c, kind), []):
        G["hand_l"] = (key(t, [(tk[0], *hl[int(tk[0] * 60)])] + pts + [(tk[1], *hl[int(tk[1] * 60)])]), w(tk[0], tk[1]))
    for tk, pts in HAND.get((c, kind), []):
        p, v = key(t, [(tk[0], *hp[int(tk[0] * 60)])] + pts + [(tk[1], *hp[int(tk[1] * 60)])]), w(tk[0], tk[1])
        q, u = G.get("hand_r", (p, 0 * v))
        G["hand_r"] = (np.where((v > u)[:, None], p, q), np.maximum(u, v))
    return G | {"head": (key(t, H), wh), "pelvis": (key(t, P), wp)}


def seat_end(c, kind, side):
    """constant offsets for the seated end of a take"""
    if side == "d":
        return ID[c]
    k = f"{c}_{kind}_{side}"
    if k in ID:
        return ID[k]
    s = Take(f"veh_{c}_{kind}_{side}")
    i = s.F - 1 if kind == "enter" else 0
    s.P0 = s.P0[[i]]
    s.Q0 = s.Q0[[i]]
    s.lq = s.lq[[i]]
    s.lt = s.lt[[i]]
    s.root = s.root[[i]]
    s.F = 1
    r = idle(c, 400, s)
    print("seat", k, round(float(report(s.name, s.P, s.Q, np.zeros(1), s.surf).max()) * 100, 1), "cm")
    return s.x[0]


def flip(ed):
    sw = {"l": "r", "r": "l"}
    m = lambda L: [(a, b, (-d[0], d[1], d[2])) for a, b, d in L]
    o = {}
    if "drop" in ed:
        o["drop"] = {sw[k]: v for k, v in ed["drop"].items()}
    if "move" in ed:
        o["move"] = dict(hips=m(ed["move"]["hips"]), feet={sw[k]: m(v) for k, v in ed["move"]["feet"].items()})
    if "step" in ed:
        o["step"] = {sw[k]: (a, b, [(q[0], -q[1], q[2], q[3]) for q in L]) for k, (a, b, L) in ed["step"].items()}
    return o


def steps(s, ed):
    t = np.arange(s.F) / FPS
    for sd, (a, b, L) in ed.get("step", {}).items():
        i, j = IDX["foot_" + sd], IDX["ball_" + sd]
        m = (t >= a) & (t <= b)
        f = s.P0[:, i].copy()
        off = s.P0[:, j] - f
        q = key(t, [(a, *f[round(a * 60)])] + L + [(b, *f[round(b * 60)])])
        s.P0[m, i] = q[m]
        s.P0[m, j] = q[m] + off[m]


def mirrored(s, c, kind, S):
    """the passenger side follows the driver side's solution, mirrored"""
    d = pickle.load(open(WORK + f"veh_{c}_{kind}_d.pkl", "rb"))
    P = d["P"][:, MIR] * [-1, 1, 1]
    t = np.arange(s.F) / FPS
    dur = (s.F - 1) / FPS
    a, b = (0.2, 4.1) if kind == "enter" else (1.15, dur)
    w = np.clip(np.minimum((t - a) / 0.3, (b - t) / 0.3 + (kind == "exit")), 0, 1)
    return {
        n: (P[:, IDX[n]], w * (1.0 if n[:4] in ("head", "pelv", "foot", "hand") else 0.5))
        for n in (
            "pelvis",
            "spine_03",
            "head",
            "hand_l",
            "hand_r",
            "lowerarm_l",
            "lowerarm_r",
            "upperarm_l",
            "upperarm_r",
            "calf_l",
            "calf_r",
            "foot_l",
            "foot_r",
        )
    }


def go(c, kind, side="d", iters=(250, 700), **k):
    s = Take(f"veh_{c}_{kind}_{side}")
    sg = -1 if side == "d" else 1
    ed = EDIT.get((c, kind), {})
    ed = ed if sg < 0 else flip(ed)
    s.drop = ed.get("drop", {})
    s.move(**ed.get("move", {}))
    steps(s, ed)
    e0 = seat_end(c, kind, side)
    e = (None, e0) if kind == "enter" else (e0, None)
    solve(s, guides(s, c, kind, e0[:3], sg) if sg < 0 else mirrored(s, c, kind, e0[:3]), iters, ends=e, hold_g=0.0 if sg < 0 else 0.15, **k)
    summary(s)
    s.idx = np.arange(s.F)
    solve(s, None, (1, 500), x0=s.x, ends=e, polish=True, lr=0.004)
    s.w = summary(s)
    H0 = s.hands()
    for again in range(4):
        # a hand pressed between its target and the sheet metal: hold it where it came to rest (until one is 1.5 cm off), and let the body follow
        if s.w.max() < 0.002:
            break
        s.held = {h: s.P[:, IDX["hand_" + h]].copy() for h in "lr"}
        solve(s, None, (1, 400), x0=s.x, ends=e, polish=True, lr=0.003)
        s.w = summary(s)
        far = max(float((np.linalg.norm(s.P[:, IDX["hand_" + h]] - H0[h][0], axis=1) * (H0[h][1] > 0.99)).max()) for h in "lr")
        print("   hands from the handle, frame, wheel: max", round(far * 100, 1), "cm")
        if far > 0.015:
            break
    if s.w.max() > 0.005:
        # what is left is a moment, a hand leaving the handle: longer, with more air
        s.held = {h: s.P[:, IDX["hand_" + h]].copy() for h in "lr"}
        solve(s, None, (1, 900), x0=s.x, ends=e, polish=True, lr=0.004, margin=0.009)
        s.w = summary(s)
    pickle.dump(dict(x=s.x, root=s.root, H=s.hands(), door=s.door, P=s.P, Q=s.Q), open(WORK + f"{s.name}.pkl", "wb"))
    return s


def idles():
    """the seated takes first: every enter ends and every exit starts on their offsets"""
    out = {}
    for c in CFG:
        s = idle(c)
        worst(s.name, report(s.name, s.P, s.Q, np.zeros(s.F), s.surf), 0, 8)
        out[c] = s.x[0]
    pickle.dump(out, open(WORK + "idle.pkl", "wb"))


def every(jobs=3):
    """all 15 takes: the idles, the driver side, then the passenger side after it, then the climbs over the console (about an hour)"""
    me = [sys.executable, __file__]
    subprocess.run(me + ["idle"], check=True)
    for side in "dp":
        todo = [(c, k, side) for k in ("enter", "exit") for c in CFG]
        run = []
        while todo or run:
            while todo and len(run) < jobs:
                t = todo.pop(0)
                run.append(subprocess.Popen(me + list(t), stdout=open(WORK + "_".join(t) + ".log", "w")))
            p = run.pop(0)
            if p.wait():
                raise SystemExit(f"failed: {p.args}")
    for c in CFG:
        for k in ("enter", "exit"):
            subprocess.run([sys.executable, os.path.join(os.path.dirname(os.path.abspath(__file__)), "across.py"), c, k], check=True)


if __name__ == "__main__":
    a = sys.argv[1:]
    if a == ["idle"]:
        idles()
    elif a == ["all"]:
        every()
    else:
        go(*a)
