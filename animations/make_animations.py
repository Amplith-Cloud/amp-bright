"""Draws the ready-made lid animations that ship with Amplithian Control: the twelve zodiac signs,
Happy New Year fireworks, and Mountain Climb with the Taurus sign.

    python make_animations.py [name ...]      needs Pillow; writes <name>/project.json beside this file

The app carries these files inside it (Library > Add ready-made)."""
import base64, json, math, os, random, sys
from PIL import Image, ImageDraw, ImageFilter

# ------------------------------------------------------------- the lid
FPS, S = 20, 2                       # S = canvas pixels per lid unit
PX, PY, W, H = 9.25, 12.825, 640, 450
M = PY / 2 / PX                      # slope of the band itself
OFF = 10                             # canvas margin
CELLS = []                           # where each of the 810 LEDs sits, in the order frames are stored
for _k in range(15):
    for _i in range(_k, 68 - _k):
        _c = _i - _k; _r = (_i + _k - (_c & 1)) >> 1
        CELLS.append((_c * PX, (_r + .5 * (_c & 1)) * PY))

def ease(t): t = min(1, max(0, t)); return t * t * (3 - 2 * t)
def canvas(): return Image.new("L", (W * S, H * S), 0)
def pt(p): return ((p[0] + OFF) * S, (p[1] + OFF) * S)

def line(d, pts, w, v):
    q = [pt(p) for p in pts]; d.line(q, fill=v, width=round(w * S), joint="curve"); r = w * S / 2
    for x, y in q: d.ellipse((x - r, y - r, x + r, y + r), fill=v)
def disc(d, p, r, v): x, y = pt(p); r *= S; d.ellipse((x - r, y - r, x + r, y + r), fill=v)
def poly(d, pts, v): d.polygon([pt(p) for p in pts], fill=v)

def level(v): return max(3, round(255 * (v / 255) ** 1.9)) if v >= 1 else 0   # low levels look far brighter on the lid

def sample(im, gain=1.45, cut=26):
    """Average the picture over each LED's cell, then harden the edges."""
    b = im.filter(ImageFilter.BoxBlur((4.5 * S, 5.5 * S))).load()
    return bytearray(level(min(255, max(0, (b[round((x + OFF) * S), round((y + OFF) * S)] - cut) * gain))) for x, y in CELLS)

# ------------------------------------------------------------- the twelve signs, as pen strokes
def arc(cx, cy, rx, ry, a, b):
    """Degrees, clockwise from the right as seen on the lid (y grows downwards)."""
    n = max(4, round(abs(b - a) / 10))
    return [(cx + rx * math.cos(math.radians(a + (b - a) * i / n)), cy + ry * math.sin(math.radians(a + (b - a) * i / n))) for i in range(n + 1)]

