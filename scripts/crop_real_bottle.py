"""Segment and crop real V.Rohto Cool bottle photos into clean cutouts and YOLO dataset images.

Outputs:
  - data/bottle_real_cutouts/<stem>_cutout.png   (tight RGBA cutout with alpha mask)
  - data/bottle_real_crops/<stem>_crop.jpg       (tight rectangular RGB crop with small padding)
  - data/bottle_real_cutouts/_preview.jpg        (visual check of all 5 cutouts & boxes)
  - data/bottle_real_cutouts/manifest.json       (original paths, bboxes, cutout sizes)

Usage:
  scripts/.venv/Scripts/python.exe scripts/crop_real_bottle.py
  scripts/.venv/Scripts/python.exe scripts/crop_real_bottle.py --augment-into data/bottle_dataset --num-aug 40
"""

from __future__ import annotations

import argparse
import json
import math
import random
from pathlib import Path

import cv2
import numpy as np
from PIL import Image, ImageOps

DEFAULT_PHOTOS = [
    r"C:\Users\MiniPC\Downloads\IMG20261226093753.jpg",
    r"C:\Users\MiniPC\Downloads\IMG20261226093750.jpg",
    r"C:\Users\MiniPC\Downloads\IMG20261226093748.jpg",
    r"C:\Users\MiniPC\Downloads\IMG20261226093745.jpg",
    r"C:\Users\MiniPC\Downloads\IMG20261226093741.jpg",
]


def load_bgr(path: Path, max_side: int = 1280) -> tuple[np.ndarray, float]:
    """Load EXIF-oriented image and optionally resize down for fast segmentation."""
    with Image.open(path) as im:
        im = ImageOps.exif_transpose(im).convert("RGB")
        rgb = np.array(im)
    bgr = cv2.cvtColor(rgb, cv2.COLOR_RGB2BGR)
    h, w = bgr.shape[:2]
    scale = min(1.0, max_side / max(h, w))
    if scale < 1.0:
        bgr = cv2.resize(bgr, (int(round(w * scale)), int(round(h * scale))), interpolation=cv2.INTER_AREA)
    return bgr, scale


