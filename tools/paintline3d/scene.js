import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { RoomEnvironment } from 'three/addons/environments/RoomEnvironment.js';
import { RectAreaLightUniformsLib } from 'three/addons/lights/RectAreaLightUniformsLib.js';
import { Reflector } from 'three/addons/objects/Reflector.js';
import { PaintlinePostFX } from './postfx.js';

export const FPS = 30;

// ---------------------------------------------------------------------------
// Bố trí dây chuyền treo sơn
//
// Mỗi "chùm" (cluster) = 8 linh kiện CÙNG LOẠI treo thành 2 tầng trên/dưới
// (mỗi tầng 4 cái trên thanh ngang), mặt trước hướng về camera chính diện (+Z)
// - giống các chùm vỏ nhựa trắng treo trên móc trong ảnh nhà máy thực tế.
// Nhờ nhiều bản sao giống nhau, khi vài cái bị che khuất thì các cái còn lại
// vẫn đủ để model nhận ra.
//
// Một vòng chạy kín (loop) cho MỖI LOẠI đi qua tâm màn hình 2 lần:
//   NUM_CLUSTERS = PART_FILES.length * CLUSTERS_PER_TYPE  (11 * 2 = 22 chùm)
// Chuyền đi đúng 1 vòng WRAP trong DURATION giây nên video lặp khép kín.
// ---------------------------------------------------------------------------
export const PART_FILES = [
  { id: 0, name: 'COVER_HANDLE_FRONT', file: '01_cover_handle_front.glb' },
  { id: 1, name: 'OVER_HEAD_LIGHT', file: '02_over_head_light.glb' },
  { id: 2, name: 'COVER_MASK', file: '03_cover_mask.glb' },
  { id: 3, name: 'COVER_FRONT_SHIELD', file: '04_cover_front_shield.glb' },
  { id: 4, name: 'FENDER_FRONT', file: '05_fender_front.glb' },
  { id: 5, name: 'COVER_SIDE_UPR_LH', file: '06_cover_side_upr_lh.glb' },
  { id: 6, name: 'COVER_SIDE_UPR_RH', file: '07_cover_side_upr_rh.glb' },
  { id: 7, name: 'COVER_BODY_LH', file: '08_cover_body_lh.glb' },
  { id: 8, name: 'COVER_BODY_RH', file: '09_cover_body_rh.glb' },
  { id: 9, name: 'COVER_CENTER', file: '10_cover_center.glb' },
  { id: 10, name: 'COVER_TAIL_LIGHT', file: '11_cover_tail_light.glb' },
];

export const PARTS_PER_TIER = 4; // 4 mảng giống nhau / tầng (như ảnh nhà máy)
export const CLUSTER_TIERS = 2; // 2 tầng trên/dưới
export const CLUSTER_SIZE = PARTS_PER_TIER * CLUSTER_TIERS; // 8 mảng / chùm
export const CLUSTERS_PER_TYPE = 2; // mỗi loại xuất hiện 2 chùm / vòng
export const NUM_CLUSTERS = PART_FILES.length * CLUSTERS_PER_TYPE;
export const RACK_SPACING = 1.5; // khoảng cách tâm 2 chùm
export const WRAP = RACK_SPACING * NUM_CLUSTERS; // 33.0 m = 1 vòng kín
export const RACKS_PER_LOOP = NUM_CLUSTERS; // đi đúng 1 vòng mỗi loop -> lặp khép kín
export const SECONDS_PER_CLUSTER = 2.5; // thời gian 1 chùm đi qua tâm màn hình
export const DURATION = NUM_CLUSTERS * SECONDS_PER_CLUSTER; // 55 s
export const FRAMES = FPS * DURATION;

// Thứ tự chùm trên dây: [0..10] rồi [0..10] -> mỗi loại đi qua camera 2 lần / vòng.
export const CLUSTER_SEQUENCE = Array.from(
  { length: NUM_CLUSTERS },
  (_, i) => i % PART_FILES.length
);

// Hình học chùm treo 4 hướng: 2 tầng trên/dưới x 4 linh kiện móc tỏa ra 4 hướng quanh trục
export const CLUSTER_RADIUS = 0.22; // bán kính tay đòn móc 4 hướng
const CLUSTER_BAR_Y = 2.08; // vòng tay đòn tầng trên
const CLUSTER_LOWER_BAR_Y = 1.46; // vòng tay đòn tầng dưới
const CLUSTER_PART_UP_Y = 1.84; // tâm linh kiện tầng trên
const CLUSTER_PART_LO_Y = 1.22; // tâm linh kiện tầng dưới
const LINE_LEN = WRAP + 8; // ray + nhà xưởng dài hơn 1 vòng để rack không treo lơ lửng

// Hướng mặt trời (dùng chung cho DirectionalLight mặt trời và các tia nắng god-ray)
const SUN_LIGHT_POS = [4.5, 11.0, 9.0];
const SUN_LIGHT_TARGET = [0, 1.0, 0.0];

export const CAMERA_PRESETS = {
  front_line: {
    label: 'Chính diện dây chuyền (Cam 1 tối ưu đối xứng)',
    pos: [-0.30, 2.15, -1.75],
    target: [0, 1.54, 0],
    fov: 44,
  },
  front_line_close: {
    label: 'Chính diện đối diện (Cam 2 tối ưu đối xứng)',
    pos: [0.30, 2.15, 1.75],
    target: [0, 1.54, 0],
    fov: 44,
  },
  front_line_back: {
    label: 'Chính diện hướng đối diện (nhìn từ phía sau dây chuyền)',
    pos: [0, 1.62, -1.65],
    target: [0, 1.58, 0],
    fov: 46,
  },
  side_wide: {
    label: 'Góc nghiêng tổng thể (như ảnh thực tế)',
    pos: [-2.65, 1.78, 3.05],
    target: [0.65, 1.55, -0.15],
    fov: 44,
  },
  side_close: {
    label: 'Cam soi ngang cận cảnh (khuyên dùng cho AI đếm)',
    pos: [0.0, 1.58, 2.15],
    target: [0.0, 1.55, 0.0],
    fov: 42,
  },
  front_angled: {
    label: 'Góc chéo dọc chuyền (tách lớp trước/sau)',
    pos: [2.10, 1.78, 1.95],
    target: [-0.45, 1.52, 0.0],
    fov: 44,
  },
  upper_tier: {
    label: 'Cam tầng trên (ngang tầm móc treo)',
    pos: [0.15, 1.95, 1.55],
    target: [0.0, 1.78, 0.0],
    fov: 40,
  },
  lower_tier: {
    label: 'Cam tầng dưới (ngang tầm đáy linh kiện)',
    pos: [0.15, 1.25, 1.55],
    target: [0.0, 1.38, 0.0],
    fov: 40,
  },
};

const PAINT_PALETTES = {
  cream: [0xdccaa6],
  pearl: [0xccd5dd],
  mixed: [0xd8c7a4, 0xbcc6cf, 0xa32424, 0x1a3762, 0x2a2f34],
};

// Realistic motorcycle paint finish presets.
// `metallic` = sơn kim loại ánh kim (metal flake + clearcoat bóng gương).
const PAINT_FINISH = {
  metallic:   { roughness: 0.22, metalness: 0.38, clearcoat: 1.0, clearcoatRoughness: 0.05, envMapIntensity: 1.25, flake: true,  anisotropy: 0.0 },
  gloss:      { roughness: 0.18, metalness: 0.14, clearcoat: 1.0, clearcoatRoughness: 0.07,  envMapIntensity: 1.05, flake: false, anisotropy: 0.0 },
  semiGloss:  { roughness: 0.30, metalness: 0.10, clearcoat: 0.65, clearcoatRoughness: 0.15, envMapIntensity: 0.75, flake: false, anisotropy: 0.0 },
  matte:      { roughness: 0.62, metalness: 0.04, clearcoat: 0.0, clearcoatRoughness: 0.4,   envMapIntensity: 0.50, flake: false, anisotropy: 0.0 },
};

// Procedural metal-flake normal map shared by all metallic-paint materials.
let _paintFlakeNormal = null;
function getPaintFlakeNormal() {
  if (_paintFlakeNormal) return _paintFlakeNormal;
  const size = 256;
  const c = document.createElement('canvas');
  c.width = size;
  c.height = size;
  const ctx = c.getContext('2d');
  const img = ctx.createImageData(size, size);
  let seed = 1337;
  const rand = () => {
    seed = (seed * 1664525 + 1013904223) >>> 0;
    return seed / 4294967296;
  };
  for (let i = 0; i < size * size; i++) {
    // Random micro-facet normals: subtle sparkle under clearcoat
    const nx = (rand() - 0.5) * 0.9;
    const ny = (rand() - 0.5) * 0.9;
    const nz = Math.sqrt(Math.max(0.01, 1 - nx * nx - ny * ny));
    img.data[i * 4 + 0] = Math.round((nx * 0.5 + 0.5) * 255);
    img.data[i * 4 + 1] = Math.round((ny * 0.5 + 0.5) * 255);
    img.data[i * 4 + 2] = Math.round((nz * 0.5 + 0.5) * 255);
    img.data[i * 4 + 3] = 255;
  }
  ctx.putImageData(img, 0, 0);
  const tex = new THREE.CanvasTexture(c);
  tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
  tex.repeat.set(3, 3);
  tex.anisotropy = 8;
  tex.needsUpdate = true;
  _paintFlakeNormal = tex;
  return tex;
}

