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
