"""The last pass over a solved take: the hands on what they hold (grips.py), and the whole skin out of the car (the capsules and the
balls that cover it, cars.py). Starts from takes.py's and across.py's results and keeps their ends, so the takes still join.

  python tools/character/vehicle-clearance/finish.py tolvan          a car's twelve (with the climbs over the console), three at
                                                                     a time (after grips.py); the cars not named keep theirs
  python tools/character/vehicle-clearance/finish.py vireo enter d   one of them (d, p or over)
  python tools/character/vehicle-clearance/finish.py skarv exit ease the eases (EASE) on a car's finished takes: after one of them
                                                                     is finished again (the whole car's run does them itself)
"""

import sys, pickle, subprocess
from grips import *

#  contact: from, to (the hand holds), coming, leaving (seconds)
WINDOW = dict(
    enter=[("open", 0.43, 1.15, 0.3, 0.25), ("pull", 4.4, 4.63, 0.3, 0.25)],
    exit=[("unlatch", 0.58, 1.02, 0.3, 0.25), ("push", 3.28, 3.57, 0.3, 0.3)],
    over=[],
)
# where a car's take (car, kind, side) needs other windows than these. The Tolvan driver's fingers close on its high bar in the
# last 0.15 s of the reach up to it: closed over 0.3 s, they hooked through the bar's face on the way up (2.0 cm in
# CarEntryClearanceTests at 0.36 s). The Skarv's hand leaves its low door in 0.15 s, so he is up straight 0.15 s after the push
# (HeStandsStraightOnceTheDoorIsPushed)
WINDOWS = {
    ("tolvan", "enter", "d"): [("open", 0.43, 1.15, 0.15, 0.25), ("pull", 4.4, 4.63, 0.3, 0.25)],
    ("skarv", "exit", "d"): [("unlatch", 0.58, 1.02, 0.3, 0.25), ("push", 3.28, 3.57, 0.3, 0.15)],
    ("skarv", "exit", "p"): [("unlatch", 0.58, 1.02, 0.3, 0.25), ("push", 3.28, 3.57, 0.3, 0.15)],
}
# and where the fingers may not sink into what they hold while they close on it or let go (only on it): car, kind, side, contact
HARD = {("tolvan", "enter", "d", "open")}
# eases on the finished takes, without a solve (ease(), after the takes are finished): car, kind -> what
#   join: frames on either side of the hand-over from the climb over the console to the passenger's own take, put on one min-jerk
#         curve. The two are solved apart and only pinned to the same pose there: in the Skarv the head came in at 2.9 cm a
#         frame and went back out at 2.7 the next (a 6 cm nod)
#   fall: from when (s, the end of the push) the hand that pushed the door shut falls to its side as the take ends. The bake's
#         own arm flicked up once the hand had let go (the wrist from 0.79 to 1.03 m, the elbow bent to 84 degrees)
EASE = {("skarv", "exit"): dict(join=10, fall=3.57)}


def window(c, kind, side):
    """car (short name), kind, side (d, p or over) -> the contact windows"""
    return WINDOWS.get((c, kind, side), WINDOW[kind if side != "over" else "over"])


BODY = ("pelvis", "spine_03", "head", "upperarm_l", "upperarm_r", "lowerarm_l", "lowerarm_r", "hand_l", "hand_r")
smooth = lambda u: u * u * (3 - 2 * u)


def slerp(a, b, u):
    b = b * np.where((a * b).sum(-1, keepdims=True) < 0, -1, 1)
    o = np.arccos(np.clip((a * b).sum(-1, keepdims=True), -1, 1))
    so = np.maximum(np.sin(o), 1e-6)
    q = np.where(o < 1e-3, a + (b - a) * u, (np.sin((1 - u) * o) * a + np.sin(u * o) * b) / so)
    return q / np.linalg.norm(q, axis=-1, keepdims=True)


