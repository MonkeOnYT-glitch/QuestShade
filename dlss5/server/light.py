"""Takes the ugly parts out of DLSS 5 and leaves its lighting alone. New light on arms and hands, shadows and the darker mood all stay. What goes: the glow it
draws around the outline of things, the dirt and stains it paints on clean sky and walls, the wet shine it puts on everything, the grey it turns dark skin and dark guns into, the veins and dust it makes up, and the dimming of white text and lamps.

Worked out at half size, as "how much brighter did this get" with the clip's own picture as the guide, so it knows where things end."""
import cv2
import numpy as np

SMALL = 480                      # the soft part is worked out with the picture this many dots wide
UP_DARK, UP, DOWN = 0.34, 0.8, 1.2       # broad light: a dark / a normal surface gets brighter up to about this much, any surface darker (natural log: 0.7 = twice as bright)
FINE = 0.45                      # fine light and dark on top of that: lines, dents
SHINE = 0.35                     # of the small bright spots only this much stays: it makes everything look wet or polished
DOWN_SKY, MADE_UP = 0.25, 0.85     # smooth bright things (sky) only get this much darker, and this much of the fine detail it adds to anything smooth goes: there was nothing there
OVER = 0.45                      # nothing ends up this much brighter than everything around it was: that is a glowing outline
LOOSE = 7.0                      # added to every brightness, so almost black dots don't count as huge changes
_LOG = np.log(np.arange(256, dtype=np.float32) + LOOSE)


def _soft(x, a):
    """Small changes go through as they are, big ones flatten out towards a."""
    t = x / a; t *= t; t += 1; return x / np.sqrt(t, out=t)


def _step(d, a, b):
    d = np.clip((d - a) / (b - a), 0, 1); return d * d * (3 - 2 * d)


def keep(ny, oy, oc, low, strength=1.0):
    """The new brightness. ny, oy: brightness (DLSS 5's and the clip's own), oc: the clip's two colours, low: the value of black. strength > 1 lets more through, < 1 less."""
    H, W = oy.shape; hw, hh = W // 2, H // 2; z = min(1.0, SMALL / max(W, H)); size = (max(8, round(W * z)), max(8, round(H * z)))
    down = lambda a, s: cv2.resize(a, s, interpolation=cv2.INTER_AREA); full = lambda a: cv2.resize(a, (hw, hh), interpolation=cv2.INTER_LINEAR)
    lut = _LOG if low == 0 else np.concatenate([np.full(int(low), _LOG[0]), _LOG[:256 - int(low)]])
    oh = down(oy, (hw, hh)); o, d = cv2.LUT(oh, lut), cv2.LUT(down(ny, (hw, hh)), lut); d -= o
    I, r = down(o, size), down(d, size)
    # guided filter: the change as a straight line of the clip's brightness in every neighbourhood
    k = max(3, round(max(size) / 40)) | 1; box = lambda a: cv2.blur(a, (k, k)); mi, mr = box(I), box(r)
    a = (box(I * r) - mi * mr) / (box(I * I) - mi * mi + 0.02); b = mr - a * mi
    base = full(box(a)) * o + full(box(b)); fine = d - base
    five = np.ones((5, 5), np.uint8); high = cv2.dilate(I, five); span = high - cv2.erode(I, five)
    clean = full(cv2.GaussianBlur(1 - _step(span, 0.05, 0.22), (0, 0), 1.5)); sky = clean * _step(o, _LOG[90], _LOG[170])
    wild = _step(base, 0.25, 0.8)        # where it wanted far more light it also made things up: wrinkles, veins, dust
    up = (UP_DARK + (UP - UP_DARK) * _step(o, _LOG[35], _LOG[110])) * strength
    base = np.where(base > 0, _soft(base, up), _soft(base, (DOWN + (DOWN_SKY - DOWN) * sky) * strength))
    rim = full(cv2.GaussianBlur(_step(span, 0.2, 0.6), (0, 0), 1.5))      # right next to the outline of something
    fine = _soft(fine, FINE * strength) * (1 - 0.75 * wild) * (1 - MADE_UP * clean); fine *= np.where(fine > 0, SHINE * (1 - 0.8 * rim), 1); want = base + fine
    most = np.maximum(full(cv2.GaussianBlur(high, (0, 0), 1.5)) - o, 0) + OVER * strength * (1 - 0.9 * rim)
    want = np.where(want > 0, _soft(want, most), want)
    gain = np.exp(want - d); gain = cv2.resize(gain, (W, H), interpolation=cv2.INTER_LINEAR)
    out = cv2.multiply(ny, gain, dtype=cv2.CV_32F); lift = LOOSE - low        # (n + lift) * gain - lift
    if lift: out += cv2.addWeighted(gain, lift, gain, 0, -lift)
    out = cv2.convertScaleAbs(cv2.max(out, float(low)))
    if low: out = cv2.min(out, 235)
    # What shines keeps its shine: lamps, white text, bright logos. The brightest of red, green and blue decides, or yellow and red wouldn't count.
    cb, cr = (x if x.shape == (hh, hw) else down(x, (hw, hh)) for x in oc)
    top = cv2.max(cv2.addWeighted(cr, 1.5, oh, 1, -192, dtype=cv2.CV_32F), cv2.addWeighted(cb, 1.8, oh, 1, -230.4, dtype=cv2.CV_32F)); top = cv2.max(top, oh.astype(np.float32))
    if float(top.max()) > 200:
        m = cv2.resize(cv2.convertScaleAbs(_step(top, 200, 235), alpha=255), (W, H), interpolation=cv2.INTER_LINEAR); out = cv2.add(out, cv2.multiply(cv2.subtract(oy, out), m, scale=1 / 255))
    return out


