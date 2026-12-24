"""The 3D data QuestShade 2.0.43 and newer sends along with a clip (written by src/SceneFile.cs, stuck to the end of the file).

For every picture: how far away everything is (320 x 180), where the camera was, and where hands, arms, held things, NPCs and players were. That gives
  Moves    how each dot moved since the picture before, worked out instead of guessed. DLSS 5 needs that to keep its light and texture in place
  Shadows  which dark edges are real. DLSS 5 only sees a flat picture, so it thinks a gun in the air lies on the floor and draws a shadow around it

It comes from a stranger like the clip itself: every size and count is checked, and anything odd means "no 3D data", never a crash.
"""
import struct
import threading
import zlib

import cv2
import numpy as np

W, H = 320, 180
RAW, FLOATS, THING, HEAD = W * H * 2, 16, 22, 8 + 16 * 4 + 2
MAX_THINGS, MAX_ALL = 260, 6200
NEAR_PTS = 4000            # a clip's time stamps are rounded a little on the way, in microseconds
F = np.float32


class Odd(ValueError):
    """Something in there isn't what the headset writes."""


def turn_of(q):
    """Quaternions (n, 4) to matrices (n, 3, 3)."""
    n = np.linalg.norm(q, axis=-1)
    if not np.all((n > 0.9) & (n < 1.1)): raise Odd("turn")
    x, y, z, w = (q / n[:, None]).T
    return np.stack([1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w), 2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w),
                     2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)], -1).reshape(-1, 3, 3)


class Shot:
    """One picture's 3D data. iz = 1 / distance, 0 = sky."""
    def __init__(self, b, steps):
        if len(b) < HEAD: raise Odd("short")
        c = np.frombuffer(b, "<f4", FLOATS, 8).astype(np.float64); n = struct.unpack_from("<H", b, HEAD - 2)[0]
        if not np.all(np.isfinite(c)) or np.abs(c[:3]).max() > 1e6 or n > MAX_THINGS or len(b) < HEAD + n * THING: raise Odd("camera")
        if not (0.05 < c[7] < 50 and 0.05 < c[8] < 50 and abs(c[9]) < 2 and abs(c[10]) < 2): raise Odd("lens")
        self.at, self.turn = c[:3], turn_of(c[None, 3:7])[0]; self.lens = c[7:11]; self.bend = c[13:16]
        if np.abs(self.bend).max() > 2: raise Odd("bend")
        t = np.frombuffer(b, np.dtype([("id", "<u2"), ("at", "<f4", 3), ("q", "<i2", 4)]), n, HEAD)
        at = t["at"].astype(np.float64)
        if n and (not np.all(np.isfinite(at)) or np.abs(at).max() > 1e6): raise Odd("things")
        m = turn_of(t["q"] / 32767.0) if n else np.zeros((0, 3, 3)); self.things = {int(i): (m[k], at[k]) for k, i in enumerate(t["id"])}
        self.iz = None
        if len(b) > HEAD + n * THING:
            z = zlib.decompressobj(-15); r = z.decompress(b[HEAD + n * THING:], RAW + 1)
            if len(r) != RAW: raise Odd("depth")
            r = np.frombuffer(r, np.uint8).reshape(2, H, W).astype(np.int32); r = r[0] << 8 | r[1]; r = (r >> 1) ^ -(r & 1)
            self.iz = (np.clip(np.cumsum(np.cumsum(r, 0), 1), 0, 4095) / steps).astype(F)
            if self.bend[0]:       # it was measured before the lens bent the picture
                u, v = _bent(*np.meshgrid((np.arange(W, dtype=F) + F(0.5)) / W, (np.arange(H, dtype=F) + F(0.5)) / H), self.bend)
                self.iz = cv2.remap(self.iz, u * W - F(0.5), v * H - F(0.5), cv2.INTER_NEAREST, borderMode=cv2.BORDER_REPLICATE)


