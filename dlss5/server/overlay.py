"""Keeps the camera overlays (bodycam, GoPro, the date in the corner) out of DLSS 5, which paints white letters grey and logos dirty.

They are part of the clip's picture. So: find out whether one is there (the headset always draws them in the same place, and the art is the same as the mod's), take it off
before DLSS 5 sees the picture, and put it back on the finished one. The fixed parts come from the art, sharp at the finished size, the writing comes from the clip itself.
Being wrong is harmless: nothing is ever drawn that wasn't found in the clip, and spots that only look like letters get their own picture back.
"""
import os

import cv2
import numpy as np

HERE = os.path.dirname(os.path.abspath(__file__)); F = np.float32
SURE = 0.35             # how much a clip has to look like the art. Real ones reach 0.6 to 0.97, anything else stays under 0.2
LOOKS = 24              # this many moments of a clip are looked at


def _art(name):
    x = cv2.imdecode(np.fromfile(os.path.join(HERE, name), np.uint8), cv2.IMREAD_UNCHANGED)      # (imread can't open folders with letters like ö)
    if x is None: raise OSError(name)
    return x


def _onto(pic, box, s, x0, y0):
    """The art at its size and place in the picture, to a fraction of a dot, for this part of it. Drawn four times as big first, so it's smooth."""
    bx, by, bw, bh = box; k = 4; m = np.array([[s * k, 0, (x0 - bx) * k + s * k / 2 - 0.5], [0, s * k, (y0 - by) * k + s * k / 2 - 0.5]], np.float64)
    return cv2.resize(cv2.warpAffine(pic, m, (bw * k, bh * k), flags=cv2.INTER_AREA if s * k < 1 else cv2.INTER_LINEAR), (bw, bh), interpolation=cv2.INTER_AREA)


def _flat(x, s): return x - cv2.GaussianBlur(x, (0, 0), s)


