"""The passenger side: from its own seat over the console into the driver's (the end of enter_p), and back (the start of exit_p).
The bent knees, one foot after the other, the hips over the lever, the head under the roof. After takes.py's passenger side:

  python tools/character/vehicle-clearance/across.py mote enter
"""

import sys, pickle
from takes import *

# the console's top between the front seats (y); the Tolvan's seats stand 0.31 m over the flat engine cover between them, so its
# hips cross at the seats' height (HIPS) rather than just over the cover
TOP = dict(mote=0.6, vireo=0.55, halden=0.68, linden=0.58, skarv=0.42, tolvan=1.56)
HIPS = dict(tolvan=1.95)
SECONDS = 1.5


def local(P, Q, root):
    """joint turns and the hips' place under the root, from a pose in the car's frame"""
    h = root[3] / 2
    iy = np.array([0, -np.sin(h), 0, np.cos(h)])
    q = np.array([qmul(iy, Q[i]) if PAR[i] is None else qmul(Q[PAR[i]] * [-1, -1, -1, 1], Q[i]) for i in range(54)])
    return q / np.linalg.norm(q, axis=-1, keepdims=True)


def seated(c):
    s = Take(f"veh_{c}_idle")
    s.Bs = np.ones((s.F, 1))
    s.K = 1
    s.BsT = T(s.Bs)
    P, Q, _ = s.fk(T(ID[c])[None], np.arange(1))
    return P.numpy()[0].astype(float), Q.numpy()[0].astype(float), s.root[0]


