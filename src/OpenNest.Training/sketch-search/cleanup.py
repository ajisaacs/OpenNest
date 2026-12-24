"""Reduces a marked-up shop sketch to the part: its outline and holes.

Dimensions, notes and arrows hide the part from the search model. This takes the largest
area of paper closed in by ink as the part, drops everything outside it, and inside it
keeps only closed shapes that look like holes. It also loses real detail (tiny holes,
narrow notches), so it is for sketches with writing on them, not plain outlines.
"""
import numpy as np
from PIL import Image
from scipy import ndimage
from skimage.measure import label, regionprops

import sketch_common as sc

WORKING_SIZE = 2000  # long side of the image, in pixels, that the pixel distances below assume
OUTLINE_GAPS = (3, 6, 10, 15)  # half the gap in an outline that is bridged, tried in turn
OUTLINE_LEAKED = 1.5  # a wider bridge finding a part this much larger closed a gap in the outline
MIN_PART = 0.02  # of the image
SMOOTHING = 15  # removes arrowheads and stubs left on the outline
NEAR_SQUARE = 0.9


def prepare(ink, size=None):
    """The outline and holes of the sketched part as an ink mask, stretched to the
    proportions of size since shop sketches are rarely to scale. The sketch is returned
    unchanged when no part is found in it."""
    part = isolate_part(ink)
    if part is None:
        return ink
    part = np.pad(stretch(part, size) if size else part, 3)
    return part & ~ndimage.binary_erosion(part, iterations=2)


def isolate_part(ink):
    """The part as a filled silhouette with its holes open, or None when there is no
    closed outline or the sketch is already a silhouette."""
    ys, xs = np.nonzero(ink)
    if len(xs) == 0 or ink[ys.min():ys.max() + 1, xs.min():xs.max() + 1].mean() > sc.FILLED_RATIO:
        return None
    ink = np.pad(_resize(ink, WORKING_SIZE / max(ink.shape)), 2 * SMOOTHING)
    silhouette = _silhouette(ink)
    if silhouette is None:
        return None
    part = silhouette.copy()
    paper = label(~ink & silhouette, connectivity=1)
    regions = regionprops(paper)
    material = max(regions, key=lambda r: r.area_filled, default=None)
    for region in regions:
        if region is not material and _is_hole(region, silhouette.sum()):
            part &= ~ndimage.binary_dilation(paper == region.label, iterations=2)
    return part


def stretch(part, size):
    """The part resized so its long and short sides have the proportions of size. Left
    alone when either is nearly square, as its long side is then a guess."""
    ys, xs = np.nonzero(part)
    part = part[ys.min():ys.max() + 1, xs.min():xs.max() + 1]
    h, w = part.shape
    ratio = min(size) / max(size)
    if ratio > NEAR_SQUARE or min(h, w) / max(h, w) > NEAR_SQUARE:
        return part
    long_side = max(h, w)
    short_side = max(1, round(long_side * ratio))
    shape = (long_side, short_side) if w > h else (short_side, long_side)
    return np.asarray(Image.fromarray(part).convert("L").resize(shape, Image.Resampling.BILINEAR)) > 127


def _resize(ink, scale):
    """Resizes without losing thin lines."""
    shape = (max(1, round(ink.shape[1] * scale)), max(1, round(ink.shape[0] * scale)))
    return np.asarray(Image.fromarray(ink).convert("L").resize(shape, Image.Resampling.BOX)) > 40


def _silhouette(ink):
    """Everything inside the part's outline. With a gap in the outline the largest closed
    area is only a hole, so wider bridges are tried and one that finds far more wins."""
    found, found_area = None, 0
    for gap in OUTLINE_GAPS:
        paper = label(~ndimage.binary_dilation(ink, iterations=gap), connectivity=1)
        outside = np.unique(np.concatenate([paper[0], paper[-1], paper[:, 0], paper[:, -1]]))
        closed = [r for r in regionprops(paper) if r.label not in outside]
        largest = max(closed, key=lambda r: r.area_filled, default=None)
        if largest is None or largest.area_filled < max(MIN_PART * ink.size, OUTLINE_LEAKED * found_area):
            continue
        found = ndimage.binary_dilation(paper == largest.label, iterations=gap + 2)
        found_area = largest.area_filled
    if found is None:
        return None
    inside = ndimage.binary_closing(ndimage.binary_fill_holes(found), iterations=SMOOTHING)
    return ndimage.binary_opening(inside, iterations=SMOOTHING)


def _is_hole(region, part_area):
    """Tells a hole or cutout from the closed loops of characters and crossing lines."""
    top, left, bottom, right = region.bbox
    short, long = sorted((bottom - top, right - left))
    share, aspect = region.area / part_area, short / long
    cutout = 0.01 < share < 0.95 and region.solidity > 0.5
    if cutout:
        return True
    if share < 0.0008 or short < 15:  # as small as the loop in a 4 or an R
        return False
    slot = aspect > 0.15 and region.solidity > 0.9
    round_hole = aspect > 0.5 and region.solidity > 0.85
    return slot or round_hole
