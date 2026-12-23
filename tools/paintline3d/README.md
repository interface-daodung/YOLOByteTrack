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

Video mặc định dùng camera chính diện `front_line`, 55 s @ 60 fps và **lặp khép kín**:
11 loại linh kiện × 2 chùm/vòng, mỗi chùm 8 cái cùng loại treo 2 tầng trên/dưới (4 cái/tầng)
nên mỗi loại đi qua tâm màn hình đúng 2 lần. Muốn đổi bố trí, sửa các hằng số đầu
`scene.js` (`PARTS_PER_TIER`, `CLUSTER_TIERS`, `CLUSTERS_PER_TYPE`, `RACK_SPACING`, `SECONDS_PER_CLUSTER`).

```powershell
node tools/paintline3d/render.mjs
# hoặc chỉ render 1 ảnh xem trước:
node tools/paintline3d/render.mjs --preview
# hoặc chỉ định trực tiếp góc cam qua CLI:
node tools/paintline3d/render.mjs --preset side_close --palette cream
```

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
