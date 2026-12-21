"""How the hand lies on what it holds: the fingertips on the outer handle's bar, on the lever inside, flat on the door it pushes shut.
One pose per car and contact, worked out on the driver's side (the passenger's is its mirror image), in the closed door's frame.
finish.py puts the takes on them.

  python tools/character/vehicle-clearance/grips.py tolvan skarv   the named cars' four into .cache/character/clearance/grips-*.pkl,
                                                                   three cars at a time; the others keep theirs
  python tools/character/vehicle-clearance/grips.py mote open      or one of them
"""

import sys, pickle, subprocess
from solve import *
from across import local

FINGERS = ("index", "middle", "ring", "pinky")
DIGITS = [f"{f}_{k}_{s}" for s in "lr" for f in FINGERS + ("thumb",) for k in ("01", "02", "03")]
LIM = dict(zip(("01", "02", "03"), (80, 95, 60)))
_w = lambda n: RW[IDX[n]][:3, 3]


def _palm(s):
    """finger direction and the way the palm looks, in the hand's own frame; each finger joint's curling axis in its own"""
    f = _w(f"middle_01_{s}") - _w(f"hand_{s}")
    a = _w(f"pinky_01_{s}") - _w(f"index_01_{s}")
    n = np.cross(f, a) * (1 if s == "r" else -1)
    f, a, n = (v / np.linalg.norm(v) for v in (f, a, n))
    tip = _w(f"middle_03_{s}") - _w(f"middle_02_{s}")
    if tip @ n < 0 and abs(tip @ n) > 0.1:
        n = -n
    R = RW[IDX[f"hand_{s}"]][:3, :3].T
    cur = {}
    for g in FINGERS + ("thumb",):
        for k in ("01", "02", "03"):
            j = f"{g}_{k}_{s}"
            d = _w(f"{g}_03_{s}") - _w(f"{g}_01_{s}")
            c = np.cross(d, n)
            cur[j] = RW[IDX[j]][:3, :3].T @ (c / np.linalg.norm(c))  # positive turns the finger to the palm
    return R @ f, R @ n, cur


PALM = {s: _palm(s) for s in "lr"}


def ffk(lq, lt, R, hip, w):
    """poses of F frames: lq F,54,4  lt F,54,3  root F,4; hip F,3 moves the pelvis, w {joint: F,3} turns joints in their own frame"""
    P = [None] * 54
    Q = [None] * 54
    h = R[:, 3] / 2
    y = torch.stack([0 * h, torch.sin(h), 0 * h, torch.cos(h)], -1)
    for i in ORDER:
        q = lq[:, i]
        if NAMES[i] in w:
            q = tmul(q, texp(w[NAMES[i]]))
        if PAR[i] is None:
            P[i] = trot(y, lt[:, i]) + R[:, :3]
            Q[i] = tmul(y, q)
        else:
            p = PAR[i]
            P[i] = P[p] + trot(Q[p], lt[:, i])
            Q[i] = tmul(Q[p], q)
        if i == IDX["pelvis"]:
            P[i] = P[i] + hip
    return torch.stack(P, 1), torch.stack(Q, 1)


def hinged(n, w):
    """an elbow or a knee turns about its hinge, with a little give"""
    if n not in HINGE:
        return w
    a = T(HINGE[n])
    return a * (w @ a)[:, None] + 0.15 * (w - a * (w @ a)[:, None])


def base(P, Q, root):
    """joint turns, joint places under the bone above and the root of a solved pose sequence"""
    F = len(P)
    lq = np.stack([local(P[i], Q[i], np.asarray(root[i])) for i in range(F)])
    for i in range(1, F):
        lq[i] *= np.where((lq[i] * lq[i - 1]).sum(-1) < 0, -1, 1)[:, None]
    lt = np.repeat(REST_T[None], F, 0)
    j = IDX["pelvis"]
    lt[:, j] = qrot(Q[:, PAR[j]] * [-1, -1, -1, 1], P[:, j] - P[:, PAR[j]])
    k = IDX["Root"]
    lt[:, k] = qrot(Q[:, PAR[k]] * [-1, -1, -1, 1], P[:, k] - P[:, PAR[k]]) if PAR[k] is not None else lt[:, k]
    return lq, lt, np.asarray(root, float)


