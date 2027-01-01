"""Runs one video or photo through DLSS 5. Started by server.py for each one, in its own low-rights process, because the file comes from a stranger.

    render.py <in.mp4 or in.png> <handle of the open output file> <settings json>      prints one JSON line per step

DLSS 5 itself runs in "nvngx.dll" (a normal program with an odd name, built from the MIT DLSS5-Feeder source that ships with
github.com/perseval-BLR/DLSS5-Video-Converter, with the frame loop from fast.inc) together with NVIDIA's own signed nvngx_dlssnr.dll. Neither is in this repository.
With NVIDIA's nvngx_dlss.dll in the folder "sr" next to them, videos smaller than 1080p are made 1080p by normal DLSS first, and DLSS 5 then works on the bigger picture.
"""
import ctypes as C
import json, msvcrt, os, queue, struct, subprocess, sys, threading, time
from concurrent.futures import ThreadPoolExecutor
from fractions import Fraction

import av
import cv2
import numpy as np

import faces
import light
import limits
import lowrights
import overlay
import scene

RUN = os.environ.get("DLSS5_RUN", r"C:\QSBuild\dlss5\run")
FLOW_W = 640
CAN_GROW = os.path.exists(os.path.join(RUN, "sr", "nvngx_dlss.dll"))
THREADS = 4        # motion is worked out on this many cores at once, the rest of the PC stays free (and there can be three of these running)
TOP = 160_000_000      # level 5.1 doesn't allow more, and the encoder refuses to start with it
CUT = 0.24        # this much change between two frames = a new scene, so the old one must not bleed into it


BROKEN = 2         # how this ends if the file itself was the problem


class Bad(Exception):
    """Something about the video the person can be told."""


def say(**k):
    print(json.dumps(k), flush=True)


def open_safely(path):
    # Only the one kind of file QuestShade makes. Everything else ffmpeg knows how to open stays switched off.
    return av.open(path, format="mp4", options={"codec_whitelist": "h264,hevc,aac", "protocol_whitelist": "file", "format_whitelist": "mov,mp4,m4a,3gp,3g2,mj2", "enable_drefs": "0"})


def check(c):
    if len(c.streams.video) != 1 or len(c.streams.audio) > 1 or len(c.streams) > 2: raise Bad("That isn't a QuestShade video")
    v = c.streams.video[0]; x = v.codec_context
    if x.name not in ("h264", "hevc") or x.pix_fmt not in ("yuv420p", "yuvj420p"): raise Bad("That isn't a QuestShade video")
    if any(a.codec_context.name != "aac" for a in c.streams.audio): raise Bad("That isn't a QuestShade video")
    if min(x.width, x.height) < 64 or max(x.width, x.height) > limits.MAX_SIDE or x.width * x.height > limits.MAX_PIXELS: raise Bad("The picture is too big")
    if x.width % 2 or x.height % 2: raise Bad("That isn't a QuestShade video")
    secs = float((v.duration or 0) * v.time_base)
    if secs <= 0 or secs > limits.MAX_SECONDS + 2 or v.frames > limits.MAX_FRAMES: raise Bad(f"The video is too long (up to {limits.MAX_SECONDS // 60} minutes)")
    return v, secs


def bigger(w, h):
    """The size a video gets: 1080p, lying or standing. DLSS goes up to 3 times as wide."""
    if not CAN_GROW: return w, h
    k = min(1080 / min(w, h), 1920 / max(w, h), 3)
    return (w, h) if k < 1.02 else (round(w * k / 2) * 2, round(h * k / 2) * 2)


