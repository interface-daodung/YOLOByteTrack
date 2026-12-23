# Moto Parts 3D — Mô Hình 3D & Lộ Trình Train YOLOX-S Đếm Vỏ Xe Máy (11 Class)

Thư mục này chứa bộ **11 mô hình 3D (`.glb`)** của **9 mẫu linh kiện vỏ xe máy** (trong đó **2 mẫu có bản Trái `LH` / Phải `RH` được lật đối xứng**), phục vụ cho:
1. Sinh dataset tổng hợp chuẩn COCO/YOLO với nhiều góc quay, ánh sáng, màu sơn (Zone A/B/C) và trạng thái trên băng chuyền.
2. Huấn luyện model nền **YOLOX-S** (`num_classes = 11`) và export sang **ONNX** để chạy realtime với **ByteTrack + LineCounter (C#)**.

---

## 1. Danh sách 11 Class (từ 9 mẫu linh kiện)

Để model nhận diện và đếm chuẩn **Trái (`LH`)** và **Phải (`RH`)** thay vì gộp chung, 2 linh kiện đối xứng (`COVER_SIDE_UPR` và `COVER_BODY`) được tách thành 2 class riêng biệt và tạo file 3D lật gương tương ứng:

| Class ID | Tên Class | Mẫu gốc | Phân biệt Trái/Phải | File 3D (`.glb`) | Đặc điểm hình học chính |
| :---: | :--- | :--- | :---: | :--- | :--- |
| `0` | `COVER_HANDLE_FRONT` | 1. COVER_HANDLE_FRONT | Không | `01_cover_handle_front.glb` | Ốp đầu ghi đông trước, khoét tròn lớn ở giữa cho đèn pha, 2 cánh tay lái vươn sang hai bên, viền dưới tối màu |
| `1` | `OVER_HEAD_LIGHT` | 2. OVER_HEAD_LIGHT | Không | `02_over_head_light.glb` | Vành/viền tròn bọc ngoài đèn pha dạng vòng xuyến bo cong |
| `2` | `COVER_MASK` | 3. Cover Mask | Không | `03_cover_mask.glb` | Mặt nạ trước dạng khiên thuôn nhọn về dưới, có 3–4 khe gió ngang ở nửa dưới và chốt nhỏ ở đáy |
| `3` | `COVER_FRONT_SHIELD` | 4. Cover Front Shield | Không | `04_cover_front_shield.glb` | Yếm trước lớn dạng vòm chữ U ngược, khoét chữ V ở giữa, khoét 2 khe hông và vòm bánh xe phía dưới |
| `4` | `FENDER_FRONT` | 5. FENDER_FRONT | Không | `05_fender_front.glb` | Dè chắn bùn trước cong ôm bánh xe, đầu trước thuôn dài, đuôi sau có phần ngàm tối màu |
| `5` | `COVER_SIDE_UPR_LH` | 6. COVER_SIDE_UPR_LH/RH | **Trái (LH)** | `06_cover_side_upr_lh.glb` | Ốp sườn trên bên trái dạng thuôn dài vuốt cong lên ở đầu, mép trên/dưới có gờ viền tối |
| `6` | `COVER_SIDE_UPR_RH` | 6. COVER_SIDE_UPR_LH/RH | **Phải (RH - lật)** | `07_cover_side_upr_rh.glb` | Bản lật đối xứng gương của `COVER_SIDE_UPR_LH` (mặt phải) |
| `7` | `COVER_BODY_LH` | 7. COVER_BODY_LH/RH | **Trái (LH)** | `08_cover_body_lh.glb` | Ốp thân xe/cốp hông bên trái phình cong 3D, đầu nhọn về sau, mép trước có ngàm cắt khúc |
| `8` | `COVER_BODY_RH` | 7. COVER_BODY_LH/RH | **Phải (RH - lật)** | `09_cover_body_rh.glb` | Bản lật đối xứng gương của `COVER_BODY_LH` (mặt phải) |
| `9` | `COVER_CENTER` | 8. COVER_CENTER | Không | `10_cover_center.glb` | Ốp giữa (yếm giữa/nắp hộc) dạng thang bo tròn, khoét chữ U ở cạnh trên và 2 tai gắn ở góc trên |
| `10` | `COVER_TAIL_LIGHT` | 9. COVER_TAIL_LIGHT | Không | `11_cover_tail_light.glb` | Ốp đèn hậu hình chữ U thuôn, khoét lỗ bầu dục/oval lớn ở giữa cho cụm đèn hậu |

---

## 2. Cấu trúc file

```text
tools/moto_parts3d/
├── README.md                 # Tài liệu này
├── parts.js                  # Code Three.js dựng hình 3D cho 9 mẫu + 2 bản lật LH/RH (11 model)
├── export_and_preview.mjs    # Script Node.js + Edge headless xuất 11 file .glb và ảnh preview
└── out/                      # Thư mục tạm chứa kết quả render kiểm tra

assets/
├── models/
│   └── moto_parts/           # 11 file .glb xuất ra từ parts.js
│       ├── 01_cover_handle_front.glb
│       ├── ...
│       └── 11_cover_tail_light.glb
└── moto_parts_preview.png    # Bảng tổng hợp hình ảnh 11 model 3D (góc chính + góc nghiêng)
```

---

## 3. Cách tạo lại 11 model `.glb` & ảnh preview

Yêu cầu: đã chạy `npm install` trong `tools/paintline3d` (dùng chung `three` và `puppeteer-core`) và có Microsoft Edge hoặc Google Chrome.

```powershell
node tools/moto_parts3d/export_and_preview.mjs
```

Kết quả:
- Xuất đủ **11 file `.glb`** vào `assets/models/moto_parts/`.
- Xuất ảnh kiểm tra tổng hợp **`assets/moto_parts_preview.png`** hiển thị cả 11 linh kiện ở góc nhìn chuẩn và góc nghiêng 3D để đối chiếu với bản vẽ gốc.

---

## 4. Lộ trình các bước tiếp theo (Phần 2)

1. **Sinh dataset tổng hợp từ 11 file `.glb`**:
   - Dựng scene băng chuyền treo/nằm ngang với ánh sáng, phông nền, góc camera và màu sơn (Zone A/B/C: trắng ngọc trai, đen nhám, xám bạc, đỏ, xanh...) ngẫu nhiên.
   - Chiếu bounding box 3D ra 2D để sinh nhãn **COCO JSON** (`instances_train2017.json`, `instances_val2017.json`) cho 11 class (`0..10`).
2. **Huấn luyện YOLOX-S (`num_classes = 11`)**:
   - Fine-tune từ pretrained `yolox_s.pth` trong `tools/YOLOX/`.
   - Export model sang `models/yolox_moto_parts.onnx`.
3. **Dựng dây chuyền giả lập & test demo trên `YOLOByteTrack.App`**:
   - Render video băng chuyền chạy lần lượt 11 loại linh kiện (`data/sample_moto_conveyor.mp4`).
   - Cấu hình `appsettings.json` trỏ tới `models/yolox_moto_parts.onnx` và danh sách 11 nhãn class để kiểm tra độ chính xác detect, tracking (ByteTrack) và đếm qua vạch.