class Finish(Take):
    def __init__(s, c, kind, side):
        s.name = f"veh_{c}_{kind}_{side}"
        s.kind = kind if side != "over" else "over"
        d = pickle.load(open(WORK + s.name + ".pkl", "rb"))
        s.old = d
        s.F = len(d["P"])
        s.car = CID[c]
        s.P0, s.Q0 = d["P"].copy(), d["Q"].copy()
        s.lq, s.lt, s.root = base(d["P"], d["Q"], d["root"])
        if s.kind == "over":
            s.c = dict(kind="over", duration=(s.F - 1) / FPS, contactsLeft=[], contactsRight=[], doorNode="", car=s.car)
            s.node, s.door = "", np.zeros(s.F)
            s.surf = Surf(s.car, "over")
        else:
            s.c = CL[s.name]
            s.node, s.door = s.c["doorNode"], np.asarray(d["door"])
            s.surf = Surf(s.car, s.node)
        s.side = side
        s.h = "l" if side == "p" else "r"
        s.endw = 3000.0
        s.idx = np.arange(s.F)
        dur = (s.F - 1) / FPS
        n = max(4, int(round(dur / 0.09)))
        kn = np.r_[[0] * 3, np.linspace(0, dur, n + 1), [dur] * 3]
        s.Bs = np.asarray(BSpline.design_matrix(np.clip(np.arange(s.F) / FPS, 0, dur - 1e-9), kn, 3).todense())
        s.K = s.Bs.shape[1]
        s.grips(c)
        s.wheel(c)

    def wheel(s, c):
        """On the wheel a hand keeps the seated driver's grip, which is clear of the dash. The solved exit of the Vireo dodged the dash
        with the hand turned by 80 degrees within five frames, and the cross-fade from the seat went through it."""
        s.rim = []
        if s.kind == "over" or s.side != "d":
            return
        from solve import Take as Raw

        i = Raw(f"veh_{c}_idle")
        i.Bs = np.ones((i.F, 1))
        i.K = 1
        i.BsT = T(i.Bs)
        Q = i.fk(T(pickle.load(open(WORK + "idle.pkl", "rb"))[c])[None], np.arange(1))[1]
        t = np.arange(s.F) / FPS
        r = retime(s.name)  # the raw take's times
        ease = lambda a, b: smooth(np.clip((t - r(a)) / (r(b) - r(a)), 0, 1))
        when = dict(enter=dict(l=ease(3.7, 4.2), r=ease(5.0, 5.2)), exit=dict(l=1 - ease(0.5, 1.3), r=1 - ease(0.1, 0.35)))[s.kind]
        for h, w in when.items():
            j = IDX["hand_" + h]
            s.rim.append((T(w), Q[0, j], j))
            grip = qmul(s.Q0[:, PAR[j]] * [-1, -1, -1, 1], np.broadcast_to(Q[0, j].numpy().astype(float), (s.F, 4)))
            s.lq[:, j] = slerp(s.lq[:, j], grip, w[:, None])  # start on the same side of the dash's edge
            s.soft[:, HS[h]] = np.maximum(s.soft[:, HS[h]], 0.007 * w[:, None])  # fingers round a rim are a centimetre from the dash

    def grips(s, c):
        t = np.arange(s.F) / FPS
        s.soft = np.zeros((s.F, len(SB)))
        s.hold = []
        s.held = np.zeros(s.F)
        G = pickle.load(open(WORK + f"grips-{c}.pkl", "rb")) if WINDOW[s.kind] else {}
        m = 1 if s.h == "r" else -1
        for what, a, b, i, o in window(c, s.kind, s.side):
            g = G[c, what][0]
            w = smooth(np.clip(np.minimum((t - a) / i + 1, (b - t) / o + 1), 0, 1))
            for j, q in g["fingers"].items():
                e = IDX[j]
                if m < 0:
                    d = qmul(REST_Q[e] * [-1, -1, -1, 1], q) * [1, -1, -1, 1]
                    e = IDX[j[:-1] + "l"]
                    q = qmul(REST_Q[e], d)
                s.lq[:, e] = slerp(s.lq[:, e], np.broadcast_to(q, (s.F, 4)), w[:, None])
            k = HS[s.h]
            s.soft[:, k] = np.maximum(s.soft[:, k], 0.012 * (np.clip(w * 2 - 1, 0, 1) if (c, s.kind, s.side, what) not in HARD else w >= 0.999)[:, None])
            s.held = np.maximum(s.held, w)
            W = np.where(w >= 0.999, 1.0, 0.0) + 0.02 * np.clip(w * 2 - 1, 0, 1)
            s.hold.append((T(W), T(g["tips"] * [m, 1, 1]), T(g["wrist"] * [m, 1, 1]), what))

    def hands(s):
        out = {}
        for h in "lr":
            w = np.asarray(s.old["H"][h][1]).copy() if "H" in s.old else np.zeros(s.F)
            if s.kind != "over":
                w *= np.array(s.c["hand" + h.upper() + "Door"]) < 0.5
            if h == s.h:
                w = w * (1 - s.held)
            out[h] = (s.P0[:, IDX["hand_" + h]], w)
        return out

    def more(s, P, Q, ix):
        L = 0.0
        k = TIP[s.h]
        for W, tips, wrist, what in s.hold:
            on = np.flatnonzero(W.numpy() > 0)
            X = P[on][:, SB[k]] + trot(Q[on][:, SB[k]], T(SO[k]).expand(len(on), -1, -1))
            X = closed(s.car, s.door[on], X, s.node)
            e = X - tips
            L = L + (W[on] * (e**2).sum((-1, -2))).sum() / len(ix) * 20000
            w = closed(s.car, s.door[on], P[on][:, None, IDX["hand_" + s.h]], s.node)[:, 0] - wrist
            L = L + (W[on] * (w**2).sum(-1)).sum() / len(ix) * (8000 if what == "push" else 300)
        for w, q, j in s.rim:
            for a in ([0.0, 1.0, 0.0], [1.0, 0.0, 0.0]):
                L = L + (w[ix] * ((trot(Q[:, j], T(a).expand(len(ix), -1)) - trot(q[None], T(a)[None])) ** 2).sum(-1)).mean() * 5
        # the body keeps the take's own movement: without this it swings on after a hand has let go (the shoulders by 70 degrees)
        b = [IDX[j] for j in BODY]
        u = T(np.maximum((1 - s.held[ix]) ** 2, 0.02))
        L = L + (u * ((P[:, b] - T(s.P0[ix][:, b])) ** 2).sum((-1, -2))).mean() * 200
        f = [IDX[j] for j in ("foot_l", "foot_r", "ball_l", "ball_r")]
        return L + ((P[:, f] - T(s.P0[ix][:, f])) ** 2).sum(-1).mean() * 150