class Scene:
    def __init__(self, path, size):
        self.lock = threading.Lock(); self.f = open(path, "rb"); end = self.f.seek(0, 2)
        if not 24 < size <= end - 1000: raise Odd("size")
        at = self.f.seek(end - size); h = self.f.read(24)
        ver, w, hh, flags = struct.unpack_from("<4H", h, 12); self.steps = struct.unpack_from("<f", h, 20)[0]
        if h[4:12] != b"freeQS3D" or int.from_bytes(h[:4], "big") != size or (ver, w, hh) != (1, W, H) or not 1 <= self.steps <= 4096: raise Odd("header")
        self.turned = bool(flags & 1); self.size = {}; pts, where = [], []; at += 24
        while at < end:
            self.f.seek(at); k = self.f.read(13)
            if len(k) < 13: raise Odd("end")
            kind, n = k[:1], struct.unpack_from("<I", k, 1)[0]
            if n > RAW + 40000 + MAX_ALL * 27 or at + 5 + n > end: raise Odd("part")
            if kind == b"T":
                self.f.seek(at + 5); self._things(self.f.read(n))
            elif kind == b"F":
                p = struct.unpack_from("<q", k, 5)[0]
                if n < HEAD or p < 0 or (pts and p <= pts[-1]) or len(pts) > 120000: raise Odd("time")
                pts.append(p); where.append((at + 5, n))
            else: raise Odd("kind")
            at += 5 + n
        if not pts: raise Odd("empty")
        self.pts, self.where, self.last = np.array(pts, np.int64), where, {}

    def _things(self, b):
        if len(b) % 27: raise Odd("things")
        t = np.frombuffer(b, np.dtype([("id", "<u2"), ("kind", "u1"), ("mid", "<f4", 3), ("half", "<f4", 3)]))
        if len(t) + len(self.size) > MAX_ALL or not (np.all(np.isfinite(t["mid"])) and np.all(np.isfinite(t["half"]))): raise Odd("things")
        for x in t:
            if np.abs(x["mid"]).max() < 100 and 0 < x["half"].min() and x["half"].max() < 100: self.size[int(x["id"])] = (min(4, max(1, int(x["kind"]))), x["mid"].astype(np.float64), x["half"].astype(np.float64))

    def shot(self, us):
        """What belongs to this moment of the clip (in microseconds), or None."""
        i = int(np.searchsorted(self.pts, us)); i = min((k for k in (i - 1, i) if 0 <= k < len(self.pts)), key=lambda k: abs(int(self.pts[k]) - us))
        if abs(int(self.pts[i]) - us) > NEAR_PTS: return None
        with self.lock:
            if i in self.last: return self.last[i]
            at, n = self.where[i]; self.f.seek(at); b = self.f.read(n)
        try: s = Shot(b, self.steps)
        except (Odd, zlib.error, ValueError): s = None
        with self.lock:
            while len(self.last) >= 12: del self.last[next(iter(self.last))]
            self.last[i] = s
        return s


# ---------- how everything moved ----------

def _bent(u, v, b):
    """Where a dot of the finished picture was before a fisheye lens bent it (DistortUV in QSEffects.hlsl). From 0 to 1."""
    if b[0] == 0: return u, v
    x, y = (u - 0.5) * F(b[1]), (v - 0.5) * F(b[1]); k = 1 + F(b[0] * 1.5) * (x * x + y * y); return x * k + 0.5, y * k + 0.5


def _unbent(u, v, b):
    if b[0] == 0: return u, v
    x, y = u - F(0.5), v - F(0.5); r0 = np.sqrt(x * x + y * y) + F(1e-6); r = r0; c = F(b[0] * 1.5)
    for _ in range(6): q = c * r * r; r = np.clip(r - (r + r * q - r0) / np.maximum(1 + 3 * q, F(0.1)), 0, 4)        # how far from the middle: r + c * r^3 = r0
    k = r / r0 / F(b[1]); return (x * k + F(0.5)).astype(F), (y * k + F(0.5)).astype(F)