SIGNS = {   # roughly -1..1 each way; strokes are drawn in this order
    "aries": [[(0, 1)] + [(0, -.1)] + arc(-.42, -.45, .42, .5, 0, -215), [(0, -.1)] + arc(.42, -.45, .42, .5, 180, 395)],
    "taurus": [arc(0, -1.0, .82, .86, 180, 0), arc(0, .42, .56, .56, -90, 270)],
    "gemini": [arc(0, -1.35, 1.0, .6, 150, 30), [(-.38, -.78), (-.38, .78)], [(.38, -.78), (.38, .78)], arc(0, 1.35, 1.0, .6, 210, 330)],
    "cancer": [arc(-.55, -.28, .34, .34, 0, 360), arc(.02, -.2, .95, .72, 190, 335), arc(.55, .28, .34, .34, 180, 540), arc(-.02, .2, .95, .72, 10, 155)],
    "leo": [arc(-.55, .3, .32, .32, -60, 300) + arc(.05, -.5, .52, .48, 155, 370) + [(.4, .1), (.3, .6)] + arc(.58, .62, .28, .34, 180, 30)],
    "virgo": [[(-1, -.8), (-.8, -.6), (-.8, .6)], arc(-.53, -.55, .27, .3, 180, 360) + [(-.26, .6)], arc(.01, -.55, .27, .3, 180, 360) + [(.28, .55), (.45, .85), (.8, 1)],
              [(.28, -.3)] + arc(.6, -.15, .32, .4, -130, 60) + [(.5, .45), (.05, .95)]],
    "libra": [[(-.95, .75), (.95, .75)], [(-.95, .25), (-.35, .25)] + arc(0, -.25, .55, .55, 130, 410) + [(.35, .25), (.95, .25)]],
    "scorpio": [[(-1, -.8), (-.8, -.6), (-.8, .6)], arc(-.53, -.55, .27, .3, 180, 360) + [(-.26, .6)], arc(.01, -.55, .27, .3, 180, 360) + [(.28, .5), (.42, .8), (.95, .8)],
                [(.68, .5), (1, .8), (.68, 1.1)]],
    "sagittarius": [[(-.95, .95), (.85, -.85)], [(-.1, -.88), (.88, -.88), (.88, .1)], [(-.85, -.1), (.1, .85)]],
    "capricorn": [[(-1.05, -.85), (-.8, -.6), (-.8, .3)], arc(-.4, -.5, .4, .4, 180, 360) + [(0, .45)] + arc(-.35, .5, .35, .45, 0, 100), arc(.42, .3, .42, .4, 180, 540)],
    "aquarius": [[(-1, -.15), (-.6, -.65), (-.25, -.15), (.15, -.65), (.5, -.15), (.95, -.65)], [(-1, .65), (-.6, .15), (-.25, .65), (.15, .15), (.5, .65), (.95, .15)]],
    "pisces": [arc(-1.25, 0, .8, 1.15, -62, 62), arc(1.25, 0, .8, 1.15, 242, 118), [(-.8, 0), (.8, 0)]],
}

def glyph(d, name, cx, size, w, v=255, part=1.0, dy=0.0, tip=False):
    """A sign centred on the band at x = cx; `part` of its length drawn so far."""
    strokes = [[(cx + x * size, M * cx + 96 + dy + y * size) for x, y in s] for s in SIGNS[name]]
    total = sum(math.dist(a, b) for s in strokes for a, b in zip(s, s[1:])); left = total * part
    for s in strokes:
        done = [s[0]]
        for a, b in zip(s, s[1:]):
            n = math.dist(a, b)
            if left <= 0: break
            k = min(1, left / n) if n else 1
            done.append((a[0] + (b[0] - a[0]) * k, a[1] + (b[1] - a[1]) * k)); left -= n
        if len(done) > 1: line(d, done, w, v)
        if left <= 0:
            if tip and len(done) > 1: disc(d, done[-1], w, 255)
            break

def zodiac(name):
    """The sign holds, fades, and is drawn again by a moving light, among twinkling stars."""
    n, hold, fade, gap = 100, 44, 12, 4
    rnd = random.Random(name); cx = 205
    far = [i for i, (x, y) in enumerate(CELLS) if math.hypot(x - cx, y - (M * cx + 96)) > 100]
    stars, near = [], set()
    while len(stars) < 24:
        i = rnd.choice(far)
        if all(math.dist(CELLS[i], CELLS[j]) > 24 for j in near): near.add(i); stars.append((i, rnd.random(), rnd.choice((1, 2)), rnd.uniform(120, 215)))
    out = []
    for f in range(n):
        im = canvas(); d = ImageDraw.Draw(im)
        if f < hold: glyph(d, name, cx, 62, 11, round(228 + 27 * math.cos(f / hold * 4 * math.pi)))
        elif f < hold + fade: glyph(d, name, cx, 62, 11, round(255 * (1 - ease((f - hold + 1) / fade))))
        elif f >= hold + fade + gap: glyph(d, name, cx, 62, 11, 255, (f - hold - fade - gap + 1) / (n - hold - fade - gap), tip=True)
        b = sample(im)
        for i, ph, turns, top in stars: b[i] = level(top * max(0, math.sin(2 * math.pi * (ph + turns * f / n))) ** 2)
        out.append(b)
    return out