function createFloorTexture() {
  const c = document.createElement('canvas');
  c.width = 1024;
  c.height = 1024;
  const ctx = c.getContext('2d');

  // Deep industrial teal epoxy base
  const grad = ctx.createLinearGradient(0, 0, 1024, 1024);
  grad.addColorStop(0, '#244b46');
  grad.addColorStop(0.5, '#1d403c');
  grad.addColorStop(1, '#183532');
  ctx.fillStyle = grad;
  ctx.fillRect(0, 0, 1024, 1024);

  // Epoxy tile grid (expansion joints) — adds perspective detail to floor
  ctx.strokeStyle = 'rgba(6, 20, 18, 0.55)';
  ctx.lineWidth = 3;
  for (let i = 0; i <= 1024; i += 128) {
    ctx.beginPath();
    ctx.moveTo(i, 0);
    ctx.lineTo(i, 1024);
    ctx.stroke();
    ctx.beginPath();
    ctx.moveTo(0, i);
    ctx.lineTo(1024, i);
    ctx.stroke();
  }
  ctx.strokeStyle = 'rgba(120, 175, 165, 0.10)';
  ctx.lineWidth = 1;
  for (let i = 1; i <= 1024; i += 128) {
    ctx.beginPath();
    ctx.moveTo(i + 2, 0);
    ctx.lineTo(i + 2, 1024);
    ctx.stroke();
    ctx.beginPath();
    ctx.moveTo(0, i + 2);
    ctx.lineTo(1024, i + 2);
    ctx.stroke();
  }

  // Scuffs, paint drips & subtle epoxy speckle (high-density grunge)
  let seed = 4242;
  const rand = () => {
    seed = (seed * 1664525 + 1013904223) >>> 0;
    return seed / 4294967296;
  };
  for (let i = 0; i < 9000; i++) {
    const px = rand() * 1024;
    const py = rand() * 1024;
    const r = 0.5 + rand() * 1.8;
    ctx.fillStyle = i % 2 === 0
      ? `rgba(255,255,255,${(0.015 + rand() * 0.04).toFixed(3)})`
      : `rgba(0,0,0,${(0.02 + rand() * 0.06).toFixed(3)})`;
    ctx.fillRect(px, py, r, r);
  }
  // Faint rubber scuff streaks along traffic direction
  for (let i = 0; i < 40; i++) {
    const y = rand() * 1024;
    const x = rand() * 1024;
    const len = 80 + rand() * 260;
    ctx.strokeStyle = `rgba(8, 16, 15, ${(0.04 + rand() * 0.07).toFixed(3)})`;
    ctx.lineWidth = 1 + rand() * 1.5;
    ctx.beginPath();
    ctx.moveTo(x, y);
    ctx.lineTo(x + len, y + (rand() - 0.5) * 6);
    ctx.stroke();
  }

  const tex = new THREE.CanvasTexture(c);
  tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
  tex.repeat.set(10, 5);
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = 16;
  return tex;
}

function createFloorBumpTexture() {
  const c = document.createElement('canvas');
  c.width = 512;
  c.height = 512;
  const ctx = c.getContext('2d');
  ctx.fillStyle = '#808080';
  ctx.fillRect(0, 0, 512, 512);
  // Recessed tile joints
  ctx.strokeStyle = '#4a4a4a';
  ctx.lineWidth = 4;
  for (let i = 0; i <= 512; i += 64) {
    ctx.beginPath();
    ctx.moveTo(i, 0);
    ctx.lineTo(i, 512);
    ctx.stroke();
    ctx.beginPath();
    ctx.moveTo(0, i);
    ctx.lineTo(512, i);
    ctx.stroke();
  }
  // Micro orange-peel epoxy grain
  let seed = 9173;
  const rand = () => {
    seed = (seed * 1103515245 + 12345) >>> 0;
    return seed / 4294967296;
  };
  for (let i = 0; i < 14000; i++) {
    const v = Math.round(110 + rand() * 50);
    ctx.fillStyle = `rgb(${v},${v},${v})`;
    ctx.fillRect(rand() * 512, rand() * 512, 1.5, 1.5);
  }
  const tex = new THREE.CanvasTexture(c);
  tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
  tex.repeat.set(10, 5);
  tex.anisotropy = 16;
  return tex;
}

function createWallTexture() {
  const c = document.createElement('canvas');
  c.width = 512;
  c.height = 256;
  const ctx = c.getContext('2d');
  const grad = ctx.createLinearGradient(0, 0, 0, 256);
  grad.addColorStop(0, '#3f6866');
  grad.addColorStop(1, '#2c5350');
  ctx.fillStyle = grad;
  ctx.fillRect(0, 0, 512, 256);

  // Industrial wall panel grid
  ctx.strokeStyle = 'rgba(8, 24, 22, 0.45)';
  ctx.lineWidth = 3;
  for (let x = 0; x <= 512; x += 64) {
    ctx.beginPath();
    ctx.moveTo(x, 0);
    ctx.lineTo(x, 256);
    ctx.stroke();
  }
  ctx.beginPath();
  ctx.moveTo(0, 128);
  ctx.lineTo(512, 128);
  ctx.stroke();

  // Grime / weathering streaks
  let seed = 771;
  const rand = () => {
    seed = (seed * 1664525 + 1013904223) >>> 0;
    return seed / 4294967296;
  };
  for (let i = 0; i < 120; i++) {
    const x = rand() * 512;
    const y = rand() * 80;
    ctx.strokeStyle = `rgba(8, 22, 20, ${(0.04 + rand() * 0.07).toFixed(3)})`;
    ctx.lineWidth = 1 + rand() * 2;
    ctx.beginPath();
    ctx.moveTo(x, y);
    ctx.lineTo(x + (rand() - 0.5) * 8, y + 60 + rand() * 120);
    ctx.stroke();
  }
  const tex = new THREE.CanvasTexture(c);
  tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
  tex.repeat.set(LINE_LEN / 2.4, 2);
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = 16;
  return tex;
}

function createHazardStripeTexture() {
  const c = document.createElement('canvas');
  c.width = 512;
  c.height = 64;
  const ctx = c.getContext('2d');
  ctx.fillStyle = '#d8a917';
  ctx.fillRect(0, 0, 512, 64);
  ctx.fillStyle = '#171b1d';
  for (let x = -64; x < 512; x += 64) {
    ctx.beginPath();
    ctx.moveTo(x, 64);
    ctx.lineTo(x + 32, 0);
    ctx.lineTo(x + 64, 0);
    ctx.lineTo(x + 32, 64);
    ctx.closePath();
    ctx.fill();
  }
  // Worn paint
  let seed = 331;
  const rand = () => {
    seed = (seed * 1664525 + 1013904223) >>> 0;
    return seed / 4294967296;
  };
  for (let i = 0; i < 900; i++) {
    ctx.fillStyle = `rgba(20, 28, 26, ${(0.05 + rand() * 0.12).toFixed(3)})`;
    ctx.fillRect(rand() * 512, rand() * 64, 1 + rand() * 3, 1 + rand() * 3);
  }
  const tex = new THREE.CanvasTexture(c);
  tex.wrapS = THREE.RepeatWrapping;
  tex.repeat.set(LINE_LEN / 1.8, 1);
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = 16;
  return tex;
}

function createWarningSignTexture() {
  const c = document.createElement('canvas');
  c.width = 512;
  c.height = 160;
  const ctx = c.getContext('2d');
  ctx.fillStyle = '#e8ecef';
  ctx.fillRect(0, 0, 512, 160);
  ctx.strokeStyle = '#9c2b2b';
  ctx.lineWidth = 6;
  ctx.strokeRect(6, 6, 500, 148);

  ctx.fillStyle = '#1f2937';
  ctx.font = 'bold 20px sans-serif';
  ctx.textAlign = 'center';
  ctx.fillText('PAINTING CONVEYOR LINE - SAFETY FIRST', 256, 36);

  // 5 red prohibition circles
  for (let i = 0; i < 5; i++) {
    const cx = 86 + i * 85;
    const cy = 96;
    ctx.strokeStyle = '#c82828';
    ctx.lineWidth = 7;
    ctx.beginPath();
    ctx.arc(cx, cy, 28, 0, Math.PI * 2);
    ctx.stroke();
    ctx.beginPath();
    ctx.moveTo(cx - 19, cy - 19);
    ctx.lineTo(cx + 19, cy + 19);
    ctx.stroke();
  }

  const tex = new THREE.CanvasTexture(c);
  tex.colorSpace = THREE.SRGBColorSpace;
  return tex;
}

function createWindowGlassTexture() {
  const c = document.createElement('canvas');
  c.width = 256;
  c.height = 128;
  const ctx = c.getContext('2d');
  const g = ctx.createLinearGradient(0, 0, 0, 128);
  g.addColorStop(0, '#e8f6fa');
  g.addColorStop(0.45, '#b9d9e0');
  g.addColorStop(1, '#6f9aa4');
  ctx.fillStyle = g;
  ctx.fillRect(0, 0, 256, 128);
  // Soft diagonal daylight reflection streaks
  const streak = ctx.createLinearGradient(0, 0, 256, 128);
  streak.addColorStop(0.0, 'rgba(255,255,255,0)');
  streak.addColorStop(0.32, 'rgba(255,255,255,0.28)');
  streak.addColorStop(0.40, 'rgba(255,255,255,0.05)');
  streak.addColorStop(0.70, 'rgba(255,255,255,0.20)');
  streak.addColorStop(0.78, 'rgba(255,255,255,0)');
  ctx.fillStyle = streak;
  ctx.fillRect(0, 0, 256, 128);
  // Distant treeline / factory silhouette at bottom edge
  ctx.fillStyle = 'rgba(38, 66, 68, 0.55)';
  ctx.beginPath();
  ctx.moveTo(0, 128);
  for (let x = 0; x <= 256; x += 8) {
    const h = 106 + Math.sin(x * 0.09) * 6 + Math.sin(x * 0.31) * 3;
    ctx.lineTo(x, h);
  }
  ctx.lineTo(256, 128);
  ctx.closePath();
  ctx.fill();
  const tex = new THREE.CanvasTexture(c);
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = 16;
  return tex;
}

