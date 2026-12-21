"""The takes of the six cars: what each needs to get round the roof edge, the sill and the door (worked out on the driver's side).

  node tools/character/bake-vehicle-clips.mjs ...                 the raw takes into .cache/character
  python tools/character/vehicle-clearance/takes.py all tolvan    solves a car's ten takes (.cache/character/clearance, logs next
                                                                  to the results); the cars not named keep theirs
  python tools/character/vehicle-clearance/takes.py vireo enter d    or one of them
  python tools/character/vehicle-clearance/grips.py tolvan        how the hands lie on the handles and levers
  python tools/character/vehicle-clearance/finish.py tolvan       the last pass: hands on them, the whole skin out of the car
  python tools/character/vehicle-clearance/skin.py                checks them: the real skin against the car's triangles
  python tools/character/vehicle-clearance/write.py               writes the game's files
  python tools/character/vehicle-clearance/push_height.py         then: the Tolvan's door is shut with the elbow down

The takes of the first three cars (mote, vireo, halden) are in the game as they were solved: do not solve them again.

Needs numpy, scipy and torch (CPU). PlayMode CarEntryClearanceTests and CarEntrySkinTests measure the result in Unity.
"""

import sys, os, pickle, subprocess
from solve import *

ID = pickle.load(open(WORK + "idle.pkl", "rb")) if os.path.exists(WORK + "idle.pkl") else {}
#        roof edge x, head joint y crossing, z of the crossing, pelvis over the sill y; z0: the car's seats this far forward of the
#        first three's (the paths' fixed z), band: |x| where a moving foot crosses the sill (0.5 to 1.12); climb: the Tolvan's cab
#        (floor 1.30 m up, the door's top 0.9 m over the head) is climbed into upright on its steps (EDIT): the pelvis over the foot
#        that bears the weight, the head 0.6 m over it and leaning in, instead of the low car's duck under the roof edge (car frame).
#        The hips are led in over the seat (keys 15 cm above it) and down onto it: led in from the side they were 9.8 cm off its
#        anchor where write.py puts seat_contact (7.5 cm from the end), against VehicleClipTests' 10
CFG = dict(
    mote=dict(sill=0.34, x=-0.64, y=1.11, z=-0.02, py=0.70),
    vireo=dict(sill=0.38, x=-0.68, y=1.03, z=-0.02, py=0.58),
    halden=dict(sill=0.46, zmax=0.3, pz=0.1, lift=0.25, x=-0.72, y=1.38, z=0.12, py=0.86),
    linden=dict(sill=0.3, z0=0.27, x=-0.71, y=1.13, z=0.24, py=0.64),
    skarv=dict(sill=0.26, z0=0.04, x=-0.68, y=0.9, z=0.01, py=0.5),
    tolvan=dict(
        sill=1.24,
        z0=2.39,
        band=(0.75, 1.08),
        climb=dict(
            enter=dict(
                P=[(2.4, -1.38, 1.35, 2.55), (2.55, -1.32, 1.55, 2.55), (2.8, -1.25, 1.8, 2.52), (2.9, -1.18, 1.85, 2.5), (3.1, -0.98, 2.0, 2.45), (3.3, -0.68, 2.02, 2.36)],
                H=[(2.4, -1.22, 1.93, 2.62), (2.55, -1.16, 2.13, 2.6), (2.8, -1.08, 2.38, 2.55), (2.9, -1.02, 2.43, 2.52), (3.1, -0.88, 2.53, 2.42), (3.3, -0.8, 2.5, 2.35)],
            ),
            exit=dict(
                P=[(1.75, -0.9, 1.93, 2.42), (1.9, -1.08, 1.85, 2.48), (2.15, -1.27, 1.55, 2.58), (2.4, -1.37, 0.98, 2.5), (2.6, -1.43, 0.92, 2.38)],
                H=[(1.75, -0.8, 2.5, 2.48), (1.9, -0.98, 2.44, 2.58), (2.15, -1.17, 2.13, 2.68), (2.4, -1.28, 1.58, 2.62), (2.6, -1.35, 1.52, 2.48)],
            ),
        ),
    ),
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
    # out of the closing door's way, as the vireo and the mote: the raw takes stand 13 cm (Skarv, its long coupe door) and 6 cm
    # (Linden) in it as it shuts at 3.5 s. Moved out, the Skarv's hand reaches 0.3 m further for its low door: the bake's hold
    # (to 3.7 s) left him bent 28 degrees over to 3.9 s, so the hand lets go at the end of the push (finish.py's, to 3.57 s)
    ("skarv", "exit"): dict(
        move=dict(hips=[(2.5, 3.1, (-0.24, 0, -0.12))], feet=dict(r=[(2.5, 3.3, (-0.24, 0, -0.12))], l=[(2.5, 3.1, (-0.24, 0, -0.12))])),
        drop=dict(r=[(3.45, 4.4)]),
    ),
    ("linden", "exit"): dict(
        move=dict(hips=[(2.5, 3.1, (-0.16, 0, -0.08))], feet=dict(r=[(2.5, 3.3, (-0.16, 0, -0.08))], l=[(2.5, 3.1, (-0.16, 0, -0.08))]))
    ),
    # the Tolvan's steps are two treads ahead of the front wheel (tops 0.62 and 0.93 m, z 2.6 to 3.06, |x| 0.96 to 1.19); the
    # GameSystems `step` anchor (-1.27, 0.66, 2.12) stands 15 cm off the tyre, so the bake's feet go up beside the wheel and
    # through the cab floor's edge (1.30 m). In: the left foot on the lower tread, out round the floor's edge and over it; the
    # right foot on the upper tread while the hips rise to the seat, then in. Out: the right foot on the upper tread, the left on
    # the lower one, then down, right first. One foot always bears the weight; plant: held on its tread as the clip's contacts are.
    # In, the right foot comes over the floor low (the clip lifts it 0.5 m, its knee into the wheel's rim); the left hand lets go of
    # the B-pillar at 2.4 s (the bake's grab goes on through the pillar into the cab) and the right one takes the bar at the
    # A-pillar (-1.08 to -0.85, 2.1 to 2.19, 2.84 to 2.96) for the climb. Out, the left hand holds that bar down the steps, then the
    # floor's edge, going over to it in 0.26 s (in 0.08 s the wrist went 12.2 cm in a frame, over CarEntryClearanceTests' 12). Both
    # ways the feet are led (plant 0.3) where they swing: the clip's leg under the moved hips goes through the wheel's rim (its
    # bottom at y 1.94, z 2.66) and the step well (y 1.19). Times here and in CFG are the raw take's: the enter
    # plays on its own clock (rig.RETIME) and clocked() moves them onto it
    ("tolvan", "enter"): dict(
        step=dict(
            l=(1.6, 4.0, [(1.85, -1.42, 0.35, 2.45), (2.0, -1.13, 0.78, 2.8), (2.56, -1.13, 0.78, 2.8), (2.66, -1.3, 1.2, 2.8), (2.76, -1.2, 1.52, 2.77), (2.86, -0.95, 1.48, 2.77), (3.15, -0.93, 1.45, 2.82), (3.4, -0.72, 1.41, 2.88), (3.6, -0.55, 1.39, 2.86), (3.8, -0.48, 1.38, 2.82)]),
            r=(2.05, 3.95, [(2.2, -1.55, 0.07, 2.07), (2.35, -1.45, 0.4, 2.4), (2.48, -1.25, 0.95, 2.6), (2.55, -1.16, 1.06, 2.64), (2.9, -1.16, 1.06, 2.64), (3.02, -1.28, 1.28, 2.62), (3.12, -1.22, 1.48, 2.64), (3.25, -1.05, 1.47, 2.72), (3.4, -0.92, 1.46, 2.85), (3.55, -0.8, 1.42, 2.9), (3.7, -0.72, 1.39, 2.88), (3.8, -0.7, 1.38, 2.86)]),
        ),
        plant=dict(l=[(2.0, 2.56), (2.56, 3.9, 0.3)], r=[(2.55, 2.9), (2.9, 3.85, 0.3)]),
        drop=dict(l=[(2.38, 3.6)]),
        grab=dict(r=[(2.55, 3.3, (-1.0, 2.1, 2.77), 0.12)]),
    ),
    ("tolvan", "exit"): dict(
        step=dict(
            r=(1.0, 2.45, [(1.2, -0.92, 1.5, 2.9), (1.35, -1.15, 1.48, 2.75), (1.5, -1.28, 1.3, 2.66), (1.67, -1.22, 1.14, 2.64), (1.85, -1.16, 1.06, 2.64), (2.15, -1.16, 1.06, 2.64), (2.25, -1.32, 0.7, 2.55), (2.4, -1.32, 0.09, 2.45)]),
            l=(1.75, 2.65, [(1.82, -0.55, 1.47, 2.94), (1.92, -0.9, 1.56, 2.85), (2.0, -1.3, 1.38, 2.82), (2.07, -1.3, 0.88, 2.82), (2.12, -1.13, 0.78, 2.8), (2.42, -1.13, 0.78, 2.8), (2.5, -1.3, 0.42, 2.66), (2.58, -1.28, 0.07, 2.51)]),
        ),
        plant=dict(r=[(1.1, 1.85, 0.3), (1.85, 2.15), (2.15, 2.4, 0.3)], l=[(1.8, 2.12, 0.3), (2.12, 2.42), (2.42, 2.58, 0.3)]),
        grab=dict(l=[(1.65, 2.34, (-0.98, 2.1, 2.78), 0.12), (2.06, 2.62, (-1.22, 1.38, 2.86), (0.26, 0.08))]),
    ),
}
# the drive idle's feet stand 8 cm over the GameSystems `floor` anchor and 0.16 to 0.21 m ahead of it: in the Tolvan that is on
# its pedals and into the wall behind them (z 3.12; its floor is 1.30 m, the anchor 1.38). Seated they rest this much back and
# down (car frame), all through the idle and in step with each foot's own travel after (enter) or before (exit) these times
FEET = dict(tolvan=((0.0, -0.06, -0.15), 3.3, 2.0))
# once the door is pushed shut he stands up: the chest and the head go back to the take's own (upright) over these times (driver's
# side; the passenger's follows it mirrored) and stay there (CarEntryClearanceTests.HeStandsStraightOnceTheDoorIsPushed)
STAND = {("skarv", "exit"): (3.5, 3.68)}
# the bake's left arm comes to the Linden's wheel on another IK solution than its idle's (upper arm 132 degrees off, the wrist
# 8.3 cm from the idle's grip at the end): driver's side, car -> kind -> (from, to) s over which the arm turns to the idle's first
# pose and its wrist target goes to the idle's grip
WHEEL = {("linden", "enter"): (3.5, 4.0)}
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
    z0 = g.get("z0", 0.0)
    h0 = B0[:, IDX["head"]]
    p0 = B0[:, IDX["pelvis"]]
    w = lambda a, b: np.clip(np.minimum((t - a) / 0.2, (b - t) / 0.2), 0, 1)
    if g.get("climb"):
        k = g["climb"].get(kind)
        H = P = None
        if k and kind == "enter":
            # from the take at 2.2 s (the right foot leaves the ground) to the seat. The hips stay on it to the end: let go, they
            # drifted 9 cm back out (the offsets of the climb dying away) and seat_contact came after the door's closing
            r = retime(s.name)
            i = int(round(r(2.2) * 60))
            H = [(r(2.2), *h0[i])] + [(r(a), *v) for a, *v in k["H"]] + [(r(3.6), *(h0[-1] + S + [0, -0.01, -0.03]))]
            P = [(r(2.2), *p0[i])] + [(r(a), *v) for a, *v in k["P"]] + [(r(3.6), *(p0[-1] + S))]
            wh = w(r(2.2), r(3.8))
            wp = w(r(2.2), s.F / FPS + 1) * (1 + 2 * np.clip((t - r(3.6)) / 0.3, 0, 1))
        elif k:
            # from the seat (1.6 s) to the ground (2.8 s)
            i = int(2.8 * 60)
            H = [(1.6, *(h0[0] + S + [0, -0.01, -0.03]))] + k["H"] + [(2.8, *h0[i])]
            P = [(1.6, *(p0[0] + S))] + k["P"] + [(2.8, *p0[i])]
            wh = wp = w(1.4, 2.9)
    elif kind == "enter":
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
            (2.1, g["x"] - 0.28, g["py"] + 0.14, z0 - 0.06 + g.get("pz", 0)),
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
            (2.4, g["x"] - 0.3, g["py"] + 0.17, z0 - 0.04 + 0.6 * g.get("pz", 0)),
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
        b0, b1 = g.get("band", (0.5, 1.12))
        inw = (ax > b0) & (ax < b1) & (v > 0.15) & (t > 1.5 if kind == "enter" else t < 2.9)
        need = np.where((ax > b0 + 0.02) & (ax < b1 - 0.04) & (v > 0.15), np.maximum(0, g["sill"] + g.get("lift", 0.2) - p[:, 1]), 0)
        need = gf(np.array([need[max(0, i - 5) : i + 6].max() for i in range(len(need))]), 3)
        p[:, 1] += need
        zz = gf(np.where((ax > b0 + 0.3) & (ax < b1 + 0.13), np.maximum(0, p[:, 2] - g.get("zmax", 9.0)), 0), 5)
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
    out = G if H is None else G | {"head": (key(t, H), wh), "pelvis": (key(t, P), wp)}
    if g.get("climb") and H is not None:
        # and the chest on the line between them, a third of the way up: upright
        out["spine_03"] = (0.66 * key(t, P) + 0.34 * key(t, H), np.minimum(wh, wp))
    if g.get("climb") and kind == "enter" and H is not None:
        # the walk's own head and chest up to the door (to 0.8 s): the right hand goes 0.38 m higher for the cab's handle (solve.SHIFT),
        # and with nothing to hold them the solve leant the head 0.35 m sideways in the first tenth of a second to get it there
        e = w(-1.0, 0.8)
        for j in ("head", "spine_03"):
            q, v = out[j]
            out[j] = (np.where((e > v)[:, None], B0[:, IDX[j]], q), np.maximum(v, e))
    if (c, kind) in STAND:
        a, b = STAND[c, kind]
        e = np.clip((t - a) / (b - a), 0, 1)
        e = e * e * (3 - 2 * e)
        for j in ("head", "neck_01", "spine_03"):
            q, v = out.get(j, (B0[:, IDX[j]], 0 * e))
            out[j] = (np.where((e > v)[:, None], B0[:, IDX[j]], q), np.maximum(v, e))
    return out


