"""Keeps faces looking like themselves. DLSS 5 turns a game face into somebody else, and older: flat bright light, stubble, frown lines, spots, grey hair.
So inside a face the clip's own face stays, with the new light on it and only a little of the new detail. Everything around it stays full DLSS 5."""
import os, struct, subprocess, threading

import cv2
import numpy as np

SIDE = 960                    # faces are looked for in a small copy of the picture this big
EVERY = 0.1                   # this often (seconds)
GAP, FADE = 0.8, 0.3          # a face that is gone this long is still the same one, and it fades in and out this long before and after
LIGHT, SHAPE, DETAIL, HAIR = 0.6, 0.2, 0.3, 0.15      # how much of DLSS 5's brightness, shading and fine detail a face gets
AHEAD = 6.0                   # seconds
WORK = 64                     # soft things are worked out with the face this many dots wide


_ready = None


def early(run):
    """Starts the face detector now. Later the process that opens the video can't start programs any more (lowrights.lock)."""
    global _ready
    try: _ready = _start(run)
    except OSError: pass          # then whoever needs it says so


def _start(run):
    return subprocess.Popen([os.path.join(run, "faces.exe")], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, creationflags=0x08000000 | 0x00004000)


class Finder:
    """faces.exe: the face detector that is part of Windows. Says where a face is, not whose it is."""
    def __init__(self, run):
        global _ready
        self.p, _ready = _ready or _start(run), None

    def find(self, grey):
        h, w = grey.shape
        self.p.stdin.write(struct.pack("<2i", w, h) + grey.tobytes()); self.p.stdin.flush()
        b = self.p.stdout.read(4)
        if len(b) != 4: raise RuntimeError("the face finder stopped")
        n = struct.unpack("<i", b)[0]; b = self.p.stdout.read(16 * n)
        return np.frombuffer(b, np.int32).reshape(n, 4).astype(np.float32)

    def close(self):
        try: self.p.kill()
        except OSError: pass


def small_size(w, h):
    s = min(1.0, SIDE / max(w, h)); return max(32, round(w * s / 2) * 2), max(32, round(h * s / 2) * 2)


class Tracks:
    """Joins the faces found every now and then into smooth paths."""
    def __init__(self): self.all = []; self.first = self.last = None

    def add(self, t, boxes):
        if self.first is None: self.first = t
        self.last = t; free = [k for k in self.all if t - k[-1][0] <= GAP]
        for x, y, w, h in sorted(boxes.tolist(), key=lambda b: -b[2]):
            c = (t, x + w / 2, y + h / 2, w, h); best = None
            for k in free:
                _, cx, cy, kw, kh = k[-1]; far = np.hypot(c[1] - cx, c[2] - cy) / max(w, kw)
                if far < 0.9 + 2 * (t - k[-1][0]) and 0.45 < h / kh < 2.2 and (best is None or far < best[0]): best = (far, k)
            if best: best[1].append(c); free = [k for k in free if k is not best[1]]
            else: self.all.append([c])

    def at(self, t, ended):
        """[(middle x, middle y, width, height, how much)] at this moment. Needs everything up to t + FADE + GAP to be in, unless the video ended."""
        out = []
        for k in self.all:
            a, b = k[0][0], k[-1][0]
            if len(k) < 3 or t < a - FADE or t > b + FADE: continue      # seen once or twice = probably not a face
            if a <= self.first + EVERY: a = -1e9                         # there from the start: no fading in
            if ended and b >= self.last - EVERY * 1.5: b = 1e9
            how = float(np.clip((min(b, t + FADE) - max(a, t - FADE)) / (2 * FADE), 0, 1)); how = how * how * (3 - 2 * how)
            if how <= 0.004: continue
            q = np.array(k, np.float64); near = t + np.linspace(-1, 1, 7); g = np.exp(-4.5 * np.linspace(-1, 1, 7) ** 2); g /= g.sum()
            pos = [float(np.dot(g, np.interp(t + (near - t) * 0.12, q[:, 0], q[:, i]))) for i in (1, 2)]
            size = [float(np.dot(g, np.interp(t + (near - t) * 0.35, q[:, 0], q[:, i]))) for i in (3, 4)]
            out.append((*pos, *size, how))
        return out