def contact(s):
    """the fingertips from where they should be, mm"""
    out = {}
    k = TIP[s.h]
    X = s.P[:, SB[k]] + qrot(s.Q[:, SB[k]], np.broadcast_to(SO[k], (s.F, len(k), 3)))
    for W, tips, wrist, what in s.hold:
        on = W.numpy() > 0.9
        e = np.linalg.norm(doorframe(s.car, s.node, -s.door[on][:, None], X[on]) - tips.numpy(), axis=-1)
        out[what] = (round(float(e.mean()) * 1000, 1), round(float(e.max()) * 1000, 1))
    return out


def turned(s):
    """how far the pass turned the chest from the take it started from, in degrees, and when"""
    k = IDX["spine_03"]
    q = qmul(s.Q0[:, k] * [-1, -1, -1, 1], s.Q[:, k])
    a = np.degrees(2 * np.arccos(np.clip(abs(q[:, 3]), 0, 1)))
    return round(float(a.max()), 1), round(float(a.argmax()) / FPS, 2)


def finish(c, kind, side, its=(1, 900)):
    s = Finish(c, kind, side)
    z = np.zeros(3 + 3 * len(FREE))
    ends = (None if s.kind == "enter" else z, None if s.kind == "exit" else z)
    r = lambda: (worst(s.name, report(s.name, s.P, s.Q, s.door, s.surf), s.c["duration"], 8), print("   tips off mm (mean, max)", contact(s)))
    solve(s, None, its, ends=ends, polish=True, lr=0.012, margin=0.006, more=s.more, soft=s.soft)
    r()
    solve(s, None, (1, 200), x0=s.x, ends=ends, polish=True, lr=0.004, margin=0.006, more=s.more, soft=s.soft)
    if s.car not in LEGACY:
        pin(s, ends)  # the ends exactly where the takes put them (the end term left the Tolvan's 1.2 mm off)
    r()
    print("   chest turned from the take (deg, s)", turned(s))
    v = np.linalg.norm(np.diff(s.P, axis=0), axis=-1)
    print("   fastest, m a frame:", {n: round(float(v[:, IDX[n]].max()), 3) for n in ("pelvis", "head", "hand_l", "hand_r", "foot_l", "foot_r")})
    on = s.P0[:, :, 1] < 0.075
    print("   planted feet moved, cm", [round(float((np.linalg.norm(s.P - s.P0, axis=-1) * on)[:, IDX[j]].max()) * 100, 1) for j in ("foot_l", "foot_r")],
          "ends moved, mm", [round(float(abs(s.P[k] - s.P0[k])[[IDX[j] for j in ("pelvis", "head", "foot_l", "hand_l")]].max()) * 1000, 2) for k in (0, -1)])  # fmt: skip
    out = dict(s.old, x=s.x, P=s.P, Q=s.Q, root=s.root)
    pickle.dump(out, open(WORK + s.name + ".fin.pkl", "wb"))
    return s