class Kind:
    """One overlay at one picture size. box: the part of the picture it's in (even numbers). color + alpha: its fixed parts, colour times alpha."""
    def __init__(self, name, w, h):
        self.name, u = name, min(w, h) / 1080; self.u = u; e = 16 * u        # e: some room around it, so nothing gets cut off at the edge
        if name == "stamp":
            H = min(w, h) * (0.05 if h > w else 0.046); wide = H * 0.58; pic = _art("overlay_stamp.png")[..., 2::-1].astype(F) / 255
            x1, y0 = w - H * 0.9, H * 0.9; self.box = self._even(x1 - 19 * wide - e, y0 - e, 19 * wide + e * 2, H * 2 + e * 2, w, h)
            a = np.zeros(self.box[3:1:-1], F); c = a.copy()
            for i, l in enumerate("20  -  -     :  :  "):                      # what is the same in every one
                if l == " ": continue
                g = "\0" "0123456789-:QSBODYCAMX".index(l); cell = pic[(g >> 3) * 64:(g >> 3) * 64 + 64, (g & 7) * 37:(g & 7) * 37 + 37]
                x = x1 - (19 - i) * wide - self.box[0]; y = y0 - self.box[1]
                m = np.array([[wide / 37, 0, x], [0, H / 64, y]], F); d = cv2.warpAffine(cell, m, a.shape[::-1], flags=cv2.INTER_LINEAR)
                a = np.maximum(a, np.maximum(d[..., 0], d[..., 1] * 0.75)); c = np.maximum(c, d[..., 0])
            self.alpha, self.color = a, cv2.merge([c * 255] * 3); X, Y = int(x1 - 19 * wide) - self.box[0], int(y0) - self.box[1]; self.lines = [(X, Y, int(X + 19 * wide + 1), int(Y + H * 2 + 1))]
        else:
            body = name == "bodycam"; pic = _art(f"overlay_{name}.png"); s = u * (0.47 if body else 1.6 / 3)
            x0 = w - 34 * u - pic.shape[1] * s if body else 8 * u; y0 = (30 if body else 4) * u
            self.box = self._even(x0 - e, y0 - e, pic.shape[1] * s + e * 2, pic.shape[0] * s + e * 2, w, h)
            a = pic[..., 3:].astype(F) / 255; p = _onto(np.dstack([pic[..., 2::-1].astype(F) * a, a]), self.box, s, x0, y0); self.color, self.alpha = p[..., :3].copy(), p[..., 3].copy()
            at = lambda x, y, x1, y1: (max(0, int(x0 + x * s) - self.box[0]), max(0, int(y0 + y * s) - self.box[1]), int(x0 + x1 * s) - self.box[0], int(y0 + y1 * s) - self.box[1])
            self.lines = [at(0, 8, 895, 98), at(495, 98, 895, 186)] if body else []
        # what it looks like on something plain, without anything big and soft
        light = self.color @ np.array([0.299, 0.587, 0.114], F); self.like = _flat(light + (1 - self.alpha) * 90, 9 * u)
        self.where = cv2.dilate((np.abs(self.like) > 4).astype(np.uint8), np.ones((5, 5), np.uint8)) > 0
        clock = self.lines if name == "bodycam" else [at(117 * 3, 43 * 3, 255 * 3, 58 * 3), at(27 * 3, 83 * 3, 255 * 3, 101 * 3), at(27 * 3, 111 * 3, 125 * 3, 130 * 3)] if name == "gopro" else []
        for l in clock: self.where[l[1]:l[3], l[0]:l[2]] &= self.alpha[l[1]:l[3], l[0]:l[2]] > 0.6     # the writing isn't in the art

    @staticmethod
    def _even(x, y, bw, bh, w, h):
        x, y = max(0, int(x) // 2 * 2), max(0, int(y) // 2 * 2); return x, y, min(w - x, int(bw + 3) // 2 * 2), min(h - y, int(bh + 3) // 2 * 2)

    def cut(self, a): x, y, w, h = self.box; return a[y:y + h, x:x + w]

    def score(self, grey):
        """How much this grey picture (the middle of many, for a clip) looks like it has the overlay on it."""
        x = _flat(self.cut(grey).astype(F), 9 * self.u)[self.where]; y = self.like[self.where]; x, y = x - x.mean(), y - y.mean()
        return float((x * y).sum() / np.sqrt((x * x).sum() * (y * y).sum() + 1e-6))


NAMES = ("bodycam", "gopro", "stamp")


def find(greys, w, h):
    """greys: a few pictures of a clip (brightness only, the right way up) or the one of a photo. The name of the overlay on it, or None."""
    if not greys or min(w, h) < 360: return None, 0.0
    best = (None, 0.0)
    for n in NAMES:
        k = Kind(n, w, h); s = k.score(np.mean([k_.astype(F) for k_ in greys], 0))
        if s > best[1]: best = (n, s)
    return best if best[1] >= SURE else (None, best[1])


class Overlay:
    """w, h: the clip's size. ow, oh: the finished one. space: which colour matrix the finished planes have, None = plain red, green, blue."""
    def __init__(self, name, w, h, ow, oh, space=None):
        self.a, self.b = Kind(name, w, h), Kind(name, ow, oh); self.name, self.space = name, space; self.k = (w / ow, h / oh); k = max(3, int(round(3 * self.a.u)) | 1)
        self.stroke = np.ones((max(5, int(round(19 * self.a.u)) | 1),) * 2, np.uint8); self.fat = np.ones((k, k), np.uint8)
        self.cover = (self.a.alpha > 0.02).astype(np.uint8) if name == "bodycam" else np.zeros(self.a.alpha.shape, np.uint8)

    def _fill(self, pic, hole):
        """What is probably behind it, from what is around it."""
        u = max(0.5, self.a.u); h, w = hole.shape; keep, src = 1 - hole.astype(F), pic.astype(F); out = src.copy(); left = hole.astype(F); src *= keep[..., None]
        for s, small in ((2.0 * u, 1), (6.0 * u, 2), (20.0 * u, 4)):       # the wide ones are soft anyway, so they are worked out smaller
            size = (max(4, w // small), max(4, h // small)); go = lambda x: cv2.GaussianBlur(x if small == 1 else cv2.resize(x, size, interpolation=cv2.INTER_AREA), (0, 0), s / small)
            n, g = go(keep), go(src); g = g / (n[..., None] + 1e-4)
            if small > 1: n, g = (cv2.resize(x, (w, h), interpolation=cv2.INTER_LINEAR) for x in (n, g))
            t = left * np.clip(n * 6, 0, 1) if small < 4 else left; out += t[..., None] * (g - pic); left = left - t
        return np.clip(out, 0, 255)

    def off(self, rgba):
        """Takes it off this picture (in place). Gives back what on() needs."""
        at = self.a.cut(rgba)[..., :3]; was = at.copy()
        if self.name == "gopro": return was         # see-through: it stays as it is, with everything behind it
        grey = cv2.cvtColor(was, cv2.COLOR_RGB2GRAY); top = cv2.morphologyEx(grey, cv2.MORPH_TOPHAT, self.stroke); seen = np.zeros_like(grey)
        for x0, y0, x1, y1 in self.a.lines: seen[y0:y1, x0:x1] = ((top[y0:y1, x0:x1] > 14) & (grey[y0:y1, x0:x1] > 120)).astype(np.uint8)
        hole = cv2.dilate(cv2.max(seen, self.cover), self.fat); behind = self._fill(was, hole); at[...] = (behind + 0.5).astype(np.uint8)
        if self.name == "stamp": return was, cv2.dilate(seen, self.fat).astype(F)
        # the letters are pure white: how white a dot is says how much of it is letter
        b = behind @ np.array([0.299, 0.587, 0.114], F); a = np.clip((grey - b) / np.maximum(253 - b, 12), 0, 1); near = cv2.dilate(seen, self.fat); a *= near
        return a

    def _big(self, x, how=cv2.INTER_CUBIC):
        """From the clip's size to the finished one. The two boxes don't start at exactly the same spot, so that's worked in."""
        (ax, ay, _, _), (bx, by, w, h), (kx, ky) = self.a.box, self.b.box, self.k
        if (kx, ky) == (1, 1): return x
        m = np.array([[kx, 0, (bx + 0.5) * kx - 0.5 - ax], [0, ky, (by + 0.5) * ky - 0.5 - ay]], np.float64)
        return cv2.warpAffine(x, m, (w, h), flags=how | cv2.WARP_INVERSE_MAP, borderMode=cv2.BORDER_REPLICATE)

    def on(self, new, had):
        """Puts it on the finished picture: planes (brightness, colour, colour, those half as big) or one red, green, blue picture. Changes it in place."""
        b = self.b; x, y, w, h = b.box
        if self.name == "bodycam":
            a = np.clip(self._big(had), 0, 1)
            color, alpha = b.color + (a * 255)[..., None] * (1 - b.alpha[..., None]), a + b.alpha * (1 - a)
        else:
            was, m = had if self.name == "stamp" else (had, None); was = self._big(was); m = None if m is None else self._big(m, cv2.INTER_LINEAR)
            alpha = np.clip(b.alpha * 4, 0, 1) if m is None else cv2.GaussianBlur(m, (0, 0), 0.8 * max(1, b.u)); color = was.astype(F) * alpha[..., None]
        if self.space is None:
            p = new[y:y + h, x:x + w]; p[...] = np.clip(p * (1 - alpha[..., None]) + color + 0.5, 0, 255).astype(np.uint8); return
        kr, kb = (0.2126, 0.0722) if self.space == 1 else (0.299, 0.114); r, g, bl = cv2.split(color); lum = kr * r + (1 - kr - kb) * g + kb * bl
        half = lambda v: cv2.resize(v, (w // 2, h // 2), interpolation=cv2.INTER_AREA); a2 = half(alpha)
        for p, v, a, q in ((new[0], lum * F(219 / 255) + 16 * alpha, alpha, np.s_[y:y + h, x:x + w]),
                           (new[1], half((bl - lum) * F(112 / 255 / (1 - kb))) + 128 * a2, a2, np.s_[y // 2:(y + h) // 2, x // 2:(x + w) // 2]),
                           (new[2], half((r - lum) * F(112 / 255 / (1 - kr))) + 128 * a2, a2, np.s_[y // 2:(y + h) // 2, x // 2:(x + w) // 2])):
            p[q] = np.clip(p[q] * (1 - a) + v + 0.5, 0, 255).astype(np.uint8)
