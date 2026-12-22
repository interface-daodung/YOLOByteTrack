# YOLOByteTrack — Hệ Thống Camera Đếm Sản Phẩm Trên Băng Chuyền

Hệ thống đếm sản phẩm theo thời gian thực trên băng chuyền sử dụng **C# (.NET 8)** làm động cơ chính (inference + tracking + counting) và **Python** chỉ dùng trong thư mục `scripts/` để huấn luyện (train/retrain) và xuất model YOLO sang định dạng **ONNX**.

---

## 1. Kiến trúc hệ thống

```text
[scripts/ (Python)]                          [C# Main Engine (.NET 8)]
  train.py ──▶ best.pt                         appsettings.json
     │                                                │
     ▼                                                ▼
export_onnx.py ──▶ models/best.onnx ──▶ [VideoSources/] ──▶ [YoloOnnxDetector] ──▶ [ByteTracker (C#)] ──▶ [LineCounter]
                                        (USB/RTSP/File)       (OnnxRuntime)         (Kalman + IoU)       (Đếm qua vạch)
```

* **Động cơ chính (C#):** Không phụ thuộc Python khi chạy thực tế (Production). Sử dụng `Microsoft.ML.OnnxRuntime` và `OpenCvSharp4`.
* **Thư mục `VideoSources/`:** Tách biệt hoàn toàn phần đọc nguồn đầu vào qua interface `IVideoSource`. Hỗ trợ **Webcam USB**, **Camera IP (RTSP)** và **Video File (`.mp4`/`.avi`)**, chuyển đổi dễ dàng qua `appsettings.json`.
* **Thư mục `scripts/` (Python):** Chỉ phục vụ train lại model YOLO và export ra `.onnx` vào thư mục `models/`.

---

## 2. Cấu trúc thư mục dự án

```text
YOLOByteTrack/
├── scripts/                        # [PYTHON] Chỉ dùng để train & export model
│   ├── train.py                    # Train / retrain YOLO với dataset mới
│   ├── export_onnx.py              # Export .pt -> .onnx và copy vào ../models/
│   ├── dataset.yaml                # Cấu hình đường dẫn dữ liệu & class nhãn
│   └── requirements.txt            # Thư viện Python cho việc train (ultralytics)
│
├── models/                         # Chứa file model .onnx dùng cho C#
│   └── best.onnx
│
├── data/                           # Chứa video mẫu để test offline
│   └── sample_conveyor.mp4
│
├── src/                            # [C# SOLUTION] Động cơ chính
│   ├── YOLOByteTrack.slnx
│   └── YOLOByteTrack.App/
│       ├── appsettings.json        # Cấu hình nguồn video, model, tọa độ vạch đếm
│       ├── Program.cs              # Điểm khởi chạy chính
│       ├── VideoSources/           # Nguồn đầu vào (Webcam USB, RTSP, VideoFile)
│       │   ├── IVideoSource.cs
│       │   ├── WebcamSource.cs
│       │   ├── RtspSource.cs
│       │   ├── VideoFileSource.cs
│       │   └── VideoSourceFactory.cs
│       ├── Detection/              # Suy luận YOLO ONNX
│       ├── Tracking/               # Thuật toán ByteTrack thuần C#
│       ├── Counting/               # Logic đếm qua vạch ảo & lưu log
│       ├── Visualization/          # Vẽ BBox, Track ID, vạch đếm lên khung hình
│       └── Web/                    # Dashboard MJPEG + REST API (Kestrel)
│
├── scripts/dev/                    # Script PowerShell cho Makefile (demo camera giả)
├── tools/conveyor3d/               # Render video 3D + sinh dataset YOLO
├── tools/mediamtx/                 # RTSP server (tự tải, dùng cho camera giả)
├── Makefile                        # make up / down / status / train-model...
│
└── README.md
```

---

## 3. Yêu cầu môi trường

* **Chạy ứng dụng chính (C#):**
  * [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
  * Windows x64 (hoặc Linux x64 với runtime OpenCvSharp phù hợp)
  * *(Tùy chọn)* CUDA / cuDNN nếu chạy GPU với `Microsoft.ML.OnnxRuntime.Gpu`
* **Huấn luyện model (Python — chỉ cần trên máy train):**
  * Python 3.10+
  * `pip install -r scripts/requirements.txt`

---

## 4. Cài đặt nhanh & tải phụ thuộc (setup)

Sau khi clone (repo không chứa ảnh/dataset/model), chạy một lệnh để tải mọi thứ cần thiết:

```powershell
.\setup.ps1          # hoặc: make setup
```

`setup` sẽ:

1. Kiểm tra `.NET 8 SDK`, `Node.js`, `ffmpeg`; thiếu thì tự cài bằng `winget` (bỏ qua bằng `-SkipToolchain`).
2. Tạo `scripts/.venv` (dùng `uv`/`python`/`winget`) và cài `huggingface_hub` → có lệnh `hf` trong `scripts/.venv\Scripts\hf.exe`.
3. Chạy `npm ci` trong `tools/conveyor3d` (Three.js + puppeteer-core để render 3D).
4. Tải **MediaMTX** (`tools/mediamtx/mediamtx.exe`) nếu chưa có.
5. Render `data/sample_conveyor.mp4` từ scene 3D nếu chưa có (`-SkipVideo` để bỏ qua).
6. Kéo model ONNX về `models/` bằng `hf download` nếu đã cấu hình repo Hugging Face (xem dưới).
7. `dotnet build` app (restore NuGet).

Tùy chọn: `.\setup.ps1 -SkipModels -SkipVideo -SkipBuild`, `-Training` (cài thêm
`scripts/requirements.txt`: ultralytics/onnx cho việc train), `-Force` (tải/render lại từ đầu).

### Model ONNX trên Hugging Face (`hf` CLI)

Model không nằm trong git. Khai báo repo trong `scripts/models.json`:

```json
{
  "hfRepo": "your-name/YOLOByteTrack-models",
  "revision": "main",
  "localDir": "models",
  "files": ["yolox_conveyor.onnx", "conveyor.onnx", "conveyor_640.onnx", "yolox_s.onnx", "best.onnx"],
  "required": ["yolox_conveyor.onnx"]
}
```

hoặc đặt biến môi trường `HF_REPO=your-name/YOLOByteTrack-models` (ưu tiên hơn file).
Repo private thì đăng nhập một lần:

```powershell
scripts\.venv\Scripts\hf.exe auth login      # hoặc đặt $env:HF_TOKEN
```

Kéo model khi cần:

```powershell
make models                            # tải các file còn thiếu trong scripts/models.json
make models ARGS="-Name yolox_conveyor.onnx"
make models ARGS="-Status"             # xem file nào đã có / còn thiếu
make models ARGS="-Force"              # tải lại
```

`make up` / `start-stream` cũng tự động: thiếu `mediamtx.exe` → tải về; thiếu video → render
từ scene 3D; thiếu model → gọi `hf download` theo `scripts/models.json`.

---

## 5. Hướng dẫn nhanh

### Bước 1: Chuyển đổi nguồn đầu vào (`appsettings.json`)
Chỉnh mục `VideoSource` trong `src/YOLOByteTrack.App/appsettings.json` để chọn nguồn test hoặc chạy thật:

```json
{
  "VideoSource": {
    "Type": "VideoFile",
    "WebcamIndex": 0,
    "RtspUrl": "rtsp://admin:123456@192.168.1.100:554/stream1",
    "FilePath": "data/sample_conveyor.mp4",
    "LoopVideo": true
  }
}
```
* `Type`: `"Webcam"`, `"RTSP"`, hoặc `"VideoFile"`.

### Bước 2: Chạy động cơ C#
```powershell
cd src
dotnet run --project YOLOByteTrack.App
```

### Bước 3: Train & cập nhật model mới (Python)
Khi cần train lại model với sản phẩm mới:
```powershell
cd scripts
pip install -r requirements.txt
python train.py --data dataset.yaml --epochs 50
python export_onnx.py --weights runs/detect/train/weights/best.pt
```
File `best.onnx` sẽ tự động được xuất vào thư mục `models/`.

---

## 6. Tiến độ triển khai
- [x] Khởi tạo tài liệu `README.md` và kiến trúc dự án
- [x] Tạo bộ script Python (`scripts/`) để train & export ONNX
- [x] Khởi tạo Solution C# (.NET 8) & cấu hình `appsettings.json`
- [x] Hoàn thiện thư mục `VideoSources/` (Webcam USB, RTSP, VideoFile, Factory)
- [x] Tích hợp `YoloOnnxDetector` (OnnxRuntime + OpenCvSharp4)
- [x] Tích hợp `ByteTracker` thuần C#
- [x] Tích hợp `LineCounter` & hiển thị kết quả đếm real-time

---

## 7. Video test tổng hợp (3D, free)

Khi chưa có camera quay băng tải thật, dùng video 3D render sẵn:

* `data/sample_conveyor.mp4` — 1280x720, 30 fps, 10 s, loop liền mạch, 7 lon nước
  (màu khác nhau) chạy trái → phải trên băng tải.
* `assets/models/soda_can.glb` — model lon 3D (CC0, sinh procedural).
* `assets/preview.png` — ảnh xem nhanh.

Để chạy app với video này, sửa `appsettings.json`:

```json
"VideoSource": { "Type": "VideoFile", "FilePath": "../../data/sample_conveyor.mp4", "LoopVideo": true }
```

Muốn chỉnh tốc độ, mật độ lon, góc camera, màu nhãn… xem `tools/conveyor3d/README.md`
(chạy `node render.mjs` để render lại video; `out/truth.json` chứa bbox từng frame).

---

## 8. Demo camera Wi-Fi giả + web giám sát (Makefile)

Luồng chạy đầy đủ, không cần camera thật:

```text
data/sample_conveyor.mp4
        │  ffmpeg (loop, realtime)
        ▼
MediaMTX RTSP server  :554  ──  rtsp://admin:123456@192.168.1.100:554/stream
        │
        ▼
App C#  (YOLO ONNX → ByteTrack → LineCounter)
        │  Kestrel
        ▼
Web dashboard  http://127.0.0.1:8090/   (MJPEG + REST API)
```

### 8.1. Chạy nhanh

```powershell
make up        # bật camera giả + app đếm + dashboard, tự mở trình duyệt
make status    # xem process, port và số đếm trực tiếp
make logs      # theo dõi log (Ctrl+C để thoát)
make down      # dừng toàn bộ
```

`make up` sẽ:

1. Tự tải **MediaMTX** (RTSP server) vào `tools/mediamtx/` nếu chưa có.
2. Chạy `ffmpeg` phát lặp `data/sample_conveyor.mp4` vào `rtsp://127.0.0.1:554/stream`
   (realtime, 30 fps).
3. Build & chạy app C# ở chế độ không cửa sổ, đọc luồng RTSP, đếm qua vạch.
4. Mở dashboard tại `http://127.0.0.1:8090/`.

Yêu cầu: Node.js (chỉ để render video), `ffmpeg`/`ffprobe` trong PATH, .NET 8 SDK,
port **554** và **8090** đang trống. MediaMTX được tải tự động, không cần cài.

> **Lưu ý về cổng 8080:** `8080` là cổng mặc định của **llama.cpp server**, nên dashboard
> của dự án dùng `8090`. Nếu cổng bị chương trình khác chiếm, `make up` sẽ báo lỗi rõ ràng
> thay vì mở nhầm UI của server đó. Mọi response của dashboard đều có header
> `X-YOLOByteTrack-Dashboard: 1` để phân biệt. Đổi cổng khi cần:
> `make up DASHBOARD_URL=http://127.0.0.1:9000/`

### 8.2. Địa chỉ camera "Wi-Fi"

| Địa chỉ | Ghi chú |
| --- | --- |
| `rtsp://admin:123456@192.168.1.100:554/stream` | URL camera yêu cầu, cần IP alias |
| `rtsp://admin:123456@127.0.0.1:554/stream` | Dùng tự động nếu máy chưa có IP `192.168.1.100` |

rtsp://admin:admin123@192.168.1.108:554/cam/realmonitor?channel=1&subtype=0

Windows không cho phép thêm IP phụ nếu không có quyền admin. Chạy:

```powershell
make ip-alias          # thêm 192.168.1.100/24 vào card mạng đang dùng (UAC)
make ip-alias-remove   # gỡ alias khi không cần nữa
```

Sau khi thêm alias, URL `rtsp://admin:123456@192.168.1.100:554/stream` hoạt động
với mọi client (VLC, ffplay, app C#, đầu ghi…). MediaMTX bắt buộc đăng nhập
`admin` / `123456` khi đọc luồng, giống camera IP thật; ffmpeg đẩy luồng vào thì không cần mật khẩu.

### 8.3. Web dashboard

| Endpoint | Mô tả |
| --- | --- |
| `GET /` | Trang giám sát (khung hình + số đếm + sự kiện) |
| `GET /stream.mjpg` | Luồng MJPEG đã vẽ bounding box, track ID, vạch đếm |
| `GET /snapshot.jpg` | Ảnh JPEG mới nhất |
| `GET /api/stats` | JSON: tổng đếm, theo lớp, FPS, track, lượt detect… |
| `POST /api/reset` | Đặt lại bộ đếm về 0 |
| `GET /api/source` | JSON: loại nguồn video hiện tại và link RTSP |
| `POST /api/source` | Đổi link RTSP đang chạy, body `{ "rtspUrl": "rtsp://..." }` |
| `GET /api/config` | Cấu hình demo đang chạy: ngưỡng conf/IoU, hiện box, tail + độ dài tail, box bị lọc, vạch đếm, HUD |
| `POST /api/config` | Chỉnh cấu hình demo lúc đang chạy, chỉ gửi trường cần đổi, vd `{ "confidenceThreshold": 0.3, "showFiltered": true }` |
| `POST /api/config/reset` | Đưa cấu hình demo về mặc định trong `appsettings.json` |
| `GET /view?src=<link>` | Trang xem **stream thô** từ một link — không nhận diện, không đếm, không vẽ box |
| `GET /raw.mjpg?src=<link>` | Luồng MJPEG chuyển tiếp nguyên bản từ link đó |

**Xem stream thô (không có phần đếm):** mở `http://127.0.0.1:8090/view`, dán link
`rtsp://`, `rtsps://`, `http://` hoặc `https://` rồi bấm **Xem**. App mở link bằng
OpenCV/FFmpeg và chuyển tiếp hình sang trình duyệt dưới dạng MJPEG, không chạy
YOLO/ByteTrack/LineCounter. Có thể dùng trực tiếp
`/raw.mjpg?src=<link đã URL-encode>` để nhúng vào `<img>` ở trang khác. Link không
hợp lệ (rỗng, chứa khoảng trắng, sai giao thức) bị trả về `400` kèm lý do.

**Cấu hình demo trên dashboard:** thẻ **Cấu hình demo** dưới khung hình có slider ngưỡng
tin cậy YOLO (`conf`), ngưỡng IoU/NMS, bật/tắt **Hiện box detect**, bật/tắt **tail** kèm
slider **độ dài tail** (số điểm vệt), bật/tắt **Hiện detect bị lọc trong box lớn** (các box
nhỏ lồng trong box lớn đang bị lọc sẽ hiện viền cam, nhãn `LOC`), bật/tắt vạch đếm và bảng
thông số trên hình; nút **Mặc định** đưa mọi thứ về `appsettings.json`. Thay đổi có hiệu lực
ngay trên luồng MJPEG, không cần khởi động lại app.

Badge **LIVE · MJPEG** ở góc dưới bên trái khung hình: app ping định kỳ tới host camera
(với nguồn RTSP). Khi không còn khung hình mới và không ping được camera, badge đổi thành
**OFFLINE** màu xám; khi tín hiệu trở lại badge tự chuyển về **LIVE · MJPEG**.

**Đổi link RTSP không cần khởi động lại:** trên dashboard, nhập link mới vào ô
**Đổi link RTSP** rồi bấm **Đổi link**. App sẽ mở thử link mới trước; nếu kết nối được
thì chuyển ngay sang nguồn mới, còn nếu lỗi thì giữ nguyên nguồn đang chạy và báo lỗi
trên dashboard. Link mới được lưu vào `rtsp-source.json` cạnh file thực thi để lần khởi
động sau tự dùng lại; nếu link đã lưu không mở được, app quay về cấu hình mặc định
(`appsettings.json` / biến môi trường). Muốn xoá link đã lưu, xoá file đó (hoặc chạy
`make clean`) rồi khởi động lại. Có thể đổi bằng API:

```powershell
Invoke-RestMethod -Method Post -Uri http://127.0.0.1:8090/api/source `
  -ContentType 'application/json' `
  -Body '{"rtspUrl":"rtsp://admin:123456@192.168.1.50:554/stream1"}'
```

Dashboard mặc định chỉ nghe `127.0.0.1:8090`. Muốn xem từ máy khác trong LAN:

```powershell
make serve DASHBOARD_URL=http://0.0.0.0:8090/
# rồi mở http://<IP-may-chay>:8090/
```

### 8.4. Cấu hình khi chạy

`make serve` truyền cấu hình qua biến môi trường (app đọc bằng
`AddEnvironmentVariables()`), không cần sửa `appsettings.json`:

| Biến | Giá trị mặc định trong demo |
| --- | --- |
| `VideoSource__Type` | `RTSP` |
| `VideoSource__RtspUrl` | URL camera ở trên |
| `Model__OnnxPath` | `models/yolox_s.onnx` nếu có, kế đến `models/conveyor.onnx`, cuối cùng `models/best.onnx` |
| `Model__Format` | `auto` (tự nhận diện `yolov8`/`yolox` theo shape output; có thể ép `yolox` hoặc `yolov8`) |
| `Model__ConfidenceThreshold` | `0.45` |
| `Model__MinAspectRatio` | `0.8` (bỏ box bẹt ngang) |
| `Model__MaxAreaRatio` | `0.2` (bỏ box chiếm >20% khung hình) |
| `Dashboard__Enabled` | `true` |
| `Dashboard__Url` | `http://127.0.0.1:8090/` |
| `Display__ShowWindow` | `false` |

Có thể chạy trực tiếp app với dashboard:

```powershell
src\YOLOByteTrack.App\bin\Debug\net8.0\YOLOByteTrack.App.exe --web
```

App tự chọn `models/conveyor.onnx` nếu có, ngược lại dùng `models/best.onnx`. Nếu app
chết khi chạy ẩn, xem thêm `crash.log` cạnh file exe.

### 8.5. Model riêng cho băng tải 3D

`models/best.onnx` (COCO) nhận lon rất kém. Repo có pipeline sinh dataset và
fine-tune ngay trên scene 3D:

```powershell
make train-dataset   # render 600 ảnh + nhãn YOLO vào data/dataset (camera/ánh sáng/vị trí random)
make train-model     # fine-tune YOLO11n (CPU) → models/conveyor.onnx
make down; make up   # nạp model mới
```

Muốn đổi số ảnh: `make train-dataset DATASET=1000`.
`make train-model` chạy trên CPU (mất khoảng 10–20 phút tuỳ máy); có GPU thì
chỉnh `Device=0` trong `scripts/dev/train-model.ps1`.

Model `models/conveyor.onnx` trong repo được train 1 epoch trên 540 ảnh (mAP50 = 0.947)
— đủ tốt cho video demo: mọi lon được nhận với confidence ~100%.

### 8.6. Đếm chính xác: những gì đã xử lý

Video demo có đúng **7 lon đi qua vạch mỗi 10 giây** (0.70 lon/giây). Để con số trên
dashboard khớp với thực tế, ba chỗ sau đã được xử lý:

| Vấn đề | Cách xử lý |
| --- | --- |
| Model COCO nhận cả mặt băng tải thành "sản phẩm" | `Model:MinAspectRatio` / `Model:MaxAreaRatio` lọc box bẹt ngang và box quá lớn |
| Tracker tách một lon thành nhiều TrackId (mỗi lần mất detect) | Thêm vòng khớp theo khoảng cách tâm trong `ByteTracker`, chỉ tạo ID mới khi thật sự không khớp |
| Cùng một lon bị đếm 2 lần sát nhau | `LineCounter` bỏ qua lần cắt vạch thứ hai trong 1.2 s ở cùng vị trí dọc theo vạch |

Kết quả đo trên máy CPU (i7-11800H, 8 FPS): **0.70 lon/giây**, trùng ground truth.

### 8.7. Hỗ trợ YOLOX-S (Apache 2.0)

`YoloOnnxDetector` hỗ trợ cả YOLOv8/YOLO11 (Ultralytics) và YOLOX (Megvii) qua
`Model:Format` (`auto` mặc định). Với YOLOX, detector tự dùng tiền xử lý BGR thô
0–255, letterbox góc trên-trái, giải mã grid/stride và nhân objectness × class score.

`models/yolox_s.onnx` là YOLOX-S COCO pretrained (Apache 2.0). Trọng số COCO gốc chỉ
nhận lon demo là "cup"/"wine glass" với recall thấp (~44% ở conf 0.3, ~72% ở conf 0.1)
nên không dùng trực tiếp để đếm chính xác.

`models/yolox_conveyor.onnx` là YOLOX-S fine-tune 1 lớp `product` trên `data/dataset`
(416×416, 540 ảnh train / 60 ảnh val) và đang là model mặc định trong `appsettings.json`
(`ClassNames: ["product"]`, conf 0.45). Pipeline fine-tune nằm trong `tools/YOLOX/`:

```powershell
# Chuyển data/dataset sang COCO (+ ảnh copy) vào data/yolox_dataset, train 50 epoch CPU, export ONNX
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/dev/train-yolox.ps1 -Epochs 50 -Batch 16 -Threads 12
```

- Exp cấu hình: `tools/YOLOX/exps/example/custom/yolox_conveyor.py`
- Log huấn luyện: `scripts/runs/yolox/train_console.log` và
  `scripts/runs/yolox/yolox_conveyor/train_log.txt`
- Checkpoint: `scripts/runs/yolox/yolox_conveyor/best_ckpt.pth`
- YOLOX gốc (Apache 2.0) được patch nhỏ để chạy CPU-only trên Windows
  (bỏ JIT C++ COCOeval, prefetcher/evaluator không bắt buộc CUDA, `torch.load(..., weights_only=False)`).

Kết quả fine-tune 50 epoch (CPU i7-11800H, ~2 giờ):

- Val: **AP50 = 98.9%**, **AP50:95 = 87.7%**, AR@100 = 89.8%.
- Recall trên 292 box ground-truth của video demo (`tools/conveyor3d/out/truth.json`): **96.6%** ở conf 0.45
  (YOLOX-S COCO pretrained chỉ 43.6% ở conf 0.3).
- ONNX cuối: input `[1, 3, 416, 416]`, output `[1, 3549, 6]` (raw YOLOX 1 lớp), ~48–52 ms/lần
  trên CPU; app đạt **~11.1 FPS** (pretrained @640 chỉ ~3.4 FPS, model YOLO11n cũ ~8.9 FPS).
- Đếm trên `data/sample_conveyor.mp4` (VideoFile): 20 lon / 28.3 giây video (ground truth 19.8);
  demo RTSP: 10 lon / 14 giây, 11.2 FPS.
