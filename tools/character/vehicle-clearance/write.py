"""Writes the solved takes as the game's files: Resources/player-vehicles-pose.bytes, player-vehicles.json and
player-body-capsules.json (the same capsules the overlap probe uses).
"""

import sys, pickle, struct, json
from rig import *

R = OCU + "Assets/OpenCity/Characters/Player/Resources/"
RAW = CACHE


def readpose(b):
    at = 4
    ver, fps, n, k = struct.unpack_from("<4H", b, at)
    at += 8
    J = []
    T = {}

    def text():
        nonlocal at
        m = b[at]
        s = b[at + 1 : at + 1 + m].decode()
        at += 1 + m
        return s

    J = [text() for _ in range(n)]
    for _ in range(k):
        s = text()
        (f,) = struct.unpack_from("<I", b, at)
        at += 4
        T[s] = np.frombuffer(b, "<i2", f * n * 4, at).reshape(f, n, 4)
        at += f * n * 8
    return fps, J, T


RQ = np.zeros((54, 4))
for i in ORDER:
    RQ[i] = REST_Q[i] if PAR[i] is None else qmul(RQ[PAR[i]], REST_Q[i])
conj = lambda q: q * np.array([-1, -1, -1, 1.0])


def encode(Q, root, joints):
    """bone turns from rest against the keyed bone above (bake-vehicle-clips.mjs poseFile), Unity axes"""
    h = root[:, 3] / 2
    y = np.stack([0 * h, np.sin(h), 0 * h, np.cos(h)], -1)[:, None]
    D = qmul(qmul(np.broadcast_to(conj(y), Q.shape), Q), np.broadcast_to(conj(RQ), Q.shape))
    out = np.zeros((len(Q), len(joints), 4))
    keyed = {IDX[n] for n in joints}
    for k, n in enumerate(joints):
        i = IDX[n]
        a = PAR[i]
        while a is not None and a not in keyed:
            a = PAR[a]
        out[:, k] = D[:, i] if a is None else qmul(conj(D[:, a]), D[:, i])
    out /= np.linalg.norm(out, axis=-1, keepdims=True)
    s = np.where((out[1:] * out[:-1]).sum(-1) < 0, -1, 1)
    out[1:] *= np.cumprod(s, 0)[..., None]
    return np.round(np.clip(out * [1, -1, -1, 1], -1, 1) * 32767).astype("<i2")


NOTE = (
    " Then tools/character/vehicle-clearance moved the body and the root out of the car (the browser bake cuts 8 to 14 cm into it): root, hips, handL/handR are the cleared "
    "body, door is the fraction the game really reaches (at most 1/openSeconds per second), handLW/handRW fade where a hand lets go early."
)


def jsjs(v, indent=""):
    nx = indent + "  "
    if isinstance(v, list):
        if all(isinstance(x, (int, float, str, bool)) for x in v):
            return json.dumps(v, separators=(",", ":"), ensure_ascii=False)
        return "[\n" + ",\n".join(nx + jsjs(x, nx) for x in v) + "\n" + indent + "]"
    if isinstance(v, dict):
        if not v:
            return "{}"
        return "{\n" + ",\n".join(nx + json.dumps(k) + ": " + jsjs(x, nx) for k, x in v.items()) + "\n" + indent + "}"
    return json.dumps(v, ensure_ascii=False)


def num(a, d=4):
    return [int(x) if x == int(x) else x for x in (round(float(v), d) + 0.0 for v in np.asarray(a).ravel())]


def across(c, P, Q, root, fps):
    """the passenger side's takes go on to (enter) or come from (exit) the driver's seat: across.py's climb over the console"""
    o = pickle.load(open(WORK + f"{c['name'][:-2]}_over.pkl", "rb"))
    enter = c["kind"] == "enter"
    n = len(o["P"]) - 1
    F = len(P)
    cut = slice(1, None) if enter else slice(0, -1)
    join = lambda a, b: np.concatenate([a, b[cut]] if enter else [b[cut], a])
    pad = lambda a, v: num(np.r_[a, v] if enter else np.r_[v, a])
    ramp = np.clip((np.arange(n) - (n - 13)) / 12, 0, 1) if enter else np.clip((12 - np.arange(n)) / 12, 0, 1)
    c["door"] = pad(c["door"], np.zeros(n))
    for h in ("handL", "handR"):
        c[h + "W"] = pad(c[h + "W"], ramp)
        c[h + "Door"] = pad(c[h + "Door"], np.zeros(n))
    old, c["frames"], c["duration"] = c["duration"], F + n, round(c["duration"] + n / fps, 4)
    late = 0 if enter else n / fps
    for k in ("contactsLeft", "contactsRight"):
        c[k] = [round((v * old + late) / c["duration"], 4) for v in c[k]]
    for e in c["events"]:
        e["t"] = round(e["t"] + late, 4) if e["name"] != "done" else c["duration"]
    if enter:
        c["endSeat"] = "driver"
    else:
        c["startSeat"] = "driver"
    return join(P, o["P"]), join(Q, o["Q"]), join(np.array(root), o["root"])