NOISE, GRAIN, MOST = 0.016, 2.0, 0.6     # weaker than NOISE is only the recording's own noise and isn't brought back, in dark places GRAIN more of it. Nothing changes more than MOST (natural log)


def detail(ny, oy, low):
    """DLSS 5 wipes out fine detail: on the strong looks only half of the clip's own is left. In every small neighbourhood this looks how much of the clip's own lines, cloth,
    scratches and letters is still in the new brightness, and adds what is missing. The new light stays."""
    H, W = oy.shape; w, h = W // 2, H // 2; lut = np.log(np.maximum(np.arange(256, dtype=np.float32) - low, 0) + LOOSE); n, o = cv2.LUT(ny, lut), cv2.LUT(oy, lut)
    down = lambda a: cv2.resize(a, (w, h), interpolation=cv2.INTER_AREA); up = lambda a: cv2.resize(a, (W, H), interpolation=cv2.INTER_LINEAR)
    soft = lambda a: cv2.GaussianBlur(a, (7, 7), 1.5); near = lambda a: cv2.GaussianBlur(a, (13, 13), 2.5)
    nh, oh = down(n), down(o); grain = (NOISE + GRAIN * (LOOSE * np.exp(-oh)) ** 2) ** 2; lost = lambda oo, no: np.clip(1 - near(no) / (near(oo) + 1e-7), 0, 1) * near(oo) / (near(oo) + grain)
    o -= up(oh); fine = n - up(nh); nh -= soft(nh); oh -= soft(oh)        # two sizes of detail: 1 to 2 dots, 2 to 6 dots
    add = up(lost(down(o * o), down(fine * o))) * o + up(lost(oh * oh, nh * oh) * oh)
    return np.clip(np.exp(n + _soft(add, MOST)) - LOOSE + low + 0.5, low, 235 if low else 255).astype(np.uint8)


DEEP, CALM = 1.22, 0.86      # film: how much deeper the middle gets (1 = not at all), and how much of the colour stays (skin keeps more)