def boxes(c):
    """what the hands hold on the driver's door, closed: centre, half size, rounding; from the car models' own parts"""
    out = {}
    for what, mat, lo, hi in HOLDS[c]:
        if mat is None:
            a, b = np.array(lo, float), np.array(hi, float)
        else:
            v = np.concatenate([p["tri"].reshape(-1, 3) for p in car(c)[0] if p["door"] == "Door_FL" and p["mat"] == mat])
            v = v[((v > lo) & (v < hi)).all(1)]
            a, b = v.min(0), v.max(0)
        if (c, what) == ("mote_hatch", "bar"):
            b[0] = -0.861  # its back half stands in the panel
        out[what] = ((a + b) / 2, (b - a) / 2, min(0.004, (b - a).min() / 2))
    return out


HOLDS = dict(
    mote_hatch=[
        ("bar", "Paint", (-0.95, 0.85, -0.275), (-0.87, 0.885, -0.12)),
        ("lever", "Metal_Bare", (-0.78, 0.78, 0.42), (-0.735, 0.82, 0.53)),
    ],
    vireo_coupe=[
        ("bar", "Metal_Bright", (-0.9, 0.85, -0.2), (-0.8, 0.9, -0.02)),
        ("lever", "Metal_CastAluminium", (-0.73, 0.68, -0.03), (-0.68, 0.72, 0.15)),
    ],
    halden_suv=[
        ("bar", "Paint", (-1.1, 0.96, 0.02), (-0.9435, 1.03, 0.2)),
        ("lever", "Metal_SatinAlloy", (-0.82, 0.89, 0.31), (-0.795, 0.92, 0.43)),
    ],
    # the Linden's chrome bar and the Skarv's pocket; neither has a lever inside, so the hand takes the door card where GameSystems
    # puts `innerHandle` (a box sunk in the card, its face 2 mm proud). The Tolvan: the black bar under the window, and inside the
    # front end of the armrest (its pull)
    linden_saloon=[
        ("bar", "Chrome_Bright", (-0.95, 0.84, 0.3), (-0.93, 0.875, 0.475)),
        ("lever", None, (-0.895, 0.8, 0.5), (-0.883, 0.826, 0.62)),
    ],
    skarv_gt=[
        ("bar", "Cavity_Black", (-0.88, 0.76, -0.27), (-0.85, 0.795, -0.19)),
        ("lever", None, (-0.873, 0.6, 0.27), (-0.861, 0.624, 0.39)),
    ],
    tolvan_box=[
        ("bar", "Plastic_Textured", (-1.18, 1.83, 2.04), (-1.14, 1.89, 2.22)),
        ("lever", None, (-1.095, 1.775, 2.5), (-1.035, 1.825, 2.65)),
    ],
)


def sdf(x, box):
    c, h, r = (T(v) for v in box)
    q = (x - c).abs() - (h - r)
    return q.clamp(min=0).norm(dim=-1) + q.max(-1).values.clamp(max=0) - r


# the hand's spheres, and the last one of each finger (its tip)
HS = {s: np.array([k for k in range(len(SB)) if NAMES[SB[k]].endswith("_" + s) and NAMES[SB[k]].startswith(("hand",) + FINGERS + ("thumb",))]) for s in "lr"}
TIP = {s: np.array([max(k for k in HS[s] if NAMES[SB[k]] == f"{f}_03_{s}") for f in FINGERS]) for s in "lr"}



class Skin2:
    """the closed door's outside (or its inside) as a height field: how far out it stands at (y, z)"""

    H = 0.005

    def __init__(s, c, out, skip):
        s.out = out
        tri = np.concatenate([p["tri"] for p in car(c)[0] if p["door"] == "Door_FL" and not p["mat"].startswith("__")])
        p = sample(tri, 0.004)
        for m, h, _ in skip:
            p = p[~((np.abs(p - m) < h + 0.002).all(1))]
        s.lo = p[:, 1:].min(0) - 0.02
        n = np.ceil((p[:, 1:].max(0) + 0.02 - s.lo) / s.H).astype(int)
        k = ((p[:, 1:] - s.lo) / s.H).astype(int)
        g = np.full(n, -9.0)
        np.maximum.at(g, (k[:, 0], k[:, 1]), -p[:, 0] if out else p[:, 0])
        from scipy.ndimage import maximum_filter, distance_transform_edt

        g = maximum_filter(g, 3)
        # beyond its edges the door goes on as it ends there
        k = distance_transform_edt(g < -5, return_distances=False, return_indices=True)
        s.g = T(g[k[0], k[1]])

    def gap(s, x):
        """how far x (closed door's frame) is in front of it"""
        n = torch.tensor(s.g.shape) - 2
        u = torch.minimum(((x[..., 1:] - T(s.lo)) / s.H - 0.5).clamp(min=0), n + 1.0)
        i = torch.minimum(u.detach().floor().long(), n)
        f = (u - i).clamp(0, 1)
        G = lambda a, b: s.g[i[..., 0] + a, i[..., 1] + b]
        fy, fz = f[..., 0], f[..., 1]
        h = (G(0, 0) * (1 - fy) + G(1, 0) * fy) * (1 - fz) + (G(0, 1) * (1 - fy) + G(1, 1) * fy) * fz
        return (-x[..., 0] if s.out else x[..., 0]) - h


