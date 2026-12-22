"""Script export model YOLO (.pt) sang chuẩn ONNX để C# (OnnxRuntime) sử dụng."""

import argparse
import shutil
from pathlib import Path
from ultralytics import YOLO


def main() -> None:
    parser = argparse.ArgumentParser(description="Export YOLO .pt model to ONNX for C# engine")
    parser.add_argument(
        "--weights",
        type=str,
        default="runs/detect/conveyor_train/weights/best.pt",
        help="Path to trained .pt weights (hoặc yolo11n.pt để test nhanh)",
    )
    parser.add_argument("--imgsz", type=int, default=640, help="Input image size (square)")
    parser.add_argument("--opset", type=int, default=17, help="ONNX opset version")
    parser.add_argument(
        "--output",
        type=str,
        default="../models/best.onnx",
        help="Destination path for C# engine",
    )
    args = parser.parse_args()

    weights_path = Path(args.weights)
    if not weights_path.exists():
        # Nếu dùng tên model pretrained (vd: yolo11n.pt), ultralytics sẽ tự tải về
        print(f"Đang tải hoặc load model: {args.weights}")

    model = YOLO(args.weights)
    exported_path = Path(
        model.export(
            format="onnx",
            imgsz=args.imgsz,
            opset=args.opset,
            simplify=True,
            dynamic=False,
        )
    )

    dest_path = Path(args.output).resolve()
    dest_path.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(exported_path, dest_path)
    print(f"Đã export và copy model ONNX cho C# tại: {dest_path}")


if __name__ == "__main__":
    main()