# ------------------------------------------------------------- Happy New Year
LETTERS = {"H": [[(0, 0), (0, 2)], [(1, 0), (1, 2)], [(0, 1), (1, 1)]], "A": [[(0, 2), (0, .6), (.5, 0), (1, .6), (1, 2)], [(0, 1.25), (1, 1.25)]],
    "P": [[(0, 2), (0, 0), (.7, 0), (1, .3), (1, .8), (.7, 1.1), (0, 1.1)]], "Y": [[(0, 0), (.5, .9), (1, 0)], [(.5, .9), (.5, 2)]],
    "N": [[(0, 2), (0, 0), (1, 2), (1, 0)]], "E": [[(1, 0), (0, 0), (0, 2), (1, 2)], [(0, 1), (.8, 1)]], "W": [[(0, 0), (.15, 2), (.5, 1), (.85, 2), (1, 0)]],
    "R": [[(0, 2), (0, 0), (.7, 0), (1, .3), (1, .7), (.7, 1), (0, 1)], [(.5, 1), (1, 2)]]}

def word(d, text, v, cx=200, step=74, lw=46, lh=46):
    """Upright letters, stepping down along the band."""
    for n, ch in enumerate(text):
        x = cx + (n - (len(text) - 1) / 2) * step; y = M * x + 96
        for s in LETTERS[ch]: line(d, [(x + (a - .5) * lw, y + (b - 1) * lh) for a, b in s], 11, v)

def burst(d, t, x, dy, R, n, seed, life=1.7):
    """A shell opening at band position x, `dy` below its middle line; t in seconds since it broke."""
    if not 0 <= t < life: return
    rnd = random.Random(seed); cy = M * x + 96 + dy
    if t < .15: disc(d, (x, cy), 34 * (1 - t / .2), 255)
    for i in range(n):
        a = 2 * math.pi * (i + rnd.uniform(-.2, .2)) / n; far = R * rnd.uniform(.82, 1.05)
        for ring, late in ((1, 0), (.5, .1)):
            at = lambda u: (x + far * ring * (1 - math.exp(-3.2 * u)) * math.cos(a), cy + far * ring * (1 - math.exp(-3.2 * u)) * math.sin(a) + 26 * u * u)
            v = 255 * (1 - ease((t + late - .45) / (life - .45))) * (1 if t < .6 else rnd.uniform(.55, 1))
            line(d, [at(max(0, t - .2)), at(t)], 10, round(v))

def rocket(d, t, a, b, up):
    """From a to b in `up` seconds, trailing sparks."""
    if not 0 <= t < up: return
    at = lambda u: (a[0] + (b[0] - a[0]) * u, a[1] + (b[1] - a[1]) * u)
    k = 1 - (1 - t / up) ** 1.6
    for j in range(6, 0, -1): line(d, [at(max(0, k - .06 * j)), at(max(0, k - .06 * (j - 1)))], 9, 250 - 25 * j)
    disc(d, at(k), 9, 255)

SHOTS = [   # launch time, rise, from, band x, below the middle line, size, sparks
    (3.9, 1.0, (590, 425), 300, -6, 130, 14), (4.5, .7, (110, 290), 100, -8, 115, 12), (5.3, .7, (350, 445), 385, -30, 110, 12),
    (6.3, .8, (200, 350), 200, 0, 150, 16), (6.45, .7, (60, 250), 50, 0, 100, 10), (6.55, .7, (350, 445), 350, -10, 120, 12)]

def new_year():
    out = []
    for f in range(round(8.8 * FPS)):
        t = f / FPS; im = canvas(); d = ImageDraw.Draw(im)
        for text, a, b in (("HAPPY", -.4, 1.2), ("NEW", 1.3, 2.4), ("YEAR", 2.5, 3.9)):
            if a <= t < b: word(d, text, round(255 * ease((t - a + .05) / .2) * ease((b - t) / .2)))
        if t > 8.4: word(d, "HAPPY", round(255 * ease((t - 8.4 + .05) / .3)))           # back to the first frame
        for i, (t0, up, a, x, dy, R, n) in enumerate(SHOTS):
            rocket(d, t - t0, a, (x, M * x + 96 + dy), up)
            burst(d, t - t0 - up, x, dy, R, n, i)
        out.append(sample(im))
    return out