function createConcreteTexture() {
  const size = 512;
  const c = document.createElement('canvas');
  c.width = size;
  c.height = size;
  const ctx = c.getContext('2d');
  const g = ctx.createLinearGradient(0, 0, size, size);
  g.addColorStop(0, '#8a9390');
  g.addColorStop(0.5, '#737d7a');
  g.addColorStop(1, '#5e6966');
  ctx.fillStyle = g;
  ctx.fillRect(0, 0, size, size);
  let seed = 2027;
  const rand = () => {
    seed = (seed * 1664525 + 1013904223) >>> 0;
    return seed / 4294967296;
  };
  // Aggregate speckle / pores
  for (let i = 0; i < 26000; i++) {
    const v = Math.round(70 + rand() * 110);
    ctx.fillStyle = `rgba(${v},${v + 2},${v},${(0.06 + rand() * 0.14).toFixed(3)})`;
    const sz = 0.6 + rand() * 1.8;
    ctx.fillRect(rand() * size, rand() * size, sz, sz);
  }
  // Formwork board seams
  ctx.strokeStyle = 'rgba(20, 28, 26, 0.45)';
  ctx.lineWidth = 2;
  for (let x = 0; x <= size; x += size / 4) {
    ctx.beginPath();
    ctx.moveTo(x, 0);
    ctx.lineTo(x, size);
    ctx.stroke();
  }
  ctx.strokeStyle = 'rgba(30, 38, 36, 0.35)';
  ctx.lineWidth = 1.5;
  for (let y = 0; y <= size; y += size / 2) {
    ctx.beginPath();
    ctx.moveTo(0, y);
    ctx.lineTo(size, y);
    ctx.stroke();
  }
  // Tie holes of concrete formwork
  for (let y = size / 4; y < size; y += size / 2) {
    for (let x = size / 8; x < size; x += size / 4) {
      ctx.fillStyle = 'rgba(14, 20, 18, 0.55)';
      ctx.beginPath();
      ctx.arc(x, y, 3.2, 0, Math.PI * 2);
      ctx.fill();
      ctx.fillStyle = 'rgba(190, 200, 195, 0.16)';
      ctx.beginPath();
      ctx.arc(x - 1, y - 1, 1.3, 0, Math.PI * 2);
      ctx.fill();
    }
  }
  // Rain / grime streaks
  for (let i = 0; i < 70; i++) {
    const x = rand() * size;
    const y = rand() * size * 0.4;
    const len = 40 + rand() * 180;
    ctx.strokeStyle = `rgba(18, 26, 24, ${(0.03 + rand() * 0.08).toFixed(3)})`;
    ctx.lineWidth = 1 + rand() * 3;
    ctx.beginPath();
    ctx.moveTo(x, y);
    ctx.lineTo(x + (rand() - 0.5) * 6, y + len);
    ctx.stroke();
  }
  // Hairline cracks
  for (let i = 0; i < 5; i++) {
    let x = rand() * size;
    let y = rand() * size;
    ctx.strokeStyle = 'rgba(16, 22, 20, 0.4)';
    ctx.lineWidth = 1;
    ctx.beginPath();
    ctx.moveTo(x, y);
    for (let k = 0; k < 14; k++) {
      x += (rand() - 0.5) * 22;
      y += 8 + rand() * 16;
      ctx.lineTo(x, y);
    }
    ctx.stroke();
  }
  const tex = new THREE.CanvasTexture(c);
  tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = 16;
  return tex;
}

function createTileWainscotTexture() {
  const c = document.createElement('canvas');
  c.width = 512;
  c.height = 256;
  const ctx = c.getContext('2d');
  ctx.fillStyle = '#1b2624';
  ctx.fillRect(0, 0, 512, 256); // grout
  let seed = 909;
  const rand = () => {
    seed = (seed * 1664525 + 1013904223) >>> 0;
    return seed / 4294967296;
  };
  const cols = 8, rows = 4, tw = 512 / cols, th = 256 / rows;
  for (let r = 0; r < rows; r++) {
    for (let col = 0; col < cols; col++) {
      const shade = 90 + rand() * 34;
      const gr = Math.round(shade + 14), bl = Math.round(shade + 8), rd = Math.round(shade - 12);
      ctx.fillStyle = `rgb(${rd},${gr},${bl})`;
      ctx.fillRect(col * tw + 2, r * th + 2, tw - 4, th - 4);
      const hl = ctx.createLinearGradient(col * tw, r * th, col * tw + tw, r * th + th);
      hl.addColorStop(0, 'rgba(255,255,255,0.16)');
      hl.addColorStop(0.5, 'rgba(255,255,255,0.02)');
      hl.addColorStop(1, 'rgba(0,0,0,0.12)');
      ctx.fillStyle = hl;
      ctx.fillRect(col * tw + 2, r * th + 2, tw - 4, th - 4);
      // Chipped / stained tiles
      if (rand() < 0.16) {
        ctx.fillStyle = `rgba(20, 28, 26, ${(0.15 + rand() * 0.25).toFixed(3)})`;
        ctx.fillRect(
          col * tw + 4 + rand() * (tw - 18),
          r * th + 4 + rand() * (th - 18),
          8 + rand() * 14,
          4 + rand() * 10
        );
      }
    }
  }
  // Grime along the bottom & drip streaks
  const grime = ctx.createLinearGradient(0, 160, 0, 256);
  grime.addColorStop(0, 'rgba(12, 20, 18, 0)');
  grime.addColorStop(1, 'rgba(12, 20, 18, 0.5)');
  ctx.fillStyle = grime;
  ctx.fillRect(0, 0, 512, 256);
  for (let i = 0; i < 28; i++) {
    const x = rand() * 512, y = rand() * 120;
    ctx.strokeStyle = `rgba(15, 24, 22, ${(0.05 + rand() * 0.12).toFixed(3)})`;
    ctx.lineWidth = 2 + rand() * 5;
    ctx.beginPath();
    ctx.moveTo(x, y);
    ctx.lineTo(x + (rand() - 0.5) * 5, y + 60 + rand() * 90);
    ctx.stroke();
  }
  const tex = new THREE.CanvasTexture(c);
  tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = 16;
  return tex;
}

function createWallBumpTexture() {
  const c = document.createElement('canvas');
  c.width = 512;
  c.height = 256;
  const ctx = c.getContext('2d');
  ctx.fillStyle = '#808080';
  ctx.fillRect(0, 0, 512, 256);
  let seed = 551;
  const rand = () => {
    seed = (seed * 1103515245 + 12345) >>> 0;
    return seed / 4294967296;
  };
  for (let i = 0; i < 9000; i++) {
    const v = Math.round(100 + rand() * 60);
    ctx.fillStyle = `rgba(${v},${v},${v},0.5)`;
    ctx.fillRect(rand() * 512, rand() * 256, 2, 2);
  }
  // Panel seams (recessed) + rivets (raised)
  ctx.strokeStyle = '#3c3c3c';
  ctx.lineWidth = 4;
  for (let x = 0; x <= 512; x += 64) {
    ctx.beginPath();
    ctx.moveTo(x, 0);
    ctx.lineTo(x, 256);
    ctx.stroke();
  }
  ctx.beginPath();
  ctx.moveTo(0, 128);
  ctx.lineTo(512, 128);
  ctx.stroke();
  for (let x = 16; x < 512; x += 64) {
    for (const y of [14, 114, 142, 242]) {
      ctx.fillStyle = '#c8c8c8';
      ctx.beginPath();
      ctx.arc(x, y, 2.2, 0, Math.PI * 2);
      ctx.fill();
      ctx.fillStyle = '#4a4a4a';
      ctx.beginPath();
      ctx.arc(x + 0.8, y + 0.8, 1.2, 0, Math.PI * 2);
      ctx.fill();
    }
  }
  const tex = new THREE.CanvasTexture(c);
  tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
  tex.anisotropy = 16;
  return tex;
}

// Thick, slightly dirty / frosted window glass overlay (milky alpha streaks).
function createGlassFrostTexture() {
  const c = document.createElement('canvas');
  c.width = 512;
  c.height = 512;
  const ctx = c.getContext('2d');
  const g = ctx.createLinearGradient(0, 0, 512, 512);
  g.addColorStop(0, 'rgba(214, 236, 240, 0.34)');
  g.addColorStop(0.35, 'rgba(232, 246, 248, 0.62)');
  g.addColorStop(0.5, 'rgba(210, 232, 236, 0.30)');
  g.addColorStop(0.72, 'rgba(236, 248, 250, 0.58)');
  g.addColorStop(1, 'rgba(196, 220, 224, 0.40)');
  ctx.fillStyle = g;
  ctx.fillRect(0, 0, 512, 512);
  let seed = 4411;
  const rand = () => {
    seed = (seed * 1664525 + 1013904223) >>> 0;
    return seed / 4294967296;
  };
  // Water / cleaning streaks
  for (let i = 0; i < 80; i++) {
    const x = rand() * 512, y = rand() * 512, len = 30 + rand() * 180;
    ctx.strokeStyle = `rgba(240, 250, 252, ${(0.05 + rand() * 0.22).toFixed(3)})`;
    ctx.lineWidth = 1 + rand() * 5;
    ctx.beginPath();
    ctx.moveTo(x, y);
    ctx.lineTo(x + (rand() - 0.5) * 20, y + len);
    ctx.stroke();
  }
  // Dust specks
  for (let i = 0; i < 140; i++) {
    ctx.fillStyle = `rgba(235, 246, 248, ${(0.04 + rand() * 0.18).toFixed(3)})`;
    ctx.beginPath();
    ctx.arc(rand() * 512, rand() * 512, 0.7 + rand() * 2.4, 0, Math.PI * 2);
    ctx.fill();
  }
  // Faint dirt band near the bottom
  const band = ctx.createLinearGradient(0, 360, 0, 512);
  band.addColorStop(0, 'rgba(120, 145, 145, 0)');
  band.addColorStop(1, 'rgba(120, 145, 145, 0.34)');
  ctx.fillStyle = band;
  ctx.fillRect(0, 0, 512, 512);
  const tex = new THREE.CanvasTexture(c);
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
  tex.anisotropy = 8;
  return tex;
}

// God-ray / sun shaft gradient (alpha bright at the window, fading along the beam).
function createShaftTexture() {
  const w = 64, h = 256;
  const c = document.createElement('canvas');
  c.width = w;
  c.height = h;
  const ctx = c.getContext('2d');
  const img = ctx.createImageData(w, h);
  for (let y = 0; y < h; y++) {
    const v = y / (h - 1); // 0 at window
    const along = Math.pow(1 - v, 1.7);
    for (let x = 0; x < w; x++) {
      const u = x / (w - 1);
      const edge = Math.min(1, u / 0.24) * Math.min(1, (1 - u) / 0.24);
      const a = Math.max(0, Math.min(1, along * edge));
      const idx = (y * w + x) * 4;
      img.data[idx] = 255;
      img.data[idx + 1] = 238;
      img.data[idx + 2] = 208;
      img.data[idx + 3] = Math.round(a * 255);
    }
  }
  ctx.putImageData(img, 0, 0);
  const tex = new THREE.CanvasTexture(c);
  tex.flipY = false;
  tex.needsUpdate = true;
  return tex;
}