def pose(lq, lt, root):
    """positions and turns in the car's frame from joint turns, joint places under the bone above and the root (numpy, float64)"""
    h = root[:, 3] / 2
    y = np.stack([0 * h, np.sin(h), 0 * h, np.cos(h)], -1)
    P, Q = np.zeros(lt.shape), np.zeros(lq.shape)
    for i in ORDER:
        if PAR[i] is None:
            P[:, i], Q[:, i] = qrot(y, lt[:, i]) + root[:, :3], qmul(y, lq[:, i])
        else:
            P[:, i], Q[:, i] = P[:, PAR[i]] + qrot(Q[:, PAR[i]], lt[:, i]), qmul(Q[:, PAR[i]], lq[:, i])
    return P, Q


def hermite(s, p0, v0, p1, a0=0.0, v1=0.0, a1=0.0):
    """the quintic from p0 (velocity v0, acceleration a0) at s 0 to p1 (v1, a1) at s 1; velocities per unit of s"""
    s = s.reshape((-1,) + (1,) * (np.ndim(p0)))
    return (
        (1 - 10 * s**3 + 15 * s**4 - 6 * s**5) * p0
        + (s - 6 * s**3 + 8 * s**4 - 3 * s**5) * v0
        + (s**2 / 2 - 1.5 * s**3 + 1.5 * s**4 - s**5 / 2) * a0
        + (s**3 / 2 - s**4 + s**5 / 2) * a1
        + (-4 * s**3 + 7 * s**4 - 3 * s**5) * v1
        + (10 * s**3 - 15 * s**4 + 6 * s**5) * p1
    )


def bridge(x, a, b):
    """x[a:b+1] on the min-jerk curve that leaves x[a] and reaches x[b] with the velocity and acceleration the frames outside
    them give"""
    n = b - a
    v0, a0 = (3 * x[a] - 4 * x[a - 1] + x[a - 2]) / 2, x[a] - 2 * x[a - 1] + x[a - 2]
    v1, a1 = (-3 * x[b] + 4 * x[b + 1] - x[b + 2]) / 2, x[b] - 2 * x[b + 1] + x[b + 2]
    x = x.copy()
    x[a : b + 1] = hermite(np.linspace(0, 1, n + 1), x[a], v0 * n, x[b], a0 * n * n, v1 * n, a1 * n * n)
    return x