class Motion:
    """How everything moved since the last frame. With the headset's 3D data (scene.py) that's exact, without it it is guessed from the picture."""
    def __init__(self, w, h, real=None, turn=0):
        self.w, self.h = w, h; self.real, self.turn, self.exact = real, turn, 0
        s = min(1.0, FLOW_W / max(w, h))
        self.fw, self.fh = max(64, int(w * s) // 2 * 2), max(64, int(h * s) // 2 * 2)
        self.scale = (w / self.fw, h / self.fh); self.none = np.zeros((h, w, 2), np.float16); self.local = threading.local()
        self.moves = scene.Moves(real, *((self.fh, self.fw) if turn % 2 else (self.fw, self.fh))) if real else None

    def small(self, rgba):
        return cv2.cvtColor(cv2.resize(rgba, (self.fw, self.fh), interpolation=cv2.INTER_AREA), cv2.COLOR_RGBA2GRAY)

    def guess(self, now, before, start=None):
        dis = getattr(self.local, "dis", None)
        if dis is None:
            dis = self.local.dis = cv2.DISOpticalFlow_create(cv2.DISOPTICAL_FLOW_PRESET_FAST); dis.setUseSpatialPropagation(True)
        return dis.calc(now, before, None if start is None else np.clip(start, -200, 200))

    def between(self, now, before, when=0, then=0):
        """when, then: which moments of the clip these two are, in microseconds."""
        if before is None or float(cv2.norm(now, before, cv2.NORM_L1)) / now.size / 255 > CUT: return self.none, True
        f = None
        if self.moves:
            a, b = (np.ascontiguousarray(np.rot90(x, -self.turn)) for x in (now, before))      # lying down, like the headset drew it
            f = self.moves.between(self.real.shot(when), self.real.shot(then), a, b, lambda start: self.guess(a, b, start))
            if f is not None: f = scene.turned(f, self.turn); self.exact += 1
        if f is None: f = self.guess(now, before)
        f = f * np.array(self.scale, np.float32)
        # Made half precision while it's small and enlarged after that: 4 times faster than the other way around, and the same to a hundredth of a dot.
        return cv2.resize(f.astype(np.float16).view(np.uint16), (self.w, self.h), interpolation=cv2.INTER_NEAREST).view(np.float16), False


def polite(handle):
    """The graphics card does everything else first: a game on this PC doesn't have to share evenly with somebody's video."""
    try:
        f = C.WinDLL("gdi32").D3DKMTSetProcessSchedulingPriorityClass; f.argtypes = [C.c_void_p, C.c_int]; f(handle, 1)
    except (OSError, AttributeError): pass


WAITING = None


def worker(grow):
    """Starts the program with DLSS 5 in it. It comes back once that has loaded NVIDIA's files and given up its own rights."""
    env = {k: v for k, v in os.environ.items() if k != "QS_BIGGER"}
    if grow and CAN_GROW: env["QS_BIGGER"] = "1"
    p = subprocess.Popen([os.path.join(RUN, "nvngx.dll"), "--video"], cwd=RUN, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE, bufsize=0,
                         env=env, creationflags=0x08000000 | 0x00004000)
    polite(int(p._handle)); p.log = []
    def drain():
        for l in p.stderr: p.log = (p.log + [l.decode("utf-8", "replace").rstrip()])[-30:]
    threading.Thread(target=drain, daemon=True).start()
    if p.stdout.read(4) != b"RDY1": time.sleep(0.2); raise RuntimeError("DLSS 5 didn't start: " + " / ".join(p.log[-4:]))
    return p


class Dlss:
    """The program that has DLSS 5 in it. All passes happen in there: with 3, the picture goes through three times."""
    def __init__(self, w, h, s, out=None, matrix=0):
        global WAITING
        ow, oh = out or (w, h); self.twice = (ow, oh) != (w, h); self.matrix = matrix; self.size = ow * oh * 3 if matrix else ow * oh * 4 * (1 + self.twice)
        self.p, WAITING = WAITING or worker(self.twice), None
        self._write(struct.pack("<4I2f", s["passes"], ow, oh, matrix, s["calm"], s["colours"]))
        self._write(struct.pack("<10I4f", 0x32563544, w, h, 30, 0xFFFFFFF0, s["style"], s["style"], s["style"], int(s["style"] == 2), 0,
                                s["intensity"], s["light"], s["detail"], s["skin"]))

    def _write(self, b):
        m = memoryview(b).cast("B")
        while m: m = m[self.p.stdin.write(m):]

    def put(self, i, rgba, motion, cut):
        self._write(struct.pack("<4Iq", 0x314D5246, i, int(cut), 0, i)); self._write(rgba); self._write(motion)

    def _read(self, n):
        b = bytearray(n); m = memoryview(b)
        while m:
            k = self.p.stdout.readinto(m)
            if not k: raise RuntimeError("DLSS 5 stopped: " + " / ".join(self.p.log[-4:]))
            m = m[k:]
        return b

    def take(self, i):
        """The finished picture. With a matrix: as video colours, light and own colours already done, and behind it the one without DLSS 5."""
        magic, idx, ok, size, res, _ = struct.unpack("<5Iq", self._read(28))
        if magic != 0x3154554F or not ok or idx != i or size != self.size or res != 1: raise RuntimeError(f"DLSS 5 gave no picture for frame {i} (0x{res:08X})")
        return self._read(self.size)

    def close(self):
        try: self.p.kill()
        except OSError: pass


def tint(new, old, keep, low=16.0):
    """DLSS 5's light and detail, but this much of the clip's own colours. Each is (brightness, colour, colour) at the size the colours have."""
    ny, oy = new[0].astype(np.float32), old[0].astype(np.float32)
    grow = np.clip((ny - low + 7) / (oy - low + 7), 0.4, 1.6)    # a spot that got brighter needs more colour to look the same
    return [np.clip(128.5 + (1 - keep) * (n.astype(np.float32) - 128) + keep * grow * (o.astype(np.float32) - 128), low, 256 - low).astype(np.uint8) for n, o in zip(new[1:], old[1:])]


def planes(f):
    """The three parts of a yuv420p frame, as arrays that share its memory."""
    return [np.frombuffer(p, np.uint8).reshape(p.height, p.line_size)[:, :p.width] for p in f.planes]


def half(y):
    return cv2.resize(y, (y.shape[1] // 2, y.shape[0] // 2), interpolation=cv2.INTER_AREA)


def tint_photo(new, old, keep):
    out = np.empty_like(new)
    for at in range(0, len(new), 256):      # in strips, a big photo would need a lot of memory otherwise
        n, o = (cv2.split(cv2.cvtColor(x[at:at + 256], cv2.COLOR_RGB2YCrCb)) for x in (new, old))
        out[at:at + 256] = cv2.cvtColor(cv2.merge([n[0], *tint(n, o, keep, 0.0)]), cv2.COLOR_YCrCb2RGB)
    return out


def real_data(src, s):
    """The 3D data at the end of the file, if there is any and nothing about it is odd."""
    if not s.get("scene"): return None
    try: return scene.Scene(src, s["scene"])
    except (scene.Odd, OSError, struct.error, ValueError) as e: print(f"3D data left out: {e}", file=sys.stderr, flush=True); return None


def light_photo(new, old, strength, iz=None):
    n, o = (list(cv2.split(cv2.cvtColor(x, cv2.COLOR_RGB2YCrCb))) for x in (new, old))
    if iz is not None: n = scene.lift(n, o[0], iz, 0)
    y = light.keep(n[0], o[0], (o[2], o[1]), 0.0, strength) if strength else n[0]
    return cv2.cvtColor(cv2.merge([light.detail(y, o[0], 0.0), n[1], n[2]]), cv2.COLOR_YCrCb2RGB)


def faces_photo(new, old):
    h, w = new.shape[:2]; sw, sh = faces.small_size(w, h); d = None; new = np.array(new)
    try:
        d = faces.Finder(RUN); found = d.find(cv2.cvtColor(cv2.resize(old, (sw, sh), interpolation=cv2.INTER_AREA), cv2.COLOR_RGB2GRAY)) * np.array([w / sw, h / sh] * 2, np.float32)
    except (OSError, RuntimeError) as e:
        print(f"no face finder: {e}", file=sys.stderr, flush=True); return new
    finally:
        if d: d.close()
    for x, y, fw, fh in found.tolist():
        at = np.s_[int(max(0, y - fh)):int(y + fh * 2), int(max(0, x - fw)):int(x + fw * 2)]      # only this part, a big photo would need a lot of memory otherwise
        n, o = (list(cv2.split(cv2.cvtColor(i[at], cv2.COLOR_RGB2YCrCb))) for i in (new, old))
        faces.keep(n[0], o[0], n[1:], o[1:], (x + fw / 2 - at[1].start, y + fh / 2 - at[0].start, fw, fh, 1.0), 0.0)
        new[at] = cv2.cvtColor(cv2.merge(n), cv2.COLOR_YCrCb2RGB)
    return new


def overlay_of(greys, w, h, *finished):
    """The camera overlay on it, ready to be taken off and put back. None if there isn't one, or if anything is odd: then it's treated like the rest of the picture."""
    try:
        name, sure = overlay.find(greys, w, h); return overlay.Overlay(name, w, h, *finished) if name else None
    except (OSError, cv2.error, ValueError, IndexError) as e: print(f"overlay left alone: {type(e).__name__} {e}", file=sys.stderr, flush=True); return None


def moments(src, turn, secs):
    """A few pictures from all over the clip, brightness only."""
    q = open_safely(src); g = q.streams.video[0]; out = []
    try:
        for i in range(overlay.LOOKS):
            q.seek(int((g.start_time or 0) + secs * (i + 0.5) / overlay.LOOKS / g.time_base), stream=g)
            f = next(q.decode(g), None)
            if f is not None: out.append(np.ascontiguousarray(np.rot90(f.to_ndarray(format="gray"), turn)))
    except (av.error.FFmpegError, OSError): pass
    finally: q.close()
    return [x for x in out if x.shape == out[0].shape]


def photo(src, f, s):
    t = time.time()
    with open(src, "rb") as r: b = r.read(limits.MAX_PHOTO_BYTES + 1)
    # A PNG says how big it is in its first bytes, so a tiny file can't unfold into a giant picture.
    if len(b) < 60 or b[:8] != b"\x89PNG\r\n\x1a\n" or b[12:16] != b"IHDR": raise Bad("That isn't a QuestShade photo")
    w, h, bits, kind = struct.unpack(">IIBB", b[16:26])
    if bits != 8 or kind not in (2, 6) or min(w, h) < 64: raise Bad("That isn't a QuestShade photo")
    if max(w, h) > limits.MAX_PHOTO_SIDE or w * h > limits.MAX_PHOTO_PIXELS: raise Bad("The photo is too big")
    x = cv2.imdecode(np.frombuffer(b, np.uint8), cv2.IMREAD_COLOR)
    if x is None or x.shape != (h, w, 3): raise Bad("That photo is damaged")
    rgba = cv2.cvtColor(x, cv2.COLOR_BGR2RGBA); over = overlay_of([cv2.cvtColor(x, cv2.COLOR_BGR2GRAY)], w, h, w, h); had = over.off(rgba) if over else None; still = np.zeros((h, w, 2), np.float16); d = Dlss(w, h, s)
    try:
        def feed():
            try:
                for i in range(limits.PHOTO_STEPS): d.put(i, rgba, still, i == 0)
            except OSError: pass       # it stopped, take() below says why
        threading.Thread(target=feed, daemon=True).start()
        for i in range(limits.PHOTO_STEPS): out = d.take(i); say(at=round((i + 1) / (limits.PHOTO_STEPS + 1), 3))
    finally: d.close()
    done = np.frombuffer(out, np.uint8).reshape(h, w, 4)[..., :3]
    real = real_data(src, s); shot = real.shot(0) if real else None; iz = shot.iz if shot else None
    if iz is not None and real.turned: iz = np.ascontiguousarray(np.rot90(iz))
    done = light_photo(done, rgba[..., :3], s["calm"], iz)
    if s["colours"] > 0: done = tint_photo(done, rgba[..., :3], s["colours"])
    if s["faces"]: done = faces_photo(done, rgba[..., :3])
    if over: done = np.array(done); over.on(done, had)
    ok, png = cv2.imencode(".png", cv2.cvtColor(done, cv2.COLOR_RGB2BGR), [cv2.IMWRITE_PNG_COMPRESSION, 3])
    if not ok: raise RuntimeError("couldn't write the photo")
    f.write(png.tobytes())
    return dict(frames=1, w=w, h=h, seconds=0, took=round(time.time() - t, 1), lossless=True, overlay=over.name if over else None)


def encoder(out, w, h, rate, secs, s):
    """Lossless = the finished file has exactly the picture DLSS 5 made. H.265 can do that in a way headsets and phones still play, H.264 can't."""
    o = out.add_stream(os.environ.get("DLSS5_ENCODER", "hevc_nvenc"), rate=Fraction(round(rate * 1000), 1000)); x = o.codec_context
    o.width, o.height, o.pix_fmt = w, h, "yuv420p"; x.gop_size = max(1, round(rate * 2)); x.codec_tag = "hvc1"
    dots = w * h * float(rate); fits = s["room"] * 0.95 * 8 / max(1, secs); lossless = s["lossless"] and dots * secs * limits.LOSSLESS_BYTES <= s["room"]
    big = w * h > 1920 * 1088; level = "auto" if big else "5.1"       # 4K (only on a player's own PC) needs more than 5.1 when it's fast
    if lossless: x.options = {"preset": "p4", "tune": "lossless", "tier": "high", "level": level, "bf": "0"}
    else:
        x.bit_rate = int(min(fits, 150e6, max(30e6, dots * 1.8)) if s["lossless"] else min(fits, 110e6 if big else 60e6, max(16e6, dots * 0.7)))
        x.options = {"preset": "p5", "rc": "vbr", "tier": "high", "level": level, "bf": "0", "maxrate": str(min(TOP, int(x.bit_rate * (1.5 if secs < 120 else 1.2)))), "bufsize": str(min(TOP, x.bit_rate * 2))}
    return o, lossless


def video(src, dst, s):
    c = open_safely(src); v, secs = check(c); v.thread_type = "AUTO"
    sw, sh = v.codec_context.width, v.codec_context.height
    # Quest saves vertical videos lying on their side with a note to turn them. DLSS 5 has to see faces the right way up, so turn them for real.
    b = open_safely(src); first = next(b.decode(video=0), None); b.close()
    if first is None: raise Bad("There was no picture in that video")
    turn = round((first.rotation or 0) / 90) % 4
    iw, ih = (sh, sw) if turn % 2 else (sw, sh); w, h = bigger(iw, ih)
    # Quest marks its videos "limited range" but not which colour standard. Same choice in both directions, so nothing shifts.
    space = 1 if v.codec_context.colorspace in (1, 2) else v.codec_context.colorspace
    over = overlay_of(moments(src, turn, secs), iw, ih, w, h, 1 if space == 1 else 6)
    d = Dlss(iw, ih, s, (w, h), 1 if space == 1 else 6)              # takes a moment to start, so it starts now
    total = v.frames or max(1, int(secs * 30)); real = real_data(src, s); motion = Motion(w, h, real, turn)
    stop = threading.Event(); broke = []; cv2.setNumThreads(1)       # frames are shared out over the cores instead
    todo, sent, back = queue.Queue(THREADS + 2), queue.Queue(8), queue.Queue(4)

    def guard(fn):
        def run():
            try: fn()
            except Exception as e:
                broke.append(e); stop.set()
        threading.Thread(target=run, daemon=True).start()
    def put(q, x):
        while not stop.is_set():
            try: q.put(x, timeout=0.2); return
            except queue.Full: pass
        raise RuntimeError("stopped")
    def get(q):
        while not stop.is_set():
            try: return q.get(timeout=0.2)
            except queue.Empty: pass
        raise RuntimeError("stopped")

    def look():
        # its own way through the video, so it can be ahead of everything else
        q = open_safely(src); g = q.streams.video[0]; g.codec_context.thread_count = 2; g.thread_type = "AUTO"; last = None
        def grey(f, a, b):
            x = f.reformat(width=a, height=b, format="gray").to_ndarray(); return np.ascontiguousarray(np.rot90(x, turn))
        def go(a, b):
            nonlocal last
            try:
                for f in q.decode(g):
                    if f.pts is None or (last is not None and f.pts <= last): continue
                    last = f.pts; yield float(f.pts * g.time_base), lambda: grey(f, *((b, a) if turn % 2 else (a, b)))
            finally: q.close()
        return go
    ahead = faces.Ahead(RUN, look(), w, h) if s["faces"] else None

    def moment(pts): return round(float(pts * v.time_base) * 1e6)

    def finish(x, pts, had):
        both = np.frombuffer(x, np.uint8); n = w * h
        def cut(at): return [both[at:at + n].reshape(h, w), both[at + n:at + n * 5 // 4].reshape(h // 2, w // 2), both[at + n * 5 // 4:at + n * 3 // 2].reshape(h // 2, w // 2)]
        new = cut(0); shot = real.shot(moment(pts)) if real else None
        if shot and shot.iz is not None: new = scene.lift(new, cut(n * 3 // 2)[0], np.ascontiguousarray(np.rot90(shot.iz, turn)), 16)
        for one in ahead.at(float(pts * v.time_base)) if ahead else (): own = cut(n * 3 // 2); faces.keep(new[0], own[0], new[1:], own[1:], one, 16.0)
        if over: over.on(new, had)
        f = av.VideoFrame(w, h, "yuv420p")
        for p, a in zip(f.planes, new):
            if p.line_size != a.shape[1]: b = np.zeros((p.height, p.line_size), np.uint8); b[:, :a.shape[1]] = a; a = b
            p.update(np.ascontiguousarray(a))
        f.pts = pts; f.time_base = v.time_base
        return f

    def decode():
        before = None; n = 0; last = None
        with ThreadPoolExecutor(THREADS) as pool:
            for f in c.decode(v):
                if f.width != sw or f.height != sh: raise Bad("The picture changes size half way through")
                if f.pts is None or (last is not None and f.pts <= last): continue
                then, last = last, f.pts
                rgba = f.reformat(format="rgba", src_colorspace=space, dst_colorspace=space).to_ndarray()
                rgba = np.ascontiguousarray(np.rot90(rgba, turn) if turn else rgba); had = over.off(rgba) if over else None; now = motion.small(rgba)
                put(todo, (n, f.pts, rgba, had, pool.submit(motion.between, now, before, moment(f.pts), moment(then or 0))))
                before = now; n += 1
                if n > limits.MAX_FRAMES: raise Bad("The video is too long")
            put(todo, None)

    def feed():
        while (x := get(todo)) is not None:
            i, pts, rgba, had, fut = x; mv, cut = fut.result(); put(sent, (i, pts, had)); d.put(i, rgba, mv, cut)
        put(sent, None)

    def collect():
        with ThreadPoolExecutor(3) as pool:
            while (x := get(sent)) is not None:
                i, pts, had = x; put(back, pool.submit(finish, d.take(i), pts, had))
            put(back, None)

    out = av.open(dst, "w", format="mp4")
    try:
        o, lossless = encoder(out, w, h, v.average_rate or Fraction(30), secs, s); x = o.codec_context
        x.time_base = v.time_base; o.time_base = v.time_base
        x.colorspace = space; x.color_primaries = space; x.color_trc = space; x.color_range = 1
        # The sound is copied over untouched, never opened up.
        a = open_safely(src); ain = a.streams.audio[0] if a.streams.audio else None
        aout = out.add_stream_from_template(ain) if ain else None
        sound = a.demux(ain) if ain else iter(())
        held = next(sound, None)

        for step in (decode, feed, collect): guard(step)
        n = 0; t = time.time(); told = 0
        while (f := get(back)) is not None:
            f = f.result()
            for p in o.encode(f): out.mux(p)
            now = float(f.pts * v.time_base)
            while held is not None and (held.pts is None or float(held.pts * ain.time_base) <= now):
                if held.pts is not None: held.stream = aout; out.mux(held)
                held = next(sound, None)
            n += 1
            if time.time() - told > 0.5: told = time.time(); say(at=round(min(0.99, n / total), 3))
        for p in o.encode(None): out.mux(p)
        while held is not None:
            if held.pts is not None: held.stream = aout; out.mux(held)
            held = next(sound, None)
        if n == 0: raise Bad("There was no picture in that video")
        out.close(); a.close()
        if ahead and ahead.why: print(f"no face finder: {ahead.why}", file=sys.stderr, flush=True)
        return dict(frames=n, w=w, h=h, seconds=round(secs, 1), took=round(time.time() - t, 1), lossless=lossless, exact=round(100 * motion.exact / max(1, n - 1)), overlay=over.name if over else None)
    except RuntimeError:
        if broke: raise broke[0]
        raise
    finally:
        stop.set(); d.close()
        if ahead: ahead.stop = True


if __name__ == "__main__":
    try:
        polite(-1)
        WAITING = worker(not sys.argv[1].endswith(".png"))     # before anything of the video is opened, and it has no rights either once this returns
        asked = json.loads(sys.argv[3])      # server.py already put them through limits.settings, a second time would change them again
        if asked["faces"]: faces.early(RUN)
        lowrights.drop()   # from here on: no writing anywhere, except into the one file the server opened for us
        lowrights.lock()   # and no starting programs
        with os.fdopen(msvcrt.open_osfhandle(int(sys.argv[2]), os.O_BINARY | os.O_RDWR), "r+b") as f:
            r = (photo if sys.argv[1].endswith(".png") else video)(sys.argv[1], f, asked)
        say(done=True, **r)
    except Bad as e:
        say(error=str(e)); sys.exit(BROKEN)
    except av.error.InvalidDataError as e:
        print(f"{type(e).__name__}: {e}", file=sys.stderr, flush=True); say(error="That video is damaged"); sys.exit(BROKEN)
    except Exception as e:
        # the person only hears that it failed, the PC's own log gets the reason
        print(f"{type(e).__name__}: {e}", file=sys.stderr, flush=True); say(error="DLSS 5 couldn't do that one"); sys.exit(3)