// Load the street photo outside the windows. A small canvas blur + saturation
// reduction simulates looking through a thick, not-quite-clear glass pane.
async function loadExteriorViews(maxAniso = 8) {
  // Two street photos (Áo dài shopfronts + coffee shops) alternate bay by bay.
  const files = ['/assets/exterior_street.jpg', '/assets/exterior_street_alt.jpg'];
  const loader = new THREE.TextureLoader();
  // Aspect of the window panes is 2.0 / 1.36 ~= 1.47
  const crops = [
    { rx: 0.94, ry: 1.0,  ox: 0.03, oy: 0.0 },   // whole street
    { rx: 0.62, ry: 0.66, ox: 0.0,  oy: 0.10 },  // left shopfronts
    { rx: 0.62, ry: 0.66, ox: 0.19, oy: 0.26 },  // center tree + signs
    { rx: 0.62, ry: 0.66, ox: 0.36, oy: 0.04 },  // right shopfronts
  ];
  const out = [];
  for (const file of files) {
    let base = null;
    try {
      const src = await loader.loadAsync(file);
      const img = src.image;
      const c = document.createElement('canvas');
      c.width = 1600;
      c.height = 1024;
      const ctx = c.getContext('2d');
      ctx.filter = 'blur(1.5px) saturate(1.02) brightness(1.0)';
      // overscan so the blur never reveals dark/transparent borders
      ctx.drawImage(img, -12, -12, c.width + 24, c.height + 24);
      base = new THREE.CanvasTexture(c);
      base.colorSpace = THREE.SRGBColorSpace;
      base.anisotropy = Math.min(16, maxAniso);
      base.wrapS = base.wrapT = THREE.ClampToEdgeWrapping;
      src.dispose?.();
    } catch (e) {
      console.warn(`[paintline3d] exterior photo ${file} unavailable`);
    }
    if (!base) continue;
    for (const cr of crops) {
      if (cr.rx >= 1 && cr.ry >= 1) {
        out.push(base);
        continue;
      }
      const t = base.clone();
      t.needsUpdate = true;
      t.repeat.set(cr.rx, cr.ry);
      t.offset.set(cr.ox, cr.oy);
      out.push(t);
    }
  }
  return out.length ? out : [createWindowGlassTexture()];
}

