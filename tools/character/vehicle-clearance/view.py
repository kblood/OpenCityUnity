"""Small pictures of a solved take without a GPU: the real skin and the real car, flat shaded (to judge a hand or a lean by eye).

  python tools/character/vehicle-clearance/view.py out.png vireo enter d 1.84 side
"""

import sys
import numba as nb
from skin import *
from PIL import Image

PAINT = dict(
    Paint=(30, 120, 105), Glass=(150, 170, 190), Glass_Tinted=(150, 170, 190), Cavity_Black=(15, 15, 15), Metal_Bright=(225, 225, 230), Metal_Bare=(225, 225, 230)
)


def _tris():
    T, C = [], []
    at = 0
    for m in J["meshes"]:
        if m["name"].startswith(("Teeth", "Tongue", "Eye", "Hair")):
            continue
        for pr in m["primitives"]:
            t = glb.acc(J, B, pr["indices"]).reshape(-1, 3).astype(int) + at
            at += len(glb.acc(J, B, pr["attributes"]["POSITION"]))
            T.append(t)
            c = dict(Cloth_jacket=(205, 120, 30), Cloth_jeans=(40, 50, 80), Cloth_boots=(30, 28, 28)).get(m["name"], (215, 160, 130))
            C.append(np.tile(c, (len(t), 1)))
    return np.concatenate(T), np.concatenate(C)


ST, SCOL = _tris()


@nb.njit(cache=True)
def _draw(p, z, col, img, zb, alpha):
    H, W = zb.shape
    for t in range(len(p)):
        x0, y0 = p[t, 0]
        x1, y1 = p[t, 1]
        x2, y2 = p[t, 2]
        if z[t].min() < 0.05:
            continue
        a = max(0, int(min(x0, x1, x2)))
        b = min(W - 1, int(max(x0, x1, x2)) + 1)
        c = max(0, int(min(y0, y1, y2)))
        d = min(H - 1, int(max(y0, y1, y2)) + 1)
        D = (x1 - x0) * (y2 - y0) - (x2 - x0) * (y1 - y0)
        if abs(D) < 1e-9:
            continue
        for y in range(c, d + 1):
            for x in range(a, b + 1):
                u = ((x - x0) * (y2 - y0) - (x2 - x0) * (y - y0)) / D
                v = ((x1 - x0) * (y - y0) - (x - x0) * (y1 - y0)) / D
                if u < 0 or v < 0 or u + v > 1:
                    continue
                q = z[t, 0] * (1 - u - v) + z[t, 1] * u + z[t, 2] * v
                if q < zb[y, x]:
                    if alpha >= 1:
                        zb[y, x] = q
                    for k in range(3):
                        img[y, x, k] = img[y, x, k] * (1 - alpha) + col[t, k] * alpha


def picture(P, Q, f, cid, node, eye, at, size=(640, 480), fov=40.0):
    """one pose (54 x 3, 54 x 4) with the door at f"""
    img = np.full((size[1], size[0], 3), 235.0)
    zb = np.full((size[1], size[0]), 1e9)
    eye, at = np.array(eye, float), np.array(at, float)
    fw = at - eye
    fw /= np.linalg.norm(fw)
    rt = np.cross(fw, [0, 1, 0])
    rt /= np.linalg.norm(rt)
    up = np.cross(rt, fw)
    k = size[1] / 2 / np.tan(np.radians(fov) / 2)

    def put(tri, col, alpha=1.0):
        q = tri - eye
        z = q @ fw
        p = np.stack([size[0] / 2 + (q @ rt) / np.maximum(z, 1e-3) * k, size[1] / 2 - (q @ up) / np.maximum(z, 1e-3) * k], -1)
        n = np.cross(tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0])
        n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-12)
        s = 0.45 + 0.55 * np.abs(n @ (np.array([0.3, 0.8, 0.5]) / 0.99)) * 0.6 + 0.25 * np.abs(n @ fw)
        _draw(p, z, np.asarray(col) * s[:, None], img, zb, alpha)

    glass = []
    for q in car(cid)[0]:
        if q["mat"].startswith("__"):
            continue
        t = doorframe(cid, node, f, q["tri"]) if node and q["door"] == node else q["tri"]
        c = np.tile(PAINT.get(q["mat"], (90, 90, 95)), (len(t), 1))
        if q["mat"].startswith("Glass"):
            glass.append((t, c))
        else:
            put(t, c)
    v = verts(P[None], Q[None])[0]
    put(v[ST], SCOL)
    for t, c in glass:
        put(t, c, 0.3)
    return Image.fromarray(np.clip(img, 0, 255).astype(np.uint8))


def eyes(cid, node, what, f=0.0):
    """named views: side (the browser's), hand (close to the outer handle), inside; round the driver's seat for the newer cars
    (the Tolvan's cab is 2.4 m forward and 1.3 m up), as for the first three; climb and step: ground to roof, for the high cab"""
    s = -1.0 if not node or node.endswith("L") else 1.0
    e = car(cid)[1]
    a = next(x for x in e["seats"] if x["id"] == "driver")["anchors"]["seat"]
    o = np.zeros(3) if cid in LEGACY else np.array([0, a[1] - 0.61, a[2] + 0.08])
    sh = lambda *p: tuple(np.array(p) + o)
    if what == "side":
        return sh(s * 4.2, 1.35, -0.3), sh(s * 0.6, 1.0, -0.1), 35
    y = (a[1] + 0.9) / 2
    if what in ("climb", "climbf", "climbb"):
        # from the side, from ahead, from behind
        return (s * 5.2, y + 0.3, a[2] + dict(climb=-0.3, climbf=2.6, climbb=-2.8)[what]), (s * 0.9, y, a[2]), 42
    if what in ("step", "stepf"):
        # close on the step and the door opening, from behind or from ahead
        return (s * 2.9, y + 0.5, a[2] + (-2.3 if what == "step" else 2.6)), (s * 1.0, y, a[2]), 50
    h = np.array(next(x for x in e["seats"] if x["side"] == s)["anchors"]["handle"])
    if what == "hand":
        return (h[0] + s * 0.9, h[1] + 0.35, h[2] + 0.45), tuple(h), 26
    if what == "hand2":
        return (h[0] + s * 0.35, h[1] + 0.55, h[2] + 0.75), tuple(h), 26
    if what == "below":
        return (h[0] + s * 0.7, h[1] - 0.45, h[2] + 0.5), tuple(h), 26
    if what == "behind":
        return sh(s * 2.6, 1.7, -2.4), sh(s * 0.9, 1.0, 0.0), 35
    if what == "inside":
        return sh(-s * 0.3, 1.5, 0.75), sh(s * 0.75, 0.8, 0.2), 45
    raise KeyError(what)


def shot(name, t, what, size=(640, 480), data=None):
    P, Q, f, c = data or takes(name)
    cid = CID[name.split("_")[1]]
    i = min(len(P) - 1, int(round(t * FPS)))
    node = c["doorNode"] if c else ""
    e, a, fov = eyes(cid, node, what)
    return picture(P[i], Q[i], float(f[i]), cid, node, e, a, size, fov)


def sheet_of(rows, size=(480, 360)):
    W = Image.new("RGB", (size[0] * max(len(r) for r in rows), size[1] * len(rows)))
    for j, r in enumerate(rows):
        for i, im in enumerate(r):
            W.paste(im, (i * size[0], j * size[1]))
    return W


if __name__ == "__main__":
    out, c, k, sd, t, what = sys.argv[1:7]
    shot(f"veh_{c}_{k}_{sd}", float(t), what).save(out)