# ------------------------------------------------------------- the mountain
SUMMIT, STEP = 215, 96
def ground(x):
    """Height of the ground at world x (y grows downwards)."""
    if x < 185: return M * 185 + 158 + (185 - x) * .95      # far side falls away
    if x < 275: return M * 185 + 158 - 2 * math.sin((x - 185) / 90 * math.pi)
    u = (x - 275) / STEP; n = math.floor(u); f = u - n
    y0 = M * 185 + 158 + n * STEP * M
    return y0 + STEP * M * (ease(f / .45) * .85 + f * .15)  # riser, then ledge

def mountain(d, cam, v=92):
    xs = range(-20, 680, 4)
    top = [(x, ground(x + cam) - M * cam) for x in xs]
    poly(d, top + [(680, 700), (-20, 700)], 42)
    line(d, [(x, y + 5) for x, y in top], 9, v)

# ------------------------------------------------------------- the climber
THIGH = SHIN = 25
STRIDE = 42
def ik(a, b, l1, l2, side):
    dx, dy = b[0] - a[0], b[1] - a[1]; D = max(1e-3, min(math.hypot(dx, dy), l1 + l2 - .1))
    t = math.atan2(dy, dx); c = math.acos(max(-1, min(1, (l1 * l1 + D * D - l2 * l2) / (2 * l1 * D))))
    return a[0] + l1 * math.cos(t + side * c), a[1] + l1 * math.sin(t + side * c)

def foot(x, phase):
    """A foot stays planted, then swings two strides ahead (towards -x)."""
    s = (START - x) / STRIDE + phase; n = math.floor(s / 2); f = s / 2 - n
    a = START - (n * 2 - phase + .5) * STRIDE; b = a - 2 * STRIDE
    k = ease((f - .5) / .5)
    fx = a + (b - a) * k
    return fx, ground(fx) - 15 * math.sin(math.pi * k)

def climber(d, x, cam, arms=None, stand=0.0, v=255):
    to = lambda p: (p[0] - cam, p[1] - M * cam)
    f1, f2 = foot(x, 0), foot(x, 1)
    if stand:
        g = lambda p, tx: (p[0] + (tx - p[0]) * stand, p[1] + (ground(tx) - p[1]) * stand)
        f1, f2 = g(f1, x - 13), g(f2, x + 13)
    mid = (ground(x - 14) + ground(x + 14)) / 2
    lean = 17 * (1 - stand)
    hip = (x + 5 * (1 - stand), mid - 41 + 1.5 * math.sin((START - x) / STRIDE * math.pi * 2))
    neck = (hip[0] - lean, hip[1] - 32)
    head = (neck[0] - lean * .3, neck[1] - 13)
    for f in (f1, f2): line(d, [to(hip), to(ik(hip, f, THIGH, SHIN, 1)), to(f)], 7.5, v)
    line(d, [to(hip), to(neck)], 7.5, v)
    sh = (neck[0], neck[1] + 7)
    if arms is None:                                        # climbing: reach, pull, reach
        p = (START - x) / STRIDE * math.pi
        h = [(sh[0] - 35 - 3 * math.cos(p), sh[1] + 5 - 17 * math.sin(p)), (sh[0] + 14 + 12 * math.sin(p), sh[1] + 23)]
    else: h = [(sh[0] + a, sh[1] + b) for a, b in arms]
    for q in h: line(d, [to(sh), to(q)], 7, v)
    disc(d, to(head), 12.5, v)
    return to(sh)

