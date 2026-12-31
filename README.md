# YOLOByteTrack — Hệ thống đếm linh kiện vỏ xe máy trên dây chuyền sơn treo móc chùm

Hệ thống nhận diện và đếm linh kiện vỏ xe máy theo thời gian thực trên **dây chuyền sơn treo móc chùm**:

- **Động cơ chính (C# / .NET 8):** nhận video → chạy model **YOLOX ONNX** → tracking **ByteTrack** thuần C# → đếm vật qua **vạch ảo** → ghi log CSV → hiển thị cửa sổ OpenCV và/hoặc **web dashboard** (MJPEG + REST API).
- **Python (`scripts/` + `tools/YOLOX/`):** chuyển đổi dataset, huấn luyện/fine-tune YOLOX, xuất model `.onnx` và chấm điểm trên video.
- **Studio 3D (`tools/paintline3d/`, `tools/moto_parts3d/`):** dựng dây chuyền ảo từ 11 model `.glb` linh kiện, render video demo `data/paint_conveyor.mp4` và tự sinh dataset 11 lớp (không cần gán nhãn tay).

> Khi chạy thực tế, ứng dụng **không phụ thuộc Python**. Python/Node chỉ cần cho khâu render 3D, sinh dataset và train model.

---

## Mục lục

1. [Tính năng nổi bật](#1-tính-năng-nổi-bật)
2. [Kiến trúc & luồng dữ liệu](#2-kiến-trúc--luồng-dữ-liệu)
3. [Cấu trúc thư mục dự án](#3-cấu-trúc-thư-mục-dự-án)
4. [Yêu cầu môi trường](#4-yêu-cầu-môi-trường)
5. [Cài đặt nhanh](#5-cài-đặt-nhanh)
6. [Chạy demo trong 1 lệnh](#6-chạy-demo-trong-1-lệnh)
7. [Cách dùng chi tiết](#7-cách-dùng-chi-tiết)
8. [Quy trình 3D → Dataset → Train → Đánh giá](#8-quy-trình-3d--dataset--train--đánh-giá)
9. [Danh mục model](#9-danh-mục-model)
10. [Build backend & chạy test](#10-build-backend--chạy-test)
11. [Xử lý sự cố thường gặp](#11-xử-lý-sự-cố-thường-gặp)
12. [Tài liệu liên quan](#12-tài-liệu-liên-quan)

---

## 1. Tính năng nổi bật

- **Nhận diện 11 lớp linh kiện vỏ xe máy:** `COVER_HANDLE_FRONT`, `OVER_HEAD_LIGHT`, `COVER_MASK`, `COVER_FRONT_SHIELD`, `FENDER_FRONT`, `COVER_SIDE_UPR_LH`, `COVER_SIDE_UPR_RH`, `COVER_BODY_LH`, `COVER_BODY_RH`, `COVER_CENTER`, `COVER_TAIL_LIGHT`.
- **Hỗ trợ model YOLOX và YOLOv8/YOLO11 ONNX** (`Model:Format = auto` tự nhận dạng theo shape output).
- **Nhiều nguồn video:** Webcam USB, camera IP **RTSP**, **VideoFile** (`.mp4`/`.avi`), và chế độ **Video Benchmark 2 camera đồng bộ** (`paint_conveyor_cam1.mp4` + `paint_conveyor_cam2.mp4`).
- **ByteTrack C# thuần:** lọc detection theo 2 ngưỡng (high/low), gán track bằng Kalman + IoU, giữ ID qua các frame bị mất, vẽ vệt di chuyển (trail).
- **Bộ đếm qua vạch ảo:** vạch dọc/ngang, 4 hướng (`LeftToRight`, `RightToLeft`, `TopToBottom`, `BottomToTop`) hoặc `Any`; ghi log sự kiện ra CSV.
- **Đếm 2 camera + fusion:** ở chế độ video đồng bộ có thể chạy 2 detector/tracker/bộ đếm (Cam 1 `front_line`, Cam 2 `front_line_close`) và hợp nhất kết quả.
- **Web Dashboard (ASP.NET Core Kestrel):** xem MJPEG realtime, thống kê theo lớp, đổi model / thiết bị suy luận / nguồn RTSP / chế độ chạy, chạy benchmark, xem Ground Truth, xem stream thô.
- **Tối ưu thiết bị:** mặc định dùng **DirectML** (CPU, VGA NVIDIA/AMD/Intel, iGPU Intel); có thể build bằng **OpenVINO** (`-p:OnnxBackend=OpenVINO`). Tự chọn số luồng CPU hợp lý, có công cụ `--machine` / `--probe` để đo và gợi ý cấu hình.
- **Sinh dữ liệu tổng hợp từ 3D:** 11 model `.glb` → ảnh + nhãn YOLO/COCO tự động → train YOLOX → xuất ONNX → đánh giá lại trên video dây chuyền.

---

## 2. Kiến trúc & luồng dữ liệu

```text
┌───────────────────────────── NHÁNH HUẤN LUYỆN / DỮ LIỆU (offline) ─────────────────────────────┐
│                                                                                              │
│  assets/models/moto_parts/*.glb (11 model 3D)                                                │
│        │  tools/moto_parts3d/export_and_preview.mjs                                          │
│        ▼                                                                                     │
│  tools/paintline3d/scene.js (cảnh dây chuyền treo móc chùm)                                  │
│        ├─ render.mjs        ──▶ data/paint_conveyor.mp4 (video demo / nguồn RTSP giả)        │
│        ├─ render_parallel.mjs --two-cam ──▶ paint_conveyor_cam1.mp4 + cam2.mp4               │
│        ├─ render_dataset.mjs ──▶ data/moto_parts_dataset (ảnh + nhãn YOLO 11 lớp)            │
│        ├─ label_video.mjs   ──▶ data/moto_video_labels.json (GT từng frame)                  │
│        └─ stream_2cam_rtsp.mjs (phát 2 camera giả qua RTSP)                                  │
│                                                                                              │
│  scripts/prepare_yolox_dataset.py (YOLO → COCO) → tools/YOLOX (train/fine-tune)              │
│        └─ scripts/dev/train-yolox-moto.ps1 ──▶ models/yoloSmoto*.onnx                        │
│  scripts/eval_moto_video.py (chấm recall/precision trên video)                               │
└──────────────────────────────────────────────────────────────────────────────────────────────┘

┌───────────────────────────── NHÁNH CHẠY REALTIME (C# .NET 8) ────────────────────────────────┐
│                                                                                              │
│  VideoSources/                Detection/          Tracking/        Counting/                  │
│  ├─ WebcamSource      ─┐      YoloOnnxDetector    ByteTracker      LineCounter               │
│  ├─ RtspSource         ├──▶   (ONNX Runtime:      (Kalman +        DualCamFusionCounter      │
│  ├─ VideoFileSource    │      DirectML/OpenVINO)  IoU 2 tầng)      ProductLogService (CSV)   │
│  ├─ DualVideoFileSource│            │                  │                 │                   │
│  └─ SwitchableVideoSource           ▼                  ▼                 ▼                   │
│                               DetectionResult     STrack list      CountEvent                 │
│                                        │              │                 │                   │
│                                        └──────────────┴─────────────────┘                   │
│                                                       ▼                                      │
│                     Visualization/ (FrameRenderer, PreviewEncoderWorker)                     │
│                     Web/ (DashboardServer + DashboardPage MJPEG/API)                         │
│                     Display: cửa sổ OpenCV (--no-window để tắt)                              │
└──────────────────────────────────────────────────────────────────────────────────────────────┘
```

**Giải thích từng tầng khi chạy:**

| Tầng | Class chính | Nhiệm vụ |
| --- | --- | --- |
| Nguồn video | `VideoSourceFactory`, `WebcamSource`, `RtspSource`, `VideoFileSource`, `DualVideoFileSource`, `SwitchableVideoSource` | Mở nguồn video, đọc frame; `SwitchableVideoSource` cho phép đổi nguồn RTSP khi đang chạy từ dashboard. Chế độ `video` đọc cặp cam1/cam2 theo cùng frame index. |
| Suy luận | `SwitchableDetector`, `YoloOnnxDetector` | Tiền xử lý letterbox, chạy ONNX Runtime, hậu xử lý (giải mã box YOLOX / YOLOv8, NMS, lọc `MinAspectRatio`, `MaxAreaRatio`, containment suppression). Hỗ trợ đổi model/thiết bị nóng. |
| Tracking | `ByteTracker`, `STrack`, `TrackTrailStore` | Duy trì ID ổn định cho từng linh kiện qua các frame; lưu vệt chuyển động để vẽ trail và tính quãng đường. |
| Đếm | `LineCounter`, `DualCamFusionCounter`, `ProductLogService`, `PaintlineGroundTruth` | Phát hiện track đi qua vạch ảo theo đúng hướng, tăng bộ đếm tổng/theo lớp, ghi CSV; hợp nhất 2 camera; so sánh với ground truth trong chế độ video. |
| Hiển thị | `FrameRenderer`, `PreviewEncoderWorker` | Vẽ BBox, ID, tên lớp, vạch đếm, trail, HUD FPS; encode JPEG bất đồng bộ ở luồng nền để không làm chậm inference. |
| Web | `DashboardServer`, `DashboardPage`, `DashboardState`, `RawStreamPage` | Kestrel phục vụ trang giám sát, MJPEG (`/stream.mjpg`, `/cam2.mjpg`), REST API đổi cấu hình/model/thiết bị/nguồn/mode, benchmark. |

---

## 3. Cấu trúc thư mục dự án

```text
YOLOByteTrack/
├── Makefile                         # Điểm vào nhanh (Windows + GNU make + PowerShell scripts/dev)
├── setup.ps1                        # Wrapper gọi scripts/dev/setup.ps1
├── README.md
│
├── assets/
│   ├── models/moto_parts/           # 11 file .glb: 9 mẫu linh kiện + 2 bản lật LH/RH
│   ├── moto_parts_preview.png       # Ảnh xem trước 11 linh kiện
│   └── paint_conveyor_preview.*     # Ảnh xem trước dây chuyền treo móc chùm
│
├── scripts/                         # [PYTHON] dữ liệu, train, eval
│   ├── prepare_yolox_dataset.py     # YOLO → COCO cho YOLOX (11 class)
│   ├── eval_moto_video.py           # Chấm recall/precision/mAP trên video
│   ├── bench_rfdetr.py, export_bench_detrs.py  # Script bench thử nghiệm model khác
│   ├── models.json                  # Manifest tải model từ Hugging Face (hf CLI)
│   ├── requirements.txt             # Phụ thuộc Python cho train/export
│   ├── dev/                         # Script PowerShell được Makefile gọi
│   │   ├── setup.ps1                # Cài môi trường, kéo model, render video, build
│   │   ├── get-models.ps1           # Tải ONNX từ Hugging Face
│   │   ├── build.ps1 / clean.ps1
│   │   ├── up.ps1 / down.ps1 / status.ps1 / logs.ps1
│   │   ├── start-stream.ps1         # Bật MediaMTX + ffmpeg phát video giả qua RTSP
│   │   ├── start-serve.ps1          # Bật app C# + dashboard (tự build Release)
│   │   ├── train-yolox-moto.ps1     # Convert dataset → train YOLOX → export ONNX
│   │   ├── test-moto-video.ps1      # Chạy app C# trên video moto để kiểm tra
│   │   ├── ip-alias.ps1             # Thêm/xóa IP alias 192.168.1.100 (cần admin)
│   │   └── open-dashboard.ps1
│   ├── .venv/                       # (tự tạo) virtualenv Python
│   └── runs/                        # (tự tạo) checkpoint/log train (~ bị gitignore)
│
├── src/                             # [C# .NET 8]
│   ├── YOLOByteTrack.slnx
│   ├── YOLOByteTrack.App/
│   │   ├── Program.cs               # Vòng lặp chính, CLI args, đổi mode/model/device
│   │   ├── appsettings.json         # Cấu hình mặc định
│   │   ├── Configuration/           # AppSettings, InferenceSettings, catalog thiết bị/model, lưu lựa chọn runtime
│   │   ├── VideoSources/            # Webcam, RTSP, VideoFile, DualVideo, Switchable
│   │   ├── Detection/               # YoloOnnxDetector (YOLOX/YOLOv8), SwitchableDetector
│   │   ├── Tracking/                # ByteTracker, STrack, TrackTrailStore
│   │   ├── Counting/                # LineCounter, DualCamFusionCounter, ProductLogService, GT
│   │   ├── Visualization/           # FrameRenderer, PreviewEncoderWorker
│   │   ├── Diagnostics/             # MachineInspector, InferenceProbe, MachineProbeCli
│   │   └── Web/                     # DashboardServer, DashboardPage, DashboardState
│   └── YOLOByteTrack.Tests/         # xUnit tests (tracking, inference settings, e2e pipeline...)
│
├── models/                          # (không nằm trong git) ONNX + model.json (catalog runtime)
│   ├── yoloSmoto.onnx               # YOLOX-S 640 · 11 lớp (mặc định)
│   ├── yoloSmotoS416.onnx           # YOLOX-S 416 · 11 lớp (cân bằng tốc độ/chính xác)
│   ├── yoloSmotoNano.onnx           # YOLOX-Nano 416 · 11 lớp (nhẹ nhất)
│   ├── yolox_s.onnx                 # YOLOX-S COCO pretrained (model nền)
│   └── model.json                   # Danh mục model cho dashboard/CLI
│
├── data/                            # (không nằm trong git) dữ liệu sinh ra khi chạy
│   ├── paint_conveyor.mp4           # Video dây chuyền mặc định
│   ├── paint_conveyor_cam1.mp4 / paint_conveyor_cam2.mp4   # Cặp video 2 góc cho chế độ Video Benchmark
│   ├── paint_conveyor_real_cam1.mp4 / paint_conveyor_real_cam2.mp4
│   ├── moto_parts_dataset/          # Dataset YOLO tự sinh (images/labels train/val)
│   ├── yolox_moto_dataset/          # Dataset COCO cho YOLOX
│   ├── moto_video_labels.json       # Nhãn Ground Truth từng frame của video
│   ├── eval_moto/                   # Ảnh chấm điểm eval
│   └── logs/                        # counts.csv, counts_moto.csv
│
├── tools/
│   ├── paintline3d/                 # Studio 3D dây chuyền + render video/dataset/label
│   ├── moto_parts3d/                # Sinh 11 file .glb linh kiện (Three.js + Edge headless)
│   ├── conveyor3d/                  # Scene/dataset cũ hơn (tham khảo)
│   ├── YOLOX/                       # Codebase YOLOX + pretrained yolox_s.pth / yolox_nano.pth
│   ├── mediamtx/                    # RTSP server (tự tải) cho camera giả
│   ├── D-FINE/, rf-detr/            # (tham khảo/thử nghiệm) codebase model detect khác
│   └── ...
│
└── .run/                            # (tự tạo) PID/state của demo và logs (app.log, ffmpeg.log, mediamtx.log)
```

> Các thư mục/thứ tự cần nhớ: **`assets` = đầu vào 3D → `data` = dữ liệu sinh ra → `models` = trọng số ONNX → `src` = ứng dụng chạy → `tools` = công cụ offline**.

---

## 4. Yêu cầu môi trường

| Thành phần | Yêu cầu | Ghi chú |
| --- | --- | --- |
| Windows | 10/11 (x64) | Script dev dùng PowerShell |
| .NET SDK | **8.0** | Bắt buộc để build/chạy app C# |
| Node.js | LTS (18+) | Cần cho `tools/paintline3d` (render 3D, sinh dataset) |
| ffmpeg | Bản có trong PATH | Cần cho `make stream` (phát RTSP giả) và render video |
| Python | **3.10+** | Tạo `scripts/.venv`, train/eval |
| GNU make | Tùy chọn | Không có make vẫn chạy được trực tiếp các script PowerShell |
| Webcam/RTSP | Tùy chọn | Chỉ cần khi chạy với camera thật |

`setup.ps1` sẽ tự kiểm tra và cài thiếu bằng `winget` (`.NET 8 SDK`, `Node.js`, `ffmpeg`, Python 3.12 nếu máy chưa có).

---

## 5. Cài đặt nhanh

```powershell
.\setup.ps1           # setup đầy đủ, bao gồm render video nếu đang thiếu
make setup             # cài lại thư viện, không tự render video
```

`setup` thực hiện lần lượt:

1. Kiểm tra/cài toolchain (`dotnet`, `node`, `ffmpeg`).
2. Tạo `scripts/.venv`, cài `huggingface_hub` (CLI `hf`) và requirements Python cho train/export.
3. Chạy `npm ci` trong `tools/paintline3d` (Three.js, puppeteer-core...).
4. Tải **MediaMTX** vào `tools/mediamtx/`.
5. Với `make setup`, bỏ qua render video; dùng `make paintline-render` khi muốn tạo video.
6. Kéo model nền theo `scripts/models.json` từ Hugging Face (`hf download`).
7. Build `YOLOByteTrack.App` (Debug).

Tùy chọn hữu ích:

```powershell
.\setup.ps1 -SkipToolchain -SkipModels
.\setup.ps1 -Training -Force          # cài thêm requirements train + ép cài lại npm + tải lại model
make setup ARGS="-SkipModels -SkipBuild -Force"
```

> Muốn tải model khác từ Hugging Face: sửa `scripts/models.json` (`hfRepo`, `files`, `required`) hoặc đặt `$env:HF_REPO`, rồi chạy `make models`. Nếu repo private: `scripts\.venv\Scripts\hf.exe auth login`.

Để xóa dữ liệu sinh lại được và các thư viện/venv trước khi cài lại:

```powershell
make cls
make setup
```

`make cls` xóa dataset, video render, nhãn sinh tự động, thư mục thư viện/venv, build output và runtime state. Video đầu vào (`3 (1).mp4`, `3 (2).mp4`), model weights trong `models/` và source assets được giữ lại. Dùng `make clean` nếu chỉ muốn dọn build output và runtime state.

---

## 6. Chạy demo trong 1 lệnh

Demo dựng **camera IP giả** (MediaMTX + ffmpeg phát `data/paint_conveyor.mp4` qua RTSP) → chạy app đếm → mở dashboard:

```powershell
make up        # bật MediaMTX + ffmpeg + app đếm + dashboard
make status    # xem process, port, URL và số đếm trực tiếp
make logs      # theo dõi log app + camera (Ctrl+C để thoát)
make web       # mở dashboard trên trình duyệt
make down      # dừng toàn bộ
```

Thông tin mặc định:

- **RTSP:** `rtsp://admin:123456@127.0.0.1:554/stream` (user/pass `admin` / `123456`). Nếu chạy `make ip-alias` (cần Admin) thì có thêm địa chỉ `192.168.1.100` giống camera Wi-Fi thật: `rtsp://admin:123456@192.168.1.100:554/stream`.
- **Dashboard:** `http://127.0.0.1:8090/`. Đổi cổng: `make up DASHBOARD_URL=http://127.0.0.1:9000/`.
- `make stream` chỉ bật camera giả; `make serve` chỉ bật app + dashboard (tự build Release).

---

## 7. Cách dùng chi tiết

### 7.1 Hai chế độ chạy chính

| Chế độ | Nguồn | Đặc điểm |
| --- | --- | --- |
| **`video`** (Video Benchmark đồng bộ) | Cặp video `paint_conveyor_cam1.mp4` + `paint_conveyor_cam2.mp4` trong `data/` | Đọc đồng bộ frame cam1/cam2, có ground truth từ scene 3D (`PaintlineGroundTruth`), chạy 2 bộ đếm + fusion, hỗ trợ đo FPS/độ chính xác, skip frame theo thời gian thực (`realTimePacing`), benchmark nhiều model. Tự chọn nếu tìm thấy đủ cặp video. |
| **`rtsp`** | Webcam / RTSP / VideoFile theo `VideoSource` | Chạy live từ camera/stream, đếm đơn camera theo `Counter:Direction`. Dùng cho demo `make up` và triển khai thật. |

- Chọn chế độ khi khởi động: `--mode video` hoặc `--mode rtsp`, hoặc biến môi trường `VideoSource__Mode=video`.
- Trong lúc chạy có thể đổi chế độ / nguồn / model / thiết bị từ **dashboard**.
- Hướng đếm mặc định ở chế độ `video`: Cam 1 `RightToLeft`, Cam 2 `LeftToRight` (suy ra từ vị trí góc camera trong scene). Ở chế độ `rtsp`: dùng `Counter:Direction` (script `start-serve.ps1` tự suy ra từ `tools/paintline3d/camera.json` nếu có).

### 7.2 Tham số dòng lệnh của ứng dụng C#

```powershell
# Chạy trực tiếp từ mã nguồn (ví dụ)
dotnet run --project src\YOLOByteTrack.App -c Release -- --web --no-window --mode rtsp
dotnet run --project src\YOLOByteTrack.App -c Release -- --help
```

| Tham số | Ý nghĩa |
| --- | --- |
| `--web` | Bật web dashboard (tương đương `Dashboard:Enabled=true`) |
| `--no-window` | Không mở cửa sổ OpenCV (dùng khi chạy nền / như service) |
| `--mode video\|rtsp` | Chọn chế độ khởi động (`video` cần cặp video đồng bộ; nếu thiếu sẽ tự quay về `rtsp`) |
| `--machine`, `--probe-machine` | In nhanh trạng thái máy (CPU/RAM/GPU/backend), cấu hình suy luận đang áp dụng và gợi ý tối ưu rồi thoát |
| `--probe` | Đo thời gian `Detect` trên từng thiết bị khả dụng + quét `IntraOpThreads`, in cấu hình đề xuất |
| `--probe-model <id\|file.onnx>` | Model dùng để đo (id trong catalog như `moto-s416` hoặc đường dẫn file `.onnx`) |
| `--probe-runs <N>` | Số lần đo mỗi thiết bị (mặc định 8) |
| `--probe-json` | Xuất kết quả `--machine`/`--probe` dạng JSON |
| `--help`, `-h` | In hướng dẫn nhanh |

### 7.3 Cấu hình `src/YOLOByteTrack.App/appsettings.json`

> **Quan trọng:** có thể ghi đè **mọi khóa** bằng biến môi trường với dấu `__` phân cấp, ví dụ `VideoSource__Type=RTSP`, `Inference__Device=igpu`, `Model__ConfidenceThreshold=0.3`. Cách này được các script `scripts/dev/*` dùng khi khởi động app.

#### `VideoSource` — nguồn video

| Khóa | Mặc định | Mô tả |
| --- | --- | --- |
| `Type` | `Webcam` | `Webcam`, `RTSP`, hoặc `VideoFile` |
| `WebcamIndex` / `FrameWidth` / `FrameHeight` | `0` / `1280` / `720` | Thiết lập webcam |
| `RtspUrl` | `rtsp://admin:123456@192.168.1.100:554/stream1` | URL camera IP |
| `RtspReconnectDelayMs` | `2000` | Thời gian chờ giữa các lần kết nối lại RTSP |
| `FilePath` / `LoopVideo` | `../../data/paint_conveyor.mp4` / `true` | File video khi `Type=VideoFile` |

#### `Inference` — động cơ suy luận (khuyến nghị dùng mục này)

| Khóa | Mặc định | Mô tả |
| --- | --- | --- |
| `Device` | `""` (CPU) | `cpu`, `vga`, `igpu`, `auto` (ưu tiên VGA → iGPU → CPU) hoặc rỗng |
| `OpenVinoDevice` | `""` | `CPU`, `GPU`, `AUTO`, ... chỉ khi build `-p:OnnxBackend=OpenVINO`; rỗng = tự suy ra từ `Device` |
| `IntraOpThreads` | `0` | Số luồng nội bộ ONNX Runtime CPU; `0` = tự động (~2/3 số luồng logic, chừa luồng cho decode/MJPEG) |
| `InterOpThreads` | `1` | Số luồng song song giữa các node (1 là tối ưu cho model tuần tự) |
| `EnableCpuMemArena` | `true` | Bật memory arena CPU của ONNX Runtime |
| `EnableMemoryPattern` | `true` | Bật tối ưu memory pattern |
| `GraphOptimization` | `all` | `disable`, `basic`, `extended`, `all` |

Tương thích ngược: các trường cũ `Model:UseGpu`, `Model:Device`, `Model:OpenVinoDevice` vẫn được đọc nếu mục `Inference` để trống.

#### `Model` — model & ngưỡng nhận diện

| Khóa | Mặc định | Mô tả |
| --- | --- | --- |
| `OnnxPath` | `../../models/yoloSmoto.onnx` | Đường dẫn model ONNX |
| `Format` | `auto` | `auto`, `yolox`, hoặc `yolov8` (YOLOv8/YOLO11) |
| `InputSize` | `640` | Kích thước input model |
| `ConfidenceThreshold` / `IouThreshold` | `0.3` / `0.45` | Ngưỡng confidence và NMS |
| `ClassNames` | 11 tên lớp | Thứ tự phải khớp class id của model |
| `MinAspectRatio` | `0` | Bỏ box có `cao/rộng` nhỏ hơn ngưỡng (`0` = tắt) |
| `MaxAreaRatio` | `0.2` | Bỏ box có diện tích > tỉ lệ này so với khung hình (`0` = tắt) |
| `ContainmentSuppressionRatio` | `0.85` | Bỏ box nhỏ bị box lớn bao phủ với tỉ lệ này (`0` = tắt) |
| `ContainmentMinGrowth` | `1.5` | Chỉ lọc containment khi box lớn ≥ ngưỡng lần diện tích box nhỏ |
| `Catalog` | 3 model | Danh mục dự phòng nếu không tìm thấy `models/model.json` |

#### `Tracker` — ByteTrack

| Khóa | Mặc định | Mô tả |
| --- | --- | --- |
| `HighThreshold` / `LowThreshold` | `0.5` / `0.1` | Ngưỡng chia detection độ tin cậy cao/thấp |
| `MatchThreshold` | `0.8` | Ngưỡng ghép detection–track |
| `MaxTimeLost` | `30` | Số frame tối đa giữ track bị mất |

#### `Counter` — vạch đếm

| Khóa | Mặc định | Mô tả |
| --- | --- | --- |
| `LineOrientation` | `Vertical` | `Vertical` hoặc `Horizontal` |
| `LinePositionRatio` | `0.5` | Vị trí vạch chuẩn hóa (0.0–1.0) theo rộng/cao khung hình |
| `Direction` | `LeftToRight` | `LeftToRight`, `RightToLeft`, `TopToBottom`, `BottomToTop`, `Any` |
| `LogCsvPath` | `../../data/logs/counts.csv` | File CSV ghi sự kiện đếm |

#### `Display`, `Trail`, `Dashboard`

| Nhóm | Khóa | Mặc định | Mô tả |
| --- | --- | --- | --- |
| `Display` | `ShowWindow` / `WindowName` | `true` / `YOLOByteTrack - Conveyor Counter` | Cửa sổ OpenCV |
| `Trail` | `Enabled`, `MaxPoints`, `Thickness`, `ShowDistance`, `KeepLostFrames` | `true`, `60`, `2`, `true`, `30` | Vệt chuyển động của vật |
| `Dashboard` | `Enabled` | `false` | Bật web dashboard |
| `Dashboard` | `Url` | `http://127.0.0.1:8090/` | Địa chỉ lắng nghe (dùng `0.0.0.0` để truy cập trong LAN) |
| `Dashboard` | `PreviewWidth`, `JpegQuality` | `960`, `70` | Kích thước ảnh preview MJPEG và chất lượng JPEG |

### 7.4 Dashboard & REST API

Mở `http://127.0.0.1:8090/` (hoặc `make web`). Dashboard cho phép:

- Xem trực tiếp luồng Cam 1 (`/stream.mjpg`) và Cam 2 (`/cam2.mjpg`), số đếm tổng/theo lớp, FPS, thông số chế độ, Ground Truth.
- Đổi **model**, **thiết bị suy luận** (CPU/CDM VGA/iGPU), **nguồn RTSP**, **chế độ video/rtsp**, bật/tắt trail.
- Chạy **Benchmark All** qua các model, xem/lưu/xuất CSV kết quả benchmark.

| Endpoint | Mô tả |
| --- | --- |
| `GET /`, `GET /dashboard` | Trang giám sát |
| `GET /healthz` | Trả `ok` để kiểm tra ứng dụng sống |
| `GET /stream.mjpg`, `GET /cam2.mjpg` | Luồng MJPEG Cam 1 / Cam 2 (đã vẽ BBox, track ID, vạch đếm) |
| `GET /snapshot.jpg` | Ảnh JPEG mới nhất |
| `GET /api/stats` | JSON thống kê: tổng đếm, theo lớp, FPS, track, source, mode... |
| `POST /api/reset` | Đặt lại bộ đếm và trạng thái pipeline |
| `GET /api/config` / `POST /api/config` / `POST /api/config/reset` | Xem / chỉnh cấu hình lúc đang chạy / về mặc định |
| `GET /api/source` / `POST /api/source` | Xem / đổi link RTSP đang chạy (`{"rtspUrl": "..."}`) |
| `GET /api/models` / `POST /api/models` | Liệt kê / đổi model (`{"id": "moto-s416"}`) |
| `GET /api/machine` | Trạng thái máy (CPU/RAM/GPU/backend), cấu hình suy luận đang áp dụng và gợi ý |
| `GET /api/devices` / `POST /api/devices` | Liệt kê / đổi thiết bị (`{"id": "cpu\|vga\|igpu"}`) |
| `GET /api/mode` / `POST /api/mode` | Xem / đổi chế độ (`{"mode": "video\|rtsp", "realTimePacing": true}`) |
| `GET /api/benchmarks` / `POST /api/benchmarks/clear` / `GET /api/benchmarks/export.csv` | Danh sách benchmark / xóa / xuất CSV |
| `GET /api/benchmark/status` / `POST /api/benchmark/all` / `POST /api/benchmark/stop` / `POST /api/benchmark` | Trạng thái, chạy tất cả model, dừng, ghi nhận một lần đo |
| `GET /api/ground-truth` / `POST /api/ground-truth` | Xem / nạp ground truth |
| `GET /api/dual-cam` / `POST /api/dual-cam` | Xem / cấu hình URL cam2 |
| `GET /view?src=<link>` / `GET /raw.mjpg?src=<link>` | Xem stream thô không nhận diện (dùng để kiểm tra camera) |

Ghi chú: dashboard đặt header `Server: 1`; script dev dùng header này để phân biệt cổng đang bị chương trình khác chiếm (ví dụ `llama.cpp` mặc định cổng 8080).

### 7.5 Kiểm tra máy & tối ưu thiết bị / số luồng

```powershell
# In nhanh CPU / RAM / GPU / backend + cấu hình suy luận hiện tại và gợi ý
dotnet run --project src\YOLOByteTrack.App -c Release -- --machine

# Đo Detect trên từng thiết bị khả dụng + quét IntraOpThreads, in cấu hình đề xuất
dotnet run --project src\YOLOByteTrack.App -c Release -- --probe
dotnet run --project src\YOLOByteTrack.App -c Release -- --probe --probe-model moto-s416 --probe-runs 10
dotnet run --project src\YOLOByteTrack.App -c Release -- --probe --probe-json
```

- Trên dashboard, nút **Kiểm tra máy** trong thẻ *Động cơ suy luận* hiển thị cùng thông tin qua `GET /api/machine`.
- Nếu máy có iGPU/VGA, thử `Inference__Device=igpu` hoặc `--probe` để xem thiết bị nào nhanh nhất.

---

## 8. Quy trình 3D → Dataset → Train → Đánh giá

Toàn bộ chuỗi lệnh (xem thêm chi tiết trong [`tools/paintline3d/README.md`](tools/paintline3d/README.md) và [`tools/moto_parts3d/README.md`](tools/moto_parts3d/README.md)):

```powershell
# 1) Mở studio 3D đặt góc camera: http://127.0.0.1:8095/?ui=1
make paintline-view

# 2) Render video dây chuyền (data/paint_conveyor.mp4)
make paintline-render
make paintline-render-2cam        # xuất paint_conveyor_real_cam1.mp4 + cam2.mp4 (2 camera đối diện)

# 3) Sinh dataset 11 lớp tự động (mặc định 800 ảnh → data/moto_parts_dataset)
make moto-dataset

# 4) Chuyển YOLO → COCO, train YOLOX-S 11 lớp, xuất models/yoloSmoto.onnx
make train-moto

# 5) Sinh nhãn Ground Truth từng frame cho video dây chuyền
make label-moto-video

# 6) Chấm điểm model ONNX trên video (recall/precision)
make eval-moto
```

Chi tiết từng bước:

| Lệnh `make` | Thực chất chạy | Kết quả |
| --- | --- | --- |
| `paintline-view` | `node tools/paintline3d/render.mjs --serve 8095` | Giao diện 3D đặt camera; lưu vào `tools/paintline3d/camera.json` |
| `paintline-render` | `node tools/paintline3d/render.mjs` | `data/paint_conveyor.mp4` |
| `paintline-render-2cam` | `render_parallel.mjs --two-cam ...` | 2 video đồng bộ cho chế độ Video Benchmark / 2 RTSP |
| `moto-dataset` | `render_dataset.mjs --count 800` | `data/moto_parts_dataset/` (ảnh + nhãn YOLO + `dataset.yaml`) |
| `train-moto` | `scripts/dev/train-yolox-moto.ps1` | Convert COCO → train 20 epoch → `models/yoloSmoto.onnx`; checkpoint trong `scripts/runs/yolox/` |
| `label-moto-video` | `node tools/paintline3d/label_video.mjs` | `data/moto_video_labels.json` |
| `eval-moto` | `scripts/.venv/Scripts/python.exe scripts/eval_moto_video.py ...` | Báo cáo recall/precision trên video |

Tham số hữu ích khi train (chạy trực tiếp script PowerShell):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/dev/train-yolox-moto.ps1 -Epochs 20 -Batch 8
# Đổi nơi xuất model / dataset / bỏ qua bước convert hay train:
powershell -File scripts/dev/train-yolox-moto.ps1 -OutOnnx models\yoloSmotoS416.onnx -SkipConvert
powershell -File scripts/dev/train-yolox-moto.ps1 -ExportOnly     # chỉ export lại từ best_ckpt.pth
```

Tạo lại 11 model 3D `.glb` và ảnh preview (chỉ khi cần sửa hình khối):

```powershell
node tools/moto_parts3d/export_and_preview.mjs
```

Render video siêu thực (QHD 2K, clearcoat, postfx...): xem bảng tham số trong [`tools/paintline3d/README.md`](tools/paintline3d/README.md).

---

## 9. Danh mục model

| File / ID | Mô tả | Input | Chỉ số |
| --- | --- | --- | --- |
| `models/yoloSmoto.onnx` · `moto-s640` | **Mặc định** — YOLOX-S 11 lớp, 640px | `1×3×640×640` | mAP50-95 67.8 · AP50 85.2 · ~5 FPS CPU |
| `models/yoloSmotoS416.onnx` · `moto-s416` | YOLOX-S 11 lớp, 416px (cân bằng) | `1×3×416×416` | mAP50-95 66.0 · AP50 80.6 · ~15 FPS CPU |
| `models/yoloSmotoNano.onnx` · `moto-nano` | YOLOX-Nano 11 lớp, nhẹ nhất 3.5 MB | `1×3×416×416` | mAP50-95 41.8 · AP50 65.6 · ~18–20 FPS CPU |
| `models/yolox_s.onnx` | YOLOX-S COCO 80 lớp pretrained (model nền) | `1×3×640×640` | Dùng làm base fine-tune |

- Model 11 lớp được huấn luyện từ dataset tự sinh của **11 model 3D** (`assets/models/moto_parts/*.glb`), lật ngang tắt để không nhầm cặp `LH`/`RH`.
- Danh sách model trên dashboard đọc từ `models/model.json` (catalog runtime, có thể thêm model ID/đường dẫn/mô tả riêng). Chi tiết ở [`models/README.md`](models/README.md).
- `scripts/models.json` chỉ chứa manifest tải model từ Hugging Face (`hfRepo: Dao-Dung/YOLOByteTrack-models`).

---

## 10. Build backend & chạy test

```powershell
# Build mặc định (DirectML: CPU + VGA + iGPU) -> bin\Release\net8.0
make build
# hoặc: dotnet build src\YOLOByteTrack.App\YOLOByteTrack.App.csproj -c Release

# Build với OpenVINO Execution Provider
dotnet build src\YOLOByteTrack.App\YOLOByteTrack.App.csproj -c Release -p:OnnxBackend=OpenVINO

# Chạy test xUnit
dotnet test src\YOLOByteTrack.Tests\YOLOByteTrack.Tests.csproj -c Release

# Dọn build output + state runtime (giữ models, data, dataset)
make clean

# Dọn dataset/video sinh ra + dependencies/venv để cài lại
make cls
```

- Backend DirectML dùng gói `Microsoft.ML.OnnxRuntime.DirectML`; backend OpenVINO dùng `Intel.ML.OnnxRuntime.OpenVino`.
- Khi build OpenVINO, có thể chọn thiết bị qua `Inference:OpenVinoDevice` (`CPU`, `GPU`, `AUTO`...) hoặc để trống để tự suy ra từ `Inference:Device`.
- Lựa chọn model/thiết bị từ dashboard được lưu cạnh file thực thi (`model-selection.json`, `device-selection.json`) để lần khởi động sau vẫn giữ nguyên; link RTSP đã đổi được lưu vào `rtsp-source.json` (bị `.gitignore`).

---

## 11. Xử lý sự cố thường gặp

| Hiện tượng | Nguyên nhân / Cách xử lý |
| --- | --- |
| `Port 8090 is already in use` hoặc dashboard hiện không phải của app | Cổng bị chương trình khác chiếm (ví dụ `llama.cpp` dùng 8080). Đổi cổng: `make up DASHBOARD_URL=http://127.0.0.1:9000/` rồi kiểm tra `make status`. |
| RTSP không kết nối được khi `make up` | Kiểm tra port 554 (`make status`), xem `make logs` (`mediamtx.err.log`, `ffmpeg.err.log`). Nếu chưa có IP alias 192.168.1.100, app vẫn dùng `rtsp://...@127.0.0.1:554/stream`; muốn dùng đúng IP camera giả: chạy PowerShell Admin `make ip-alias`. |
| Không tìm thấy model ONNX | Chạy `make models` (cần `hfRepo` trong `scripts/models.json` hoặc `$env:HF_REPO`), hoặc copy file `.onnx` vào `models/`. Nếu repo private: `scripts\.venv\Scripts\hf.exe auth login`. |
| `ffmpeg not found` | Cài ffmpeg (winget `Gyan.FFmpeg`) rồi mở terminal mới. |
| Cổng 554 bận | Dừng dịch vụ khác đang dùng RTSP hoặc `make down` trước khi bật lại. |
| Không tìm thấy video `data/paint_conveyor.mp4` | Chạy `make paintline-render` hoặc `.\setup.ps1` (sẽ tự render nếu thiếu). |
| App chạy chậm / FPS thấp | Chạy `--machine` và `--probe` để chọn thiết bị nhanh nhất; giảm `Inference:IntraOpThreads` nếu CPU quá tải; dùng `moto-s416` hoặc `moto-nano`; giảm `Dashboard:PreviewWidth` / `JpegQuality`. |
| Cảnh báo chiếm cổng khi `make down` | Có thể app đang chạy quyền Admin; đóng từ Task Manager hoặc PowerShell Admin. |
| Lỗi sau khi đổi model/thiết bị | App tự quay về model/CPU mặc định; xóa `model-selection.json` / `device-selection.json` trong thư mục build nếu cần đặt lại. |

---

## 12. Tài liệu liên quan

- [`tools/paintline3d/README.md`](tools/paintline3d/README.md) — studio 3D, tham số render video siêu thực, sinh dataset, phát RTSP 2 camera.
- [`tools/moto_parts3d/README.md`](tools/moto_parts3d/README.md) — nguồn gốc 11 model `.glb`, bảng 11 class, cách xuất lại model 3D.
- [`models/README.md`](models/README.md) — chi tiết từng model ONNX, dataset, chỉ số đánh giá, SHA256.
- [`Makefile`](Makefile) — danh sách đầy đủ target (`make help`).
