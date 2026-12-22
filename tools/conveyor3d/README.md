# Conveyor 3D — video test tổng hợp cho YOLOByteTrack

Công cụ render **video 3D tổng hợp** (lon nước ngọt chạy trên băng tải) để test app
C# mà không cần quay camera thật.

- **Model lon:** dựng procedural bằng Three.js (thân lon nhôm dạng lathe, nắp/nắp kéo,
  label canvas nhiều màu) → xuất kèm file `assets/models/soda_can.glb`.
  Toàn bộ model & texture do script sinh ra, **miễn phí, không vướng bản quyền (CC0)**.
- **Video:** 1280x720, 30 fps, 10 giây, **loop liền mạch** (đúng 1 vòng băng tải).
- **Đầu ra:**
  - `data/sample_conveyor.mp4` — video để chạy app (`VideoSource.Type = "VideoFile"`)
  - `assets/models/soda_can.glb` — model 3D dùng lại được (Blender/Three.js/Unity…)
  - `assets/preview.png` — ảnh xem nhanh
  - `tools/conveyor3d/out/truth.json` — bounding box ground-truth từng frame (để đối chiếu)

## Yêu cầu

- Node.js 18+
- Microsoft Edge hoặc Google Chrome cài sẵn (render WebGL headless, không cần GPU rời)
- `ffmpeg` trong PATH (hoặc set biến môi trường `FFMPEG_PATH`)

## Chạy

```powershell
cd tools/conveyor3d
npm install                # lần đầu: three + puppeteer-core
node render.mjs            # render đầy đủ (~2 phút với SwiftShader)
node render.mjs --preview  # chỉ render 1 frame để canh bố cục
node render.mjs --keep-frames  # giữ lại toàn bộ PNG frame trong out/frames
```

## Dataset YOLO tổng hợp (để fine-tune model)

Nếu model COCO nhận lon kém, sinh dataset ngay từ scene 3D này rồi train:

```powershell
cd tools/conveyor3d
node render.mjs --dataset 600     # ~5 phút, ra data/dataset/{images,labels}/{train,val}
```

Mỗi ảnh là một lần ngẫu nhiên hoá camera, FOV, phơi sáng, cường độ đèn, pha băng tải,
vị trí/xoay/tỉ lệ xuất hiện của 7 lon. Nhãn YOLO lấy từ bounding box 3D chiếu xuống
mặt phẳng ảnh (class `0 = product`).

Sau đó train + export:

```powershell
make train-model   # từ thư mục gốc repo -> models/conveyor.onnx
```

Tham số: `node render.mjs --dataset 1000` để sinh nhiều ảnh hơn.

## Tùy chỉnh (trong `scene.js`)

| Hằng số | Ý nghĩa |
| --- | --- |
| `DURATION`, `FPS` | Độ dài video / số khung hình mỗi giây |
| `WRAP` | Quãng đường băng tải chạy trong 1 vòng lặp (m) |
| `BELT_WIDTH`, `BELT_TOP` | Kích thước băng tải |
| `SLOT_GAPS` | Khoảng cách giữa các lon (m) |
| `Z_OFFSETS`, `YAW_OFFSETS` | Lon lệch ngang / xoay quanh trục Y |
| `PALETTES` | Màu + tên nhãn từng lon |
| camera / đèn | trong `init()` |

## Dùng model ngoài (Sketchfab, Poly Pizza, …)

Script render hiện dùng model procedural. Muốn thay bằng file `.glb` tải về:

1. Chỉnh `scene.js`: import `GLTFLoader` từ `three/addons/loaders/GLTFLoader.js`,
   load file `.glb`, chuẩn hóa kích thước lon thật (đường kính 66 mm, cao 118 mm),
   rồi thay `makeCan()` bằng group vừa load.
2. Nguồn model free nên dùng: [Poly Pizza](https://poly.pizza) (CC0),
   [Quaternius](https://quaternius.com) (CC0), Sketchfab filter *Downloadable → CC0*.

> Lưu ý: model có nhãn hiệu thật (Coca-Cola, Pepsi…) thường không phải CC0 — chỉ nên
> dùng cho mục đích cá nhân, không phát hành lại.