class Ahead:
    """Goes through the video on its own, ahead of DLSS 5, so every frame knows where the face goes next."""
    def __init__(self, run, frames, w, h):
        self.tracks = Tracks(); self.ready = threading.Condition(); self.upto = -1e9; self.ended = False; self.stop = False; self.why = None; self.asked = 0.0
        self.sw, self.sh = small_size(w, h); self.scale = np.array([w / self.sw, h / self.sh, w / self.sw, h / self.sh], np.float32)
        threading.Thread(target=self._go, args=(run, frames), daemon=True).start()

    def _go(self, run, frames):
        f = None
        try:
            f = Finder(run); next_at = -1e9
            for t, grey in frames(self.sw, self.sh):
                if self.stop: break
                if t + 1e-6 < next_at: continue
                with self.ready:       # a few seconds ahead is plenty, the rest of the PC wants to do things too
                    while not self.stop and t > self.asked + AHEAD: self.ready.wait(0.5)
                next_at = t + EVERY; boxes = f.find(grey()) * self.scale
                with self.ready: self.tracks.add(t, boxes); self.upto = t; self.ready.notify_all()
        except Exception as e: self.why = f"{type(e).__name__}: {e}"; self.tracks = Tracks()        # no faces then, the video itself still gets done
        finally:
            with self.ready: self.ended = True; self.ready.notify_all()
            if f: f.close()

    def at(self, t):
        with self.ready:
            if t > self.asked: self.asked = t; self.ready.notify_all()
            while not self.ended and not self.stop and self.upto < t + FADE + GAP + EVERY: self.ready.wait(0.5)
            return self.tracks.at(t, self.ended)


def _step(d, a, b):
    d = np.clip((b - d) / (b - a), 0, 1); return d * d * (3 - 2 * d)