function buildFactoryEnvironment(scene, enableReflector = true, exteriorViews = null) {
  const env = new THREE.Group();
  const envHalf = Math.floor((LINE_LEN / 2 - 1.5) / 3) * 3; // 18 m => 12 full 3 m bays
  const bayW = 3.0;
  const winW = 2.0, winH = 1.36, winBottom = 1.10, winTop = winBottom + winH;
  const nCols = Math.round((envHalf * 2) / bayW); // 12 columns; 11 window bays + 2 end panels
  const nBays = nCols - 1;
  const gridShift = 1.5; // offset grid by 1.5 m so a window is centred behind the conveyor (x=0)
  const floorTex = createFloorTexture();
  const floorBump = createFloorBumpTexture();

  // --- Epoxy floor: reflective clearcoat + planar ray-traced-like reflection ---
  if (enableReflector) {
    const reflector = new Reflector(new THREE.PlaneGeometry(LINE_LEN, 12), {
      clipBias: 0.003,
      textureWidth: 2048,
      textureHeight: 2048,
      color: 0x707a78,
    });
    reflector.rotation.x = -Math.PI / 2;
    reflector.position.y = 0.002;
    env.add(reflector);
  }

  const floorMat = new THREE.MeshPhysicalMaterial({
    map: floorTex,
    bumpMap: floorBump,
    bumpScale: 0.03,
    roughness: 0.34,
    metalness: 0.05,
    clearcoat: 0.22,
    clearcoatRoughness: 0.2,
    envMapIntensity: 0.45,
    transparent: enableReflector,
    opacity: enableReflector ? 0.74 : 1.0,
  });
  const floor = new THREE.Mesh(new THREE.PlaneGeometry(LINE_LEN, 12, 64, 8), floorMat);
  floor.rotation.x = -Math.PI / 2;
  floor.position.y = 0.006;
  floor.receiveShadow = true;
  floor.renderOrder = 1;
  env.add(floor);

  // Yellow safety walkway stripe + black/yellow hazard borders on floor
  const stripeMat = new THREE.MeshStandardMaterial({ color: 0xd9a81a, roughness: 0.5, metalness: 0.15 });
  const stripe = new THREE.Mesh(new THREE.PlaneGeometry(LINE_LEN - 4, 0.055), stripeMat);
  stripe.rotation.x = -Math.PI / 2;
  stripe.position.set(0, 0.012, 1.15);
  env.add(stripe);

  const hazardMat = new THREE.MeshStandardMaterial({
    map: createHazardStripeTexture(),
    roughness: 0.55,
    metalness: 0.1,
  });
  for (const hz of [-1.55, 1.62]) {
    const hazard = new THREE.Mesh(new THREE.PlaneGeometry(LINE_LEN - 2, 0.11), hazardMat);
    hazard.rotation.x = -Math.PI / 2;
    hazard.position.set(0, 0.013, hz);
    env.add(hazard);
  }

  // --- Wall-surface assets: concrete columns, tiled wainscot, panelled walls ---
  const wallBase = createWallTexture();
  const wallBumpBase = createWallBumpTexture();
  const makeWallMat = (w, h, tint = 0xb4c4c1, roughness = 0.74) => {
    const map = wallBase.clone();
    map.needsUpdate = true;
    map.repeat.set(w / 2.4, h / 2.1);
    const bump = wallBumpBase.clone();
    bump.needsUpdate = true;
    bump.repeat.set(w / 2.4, h / 2.1);
    return new THREE.MeshStandardMaterial({
      map, bumpMap: bump, bumpScale: 0.04, color: tint, roughness, metalness: 0.06,
    });
  };
  const wallBottomMat = makeWallMat(bayW, winBottom);
  const wallTopMat = makeWallMat(bayW, 4.2 - winTop);
  const pierW = (bayW - winW) / 2;
  const wallPierMat = makeWallMat(pierW, winH);
  const wallEndMat = makeWallMat(gridShift, 4.2);

  const concreteBase = createConcreteTexture();
  const makeConcreteMat = (rx, ry, tint, roughness) => {
    const map = concreteBase.clone();
    map.needsUpdate = true;
    map.repeat.set(rx, ry);
    return new THREE.MeshStandardMaterial({
      map, bumpMap: map, bumpScale: 0.035, color: tint, roughness, metalness: 0.05,
    });
  };
  const colMat = makeConcreteMat(1, 1.75, 0xcfd5d2, 0.82);
  const plinthMat = makeConcreteMat(1, 1, 0x9aa5a1, 0.9);

  const tileTex = createTileWainscotTexture();
  tileTex.repeat.set(LINE_LEN / 1.8, 1);
  const dadoMat = new THREE.MeshPhysicalMaterial({
    map: tileTex,
    bumpMap: tileTex,
    bumpScale: 0.025,
    color: 0xd6e0dc,
    roughness: 0.42,
    metalness: 0.04,
    clearcoat: 0.35,
    clearcoatRoughness: 0.28,
    envMapIntensity: 0.7,
  });
  const steelMat = new THREE.MeshStandardMaterial({ color: 0x3d464c, roughness: 0.42, metalness: 0.68 });
  const frameMat = new THREE.MeshStandardMaterial({ color: 0x8e9a9e, roughness: 0.34, metalness: 0.55 });
  const darkIronMat = new THREE.MeshStandardMaterial({ color: 0x14191c, roughness: 0.55, metalness: 0.6 });
  const pipeMat = new THREE.MeshStandardMaterial({ color: 0x8b969b, roughness: 0.32, metalness: 0.8 });
  const pipeGreenMat = new THREE.MeshStandardMaterial({ color: 0x3b6b58, roughness: 0.4, metalness: 0.55 });
  const trayMat = new THREE.MeshStandardMaterial({ color: 0x2e363b, roughness: 0.5, metalness: 0.6 });
  const cableMat = new THREE.MeshStandardMaterial({ color: 0x14181b, roughness: 0.85 });
  const rodMat = new THREE.MeshStandardMaterial({ color: 0x333b40, roughness: 0.45, metalness: 0.7 });

  // Exterior street views seen through the windows + thick frosted glass overlay
  const fallbackTex = createWindowGlassTexture();
  const views = (exteriorViews && exteriorViews.length) ? exteriorViews : [fallbackTex];
  const viewMats = views.map((tex) => new THREE.MeshStandardMaterial({
    map: tex,
    emissiveMap: tex,
    emissive: 0xffffff,
    emissiveIntensity: 1.0,
    color: 0x1e1e1e,
    roughness: 1.0,
    metalness: 0.0,
    side: THREE.DoubleSide,
    fog: false,
  }));
  const glassMat = new THREE.MeshPhysicalMaterial({
    map: createGlassFrostTexture(),
    color: 0xdcecf0,
    roughness: 0.3,
    metalness: 0.0,
    clearcoat: 0.9,
    clearcoatRoughness: 0.18,
    transparent: true,
    opacity: 0.66,
    envMapIntensity: 1.5,
    depthWrite: false,
    side: THREE.DoubleSide,
  });

  const signMat = new THREE.MeshStandardMaterial({
    map: createWarningSignTexture(),
    roughness: 0.45,
    metalness: 0.05,
    side: THREE.DoubleSide,
  });

  // Invisible (to the camera) shadow proxies on layer 1 block sunlight from the
  // roof and wall panels, so the sun only enters through the window openings.
  // The proxy layer is enabled only on the sun's shadow camera, keyLight untouched.
  const shadowProxyMat = new THREE.MeshBasicMaterial({ color: 0x000000 });
  const addWallPiece = (mat, w, h, x, y, side) => {
    const geo = new THREE.BoxGeometry(w, h, 0.12);
    const mesh = new THREE.Mesh(geo, mat);
    mesh.position.set(x, y, side * 2.1);
    mesh.receiveShadow = true;
    mesh.castShadow = false;
    env.add(mesh);

    const proxy = new THREE.Mesh(geo, shadowProxyMat);
    proxy.position.copy(mesh.position);
    proxy.layers.set(1);
    proxy.castShadow = true;
    env.add(proxy);
  };

  const sunDir = new THREE.Vector3(...SUN_LIGHT_TARGET)
    .sub(new THREE.Vector3(...SUN_LIGHT_POS))
    .normalize();
  const shaftMat = new THREE.MeshBasicMaterial({
    map: createShaftTexture(),
    color: 0xffe3b5,
    transparent: true,
    opacity: 0.07,
    blending: THREE.AdditiveBlending,
    depthWrite: false,
    side: THREE.DoubleSide,
    fog: false,
  });

  for (const side of [-1, 1]) {
    // Tiled wainscoting along the whole wall
    const dado = new THREE.Mesh(new THREE.BoxGeometry(LINE_LEN, 0.95, 0.06), dadoMat);
    dado.position.set(0, 0.475, side * 2.015);
    dado.receiveShadow = true;
    env.add(dado);

    // Horizontal steel girts (just above the wainscot and above the windows)
    for (const gy of [1.0, 2.62]) {
      const girt = new THREE.Mesh(new THREE.BoxGeometry(LINE_LEN, 0.07, 0.08), steelMat);
      girt.position.set(0, gy, side * 1.955);
      env.add(girt);
    }

    // Bays: wall panels with real window openings
    for (let b = 0; b < nBays; b++) {
      const bx = -envHalf + gridShift + (b + 0.5) * bayW;

      addWallPiece(wallBottomMat, bayW, winBottom, bx, winBottom / 2, side);
      addWallPiece(wallTopMat, bayW, 4.2 - winTop, bx, (4.2 + winTop) / 2, side);
      addWallPiece(wallPierMat, pierW, winH, bx - (winW + pierW) / 2, winBottom + winH / 2, side);
      addWallPiece(wallPierMat, pierW, winH, bx + (winW + pierW) / 2, winBottom + winH / 2, side);

      // Exterior street photo (different crop per bay) placed outside the thick wall
      const viewMat = viewMats[(b + (side === 1 ? 0 : 1)) % viewMats.length];
      const view = new THREE.Mesh(new THREE.PlaneGeometry(winW + 0.04, winH + 0.04), viewMat);
      view.position.set(bx, winBottom + winH / 2, side * 2.16);
      view.rotation.y = side === 1 ? Math.PI : 0;
      env.add(view);

      // Thick frosted glass pane on the inner face
      const glass = new THREE.Mesh(new THREE.PlaneGeometry(winW, winH), glassMat);
      glass.position.set(bx, winBottom + winH / 2, side * 2.05);
      glass.rotation.y = side === 1 ? Math.PI : 0;
      glass.renderOrder = 3;
      env.add(glass);

      // Deep metal window frame + mullions (thick, industrial, casts shadows)
      const fz = side * 2.0;
      const frameT = 0.10, frameD = 0.22;
      const addBar = (w, h, d, x, y) => {
        const bar = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), frameMat);
        bar.position.set(x, y, fz);
        bar.castShadow = true;
        bar.receiveShadow = true;
        env.add(bar);
      };
      addBar(winW + 0.2, frameT, frameD, bx, winTop + frameT / 2 - 0.02);
      addBar(winW + 0.2, frameT, frameD, bx, winBottom - frameT / 2 + 0.02);
      addBar(frameT, winH, frameD, bx - winW / 2 - frameT / 2 + 0.02, winBottom + winH / 2);
      addBar(frameT, winH, frameD, bx + winW / 2 + frameT / 2 - 0.02, winBottom + winH / 2);
      // Vertical mullions
      for (const mx of [-0.5, 0, 0.5]) {
        addBar(0.05, winH, frameD * 0.75, bx + mx, winBottom + winH / 2);
      }
      // Upper transom
      addBar(winW, 0.055, frameD * 0.72, bx, winTop - 0.34);
      // Deep projecting sill
      const sill = new THREE.Mesh(new THREE.BoxGeometry(winW + 0.34, 0.065, 0.32), frameMat);
      sill.position.set(bx, winBottom - 0.035, side * 1.98);
      sill.castShadow = true;
      sill.receiveShadow = true;
      env.add(sill);

      // Wrought-iron balcony railing just outside the glass (in front of the photo)
      const railZ = side * 2.085;
      const railTop = new THREE.Mesh(new THREE.BoxGeometry(winW * 0.96, 0.035, 0.035), darkIronMat);
      railTop.position.set(bx, winBottom + 0.36, railZ);
      env.add(railTop);
      const railMid = new THREE.Mesh(new THREE.BoxGeometry(winW * 0.96, 0.02, 0.02), darkIronMat);
      railMid.position.set(bx, winBottom + 0.16, railZ);
      env.add(railMid);
      for (let rb = 0; rb < 11; rb++) {
        const rx = bx - winW * 0.45 + rb * (winW * 0.9 / 10);
        const baluster = new THREE.Mesh(new THREE.BoxGeometry(0.022, 0.36, 0.022), darkIronMat);
        baluster.position.set(rx, winBottom + 0.18, railZ);
        env.add(baluster);
      }

      // God-ray shafts pouring in only through the sunlit (+Z) windows
      if (side === 1) {
        const L = 5.4;
        const dx = sunDir.x * L, dy = sunDir.y * L, dz = sunDir.z * L;
        const y0 = winTop + 0.02, z0 = 2.2;
        const xl0 = bx - winW / 2 + 0.04, xr0 = bx + winW / 2 - 0.04;
        const y1 = winBottom + dy, z1 = z0 + dz;
        const geo = new THREE.BufferGeometry();
        geo.setAttribute('position', new THREE.BufferAttribute(new Float32Array([
          xl0, y0, z0,
          xr0, y0, z0,
          xr0 + dx, y1, z1,
          xl0 + dx, y1, z1,
        ]), 3));
        geo.setAttribute('uv', new THREE.BufferAttribute(new Float32Array([
          0, 0, 1, 0, 1, 1, 0, 1,
        ]), 2));
        geo.setIndex([0, 1, 2, 0, 2, 3]);
        geo.computeVertexNormals();
        const shaft = new THREE.Mesh(geo, shaftMat);
        shaft.renderOrder = 4;
        shaft.frustumCulled = false;
        env.add(shaft);
      }
    }

    // Solid wall end panels closing the wall at both ends of the bay row
    addWallPiece(wallEndMat, gridShift, 4.2, -envHalf + gridShift / 2, 2.1, side);
    addWallPiece(wallEndMat, gridShift, 4.2, envHalf - gridShift / 2, 2.1, side);

    // Structural concrete columns on wall seams, with plinths, straps & conduit
    for (let c = 0; c < nCols; c++) {
      const x = -envHalf + gridShift + c * bayW;
      const col = new THREE.Mesh(new THREE.BoxGeometry(0.26, 4.2, 0.26), colMat);
      col.position.set(x, 2.1, side * 2.0);
      col.castShadow = true;
      col.receiveShadow = true;
      env.add(col);

      const plinth = new THREE.Mesh(new THREE.BoxGeometry(0.42, 0.95, 0.42), plinthMat);
      plinth.position.set(x, 0.475, side * 2.0);
      plinth.castShadow = true;
      plinth.receiveShadow = true;
      env.add(plinth);

      for (const [sy, sx] of [[0.975, 0.34], [2.66, 0.31], [3.44, 0.31]]) {
        const strap = new THREE.Mesh(new THREE.BoxGeometry(sx, 0.05, sx), steelMat);
        strap.position.set(x, sy, side * 2.0);
        env.add(strap);
      }
      const basePlate = new THREE.Mesh(new THREE.BoxGeometry(0.52, 0.04, 0.52), steelMat);
      basePlate.position.set(x, 0.02, side * 2.0);
      env.add(basePlate);

      // Conduit + junction box running down the room-facing side of the column
      const conduit = new THREE.Mesh(new THREE.CylinderGeometry(0.021, 0.021, 3.9, 8), pipeMat);
      conduit.position.set(x, 2.08, side * 1.845);
      env.add(conduit);
      const jbox = new THREE.Mesh(new THREE.BoxGeometry(0.12, 0.17, 0.055), steelMat);
      jbox.position.set(x, 1.42, side * 1.85);
      env.add(jbox);
    }

    // Safety sign board above the windows
    const sign = new THREE.Mesh(new THREE.PlaneGeometry(1.75, 0.55), signMat);
    sign.position.set(side === 1 ? 3.0 : -3.0, 2.84, side * 1.94);
    if (side === 1) sign.rotation.y = Math.PI;
    env.add(sign);

    // Wall-mounted pipes along each wall (above windows / signs) + clamps
    for (const ps of [
      { r: 0.06, y: 3.20, z: 1.87, mat: pipeMat },
      { r: 0.04, y: 3.32, z: 1.885, mat: pipeGreenMat },
      { r: 0.028, y: 3.42, z: 1.90, mat: pipeMat },
    ]) {
      const pipe = new THREE.Mesh(new THREE.CylinderGeometry(ps.r, ps.r, LINE_LEN - 2, 14), ps.mat);
      pipe.rotation.z = Math.PI / 2;
      pipe.position.set(0, ps.y, side * ps.z);
      pipe.castShadow = true;
      env.add(pipe);
      for (let x = -envHalf + gridShift; x <= envHalf - gridShift; x += 3.0) {
        const clamp = new THREE.Mesh(new THREE.BoxGeometry(0.05, ps.r * 2.6, 0.06), steelMat);
        clamp.position.set(x, ps.y, side * ps.z);
        env.add(clamp);
      }
    }

    // Ceiling cable tray + bundled cables on each side
    const tray = new THREE.Mesh(new THREE.BoxGeometry(LINE_LEN - 1, 0.06, 0.24), trayMat);
    tray.position.set(0, 3.46, side * 1.55);
    env.add(tray);
    for (const cz of [1.62, 1.56, 1.5]) {
      const cable = new THREE.Mesh(new THREE.CylinderGeometry(0.017, 0.017, LINE_LEN - 1, 8), cableMat);
      cable.rotation.z = Math.PI / 2;
      cable.position.set(0, 3.51, side * cz);
      env.add(cable);
    }
  }

  // --- Floor props: blue plastic crates, pallets, stacked parts ---
  const crateMat = new THREE.MeshPhysicalMaterial({
    color: 0x17407f,
    roughness: 0.42,
    metalness: 0.05,
    clearcoat: 0.35,
    clearcoatRoughness: 0.3,
  });
  const cratePositions = [
    [-3.1, -1.25, 0.12], [2.4, -1.35, -0.18], [-0.4, -1.45, 0.05],
    [4.3, -1.3, 0.1], [-5.2, -1.38, -0.12], [1.0, -1.5, 0.2],
  ];
  for (const [cx, cz, ry] of cratePositions) {
    const crate = new THREE.Mesh(new THREE.BoxGeometry(0.62, 0.34, 0.42), crateMat);
    crate.position.set(cx, 0.17, cz);
    crate.rotation.y = ry;
    crate.castShadow = true;
    crate.receiveShadow = true;
    env.add(crate);

    if ((Math.round(cx * 10) & 1) === 0) {
      const crate2 = new THREE.Mesh(new THREE.BoxGeometry(0.56, 0.30, 0.38), crateMat);
      crate2.position.set(cx + 0.03, 0.49, cz);
      crate2.rotation.y = ry - 0.08;
      crate2.castShadow = true;
      crate2.receiveShadow = true;
      env.add(crate2);
    }
  }

  // Wooden pallets under a couple of crate stacks
  const woodMat = new THREE.MeshStandardMaterial({ color: 0x8a6a42, roughness: 0.85, metalness: 0.0 });
  for (const [px, pz] of [[-3.1, -1.25], [2.4, -1.35], [4.3, -1.3]]) {
    const pallet = new THREE.Mesh(new THREE.BoxGeometry(0.95, 0.07, 0.62), woodMat);
    pallet.position.set(px, 0.035, pz);
    pallet.castShadow = true;
    pallet.receiveShadow = true;
    env.add(pallet);
  }

  // --- Overhead pipes, cable tray & ceiling structure (adds 3D depth grid) ---
  const ceilingMat = new THREE.MeshStandardMaterial({ color: 0x222b2f, roughness: 0.88, metalness: 0.05 });
  const ceiling = new THREE.Mesh(new THREE.PlaneGeometry(LINE_LEN, 12, 64, 8), ceilingMat);
  ceiling.rotation.x = Math.PI / 2;
  ceiling.position.y = 3.6;
  env.add(ceiling);

  // Invisible roof shadow proxy (layer 1) so the sun does not leak through the ceiling
  const roofProxy = new THREE.Mesh(new THREE.BoxGeometry(LINE_LEN, 0.08, 12), shadowProxyMat);
  roofProxy.position.set(0, 3.65, 0);
  roofProxy.layers.set(1);
  roofProxy.castShadow = true;
  env.add(roofProxy);

  for (let x = -envHalf; x <= envHalf; x += 3.0) {
    const truss = new THREE.Mesh(new THREE.BoxGeometry(0.1, 0.16, 10.5), steelMat);
    truss.position.set(x, 3.5, 0.25);
    truss.castShadow = false;
    env.add(truss);
  }
  for (const pz of [-1.4, -0.5, 0.4, 1.3, 2.2]) {
    const purlin = new THREE.Mesh(new THREE.BoxGeometry(LINE_LEN, 0.07, 0.07), steelMat);
    purlin.position.set(0, 3.54, pz);
    env.add(purlin);
  }
  // Diagonal roof bracing rods
  for (let x = -envHalf + 1.5; x <= envHalf - 1.5; x += 6.0) {
    const rod = new THREE.Mesh(new THREE.CylinderGeometry(0.022, 0.022, 4.4, 8), rodMat);
    rod.rotation.z = Math.PI / 2;
    rod.rotation.y = 0.55;
    rod.position.set(x, 3.47, 0.3);
    env.add(rod);
  }

  // --- Ceiling LED high-bay fixtures ---
  const ledBodyMat = new THREE.MeshStandardMaterial({ color: 0x9aa4a9, roughness: 0.35, metalness: 0.55 });
  const ledGlowMat = new THREE.MeshStandardMaterial({
    color: 0xffffff,
    emissive: 0xf2f9ff,
    emissiveIntensity: 2.4,
    roughness: 0.15,
  });
  for (let x = -envHalf; x <= envHalf; x += 2.5) {
    for (const lz of [-1.0, 1.0]) {
      const fixture = new THREE.Mesh(new THREE.BoxGeometry(1.4, 0.05, 0.16), ledBodyMat);
      fixture.position.set(x, 3.35, lz);
      env.add(fixture);

      const tube = new THREE.Mesh(new THREE.BoxGeometry(1.32, 0.025, 0.11), ledGlowMat);
      tube.position.set(x, 3.315, lz);
      env.add(tube);

      for (const hx of [-0.55, 0.55]) {
        const hanger = new THREE.Mesh(new THREE.CylinderGeometry(0.008, 0.008, 0.22, 6), steelMat);
        hanger.position.set(x + hx, 3.46, lz);
        env.add(hanger);
      }
    }
  }

  scene.add(env);
}