class Over(Take):
    def __init__(s, c, kind):
        s.car0 = c
        s.snaps = {}
        s.name = f"veh_{c}_{kind}_over"
        base = CL[f"veh_{c}_{kind}_p"]
        d = pickle.load(open(WORK + f"veh_{c}_{kind}_p.pkl", "rb"))
        k = -1 if kind == "enter" else 0
        A = (d["P"][k], d["Q"][k], np.array(d["root"][k]))
        B = seated(c)
        s.back = kind == "exit"
        E = (B, A) if s.back else (A, B)
        s.F = F = int(SECONDS * 60) + 1
        s.car = base["car"]
        s.surf = Surf(s.car, "over")
        s.door = np.zeros(F)
        s.d0 = s.door
        s.ends = E
        s.endw = 3000.0
        s.c = dict(kind="over", duration=SECONDS, contactsLeft=[], contactsRight=[], doorNode="", car=s.car)
        a, b = (local(*e) for e in E)
        b = b * np.where((a * b).sum(-1) < 0, -1, 1)[:, None]
        t = np.arange(F) / (F - 1)
        u = t * t * (3 - 2 * t)
        om = np.arccos(np.clip((a * b).sum(-1), -1, 1))
        so = np.maximum(np.sin(om), 1e-6)
        s.lq = np.where(
            (om < 1e-3)[None, :, None],
            a + (b - a) * u[:, None, None],
            (np.sin((1 - u)[:, None] * om) / so)[..., None] * a + (np.sin(u[:, None] * om) / so)[..., None] * b,
        )
        s.lq /= np.linalg.norm(s.lq, axis=-1, keepdims=True)
        s.root = E[0][2] + (E[1][2] - E[0][2]) * u[:, None]
        s.lt = np.repeat(REST_T[None], F, 0)
        for j in (IDX["Root"], IDX["pelvis"]):
            hip = lambda e: qrot(e[1][PAR[j]] * [-1, -1, -1, 1], e[0][j] - e[0][PAR[j]])
            s.lt[:, j] = hip(E[0]) + (hip(E[1]) - hip(E[0])) * u[:, None]
        s.idx = np.arange(F)
        dur = SECONDS
        n = 14
        kn = np.r_[[0] * 3, np.linspace(0, dur, n + 1), [dur] * 3]
        s.Bs = np.asarray(BSpline.design_matrix(np.clip(np.arange(F) / 60, 0, dur - 1e-9), kn, 3).todense())
        s.K = s.Bs.shape[1]
        s.BsT = T(s.Bs)
        P, Q, _ = s.fk(torch.zeros(s.K, 3 + 3 * len(FREE)), np.arange(F))
        s.P0, s.Q0 = P.numpy().astype(float), Q.numpy().astype(float)
        for x, e in ((0, E[0]), (-1, E[1])):
            print("end error", round(float(abs(s.P0[x] - e[0]).max()) * 1000, 2), "mm")

    def hands(s):
        z = np.zeros(s.F)
        return {h: (s.P0[:, IDX["hand_" + h]], z) for h in "lr"}

    def guides(s):
        c = s.car0
        t = np.linspace(0, 1, s.F)
        top = TOP[c]
        tt = 1 - t if s.back else t
        A, B = (s.ends[1], s.ends[0]) if s.back else s.ends
        G = {}
        # the paths' x and z are the first three's: the newer cars' seats stand wider apart (k) and further forward (CFG z0)
        z0 = CFG[c].get("z0", 0.0)
        k = 1.0 if s.car in LEGACY else abs(next(q for q in car(s.car)[1]["seats"] if q["id"] == "driver")["anchors"]["seat"][0]) / 0.38

        def path(n, a, b, mid, w=1.0):
            p0, p1 = A[0][IDX[n]], B[0][IDX[n]]
            pts = [(0, *p0)] + ([(a, *p0)] if a > 0 else []) + mid + ([(b, *p1)] if b < 1 else []) + [(1, *p1)]
            G[n] = (key(tt, pts), np.clip(np.minimum(t, 1 - t) / 0.08, 0, 1) * w)

        pa, pb = A[0][IDX["pelvis"]], B[0][IDX["pelvis"]]
        y = HIPS.get(c, top + 0.155)
        path("pelvis", 0.12, 0.9, [(0.38, 0.2 * k, y - 0.02, z0 - 0.12), (0.52, 0, y, z0 - 0.13), (0.68, -0.2 * k, y - 0.02, z0 - 0.12)])
        ha = A[0][IDX["head"]]
        path("head", 0.05, 0.95, [(0.35, 0.2 * k, ha[1] - 0.06, z0 + 0.02), (0.52, 0, ha[1] - 0.08, z0 + 0.03), (0.7, -0.22 * k, ha[1] - 0.06, z0 + 0.0)], 0.6)
        for sd, a, b in (("r", 0.02, 0.5), ("l", 0.45, 0.96)):
            f = A[0][IDX["foot_" + sd]]
            m = (a + b) / 2
            path(
                "foot_" + sd,
                a,
                b,
                [
                    (a + 0.3 * (b - a), f[0] * 0.8, top + 0.1, z0 + 0.42),
                    (m, 0 if sd == "l" else -0.0, top + 0.16, z0 + 0.4),
                    (a + 0.72 * (b - a), -0.2 * k, top + 0.1, z0 + 0.42),
                ],
                1.2,
            )
        return G


def over(c, kind, iters=(500, 1100)):
    s = Over(c, kind)
    z = np.zeros(3 + 3 * len(FREE))
    solve(s, s.guides(), iters, ends=(z, z), hold_g=0.04)
    r = lambda: worst(s.name, report(s.name, s.P, s.Q, s.door, s.surf), SECONDS, 8)
    r()
    solve(s, None, (1, 900), x0=s.x, ends=(z, z), polish=True, lr=0.004)
    if s.car not in LEGACY:
        pin(s, (z, z))  # on both seats exactly: the end term left the Tolvan's right foot 8 mm off the idle's
    r()
    print(
        "ends off mm",
        (abs(s.P[0] - s.ends[0][0]).max() * 1000).round(1),
        (abs(s.P[-1] - s.ends[1][0]).max() * 1000).round(1),
        "hips v max",
        (np.linalg.norm(np.diff(s.P[:, IDX["pelvis"]], axis=0), axis=1).max() * 60).round(2),
        "deg",
        {n: int(np.degrees(np.linalg.norm(s.o[:, 3 + 3 * k : 6 + 3 * k], axis=1).max())) for k, n in enumerate(FREE)},
    )
    pickle.dump(dict(x=s.x, P=s.P, Q=s.Q, root=s.root), open(WORK + f"{s.name}.pkl", "wb"))
    return s


if __name__ == "__main__":
    over(*sys.argv[1:])