# ------------------------------------------------------------- the flag
def flag(d, base, up, t, unfurl):
    """Pole rises by `up` (0..1); the flag flies left, into the open part of the band."""
    top = (base[0], base[1] - 137 * up); line(d, [base, top], 6.5, 210)
    n, L, hh = 28, 104 * unfurl, 50
    if L < 3: return
    amp = lambda u: 9 * min(1, u * 2.2)
    wave = lambda u: amp(u) * math.sin(u * 6.6 - t * OMEGA)
    for i in range(n):
        u, w = i / n, (i + 1) / n
        shade = 178 + 77 * math.cos(u * 6.6 - t * OMEGA)
        xa, xb = top[0] - u * L, top[0] - w * L
        poly(d, [(xa, top[1] + 3 + wave(u)), (xb, top[1] + 3 + wave(w)), (xb, top[1] + 3 + hh + wave(w)), (xa, top[1] + 3 + hh + wave(u))], round(shade))

# ------------------------------------------------------------- the film
START, PAUSE, END = 860, 560, 266
def cam_for(x): return max(0, x - 300) if x < 800 else max(0, x - 300 - (x - 800) * 1.0)

OMEGA = 2 * math.pi / .8                # one wave of the flag every 16 frames, so the end loops cleanly
def scene(x, dim=1.0, flagargs=None, **kw):
    im = canvas(); d = ImageDraw.Draw(im); cam = cam_for(x); mountain(d, cam)
    if flagargs: flag(d, (212 - cam, ground(212) + 4 - M * cam), *flagargs)
    climber(d, x, cam, **kw)
    return im.point(lambda p: round(p * dim)) if dim < 1 else im

def summit(t):
    k = ease(t / .7); c = ease((t - 1.3) / .4)
    hold = (-46 * k, 6 + 8 * (1 - k)); free = (12 + 22 * c, 22 - 26 * c + 10 * math.sin(t * OMEGA) * c)
    return scene(END, flagargs=(ease((t - .4) / .7), t, ease((t - 1.0) / .7)), arms=(hold, free), stand=k)

def mountain_climb():
    """Intro: the climb and the flag going up. Pause: the Taurus sign zooms in. End: the flag waves."""
    n = round((START - END) / (START - PAUSE) * 5.6 * FPS)
    intro = [scene(START + (END - START) * i / (n - 1), dim=.7 + .3 * ease(i / 8)) for i in range(n)]
    intro += [summit(i / FPS) for i in range(48)]                 # flag up: 3 whole waves
    def sign(z, v=255):
        im = canvas(); glyph(ImageDraw.Draw(im), "taurus", 232, 62 * z, max(6, 13 * z), round(v)); return im
    pause = [sign(.16 * (1 / .16) ** ease(i / 39)) for i in range(40)]
    pause += [sign(1, 220 + 35 * math.cos(i / 20 * 2 * math.pi)) for i in range(60)]     # it glows, three times
    for i in range(11): k = i / 10; pause.append(sign(1 + 4 * k ** 2, 255 * (1 - ease((k - .4) / .6))))
    pause += [canvas()] * 4
    end = [summit(2.4 + i / FPS) for i in range(16)]
    return [sample(f) for f in intro + pause + end], {"pause": len(intro), "end": len(intro) + len(pause)}

# ------------------------------------------------------------- files
def save(pid, name, frames, sections=None):
    folder = os.path.join(os.path.dirname(os.path.abspath(__file__)), pid); os.makedirs(folder, exist_ok=True)
    p = {"format": "anime-studio/1", "device": "Strix 68x34 (810 LEDs)", "name": name, "fps": FPS}
    if sections: p["sections"] = sections
    p["frames"] = [base64.b64encode(f).decode() for f in frames]
    with open(os.path.join(folder, "project.json"), "w", encoding="utf-8", newline="\n") as f: json.dump(p, f, indent=0)
    print(pid, len(frames), "frames")

if __name__ == "__main__":
    want = sys.argv[1:]; ok = lambda pid: not want or pid in want
    for s in SIGNS:
        if ok("zodiac-" + s): save("zodiac-" + s, "Zodiac - " + s.capitalize(), zodiac(s))
    if ok("happy-new-year"): save("happy-new-year", "Happy New Year", new_year())
    if ok("mountain-climb-taurus"): save("mountain-climb-taurus", "Mountain Climb (Taurus sign)", *mountain_climb())