def closed(c, f, x, node="Door_FL"):
    """torch: points into the closed door's frame, the door at f (one number per frame)"""
    d = next(q for q in car(c)[1]["doors"] if q["node"] == node)
    a = -d["openAngle"] * T(f)
    a = a.reshape(a.shape + (1,) * (x.dim() - 1 - a.dim()))
    h = T(d["pivot"])
    q = x - h
    s, co = torch.sin(a), torch.cos(a)
    return torch.stack([q[..., 0] * co + q[..., 2] * s, q[..., 1], -q[..., 0] * s + q[..., 2] * co], -1) + h


#  contact -> take, when, what the fingertips touch, from outside, and the ways to point the fingers that are tried (car frame)
WAYS = dict(
    bar=[(0.3, 0.8, 0.5), (0.2, 0.3, 0.95), (0.3, -0.7, 0.6), (0.5, -0.2, 0.8), (0.1, -0.95, 0.2), (0.3, 0.95, 0.1)],
    lever=[(-0.6, 0.0, 0.8), (-0.3, 0.5, 0.8), (-0.3, -0.6, 0.8), (-0.8, 0.3, 0.5)],
    push=[(0.3, 0.7, 0.6), (0.2, 0.2, 0.95), (0.6, 0.6, 0.2)],
)
CONTACT = dict(
    open=("enter", 0.55, "bar", True, "bar"),
    pull=("enter", 4.6, "lever", False, "lever"),
    unlatch=("exit", 0.62, "lever", False, "lever"),
    push=("exit", 3.4, None, True, "push"),
)
PUSH = dict(
    mote_hatch=((0.55, -0.22), (0.83, 0.3)),
    vireo_coupe=((0.5, -0.12), (0.84, 0.3)),
    halden_suv=((0.7, 0.04), (0.97, 0.4)),
    linden_saloon=((0.6, 0.12), (0.93, 0.55)),
    skarv_gt=((0.6, -0.2), (0.79, 0.2)),  # up by the beltline: lower down he leaned 40 degrees to it and was not straight again in time
    tolvan_box=((1.3, 2.1), (1.62, 2.6)),
)
ARM = {
    "spine_02": 60.0,
    "spine_03": 60.0,
    "clavicle_r": 12.0,
    "upperarm_r": 0.5,
    "lowerarm_r": 0.5,
    "hand_r": 0.3,
}


