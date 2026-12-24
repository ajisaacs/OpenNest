"""Measures how often search finds the right drawing.

Synthetic: turns random held-out drawings (never trained on) into fake hand
sketches and records where the source drawing ranks among the whole index.

  python evaluate.py --index C:\\SketchIndex --synthetic 300 --style clean messy marked photo

Real: a folder of sketch images, each named after the drawing it should find
(the drawing name, or name + anything after "__", e.g. "BRKT-12__photo.jpg").
An optional sizes.csv in the folder (columns file,size; size like 10x4.5) gives the
overall size to search with.

  python evaluate.py --index C:\\SketchIndex --real C:\\Sketches [--photo] [--cleanup]

A "same shape" hit also counts a drawing whose rendering is effectively identical
to the answer (duplicates and unchanged revisions are common in a part library).
"""
import argparse
import csv
import json
import random
import sys
from pathlib import Path

import numpy as np
from PIL import Image

import build_index
from cleanup import prepare
from synthetic import STYLES, query_mask, sketchify
import sketch_common as sc
from search import ASPECT_WEIGHT, SketchIndex, parse_size

SAME_SHAPE = 0.985
SIZE_TOLERANCE = 0.15
CUTOFFS = (1, 5, 10, 20, 50)


def rank_of(index, results_keys, truth_idx):
    """(strict rank, same-shape rank), 1-based; None when beyond the list."""
    truth_emb = index.embeddings[truth_idx]
    strict = same = None
    for r, i in enumerate(results_keys, 1):
        if strict is None and i == truth_idx:
            strict = r
        if same is None and (i == truth_idx or float(index.embeddings[i] @ truth_emb) >= SAME_SHAPE):
            same = r
    return strict, same


def full_ranking(index, mask, k, aspect_weight, size=None):
    scores = index.scores(sc.normalize(mask), sc.aspect(mask), aspect_weight)
    if size:
        scores = np.where(index.size_mask(size, SIZE_TOLERANCE), scores, -np.inf)
    return [i for i in np.argsort(-scores)[:k] if np.isfinite(scores[i])]


def read_sizes(folder):
    """Overall sizes from the folder's optional sizes.csv, by sketch file name."""
    path = Path(folder, "sizes.csv")
    if not path.exists():
        return {}
    with path.open(newline="", encoding="utf-8-sig") as f:
        return {row["file"].lower(): parse_size(row["size"]) for row in csv.DictReader(f) if row["size"]}


def misread_size(item, rng):
    """A drawing's overall size as someone might type it, each side up to 5% off."""
    return tuple(side * rng.uniform(0.95, 1.05) for side in (item["width"], item["height"]))


def report(name, ranks, k):
    print(f"\n{name}: {len(ranks)} queries")
    for label, col in (("exact drawing", 0), ("same shape", 1)):
        found = [r[col] for r in ranks]
        cells = "  ".join(f"top{c}: {100 * sum(1 for f in found if f and f <= c) / len(found):5.1f}%" for c in CUTOFFS)
        print(f"  {label:13} {cells}  (median rank {np.median([f or k + 1 for f in found]):.0f})")


def evaluate_synthetic(index, args, style, k):
    rng, size_rng = random.Random(args.seed), random.Random(args.seed)
    holdout = [i for i, it in enumerate(index.items) if sc.is_holdout(it["key"])]
    picks = rng.sample(holdout, min(args.synthetic, len(holdout)))
    if not picks:
        sys.exit("No held-out drawings in the index; it is too small to evaluate.")
    ranks = {w: [] for w in args.aspect_weight}
    if args.save:
        Path(args.save).mkdir(parents=True, exist_ok=True)
    for n, i in enumerate(picks):
        it = index.items[i]
        sketch = sketchify(build_index.load_polys(args.index, it), rng, style=style)
        size = misread_size(it, size_rng) if args.with_size else None
        mask = query_mask(sketch, style)
        if args.cleanup:
            mask = prepare(mask, size)
        for w in args.aspect_weight:
            ranks[w].append(rank_of(index, full_ranking(index, mask, k, w, size), i))
        if args.save and n < 40:
            name = f"{style}-{n:03}"
            sketch.save(Path(args.save, f"{name}-sketch.png"))
            sc.normalize(mask).save(Path(args.save, f"{name}-query.png"))
            Path(args.save, f"{name}-answer.txt").write_text(
                json.dumps({"name": it["name"], "thumb": it["thumb"], "rank": ranks[args.aspect_weight[0]][-1]}))
    for w in args.aspect_weight:
        report(f"{style} synthetic sketches vs {len(index.items)} drawings, aspect weight {w:g}", ranks[w], k)


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--index", required=True)
    ap.add_argument("--synthetic", type=int, help="number of synthetic sketches")
    ap.add_argument("--style", nargs="+", choices=STYLES, default=["clean"],
                    help="synthetic sketch styles, each scored on the same drawings (default clean)")
    ap.add_argument("--real", help="folder of real sketches named after their drawing")
    ap.add_argument("--photo", action="store_true")
    ap.add_argument("--with-size", action="store_true",
                    help="give each synthetic search the drawing's overall size, up to 5%% off")
    ap.add_argument("--cleanup", action="store_true", help="remove dimensions and notes before searching")
    ap.add_argument("--model", help="evaluate this model instead of the index's (re-embeds renders in memory)")
    ap.add_argument("--seed", type=int, default=1)
    ap.add_argument("--save", help="folder to save synthetic sketches and their normalized form")
    ap.add_argument("--aspect-weight", type=float, nargs="+", default=[ASPECT_WEIGHT],
                    help="one or more proportion-penalty weights to compare")
    args = ap.parse_args()
    k = 200
    index = SketchIndex(args.index, args.model)

    if args.synthetic:
        for style in args.style:
            evaluate_synthetic(index, args, style, k)

    if args.real:
        by_name = {}
        for i, it in enumerate(index.items):
            by_name.setdefault(it["name"].lower(), []).append(i)
        ranks = []
        sizes = read_sizes(args.real)
        for f in sorted(Path(args.real).iterdir()):
            if f.suffix.lower() not in (".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff"):
                continue
            name = f.stem.split("__")[0].lower()
            if name not in by_name:
                print(f"  {f.name}: no indexed drawing named '{name}'")
                continue
            size = sizes.get(f.name.lower())
            mask = sc.sketch_mask(Image.open(f), photo=args.photo)
            if args.cleanup:
                mask = prepare(mask, size)
            ranking = full_ranking(index, mask, k, args.aspect_weight[0], size)
            best = min((rank_of(index, ranking, i) for i in by_name[name]),
                       key=lambda r: (r[0] or k + 1, r[1] or k + 1))
            print(f"  {f.name}: rank {best[0] or f'>{k}'} (same shape {best[1] or f'>{k}'})")
            ranks.append(best)
        if ranks:
            report("real sketches", ranks, k)


if __name__ == "__main__":
    sys.exit(main())
