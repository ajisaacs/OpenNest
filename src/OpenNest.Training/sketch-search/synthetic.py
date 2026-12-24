"""Fake hand sketches generated from drawing geometry, for evaluation and training.

Every sketch gets wobbly lines, up to 15% distorted proportions, about half its small
holes left out, a few degrees of tilt, and random line weight and pen darkness. The
style decides what else happens to it (each includes the one before):

  clean   sometimes filled in as a silhouette instead; no other mistakes
  messy   corners that overshoot or stay open, lopsided and misplaced holes, bowed
          lines, and lines drawn twice or in two strokes
  marked  dimensions with handwritten numbers, center lines and a short note
  photo   a phone photo of a messy or marked sketch: uneven light, perspective, blur,
          noise, and plain, lined or graph paper

  python synthetic.py --dxf ../../../test-data/readme-parts --out samples.png

writes a sheet of samples, each above the image the model sees.
"""
import argparse
import math
import random
import sys
from pathlib import Path

import numpy as np
from PIL import Image, ImageDraw, ImageFilter

import sketch_common as sc

STYLES = ("clean", "messy", "marked", "photo")
TRAINING_WEIGHTS = (0.25, 0.30, 0.20, 0.25)

LONG_SIDE = 700  # pixels of the sketched part
SMALL_HOLE = 0.08  # of the part's long side
CORNER = math.radians(30)
_KERNEL = np.hanning(31) / np.hanning(31).sum()

# Single-stroke characters on a 0-1 wide, 0-2 high grid, y up.
_GLYPHS = {
    "0": [[(.5, 2), (0, 1.5), (0, .5), (.5, 0), (1, .5), (1, 1.5), (.5, 2)]],
    "1": [[(.2, 1.6), (.5, 2), (.5, 0)]],
    "2": [[(0, 1.6), (.4, 2), (1, 1.6), (.9, 1.1), (0, 0), (1, 0)]],
    "3": [[(0, 1.8), (.6, 2), (1, 1.5), (.4, 1.1), (1, .6), (.6, 0), (0, .2)]],
    "4": [[(.7, 0), (.7, 2), (0, .7), (1, .7)]],
    "5": [[(1, 2), (.1, 2), (0, 1.1), (.7, 1.2), (1, .6), (.6, 0), (0, .2)]],
    "6": [[(.9, 2), (.2, 1.2), (0, .5), (.5, 0), (1, .5), (.6, 1), (.1, .7)]],
    "7": [[(0, 2), (1, 2), (.3, 0)]],
    "8": [[(.5, 1.1), (.1, 1.5), (.5, 2), (.9, 1.5), (.5, 1.1), (0, .5), (.5, 0), (1, .5), (.5, 1.1)]],
    "9": [[(.9, 1.3), (.4, 1), (0, 1.5), (.5, 2), (.9, 1.6), (.8, 0)]],
    ".": [[(.4, 0), (.5, .1)]],
    "/": [[(0, 0), (1, 2)]],
    '"': [[(.3, 2), (.3, 1.6)], [(.7, 2), (.7, 1.6)]],
    "Q": [[(.5, 2), (0, 1.5), (0, .5), (.5, 0), (1, .5), (1, 1.5), (.5, 2)], [(.6, .5), (1, 0)]],
    "R": [[(0, 0), (0, 2), (.8, 1.8), (.8, 1.2), (0, 1)], [(.3, 1), (1, 0)]],
    "T": [[(0, 2), (1, 2)], [(.5, 2), (.5, 0)]],
    "Y": [[(0, 2), (.5, 1)], [(1, 2), (.5, 1), (.5, 0)]],
    "P": [[(0, 0), (0, 2), (.9, 1.8), (.9, 1.1), (0, 1)]],
    "A": [[(0, 0), (.5, 2), (1, 0)], [(.2, .7), (.8, .7)]],
    "H": [[(0, 0), (0, 2)], [(1, 0), (1, 2)], [(0, 1), (1, 1)]],
    "K": [[(0, 0), (0, 2)], [(1, 2), (0, 1), (1, 0)]],
}


