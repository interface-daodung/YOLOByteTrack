"""Export D-FINE (n, s) and RF-DETR (nano, small) best checkpoints to ONNX on CPU."""
import os
import sys
from pathlib import Path
import torch
import onnx

ROOT = Path(r"c:\Users\DAO DUNG\Project\YOLOByteTrack")
RUNS = ROOT / "scripts" / "runs" / "bench_2cam"
OUT = ROOT / "models" / "bench_20e"
OUT.mkdir(parents=True, exist_ok=True)

def describe_onnx(path: Path):
    m = onnx.load(str(path))
    ins = [(i.name, [d.dim_value or d.dim_param for d in i.type.tensor_type.shape.dim], i.type.tensor_type.elem_type) for i in m.graph.input]
    outs = [(o.name, [d.dim_value or d.dim_param for d in o.type.tensor_type.shape.dim], o.type.tensor_type.elem_type) for o in m.graph.output]
    mb = path.stat().st_size / (1024 * 1024)
    print(f"OK {path.name} ({mb:.2f} MB)\n  IN : {ins}\n  OUT: {outs}", flush=True)

def export_dfine(name: str, cfg_rel: str, ckpt_path: Path, out_path: Path):
    print(f"=== EXPORT D-FINE-{name} ===", flush=True)
    dfine_root = r"c:\Users\DAO DUNG\Project\D-FINE"
    if dfine_root not in sys.path:
        sys.path.insert(0, dfine_root)
    from src.core import YAMLConfig
    import torch.nn as nn

    cfg = YAMLConfig(os.path.join(dfine_root, cfg_rel), resume=str(ckpt_path))
    if "HGNetv2" in cfg.yaml_cfg:
        cfg.yaml_cfg["HGNetv2"]["pretrained"] = False
    ckpt = torch.load(str(ckpt_path), map_location="cpu", weights_only=False)
    state = ckpt["ema"]["module"] if "ema" in ckpt else ckpt["model"]
    # Infer decoder FFN dim directly from checkpoint if needed (dfine_s uses 1024).
    ffn_key = "decoder.decoder.layers.0.linear1.weight"
    if ffn_key in state and "DFINETransformer" in cfg.yaml_cfg:
        cfg.yaml_cfg["DFINETransformer"]["dim_feedforward"] = int(state[ffn_key].shape[0])
    cfg.model.load_state_dict(state)

    class Wrap(nn.Module):
        def __init__(self):
            super().__init__()
            self.model = cfg.model.deploy().cpu().eval()
            self.post = cfg.postprocessor.deploy().cpu().eval()
        def forward(self, images, orig_target_sizes):
            return self.post(self.model(images), orig_target_sizes)

    model = Wrap().eval()
    data = torch.rand(1, 3, 640, 640)
    size = torch.tensor([[640, 640]], dtype=torch.int64)
    with torch.no_grad():
        _ = model(data, size)
    torch.onnx.export(
        model,
        (data, size),
        str(out_path),
        input_names=["images", "orig_target_sizes"],
        output_names=["labels", "boxes", "scores"],
        opset_version=17,
        dynamo=False,
        do_constant_folding=True,
    )
    describe_onnx(out_path)

def export_rfdetr(name: str, cls, ckpt_path: Path, out_path: Path):
    print(f"=== EXPORT RF-DETR-{name} ===", flush=True)
    tmp_dir = OUT / f"_tmp_rfdetr_{name}"
    tmp_dir.mkdir(parents=True, exist_ok=True)
    model = cls(pretrain_weights=str(ckpt_path), num_classes=11)
    model.model.model = model.model.model.cpu().eval()
    res = model.export(
        output_dir=str(tmp_dir),
        opset_version=17,
        verbose=False,
        batch_size=1,
        output_name=out_path.name,
    )
    exported = Path(res)
    if exported.exists() and exported.resolve() != out_path.resolve():
        import shutil
        shutil.move(str(exported), str(out_path))
    if tmp_dir.exists():
        import shutil
        shutil.rmtree(str(tmp_dir), ignore_errors=True)
    describe_onnx(out_path)

if __name__ == "__main__":
    os.environ["CUDA_VISIBLE_DEVICES"] = ""  # export cleanly on CPU without fighting LW-DETR on GPU
    if not (OUT / "dfine_n_20e.onnx").exists():
        export_dfine("n", r"configs\dfine\bench_dfine_n.yml", RUNS / "dfine_n_20e" / "best_stg2.pth", OUT / "dfine_n_20e.onnx")
    export_dfine("s", r"configs\dfine\bench_dfine_s.yml", RUNS / "dfine_s_20e" / "best_stg2.pth", OUT / "dfine_s_20e.onnx")
    from rfdetr import RFDETRNano, RFDETRSmall
    export_rfdetr("nano", RFDETRNano, RUNS / "rfdetr_nano_20e" / "checkpoint_best_total.pth", OUT / "rfdetr_nano_20e.onnx")
    export_rfdetr("small", RFDETRSmall, RUNS / "rfdetr_small_20e" / "checkpoint_best_total.pth", OUT / "rfdetr_small_20e.onnx")