def find_bottle_mask_and_bbox(bgr: np.ndarray) -> tuple[np.ndarray, tuple[int, int, int, int]]:
    """Segment the V.Rohto bottle (blue cap + clear glass body) on a desk background.

    Returns (binary_mask_uint8_0_255, (x, y, w, h)).
    """
    h, w = bgr.shape[:2]
    hsv = cv2.cvtColor(bgr, cv2.COLOR_BGR2HSV)
    lab = cv2.cvtColor(bgr, cv2.COLOR_BGR2LAB).astype(np.float32)

    # 1) Blue cap seed: ignore outer border margin (avoids blue mouse pad on top-left corner).
    blue_cap = ((hsv[:, :, 0] >= 98) & (hsv[:, :, 0] <= 135) & (hsv[:, :, 1] >= 75) & (hsv[:, :, 2] >= 35)).astype(np.uint8)
    border = np.zeros((h, w), dtype=np.uint8)
    mx, my = int(w * 0.08), int(h * 0.08)
    border[my : h - my, mx : w - mx] = 1
    blue_inner = blue_cap * border

    k5 = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (5, 5))
    blue_inner = cv2.morphologyEx(blue_inner, cv2.MORPH_OPEN, k5)
    blue_inner = cv2.morphologyEx(blue_inner, cv2.MORPH_CLOSE, k5)

    num_labels, labels, stats, centroids = cv2.connectedComponentsWithStats(blue_inner, connectivity=8)
    if num_labels <= 1:
        raise RuntimeError("Could not detect blue cap seed in image")
    # Pick largest blue component near the interior (not touching edge).
    best_lbl = max(range(1, num_labels), key=lambda i: stats[i, cv2.CC_STAT_AREA])
    cap_mask = (labels == best_lbl).astype(np.uint8)
    cx, cy = centroids[best_lbl]
    cap_x, cap_y, cap_w, cap_h = (
        stats[best_lbl, cv2.CC_STAT_LEFT],
        stats[best_lbl, cv2.CC_STAT_TOP],
        stats[best_lbl, cv2.CC_STAT_WIDTH],
        stats[best_lbl, cv2.CC_STAT_HEIGHT],
    )
    cap_span = max(cap_w, cap_h)

    # 2) Estimate desk background color statistics (LAB) from mid-ring far from the cap.
    yy, xx = np.ogrid[:h, :w]
    dist_from_cap = np.sqrt((xx - cx) ** 2 + (yy - cy) ** 2)
    bg_ring = (dist_from_cap > cap_span * 1.45) & (dist_from_cap < cap_span * 2.5)
    # Exclude very saturated pixels (mouse pad) from background stats.
    bg_ring &= hsv[:, :, 1] < 65
    if bg_ring.sum() < 500:
        bg_ring = (dist_from_cap > cap_span * 1.3) & (hsv[:, :, 1] < 65)

    bg_med = np.median(lab[bg_ring], axis=0)
    bg_mad = np.median(np.abs(lab[bg_ring] - bg_med), axis=0) + 1.5
    # Robust color distance from wood desk.
    color_dist = np.sqrt(np.sum(((lab - bg_med) / (bg_mad * 2.2)) ** 2, axis=2))

    # 3) Clear glass has specular highlights (high L), dark refracted edges (low L),
    #    and sharp local gradients compared to the horizontal wood grain.
    gray = cv2.cvtColor(bgr, cv2.COLOR_BGR2GRAY).astype(np.float32)
    gx = cv2.Sobel(gray, cv2.CV_32F, 1, 0, ksize=3)
    gy = cv2.Sobel(gray, cv2.CV_32F, 0, 1, ksize=3)
    grad = np.sqrt(gx * gx + gy * gy)
    grad_blur = cv2.GaussianBlur(grad, (11, 11), 0)
    bg_grad_med = float(np.median(grad_blur[bg_ring]))
    bg_grad_std = float(np.std(grad_blur[bg_ring])) + 1.0

    local_roi = dist_from_cap < cap_span * 1.35
    glass_cand = (
        ((color_dist > 1.75) | (grad_blur > bg_grad_med + 2.1 * bg_grad_std) | (lab[:, :, 0] > bg_med[0] + 32))
        & local_roi
    ).astype(np.uint8)

    # Combine cap + glass candidates, close small gaps inside the transparent bottle body.
    k_close = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (17, 17))
    k_open = cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (7, 7))
    rough = np.maximum(cap_mask, glass_cand)
    rough = cv2.morphologyEx(rough, cv2.MORPH_OPEN, k_open)
    rough = cv2.morphologyEx(rough, cv2.MORPH_CLOSE, k_close)

    # Keep only the component overlapping the blue cap.
    n2, lbl2, st2, _ = cv2.connectedComponentsWithStats(rough, connectivity=8)
    cap_lbls = np.unique(lbl2[cap_mask > 0])
    cap_lbls = cap_lbls[cap_lbls > 0]
    bottle_rough = np.isin(lbl2, cap_lbls).astype(np.uint8)

    # Fill interior holes via external contour.
    contours, _ = cv2.findContours(bottle_rough, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    filled = np.zeros((h, w), dtype=np.uint8)
    cv2.drawContours(filled, contours, -1, 1, thickness=cv2.FILLED)

    # Refine with GrabCut inside a padded bounding box.
    bx, by, bw, bh = cv2.boundingRect(filled)
    pad = int(max(bw, bh) * 0.14)
    rx0, ry0 = max(0, bx - pad), max(0, by - pad)
    rx1, ry1 = min(w, bx + bw + pad), min(h, by + bh + pad)

    roi_bgr = bgr[ry0:ry1, rx0:rx1]
    roi_rough = filled[ry0:ry1, rx0:rx1]
    roi_cap = cap_mask[ry0:ry1, rx0:rx1]

    gc_mask = np.full(roi_bgr.shape[:2], cv2.GC_PR_BGD, dtype=np.uint8)
    # Mark dilated rough area as probable foreground.
    dil = cv2.dilate(roi_rough, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (11, 11)))
    gc_mask[dil > 0] = cv2.GC_PR_FGD
    # Definitely foreground: eroded blue cap.
    sure_cap = cv2.erode(roi_cap, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (7, 7)))
    gc_mask[sure_cap > 0] = cv2.GC_FGD
    # Definitely background: thin rim along ROI border.
    bdr = max(4, int(min(roi_bgr.shape[:2]) * 0.03))
    gc_mask[:bdr, :] = cv2.GC_BGD
    gc_mask[-bdr:, :] = cv2.GC_BGD
    gc_mask[:, :bdr] = cv2.GC_BGD
    gc_mask[:, -bdr:] = cv2.GC_BGD

    # Also mark cast shadow on the warm wood desk as probable background.
    roi_hsv = cv2.cvtColor(roi_bgr, cv2.COLOR_BGR2HSV)
    roi_lab = cv2.cvtColor(roi_bgr, cv2.COLOR_BGR2LAB).astype(np.float32)
    # Shadow on wood keeps wood chroma (a, b close to bg_med) and is darker than bg_med L,
    # while not being blue cap or bright specular highlight.
    ab_dist = np.sqrt((roi_lab[:, :, 1] - bg_med[1]) ** 2 + (roi_lab[:, :, 2] - bg_med[2]) ** 2)
    is_wood_shadow = (
        (roi_lab[:, :, 0] < bg_med[0] - 8.0)
        & (ab_dist < 14.0)
        & (roi_cap == 0)
        & (roi_hsv[:, :, 1] < 95)
    )
    gc_mask[is_wood_shadow] = cv2.GC_PR_BGD

    bgd_model = np.zeros((1, 65), np.float64)
    fgd_model = np.zeros((1, 65), np.float64)
    cv2.grabCut(roi_bgr, gc_mask, None, bgd_model, fgd_model, 5, cv2.GC_INIT_WITH_MASK)

    roi_out = np.where((gc_mask == cv2.GC_FGD) | (gc_mask == cv2.GC_PR_FGD), 1, 0).astype(np.uint8)
    # Strip any remaining warm wood-shadow fringe touching the bottom of the blue cap.
    roi_grad = grad_blur[ry0:ry1, rx0:rx1]
    wood_fringe = (
        (roi_lab[:, :, 0] < bg_med[0] - 4.0)
        & (ab_dist < 13.5)
        & (roi_cap == 0)
        & (roi_hsv[:, :, 1] < 100)
        & (roi_grad < bg_grad_med + 2.8 * bg_grad_std)
    )
    roi_out[wood_fringe] = 0
    roi_out = cv2.morphologyEx(roi_out, cv2.MORPH_OPEN, cv2.getStructuringElement(cv2.MORPH_ELLIPSE, (5, 5)))
    # Keep largest component overlapping the blue cap and fill holes.
    n3, lbl3, st3, _ = cv2.connectedComponentsWithStats(roi_out, connectivity=8)
    keep_lbls = np.unique(lbl3[roi_cap > 0])
    keep_lbls = keep_lbls[keep_lbls > 0]
    if len(keep_lbls) > 0:
        roi_out = np.isin(lbl3, keep_lbls).astype(np.uint8)
    else:
        roi_out = roi_rough

    cnts, _ = cv2.findContours(roi_out, cv2.RETR_EXTERNAL, cv2.CHAIN_APPROX_SIMPLE)
    roi_final = np.zeros_like(roi_out)
    if cnts:
        main_cnt = max(cnts, key=cv2.contourArea)
        # Because the rounded-square bottle is convex and its clear glass interior
        # transmits the desk color, filling the convex hull of the cap + glass rim
        # keeps the whole bottle solid without holes and without cast shadows.
        hull = cv2.convexHull(main_cnt)
        cv2.drawContours(roi_final, [hull], -1, 255, thickness=cv2.FILLED)
        roi_final = cv2.GaussianBlur(roi_final, (5, 5), 0)
        _, roi_final = cv2.threshold(roi_final, 127, 255, cv2.THRESH_BINARY)

    full_mask = np.zeros((h, w), dtype=np.uint8)
    full_mask[ry0:ry1, rx0:rx1] = roi_final
    x, y, bw2, bh2 = cv2.boundingRect(full_mask)
    return full_mask, (x, y, bw2, bh2)


