"""Script huấn luyện / fine-tune model YOLO cho bài toán đếm sản phẩm trên băng chuyền."""

import argparse
from pathlib import Path
from ultralytics import YOLO


def main() -> None:
    parser = argparse.ArgumentParser(description="Train YOLO model for conveyor product detection")
    parser.add_argument("--model", type=str, default="yolo11n.pt", help="Pretrained base model (.pt)")
    parser.add_argument("--data", type=str, default="dataset.yaml", help="Path to dataset.yaml")
    parser.add_argument("--epochs", type=int, default=50, help="Number of training epochs")
    parser.add_argument("--imgsz", type=int, default=640, help="Input image size")
    parser.add_argument("--batch", type=int, default=16, help="Batch size")
    parser.add_argument("--device", type=str, default="0", help="Device: '0' for GPU, 'cpu' for CPU")
    args = parser.parse_args()

    data_path = Path(args.data)
    if not data_path.exists():
        raise FileNotFoundError(f"Không tìm thấy file cấu hình dataset: {data_path.resolve()}")

    model = YOLO(args.model)
    results = model.train(
        data=str(data_path),
        epochs=args.epochs,
        imgsz=args.imgsz,
        batch=args.batch,
        device=args.device,
        project=str(Path(__file__).resolve().parent / "runs" / "detect"),
        name="conveyor_train",
        exist_ok=True,
    )
    print(f"Huấn luyện hoàn tất. Kết quả lưu tại: {results.save_dir}")


if __name__ == "__main__":
    main()