function buildOverheadTrack(scene) {
  const track = new THREE.Group();

  // Main yellow conveyor C-rail / I-beam
  const yellowMat = new THREE.MeshStandardMaterial({
    color: 0xe2b318,
    roughness: 0.28,
    metalness: 0.42,
  });
  const railMain = new THREE.Mesh(new THREE.BoxGeometry(LINE_LEN, 0.13, 0.09), yellowMat);
  railMain.position.set(0, 2.66, 0);
  railMain.castShadow = true;
  track.add(railMain);

  // Dark inner chain slot
  const slotMat = new THREE.MeshStandardMaterial({ color: 0x262a2e, roughness: 0.6, metalness: 0.6 });
  const railSlot = new THREE.Mesh(new THREE.BoxGeometry(LINE_LEN, 0.04, 0.10), slotMat);
  railSlot.position.set(0, 2.61, 0);
  track.add(railSlot);

  // Upper dark steel support beam & ceiling drop brackets
  const steelMat = new THREE.MeshStandardMaterial({ color: 0x4b5359, roughness: 0.45, metalness: 0.65 });
  const topBeam = new THREE.Mesh(new THREE.BoxGeometry(LINE_LEN, 0.08, 0.10), steelMat);
  topBeam.position.set(0, 2.82, 0);
  track.add(topBeam);

  const dropHalf = LINE_LEN / 2 - 2;
  for (let x = -dropHalf; x <= dropHalf; x += 2.0) {
    const drop = new THREE.Mesh(new THREE.BoxGeometry(0.05, 0.80, 0.05), steelMat);
    drop.position.set(x, 3.22, 0);
    track.add(drop);

    const clamp = new THREE.Mesh(new THREE.BoxGeometry(0.09, 0.24, 0.13), steelMat);
    clamp.position.set(x, 2.74, 0);
    track.add(clamp);
  }

  scene.add(track);
}

function applyPaintToPart(root, paintHex, finishName = 'gloss') {
  const finish = PAINT_FINISH[finishName] || PAINT_FINISH.gloss;
  root.traverse((obj) => {
    if (!obj.isMesh || !obj.material) return;
    const mats = Array.isArray(obj.material) ? obj.material : [obj.material];
    const upgraded = mats.map((m) => {
      // Upgrade to MeshPhysicalMaterial for clearcoat (car-paint look)
      let mat = m;
      if (!mat.isMeshPhysicalMaterial) {
        const prev = mat;
        mat = new THREE.MeshPhysicalMaterial();
        THREE.MeshStandardMaterial.prototype.copy.call(mat, prev);
        ['map','normalMap','roughnessMap','metalnessMap','aoMap','emissiveMap'].forEach(k => { if (prev[k]) mat[k] = prev[k]; });
        mat.color.copy(prev.color);
        if (prev.emissive) mat.emissive.copy(prev.emissive);
        mat.name = prev.name;
      }
      const lum = mat.color.r * 0.299 + mat.color.g * 0.587 + mat.color.b * 0.114;
      if (lum > 0.55) {
        mat.color.setHex(paintHex);
        mat.roughness = finish.roughness;
        mat.metalness = finish.metalness;
        mat.clearcoat = finish.clearcoat;
        mat.clearcoatRoughness = finish.clearcoatRoughness;
        mat.envMapIntensity = finish.envMapIntensity;
        mat.reflectivity = 0.85;
        mat.specularIntensity = 1.0;
        mat.ior = 1.5;
        if ('anisotropy' in mat) mat.anisotropy = finish.anisotropy || 0;
        if (finish.flake) {
          const flake = getPaintFlakeNormal();
          mat.normalMap = flake;
          mat.normalScale.set(0.18, 0.18);
          mat.clearcoatNormalMap = flake;
          mat.clearcoatNormalScale.set(0.12, 0.12);
        } else {
          mat.normalMap = null;
          mat.clearcoatNormalMap = null;
          mat.normalScale.set(1, 1);
          mat.clearcoatNormalScale.set(1, 1);
        }
        if ('sheen' in mat) mat.sheen = finish.sheen || 0;
      } else {
        // Dark trim/plastic: keep dark but give a subtle plastic response
        mat.roughness = Math.min(0.65, Math.max(0.25, (mat.roughness ?? 0.5)));
        mat.metalness = Math.min(0.15, (mat.metalness ?? 0.05));
        mat.clearcoat = 0.1;
        mat.clearcoatRoughness = 0.25;
        mat.envMapIntensity = 0.7;
        mat.normalMap = null;
        mat.clearcoatNormalMap = null;
      }
      mat.needsUpdate = true;
      return mat;
    });
    obj.material = Array.isArray(obj.material) ? upgraded : upgraded[0];
    obj.castShadow = true;
    obj.receiveShadow = true;
  });
}

function makeSeededRandom(seed = 20261230) {
  let s = (Number(seed) >>> 0) || 1;
  return () => {
    s = (s * 1664525 + 1013904223) >>> 0;
    return s / 4294967296;
  };
}