def make_conveyor_bg(rng: random.Random, w: int, h: int) -> np.ndarray:
    """Create a synthetic conveyor-belt / tabletop background matching the 3D scene."""
    mode = rng.choice(["belt_dark", "belt_slate", "wood_light", "factory_gray"])
    if mode == "belt_dark":
        base = rng.randint(28, 48)
        bg = np.full((h, w, 3), (base + 4, base + 2, base), dtype=np.float32)
        # Horizontal rib lines.
        spacing = rng.randint(18, 36)
        offset = rng.randint(0, spacing)
        for y in range(offset, h, spacing):
            bg[y : min(h, y + 2), :, :] -= rng.uniform(5, 11)
        # Metal side rails at top and bottom.
        rail = rng.randint(18, 44)
        bg[:rail, :, :] = rng.randint(120, 165)
        bg[h - rail :, :, :] = rng.randint(120, 165)
    elif mode == "belt_slate":
        b = rng.randint(48, 72)
        bg = np.full((h, w, 3), (b + 10, b + 4, b - 2), dtype=np.float32)
        # Vertical seam/rib texture.
        spacing = rng.randint(28, 60)
        offset = rng.randint(0, spacing)
        for x in range(offset, w, spacing):
            bg[:, x : min(w, x + 2), :] -= rng.uniform(4, 10)
    elif mode == "wood_light":
        bg = np.full((h, w, 3), (rng.randint(140, 165), rng.randint(155, 178), rng.randint(165, 188)), dtype=np.float32)
        for _ in range(30):
            y = rng.randint(0, h - 1)
            th = rng.randint(1, 4)
            bg[y : y + th, :, :] -= rng.uniform(3, 14)
    else:
        g = rng.randint(75, 130)
        bg = np.full((h, w, 3), (g, g, g), dtype=np.float32)

    noise = np.random.default_rng(rng.randint(0, 10**9)).normal(0, rng.uniform(2.5, 6.5), (h, w, 3))
    bg = np.clip(bg + noise, 0, 255).astype(np.uint8)
    return bg


