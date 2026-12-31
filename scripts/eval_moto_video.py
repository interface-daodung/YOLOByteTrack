"""Đánh giá model ONNX 11 class trên video 3D bằng nhãn tự sinh từ scene.

Ví dụ:
  node tools/paintline3d/label_video.mjs
  python scripts/eval_moto_video.py --onnx models/yoloSmoto.onnx \
      --video data/paint_conveyor.mp4 --labels data/moto_video_labels.json \
      --save-dir data/eval_moto --conf 0.3

In ra recall/precision từng class (IoU 0.5) và lưu ảnh vẽ GT (xanh) + detection
(màu) mỗi 30 frame để kiểm tra bằng mắt.
"""

import argparse
import json
from collections import defaultdict
from pathlib import Path

import cv2
import numpy as np

CLASS_NAMES = [
    "COVER_HANDLE_FRONT", "OVER_HEAD_LIGHT", "COVER_MASK", "COVER_FRONT_SHIELD",
    "FENDER_FRONT", "COVER_SIDE_UPR_LH", "COVER_SIDE_UPR_RH", "COVER_BODY_LH",
    "COVER_BODY_RH", "COVER_CENTER", "COVER_TAIL_LIGHT",
]
COLORS = [
    (255, 56, 56), (255, 157, 151), (255, 112, 31), (255, 178, 29), (207, 210, 49),
    (72, 249, 10), (146, 204, 23), (61, 219, 134), (26, 147, 52), (0, 212, 187),
    (44, 153, 168),
]


def letterbox(img, size):
    h, w = img.shape[:2]
    scale = min(size / w, size / h)
    nw, nh = int(round(w * scale)), int(round(h * scale))
    resized = cv2.resize(img, (nw, nh))
    padded = np.full((size, size, 3), 114, np.uint8)
    padded[:nh, :nw] = resized
    return padded, scale


def decode_yolox(output, input_size, conf):
    out = np.asarray(output).reshape(-1, output.shape[-1])
    num_classes = out.shape[1] - 5
    boxes, scores, class_ids = [], [], []
    idx = 0
    for stride in (8, 16, 32):
        grid = input_size // stride
        for gy in range(grid):
            for gx in range(grid):
                if idx >= out.shape[0]:
                    break
                row = out[idx]
                obj = float(row[4])
                cls = row[5:5 + num_classes]
                cid = int(np.argmax(cls))
                score = obj * float(cls[cid])
                if score >= conf:
                    cx = (float(row[0]) + gx) * stride
                    cy = (float(row[1]) + gy) * stride
                    w = float(np.exp(row[2])) * stride
                    h = float(np.exp(row[3])) * stride
                    boxes.append([cx - w / 2, cy - h / 2, w, h])
                    scores.append(score)
                    class_ids.append(cid)
                idx += 1
    return boxes, scores, class_ids


def nms(boxes, scores, iou):
    if not boxes:
        return []
    idxs = cv2.dnn.NMSBoxes(boxes, scores, 0.0, iou)
    return [int(i) for i in np.asarray(idxs).reshape(-1)]


