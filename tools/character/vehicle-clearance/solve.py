"""Moves a raw take out of the car: spline offsets on the hips and the joints (one knot per ~0.11 s), found with Adam on the body
spheres against the nearest car surface. Planted feet and the hands on the handle and the wheel are held, elbows and knees keep
their way, the offsets stay small and smooth.
"""

from cars import *
from scipy.ndimage import gaussian_filter1d

T = lambda a: torch.tensor(np.asarray(a), dtype=torch.float32)


def tmul(a, b):
    ax, ay, az, aw = a.unbind(-1)
    bx, by, bz, bw = b.unbind(-1)
    return torch.stack(
        [
            aw * bx + ax * bw + ay * bz - az * by,
            aw * by - ax * bz + ay * bw + az * bx,
            aw * bz + ax * by - ay * bx + az * bw,
            aw * bw - ax * bx - ay * by - az * bz,
        ],
        -1,
    )


def trot(q, v):
    u = q[..., :3]
    t = 2 * torch.cross(u, v, dim=-1)
    return v + q[..., 3:] * t + torch.cross(u, t, dim=-1)


def texp(w):
    a = torch.sqrt((w * w).sum(-1, keepdim=True) + 1e-12)
    return torch.cat([w * torch.sin(a / 2) / a, torch.cos(a / 2)], -1)


FREE = ["pelvis", "spine_01", "spine_02", "spine_03", "neck_01", "head"] + [
    f"{b}_{s}" for s in "lr" for b in ("clavicle", "upperarm", "lowerarm", "hand", "thigh", "calf", "foot")
]
WREG = dict(
    pelvis=1.5,
    spine_01=1.2,
    spine_02=1.2,
    spine_03=1.2,
    neck_01=2.5,
    head=2.0,
    clavicle=12.0,
    upperarm=0.35,
    lowerarm=0.35,
    hand=0.8,
    thigh=0.5,
    calf=0.5,
    foot=1.2,
)


def wreg(n):
    return WREG.get(n) or WREG[n[:-2]]


def hinge(up, lo, en):
    """the joint's axis in the lower bone's rest frame, and the sign that flexes"""
    p = lambda n: RW[IDX[n]][:3, 3]
    u = p(lo) - p(up)
    l = p(en) - p(lo)
    ax = np.cross(u, l)
    ax /= np.linalg.norm(ax)
    return RW[IDX[lo]][:3, :3].T @ ax


HINGE = {
    f"{lo}_{s}": hinge(f"{up}_{s}", f"{lo}_{s}", f"{en}_{s}")
    for s in "lr"
    for up, lo, en in (("upperarm", "lowerarm", "hand"), ("thigh", "calf", "foot"))
}
OUT = dict(
    enter=dict(mote_hatch=0.028, vireo_coupe=0.012, halden_suv=0.012, linden_saloon=0.02, skarv_gt=0.03, tolvan_box=0.012),
    exit=dict(mote_hatch=0.04, vireo_coupe=0.024, halden_suv=0.046, linden_saloon=0.035, skarv_gt=0.04, tolvan_box=0.03),
)
# The newer cars' modelled handles (grips.HOLDS) are not where GameSystems export/vehicles/<id>.anchors.json (d2b2c2fe6d) puts
# `handle`: the Linden's chrome bar starts 0.22 m ahead of it and 7 cm lower, the Skarv's pocket 8 cm ahead and 5 cm higher, the
# Tolvan's bar 0.38 m higher; their `innerHandle` floats 8 to 9 cm off the Linden's and the Skarv's door cards. The door-mounted
# wrist targets move by this much while they hold them (driver's side, the closed door's frame): car -> kind -> [(from, to, offset[,
# ease])], easing in and out over `ease` s inside the window. The Linden's bar is 0.3 m ahead of the anchor, near the hinge: its wrist
# goes back to the door's edge as it lets go (1.15 to 1.35 s), or the arm reaches round the opening door. Its exit's wrist goes from
# the door's inside to its outside skin for the push in one frame (3.15 s), 6 to 15 cm ahead of the rear edge: round the edge
SHIFT = dict(
    linden_saloon=dict(
        enter=[(0.0, 1.35, (0.0, -0.07, 0.21), 0.25), (3.8, 5.0, (-0.04, 0.0, 0.0))],
        exit=[(0.2, 1.4, (-0.04, 0.0, 0.0)), (3.0, 3.28, (0.0, 0.0, -0.2), 0.1)],
    ),
    skarv_gt=dict(enter=[(0.0, 1.5, (0.0, 0.05, 0.08)), (3.8, 5.0, (-0.04, 0.0, 0.0))], exit=[(0.2, 1.4, (-0.04, 0.0, 0.0))]),
    tolvan_box=dict(enter=[(0.0, 1.5, (0.0, 0.38, -0.04))]),
)