def seat_end(c, kind, side):
    """constant offsets for the seated end of a take"""
    if side == "d":
        return ID[c]
    k = f"{c}_{kind}_{side}"
    if k in ID:
        return ID[k]
    s = rest(Take(f"veh_{c}_{kind}_{side}"), c, kind)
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


def rest(s, c, kind):
    if c not in FEET:
        return s
    d, a, b = FEET[c]
    t = np.arange(s.F) / FPS
    for sd in "lr":
        u = np.ones(s.F)
        if kind != "idle":
            f = s.P0[:, IDX["foot_" + sd]]
            v = np.maximum(0, np.linalg.norm(np.gradient(f, axis=0), axis=1) * FPS - 0.12)
            u = np.cumsum(v * ((t >= retime(s.name)(a)) if kind == "enter" else (t <= b)))
            u = u / u[-1]
            u = u * u * (3 - 2 * u)
            u = u if kind == "enter" else 1 - u
        for j in ("foot_", "ball_"):
            s.P0[:, IDX[j + sd]] += u[:, None] * np.array(d)
    return s


def ground(s):
    """the clip's feet dip under the street where the warp sinks the hips into a low seat (the Skarv's ball 19 cm, the Linden's
    9): the targets go up onto it, foot and ball together, and so stay planted there"""
    from scipy.ndimage import gaussian_filter1d as gf

    for sd in "lr":
        i, j = IDX["foot_" + sd], IDX["ball_" + sd]
        need = np.maximum(0, np.maximum(0.055 - s.P0[:, i, 1], 0.002 - s.P0[:, j, 1]))
        need = gf(np.array([need[max(0, k - 4) : k + 5].max() for k in range(s.F)]), 2)
        s.P0[:, i, 1] += need
        s.P0[:, j, 1] += need


