"""Train RF-DETR-Nano and RF-DETR-Small for 20 epochs on data/rfdetr_2cam_balanced."""
import json
import time
from pathlib import Path
from rfdetr import RFDETRNano, RFDETRSmall

ROOT = Path(r"c:\Users\DAO DUNG\Project\YOLOByteTrack")
DATASET = str(ROOT / "data" / "rfdetr_2cam_balanced")
BASE = ROOT / "models" / "base"
OUT_ROOT = ROOT / "scripts" / "runs" / "bench_2cam"

def run_one(name: str, cls, pretrain: Path, batch_size: int):
    out_dir = OUT_ROOT / f"rfdetr_{name}_20e"
    out_dir.mkdir(parents=True, exist_ok=True)
    print(f"=== START RF-DETR-{name} (20e, b={batch_size}) ===", flush=True)
    t0 = time.time()
    model = cls(pretrain_weights=str(pretrain))
    model.train(
        dataset_dir=DATASET,
        epochs=20,
        batch_size=batch_size,
        grad_accum_steps=1,
        lr=1e-4,
        lr_encoder=1.5e-5,
        output_dir=str(out_dir),
        num_workers=2,
        early_stopping=False,
        tensorboard=False,
    )
    elapsed = time.time() - t0
    print(f"=== DONE RF-DETR-{name}: elapsed={elapsed:.1f}s ===", flush=True)
    # Try saving summary metrics if log.txt exists
    log_path = out_dir / "log.txt"
    if log_path.exists():
        lines = [l for l in log_path.read_text(encoding="utf-8").splitlines() if l.strip()]
        if lines:
            print(f"LAST LOG: {lines[-1]}", flush=True)

if __name__ == "__main__":
    run_one("nano", RFDETRNano, BASE / "rf-detr-nano.pth", batch_size=8)
    run_one("small", RFDETRSmall, BASE / "rf-detr-small.pth", batch_size=4)
