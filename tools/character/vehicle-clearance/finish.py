"""The last pass over a solved take: the hands on what they hold (grips.py), and the whole skin out of the car (the capsules and the
balls that cover it, cars.py). Starts from takes.py's and across.py's results and keeps their ends, so the takes still join.

  python tools/character/vehicle-clearance/finish.py tolvan          a car's twelve (with the climbs over the console), three at
                                                                     a time (after grips.py); the cars not named keep theirs
  python tools/character/vehicle-clearance/finish.py vireo enter d   one of them (d, p or over)
"""

import sys, pickle, subprocess
from grips import *

#  contact: from, to (the hand holds), coming, leaving (seconds)
WINDOW = dict(
    enter=[("open", 0.43, 1.15, 0.3, 0.25), ("pull", 4.4, 4.63, 0.3, 0.25)],
    exit=[("unlatch", 0.58, 1.02, 0.3, 0.25), ("push", 3.28, 3.57, 0.3, 0.3)],
    over=[],
)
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
        for what, a, b, i, o in WINDOW[s.kind]:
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
            s.soft[:, k] = np.maximum(s.soft[:, k], 0.012 * np.clip(w * 2 - 1, 0, 1)[:, None])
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


if __name__ == "__main__":
    a = sys.argv[1:]
    if len(a) == 3 and a[0] in CID and a[1] in ("enter", "exit") and a[2] in ("d", "p", "over"):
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
