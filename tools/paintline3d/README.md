# PaintLine 3D — Dây chuyền treo sơn ảo & Đặt Camera cho RTSP

Công cụ dựng dây chuyền treo sơn 3D (sử dụng 11 model `.glb` vỏ xe máy trong `assets/models/moto_parts/`) để chọn góc đặt camera và xuất video `data/paint_conveyor.mp4` thay thế luồng RTSP (`rtsp://admin:123456@127.0.0.1:554/stream`).

## 1. Mở giao diện 3D để đặt Camera trực quan

```powershell
node tools/paintline3d/render.mjs --serve 8095
# hoặc: make paintline-view
```

Mở trình duyệt tại `http://127.0.0.1:8095/?ui=1`:
- Kéo chuột trái để xoay cam, chuột phải để dịch chuyển, cuộn để zoom.
- Chọn nhanh các preset camera (`front_line`, `front_line_close`, `front_line_back`, `side_wide`, `side_close`, `front_angled`, `upper_tier`, `lower_tier`), chỉnh `FOV`, màu sơn phôi (`cream`, `pearl`, `mixed`).
- Bấm **Lưu làm góc Cam cho RTSP (`camera.json`)** để lưu tọa độ vào `tools/paintline3d/camera.json`.

## 2. Render video `data/paint_conveyor.mp4`

Video mặc định dùng camera chính diện `front_line`, 55 s @ 30 fps và **lặp khép kín**:
11 loại linh kiện × 2 chùm/vòng, mỗi chùm 8 cái cùng loại treo 2 tầng trên/dưới (4 cái/tầng)
nên mỗi loại đi qua tâm màn hình đúng 2 lần. Muốn đổi bố trí, sửa các hằng số đầu
`scene.js` (`PARTS_PER_TIER`, `CLUSTER_TIERS`, `CLUSTERS_PER_TYPE`, `RACK_SPACING`, `SECONDS_PER_CLUSTER`).

```powershell
node tools/paintline3d/render.mjs
# hoặc chỉ render 1 ảnh xem trước:
node tools/paintline3d/render.mjs --preview
# hoặc chỉ định trực tiếp góc cam qua CLI:
node tools/paintline3d/render.mjs --preset side_close --palette cream
# render đồng bộ 2 góc đối diện (Cam 1 + Cam 2) thành 2 file:
node tools/paintline3d/render.mjs --two-cam
```

### Chế độ render siêu thực (Metallic / Clearcoat / QHD / RT-like)

`scene.js` dùng `MeshPhysicalMaterial` + **clearcoat** + **metal-flake normal map**
(zero-UV safe) cho sơn kim loại ánh kim, IBL (`RoomEnvironment` qua `PMREMGenerator`),
đổ bóng `PCFShadowMap` 4096×4096 (`radius = 3.0`, bias mỏng cho vỏ mảnh), 3-point lighting
+ `RectAreaLight` trần, môi trường xưởng chi tiết 2 phía (tường panel + bump, cột bê tông
có bệ/mặt bích, ốp gạch men chân tường, dầm mái, ống, thảm cáp, pallet, sàn epoxy có lưới
tile + bump). Dọc mỗi tường là các ô cửa sổ thật: khung thép dày, **kính dày hơi đục**
(frosted overlay) nhìn ra **ảnh phố bên ngoài** (2 ảnh luân phiên từng ô) + lan can ban công
sắt. Một **DirectionalLight mặt trời** ấm chiếu xiên qua cửa sổ tạo vệt nắng và bóng đổ
trên sàn/linh kiện (tường & trần dùng shadow proxy ở layer riêng nên nắng chỉ lọt qua ô
cửa), kèm các **tia nắng god-ray** mờ. Sàn dùng `Reflector`
để **phản chiếu phẳng thời gian thực** (mô phỏng ray tracing trên WebGL — WebGL không
chạy được RTX ray tracing thật) kết hợp `postfx.js`: **SSAA + MSAA 4x + FXAA-like
(khử răng cưa) + unsharp + ACES + bloom + split-tone teal/warm + vignette**
(tông tối, sâu và đậm hơn).