def apply_color_jitter(bgr: np.ndarray, rng: random.Random) -> np.ndarray:
    hsv = cv2.cvtColor(bgr, cv2.COLOR_BGR2HSV).astype(np.float32)
    hsv[:, :, 1] = np.clip(hsv[:, :, 1] * rng.uniform(0.85, 1.18), 0, 255)
    hsv[:, :, 2] = np.clip(hsv[:, :, 2] * rng.uniform(0.80, 1.20), 0, 255)
    out = cv2.cvtColor(hsv.astype(np.uint8), cv2.COLOR_HSV2BGR)
    if rng.random() < 0.25:
        k = rng.choice([3, 5])
        out = cv2.GaussianBlur(out, (k, k), 0)
    return out


def paste_cutout_rgba(
    bg: np.ndarray, cutout_rgba: np.ndarray, cx: int, cy: int, scale: float, angle: float, rng: random.Random
) -> tuple[int, int, int, int] | None:
    """Rotate/scale RGBA cutout and alpha-blend onto bg. Returns tight bbox (x0, y0, x1, y1)."""
    ch, cw = cutout_rgba.shape[:2]
    nw = max(8, int(round(cw * scale)))
    nh = max(8, int(round(ch * scale)))
    resized = cv2.resize(cutout_rgba, (nw, nh), interpolation=cv2.INTER_AREA if scale < 1.0 else cv2.INTER_LINEAR)

    # Random flip (horizontal/vertical).
    if rng.random() < 0.5:
        resized = cv2.flip(resized, 1)
    if rng.random() < 0.35:
        resized = cv2.flip(resized, 0)

    # Rotate with expanded canvas so corners aren't clipped.
    rad = math.radians(angle)
    cos_a, sin_a = abs(math.cos(rad)), abs(math.sin(rad))
    rw = int(math.ceil(nw * cos_a + nh * sin_a))
    rh = int(math.ceil(nw * sin_a + nh * cos_a))
    m = cv2.getRotationMatrix2D((nw / 2.0, nh / 2.0), angle, 1.0)
    m[0, 2] += (rw - nw) / 2.0
    m[1, 2] += (rh - nh) / 2.0
    rot = cv2.warpAffine(resized, m, (rw, rh), flags=cv2.INTER_LINEAR, borderValue=(0, 0, 0, 0))

    # Light jitter on RGB only.
    rot_bgr = apply_color_jitter(rot[:, :, :3], rng)
    alpha = rot[:, :, 3].astype(np.float32) / 255.0

    # Feather edge slightly for natural compositing.
    alpha = cv2.GaussianBlur(alpha, (3, 3), 0)

    bh, bw = bg.shape[:2]
    x0 = cx - rw // 2
    y0 = cy - rh // 2
    x1 = x0 + rw
    y1 = y0 + rh

    # Intersect with bg bounds.
    bx0, by0 = max(0, x0), max(0, y0)
    bx1, by1 = min(bw, x1), min(bh, y1)
    if bx1 <= bx0 or by1 <= by0:
        return None

    ox0, oy0 = bx0 - x0, by0 - y0
    ox1, oy1 = ox0 + (bx1 - bx0), oy0 + (by1 - by0)

    a_crop = alpha[oy0:oy1, ox0:ox1]
    if (a_crop > 0.3).sum() < 400:
        return None

    # Subtle drop shadow shifted down-right.
    sx0, sy0 = max(0, bx0 + 4), max(0, by0 + 6)
    sx1, sy1 = min(bw, bx1 + 4), min(bh, by1 + 6)
    sa_w, sa_h = sx1 - sx0, sy1 - sy0
    if sa_w > 0 and sa_h > 0:
        shadow_a = cv2.GaussianBlur(a_crop[:sa_h, :sa_w], (9, 9), 0) * 0.32
        bg[sy0:sy1, sx0:sx1] = np.clip(
            bg[sy0:sy1, sx0:sx1].astype(np.float32) * (1.0 - shadow_a[:, :, None]), 0, 255
        ).astype(np.uint8)

    a3 = a_crop[:, :, None]
    roi = bg[by0:by1, bx0:bx1].astype(np.float32)
    fg = rot_bgr[oy0:oy1, ox0:ox1].astype(np.float32)
    bg[by0:by1, bx0:bx1] = np.clip(fg * a3 + roi * (1.0 - a3), 0, 255).astype(np.uint8)

    ys, xs = np.where(a_crop > 0.35)
    return (int(bx0 + xs.min()), int(by0 + ys.min()), int(bx0 + xs.max()), int(by0 + ys.max()))