// Một chùm treo = 2 tầng (trên/dưới), mỗi tầng 4 móc cố định tỏa ra
// 4 hướng vuông góc quanh trục đứng (xoay lệch ~24° so với camera chính diện
// để cả 4 hướng không che khuất nhau hoàn toàn và nhìn tự nhiên như ảnh nhà máy).
// Khi layoutCfg.mode === 'irregular', khung móc GIỮ NGUYÊN 100% (chiều dài,
// bán kính, độ cao, góc tay đòn, góc treo) và chỉ đổi số lượng mảnh + vị trí
// ô móc được treo trên từng tầng (0..4 mảnh / tầng).
function createCluster(classId, partPrototypes, paintHex, finishName = 'gloss', layoutCfg = null) {
  const cluster = new THREE.Group();
  const parts = [];
  const isIrregular = layoutCfg && layoutCfg.mode === 'irregular';
  const rand = isIrregular ? layoutCfg.rand : null;
  const tierCounts = [];

  const trolleyMat = new THREE.MeshStandardMaterial({ color: 0x33383d, roughness: 0.4, metalness: 0.7 });
  const wrapMat = new THREE.MeshStandardMaterial({ color: 0xdce1e5, roughness: 0.65, metalness: 0.12 });
  const wireMat = new THREE.MeshStandardMaterial({ color: 0x7b848c, roughness: 0.35, metalness: 0.75 });

  // Trolley inside the yellow rail
  const trolley = new THREE.Mesh(new THREE.BoxGeometry(0.14, 0.09, 0.12), trolleyMat);
  trolley.position.set(0, 2.60, 0);
  cluster.add(trolley);

  // Pivot group for subtle pendulum sway
  const hanger = new THREE.Group();
  hanger.position.set(0, 2.55, 0);
  cluster.add(hanger);

  // Trục đứng chính từ ray xuống qua cả 2 tầng (2.55m -> 0.90m)
  const poleLen = 1.65;
  const pole = new THREE.Mesh(new THREE.CylinderGeometry(0.017, 0.017, poleLen, 12), wrapMat);
  pole.position.y = -poleLen / 2;
  pole.castShadow = true;
  hanger.add(pole);

  const upVec = new THREE.Vector3(0, 1, 0);
  const baseAngle = 0.42; // ~24° xoay để nhìn chính diện thấy rõ chùm 4 hướng
  const proto = partPrototypes[classId];

  const tiers = [
    { barY: CLUSTER_BAR_Y, partY: CLUSTER_PART_UP_Y, angleOffset: 0 },
    { barY: CLUSTER_LOWER_BAR_Y, partY: CLUSTER_PART_LO_Y, angleOffset: 0.12 },
  ];

  // Chỉ chọn số lượng mảnh (0..4) và các ô móc nào được treo trên khung 4 hướng cố định.
  const plannedCounts = isIrregular ? (() => {
    const pickCount = () => {
      const r = rand();
      if (r < 0.10) return 0; // tầng trống hoàn toàn
      if (r < 0.32) return 1;
      if (r < 0.58) return 2;
      if (r < 0.84) return 3;
      return 4;
    };
    let c0 = pickCount();
    let c1 = pickCount();
    if (c0 + c1 === 0) c0 = 1 + Math.floor(rand() * 3);
    if (c0 === PARTS_PER_TIER && c1 === PARTS_PER_TIER) {
      c1 = 1 + Math.floor(rand() * 3); // tránh trùng đúng 4+4 đồng nhất
    }
    return [c0, c1];
  })() : [PARTS_PER_TIER, PARTS_PER_TIER];

  for (let tIdx = 0; tIdx < tiers.length; tIdx++) {
    const tier = tiers[tIdx];
    const barYLocal = tier.barY - 2.55;
    const partYLocal = tier.partY - 2.55;
    const dropLen = Math.max(0.06, tier.barY - (tier.partY + 0.08));
    const count = plannedCounts[tIdx];
    tierCounts.push(count);

    // Xáo trộn các ô móc [0, 1, 2, 3] để chọn ngẫu nhiên `count` vị trí đặt mảnh
    const occupied = new Set();
    if (isIrregular) {
      const slots = Array.from({ length: PARTS_PER_TIER }, (_, i) => i);
      for (let i = slots.length - 1; i > 0; i--) {
        const j = Math.floor(rand() * (i + 1));
        [slots[i], slots[j]] = [slots[j], slots[i]];
      }
      for (let i = 0; i < count; i++) occupied.add(slots[i]);
    } else {
      for (let i = 0; i < PARTS_PER_TIER; i++) occupied.add(i);
    }

    for (let idx = 0; idx < PARTS_PER_TIER; idx++) {
      const angle = baseAngle + tier.angleOffset + idx * (Math.PI / 2);
      const dirX = Math.sin(angle);
      const dirZ = Math.cos(angle);
      const hx = dirX * CLUSTER_RADIUS;
      const hz = dirZ * CLUSTER_RADIUS;

      // Tay đòn ngang tỏa ra từ trục đứng (giữ nguyên độ dài & góc)
      const arm = new THREE.Mesh(new THREE.CylinderGeometry(0.007, 0.007, CLUSTER_RADIUS, 8), wireMat);
      arm.position.set(hx * 0.5, barYLocal, hz * 0.5);
      arm.quaternion.setFromUnitVectors(upVec, new THREE.Vector3(dirX, 0, dirZ));
      arm.castShadow = true;
      hanger.add(arm);

      // Móc treo thẳng đứng từ đầu tay đòn xuống linh kiện (giữ nguyên độ dài)
      const drop = new THREE.Mesh(new THREE.CylinderGeometry(0.005, 0.005, dropLen, 8), wireMat);
      drop.position.set(hx, barYLocal - dropLen / 2, hz);
      hanger.add(drop);

      if (!occupied.has(idx) || !proto) continue;
      const part = proto.clone(true);
      part.userData.classId = classId;
      part.userData.className = PART_FILES[classId].name;
      part.traverse((o) => {
        if (o.isMesh && o.material) {
          o.material = Array.isArray(o.material)
            ? o.material.map((m) => m.clone())
            : o.material.clone();
        }
      });
      applyPaintToPart(part, paintHex, finishName);

      const mount = new THREE.Group();
      mount.position.set(hx, partYLocal, hz);
      mount.rotation.y = angle;
      part.scale.setScalar(0.76);
      part.rotation.x = 0.12;
      mount.add(part);
      hanger.add(mount);
      parts.push(part);
    }
  }

  cluster.userData.hanger = hanger;
  cluster.userData.parts = parts;
  cluster.userData.classId = classId;
  cluster.userData.tierCounts = tierCounts;
  return cluster;
}

// Cluster parts own cloned materials, while their geometries are shared with the
// prototypes. Dispose only the materials when rebuilding the clusters.
function disposeClusterMaterials(cluster) {
  cluster.traverse((obj) => {
    if (!obj.isMesh || !obj.material) return;
    const mats = Array.isArray(obj.material) ? obj.material : [obj.material];
    mats.forEach((m) => m.dispose?.());
  });
}

async function loadAllPartPrototypes(maxAniso = 8) {
  const loader = new GLTFLoader();
  const prototypes = [];
  for (const p of PART_FILES) {
    const gltf = await loader.loadAsync(`/assets/models/moto_parts/${p.file}`);
    const root = gltf.scene;
    // Normalize each part around its bounding center so hanging hooks align nicely
    root.traverse((obj) => {
      if (!obj.isMesh || !obj.geometry) return;
      // Thin motorcycle shell parts: smooth vertex normals + double-sided rendering
      // so backfaces and silhouette edges don't look paper-thin or faceted.
      if (!obj.geometry.attributes.normal) obj.geometry.computeVertexNormals();
      const mats = Array.isArray(obj.material) ? obj.material : [obj.material];
      for (const m of mats) {
        if (!m) continue;
        m.side = THREE.DoubleSide;
        if (m.map) m.map.anisotropy = Math.min(16, maxAniso);
      }
    });
    const box = new THREE.Box3().setFromObject(root);
    const center = box.getCenter(new THREE.Vector3());
    root.position.sub(center);
    const wrapper = new THREE.Group();
    wrapper.add(root);
    wrapper.userData.classId = p.id;
    wrapper.userData.className = p.name;
    prototypes[p.id] = wrapper;
  }
  return prototypes;
}