def grip(c, what, iters=900):
    kind, at, hold, out, ways = CONTACT[what]
    cid = CID[c]
    d = pickle.load(open(WORK + f"veh_{c}_{kind}_d.pkl", "rb"))
    i = int(round(at * FPS))
    W = WAYS[ways]
    N = len(W)
    lq, lt, R = base(d["P"][[i] * N], d["Q"][[i] * N], np.asarray(d["root"])[[i] * N])
    f = np.full(N, np.asarray(d["door"])[i])
    for j in DIGITS[15:]:
        lq[:, IDX[j]] = REST_Q[IDX[j]]
    lq, lt, R = T(lq), T(lt), T(R)
    bx = boxes(cid)
    box = bx[hold] if hold else None
    skin = Skin2(cid, out, [box] if hold else [])
    ax, pn, cur = PALM["r"]
    va = {n: torch.zeros(N, 3, requires_grad=True) for n in ARM}
    curl = torch.full((N, 5, 3), 0.35)
    curl[:, 4] = 0.1
    curl.requires_grad_(True)
    splay = torch.zeros(N, 5, requires_grad=True)
    opt = torch.optim.Adam([dict(params=list(va.values()), lr=0.02), dict(params=[curl, splay], lr=0.02)])
    hs = HS["r"]
    tip = np.searchsorted(hs, TIP["r"])
    palm = np.array([k for k, q in enumerate(hs) if SB[q] == IDX["hand_r"]])
    arm = np.array([k for k in range(len(SB)) if NAMES[SB[k]] in ("lowerarm_r", "upperarm_r")])
    rs, ra = T(SR[hs]), T(SR[arm])
    dz = T(W)
    dz = dz / dz.norm(dim=-1, keepdim=True)
    fw = T(_w("middle_01_r") - _w("hand_r"))
    el = T(RW[IDX["lowerarm_r"]][:3, :3].T @ (_w("hand_r") - _w("lowerarm_r")))
    el = el / el.norm()
    for it in range(iters):
        g = max(0.0, 1 - it / (iters * 0.4))
        w = {n: hinged(n, v) for n, v in va.items()}
        for a, fn in enumerate(FINGERS + ("thumb",)):
            for b, k in enumerate(("01", "02", "03")):
                j = f"{fn}_{k}_r"
                w[j] = T(cur[j]) * curl[:, a, b : b + 1]
                if b == 0:
                    w[j] = w[j] + T(RW[IDX[j]][:3, :3].T @ (RW[IDX["hand_r"]][:3, :3] @ pn)) * splay[:, a : a + 1]
        P, Q = ffk(lq, lt, R, torch.zeros(N, 3), w)
        X = closed(cid, f, P[:, SB[hs]] + trot(Q[:, SB[hs]], T(SO[hs]).expand(N, -1, -1)))
        Y = closed(cid, f, P[:, SB[arm]] + trot(Q[:, SB[arm]], T(SO[arm]).expand(N, -1, -1)))
        hq = Q[:, IDX["hand_r"]]
        fd = trot(hq, T(ax).expand(N, -1))
        fa = trot(Q[:, IDX["lowerarm_r"]], el.expand(N, -1))
        pd = trot(hq, T(pn).expand(N, -1))
        # bend of the wrist: how the hand lies against the forearm, from rest
        rel = tmul(T(REST_Q[IDX["hand_r"]] * [-1, -1, -1, 1]).expand(N, -1), tmul(lq[:, IDX["hand_r"]], texp(w["hand_r"])))
        tw = 2 * torch.atan2((rel[:, :3] * T(ax)).sum(-1), rel[:, 3])
        tw = torch.remainder(tw + np.pi, 2 * np.pi) - np.pi
        bend = torch.arccos((fa * fd).sum(-1).clamp(-0.999, 0.999))
        L = sum(ARM[n] * (v**2).sum(-1) for n, v in va.items()) * 0.02
        L = L + 4 * torch.relu(bend - 0.75) ** 2 + 4 * torch.relu(tw.abs() - 0.7) ** 2
        L = L + 0.4 * g * (1 - (fd * dz).sum(-1))
        gap = skin.gap(X) - rs
        if hold:
            s = sdf(X, box) - rs
            L = L + 4000 * (s[:, tip] ** 2).sum(-1)
            L = L + 4000 * (torch.relu(-0.0005 - s) ** 2).sum(-1)
            # along the bar, with the pads on it
            z = (X[:, tip, 2] - float(box[0][2])).abs() - float(box[1][2]) + 0.008
            L = L + 2000 * (torch.relu(z) ** 2).sum(-1)
            near = torch.maximum(torch.minimum(X[:, tip], T(box[0] + box[1])), T(box[0] - box[1])) - X[:, tip]
            near = near / near.norm(dim=-1, keepdim=True).clamp(min=1e-5)
            for a, fn in enumerate(FINGERS):
                j = f"{fn}_03_r"
                dd = T(SO[TIP["r"][a]])
                pad = torch.cross(T(cur[j]), dd / dd.norm(), dim=-1)
                pad = trot(Q[:, IDX[j]], pad.expand(N, -1))
                if what in ("pull", "unlatch", "push"):
                    pad = closed(cid, f, pad[:, None] + T([0.0, 0, 0]))[:, 0] - closed(cid, f, torch.zeros(N, 1, 3))[:, 0]
                L = L + 0.15 * torch.relu(0.5 - (pad * near[:, a]).sum(-1)) ** 2
        else:
            sel = np.r_[tip, palm]
            L = L + 1500 * (gap[:, sel] ** 2).sum(-1) / len(sel) * 4
            # on the sheet metal under the window, a hand's width from the edge
            lo, hi = (T(v) for v in PUSH[cid])
            L = L + 600 * (torch.relu(lo - X[:, sel, 1:]) ** 2 + torch.relu(X[:, sel, 1:] - hi) ** 2).sum((-1, -2))
        L = L + 4000 * (torch.relu(0.0 - gap) ** 2).sum(-1) + 1000 * (torch.relu(0.004 - (skin.gap(Y) - ra)) ** 2).sum(-1)
        # fingers bend one way and together, the last joint with the middle one
        hi = T([LIM[k] for k in ("01", "02", "03")]) * np.pi / 180
        L = L + 3 * (torch.relu(-curl) ** 2 + torch.relu(curl - hi) ** 2).sum((-1, -2)) + 0.3 * ((curl[:, :4, 2] - 0.65 * curl[:, :4, 1]) ** 2).sum(-1)
        L = L + 0.05 * ((curl[:, 1:4] - curl[:, :3]) ** 2).sum((-1, -2)) + 0.6 * (splay**2).sum(-1)
        L = L + 0.1 * ((curl[:, 4] - T([0.1, 0.35, 0.3])) ** 2).sum(-1)
        opt.zero_grad()
        L.sum().backward()
        opt.step()
        if it == int(iters * 0.7):
            for q in opt.param_groups:
                q["lr"] = 0.005
    with torch.no_grad():
        tg = (sdf(X, box) - rs)[:, tip] if hold else gap[:, tip]
        pen = torch.minimum(gap.min(-1).values, (sdf(X, box) - rs).min(-1).values if hold else gap.min(-1).values)
    o = []
    L, bend, tw, X, P, Q, pd, fd, curl, splay = (v.detach() for v in (L, bend, tw, X, P, Q, pd, fd, curl, splay))
    w = {n: v.detach() for n, v in w.items()}
    for k in range(N):
        o.append(
            dict(
                cost=float(L[k]),
                tips=X[k, tip].numpy(),
                gap=tg[k].numpy(),
                pen=float(pen[k]),
                bend=float(bend[k]) * 57.3,
                twist=float(tw[k]) * 57.3,
                wrist=closed(cid, f, P[:, None, IDX["hand_r"]])[k, 0].detach().numpy(),
                curl=curl[k].detach().numpy(),
                splay=splay[k].detach().numpy(),
                fingers={j: quat(lq[k, IDX[j]], w[j][k]) for j in DIGITS[15:]},
                P=P[k].detach().numpy().astype(float),
                Q=Q[k].detach().numpy().astype(float),
                palm=pd[k].detach().numpy(),
                dir=fd[k].detach().numpy(),
                f=f[k],
                t=at,
                start=k,
            )
        )
    return sorted(o, key=lambda q: q["cost"])


