"""A small glTF binary reader: accessors, node matrices."""

import json, struct, numpy as np


def load(p):
    b = open(p, "rb").read()
    n = struct.unpack("<I", b[12:16])[0]
    j = json.loads(b[20 : 20 + n])
    at = 20 + n
    m = struct.unpack("<I", b[at : at + 4])[0]
    return j, b[at + 8 : at + 8 + m]


CT = {5120: np.int8, 5121: np.uint8, 5122: np.int16, 5123: np.uint16, 5125: np.uint32, 5126: np.float32}
N = {"SCALAR": 1, "VEC2": 2, "VEC3": 3, "VEC4": 4, "MAT4": 16}


def acc(j, b, i):
    a = j["accessors"][i]
    v = j["bufferViews"][a["bufferView"]]
    t = np.dtype(CT[a["componentType"]])
    n = N[a["type"]]
    o = v.get("byteOffset", 0) + a.get("byteOffset", 0)
    s = v.get("byteStride") or t.itemsize * n
    r = (
        np.lib.stride_tricks.as_strided(np.frombuffer(b, np.uint8)[o:].copy(), (a["count"], t.itemsize * n), (s, 1))
        .copy()
        .view(t)
        .reshape(a["count"], n)
    )
    if a.get("normalized"):
        r = np.maximum(r / np.iinfo(t).max, -1).astype(np.float32)
    return r


def qmat(q):
    x, y, z, w = q
    return np.array(
        [
            [1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
            [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
            [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)],
        ]
    )


def local(n):
    m = np.eye(4)
    if "matrix" in n:
        return np.array(n["matrix"], float).reshape(4, 4).T
    m[:3, :3] = qmat(n.get("rotation", [0, 0, 0, 1])) * np.array(n.get("scale", [1, 1, 1]))
    m[:3, 3] = n.get("translation", [0, 0, 0])
    return m


def worlds(j):
    W = [None] * len(j["nodes"])
    par = [None] * len(W)

    def go(i, M, p):
        W[i] = M @ local(j["nodes"][i])
        par[i] = p
        for c in j["nodes"][i].get("children", []):
            go(c, W[i], i)

    for r in j["scenes"][j.get("scene", 0)]["nodes"]:
        go(r, np.eye(4), None)
    return W, par