# the clip opens a door to 0.62 of its openAngle: 41 degrees for the Tolvan's, hinged at the front (z 3.06), which leaves 0.19 m
# between it and the cab over the steps (z 2.6 to 3.06). It swings on, full open, and back (as fast as the game plays a door):
# car -> kind -> (from, open, closing, back) s on the take's own clock (rig.RETIME). In, it swings from the handle's pull on, so
# 0.95 of it comes at 1.9 s, where CarEntry.OpenAt holds a carjack's pull-out with both feet on the ground (the bake's 1.35 s
# made that 2.1 s, the left foot on the lower tread)
WIDE = dict(tolvan_box=dict(enter=(0.5, 1.6, 3.45, 3.9), exit=(1.2, 1.7, 2.5, 3.0)))


class Take:
    def __init__(s, name, step=2, knot=0.11):
        s.name = name
        s.c = CL[name]
        s.car = s.c["car"]
        s.F = s.c["frames"]
        s.surf = Surf(s.car, s.c["doorNode"] or None)
        s.door = played_door(s.c)
        s.d0 = np.array(s.c["door"], float)
        wd = WIDE.get(s.car, {}).get(s.c["kind"])
        if wd:
            t = np.arange(s.F) / FPS
            u = np.clip(np.minimum((t - wd[0]) / (wd[1] - wd[0]), (wd[3] - t) / (wd[3] - wd[2])), 0, 1)
            s.door = played_door(dict(s.c, door=s.d0 + u * u * (3 - 2 * u) * (1 - s.d0)))
        rot, (rn, rt) = anim(name)
        s.lq = np.zeros((s.F, 54, 4))
        s.lt = np.zeros((s.F, 54, 3))
        for i in range(54):
            s.lq[:, i] = rot[i][: s.F] if i in rot else REST_Q[i]
            s.lt[:, i] = rt[: s.F] if i == rn else REST_T[i]
        s.root = np.array(s.c["root"]).reshape(-1, 4)
        s.idx = np.unique(np.r_[np.arange(0, s.F, step), s.F - 1])
        s.P0, s.Q0 = fk(name)
        s.snaps = s.unsnap()
        dur = (s.F - 1) / FPS
        n = max(4, int(round(dur / knot)))
        k = 3
        kn = np.r_[[0] * k, np.linspace(0, dur, n + 1), [dur] * k]
        t = np.clip(np.arange(s.F) / FPS, 0, dur - 1e-9)
        s.Bs = np.asarray(BSpline.design_matrix(t, kn, k).todense())
        s.K = s.Bs.shape[1]

    def unsnap(s, limit=0.12, legs=0.2):
        """the bake's arms jump 25 to 50 cm from one frame to the next where its hand IK lets go or takes hold: turn them across.
        So does a leg where its foot IK goes from the Tolvan's step to the cab's floor (48 cm at 2.55 s)"""
        out = {}
        moved = False
        for sd, arm in [(sd, a) for sd in "lr" for a in (True, False)]:
            J = [IDX[j + "_" + sd] for j in (("clavicle", "upperarm", "lowerarm", "hand") if arm else ("thigh", "calf", "foot", "ball"))]
            v = np.maximum(*(np.linalg.norm(np.diff(s.P0[:, k], axis=0), axis=1) for k in J[2:]))
            k = np.flatnonzero(v > (limit if arm else legs))
            if not len(k):
                continue
            wins = []
            for i in k:
                if wins and i - wins[-1][1] <= 10:
                    wins[-1][1] = i
                else:
                    wins.append([i, i])
            moved = True
            if arm:
                out[sd] = []
            for a, b in wins:
                a = max(0, a - 6)
                b = min(s.F - 1, b + 7)
                u = np.linspace(0, 1, b - a + 1)[:, None]
                for j in J:
                    p, q = s.lq[a, j], s.lq[b, j]
                    q = q * (-1 if p @ q < 0 else 1)
                    om = np.arccos(np.clip(p @ q, -1, 1))
                    so = max(np.sin(om), 1e-6)
                    s.lq[a : b + 1, j] = p * (1 - u) + q * u if om < 1e-3 else (np.sin((1 - u) * om) * p + np.sin(u * om) * q) / so
                    lo, hi = max(0, a - 5), min(s.F, b + 6)
                    z = s.lq[lo:hi, j].copy()
                    z *= np.r_[1, np.cumprod(np.where((z[1:] * z[:-1]).sum(-1) < 0, -1, 1))][:, None]
                    g = gaussian_filter1d(z, 2, axis=0, mode="nearest")
                    e = np.clip(np.minimum(np.arange(len(z)), np.arange(len(z))[::-1]) / 4, 0, 1)[:, None]
                    z = z * (1 - e) + g * e
                    s.lq[lo:hi, j] = z / np.linalg.norm(z, axis=-1, keepdims=True)
                if arm:
                    out[sd].append((a / FPS, b / FPS))
        if moved:
            s.K = 1
            s.BsT = torch.zeros(s.F, 1)
            P, Q, _ = s.fk(torch.zeros(1, 3 + 3 * len(FREE)), np.arange(s.F))
            s.P0, s.Q0 = P.numpy().astype(float), Q.numpy().astype(float)
        return out

    def move(s, hips=None, feet={}):
        """shift the whole body (ramp) and the footfalls (in step with each foot's own travel, so planted feet stay put)"""
        t = np.arange(s.F) / FPS
        H = np.zeros((s.F, 3))
        for a, b, d in hips or []:
            u = np.clip((t - a) / (b - a), 0, 1)
            H += (u * u * (3 - 2 * u))[:, None] * np.array(d)
        P = s.P0 + H[:, None]
        for sd in "lr":
            f = s.P0[:, IDX["foot_" + sd]]
            v = np.linalg.norm(np.gradient(f, axis=0), axis=1) * FPS
            v = np.maximum(0, v - 0.12)
            D = np.zeros((s.F, 3))
            for a, b, d in feet.get(sd, []):
                c = np.cumsum(v * ((t >= a) & (t <= b)))
                u = c / c[-1]
                D += (u * u * (3 - 2 * u))[:, None] * np.array(d)
            for j in ("foot_", "ball_"):
                P[:, IDX[j + sd]] = s.P0[:, IDX[j + sd]] + D
        s.root[:, :3] += H
        s.P0 = P

    def fk(s, x, ix):
        """x: K x (3+3n) spline offsets"""
        o = s.BsT[ix] @ x if len(x) == s.K else x
        lq = T(s.lq[ix])
        lt = T(s.lt[ix])
        R = T(s.root[ix])
        P = [None] * 54
        Q = [None] * 54
        h = R[:, 3] / 2
        y = torch.stack([0 * h, torch.sin(h), 0 * h, torch.cos(h)], -1)
        for i in ORDER:
            q = lq[:, i]
            n = NAMES[i]
            if n in FREE:
                j = 3 + 3 * FREE.index(n)
                w = o[:, j : j + 3]
                if n in HINGE:
                    a = T(HINGE[n])
                    w = a * (w @ a)[:, None] + 0.15 * (w - a * (w @ a)[:, None])
                q = tmul(q, texp(w))
            if PAR[i] is None:
                P[i] = trot(y, lt[:, i]) + R[:, :3]
                Q[i] = tmul(y, q)
            else:
                p = PAR[i]
                P[i] = P[p] + trot(Q[p], lt[:, i])
                Q[i] = tmul(Q[p], q)
            if n == "pelvis":
                P[i] = P[i] + o[:, :3]
        return torch.stack(P, 1), torch.stack(Q, 1), o

    def hands(s):
        """wrist targets: the baked ones, on the door as it really stands"""
        out = {}
        for side, h in (("l", "handL"), ("r", "handR")):
            p = np.array(s.c[h]).reshape(-1, 3)
            w = np.array(s.c[h + "W"])
            d = np.array(s.c[h + "Door"]) > 0
            if d.any():
                # the bake's wrists put the palm through the sheet metal: hold from the surface, not from inside it
                t = np.arange(s.F) / FPS
                sd = np.sign(p[:, 0])
                enter = "enter" in s.name
                outer = (t < 2) if enter else (t > 2.5)
                v = np.zeros((s.F, 3))
                v[:, 0] = np.where(outer, sd * OUT["enter" if enter else "exit"][s.car], -sd * 0.008)
                for a, b, o, *e in SHIFT.get(s.car, {}).get("enter" if enter else "exit", []):
                    u = ((t >= a) & (t <= b)) * 1.0 if not e else np.clip(np.minimum(t - a, b - t) / e[0], 0, 1)
                    v += u[:, None] * np.c_[-sd * o[0], np.full(s.F, o[1]), np.full(s.F, o[2])]
                q = doorframe(s.car, s.surf.door, s.door[:, None], doorframe(s.car, s.surf.door, -s.d0[:, None], p[:, None]) + v[:, None])[
                    :, 0
                ]
                p = np.where(d[:, None], q, p)
            for u, v in list(getattr(s, "drop", {}).get(side, [])) + s.snaps.get(side, []):
                t = np.arange(s.F) / FPS
                w = w * np.clip(np.maximum((u - t) / 0.12 + 1, (t - v) / 0.12 + 1), 0, 1)
            for u, v, q, e in getattr(s, "grab", {}).get(side, []):
                # a hold the take has not got (EDIT): the wrist on a fixed point, easing in and out over e s (or e = (in, out))
                t = np.arange(s.F) / FPS
                ei, eo = e if isinstance(e, tuple) else (e, e)
                k = np.clip(np.minimum((t - u) / ei, (v - t) / eo), 0, 1)
                k = k * k * (3 - 2 * k)
                p = p * (1 - k[:, None]) + np.array(q) * k[:, None]
                w = np.maximum(w, k)
            out[side] = (p if getattr(s, "held", None) is None else s.held[side], w)
        return out


