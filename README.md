# YOLOByteTrack — Hệ Thống Camera Đếm Linh Kiện Trên Dây Chuyền Treo Móc Chùm

Hệ thống nhận diện và đếm linh kiện vỏ xe máy theo thời gian thực trên **dây chuyền sơn treo móc chùm** sử dụng **C# (.NET 8)** làm động cơ chính (inference + tracking + counting) và **Python** trong thư mục `scripts/` để huấn luyện/xuất model **YOLOX ONNX**.

---

## 1. Kiến trúc hệ thống

```text
[tools/paintline3d + tools/moto_parts3d]     [scripts/ + tools/YOLOX (Python)]          [C# Main Engine (.NET 8)]
  11 model .glb ──▶ data/paint_conveyor.mp4    make moto-dataset ──▶ make train-moto      appsettings.json
                └──▶ data/moto_parts_dataset        │                                           │
                                                    ▼                                           ▼
                                             models/yoloSmoto*.onnx ──▶ [VideoSources/] ──▶ [YoloOnnxDetector] ──▶ [ByteTracker (C#)] ──▶ [LineCounter]
                                             (models/yolox_s.onnx: base)  (USB/RTSP/File)     (OnnxRuntime)         (Kalman + IoU)         (Đếm qua vạch)
```

* **Động cơ chính (C#):** Không phụ thuộc Python khi chạy thực tế. Sử dụng `Intel.ML.OnnxRuntime.OpenVino` (ONNX Runtime + OpenVINO Execution Provider cho CPU/iGPU Intel) và `OpenCvSharp4`.
* **Thư mục `VideoSources/`:** Hỗ trợ **Webcam USB**, **Camera IP (RTSP)** và **Video File (`.mp4`/`.avi`)**, chuyển đổi qua `appsettings.json` hoặc dashboard.
* **11 lớp linh kiện vỏ xe máy:**
  `COVER_HANDLE_FRONT`, `OVER_HEAD_LIGHT`, `COVER_MASK`, `COVER_FRONT_SHIELD`, `FENDER_FRONT`, `COVER_SIDE_UPR_LH`, `COVER_SIDE_UPR_RH`, `COVER_BODY_LH`, `COVER_BODY_RH`, `COVER_CENTER`, `COVER_TAIL_LIGHT`.

---

## 2. Cấu trúc thư mục dự án

```text
YOLOByteTrack/
├── assets/
│   ├── models/moto_parts/          # 11 model 3D .glb linh kiện vỏ xe máy
│   ├── moto_parts_preview.png      # Ảnh xem trước 11 linh kiện
│   └── paint_conveyor_preview.*    # Ảnh xem trước dây chuyền treo móc chùm
│
├── scripts/                        # [PYTHON] Chuẩn bị dữ liệu, đánh giá & train YOLOX
│   ├── prepare_yolox_dataset.py    # Chuyển dataset YOLO -> COCO cho YOLOX
│   ├── eval_moto_video.py          # Chấm điểm model trên data/paint_conveyor.mp4
│   ├── models.json                 # Manifest tải model nền từ Hugging Face
│   ├── requirements.txt
│   └── dev/                        # Script PowerShell cho Makefile
│
├── models/                         # Chứa file model .onnx (không nằm trong git)
│   ├── yoloSmoto.onnx              # YOLOX-S 640 · 11 lớp (mặc định)
│   ├── yoloSmotoS416.onnx          # YOLOX-S 416 · 11 lớp (cân bằng tốc độ/độ chính xác)
│   ├── yoloSmotoNano.onnx          # YOLOX-Nano 416 · 11 lớp (nhẹ nhất)
│   └── yolox_s.onnx                # YOLOX-S COCO pretrained (model nền để train tiếp)
│
├── data/
│   ├── paint_conveyor.mp4          # Video mẫu dây chuyền sơn treo móc chùm
│   ├── moto_parts_dataset/         # Dataset YOLO 11 lớp tự sinh từ 3D
│   ├── yolox_moto_dataset/         # Dataset định dạng COCO cho YOLOX
│   └── moto_video_labels.json      # Nhãn ground truth tự sinh theo frame
│
├── src/                            # [C# SOLUTION] Động cơ chính
│   ├── YOLOByteTrack.slnx
│   ├── YOLOByteTrack.App/
│   │   ├── appsettings.json        # Cấu hình nguồn video, model, tọa độ vạch đếm
│   │   ├── Program.cs
│   │   ├── VideoSources/           # Webcam USB, RTSP, VideoFile
│   │   ├── Detection/              # YoloOnnxDetector (hỗ trợ YOLOX / YOLOv8 auto)
│   │   ├── Tracking/               # ByteTracker thuần C#
│   │   ├── Counting/               # LineCounter & ghi log CSV
│   │   ├── Visualization/          # Vẽ BBox, Track ID, trail, vạch đếm
│   │   └── Web/                    # Dashboard MJPEG + REST API (Kestrel)
│   └── YOLOByteTrack.Tests/
│
├── tools/
│   ├── paintline3d/                # Studio 3D dây chuyền treo móc chùm + render video/dataset
│   ├── moto_parts3d/               # Script sinh 11 file .glb linh kiện vỏ xe máy
│   ├── YOLOX/                      # Codebase YOLOX fine-tune
│   └── mediamtx/                   # RTSP server (tự tải, dùng cho camera giả)
│
├── Makefile
├── setup.ps1
└── README.md
```

---

## 3. Yêu cầu môi trường & Cài đặt nhanh

* [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0), Node.js, `ffmpeg`, Python 3.10+.
* *(Tùy chọn)* `Model:OpenVinoDevice`: `GPU` (Intel iGPU, mặc định), `CPU` hoặc để trống để tắt OpenVINO.

```powershell
.\setup.ps1          # hoặc: make setup
```

`setup` sẽ kiểm tra toolchain, tạo `scripts/.venv` + cài `hf` CLI, chạy `npm ci` trong `tools/paintline3d`, tải **MediaMTX**, render `data/paint_conveyor.mp4` nếu thiếu, kéo model nền trong `scripts/models.json`, và build ứng dụng C#.

---

## 4. Chạy demo camera RTSP giả + Web Dashboard

```powershell
make up        # bật MediaMTX + ffmpeg (data/paint_conveyor.mp4) + app đếm + dashboard
make status    # xem process, port và số đếm trực tiếp
make logs      # theo dõi log
make down      # dừng toàn bộ
```

* Luồng RTSP: `rtsp://admin:123456@127.0.0.1:554/stream` (hoặc `192.168.1.100:554/stream` nếu chạy `make ip-alias`).
* Dashboard: `http://127.0.0.1:8090/` (đổi cổng bằng `DASHBOARD_URL=http://127.0.0.1:9000/`).

### API chính của Dashboard

| Endpoint | Mô tả |
| --- | --- |
| `GET /` | Trang giám sát (khung hình + số đếm + sự kiện) |
| `GET /stream.mjpg` | Luồng MJPEG đã vẽ BBox, track ID, vạch đếm |
| `GET /snapshot.jpg` | Ảnh JPEG mới nhất |
| `GET /api/stats` | JSON: tổng đếm, theo lớp, FPS, track… |
| `POST /api/reset` | Đặt lại bộ đếm về 0 |
| `GET /api/source` / `POST /api/source` | Xem / đổi link RTSP đang chạy |
| `GET /api/config` / `POST /api/config` | Xem / chỉnh cấu hình demo lúc đang chạy |
| `POST /api/config/reset` | Đưa cấu hình demo về mặc định |
| `GET /view?src=<link>` / `GET /raw.mjpg?src=<link>` | Xem stream thô không nhận diện |

---

## 5. Studio 3D dây chuyền treo móc chùm & Train model

```powershell
make paintline-view     # mở giao diện 3D đặt góc camera (http://127.0.0.1:8095/?ui=1)
make paintline-render   # render data/paint_conveyor.mp4 từ scene 3D
make moto-dataset       # sinh dataset 11 lớp vào data/moto_parts_dataset
make train-moto         # convert COCO -> train YOLOX-S 11 lớp -> models/yoloSmoto.onnx
make label-moto-video   # tạo nhãn ground truth từng frame cho data/paint_conveyor.mp4
make eval-moto          # chấm điểm models/yoloSmoto.onnx trên video dây chuyền
```

Chi tiết từng tool xem trong [`tools/paintline3d/README.md`](tools/paintline3d/README.md), [`tools/moto_parts3d/README.md`](tools/moto_parts3d/README.md) và [`models/README.md`](models/README.md).