def clocked(ed, r):
    """an EDIT's times, written against the raw take, on the take's own clock (rig.RETIME); its eases stay seconds"""
    o = dict(ed)
    if "step" in ed:
        o["step"] = {k: (r(a), r(b), [(r(q[0]), *q[1:]) for q in L]) for k, (a, b, L) in ed["step"].items()}
    for n in ("drop", "plant"):
        if n in ed:
            o[n] = {k: [(r(a), r(b), *w) for a, b, *w in v] for k, v in ed[n].items()}
    if "grab" in ed:
        o["grab"] = {k: [(r(a), r(b), q, e) for a, b, q, e in v] for k, v in ed["grab"].items()}
    if "move" in ed:
        m = lambda L: [(r(a), r(b), d) for a, b, d in L]
        o["move"] = dict(hips=m(ed["move"]["hips"]), feet={k: m(v) for k, v in ed["move"]["feet"].items()})
    return o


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
    if "plant" in ed:
        o["plant"] = {sw[k]: v for k, v in ed["plant"].items()}
    if "grab" in ed:
        o["grab"] = {sw[k]: [(a, b, (-q[0], q[1], q[2]), e) for a, b, q, e in v] for k, v in ed["grab"].items()}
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
    # a climb's from the first frame: the hand goes up for the Tolvan's high handle at once, and unled the head leans 0.27 m away
    a, b = ((-0.3 if CFG[c].get("climb") else 0.2), 4.1) if kind == "enter" else (1.15, dur)
    w = np.clip(np.minimum((t - a) / 0.3, (b - t) / 0.3 + (kind == "exit")), 0, 1)
    G = {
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
    if CFG[c].get("climb") and kind == "enter":
        # and the hips on its own seat to the end, as the driver's are on theirs (_guides)
        u = np.clip((t - retime(s.name)(3.6)) / 0.3, 0, 1)
        G["pelvis"] = (G["pelvis"][0] * (1 - u[:, None]) + (s.P0[-1, IDX["pelvis"]] + S) * u[:, None], np.maximum(w, 3 * u))
    return G


def settle(s, c, a, b, joints=None):
    """the take's own joint turns go over to the idle's first pose from a to b s (joints: the idle's keyed ones); returns the
    ease. The driver's enter ends there: the bake ends it with the right foot 17 degrees off the idle's (on the Tolvan's pedal,
    with the end pinned to the idle's offsets, the toes went 2.8 cm into it)"""
    rot, _ = anim(f"veh_{c}_idle")
    t = np.arange(s.F) / FPS
    u = np.clip((t - a) / (b - a), 0, 1)[:, None]
    u = u * u * (3 - 2 * u)
    for i in [IDX[j] for j in joints] if joints else rot:
        p, q = s.lq[:, i], rot[i][0] * np.where(s.lq[:, i] @ rot[i][0] < 0, -1, 1)[:, None]
        om = np.arccos(np.clip((p * q).sum(-1, keepdims=True), -1, 1))
        v = np.where(om < 1e-3, p + (q - p) * u, (np.sin((1 - u) * om) * p + np.sin(u * om) * q) / np.maximum(np.sin(om), 1e-6))
        s.lq[:, i] = v / np.linalg.norm(v, axis=-1, keepdims=True)
    K, s.K, s.BsT = s.K, 1, torch.zeros(s.F, 1)
    P, Q, _ = s.fk(torch.zeros(1, 3 + 3 * len(FREE)), np.arange(s.F))
    s.P0, s.Q0, s.K = P.numpy().astype(float), Q.numpy().astype(float), K
    return u


def wheel(s, c, a, b):
    """WHEEL: the left arm turns from the take's own pose to the idle's first one, its wrist target to the idle's grip"""
    u = settle(s, c, a, b, ("upperarm_l", "lowerarm_l", "hand_l"))
    h = np.array(s.c["handL"], float).reshape(-1, 3)
    s.c = dict(s.c, handL=(h * (1 - u) + np.array(CL[f"veh_{c}_idle"]["handL"][:3]) * u).ravel().tolist())


def go(c, kind, side="d", iters=(250, 700), **k):
    s = Take(f"veh_{c}_{kind}_{side}")
    sg = -1 if side == "d" else 1
    if (c, kind) in WHEEL and sg < 0:
        wheel(s, c, *WHEEL[c, kind])
    if kind == "enter" and sg < 0 and CID[c] not in LEGACY:
        settle(s, c, s.F / FPS - 0.65, s.F / FPS - 0.15)
    ed = clocked(EDIT.get((c, kind), {}), retime(s.name))
    ed = ed if sg < 0 else flip(ed)
    s.drop = ed.get("drop", {})
    s.plant = ed.get("plant", {})
    s.grab = ed.get("grab", {})
    s.move(**ed.get("move", {}))
    steps(s, ed)
    rest(s, c, kind)
    if CID[c] not in LEGACY:
        ground(s)
    e0 = seat_end(c, kind, side)
    e = (None, e0) if kind == "enter" else (e0, None)
    G = guides(s, c, kind, e0[:3], sg) if sg < 0 else mirrored(s, c, kind, e0[:3])
    # a climb keeps its keys to the end: let go of them, the solve finds the low cars' duck again (the torso flat into the cab)
    kg = dict(hold_g=0.6) if CFG[c].get("climb") else {}
    gp = G if kg else None
    solve(s, G, iters, ends=e, hold_g=kg.get("hold_g", 0.0 if sg < 0 else 0.15), **k)
    summary(s)
    s.idx = np.arange(s.F)
    solve(s, gp, (1, 500), x0=s.x, ends=e, polish=True, lr=0.004, **kg)
    s.w = summary(s)
    H0 = s.hands()
    for again in range(4):
        # a hand pressed between its target and the sheet metal: hold it where it came to rest (until one is 1.5 cm off), and let the body follow
        if s.w.max() < 0.002:
            break
        s.held = {h: s.P[:, IDX["hand_" + h]].copy() for h in "lr"}
        solve(s, gp, (1, 400), x0=s.x, ends=e, polish=True, lr=0.003, **kg)
        s.w = summary(s)
        far = max(float((np.linalg.norm(s.P[:, IDX["hand_" + h]] - H0[h][0], axis=1) * (H0[h][1] > 0.99)).max()) for h in "lr")
        print("   hands from the handle, frame, wheel: max", round(far * 100, 1), "cm")
        if far > 0.015:
            break
    if s.w.max() > 0.005:
        # what is left is a moment, a hand leaving the handle: longer, with more air
        s.held = {h: s.P[:, IDX["hand_" + h]].copy() for h in "lr"}
        solve(s, gp, (1, 900), x0=s.x, ends=e, polish=True, lr=0.004, margin=0.009, **kg)
        s.w = summary(s)
    if CID[c] not in LEGACY:
        # the seated end exactly on the idle's offsets: the idle starts from it (the end term left the Tolvan's hips 6 mm off)
        P = s.P
        pin(s, e)
        print("   the seated end pinned: it moved mm", round(float(np.linalg.norm(P - s.P, axis=-1)[[0, -1]].max()) * 1000, 2))
    pickle.dump(dict(x=s.x, root=s.root, H=s.hands(), door=s.door, P=s.P, Q=s.Q), open(WORK + f"{s.name}.pkl", "wb"))
    return s


def idles(cars):
    """the seated takes first: every enter ends and every exit starts on their offsets. The named cars only are solved again and
    merged into idle.pkl (the others' offsets, and so their takes, stay as they were)"""
    out = dict(ID)
    for c in cars:
        s = idle(c, s=rest(Take(f"veh_{c}_idle"), c, "idle"))
        worst(s.name, report(s.name, s.P, s.Q, np.zeros(s.F), s.surf), 0, 8)
        out[c] = s.x[0]
    pickle.dump(out, open(WORK + "idle.pkl", "wb"))


def every(cars, jobs=3):
    """the named cars' ten takes each: their idles, the driver side, then the passenger side after it, then the climbs over the
    console (about 40 minutes a car)"""
    me = [sys.executable, __file__]
    subprocess.run(me + ["idle", *cars], check=True)
    for side in "dp":
        todo = [(c, k, side) for k in ("enter", "exit") for c in cars]
        run = []
        while todo or run:
            while todo and len(run) < jobs:
                t = todo.pop(0)
                run.append(subprocess.Popen(me + list(t), stdout=open(WORK + "_".join(t) + ".log", "w")))
            p = run.pop(0)
            if p.wait():
                raise SystemExit(f"failed: {p.args}")
    for c in cars:
        for k in ("enter", "exit"):
            subprocess.run([sys.executable, os.path.join(os.path.dirname(os.path.abspath(__file__)), "across.py"), c, k], check=True)


if __name__ == "__main__":
    a = sys.argv[1:]
    if a[:1] in (["idle"], ["all"]) and (len(a) < 2 or not set(a[1:]) <= set(CFG)):
        raise SystemExit(f"takes.py {a[0]} <car>...: name the cars ({', '.join(CFG)}); the others keep their takes")
    if not a or a[0] not in ("idle", "all") and (len(a) not in (2, 3) or a[0] not in CFG):
        raise SystemExit(__doc__)
    if a[0] == "idle":
        idles(a[1:])
    elif a[0] == "all":
        every(a[1:])
    else:
        go(*a)