HANDS = np.array([n.endswith(("Hand", "Fingers")) for n in SN]) * 1.0


def sph(P, Q):
    return P[:, SB] + trot(Q[:, SB], T(SO).expand(len(P), -1, -1))


def solve(
    s, guide=None, iters=(250, 500), margin=0.004, x0=None, ends=(None, None), hold_g=0.0, verbose=True, lr=0.02, wcol=3000.0, polish=False,
    more=None, soft=None
):
    s.BsT = T(s.Bs)
    ix = s.idx
    x = torch.zeros(s.K, 3 + 3 * len(FREE)) if x0 is None else T(x0).clone()
    x.requires_grad_(True)
    P0 = T(s.P0[ix])
    tt = ix / FPS
    H = s.hands()
    hw = np.stack([np.where([n.startswith("Left") for n in SN], H["l"][1][i], H["r"][1][i]) for i in ix])
    sr = T(SR - HANDS * (0.002 * np.clip(hw, 0, 1) - 0.004) - (0 if soft is None else soft[ix]))
    reg = T(np.r_[[60.0] * 3, np.repeat([wreg(n) for n in FREE], 3)])
    f = s.door[ix]
    ank = [IDX["foot_l"], IDX["foot_r"], IDX["ball_l"], IDX["ball_r"]]
    dur = s.c["duration"]

    def win(v):
        m = np.zeros(len(ix))
        [np.maximum(m, np.clip(np.minimum(tt - a * dur + 0.1, b * dur + 0.1 - tt) / 0.1, 0, 1), out=m) for a, b in zip(v[::2], v[1::2])]
        return m

    standing = s.P0[ix][:, IDX["foot_l"], 1] < 0.1, s.P0[ix][:, IDX["foot_r"], 1] < 0.1
    wf = [
        T(np.maximum(win(s.c["contactsLeft" if k % 2 == 0 else "contactsRight"]), 0) * 1.0 + standing[k % 2] * 0.35 + 0.002)
        for k in range(4)
    ]
    # feet the take (EDIT) stands on a step, off the ground: held as the clip's own contacts are; side -> [(from, to[, weight])] s.
    # A weight under 1 leads a swinging foot along its keys (the clip's own swing, under a moved pelvis, goes where it will)
    for k, sd in enumerate("lrlr"):
        for a, b, *g in getattr(s, "plant", {}).get(sd, []):
            wf[k] = torch.maximum(wf[k], T((g[0] if g else 1.0) * np.clip(np.minimum(tt - a + 0.1, b + 0.1 - tt) / 0.1, 0, 1)))
    opt = torch.optim.Adam([x], lr=lr)
    N = sum(iters)
    hold = [(T(H[c][0][ix]), T(H[c][1][ix]), IDX["hand_" + c]) for c in "lr"]
    EN = [(IDX["upperarm_" + c], IDX["lowerarm_" + c], IDX["hand_" + c], 0.995) for c in "lr"] + [
        (IDX["thigh_" + c], IDX["calf_" + c], IDX["foot_" + c], 0.99) for c in "lr"
    ]
    # on the seat the hips neither sink into it nor float
    enter = s.c["kind"] == "enter"
    seat = np.clip((tt - retime(s.name)(3.45)) / 0.3 if enter else (1.35 - tt) / 0.3, 0, 1)
    e = ends[1] if enter else ends[0]
    sy = float(s.P0[-1 if enter else 0, IDX["pelvis"], 1] + (0 if e is None else e[1]))
    sw = T(seat * (s.c["kind"] != "over"))
    near = None
    t0 = time.time()
    for it in range(N):
        grow = min(1.0, max(0.0, (it - iters[0] * 0.5) / (iters[0] * 0.8 + iters[1] * 0.35)))
        col = 0.0 if it < iters[0] * 0.5 and not polish else 1.0
        grow = 1.0 if polish else grow
        P, Q, o = s.fk(x, ix)
        L = (reg * o * o).sum(-1).mean() * 0.15
        ac = x[2:] - 2 * x[1:-1] + x[:-2]
        L = L + (T(np.r_[[60.0] * 3, [1.0] * (x.shape[1] - 3)]) * ac * ac).sum(-1).mean() * 6.0
        for k, a in enumerate(ank):
            L = L + (wf[k] * ((P[:, a] - P0[:, a]) ** 2).sum(-1)).mean() * 5000
        for tg, w, h in hold:
            L = L + (w * w * ((P[:, h] - tg) ** 2).sum(-1)).mean() * (45000 if polish else 15000)
        if more is not None:
            L = L + more(P, Q, ix)
        fl = torch.relu(0.005 + sr * 0.0 - sph(P, Q)[..., 1] + 0.0)  # nothing under the ground
        L = L + (fl**2).sum(-1).mean() * 200
        for u, l, e, m in EN:
            r = (P[:, e] - P[:, u]).norm(dim=-1) / ((P[:, l] - P[:, u]).norm(dim=-1) + (P[:, e] - P[:, l]).norm(dim=-1))
            L = L + (torch.relu(r - m) ** 2).mean() * 3000 + (torch.relu(0.36 - r) ** 2).mean() * 300
        # the hinge must not bend backwards
        for n, ax in HINGE.items():
            i = IDX[n]
            p = PAR[i]
            u = P[:, i] - P[:, p]
            c = [k for k in range(54) if PAR[k] == i][0]
            l = P[:, c] - P[:, i]
            a = trot(Q[:, i], T(ax).expand(len(ix), -1))
            sn = (torch.cross(u, l, dim=-1) * a).sum(-1) / (u.norm(dim=-1) * l.norm(dim=-1))
            L = L + (torch.relu(0.05 - sn) ** 2).mean() * 200 * (1.0)
        for e, k in ((ends[0], 0), (ends[1], -1)):
            L = L + ((o[k] - (0 if e is None else T(e))) ** 2 * reg).sum() * getattr(s, "endw", 2.0)
        hy = P[:, IDX["pelvis"], 1] - sy
        L = L + (sw * (torch.relu(-0.012 - hy) ** 2 + torch.relu(hy - 0.035) ** 2)).mean() * 6000
        if guide is not None:
            g = 1.0 if it < iters[0] else max(hold_g, 1 - (it - iters[0]) / (iters[1] * 0.7))
            for j, (gp, gw) in guide.items():
                L = L + g * (T(gw[ix]) * ((P[:, IDX[j]] - T(gp[ix])) ** 2).sum(-1)).mean() * 400
        if polish:
            # an arm or a leg takes its time
            for j in ("lowerarm_l", "lowerarm_r", "hand_l", "hand_r"):
                L = L + (torch.relu((P[1:, IDX[j]] - P[:-1, IDX[j]]).norm(dim=-1) - 0.085) ** 2).mean() * 20000
        if col:
            X = sph(P, Q)
            f = s.door[ix]
            if polish:
                X = torch.cat([X, (X[1:] + X[:-1]) / 2])
                f = np.r_[f, (f[1:] + f[:-1]) / 2]  # the game draws poses between the frames
            if it % (2 if polish else 3) == 0 or near is None:
                xn = X.detach().numpy().astype(float)
                near = []
                for d, q in s.surf.near(xn, f):
                    d = np.where(np.isfinite(d), d, 9.0)
                    n = (xn - q) / np.maximum(d, 1e-6)[..., None]
                    near.append((T(q), T(n), torch.tensor(d < 9)))
            for q, n, ok in near:
                rr = (torch.cat([sr, (sr[1:] + sr[:-1]) / 2]) if polish else sr) * (0.25 + 0.75 * grow) + margin * grow
                pen = torch.relu(rr - ((X - q) * n).sum(-1)) * ok
                L = L + (pen**2).sum(-1).mean() * wcol * (30.0 if polish else 1 + 5 * max(0.0, min(1.0, (it - 0.45 * N) / (0.35 * N))))
        opt.zero_grad()
        L.backward()
        opt.step()
        for g in opt.param_groups:
            g["lr"] = lr * (1.0 if it < N * 0.45 else 0.4 if it < N * 0.7 else 0.15 if it < N * 0.9 else 0.05)
        if verbose and it % 100 == 0:
            print(it, round(float(L), 3), round(time.time() - t0, 1), flush=True)
    with torch.no_grad():
        P, Q, o = s.fk(x, np.arange(s.F))
    s.P, s.Q, s.o, s.x = P.numpy().astype(float), Q.numpy().astype(float), o.numpy(), x.detach().numpy()
    return s


