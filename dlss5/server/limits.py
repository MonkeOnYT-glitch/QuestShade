"""What the server accepts. Every number a headset sends goes through here."""
MAX_SECONDS = 30 * 60
MAX_FRAMES = MAX_SECONDS * 61
MAX_SIDE, MAX_PIXELS = 1920, 1920 * 1088     # (on the player's own PC up to 4K, see pc/local.py)
MAX_BYTES = 4_000_000_000
PIECE, BIG_PIECE = 4_000_000, 8_000_000
MAX_PHOTO_SIDE, MAX_PHOTO_PIXELS, MAX_PHOTO_BYTES = 4096, 4096 * 2304, 60_000_000
PHOTO_STEPS = 40                 # a photo goes in this many times, DLSS 5 builds its picture up over a few frames
LOSSLESS_BYTES = 0.55            # what a lossless video costs per dot, about
BIGGEST = 3_600_000_000          # a finished video never gets bigger than this. Lossless ones that would are saved at the best quality that fits instead

LOOKS = {  # style, strength (does nothing above 1), light, detail, skin (only Strong and Extreme have it)
    "Normal": (0, 1.00, 1.00, 1.00, 1.0),      # the natural one: see NORMAL below
    "Faithful": (0, 0.70, 0.75, 0.75, 1.0), "Natural": (1, 1.00, 1.00, 1.00, 1.0),
    "Strong": (2, 1.00, 1.40, 1.50, 1.0), "Extreme": (2, 1.00, 2.00, 2.00, 1.5),
    "Realistic": (1, 0.70, 0.90, 0.40, 0.8),   # the user's own RenoDX settings from BONELAB on PC: style Natural, everything at full, no mask, one pass. See REALISTIC
}
NORMAL, NORMAL_LIGHT = 0.5, 9.0   # how much of the clip's own colours stay with "Keep my colours" at its usual 0.7, and how much light gets through the guard (0.55 until Dec 26: nobody saw a difference). The guard only takes the grey shine off dark skin now
REALISTIC = (1.0, 1.0, 1.0, 1.0)     # strength, light, detail, skin: what the numbers in LOOKS (the headset sends those) really stand for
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
    l, c = float(_num(d, "light", l, 0, 3)), float(_num(d, "colours", COLOURS, 0, 1)); calm = max(1.0, l) if c > 0 else 0.0; passes = int(_num(d, "passes", PASSES, 1, 3))
    if look == "Normal" and c > 0: calm = max(0.2, NORMAL_LIGHT * l); c = c * NORMAL / COLOURS if c <= COLOURS else NORMAL + (c - COLOURS) * (1 - NORMAL) / (1 - COLOURS)
    i, e, k = float(_num(d, "intensity", i, 0, 1)), float(_num(d, "detail", e, 0, 3)), float(_num(d, "skin", k, 0, 3))
    if look == "Realistic":
        # DLSS 5 and nothing else: no guard, no colour work. "Keep my colours" only does something above its usual 0.7.
        # The headset's usual 2 passes are 1 here and 3 are 2: a second one makes faces old.
        calm = 0.0; passes = max(1, passes - 1); c = max(0.0, (c - COLOURS) / (1 - COLOURS))
        i, l, e, k = (min(top, x * r / u) for x, r, u, top in zip((i, l, e, k), REALISTIC, LOOKS[look][1:], (1.0, 3.0, 3.0, 3.0)))
    return dict(calm=calm, look=look, style=style, lossless=d.get("lossless") is not False, passes=passes, intensity=i,
                light=l, detail=e, skin=k, colours=c, faces=d.get("faces") is True,       # faces keep the game's own light, only for who asks
                room=int(_num(d, "room", BIGGEST, 50_000_000, BIGGEST)),     # how big a file the headset has space for
                scene=int(_num(d, "scene", 0, 0, 2_000_000_000)))            # so many bytes at the end of the file are its 3D data (scene.py)