def joined(P, Q, root, a, b):
    """every joint turn, the hips' and the root's place eased from frame a to b (bridge)"""
    lq, lt, rt = base(P, Q, root)
    lq = bridge(lq, a, b)
    lq /= np.linalg.norm(lq, axis=-1, keepdims=True)
    for j in ("pelvis", "Root"):
        lt[:, IDX[j]] = bridge(lt[:, IDX[j]], a, b)
    rt = bridge(rt, a, b)
    return (*pose(lq, lt, rt), rt)


def arc(a, b):
    """the shortest turn from direction a to b"""
    a, b = (v / np.linalg.norm(v, axis=-1, keepdims=True) for v in (a, b))
    q = np.concatenate([np.cross(a, b), 1 + (a * b).sum(-1, keepdims=True)], -1)
    return q / np.linalg.norm(q, axis=-1, keepdims=True)


def fall(P, Q, root, h, k0, fit=6):
    """the arm (side h) that lets go at frame k0 falls to the take's last pose: the wrist's direction from the shoulder and its
    distance (how straight the elbow is) on min-jerk curves that leave with the hand's own motion (a line through the frames
    before k0: the solve's jitter by a few mm) and come to rest on the last frame's, the elbow by two-bone IK on the side the
    eased pose bends it to; the turns along the bones eased from the one pose to the other. The body above the arm is the take's"""
    lq, lt, rt = base(P, Q, root)
    e, n = len(P) - 1, len(P) - 1 - k0
    s = np.linspace(0, 1, n + 1)
    c, u, l, w = (IDX[f"{b}_{h}"] for b in ("clavicle", "upperarm", "lowerarm", "hand"))
    for j in (u, l, w):
        lq[k0:, j] = slerp(np.broadcast_to(lq[k0, j], (n + 1, 4)), np.broadcast_to(lq[e, j], (n + 1, 4)), hermite(s, 0.0, 0.0, 1.0)[:, None])
    P1, Q1 = pose(lq, lt, rt)
    r = P[:, w] - P[:, u]
    m = np.linalg.norm(r, axis=-1)
    d = r / m[:, None]
    tt = np.arange(k0 - fit, k0 + 1)
    vd, vm = np.polyfit(tt, d[tt], 1)[0], np.polyfit(tt, m[tt], 1)[0]
    d = hermite(s, d[k0], vd * n, d[e])
    d /= np.linalg.norm(d, axis=-1, keepdims=True)
    S = P1[k0:, u]
    X = S + d * hermite(s, m[k0], vm * n, m[e])[:, None]
    L1, L2 = np.linalg.norm(REST_T[l]), np.linalg.norm(REST_T[w])
    D = X - S
    g = np.clip(np.linalg.norm(D, axis=-1, keepdims=True), 1e-4, L1 + L2 - 1e-4)
    D /= np.linalg.norm(D, axis=-1, keepdims=True)
    a = (L1 * L1 - L2 * L2 + g * g) / (2 * g)
    pole = P1[k0:, l] - S
    pole -= (pole * D).sum(-1, keepdims=True) * D
    pole /= np.maximum(np.linalg.norm(pole, axis=-1, keepdims=True), 1e-9)
    E = S + a * D + np.sqrt(np.maximum(L1 * L1 - a * a, 0)) * pole
    r1 = arc(P1[k0:, l] - S, E - S)
    Qu = qmul(r1, Q1[k0:, u])
    r2 = arc(qrot(r1, P1[k0:, w] - P1[k0:, l]), X - E)
    Ql = qmul(r2, qmul(r1, Q1[k0:, l]))
    lq[k0 + 1 :, u] = qmul(Q1[k0 + 1 :, c] * [-1, -1, -1, 1], Qu[1:])
    lq[k0 + 1 :, l] = qmul(Qu[1:] * [-1, -1, -1, 1], Ql[1:])
    return (*pose(lq, lt, rt), rt)


def splice(old, new, a, b):
    """frames a to b (not b) from the new pose, the others exactly as they were"""
    out = [np.array(x, copy=True) for x in old]
    for x, y in zip(out, new):
        x[a:b] = y[a:b]
    return out