export async function init(canvas, opts = {}) {
  const activeFps = Number(opts.fps) > 0 ? Number(opts.fps) : FPS;
  const activeSpeed = Number(opts.speed) > 0 ? Number(opts.speed) : null;
  const activeDuration = activeSpeed
    ? WRAP / activeSpeed
    : (Number(opts.duration) > 0 ? Number(opts.duration) : DURATION);
  const activeFrames = Math.round(activeFps * activeDuration);

  RectAreaLightUniformsLib.init();
  const quality = opts.quality || 'ultra'; // 'draft' | 'high' | 'ultra'
  const superSample = opts.superSample ?? (quality === 'ultra' ? 1.5 : quality === 'high' ? 1.25 : 1.0);
  const enablePostFX = opts.postfx ?? (quality !== 'draft');
  const enableRT = opts.raytrace ?? (quality === 'ultra');
  const paintFinish = opts.paintFinish || 'metallic';
  const maxAniso = 16;

  const renderer = new THREE.WebGLRenderer({
    canvas,
    antialias: true,
    preserveDrawingBuffer: true,
    powerPreference: 'high-performance',
  });
  renderer.setSize(canvas.width || 1280, canvas.height || 720, false);
  renderer.setPixelRatio(1);
  renderer.shadowMap.enabled = true;
  renderer.shadowMap.type = THREE.PCFShadowMap;
  renderer.outputColorSpace = THREE.SRGBColorSpace;
  renderer.toneMapping = THREE.ACESFilmicToneMapping;
  renderer.toneMappingExposure = 0.9;

  const scene = new THREE.Scene();
  scene.background = new THREE.Color(0x16292b);
  scene.fog = new THREE.Fog(0x16292b, 10, 24);

  // Realistic studio reflections (makes glossy metallic paint/car-shell look real)
  const pmrem = new THREE.PMREMGenerator(renderer);
  const roomEnv = new RoomEnvironment();
  const envTex = pmrem.fromScene(roomEnv, 0.04).texture;
  scene.environment = envTex;
  scene.environmentIntensity = 0.8;
  roomEnv.dispose();
  pmrem.dispose();
  const initialPreset = CAMERA_PRESETS[opts.preset || 'front_line'] || CAMERA_PRESETS.front_line;
  const camera = new THREE.PerspectiveCamera(
    opts.fov || initialPreset.fov,
    (canvas.width || 1280) / (canvas.height || 720),
    0.05,
    40
  );
  camera.position.set(...(opts.pos || initialPreset.pos));
  const cameraTarget = new THREE.Vector3(...(opts.target || initialPreset.target));
  camera.lookAt(cameraTarget);

  // Cinematic factory lighting: warm key + cool fill/rim + overhead LED panels
  const hemiLight = new THREE.HemisphereLight(0xdff1ff, 0x1d2a26, 0.5);
  scene.add(hemiLight);

  const keyLight = new THREE.DirectionalLight(0xffe9c8, 2.6);
  keyLight.position.set(3.2, 5.2, 4.2);
  keyLight.castShadow = true;
  keyLight.shadow.mapSize.set(4096, 4096);
  keyLight.shadow.camera.near = 0.5;
  keyLight.shadow.camera.far = 18;
  keyLight.shadow.camera.left = -7;
  keyLight.shadow.camera.right = 7;
  keyLight.shadow.camera.top = 5;
  keyLight.shadow.camera.bottom = -3;
  keyLight.shadow.bias = -0.00012;
  keyLight.shadow.normalBias = 0.02;
  keyLight.shadow.radius = 3.0;
  scene.add(keyLight);
  scene.add(keyLight.target);

  const fillLight = new THREE.DirectionalLight(0xbfd8ff, 0.55);
  fillLight.position.set(-4.5, 3.2, -3.5);
  scene.add(fillLight);

  const rimLight = new THREE.DirectionalLight(0xa9d4ff, 1.25);
  rimLight.position.set(-2.5, 3.8, 4.5);
  scene.add(rimLight);

  // Sunlight streaming through the +Z windows: warm key rim + floor/part sun patches.
  // Its shadow camera includes layer 1 (wall/roof shadow proxies) so light only
  // enters via the window openings; other lights ignore those proxies.
  const sunLight = new THREE.DirectionalLight(0xffe6c0, 2.8);
  sunLight.position.set(...SUN_LIGHT_POS);
  sunLight.target.position.set(...SUN_LIGHT_TARGET);
  sunLight.castShadow = true;
  sunLight.shadow.mapSize.set(2048, 2048);
  sunLight.shadow.camera.left = -11;
  sunLight.shadow.camera.right = 11;
  sunLight.shadow.camera.top = 7;
  sunLight.shadow.camera.bottom = -7;
  sunLight.shadow.camera.near = 1;
  sunLight.shadow.camera.far = 40;
  sunLight.shadow.bias = -0.0002;
  sunLight.shadow.normalBias = 0.03;
  sunLight.shadow.radius = 2.2;
  sunLight.shadow.camera.layers.enable(1);
  scene.add(sunLight);
  scene.add(sunLight.target);

  // Soft overhead area-like lights to mimic LED panels (no shadow for perf)
  const overheadA = new THREE.RectAreaLight(0xe6f4ff, 3.4, 2.2, 0.35);
  overheadA.position.set(0, 3.2, 0.9);
  overheadA.lookAt(0, 1.5, 0.9);
  scene.add(overheadA);
  const overheadB = new THREE.RectAreaLight(0xdcf0ff, 2.5, 2.2, 0.35);
  overheadB.position.set(0, 3.2, -0.9);
  overheadB.lookAt(0, 1.5, -0.9);
  scene.add(overheadB);
  const exteriorViews = await loadExteriorViews(maxAniso);
  buildFactoryEnvironment(scene, enableRT, exteriorViews);
  buildOverheadTrack(scene);

  const partPrototypes = await loadAllPartPrototypes(maxAniso);

  const racks = [];
  const manifest = [];
  let activePalette = opts.palette || 'cream';
  let activeFinish = paintFinish;
  const layoutMode = opts.layout || 'standard';
  const layoutSeed = opts.seed != null && Number.isFinite(Number(opts.seed)) ? Number(opts.seed) : 20261230;

  // paletteSpec: a palette name ('cream' | 'pearl' | 'mixed') or an explicit
  // array of CSS hex colors (used by the synthetic dataset renderer).
  const rebuildRacks = (paletteSpec, finishName = activeFinish) => {
    activePalette = paletteSpec;
    activeFinish = finishName || activeFinish;
    for (const r of racks) {
      scene.remove(r);
      disposeClusterMaterials(r);
    }
    racks.length = 0;
    manifest.length = 0;
    const colors = Array.isArray(paletteSpec)
      ? paletteSpec.map((c) => (typeof c === 'number' ? c : parseInt(String(c).replace('#', ''), 16)))
      : PAINT_PALETTES[paletteSpec] || PAINT_PALETTES.cream;

    const layoutCfg = layoutMode === 'irregular'
      ? { mode: 'irregular', seed: layoutSeed, rand: makeSeededRandom(layoutSeed) }
      : { mode: 'standard' };

    for (let i = 0; i < NUM_CLUSTERS; i++) {
      const classId = CLUSTER_SEQUENCE[i];
      const paintHex = colors[i % colors.length];
      const rack = createCluster(classId, partPrototypes, paintHex, activeFinish, layoutCfg);
      rack.userData.baseX = -WRAP / 2 + i * RACK_SPACING;
      rack.userData.phase = i * 0.85;
      scene.add(rack);
      racks.push(rack);
      manifest.push({
        rackIndex: i,
        classId,
        className: PART_FILES[classId].name,
        tierCounts: rack.userData.tierCounts,
        total: rack.userData.parts.length,
      });
    }
  };

  rebuildRacks(activePalette);

  function setPartsVisible(visible) {
    for (const rack of racks) {
      for (const part of rack.userData.parts || []) part.visible = visible;
    }
  }

  function setLook({ light = 1, exposure = 0.9, bg = null, fog = null, fogNear = 10, fogFar = 24 } = {}) {
    renderer.toneMappingExposure = exposure;
    postfx.setExposure(exposure);
    hemiLight.intensity = 0.5 * light;
    keyLight.intensity = 2.6 * light;
    fillLight.intensity = 0.55 * light;
    rimLight.intensity = 1.25 * light;
    sunLight.intensity = 2.8 * light;
    overheadA.intensity = 3.4 * light;
    overheadB.intensity = 2.5 * light;
    if (bg) scene.background.set(bg);
    if (fog) scene.fog.color.set(fog);
    scene.fog.near = fogNear;
    scene.fog.far = fogFar;
  }

  // Tight 2D bounding boxes of each 3D part. Project mesh vertices (sampled for
  // speed, plus the local AABB corners so nothing is missed) instead of the
  // world-space AABB, which is much too loose for rotated / rounded parts.
  const _v = new THREE.Vector3();
  const _c = new THREE.Vector3();
  const MAX_SAMPLES_PER_MESH = 1500;
  function projectPart(part, width, height) {
    let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
    let any = false;

    const projectWorld = () => {
      _c.copy(_v).applyMatrix4(camera.matrixWorldInverse);
      if (_c.z > -camera.near) return; // behind the camera / near plane
      _v.copy(_c).applyMatrix4(camera.projectionMatrix);
      const px = (_v.x * 0.5 + 0.5) * width;
      const py = (-_v.y * 0.5 + 0.5) * height;
      if (px < minX) minX = px;
      if (px > maxX) maxX = px;
      if (py < minY) minY = py;
      if (py > maxY) maxY = py;
      any = true;
    };

    part.traverse((obj) => {
      if (!obj.isMesh || !obj.geometry?.attributes?.position || !obj.visible) return;
      const pos = obj.geometry.attributes.position;
      const step = Math.max(1, Math.ceil(pos.count / MAX_SAMPLES_PER_MESH));
      for (let i = 0; i < pos.count; i += step) {
        _v.fromBufferAttribute(pos, i).applyMatrix4(obj.matrixWorld);
        projectWorld();
      }
      // Local AABB corners guarantee the projected box contains the mesh.
      if (!obj.geometry.boundingBox) obj.geometry.computeBoundingBox();
      const bb = obj.geometry.boundingBox;
      if (bb) {
        for (const x of [bb.min.x, bb.max.x])
          for (const y of [bb.min.y, bb.max.y])
            for (const z of [bb.min.z, bb.max.z]) {
              _v.set(x, y, z).applyMatrix4(obj.matrixWorld);
              projectWorld();
            }
      }
    });
    if (!any || !Number.isFinite(minX)) return null;
    const rawW = maxX - minX;
    const rawH = maxY - minY;
    if (rawW < 1 || rawH < 1) return null;
    const x1 = Math.max(0, minX), y1 = Math.max(0, minY);
    const x2 = Math.min(width, maxX), y2 = Math.min(height, maxY);
    const bw = x2 - x1, bh = y2 - y1;
    if (bw < 1 || bh < 1) return null;
    return {
      x1, y1, x2, y2, rawW, rawH,
      visibleRatio: (bw * bh) / (rawW * rawH),
      yolo: { cx: (x1 + x2) / 2 / width, cy: (y1 + y2) / 2 / height, w: bw / width, h: bh / height },
    };
  }

  function getPartBoxes({
    minSide = 12, minArea = 200, minVisible = 0.6, maxSideRatio = 0.6,
  } = {}) {
    scene.updateMatrixWorld(true);
    camera.updateMatrixWorld(true);
    const width = canvas.width, height = canvas.height;
    const out = [];
    for (const rack of racks) {
      if (!rack.visible) continue;
      for (const part of rack.userData.parts || []) {
        if (!part.visible) continue;
        const b = projectPart(part, width, height);
        if (!b) continue;
        const bw = b.x2 - b.x1, bh = b.y2 - b.y1;
        if (bw < minSide || bh < minSide) continue;
        if (bw * bh < minArea) continue;
        if (b.visibleRatio < minVisible) continue;
        if (bw / width > maxSideRatio || bh / height > maxSideRatio) continue;
        out.push({
          classId: part.userData.classId,
          className: part.userData.className,
          x1: b.x1, y1: b.y1, x2: b.x2, y2: b.y2,
          yolo: b.yolo,
          visibleRatio: b.visibleRatio,
        });
      }
    }
    return out;
  }

  function updateAt(t) {
    // Đi đúng 1 vòng WRAP mỗi loop -> frame cuối nối liền frame đầu (loop kín).
    const travel = ((t % activeDuration) / activeDuration) * WRAP;
    for (const rack of racks) {
      let x = rack.userData.baseX + travel;
      // Wrap smoothly in [-WRAP/2, WRAP/2)
      x = ((((x + WRAP / 2) % WRAP) + WRAP) % WRAP) - WRAP / 2;
      rack.position.x = x;

      // Subtle natural sway of hanging rack
      if (rack.userData.hanger) {
        const phase = rack.userData.phase;
        rack.userData.hanger.rotation.z = Math.sin((t / activeDuration) * Math.PI * 2 + phase) * 0.015;
        rack.userData.hanger.rotation.x = Math.cos((t / activeDuration) * Math.PI * 2 + phase * 1.3) * 0.010;
      }
    }
  }

  function renderAt(t) {
    updateAt(t);
    postfx.render(t);
  }

  function setCamera(pos, target, fov) {
    if (pos) camera.position.set(pos[0], pos[1], pos[2]);
    if (target) cameraTarget.set(target[0], target[1], target[2]);
    if (fov) {
      camera.fov = fov;
      camera.updateProjectionMatrix();
    }
    camera.lookAt(cameraTarget);
  }

  // Post-processing (supersample + sharpen/AA + color grade) = DLSS-like clarity
  const postfx = new PaintlinePostFX(renderer, scene, camera, {
    enabled: enablePostFX,
    scale: superSample,
  });
  postfx.setSize(canvas.width || 1280, canvas.height || 720);

  renderAt(0);

  return {
    fps: activeFps,
    duration: activeDuration,
    frames: activeFrames,
    wrap: WRAP,
    speed: WRAP / activeDuration,
    layout: layoutMode,
    seed: layoutSeed,
    manifest,
    totalParts: manifest.reduce((sum, m) => sum + m.total, 0),
    canvas,
    scene,
    renderer,
    camera,
    cameraTarget,
    updateAt,
    renderAt,
    setCamera,
    setPalette: (paletteSpec) => rebuildRacks(paletteSpec, activeFinish),
    setPaintFinish: (finishName) => rebuildRacks(activePalette, finishName),
    rebuildRacks,
    setPartsVisible,
    setLook,
    getPartBoxes,
    setQuality: ({ postfx: pfx, superSample: ss } = {}) => {
      if (typeof pfx === 'boolean') postfx.enabled = pfx;
      if (ss) postfx.setScale(ss);
    },
    postfx,
  };
}
