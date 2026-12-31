"""Render a visual contact sheet of YOLO bounding boxes from data/bottle_dataset."""

from __future__ import annotations

import argparse
import random
from pathlib import Path

import cv2
import numpy as np


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--dataset", default="data/bottle_dataset")
    parser.add_argument("--out", default="data/bottle_dataset/_preview_boxes.jpg")
    parser.add_argument("--samples", type=int, default=12)
    args = parser.parse_args()

    repo_root = Path(__file__).resolve().parent.parent
    ds = (repo_root / args.dataset).resolve() if not Path(args.dataset).is_absolute() else Path(args.dataset)
    out = (repo_root / args.out).resolve() if not Path(args.out).is_absolute() else Path(args.out)

    imgs = sorted((ds / "images" / "train").glob("*.jpg")) + sorted((ds / "images" / "val").glob("*.jpg"))
    real_imgs = [p for p in imgs if p.name.startswith("real_")]
    synth_imgs = [p for p in imgs if not p.name.startswith("real_")]

    rng = random.Random(42)
    pick_real = rng.sample(real_imgs, min(4, len(real_imgs)))
    pick_synth = rng.sample(synth_imgs, min(args.samples - len(pick_real), len(synth_imgs)))
    chosen = pick_synth + pick_real

    tw, th = 320, 240
    tiles = []
    for img_path in chosen:
        split = img_path.parent.name
        lbl_path = ds / "labels" / split / f"{img_path.stem}.txt"
        img = cv2.imread(str(img_path))
        h, w = img.shape[:2]
        n_boxes = 0
        if lbl_path.exists():
            for line in lbl_path.read_text(encoding="utf-8").splitlines():
                parts = line.split()
                if len(parts) < 5:
                    continue
                _, cx, cy, bw, bh = map(float, parts[:5])
                x0 = int((cx - bw / 2) * w)
                y0 = int((cy - bh / 2) * h)
                x1 = int((cx + bw / 2) * w)
                y1 = int((cy + bh / 2) * h)
                cv2.rectangle(img, (x0, y0), (x1, y1), (0, 255, 110), 3)
                n_boxes += 1
        tile = cv2.resize(img, (tw, th), interpolation=cv2.INTER_AREA)
        tag = f"{img_path.stem[:20]} ({n_boxes})"
        cv2.rectangle(tile, (0, 0), (tw, 22), (20, 20, 20), -1)
        cv2.putText(tile, tag, (6, 16), cv2.FONT_HERSHEY_SIMPLEX, 0.48, (240, 240, 240), 1)
        tiles.append(tile)

    cols = 4
    while len(tiles) % cols != 0:
        tiles.append(np.zeros((th, tw, 3), dtype=np.uint8))
    rows = [np.hstack(tiles[i : i + cols]) for i in range(0, len(tiles), cols)]
    grid = np.vstack(rows)
    out.parent.mkdir(parents=True, exist_ok=True)
    cv2.imwrite(str(out), grid, [cv2.IMWRITE_JPEG_QUALITY, 92])
    print(f"[preview] wrote {out} ({len(chosen)} samples; total train={len(list((ds/'images'/'train').glob('*.jpg')))}, val={len(list((ds/'images'/'val').glob('*.jpg')))})")


if __name__ == "__main__":
    main()