def ease(c, kind):
    """EASE on the car's finished takes, in place (each .fin.pkl keeps the finish's own pose as 'finished', and eases from it: run it
    again after any of them is finished again)"""
    what = EASE.get((c, kind))
    if not what:
        return
    names = {sd: f"veh_{c}_{kind}_{sd}" for sd in ("d", "p", "over")}
    D = {sd: pickle.load(open(WORK + n + ".fin.pkl", "rb")) for sd, n in names.items() if os.path.exists(WORK + n + ".fin.pkl")}
    src = {sd: d.get("finished", dict(P=d["P"], Q=d["Q"], root=np.asarray(d["root"], float))) for sd, d in D.items()}
    out = {sd: dict(v) for sd, v in src.items()}
    if "join" in what and {"p", "over"} <= set(D):
        # the climb comes first out of the car, last into it; the frame they share is the hand-over
        k = what["join"]
        a, b = (out["over"], out["p"]) if kind == "exit" else (out["p"], out["over"])
        J = len(a["P"]) - 1
        assert np.abs(a["P"][-1] - b["P"][0]).max() < 1e-4, "the climb and the take do not meet: finish them both again"
        P0, Q0, R0 = (np.concatenate([a[x][:-1], b[x]]) for x in ("P", "Q", "root"))
        P, Q, R = splice((P0, Q0, R0), joined(P0, Q0, R0, J - k, J + k), J - k + 1, J + k)
        a.update(P=P[: J + 1], Q=Q[: J + 1], root=R[: J + 1])
        b.update(P=P[J:], Q=Q[J:], root=R[J:])
        m = np.linalg.norm(P - P0, axis=-1).max(0)
        print(f"{c} {kind}: the hand-over eased over {2 * k} frames; moved at most (cm) head {m[IDX['head']] * 100:.1f}, hips {m[IDX['pelvis']] * 100:.1f}, any {m.max() * 100:.1f}")
    if "fall" in what:
        for sd in set(D) & {"d", "p"}:
            h = "l" if sd == "p" else "r"
            v = out[sd]
            k0 = int(what["fall"] * FPS + 1e-6)
            P, Q, R = splice((v["P"], v["Q"], v["root"]), fall(v["P"], v["Q"], v["root"], h, k0), k0 + 1, len(v["P"]) - 1)
            y = P[:, IDX["hand_" + h], 1]
            print(f"{names[sd]}: the {h} arm falls from {what['fall']} s; wrist at most {y[int(what['fall'] * FPS):].max():.3f} m (was {v['P'][int(what['fall'] * FPS):, IDX['hand_' + h], 1].max():.3f})")
            v.update(P=P, Q=Q, root=R)
    for sd, d in D.items():
        d.update(finished=src[sd], P=out[sd]["P"], Q=out[sd]["Q"], root=out[sd]["root"])
        pickle.dump(d, open(WORK + names[sd] + ".fin.pkl", "wb"))


if __name__ == "__main__":
    a = sys.argv[1:]
    if len(a) == 3 and a[0] in CID and a[1] in ("enter", "exit") and a[2] == "ease":
        ease(a[0], a[1])
    elif len(a) == 3 and a[0] in CID and a[1] in ("enter", "exit") and a[2] in ("d", "p", "over"):
        finish(*a)
    elif not a or not set(a) <= set(CID):
        raise SystemExit(__doc__)
    else:
        todo = [(c, k, sd) for sd in ("d", "p", "over") for k in ("enter", "exit") for c in a]
        run = []
        while todo or run:
            while todo and len(run) < int(os.environ.get("U5E_JOBS", "3")):
                t = todo.pop(0)
                run.append(subprocess.Popen([sys.executable, __file__, *t], stdout=open(WORK + "fin_" + "_".join(t) + ".log", "w"), stderr=subprocess.STDOUT))
            p = run.pop(0)
            if p.wait():
                raise SystemExit(f"failed: {p.args}")
        for c in a:
            for k in ("enter", "exit"):
                ease(c, k)