class Moves:
    """w, h: the size it works in, lying down like the headset drew it."""
    TRUST = {1: (1.6, 5.0), 2: (1.6, 5.0), 3: (1.15, 1.5), 4: (1.15, 1.5)}        # hands and held things fill their box, there is a lot of floor in an NPC's
    TOO_FAR = 6.0        # this many of 255 off = that dot isn't what the 3D data says it is

    def __init__(self, scene, w, h):
        self.s, self.w, self.h = scene, w, h; self.box = (5, 5); self.asked = self.used = 0
        u, v = np.meshgrid((np.arange(w, dtype=F) + F(0.5)) / w, (np.arange(h, dtype=F) + F(0.5)) / h); self.full = (u, v)
        u, v = np.meshgrid((np.arange(W, dtype=F) + F(0.5)) / W, (np.arange(H, dtype=F) + F(0.5)) / H); self.low = (u, v)
        # the four depth samples around every dot
        x, y = self.full[0] * W - F(0.5), self.full[1] * H - F(0.5); x0, y0 = np.floor(x).astype(np.int32), np.floor(y).astype(np.int32)
        self.four = np.stack([np.clip(y0 + j, 0, H - 1) * W + np.clip(x0 + i, 0, W - 1) for j in (0, 1) for i in (0, 1)])

    @staticmethod
    def _rays(uv, s):
        u, v = _bent(*uv, s.bend); a, b, c, d = s.lens
        return (u * 2 - 1 + F(c)) / F(a), (1 - v * 2 + F(d)) / F(b)

    @staticmethod
    def _to(x, y, z, s, w, h):
        a, b, c, d = s.lens; z = np.where(z > 1e-4, z, F(np.nan)); u, v = _unbent((x / z * F(a) - F(c) + 1) / 2, (1 - y / z * F(b) + F(d)) / 2, s.bend)
        return np.nan_to_num(u * w - F(0.5), nan=-1e4, posinf=-1e4, neginf=-1e4).astype(F), np.nan_to_num(v * h - F(0.5), nan=-1e4, posinf=-1e4, neginf=-1e4).astype(F)

    def _off(self, now, before, mx, my, box):
        """How badly the picture before, moved like that, fits this one."""
        return cv2.blur(cv2.absdiff(now, cv2.remap(before, np.clip(mx, -1e4, 1e4), np.clip(my, -1e4, 1e4), cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE)).astype(F), box)

    def between(self, a, b, now, before, guess):
        """Motion from this picture (a) back to the one before (b), in dots of w x h, as (h, w, 2). None = can't say. guess(start): the old way, only asked for when needed."""
        if a is None or b is None or a.iz is None or a.bend[2] > 0 or b.bend[2] > 0: return None
        Ra, ta, Rb, tb = a.turn, a.at, b.turn, b.at
        if np.linalg.norm(ta - tb) > 3: return None              # teleported
        nl, bl = (cv2.resize(x, (W, H), interpolation=cv2.INTER_AREA) for x in (now, before)); iz = a.iz
        x, y = self._rays(self.low, a)
        def moved(M, t, x=x, y=y, iz=iz):       # everything times 1 / distance, so the sky works too
            M, t = M.astype(F), t.astype(F)
            return tuple(x * M[i, 0] + y * M[i, 1] + M[i, 2] + iz * t[i] for i in range(3))
        still = (Rb.T @ Ra, Rb.T @ (ta - tb)); V = moved(*still); best = self._off(nl, bl, *self._to(*V, b, W, H), (3, 3)); label = np.zeros((H, W), np.int32); how = [still]

        # Everything that has a place of its own: is a dot inside its box, and does the picture agree that it moved with it?
        for i, (Rt, tt) in a.things.items():
            old, box = b.things.get(i), self.s.size.get(i)
            if old is None or box is None: continue
            mid, half = box[1:]; Rp, tp = old
            corner = (mid + half * np.array([[i & 1, i >> 1 & 1, i >> 2 & 1] for i in range(8)]) * 2 - half) @ Rt.T + tt; c = (corner - ta) @ Ra
            if c[:, 2].max() < 0.02: continue
            if c[:, 2].min() > 0.05 and a.bend[0] == 0:
                px = (c[:, 0] / c[:, 2] * a.lens[0] - a.lens[2] + 1) / 2 * W; py = (1 - c[:, 1] / c[:, 2] * a.lens[1] + a.lens[3]) / 2 * H
                x0, x1, y0, y1 = int(max(0, px.min() - 1)), int(min(W, px.max() + 2)), int(max(0, py.min() - 1)), int(min(H, py.max() + 2))
                if x1 - x0 < 1 or y1 - y0 < 1: continue
            else: x0, x1, y0, y1 = 0, W, 0, H
            at = np.s_[y0:y1, x0:x1]; X, Y, Z = x[at], y[at], iz[at]
            q = moved(Rt.T @ Ra, Rt.T @ (ta - tt) - mid, X, Y, Z); inside = Z > 0
            for k in range(3): inside &= np.abs(q[k]) <= F(half[k]) * Z
            if not inside.any(): continue
            go = (Rb.T @ Rp @ Rt.T @ Ra, Rb.T @ (Rp @ Rt.T @ (ta - tt) + tp - tb)); how.append(go)
            v = moved(*go, X, Y, Z); off = self._off(nl[at], bl, *self._to(*v, b, W, H), (3, 3)); lb = label[at]; bb = best[at]
            m = inside.astype(F); n = cv2.blur(m, (7, 7)) + F(1e-6); most, least = self.TRUST[box[0]]        # judged by all of it around a dot: a plain sleeve fits almost anywhere
            win = inside & (cv2.blur(off * m, (7, 7)) / n < cv2.blur(bb * m, (7, 7)) / n * most + least) & (off < bb * 3 + 12)
            # the first one that covers a dot only has to be about as good as "it stands still", the next one has to be better
            win &= (lb == 0) | (off < bb * 0.9); lb[win] = len(how) - 1; bb[win] = off[win]

        # To full size: every dot takes the depth sample next to it that has its colour. In the open it's just a smooth blend.
        four = iz.ravel()[self.four]; hi, lo = four.max(0), four.min(0); kind = label.ravel()[self.four]
        edge = (hi - lo > 0.06 * hi + 0.004) | (kind.max(0) != kind.min(0))
        IZ = cv2.resize(iz, (self.w, self.h), interpolation=cv2.INTER_LINEAR); K = kind[0].copy()
        pick = np.flatnonzero(edge); near = self.four[:, pick.reshape(-1) // self.w, pick % self.w] if pick.size else None
        if pick.size:
            j = np.abs(nl.ravel()[near].astype(np.int16) - now.ravel()[pick].astype(np.int16)).argmin(0); s = near[j, np.arange(len(pick))]
            IZ.ravel()[pick] = iz.ravel()[s]; K.ravel()[pick] = label.ravel()[s]
        X, Y = self._rays(self.full, a); V = list(moved(*still, X, Y, IZ))
        live = np.flatnonzero(K)
        if live.size:
            M = np.stack([m for m, _ in how]).astype(F)[K.ravel()[live]]; T = np.stack([t for _, t in how]).astype(F)[K.ravel()[live]]; xx, yy, zz = X.ravel()[live], Y.ravel()[live], IZ.ravel()[live]
            for i in range(3): V[i].ravel()[live] = xx * M[:, i, 0] + yy * M[:, i, 1] + M[:, i, 2] + zz * T[:, i]
        mx, my = self._to(*V, b, self.w, self.h); off = self._off(now, before, mx, my, self.box)

        # What the headset didn't know about (a door, a bullet, somebody without bones) still has to be guessed from the picture. Not what just came out
        # from behind something: that was hidden before, so nothing in the old picture fits, and the 3D data is right about it.
        wrong = off > self.TOO_FAR; self.asked += 1
        if b.iz is not None and wrong.any():
            was = cv2.remap(b.iz, np.clip((mx + F(0.5)) * W / self.w - F(0.5), -10, W + 10), np.clip((my + F(0.5)) * H / self.h - F(0.5), -10, H + 10), cv2.INTER_LINEAR, borderMode=cv2.BORDER_REPLICATE)
            wrong &= ~(was > IZ / np.maximum(V[2], 1e-4) * 1.08 + 0.01)
        wrong &= (mx > 0) & (my > 0) & (mx < self.w - 1) & (my < self.h - 1)
        if cv2.countNonZero(cv2.erode(wrong.astype(np.uint8), np.ones((3, 3), np.uint8))) > self.w * self.h * 0.0008:
            self.used += 1; f = guess(np.stack([mx - (self.full[0] * self.w - F(0.5)), my - (self.full[1] * self.h - F(0.5))], -1)); gx, gy = self.full[0] * self.w - F(0.5) + f[..., 0], self.full[1] * self.h - F(0.5) + f[..., 1]
            better = (cv2.dilate(wrong.astype(np.uint8), np.ones((5, 5), np.uint8)) > 0) & (self._off(now, before, gx, gy, self.box) < off * 0.6)
            mx, my = np.where(better, gx, mx), np.where(better, gy, my)
        out = np.stack([mx - (self.full[0] * self.w - F(0.5)), my - (self.full[1] * self.h - F(0.5))], -1)
        return np.clip(out, -4 * self.w, 4 * self.w).astype(F)


def turned(m, turn):
    """The same motion after np.rot90(picture, turn)."""
    if not turn: return m
    m = np.rot90(m, turn); x, y = m[..., 0], m[..., 1]
    return np.stack(((y, -x), (-x, -y), (-y, x))[turn - 1], -1)


# ---------- shadows that aren't there ----------

def _step(d, a, b):
    d = np.clip((d - a) / (b - a), 0, 1); return d * d * (3 - 2 * d)


_LOG = np.log(np.arange(256, dtype=F) + 7)
# DLSS 5's shadows are nice where things touch or nearly do, those stay. Only what is this much further away than the thing in front of it, as a factor and in metres,
# can't have its shadow there: from the first number on it goes weaker, from the second on it's gone.
GAP, METRES = (1.25, 1.7), (0.35, 0.8)
REACH = 28                 # as far around a thing as DLSS 5 draws its shadow, in depth dots (320 wide)
FURTHER = ((7, 16, 9, 14, 5.5), (16, 30, 16, 28, 8.0))        # what counts as further on (from, to), where that ends (from, to), how wide it looks. Once for tight spots, once for a wide shadow
MOST = 0.6                 # nothing gets brighter than this (natural log)
LAYERS = 5


def gaps(iz):
    """For every depth dot: how surely it lies far behind something that is right next to it in the picture (0 to 1), and how far away that is (in depth dots)."""
    front = np.zeros(iz.shape, np.uint8)
    for ax in (0, 1):
        d = np.diff(iz, axis=ax); big = np.maximum(*((iz[1:], iz[:-1]) if ax == 0 else (iz[:, 1:], iz[:, :-1])))
        # a real edge, not a floor that runs away from the camera: the step has to be much bigger than the ones next to it
        n = np.abs(d); pad = np.pad(n, ((1, 1), (0, 0)) if ax == 0 else ((0, 0), (1, 1)), mode="edge"); side = np.minimum(pad[:-2], pad[2:]) if ax == 0 else np.minimum(pad[:, :-2], pad[:, 2:])
        e = (n > 0.13 * big) & (n > 0.02) & (n > side * 2.5)
        if ax == 0: front[1:] |= e & (d > 0); front[:-1] |= e & (d < 0)
        else: front[:, 1:] |= e & (d > 0); front[:, :-1] |= e & (d < 0)
    if not front.any(): return None, None
    top = cv2.dilate(iz * front, np.ones((REACH * 2 + 1, REACH * 2 + 1), np.uint8))
    far = np.maximum(iz, 1e-3); behind = np.minimum(_step(top / far, *GAP), _step(1 / far - 1 / np.maximum(top, 1e-3), *METRES)).astype(F); behind[top <= 0] = 0
    return behind, cv2.distanceTransform(1 - front, cv2.DIST_L2, 5).astype(F)


def lift(new, oy, iz, low):
    """DLSS 5's picture (new: brightness, colour, colour) without the dark edges it draws around things that hang in front of something far away. oy is the clip's own
    brightness. Next to a thing the change DLSS 5 made is brought up to what it did to the same surface a bit further on. Real shadows are in the clip already, so they stay."""
    ny = new[0]; behind, dist = gaps(iz)
    if behind is None: return new
    h, w = oy.shape; H, W = iz.shape; lut = _LOG[np.maximum(np.arange(256) - int(low), 0)]; small = lambda a: cv2.resize(a, (W, H), interpolation=cv2.INTER_AREA)
    n1, o1 = small(ny), small(oy); r = cv2.LUT(n1, lut) - cv2.LUT(o1, lut); blur = lambda a, s: cv2.GaussianBlur(a, (0, 0), s)
    close = blur(r * behind, 1.4) / (blur(behind, 1.4) + 1e-3)
    # The same surface further on: only what is about as far away counts, in a few layers.
    z = np.log2(np.maximum(iz, 0.02)); lo, hi = float(z.min()), float(z.max()); step = max(0.5, (hi - lo) / (LAYERS - 1)); add = np.zeros_like(r)
    sz = (W // 4, H // 4); s4 = lambda a: cv2.resize(a, sz, interpolation=cv2.INTER_AREA); up = lambda x: cv2.resize(x, (W, H), interpolation=cv2.INTER_LINEAR)
    layers = [t for t in (np.maximum(0, 1 - np.abs(z - (lo + k * step)) / step).astype(F) for k in range(LAYERS)) if (t * behind).any()]
    for d0, d1, e0, e1, s in FURTHER:
        free = _step(dist, d0, d1).astype(F); wide = np.zeros_like(r); sure = np.zeros_like(r)
        for t in layers:
            m = t * free; a, b = blur(s4(r * m), s), blur(s4(m), s); wide += t * up(a / (b + 1e-3)); sure += t * up(_step(b, 0.01, 0.06).astype(F))
        add = cv2.max(add, np.clip(wide - close, 0, MOST) * sure * (1 - _step(dist, e0, e1 + 0.5)).astype(F))
    # Only what is behind gets it, and that has to end exactly where the thing in front begins: a straight line of the clip's own brightness in every small neighbourhood (guided filter).
    want = add * behind; I = o1.astype(F) / 255; box = lambda a: cv2.blur(a, (5, 5)); mi, mr = box(I), box(want); A = (box(I * want) - mi * mr) / (box(I * I) - mi * mi + 4e-4); B = mr - A * mi; A, B = box(A), box(B)
    here = cv2.dilate((want > 0.01).astype(np.uint8), np.ones((5, 5), np.uint8)); ys, xs = np.flatnonzero(here.any(1)), np.flatnonzero(here.any(0))
    if not len(ys): return new
    y0, y1, x0, x1 = (int(v) // 2 * 2 for v in (ys[0] * h // H, (ys[-1] + 1) * h // H + 1, xs[0] * w // W, (xs[-1] + 1) * w // W + 1)); at = np.s_[y0:y1, x0:x1]; out = [p if p.flags.writeable else p.copy() for p in new]
    if min(x1 - x0, y1 - y0) < 4: return new
    hw, hh = (x1 - x0) // 2, (y1 - y0) // 2; o2 = cv2.resize(oy[at], (hw, hh), interpolation=cv2.INTER_AREA)            # half as big is enough for this
    M = np.array([[2 * W / w, 0, (x0 + 1) * W / w - 0.5], [0, 2 * H / h, (y0 + 1) * H / h - 0.5]], F); big = lambda a: cv2.warpAffine(a, M, (hw, hh), flags=cv2.INTER_LINEAR | cv2.WARP_INVERSE_MAP, borderMode=cv2.BORDER_REPLICATE)
    g = cv2.multiply(big(A), o2, scale=1 / 255, dtype=cv2.CV_32F); g += big(B); g = cv2.min(cv2.max(g, 0), big(cv2.dilate(want, np.ones((3, 3), np.uint8))))
    g += g * g * (F(0.5) + g * F(1 / 6)); full = cv2.resize(g, (x1 - x0, y1 - y0), interpolation=cv2.INTER_LINEAR); p = cv2.multiply(ny[at], full, dtype=cv2.CV_32F); p = cv2.addWeighted(p, 1, full, 7 - low, 0)      # e^g - 1, near enough up to MOST
    out[0][at] = cv2.min(cv2.add(ny[at], cv2.max(p, 0), dtype=cv2.CV_8U), 235 if low else 255)
    for c in out[1:]:                 # brighter with the same colour numbers would look grey
        q = np.s_[y0 * c.shape[0] // h:y1 * c.shape[0] // h, x0 * c.shape[1] // w:x1 * c.shape[1] // w]; p = c[q]
        if p.size: k = g if g.shape == p.shape else cv2.resize(g, (p.shape[1], p.shape[0]), interpolation=cv2.INTER_LINEAR); c[q] = cv2.add(p, cv2.subtract(cv2.multiply(p, k, dtype=cv2.CV_32F), k * F(128)), dtype=cv2.CV_8U)
    return out
