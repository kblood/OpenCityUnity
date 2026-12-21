"""Lowers the arm that shuts the door on the way out, in the shipped files, without solving the take again:

    python tools/character/vehicle-clearance/push_height.py          # writes Resources/player-vehicles.json and -pose.bytes
    python tools/character/vehicle-clearance/push_height.py --check  # only prints the heights

Only the pushing arm changes. The Tolvan's cab door ends at 1.22 m, far above the ground, and the solve reached it with the elbow
cocked over the shoulder (1.62 m), the wrist level with it (1.44 m) and the fingers hanging down. Now the elbow is under the shoulder and
the hand lies flat on the door's lower edge, at the chest. Needs the player's model and the bake's files in .cache/character
(bake-vehicle-clips.mjs). Running it again changes nothing.
"""

import sys, json, struct, numpy as np
from rig import *
from write import readpose, encode, conj, RQ, jsjs, num

R = OCU + "Assets/OpenCity/Characters/Player/Resources/"
PUSH = dict(tolvan=(1.32, 20))  # the fingertip's height (m) while the hand is on the door, how far up the fingers point (deg)


def world(T, names, hips, root):
    """bone world positions and turns from a shipped take (write.encode, backwards)"""
    F = len(T)
    q = T.astype(float) / 32767 * [1, -1, -1, 1]
    q /= np.linalg.norm(q, axis=-1, keepdims=True)
    key = {IDX[n]: k for k, n in enumerate(names)}
    D = np.zeros((F, 54, 4))
    D[..., 3] = 1
    for i in ORDER:
        d = D[:, PAR[i]] if PAR[i] is not None else D[:, i] * 1
        D[:, i] = qmul(d, q[:, key[i]]) if i in key else d
    h = root[:, 3] / 2
    y = np.broadcast_to(np.stack([0 * h, np.sin(h), 0 * h, np.cos(h)], -1)[:, None], D.shape)
    Q = qmul(qmul(y, D), np.broadcast_to(RQ, D.shape))
    P = np.zeros((F, 54, 3))
    pel = IDX["pelvis"]
    for i in ORDER:
        if i == pel:
            P[:, i] = hips
        elif PAR[i] is not None:
            P[:, i] = P[:, PAR[i]] + qrot(Q[:, PAR[i]], np.broadcast_to(REST_T[i], (F, 3)))
    return P, Q


def about(axis, angle):
    axis = axis / np.linalg.norm(axis, axis=-1, keepdims=True)
    return np.concatenate([axis * np.sin(angle / 2)[:, None], np.cos(angle / 2)[:, None]], -1)


def unit(v):
    return v / np.linalg.norm(v, axis=-1, keepdims=True)


def frame(d, n):
    """rotations (matrices) with x along d and z along n's part across it"""
    x = unit(d)
    z = unit(n - (n * x).sum(1, keepdims=True) * x)
    return np.stack([x, np.cross(z, x), z], -1)


def quat(M):
    from scipy.spatial.transform import Rotation

    return Rotation.from_matrix(M).as_quat()


def signed(a, b, axis):
    """the angle from a to b round axis"""
    axis = unit(axis)
    a, b = (unit(v - (v * axis).sum(1, keepdims=True) * axis) for v in (a, b))
    return np.arctan2((np.cross(a, b) * axis).sum(1), (a * b).sum(1))


def reach(P, Q, side, drop, rise, w):
    """the arm (weight w): the fingertip `drop` lower, the fingers pointing `rise` rad up along the door instead of down it, the
    elbow under the shoulder; the shoulder stays, the elbow still bends round its own hinge"""
    u, l, h, tip = (IDX[f"{b}_{side}"] for b in ("upperarm", "lowerarm", "hand", "middle_03"))
    S, E, W, F = P[:, u], P[:, l], P[:, h], P[:, tip]
    a, b = np.linalg.norm(E - S, axis=1), np.linalg.norm(W - E, axis=1)
    # the hand turns flat on the door: round the way it pushes, level, through the fingertip
    flat = (F - W) * [1, 0, 1]
    out = np.cross(flat, [0, 1, 0])  # level, across the fingers: with them it spans the plane they swing in
    el = np.arctan2((F - W)[:, 1], np.linalg.norm(flat, axis=1))
    q = about(out, w * (rise - el))
    goal = F + w[:, None] * [0, drop, 0] - qrot(q, F - W)
    v = goal - S
    d = np.linalg.norm(v, axis=1)
    v /= d[:, None]
    most = np.maximum(np.linalg.norm(W - S, axis=1), 0.985 * (a + b))  # on its way there the arm is nearly straight
    d = np.minimum(d, most)
    goal = S + v * d[:, None]
    n = np.cross(E - S, W - E)  # the hinge
    low = np.cross(unit(W - S), n)  # the elbow's side of the line shoulder to wrist
    low *= np.sign((low * (E - S)).sum(1, keepdims=True))
    off = signed(low, np.broadcast_to([0, -1.0, 0], low.shape), W - S)
    off = np.unwrap(off) * w
    side_ = qrot(about(W - S, off), low)
    side_ = unit(side_ - (side_ * v).sum(1, keepdims=True) * v)
    x = (a * a - b * b + d * d) / (2 * d)
    e = S + v * x[:, None] + side_ * np.sqrt(np.maximum(a * a - x * x, 0))[:, None]
    m = np.cross(e - S, goal - e)
    keep, Q = Q, Q.copy()
    for i, (o, k, r) in {u: (E - S, e - S, 0), l: (W - E, goal - e, 0)}.items():
        g = quat(frame(k, m) @ frame(o, n).transpose(0, 2, 1))
        for j in range(54):
            if (j == i or under(j, i)) and not (i == u and (j == l or under(j, l))) and not (j == h or under(j, h)):
                Q[:, j] = qmul(g, keep[:, j])
    # the hand: flat on the door while it pushes, and on the way there and back it turns with the forearm the short way (the world's
    # short way would wring the wrist right round)
    rel, full = qmul(conj(keep[:, l]), keep[:, h]), qmul(conj(Q[:, l]), qmul(q, keep[:, h]))
    at = np.flatnonzero(w >= 1)
    full = full[np.clip(np.arange(len(w)), at[0], at[-1])]
    hand = qmul(Q[:, l], slerp(rel, full, w))
    g = qmul(hand, conj(keep[:, h]))
    for j in range(54):
        if j == h or under(j, h):
            Q[:, j] = qmul(g, keep[:, j])
    return e, goal, Q