def random_style(rng):
    """A style for one training sketch."""
    return rng.choices(STYLES, TRAINING_WEIGHTS)[0]


def query_mask(image, style):
    """The ink mask search would use for a fake sketch of this style."""
    return sc.sketch_mask(image, photo=style == "photo")


def sketchify(polys, rng, reorient=True, style="clean"):
    """A fake hand sketch of a drawing as a grayscale image. With reorient=False the
    sketch keeps the drawing's orientation apart from a few degrees of tilt."""
    if style not in STYLES:
        raise ValueError(f"Unknown sketch style '{style}'.")
    lo, hi = sc.bounds(polys)
    span = max(hi - lo)
    loops = [np.array(p) for p in polys] if style == "clean" else join_ends(polys, 1e-4 * span)
    kept = _drop_small_holes(loops, span, rng)
    m = _distortion(rng, reorient)
    nprng = np.random.default_rng(rng.randrange(1 << 30))
    amp = span * rng.uniform(0.001, 0.005)

    if style == "clean":
        lines = [(pts - lo) @ m.T + _clean_wobble(len(pts), amp, nprng)
                 for pts in (_resample(a, span * 0.004) for a in kept)]
        return _draw_clean(lines, rng)

    placed = [(a - lo) @ m.T for a in _misplace_holes(kept, span, rng)]
    strokes = [s for loop in placed for s in _loop_strokes(loop, span, amp, rng, nprng)]
    marked = style == "marked" or (style == "photo" and rng.random() < 0.4)
    ink = _draw_strokes(strokes, placed, marked, rng, nprng)
    return _photograph(ink, rng, nprng) if style == "photo" else ink


# ---------------------------------------------------------------- shape

