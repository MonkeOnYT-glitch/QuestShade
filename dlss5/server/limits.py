"""What the server accepts. Every number a headset sends goes through here."""
MAX_SECONDS = 30 * 60
MAX_FRAMES = MAX_SECONDS * 61
MAX_PIXELS = 1920 * 1088
MAX_BYTES = 4_000_000_000
PIECE = 4_000_000
MAX_PHOTO_SIDE, MAX_PHOTO_PIXELS, MAX_PHOTO_BYTES = 4096, 4096 * 2304, 60_000_000
PHOTO_STEPS = 40                 # a photo goes in this many times, DLSS 5 builds its picture up over a few frames
LOSSLESS_BYTES = 0.55            # what a lossless video costs per dot, about
BIGGEST = 3_600_000_000          # a finished video never gets bigger than this. Lossless ones that would are saved at the best quality that fits instead

LOOKS = {  # style, strength (does nothing above 1), light, detail, skin (only Realistic, Strong and Extreme have it)
    "Normal": (0, 1.00, 1.00, 1.00, 1.0),      # the natural one: see NORMAL below
    "Faithful": (0, 0.70, 0.75, 0.75, 1.0), "Natural": (1, 1.00, 1.00, 1.00, 1.0),
    "Strong": (2, 1.00, 1.40, 1.50, 1.0), "Extreme": (2, 1.00, 2.00, 2.00, 1.5),
    "Realistic": (2, 0.70, 0.90, 0.40, 0.8),   # real life: the lighting of the strong ones, but soft. Little detail, that's what makes wrinkles and a sharpened look
}
NORMAL = (0.55, 0.85)            # of all light and detail only about this much gets through, and at least this much of the clip's own colours stays
REALISTIC = (1.0, 1.3, 1.0, 1.0)     # strength, light, detail, skin: what the numbers in LOOKS (the headset sends those) really stand for
USUAL, PASSES, COLOURS = "Strong", 2, 0.7    # colours: how much of the clip's own colours stay, DLSS 5 likes to wash them out


def _num(d, key, usual, low, high):
    v = d.get(key, usual)
    if isinstance(v, bool) or not isinstance(v, (int, float)) or v != v: return usual
    return min(high, max(low, v))


def settings(d):
    d = d if isinstance(d, dict) else {}
    look = d.get("look"); look = look if look in LOOKS else USUAL
    style, i, l, e, k = LOOKS[look]
    # Dark things stay dark and bright ones bright (light.py). The stronger the light somebody picks, the more it may change. Off for who wants all of DLSS 5: "Keep my colours" at 0.
    l, c = float(_num(d, "light", l, 0, 3)), float(_num(d, "colours", COLOURS, 0, 1)); calm = max(1.0, l) if c > 0 else 0.0
    if look == "Normal" and c > 0: calm, c = max(0.2, NORMAL[0] * l), max(c, NORMAL[1])
    i, e, k = float(_num(d, "intensity", i, 0, 1)), float(_num(d, "detail", e, 0, 3)), float(_num(d, "skin", k, 0, 3)); camera = 0.0
    if look == "Realistic":
        # Not the game's colours but a camera's (light.py): "Keep my colours" at its usual 0.7 or lower = all of that, at 1 = none of it and the clip's own colours.
        # All of DLSS 5 (calm 0), then light.tone takes its studio light off faces and light.film makes the picture dim, soft and nearly grey.
        calm = 0.0; camera = min(1.0, (1 - c) / 0.3); c = 1 - camera
        i, l, e, k = (min(top, x * r / u) for x, r, u, top in zip((i, l, e, k), REALISTIC, LOOKS[look][1:], (1.0, 3.0, 3.0, 3.0)))
    return dict(camera=camera, calm=calm, look=look, style=style, lossless=d.get("lossless") is not False, passes=int(_num(d, "passes", PASSES, 1, 3)), intensity=i,
                light=l, detail=e, skin=k, colours=c, faces=d.get("faces") is True,       # faces keep the game's own light, only for who asks
                room=int(_num(d, "room", BIGGEST, 50_000_000, BIGGEST)))     # how big a file the headset has space for