def iou(a, b):
    ax1, ay1, aw, ah = a
    bx1, by1, bw, bh = b
    ix1, iy1 = max(ax1, bx1), max(ay1, by1)
    ix2, iy2 = min(ax1 + aw, bx1 + bw), min(ay1 + ah, by1 + bh)
    iw, ih = max(0.0, ix2 - ix1), max(0.0, iy2 - iy1)
    inter = iw * ih
    return inter / max(1e-9, aw * ah + bw * bh - inter)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--onnx", default="models/yolox_tiny_ultra_1000_100e.onnx")
    ap.add_argument("--video", default="data/paint_conveyor.mp4")
    ap.add_argument("--labels", default="data/moto_video_labels.json")
    ap.add_argument("--save-dir", default="data/eval_moto")
    ap.add_argument("--conf", type=float, default=0.3)
    ap.add_argument("--nms", type=float, default=0.45)
    ap.add_argument("--match-iou", type=float, default=0.5)
    ap.add_argument("--max-frames", type=int, default=0)
    ap.add_argument("--input-size", type=int, default=0, help="mặc định đọc từ file ONNX")
    args = ap.parse_args()

    root = Path(__file__).resolve().parent.parent
    resolve = lambda p: Path(p) if Path(p).is_absolute() else root / p
    onnx_path, video_path, labels_path = resolve(args.onnx), resolve(args.video), resolve(args.labels)
    save_dir = resolve(args.save_dir)
    save_dir.mkdir(parents=True, exist_ok=True)

    net = cv2.dnn.readNetFromONNX(str(onnx_path))
    blob_size = args.input_size or None
    if blob_size is None:
        import onnx
        dims = onnx.load(str(onnx_path)).graph.input[0].type.tensor_type.shape.dim
        blob_size = int(dims[3].dim_value or dims[2].dim_value)
    print(f"input size: {blob_size}")
    labels = json.loads(labels_path.read_text())
    frame_labels = {item["frame"]: item["boxes"] for item in labels["items"]}

    cap = cv2.VideoCapture(str(video_path))
    if not cap.isOpened():
        raise SystemExit(f"Không mở được video: {video_path}")

    tp = defaultdict(int)
    fp = defaultdict(int)
    fn = defaultdict(int)
    det_total = 0
    frame_idx = 0
    while True:
        ok, img = cap.read()
        if not ok:
            break
        if args.max_frames and frame_idx >= args.max_frames:
            break
        padded, scale = letterbox(img, blob_size)
        blob = cv2.dnn.blobFromImage(padded, 1.0, (blob_size, blob_size), swapRB=False, crop=False)
        net.setInput(blob)
        output = net.forward()

        boxes, scores, class_ids = decode_yolox(output, blob_size, args.conf)
        keep = nms(boxes, scores, args.nms)
        dets = []
        for i in keep:
            x, y, bw, bh = boxes[i]
            dets.append({
                "box": (x / scale, y / scale, bw / scale, bh / scale),
                "score": scores[i],
                "class_id": class_ids[i],
            })
        det_total += len(dets)

        gts = frame_labels.get(frame_idx, [])
        used = set()
        for gt in gts:
            gbox = (gt["x1"], gt["y1"], gt["x2"] - gt["x1"], gt["y2"] - gt["y1"])
            best, best_iou = None, 0.0
            for i, d in enumerate(dets):
                if i in used or d["class_id"] != gt["classId"]:
                    continue
                v = iou(gbox, d["box"])
                if v > best_iou:
                    best, best_iou = i, v
            if best is not None and best_iou >= args.match_iou:
                used.add(best)
                tp[gt["classId"]] += 1
            else:
                fn[gt["classId"]] += 1
        for i, d in enumerate(dets):
            if i not in used:
                fp[d["class_id"]] += 1

        if frame_idx % 30 == 0:
            vis = img.copy()
            for gt in gts:
                cv2.rectangle(vis, (int(gt["x1"]), int(gt["y1"])), (int(gt["x2"]), int(gt["y2"])), (0, 255, 0), 1)
            for d in dets:
                x, y, w, h = (int(v) for v in d["box"])
                c = COLORS[d["class_id"] % len(COLORS)]
                cv2.rectangle(vis, (x, y), (x + w, y + h), c, 2)
                cv2.putText(vis, f"{d['class_id']} {d['score']:.2f}", (x, max(10, y - 3)),
                            cv2.FONT_HERSHEY_SIMPLEX, 0.4, c, 1, cv2.LINE_AA)
            cv2.imwrite(str(save_dir / f"frame_{frame_idx:04d}.jpg"), vis)

        frame_idx += 1

    cap.release()
    print(f"frames={frame_idx} detections={det_total} onnx={onnx_path.name} conf={args.conf}")
    all_tp = all_fp = all_fn = 0
    for cid, name in enumerate(CLASS_NAMES):
        t, f, n = tp[cid], fp[cid], fn[cid]
        all_tp += t; all_fp += f; all_fn += n
        rec = t / max(1, t + n)
        prec = t / max(1, t + f)
        print(f"  [{cid:2d}] {name:22s} TP={t:4d} FP={f:4d} FN={n:4d}  recall={rec:5.1%}  precision={prec:5.1%}")
    print(f"OVERALL recall={all_tp / max(1, all_tp + all_fn):.1%} precision={all_tp / max(1, all_tp + all_fp):.1%}")
    print(f"Ảnh kiểm tra: {save_dir}")


if __name__ == "__main__":
    main()