def join_ends(polys, tolerance):
    """Joins polylines that meet end to end, so an outline of separate DXF lines and
    arcs is one loop and moves as one."""
    remaining = {i: np.array(p, dtype=float) for i, p in enumerate(polys)}
    ends = {}

    def cell(pt):
        return int(pt[0] // tolerance), int(pt[1] // tolerance)

    for i, a in remaining.items():
        for pt in (a[0], a[-1]):
            ends.setdefault(cell(pt), set()).add(i)

    def neighbor(pt):
        cx, cy = cell(pt)
        for dx in (0, -1, 1):
            for dy in (0, -1, 1):
                for i in ends.get((cx + dx, cy + dy), ()):
                    if i in remaining and min(np.hypot(*(remaining[i][0] - pt)),
                                              np.hypot(*(remaining[i][-1] - pt))) <= tolerance:
                        return i
        return None

    joined = []
    while remaining:
        chain = [remaining.pop(next(iter(remaining)))]
        for _ in range(2):  # grow the end, then turn round and grow the start
            while np.hypot(*(chain[-1][-1] - chain[0][0])) > tolerance:
                i = neighbor(chain[-1][-1])
                if i is None:
                    break
                a = remaining.pop(i)
                if np.hypot(*(a[0] - chain[-1][-1])) > tolerance:
                    a = a[::-1]
                chain.append(a)
            chain = [a[::-1] for a in reversed(chain)]
        joined.append(np.concatenate([chain[0]] + [a[1:] for a in chain[1:]]))
    return joined


def _extent(a):
    return max(a.max(0) - a.min(0))


def _is_closed(a, span):
    return np.hypot(*(a[0] - a[-1])) < 1e-3 * span


def _drop_small_holes(loops, span, rng):
    kept = [a for a in loops
            if not (_is_closed(a, span) and _extent(a) < SMALL_HOLE * span and rng.random() < 0.5)]
    return kept or loops


def _distortion(rng, reorient):
    """The rotation, stretch and mirror applied to the whole sketch."""
    t = np.radians((rng.choice([0, 90, 180, 270]) if reorient else 0) + rng.gauss(0, 3))
    rot = np.array([[np.cos(t), -np.sin(t)], [np.sin(t), np.cos(t)]])
    stretch = np.diag([rng.uniform(0.85, 1.15), 1.0])
    mirror = np.diag([-1.0, 1.0]) if reorient and rng.random() < 0.25 else np.eye(2)
    return rot @ stretch @ mirror


def _misplace_holes(loops, span, rng):
    """Moves, resizes and squashes every loop but the largest."""
    outline = max(range(len(loops)), key=lambda i: np.prod(loops[i].max(0) - loops[i].min(0)))
    result = []
    for i, a in enumerate(loops):
        if i != outline and _is_closed(a, span):
            center = (a.max(0) + a.min(0)) / 2
            size = rng.uniform(0.85, 1.2) * np.array([rng.uniform(0.9, 1.1), rng.uniform(0.9, 1.1)])
            shift = min(0.015 * span, 0.3 * _extent(a))
            a = (a - center) * size + center + [rng.gauss(0, shift), rng.gauss(0, shift)]
        result.append(a)
    return result


# ---------------------------------------------------------------- strokes

def _resample(a, step):
    """The polyline as evenly spaced points."""
    length = np.concatenate([[0], np.cumsum(np.hypot(*np.diff(a, axis=0).T))])
    s = np.linspace(0, length[-1], max(8, int(length[-1] / step)))
    return np.stack([np.interp(s, length, a[:, 0]), np.interp(s, length, a[:, 1])], axis=1)


def _smooth_noise(n, nprng):
    noise = nprng.normal(size=(n + 30, 2))
    return np.stack([np.convolve(noise[:, i], _KERNEL, "valid") for i in range(2)], axis=1)[:n]


def _clean_wobble(n, amp, nprng):
    smooth = _smooth_noise(n, nprng)
    return smooth * (amp / (smooth.std() + 1e-12))


def _wobble(n, amp, nprng):
    """Unlike _clean_wobble, a short stroke wobbles no more than a long one."""
    return _smooth_noise(n, nprng) * (amp / np.sqrt((_KERNEL ** 2).sum()))


def _split_at_corners(a, span):
    """One polyline per side; a loop without corners starts at its first point."""
    a = a[np.concatenate([[True], np.hypot(*np.diff(a, axis=0).T) > 1e-6 * span])]
    if len(a) < 3:
        return [a] if len(a) == 2 else []
    closed = _is_closed(a, span)
    if closed:
        a = np.concatenate([a[:-1], a[:1]])
    d = np.diff(a, axis=0)
    heading = np.arctan2(d[:, 1], d[:, 0])
    before = np.roll(heading, 1)
    turn = np.abs((heading - before + np.pi) % (2 * np.pi) - np.pi)
    corners = [i for i in range(len(d)) if turn[i] > CORNER and (closed or i > 0)]
    if not corners:
        return [a]
    if closed:
        a = np.concatenate([a[corners[0]:-1], a[:corners[0] + 1]])
        corners = [i - corners[0] for i in corners]
    cuts = sorted({0, *corners, len(a) - 1})
    return [a[i:j + 1] for i, j in zip(cuts, cuts[1:])]


def _loop_strokes(loop, span, amp, rng, nprng):
    """The pen strokes that draw one loop."""
    strokes = []
    for side in _split_at_corners(loop, span):
        pts = _resample(side, span * 0.004)
        length = np.hypot(*np.diff(pts, axis=0).T).sum()
        if length > 0.25 * span and rng.random() < 0.2:  # lifted the pen part way
            i = int(len(pts) * rng.uniform(0.3, 0.7))
            overlap = rng.randint(-2, 6)
            pieces = [pts[:i + max(0, overlap)], pts[i + max(0, -overlap):]]
        else:
            pieces = [pts]
        if rng.random() < 0.12:  # went over it again
            pieces.append(pts)
        strokes += [_shaky_stroke(p, span, amp, rng, nprng) for p in pieces if len(p) > 1]
    return strokes


def _shaky_stroke(pts, span, amp, rng, nprng):
    length = np.hypot(*np.diff(pts, axis=0).T).sum()
    slack = min(0.012 * span, 0.12 * length)
    pts = _move_end(pts, rng.gauss(0.2, 1) * slack)
    pts = _move_end(pts[::-1], rng.gauss(0.2, 1) * slack)[::-1]
    chord = pts[-1] - pts[0]
    bow = np.sin(np.linspace(0, np.pi, len(pts)))[:, None] * np.array([-chord[1], chord[0]])
    return pts + bow * rng.gauss(0, 0.01) + _wobble(len(pts), min(amp, 0.05 * length), nprng)


def _move_end(pts, distance):
    """Runs the last point on past its corner, or stops short of it when negative."""
    if distance < 0:
        step = np.hypot(*(pts[-1] - pts[-2])) + 1e-12
        return pts[:max(2, len(pts) - round(-distance / step))]
    d = pts[-1] - pts[-2]
    return np.concatenate([pts, [pts[-1] + d / (np.hypot(*d) + 1e-12) * distance]])


# ---------------------------------------------------------------- drawing

def _draw_clean(lines, rng):
    to_px, size = _pixel_frame(lines, 50)
    if rng.random() < 0.2:  # filled silhouette, holes by even-odd
        ink = np.zeros(size[::-1], bool)
        for a in lines:
            layer = Image.new("1", size, 0)
            ImageDraw.Draw(layer).polygon(to_px(a), fill=1)
            ink ^= np.asarray(layer)
        return Image.fromarray(np.where(ink, 0, 255).astype(np.uint8))
    img = Image.new("L", size, 255)
    draw = ImageDraw.Draw(img)
    width, pen = rng.randint(2, 9), rng.randint(0, 120)
    for a in lines:
        draw.line(to_px(a), fill=pen, width=width, joint="curve")
    return img


def _pixel_frame(lines, margin):
    """(function from sketch units to pixels, image size) with room around the part."""
    pts = np.concatenate(lines)
    lo, hi = pts.min(0), pts.max(0)
    scale = LONG_SIDE / max(hi - lo)
    w, h = (int(v * scale) + 2 * margin for v in hi - lo)
    return lambda a: [((x - lo[0]) * scale + margin, h - ((y - lo[1]) * scale + margin)) for x, y in a], (w, h)


def _draw_strokes(strokes, loops, marked, rng, nprng):
    to_px, size = _pixel_frame(strokes, 130 if marked else 50)
    img = Image.new("L", size, 255)
    draw = ImageDraw.Draw(img)
    width, pen = rng.randint(2, 7), rng.randint(0, 110)
    for a in strokes:
        draw.line(to_px(a), fill=min(140, pen + rng.randint(0, 25)), width=width, joint="curve")
    if marked:
        marks = _marks([np.array(to_px(a)) for a in loops], rng)
        for a in marks:
            pts = _resample(a, 3)
            pts = pts + _wobble(len(pts), 1.0, nprng)
            draw.line([tuple(p) for p in pts], fill=pen, width=max(2, width - 2), joint="curve")
    return img


# ---------------------------------------------------------------- dimensions and notes

def _marks(loops, rng):
    """Dimension, center-line and note strokes in pixels (y down)."""
    pts = np.concatenate(loops)
    lo, hi = pts.min(0), pts.max(0)
    marks = []
    if rng.random() < 0.85:
        marks += _dimension(lo[0], hi[0], hi[1], rng)
    if rng.random() < 0.85:
        # The same dimension drawn along y, on the left of the part; its number stays upright.
        marks += _dimension(lo[1], hi[1], lo[0], rng, vertical=True)
    holes = [a for a in loops if _extent(a) < 0.4 * max(hi - lo) and _is_closed(a, max(hi - lo))]
    for a in holes:
        if rng.random() < 0.3:
            marks += _center_lines(a)
    if holes and rng.random() < 0.4:
        marks += _leader(rng.choice(holes), lo, hi, rng)
    if not marks or rng.random() < 0.25:
        note = rng.choice(["QTY " + str(rng.randint(1, 40)), "PART " + str(rng.randint(1, 99)), "1/4 THK"])
        marks += _text(note, lo[0] + rng.uniform(0, 60), lo[1] - 60, rng.uniform(14, 20))
    return marks


def _dimension(start, end, edge, rng, vertical=False):
    offset = rng.uniform(30, 55)
    sign = -1 if vertical else 1
    line = edge + sign * offset
    arrow = rng.uniform(8, 14)
    strokes = [[(start, edge + sign * 8), (start, line + sign * 8)],
               [(end, edge + sign * 8), (end, line + sign * 8)],
               [(start, line), (end, line)]]
    for tip, inward in ((start, 1), (end, -1)):
        back = tip + inward * arrow
        strokes.append([(back, line - arrow / 2), (tip, line), (back, line + arrow / 2)])
    if vertical:
        strokes = [[(y, x) for x, y in s] for s in strokes]
    middle, height = (start + end) / 2, rng.uniform(14, 20)
    number = _number(rng)
    if vertical:
        width = 0.75 * height * len(number)
        text = _text(number, max(6, line - width - 8), middle, height)
    else:
        text = _text(number, middle - 20, line + height + 12, height)
    return [np.array(s, dtype=float) for s in strokes] + text


def _center_lines(a):
    (cx, cy), r = (a.max(0) + a.min(0)) / 2, 0.5 * _extent(a) + 8
    return [np.array([(cx - r, cy), (cx + r, cy)]), np.array([(cx, cy - r), (cx, cy + r)])]


def _leader(hole, lo, hi, rng):
    """A line from a hole to its size, written off the right of the part."""
    center = (hole.max(0) + hole.min(0)) / 2
    end = np.array([hi[0] + 25, min(hi[1], max(lo[1], center[1] - rng.uniform(20, 80)))])
    direction = (end - center) / np.hypot(*(end - center))
    start = center + direction * 0.5 * _extent(hole)
    return [np.array([start, end])] + _text(_number(rng), end[0] + 6, end[1] + 8, 15)


def _number(rng):
    fraction = rng.choice(["25", "5", "75"])
    return rng.choice([f"{rng.uniform(0.5, 60):.1f}", f'{rng.randint(1, 48)}"', f"{rng.randint(1, 9)}.{fraction}"])


def _text(text, x, baseline, height):
    """Handwritten characters as pixel strokes."""
    unit = height / 2
    strokes = []
    for i, char in enumerate(text):
        for s in _GLYPHS.get(char, ()):
            strokes.append(np.array([(x + (1.5 * i + gx) * unit, baseline - gy * unit) for gx, gy in s]))
    return strokes


# ---------------------------------------------------------------- photo

def _photograph(ink, rng, nprng):
    """A sketch on paper as a phone camera sees it."""
    w, h = ink.size
    paper = Image.new("L", ink.size, 255)
    _rule_paper(paper, rng)
    page = Image.fromarray(np.minimum(np.asarray(ink), np.asarray(paper)))
    page = page.transform(page.size, Image.Transform.PERSPECTIVE, _perspective(w, h, rng),
                          Image.Resampling.BILINEAR, fillcolor=255)
    page = page.filter(ImageFilter.GaussianBlur(rng.uniform(0.4, 1.6)))
    photo = np.asarray(page, dtype=np.float32) * _light(w, h, rng) + nprng.normal(0, rng.uniform(1, 4), (h, w))
    return Image.fromarray(np.clip(photo, 0, 255).astype(np.uint8))


def _rule_paper(paper, rng):
    kind = rng.choice(["plain", "lined", "graph"])
    if kind == "plain":
        return
    draw = ImageDraw.Draw(paper)
    w, h = paper.size
    step, shade = rng.randint(22, 50), rng.randint(205, 235)
    for y in range(rng.randint(0, step), h, step):
        draw.line([(0, y), (w, y)], fill=shade, width=1)
    if kind == "graph":
        for x in range(rng.randint(0, step), w, step):
            draw.line([(x, 0), (x, h)], fill=shade, width=1)


def _perspective(w, h, rng):
    """PIL coefficients for a camera held slightly off square."""
    corners = [(0, 0), (w, 0), (w, h), (0, h)]
    seen = [(x + rng.uniform(-0.04, 0.04) * w, y + rng.uniform(-0.04, 0.04) * h) for x, y in corners]
    rows, values = [], []
    for (x, y), (u, v) in zip(corners, seen):
        rows += [[x, y, 1, 0, 0, 0, -u * x, -u * y], [0, 0, 0, x, y, 1, -v * x, -v * y]]
        values += [u, v]
    return np.linalg.solve(np.array(rows, dtype=float), np.array(values, dtype=float))


def _light(w, h, rng):
    """Brightness from 0 to 1 over the page: a falloff to one side and a soft shadow."""
    y, x = np.mgrid[0:h, 0:w].astype(np.float32)
    t = rng.uniform(0, 2 * math.pi)
    across = (x / w - 0.5) * math.cos(t) + (y / h - 0.5) * math.sin(t)
    light = rng.uniform(0.75, 0.95) + rng.uniform(0, 0.25) * across
    if rng.random() < 0.5:
        t, edge, soft = rng.uniform(0, 2 * math.pi), rng.uniform(-0.3, 0.3), rng.uniform(0.02, 0.1)
        side = (x / w - 0.5) * math.cos(t) + (y / h - 0.5) * math.sin(t)
        light *= 1 - rng.uniform(0.15, 0.4) / (1 + np.exp(np.clip((side - edge) / soft, -50, 50)))
    return np.clip(light, 0.2, 1)


# ---------------------------------------------------------------- samples

def sample_sheet(drawings, seed=1, cell=260):
    """One row per drawing: the drawing, then each style above what the model sees."""
    rng = random.Random(seed)
    sheet = Image.new("L", (cell * (1 + len(STYLES)), 20 + 2 * cell * len(drawings)), 255)
    draw = ImageDraw.Draw(sheet)
    for column, title in enumerate(("drawing",) + STYLES):
        draw.text((column * cell + 8, 4), title, fill=0)

    def paste(image, column, y):
        image = image.convert("L")
        image.thumbnail((cell - 12, cell - 12))
        sheet.paste(image, (column * cell + (cell - image.width) // 2, y + (cell - image.height) // 2))

    for row, (name, polys) in enumerate(drawings):
        y = 20 + 2 * cell * row
        paste(sc.normalize(sc.render_mask(polys)), 0, y)
        draw.text((8, y + cell), name, fill=0)
        for column, style in enumerate(STYLES, 1):
            sketch = sketchify(polys, rng, style=style)
            paste(sketch, column, y)
            paste(sc.normalize(query_mask(sketch, style)), column, y + cell)
        draw.line([(0, y), (sheet.width, y)], fill=160)
    return sheet


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--dxf", required=True, help="folder of DXF files to sketch")
    ap.add_argument("--out", required=True, help="PNG file for the sample sheet")
    ap.add_argument("--seed", type=int, default=1)
    args = ap.parse_args()
    files = sorted(Path(args.dxf).glob("*.dxf"))
    if not files:
        ap.error(f"no DXF files in {args.dxf}")
    sample_sheet([(f.stem, sc.read_dxf(f)) for f in files], args.seed).save(args.out)
    print(f"samples: {args.out}")


if __name__ == "__main__":
    sys.exit(main())
