"""Chuyển dataset YOLO (images/labels train,val) sang chuẩn COCO mà YOLOX dùng.

Kết quả:
  data/yolox_dataset/
    annotations/instances_train2017.json
    annotations/instances_val2017.json
    train2017/*.jpg
    val2017/*.jpg
"""

import argparse
import json
import shutil
from pathlib import Path

from PIL import Image


def convert_split(src: Path, dst: Path, ann_path: Path, split: str, class_name: str) -> None:
    img_src = src / "images" / split
    lbl_src = src / "labels" / split
    img_dst = dst / ("train2017" if split == "train" else "val2017")
    img_dst.mkdir(parents=True, exist_ok=True)
    ann_path.parent.mkdir(parents=True, exist_ok=True)

    image_files = sorted(
        p for p in img_src.iterdir() if p.suffix.lower() in {".jpg", ".jpeg", ".png", ".bmp"}
    )
    if not image_files:
        raise FileNotFoundError(f"Không có ảnh trong {img_src}")

    images = []
    annotations = []
    ann_id = 1

    for img_id, img_path in enumerate(image_files, start=1):
        out_img = img_dst / img_path.name
        if not out_img.exists() or out_img.stat().st_size != img_path.stat().st_size:
            shutil.copy2(img_path, out_img)

        with Image.open(img_path) as im:
            width, height = im.size

        images.append(
            {
                "id": img_id,
                "file_name": img_path.name,
                "width": width,
                "height": height,
            }
        )

        lbl_path = lbl_src / (img_path.stem + ".txt")
        if not lbl_path.exists():
            continue
        for line in lbl_path.read_text(encoding="utf-8").splitlines():
            parts = line.split()
            if len(parts) < 5:
                continue
            cx, cy, bw, bh = (float(v) for v in parts[1:5])
            x = (cx - bw / 2.0) * width
            y = (cy - bh / 2.0) * height
            w = bw * width
            h = bh * height
            x = max(0.0, min(x, width - 1.0))
            y = max(0.0, min(y, height - 1.0))
            w = max(0.0, min(w, width - x))
            h = max(0.0, min(h, height - y))
            if w <= 0 or h <= 0:
                continue
            annotations.append(
                {
                    "id": ann_id,
                    "image_id": img_id,
                    "category_id": 1,
                    "bbox": [x, y, w, h],
                    "area": w * h,
                    "iscrowd": 0,
                }
            )
            ann_id += 1

    coco = {
        "info": {"description": f"conveyor {split} split for YOLOX"},
        "licenses": [],
        "images": images,
        "annotations": annotations,
        "categories": [{"id": 1, "name": class_name, "supercategory": class_name}],
    }
    ann_path.write_text(json.dumps(coco), encoding="utf-8")
    print(
        f"[{split}] images={len(images)} annotations={len(annotations)} -> {ann_path}"
    )


def main() -> None:
    parser = argparse.ArgumentParser()
    parser.add_argument("--source", default="data/dataset")
    parser.add_argument("--output", default="data/yolox_dataset")
    parser.add_argument("--class-name", default="product")
    args = parser.parse_args()

    repo_root = Path(__file__).resolve().parent.parent
    src = (repo_root / args.source).resolve() if not Path(args.source).is_absolute() else Path(args.source)
    dst = (repo_root / args.output).resolve() if not Path(args.output).is_absolute() else Path(args.output)

    for split in ("train", "val"):
        convert_split(src, dst, dst / "annotations" / f"instances_{split}2017.json", split, args.class_name)


if __name__ == "__main__":
    main()