def pin(s, ends):
    """the ends exactly on the offsets asked for (the end term leaves up to 4 mm, the Tolvan's climb over the console 8 mm at a
    foot): a clamped spline's end offsets are its end coefficients"""
    for e, k in ((ends[0], 0), (ends[1], -1)):
        if e is not None:
            s.x[k] = e
    with torch.no_grad():
        P, Q, o = s.fk(T(s.x), np.arange(s.F))
    s.P, s.Q, s.o = P.numpy().astype(float), Q.numpy().astype(float), o.numpy()
    return s


def idle(car, iters=400, s=None):
    """constant offsets that put the seated driver clear of the car, hands on the wheel (the hands' own IK holds them there)"""
    s = s or Take(f"veh_{car}_idle")
    s.Bs = np.ones((s.F, 1))
    s.K = 1
    s.BsT = T(s.Bs)
    s.surf = Surf(s.car, "") if s.F > 1 else s.surf
    s.idx = np.arange(0, s.F, 24)
    ix = s.idx
    x = torch.zeros(1, 3 + 3 * len(FREE), requires_grad=True)
    reg = T(np.r_[[25.0] * 3, np.repeat([wreg(n) for n in FREE], 3)])
    opt = torch.optim.Adam([x], lr=0.01)
    P0 = T(s.P0[ix])
    sr = T(SR)
    fix = [IDX[j] for j in ("hand_l", "hand_r", "foot_l", "foot_r", "ball_l", "ball_r")]
    f = np.zeros(len(ix))
    Q0 = T(s.Q0[ix])
    for it in range(iters):
        P, Q, o = s.fk(x, ix)
        L = (reg * o * o).sum(-1).mean() * 0.15 + (torch.relu(o[:, :3].norm(dim=-1) - 0.022) ** 2).mean() * 2e5
        for a in fix:
            L = L + ((P[:, a] - P0[:, a]) ** 2).sum(-1).mean() * 3000
        X = sph(P, Q)
        for d, q in s.surf.near(X.detach().numpy().astype(float), f):
            ok = torch.tensor(np.isfinite(d))
            v = X - T(q)
            pen = torch.relu(sr - 0.003 - torch.sqrt((v * v).sum(-1) + 1e-10)) * ok
            L = L + (pen**2).sum(-1).mean() * 6000
        opt.zero_grad()
        L.backward()
        opt.step()
    with torch.no_grad():
        P, Q, o = s.fk(x, np.arange(s.F))
    s.P, s.Q, s.o, s.x = P.numpy().astype(float), Q.numpy().astype(float), o.numpy(), x.detach().numpy()
    return s