def slerp(a, b, w):
    b = b * np.where((a * b).sum(1, keepdims=True) < 0, -1, 1)
    d = qmul(conj(a), b)
    ang = 2 * np.arctan2(np.linalg.norm(d[:, :3], axis=1), d[:, 3])
    ax = d[:, :3] / np.maximum(np.linalg.norm(d[:, :3], axis=1, keepdims=True), 1e-9)
    return qmul(a, about(np.where(np.abs(ax).sum(1, keepdims=True) > 0, ax, [1.0, 0, 0]), ang * w))


def under(j, i):
    while j is not None:
        j = PAR[j]
        if j == i:
            return True
    return False


def smooth(x):
    x = np.clip(x, 0, 1)
    return x * x * x * (x * (6 * x - 15) + 10)


def main(write=True):
    raw = json.load(open(R + "player-vehicles.json", encoding="utf-8"))
    pose = open(R + "player-vehicles-pose.bytes", "rb").read()
    fps, names, T = readpose(pose)
    order = [c["name"] for c in raw["clips"]]
    new = {}
    for c in raw["clips"]:
        car = c["name"].split("_")[1]
        push = [h for h in c.get("holds") or [] if h["what"] == "door-push"]
        if not push:
            continue
        s = push[0]["hand"].lower()
        track = "hand" + s.upper()
        root = np.array(c["root"], float).reshape(-1, 4)
        P, Q = world(T[c["name"]], names, np.array(c["hips"], float).reshape(-1, 3), root)
        h = IDX["hand_" + s]
        miss = np.linalg.norm(P[:, h] - np.array(c[track], float).reshape(-1, 3), axis=1).max()
        t = np.arange(len(P)) / fps
        on = (t >= push[0]["from"]) & (t <= push[0]["to"])
        tip = P[:, IDX["middle_03_" + s]]
        say = f"{c['name']}: shoulder {P[on, IDX['upperarm_' + s], 1].mean():.2f}, wrist {P[on, h, 1].mean():.3f}, finger {tip[on, 1].mean():.3f} m (decoded within {miss * 1000:.1f} mm)"
        if car in PUSH:
            y, rise = PUSH[car]
            if abs(tip[on, 1].mean() - y) < 0.002:
                print(say + " (done)")
                continue
            # comes with the reach and goes with the hand leaving the door
            w = smooth((t - push[0]["from"] + 0.32) / 0.3) * smooth((push[0]["to"] + 0.36 - t) / 0.34)
            f = np.flatnonzero(w > 0)
            before = P[:, h].copy()
            e, goal, q = reach(P[f], Q[f], s, y - tip[on, 1].mean(), np.radians(rise), w[f])
            Q[f] = q
            P[f, IDX["lowerarm_" + s]] = e
            P[f, h] = goal
            v = np.linalg.norm(np.diff(P[:, h], axis=0), axis=1) * fps
            u = np.linalg.norm(np.diff(before, axis=0), axis=1) * fps
            say += f" -> {P[on, h, 1].mean():.3f}; fastest hand {u[f[0]:f[-1]].max():.2f} -> {v[f[0]:f[-1]].max():.2f} m/s, frames {f[0]}-{f[-1]}"
            e = encode(Q, root, names).copy()
            old = T[c["name"]].copy()
            # only the arm, only those frames; signs as the file had them
            for k, n in enumerate(names):
                if IDX[n] in (IDX["upperarm_" + s], IDX["lowerarm_" + s], h):
                    x = e[f, k].astype(int)
                    sign = np.where((x * old[f, k].astype(int)).sum(-1) < 0, -1, 1)
                    old[f, k] = (x * sign[:, None]).astype("<i2")
            new[c["name"]] = old
            tr = np.array(c[track], float).reshape(-1, 3)
            tr[f] = goal
            c[track] = num(tr)
        print(say)
    if not write:
        return
    out = [pose[: 4 + 8], b"".join(bytes([len(n)]) + n.encode() for n in names)]
    for n in order:
        e = new.get(n, T[n])
        out += [bytes([len(n)]) + n.encode(), struct.pack("<I", len(e)), e.astype("<i2").tobytes()]
    out = b"".join(out)
    assert len(out) == len(pose)
    open(R + "player-vehicles-pose.bytes", "wb").write(out)
    open(R + "player-vehicles.json", "w", encoding="utf-8", newline="\n").write(jsjs(raw) + "\n")


if __name__ == "__main__":
    main("--check" not in sys.argv)