def keep(ny, oy, nc, oc, face, low):
    """Changes ny (brightness) and nc (two colours, same size or half) in place. oy and oc are the clip's own. low = the value of black."""
    cx, cy, w, h, how = face; H, W = ny.shape; k = H // nc[0].shape[0]
    x0, x1 = (int(max(0, cx - w * 1.15)) // 2 * 2, int(min(W, cx + w * 1.15)) // 2 * 2); y0, y1 = (int(max(0, cy - h * 1.25)) // 2 * 2, int(min(H, cy + h * 1.35)) // 2 * 2)
    if x1 - x0 < 8 or y1 - y0 < 8 or w < 8: return
    s = np.s_[y0:y1, x0:x1]; sc = np.s_[y0 // k:y1 // k, x0 // k:x1 // k]; fw, fh = x1 - x0, y1 - y0
    z = min(1.0, WORK / w); sw, sh = max(4, round(fw * z)), max(4, round(fh * z))
    down = lambda a: cv2.resize(a, (sw, sh), interpolation=cv2.INTER_AREA).astype(np.float32)
    sn, so = down(ny[s]), down(oy[s]); c = np.dstack([cv2.GaussianBlur(down(a[sc]), (0, 0), max(0.6, w * z * 0.02)) for a in oc])
    yy, xx = np.mgrid[0:sh, 0:sw].astype(np.float32); xx = (xx + 0.5) * fw / sw + x0 - cx; yy = (yy + 0.5) * fh / sh + y0 - cy
    core = (np.abs(xx) < w * 0.35) & (yy > -h * 0.35) & (yy < h * 0.4)
    if core.sum() < 8: return
    # the middle of the face, and around it only what has the colour of the face (cheeks, ears, neck), so there's no ring around the head
    skin = np.median(c[core], 0); like = _step(np.linalg.norm(c - skin, axis=2), 9, 20)
    m = np.maximum(_step(np.hypot(xx / (w * 0.5), yy / (h * 0.52)), 0.65, 1.0), like * _step(np.hypot(xx / (w * 0.95), (yy - h * 0.15) / (h * 0.98)), 0.7, 1.05))
    m = cv2.GaussianBlur(m, (0, 0), max(0.8, w * z * 0.035)) * how
    gain = float(np.clip((sn[core].mean() - low) / max(8.0, so[core].mean() - low), 0.7, 1.6)); g = 1 + LIGHT * (gain - 1)
    soft = cv2.GaussianBlur(sn - low - (so - low) * gain, (0, 0), w * z * 0.10)
    # Hair: DLSS 5 likes to turn it grey. It keeps its new shape and shine, but hardly gets lighter.
    sheen = np.zeros_like(m); top = (np.abs(xx) < w * 0.28) & (yy > -h * 0.72) & (yy < -h * 0.5)
    if top.sum() >= 6:
        dark = float(np.percentile(so[top], 25)); tone = np.median(c[top & (so <= dark + 12)], 0)
        if dark - low < 0.75 * (float(so[core].mean()) - low):          # else it's a hat, a bald head or the sky
            hair = _step(so - dark, 45, 75) * _step(np.linalg.norm(c - tone, axis=2), 9, 18) * _step(np.hypot(xx / (w * 0.95), (yy + h * 0.28) / (h * 0.88)), 0.75, 1.05)
            hair = cv2.GaussianBlur(hair, (0, 0), max(0.8, w * z * 0.03)) * how
            sheen = np.maximum(0, cv2.GaussianBlur((sn - low - (so - low) * (1 + HAIR * (gain - 1))) * hair, (0, 0), w * z * 0.03)) * (1 - m)

    # Everything above was done small. The full size only happens where something changes.
    rows, cols = np.flatnonzero((m > 0.002).any(1) | (sheen > 0.2).any(1)), np.flatnonzero((m > 0.002).any(0) | (sheen > 0.2).any(0))
    if not len(rows): return
    a0, a1 = int(max(0, (cols[0] - 1) * fw / sw)) // 2 * 2, int(min(fw, (cols[-1] + 2) * fw / sw)) // 2 * 2
    b0, b1 = int(max(0, (rows[0] - 1) * fh / sh)) // 2 * 2, int(min(fh, (rows[-1] + 2) * fh / sh)) // 2 * 2
    def up(a, k=1):
        fx, fy = sw * k / fw, sh * k / fh
        return cv2.warpAffine(a, np.array([[fx, 0, (a0 / k + 0.5) * fx - 0.5], [0, fy, (b0 / k + 0.5) * fy - 0.5]], np.float32), ((a1 - a0) // k, (b1 - b0) // k), flags=cv2.INTER_LINEAR | cv2.WARP_INVERSE_MAP, borderMode=cv2.BORDER_REPLICATE)
    s = np.s_[y0 + b0:y0 + b1, x0 + a0:x0 + a1]; sc = np.s_[s[0].start // k:s[0].stop // k, s[1].start // k:s[1].stop // k]
    n, o = ny[s].astype(np.float32), oy[s].astype(np.float32); M = up(m)
    # own = black + (o - black) * (g - DETAIL * gain) + (n - black) * DETAIL + (SHAPE - DETAIL) * soft
    own = cv2.addWeighted(o, g - DETAIL * gain, n, DETAIL, low * (1 - g + DETAIL * gain - DETAIL)); own += (SHAPE - DETAIL) * up(soft)
    own -= n; own *= M; own += n
    if sheen.any(): own -= up(sheen)
    own += 0.5; ny[s] = np.clip(own, low, 255 if low == 0 else 235, out=own).astype(np.uint8)
    mc = M if k == 1 else up(m, k)
    for a, b in zip(nc, oc):
        q = a[sc].astype(np.float32); a[sc] = np.clip(q + (128 + (b[sc].astype(np.float32) - 128) * g - q) * mc + 0.5, low, 255 if low == 0 else 240).astype(np.uint8)