| Tham số | Ý nghĩa | Mặc định |
|---|---|---|
| `--quality ultra\|high\|draft` | `ultra`: SSAA 1.5x + PostFX + Reflector; `draft`: tắt PostFX (nhanh) | `ultra` |
| `--ss 1.5` | Hệ số siêu mẫu (1.0 → 2.0) | `1.5` |
| `--finish metallic\|gloss\|semiGloss\|matte` | `metallic` = kim loại ánh kim + clearcoat; `gloss` = bóng gương | `metallic` |
| `--postfx 1\|0` | Bật/tắt hậu xử lý | bật |
| `--rt 1\|0` | Bật/tắt phản chiếu sàn (Reflector) | bật ở `ultra` |
| `--width 2560 --height 1440` | Độ phân giải output | `2560×1440` (QHD 2K) |
| `--two-cam` | Xuất `paint_conveyor_cam1.mp4` + `paint_conveyor_cam2.mp4` | — |

Lệnh đã dùng để render bản QHD 2K siêu thực 2 góc (giữ nguyên tọa độ Cam 1 / Cam 2):

```powershell
node tools/paintline3d/render.mjs --two-cam --quality ultra --ss 1.5 --finish metallic --palette cream --width 2560 --height 1440
```

`render_dataset.mjs` cũng nhận `--realistic` (tương đương `--quality ultra`), `--ss`, `--finish`, `--postfx`.

## 3. Sinh dataset 11 class & train model detect linh kiện

Dataset được sinh tự động từ đúng 11 model `.glb` trong `assets/models/moto_parts/`
(không cần gán box tay): mỗi ảnh là một lần ngẫu nhiên hoá vị trí rack, thời điểm chạy,
góc camera (70% theo các preset của dây chuyền, 30% góc tự do), màu sơn và ánh sáng.
Nhãn YOLO là bounding box 2D chiếu chính xác từ hình học 3D từng mảnh.

```powershell
# 1) Sinh dataset (mặc định 800 ảnh 1280x720 -> data/moto_parts_dataset)
node tools/paintline3d/render_dataset.mjs --count 800
# hoặc: make moto-dataset

# 2) Train YOLOX-S 11 class + export models/yoloSmoto.onnx
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/dev/train-yolox-moto.ps1 -Epochs 20 -Batch 8
# hoặc: make train-moto

# 3) Chấm điểm model ONNX trên chính video dây chuyền (nhãn tự sinh từ scene)
node tools/paintline3d/label_video.mjs
scripts/.venv/Scripts/python.exe scripts/eval_moto_video.py --onnx models/yoloSmoto.onnx
# hoặc: make label-moto-video && make eval-moto
```

Tham số hữu ích của `render_dataset.mjs`: `--count`, `--out`, `--seed`, `--val-ratio`,
`--line-ratio` (tỉ lệ ảnh theo camera dây chuyền), `--negatives` (ảnh không có linh kiện),
`--width` / `--height`, `--jpeg-quality`.

Dataset có 11 class theo thứ tự:

`0 COVER_HANDLE_FRONT · 1 OVER_HEAD_LIGHT · 2 COVER_MASK · 3 COVER_FRONT_SHIELD · 4 FENDER_FRONT · 5 COVER_SIDE_UPR_LH · 6 COVER_SIDE_UPR_RH · 7 COVER_BODY_LH · 8 COVER_BODY_RH · 9 COVER_CENTER · 10 COVER_TAIL_LIGHT`

> Model chỉ có đúng 11 class này nên người, băng tải hay vật khác không bị detect.

## 4. Phát thay luồng RTSP

`scripts/dev/start-stream.ps1` mặc định phát `data/paint_conveyor.mp4` qua MediaMTX + ffmpeg:

```powershell
make stream   # chỉ bật luồng RTSP
make up       # bật luồng RTSP + app YOLOByteTrack + dashboard
```

Render lại 2 video cho mô phỏng 2 camera RTSP đối diện (`stream_2cam_rtsp.mjs` đọc
`data/paint_conveyor_real_cam1.mp4` + `data/paint_conveyor_real_cam2.mp4`):

```powershell
make paintline-render-2cam
# tùy chỉnh số chunk song song hoặc tham số render:
make paintline-render-2cam CAM_CHUNKS=4 RENDER_2CAM_ARGS="--width 1920 --height 1080 --fps 30 --speed 0.0225 --out data/paint_conveyor_real.mp4"
```