def quat(q, w):
    return tmul(q[None], texp(w[None]))[0].detach().numpy().astype(float)


if __name__ == "__main__":
    torch.set_num_threads(1)
    pick = sys.argv[1:]
    if not pick or pick[0] not in CID or not (set(pick[1:]) <= set(CONTACT) or set(pick[1:]) <= set(CID)):
        raise SystemExit(__doc__)
    if len(pick) > 1 and pick[1] in CID:
        todo, run, bad = list(pick), [], 0
        while todo or run:
            while todo and len(run) < 3:
                run.append(subprocess.Popen([sys.executable, __file__, todo.pop(0)]))
            bad = max(bad, run.pop(0).wait())
        raise SystemExit(bad)
    fn = WORK + f"grips-{pick[0]}.pkl"
    out = pickle.load(open(fn, "rb")) if os.path.exists(fn) else {}
    for c in CID:
        for what in CONTACT:
            if c != pick[0] or (pick[1:] and what not in pick[1:]):
                continue
            r = grip(c, what)
            out[c, what] = r
            for g in r[:6]:
                print(c, what, g["start"], "cost", round(g["cost"], 3), "tips mm", (g["gap"] * 1000).round(1), "in", round(-g["pen"] * 1000, 1),
                      "bend", round(g["bend"]), "twist", round(g["twist"]), "palm", g["palm"].round(1), "dir", g["dir"].round(1), flush=True)  # fmt: skip
    pickle.dump(out, open(fn, "wb"))