def main():
    raw = json.load(open(RAW + "player-vehicles.raw.json", encoding="utf-8"))
    fps, J, T = readpose(open(RAW + "player-vehicles-pose.raw.bytes", "rb").read())
    ID = pickle.load(open(WORK + "idle.pkl", "rb"))
    import solve

    out = [b"OCVP", struct.pack("<4H", 1, fps, len(J), len(raw["clips"]))] + [bytes([len(n)]) + n.encode() for n in J]
    for c in raw["clips"]:
        if c["kind"] == "idle":
            s = solve.Take(c["name"])
            s.Bs = np.ones((s.F, 1))
            s.K = 1
            s.BsT = solve.T(s.Bs)
            P, Q, _ = s.fk(solve.T(ID[c["name"].split("_")[1]])[None], np.arange(s.F))
            P, Q = P.numpy().astype(float), Q.numpy().astype(float)
            root = s.root
        else:
            d = pickle.load(open(WORK + f"{c['name']}.pkl", "rb"))
            P, Q, root = d["P"], d["Q"], d["root"]
            c["door"] = num(d["door"])
            for k, h in (("l", "handL"), ("r", "handR")):
                c[h + "W"] = num(d["H"][k][1])
            if c["kind"] == "enter":
                h = P[:, IDX["pelvis"]]
                far = np.flatnonzero(np.linalg.norm(h - h[-1], axis=1) > 0.075)[-1] + 1
                for v in c["events"]:
                    if v["name"] == "seat_contact":
                        v["t"] = round(float(far) / fps, 2)
        if c["kind"] != "idle" and c["name"].endswith("_p"):
            P, Q, root = across(c, P, Q, root, fps)
        c["root"] = num(root)
        c["startRoot"] = num(root[0])
        c["hips"] = num(P[:, IDX["pelvis"]])
        c["handL"] = num(P[:, IDX["hand_l"]])
        c["handR"] = num(P[:, IDX["hand_r"]])
        e = encode(Q, root, J)
        out += [bytes([len(c["name"])]) + c["name"].encode(), struct.pack("<I", len(e)), e.tobytes()]
    raw["note"] += NOTE
    raw["sources"]["clearance"] = "tools/character/vehicle-clearance"
    open(R + "player-vehicles-pose.bytes", "wb").write(b"".join(out))
    open(R + "player-vehicles.json", "w", encoding="utf-8", newline="\n").write(jsjs(raw) + "\n")


def body():
    from cars import CAPS, LAB

    pts = skin_points()
    caps = []
    cover = {}
    for b, a, e, r in CAPS:
        o = RW[IDX[b]][:3, 3]
        caps.append(
            dict(
                bone=b,
                label=LAB.get(b) or ("LeftFingers" if b.endswith("_l") else "RightFingers"),
                a=num(a - o),
                b=num(e - o),
                r=round(float(r), 4),
            )
        )
    for b, p in pts.items():
        M = RW[IDX[BONES[b]]]
        w = (M[:3, :3] @ p.T).T + M[:3, 3]
        d = np.full(len(w), 9.0)
        for _, a, e, r in CAPS:
            v = e - a
            t = np.clip(((w - a) @ v) / max(1e-9, v @ v), 0, 1)
            d = np.minimum(d, np.linalg.norm(w - a - np.outer(t, v), axis=1) - r)
        cover[b] = dict(
            mean=round(float(np.maximum(d, 0).mean() * 1000), 1),
            p95=round(float(max(0, np.percentile(d, 95)) * 1000), 1),
            max=round(float(max(0, d.max()) * 1000), 1),
        )
    doc = dict(
        schema="opencity-unity.player-body-capsules.v1",
        note="Written by tools/character/vehicle-clearance. The player body as capsules fitted to its skin: a, b (m) from the bone's joint in the rest pose's axes (JS: +X left, +Y up, +Z forward), radius r. coverageMm: how far the skin sticks out of the capsules, per body part (0: covered).",
        coverageMm=cover,
        capsules=caps,
    )
    open(R + "player-body-capsules.json", "w", encoding="utf-8", newline="\n").write(jsjs(doc) + "\n")


if __name__ == "__main__":
    main()
    body()