def write_yolo_label(path: Path, boxes: list[tuple[int, int, int, int]], img_w: int, img_h: int) -> None:
    lines = []
    for x0, y0, x1, y1 in boxes:
        x0 = max(0, min(x0, img_w - 1))
        y0 = max(0, min(y0, img_h - 1))
        x1 = max(x0 + 1, min(x1, img_w))
        y1 = max(y0 + 1, min(y1, img_h))
        cx = ((x0 + x1) / 2.0) / img_w
        cy = ((y0 + y1) / 2.0) / img_h
        bw = (x1 - x0) / img_w
        bh = (y1 - y0) / img_h
        lines.append(f"0 {cx:.6f} {cy:.6f} {bw:.6f} {bh:.6f}")
    path.write_text("\n".join(lines) + ("\n" if lines else ""), encoding="utf-8")


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--photos", nargs="*", default=DEFAULT_PHOTOS)
    parser.add_argument("--out-cutouts", default="data/bottle_real_cutouts")
    parser.add_argument("--out-crops", default="data/bottle_real_crops")
    parser.add_argument("--augment-into", default=None, help="YOLO dataset root to add real cropped/composited samples into")
    parser.add_argument("--num-aug", type=int, default=40, help="Number of composited real-cutout images to add")
    parser.add_argument("--val-count", type=int, default=8, help="How many composited real images go into val split")
    parser.add_argument("--img-w", type=int, default=640)
    parser.add_argument("--img-h", type=int, default=480)
    parser.add_argument("--seed", type=int, default=2026)
    args = parser.parse_args()

    repo_root = Path(__file__).resolve().parent.parent
    out_cutouts = (repo_root / args.out_cutouts).resolve() if not Path(args.out_cutouts).is_absolute() else Path(args.out_cutouts)
    out_crops = (repo_root / args.out_crops).resolve() if not Path(args.out_crops).is_absolute() else Path(args.out_crops)
    out_cutouts.mkdir(parents=True, exist_ok=True)
    out_crops.mkdir(parents=True, exist_ok=True)

    manifest = []
    cutouts_rgba: list[tuple[str, np.ndarray]] = []
    real_full_frames: list[tuple[str, np.ndarray, tuple[int, int, int, int]]] = []
    preview_tiles = []

    for photo_str in args.photos:
        p = Path(photo_str)
        if not p.exists():
            raise FileNotFoundError(f"Photo not found: {p}")
        bgr, scale = load_bgr(p, max_side=1280)
        h, w = bgr.shape[:2]
        mask, (x, y, bw, bh) = find_bottle_mask_and_bbox(bgr)

        # Save tight RGBA cutout.
        cut_bgr = bgr[y : y + bh, x : x + bw]
        cut_a = mask[y : y + bh, x : x + bw]
        cut_rgba = np.dstack([cut_bgr, cut_a])
        cutout_path = out_cutouts / f"{p.stem}_cutout.png"
        cv2.imwrite(str(cutout_path), cut_rgba)
        cutouts_rgba.append((p.stem, cut_rgba))

        # Save tight RGB crop with small padding.
        pad = int(max(bw, bh) * 0.08)
        px0, py0 = max(0, x - pad), max(0, y - pad)
        px1, py1 = min(w, x + bw + pad), min(h, y + bh + pad)
        crop_path = out_crops / f"{p.stem}_crop.jpg"
        cv2.imwrite(str(crop_path), bgr[py0:py1, px0:px1], [cv2.IMWRITE_JPEG_QUALITY, 95])

        real_full_frames.append((p.stem, bgr, (x, y, x + bw, y + bh)))

        manifest.append(
            {
                "source": str(p),
                "cutout": str(cutout_path),
                "crop": str(crop_path),
                "work_size": [w, h],
                "bbox_xywh": [int(x), int(y), int(bw), int(bh)],
                "area_ratio": round(float((mask > 0).sum()) / float(w * h), 4),
            }
        )
        print(f"[cut] {p.name}: bbox=({x},{y},{bw},{bh}) cutout={cut_rgba.shape[1]}x{cut_rgba.shape[0]}")

        # Build checkerboard tile for visual preview.
        tile_s = 320
        tile = np.zeros((tile_s, tile_s, 3), dtype=np.uint8)
        for ty in range(0, tile_s, 16):
            for tx in range(0, tile_s, 16):
                c = 210 if ((tx // 16 + ty // 16) % 2 == 0) else 150
                tile[ty : ty + 16, tx : tx + 16] = c
        sc = min((tile_s - 20) / cut_rgba.shape[1], (tile_s - 20) / cut_rgba.shape[0])
        rw, rh = max(1, int(cut_rgba.shape[1] * sc)), max(1, int(cut_rgba.shape[0] * sc))
        res = cv2.resize(cut_rgba, (rw, rh), interpolation=cv2.INTER_AREA)
        ox, oy = (tile_s - rw) // 2, (tile_s - rh) // 2
        a = (res[:, :, 3:4].astype(np.float32) / 255.0)
        tile[oy : oy + rh, ox : ox + rw] = (res[:, :, :3] * a + tile[oy : oy + rh, ox : ox + rw] * (1.0 - a)).astype(np.uint8)
        cv2.putText(tile, p.stem[-6:], (8, 22), cv2.FONT_HERSHEY_SIMPLEX, 0.6, (20, 20, 20), 2)
        preview_tiles.append(tile)

    (out_cutouts / "manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    if preview_tiles:
        row = np.hstack(preview_tiles)
        cv2.imwrite(str(out_cutouts / "_preview.jpg"), row, [cv2.IMWRITE_JPEG_QUALITY, 92])
        print(f"[preview] {out_cutouts / '_preview.jpg'}")

    if args.augment_into:
        ds_root = (repo_root / args.augment_into).resolve() if not Path(args.augment_into).is_absolute() else Path(args.augment_into)
        for sp in ("train", "val"):
            (ds_root / "images" / sp).mkdir(parents=True, exist_ok=True)
            (ds_root / "labels" / sp).mkdir(parents=True, exist_ok=True)

        # 1) Also add the 5 original real photos resized to (img_w x img_h) with exact YOLO bbox.
        for idx, (stem, bgr, (x0, y0, x1, y1)) in enumerate(real_full_frames):
            sp = "val" if idx == 0 else "train"
            ih, iw = bgr.shape[:2]
            # Fit-resize (letterbox into img_w x img_h preserving aspect).
            s = min(args.img_w / iw, args.img_h / ih)
            nw, nh = int(round(iw * s)), int(round(ih * s))
            dx, dy = (args.img_w - nw) // 2, (args.img_h - nh) // 2
            canvas = np.full((args.img_h, args.img_w, 3), 114, dtype=np.uint8)
            canvas[dy : dy + nh, dx : dx + nw] = cv2.resize(bgr, (nw, nh), interpolation=cv2.INTER_AREA)
            nb = (int(round(x0 * s + dx)), int(round(y0 * s + dy)), int(round(x1 * s + dx)), int(round(y1 * s + dy)))
            name = f"real_orig_{stem}"
            cv2.imwrite(str(ds_root / "images" / sp / f"{name}.jpg"), canvas, [cv2.IMWRITE_JPEG_QUALITY, 93])
            write_yolo_label(ds_root / "labels" / sp / f"{name}.txt", [nb], args.img_w, args.img_h)

        # 2) Add composited real-cutout images on conveyor/tabletop backgrounds.
        rng = random.Random(args.seed)
        added_train = 0
        added_val = 0
        for i in range(args.num_aug):
            sp = "val" if i < args.val_count else "train"
            bg = make_conveyor_bg(rng, args.img_w, args.img_h)
            n_items = rng.choices([1, 2, 3], weights=[0.45, 0.4, 0.15])[0]
            boxes: list[tuple[int, int, int, int]] = []
            placed_centers: list[tuple[int, int]] = []
            for _ in range(n_items):
                _, cut = rng.choice(cutouts_rgba)
                target_max = rng.uniform(0.20, 0.38) * min(args.img_w, args.img_h)
                sc = target_max / max(cut.shape[0], cut.shape[1])
                angle = rng.uniform(-180.0, 180.0)
                for _try in range(12):
                    cx = rng.randint(int(args.img_w * 0.14), int(args.img_w * 0.86))
                    cy = rng.randint(int(args.img_h * 0.18), int(args.img_h * 0.82))
                    if all(math.hypot(cx - px, cy - py) > target_max * 0.9 for px, py in placed_centers):
                        placed_centers.append((cx, cy))
                        break
                box = paste_cutout_rgba(bg, cut, cx, cy, sc, angle, rng)
                if box is not None:
                    boxes.append(box)
            if not boxes:
                continue
            name = f"real_comp_{i:04d}"
            cv2.imwrite(str(ds_root / "images" / sp / f"{name}.jpg"), bg, [cv2.IMWRITE_JPEG_QUALITY, 92])
            write_yolo_label(ds_root / "labels" / sp / f"{name}.txt", boxes, args.img_w, args.img_h)
            if sp == "val":
                added_val += 1
            else:
                added_train += 1

        print(f"[dataset] added 5 real_orig + {added_train} train / {added_val} val real_comp -> {ds_root}")


if __name__ == "__main__":
    main()