def film(y, cb, cr, low, much, mean=None):
    """The light and colours of the picture this look was made after: deep and soft. White stays white and colours stay colours: dimming everything only looked grey. Changes y, cb and cr in place. mean: how bright
    the clip is around now (0 to 1). A dark room isn't made any darker."""
    x = np.clip((np.arange(256, dtype=np.float32) - low) / (219 if low else 255), 0, 1); d = much * float(_step(mean, 0.12, 0.42))
    f = x + (x ** DEEP - x) * d
    y[:] = cv2.LUT(y, np.clip(f * (219 if low else 255) + low + 0.5, 0, 255).astype(np.uint8))


def _camera():
    """For every pair of the two colours: what a camera would have made of it, and how much darker it gets. Games paint grass and sky in colours no lens ever saw."""
    cb, cr = np.meshgrid(np.arange(256, dtype=np.float32) - 128, np.arange(256, dtype=np.float32) - 128, indexing="ij"); m = np.hypot(cb, cr) + 1e-3
    hue = np.degrees(np.arctan2(cr, cb)) % 360           # skin and wood 110 to 160, red 100, grass 200 to 235, cyan 270 to 320, blue 320 to 360
    near = lambda at, wide: np.exp(-0.5 * (((hue - at + 180) % 360 - 180) / wide) ** 2)
    grass, sky = near(217, 24), np.maximum(near(300, 28), near(340, 20))
    most = 58 - 36 * grass - 10 * sky                     # no colour gets stronger than about this
    k = (1 + (m / most) ** 4) ** -0.25; over = 1 - k; b, r = cb * k, cr * k
    b += sky * 0.1 * np.abs(r); r += grass * 0.45 * np.abs(r) + sky * 0.36 * np.abs(r)      # grass leans to olive, the sky from cyan to blue
    b -= 0.32 * near(88, 17) * np.minimum(m, 24) * np.clip((m - 3) / 5, 0, 1)      # skin in coloured light goes back from pink to skin
    stay = CALM + (0.94 - CALM) * near(122, 26) + (1.05 - CALM) * sky * (1 - np.clip((m - 40) / 25, 0, 1)); b *= stay; r *= stay; b -= 0.6; r += 0.4      # a touch warm
    return (b + 128).reshape(-1), (r + 128).reshape(-1), (1 - (0.42 * grass + 0.04 * sky) * over).astype(np.float32).reshape(-1), (grass * np.clip((m - 6) / 10, 0, 1)).astype(np.float32).reshape(-1)


_CAM = None


def _times(y, g, low):
    """Brightness times g (small, soft), in place. Black stays black."""
    H, W = y.shape; g = cv2.resize(g, (W, H), interpolation=cv2.INTER_LINEAR) if g.shape != y.shape else g
    v = cv2.multiply(y, g, dtype=cv2.CV_32F)
    if low: cv2.scaleAdd(g, -float(low), v, dst=v); v += low
    y[:] = cv2.convertScaleAbs(cv2.max(v, float(low)))


LIGHT_UP, LIGHT_DOWN, OWN = 0.06, 0.7, 0.3        # on skin: this much brighter / darker at most (natural log), and this much of the clip's own picture mixed back in