def key(t, pts):
    """smooth path through (time, value...)"""
    from scipy.interpolate import PchipInterpolator

    a = np.array(pts, float)
    return PchipInterpolator(a[:, 0], a[:, 1:], axis=0)(np.clip(t, a[0, 0], a[-1, 0]))


def summary(s):
    w = report(s.name, s.P, s.Q, s.door, s.surf)
    worst(s.name, w, s.c["duration"], 8)
    H = s.hands()
    for c in "lr":
        e = np.linalg.norm(s.P[:, IDX["hand_" + c]] - H[c][0], axis=1) * (H[c][1] > 0.99)
        i = e.argmax()
        print("   hand", c, "err max", round(e.max() * 100, 1), "cm @", round(i / FPS, 2), end="")
    for c in "lr":
        i = IDX["foot_" + c]
        on = s.P0[:, i, 1] < 0.075
        d = np.linalg.norm((s.P - s.P0)[:, i], axis=1)
        print("  foot", c, "moved on the ground", round(d[on].max(initial=0) * 100, 1), end="")
    print(
        "\n   offsets deg max",
        {n: int(np.degrees(np.linalg.norm(s.o[:, 3 + 3 * k : 6 + 3 * k], axis=1).max())) for k, n in enumerate(FREE)},
        "hips cm",
        np.round(abs(s.o[:, :3]).max(0) * 100, 1),
    )
    return w