def tone(y, cb, cr, own, low):
    """People in the light they stood in, changes y, cb and cr in place. The skin DLSS 5 makes is what looks real, the bright studio light it puts on every face is what looks
    like AI. So its skin stays and the extra light goes: on average a face is no brighter than in the clip, darker sides may get darker.
    The darker the skin in the clip, the more of its own colour stays: with all of that light brown hands came back white."""
    oy, ob, or_ = own; H, W = y.shape; h, w = cb.shape; sw, sh = max(8, w // 3), max(8, h // 3)
    down = lambda a: cv2.resize(a, (sw, sh), interpolation=cv2.INTER_AREA).astype(np.float32); up = lambda a, s: cv2.resize(a, s, interpolation=cv2.INTER_LINEAR)
    n, o, b, r = down(y) - low, down(oy) - low, down(ob) - 128, down(or_) - 128; m = np.hypot(b, r)
    is_skin = _step(r, 5, 11) * _step(-b, 0, 5) * (1 - _step(-b - r * 1.25, 0, 10)) * (1 - _step(m, 62, 80)) * _step(o, 14, 28)
    nb, nr = down(cb) - 128, down(cr) - 128            # a face in coloured light doesn't look like skin in the clip, but DLSS 5 knew what it was
    is_skin = np.maximum(is_skin, _step(nr, 6, 12) * _step(-nb, 1, 6) * (1 - _step(np.hypot(nb, nr), 45, 60)) * _step(r, 2, 6) * (1 - _step(np.abs(b), 14, 24)) * _step(o, 20, 34) * _step(np.log(n + LOOSE) - np.log(o + LOOSE), 0.1, 0.35))
    if not is_skin.any(): return
    brown = is_skin * (1 - _step(o, 95, 145)) * _step(m / (o + 8), 0.19, 0.29)
    size = max(1.0, sw * 0.013); near = lambda a: cv2.GaussianBlur(a, (0, 0), size); full = near(is_skin) + 1e-3; dark = near(brown) / full
    hole = np.ones((max(3, round(sw * 0.03)) | 1,) * 2, np.uint8); face = cv2.GaussianBlur(cv2.morphologyEx(is_skin, cv2.MORPH_CLOSE, hole), (0, 0), max(0.8, sw * 0.0025))    # eyes, brows and lips too
    d = near((np.log(n + LOOSE) - np.log(o + LOOSE)) * is_skin) / full; most = LIGHT_UP * (1 - 0.8 * dark) + 1e-3
    now = np.where(d > 0, _soft(d, most), _soft(d, LIGHT_DOWN)); g = np.exp(now); less = np.exp(now - d)
    k = up(face, (W, H)); mine = cv2.multiply(cv2.subtract(oy, low, dtype=cv2.CV_32F), up(g * OWN, (W, H))); mine += cv2.multiply(cv2.subtract(y, low, dtype=cv2.CV_32F), up(less * (1 - OWN), (W, H))); mine += low
    mine -= y; mine *= k; mine += y; mine += 0.5; y[:] = np.clip(mine, low, 235 if low else 255, out=mine)
    k = up(face * (0.35 + 0.55 * dark), (w, h)); gc = up(np.sqrt(g), (w, h)); fade = up(1 + (np.sqrt(less) - 1) * face, (w, h))
    for a, q in ((cb, ob), (cr, or_)): v = cv2.multiply(cv2.subtract(a, 128, dtype=cv2.CV_32F), fade); t = cv2.multiply(cv2.subtract(q, 128, dtype=cv2.CV_32F), gc); t -= v; t *= k; v += t; v += 128.5; a[:] = np.clip(v, low, 255 - low, out=v)


def camera(y, cb, cr, low, much):
    """Changes brightness y and the two colours (same size or half) in place."""
    global _CAM
    if _CAM is None: _CAM = _camera()
    tob, tor, dark, green = _CAM; at = cb.astype(np.uint16) << 8 | cr; few = at[::8, ::8]; k = y.shape[0] // cb.shape[0]; lit = y[::8 * k, ::8 * k] > low + 40
    much *= 1 - _step(float((green[few] * lit).sum() / max(lit.sum(), few.size * 0.02)), 0.78, 0.9)       # all of it green = night vision, that has to stay green
    if much <= 0.01: return
    own = np.arange(65536); own = (own >> 8, own & 255)          # the tables for this frame, so every dot is only looked up
    for a, to, o in ((cb, tob, own[0]), (cr, tor, own[1])): a[:] = np.clip(o + (to - o) * much + 0.5, low, 255 - low).astype(np.uint8).take(at)
    _times(y, (1 + (dark - 1) * much).astype(np.float32).take(at), low)
