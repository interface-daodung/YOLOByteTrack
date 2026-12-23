import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';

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

export const CAMERA_PRESETS = {
  front_line: {
    label: 'Chính diện dây chuyền (mẫu trực diện - model detect tốt nhất)',
    pos: [0, 1.56, 2.75],
    target: [0, 1.54, 0],
    fov: 42,
  },
  front_line_close: {
    label: 'Chính diện cận cảnh (1 chùm 4 linh kiện)',
    pos: [0, 1.58, 1.9],
    target: [0, 1.58, 0],
    fov: 42,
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
  cream: [0xefe8d2],
  pearl: [0xe8ecef],
  mixed: [0xefe8d2, 0xd8dee6, 0xc93838, 0x264878, 0x3b4048],
};

function createFloorTexture() {
  const c = document.createElement('canvas');
  c.width = 512;
  c.height = 512;
  const ctx = c.getContext('2d');
  ctx.fillStyle = '#3b6d55';
  ctx.fillRect(0, 0, 512, 512);

  // Subtle epoxy speckle
  for (let i = 0; i < 2400; i++) {
    const x = (Math.sin(i * 12.9898) * 43758.5453) % 1;
    const y = (Math.sin(i * 78.233) * 43758.5453) % 1;
    const px = Math.abs(x) * 512;
    const py = Math.abs(y) * 512;
    ctx.fillStyle = i % 2 === 0 ? 'rgba(255,255,255,0.035)' : 'rgba(0,0,0,0.045)';
    ctx.fillRect(px, py, 2, 2);
  }

  // Faint concrete slab seams
  ctx.strokeStyle = 'rgba(20, 42, 32, 0.25)';
  ctx.lineWidth = 2;
  ctx.strokeRect(1, 1, 510, 510);

  const tex = new THREE.CanvasTexture(c);
  tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
  tex.repeat.set(12, 6);
  tex.colorSpace = THREE.SRGBColorSpace;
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

function buildFactoryEnvironment(scene) {
  const env = new THREE.Group();
  const envHalf = LINE_LEN / 2 - 1.5;

  // Floor
  const floorMat = new THREE.MeshStandardMaterial({
    map: createFloorTexture(),
    roughness: 0.42,
    metalness: 0.06,
  });
  const floor = new THREE.Mesh(new THREE.PlaneGeometry(LINE_LEN, 12), floorMat);
  floor.rotation.x = -Math.PI / 2;
  floor.receiveShadow = true;
  env.add(floor);

  // Yellow safety walkway stripe on floor
  const stripeMat = new THREE.MeshStandardMaterial({ color: 0xd9b226, roughness: 0.55 });
  const stripe = new THREE.Mesh(new THREE.PlaneGeometry(LINE_LEN - 4, 0.06), stripeMat);
  stripe.rotation.x = -Math.PI / 2;
  stripe.position.set(0, 0.002, 1.15);
  env.add(stripe);

  // Back teal workshop wall
  const wallMat = new THREE.MeshStandardMaterial({ color: 0x7ba8a6, roughness: 0.8 });
  const backWall = new THREE.Mesh(new THREE.BoxGeometry(LINE_LEN, 4.2, 0.12), wallMat);
  backWall.position.set(0, 2.1, -2.1);
  backWall.receiveShadow = true;
  env.add(backWall);

  // Lower wall wainscoting trim
  const dadoMat = new THREE.MeshStandardMaterial({ color: 0x5d8d8b, roughness: 0.75 });
  const dado = new THREE.Mesh(new THREE.BoxGeometry(LINE_LEN, 1.05, 0.14), dadoMat);
  dado.position.set(0, 0.525, -2.08);
  env.add(dado);

  // Structural steel columns along the back wall & mid-line
  const colMat = new THREE.MeshStandardMaterial({ color: 0x548381, roughness: 0.55, metalness: 0.25 });
  for (let x = -envHalf; x <= envHalf; x += 3.0) {
    const col = new THREE.Mesh(new THREE.BoxGeometry(0.16, 4.2, 0.16), colMat);
    col.position.set(x, 2.1, -1.96);
    col.castShadow = true;
    env.add(col);
  }

  // Workshop windows along back wall
  const frameMat = new THREE.MeshStandardMaterial({ color: 0xcfd6d8, roughness: 0.4, metalness: 0.35 });
  const glassMat = new THREE.MeshStandardMaterial({
    color: 0xdff2f5,
    emissive: 0xaad2dc,
    emissiveIntensity: 0.35,
    roughness: 0.2,
  });
  for (let x = -envHalf + 1.5; x <= envHalf - 1.5; x += 3.0) {
    const winFrame = new THREE.Mesh(new THREE.BoxGeometry(2.3, 1.15, 0.06), frameMat);
    winFrame.position.set(x, 1.72, -2.02);
    env.add(winFrame);

    const glass = new THREE.Mesh(new THREE.PlaneGeometry(2.16, 1.02), glassMat);
    glass.position.set(x, 1.72, -1.985);
    env.add(glass);

    // Window mullions
    for (const mx of [-0.55, 0.55]) {
      const mul = new THREE.Mesh(new THREE.BoxGeometry(0.035, 1.05, 0.07), frameMat);
      mul.position.set(x + mx, 1.72, -2.0);
      env.add(mul);
    }
  }

  // Safety sign board on back wall
  const sign = new THREE.Mesh(
    new THREE.PlaneGeometry(1.75, 0.55),
    new THREE.MeshStandardMaterial({ map: createWarningSignTexture(), roughness: 0.5 })
  );
  sign.position.set(-1.5, 2.65, -2.02);
  env.add(sign);

  // Blue plastic parts crates on the floor (factory detail from photo)
  const crateMat = new THREE.MeshStandardMaterial({ color: 0x1e4c9a, roughness: 0.55 });
  for (const [cx, cz, ry] of [[-3.1, -1.25, 0.12], [2.4, -1.35, -0.18], [-0.4, -1.45, 0.05]]) {
    const crate = new THREE.Mesh(new THREE.BoxGeometry(0.62, 0.34, 0.42), crateMat);
    crate.position.set(cx, 0.17, cz);
    crate.rotation.y = ry;
    crate.castShadow = true;
    crate.receiveShadow = true;
    env.add(crate);
  }

  // Ceiling + LED light fixtures
  const ceilingMat = new THREE.MeshStandardMaterial({ color: 0x3b474d, roughness: 0.85 });
  const ceiling = new THREE.Mesh(new THREE.PlaneGeometry(LINE_LEN, 12), ceilingMat);
  ceiling.rotation.x = Math.PI / 2;
  ceiling.position.y = 3.6;
  env.add(ceiling);

  const ledBodyMat = new THREE.MeshStandardMaterial({ color: 0xd0d6da, roughness: 0.4, metalness: 0.4 });
  const ledGlowMat = new THREE.MeshStandardMaterial({
    color: 0xffffff,
    emissive: 0xeef7ff,
    emissiveIntensity: 1.6,
    roughness: 0.2,
  });
  for (let x = -envHalf; x <= envHalf; x += 2.5) {
    for (const lz of [-0.9, 0.9]) {
      const fixture = new THREE.Mesh(new THREE.BoxGeometry(1.4, 0.05, 0.14), ledBodyMat);
      fixture.position.set(x, 3.35, lz);
      env.add(fixture);

      const tube = new THREE.Mesh(new THREE.BoxGeometry(1.32, 0.025, 0.10), ledGlowMat);
      tube.position.set(x, 3.32, lz);
      env.add(tube);
    }
  }

  scene.add(env);
}

function buildOverheadTrack(scene) {
  const track = new THREE.Group();

  // Main yellow conveyor C-rail / I-beam
  const yellowMat = new THREE.MeshStandardMaterial({
    color: 0xe2b318,
    roughness: 0.35,
    metalness: 0.32,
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

function applyPaintToPart(root, paintHex) {
  root.traverse((obj) => {
    if (!obj.isMesh || !obj.material) return;
    const mats = Array.isArray(obj.material) ? obj.material : [obj.material];
    mats.forEach((m) => {
      // Tint only the light-colored painted shell, preserve dark trim/louvers
      const lum = m.color.r * 0.299 + m.color.g * 0.587 + m.color.b * 0.114;
      if (lum > 0.55) {
        m.color.setHex(paintHex);
        m.roughness = 0.24;
        m.metalness = 0.08;
      }
      obj.castShadow = true;
      obj.receiveShadow = true;
    });
  });
}

// Một chùm treo = 2 tầng (trên/dưới), mỗi tầng 4 linh kiện CÙNG LOẠI móc tỏa ra
// 4 hướng vuông góc quanh trục đứng (xoay lệch ~24° so với camera chính diện
// để cả 4 hướng không che khuất nhau hoàn toàn và nhìn tự nhiên như ảnh nhà máy).
function createCluster(classId, partPrototypes, paintHex) {
  const cluster = new THREE.Group();
  const parts = [];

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

  for (const tier of tiers) {
    const barYLocal = tier.barY - 2.55;
    const partYLocal = tier.partY - 2.55;
    const dropLen = Math.max(0.06, tier.barY - (tier.partY + 0.08));

    for (let idx = 0; idx < PARTS_PER_TIER; idx++) {
      const angle = baseAngle + tier.angleOffset + idx * (Math.PI / 2);
      const dirX = Math.sin(angle);
      const dirZ = Math.cos(angle);
      const hx = dirX * CLUSTER_RADIUS;
      const hz = dirZ * CLUSTER_RADIUS;

      // Tay đòn ngang tỏa ra từ trục đứng
      const arm = new THREE.Mesh(new THREE.CylinderGeometry(0.007, 0.007, CLUSTER_RADIUS, 8), wireMat);
      arm.position.set(hx * 0.5, barYLocal, hz * 0.5);
      arm.quaternion.setFromUnitVectors(upVec, new THREE.Vector3(dirX, 0, dirZ));
      arm.castShadow = true;
      hanger.add(arm);

      // Móc treo thẳng đứng từ đầu tay đòn xuống linh kiện
      const drop = new THREE.Mesh(new THREE.CylinderGeometry(0.005, 0.005, dropLen, 8), wireMat);
      drop.position.set(hx, barYLocal - dropLen / 2, hz);
      hanger.add(drop);

      if (!proto) continue;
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
      applyPaintToPart(part, paintHex);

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

async function loadAllPartPrototypes() {
  const loader = new GLTFLoader();
  const prototypes = [];
  for (const p of PART_FILES) {
    const gltf = await loader.loadAsync(`/assets/models/moto_parts/${p.file}`);
    const root = gltf.scene;
    // Normalize each part around its bounding center so hanging hooks align nicely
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
  const renderer = new THREE.WebGLRenderer({
    canvas,
    antialias: true,
    preserveDrawingBuffer: true,
  });
  renderer.setSize(canvas.width || 1280, canvas.height || 720, false);
  renderer.setPixelRatio(1);
  renderer.shadowMap.enabled = true;
  renderer.shadowMap.type = THREE.PCFShadowMap;
  renderer.toneMapping = THREE.ACESFilmicToneMapping;
  renderer.toneMappingExposure = 1.08;

  const scene = new THREE.Scene();
  scene.background = new THREE.Color(0x658a8a);
  scene.fog = new THREE.Fog(0x658a8a, 10, 22);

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

  // Studio / factory lighting
  const hemiLight = new THREE.HemisphereLight(0xf2f7fa, 0x3b5c4d, 0.95);
  scene.add(hemiLight);

  const keyLight = new THREE.DirectionalLight(0xfffcf5, 1.45);
  keyLight.position.set(2.5, 4.8, 3.8);
  keyLight.castShadow = true;
  keyLight.shadow.mapSize.set(1024, 1024);
  keyLight.shadow.camera.near = 0.5;
  keyLight.shadow.camera.far = 16;
  keyLight.shadow.camera.left = -6;
  keyLight.shadow.camera.right = 6;
  keyLight.shadow.camera.top = 4;
  keyLight.shadow.camera.bottom = -2;
  keyLight.shadow.bias = -0.0015;
  keyLight.shadow.normalBias = 0.025;
  scene.add(keyLight);

  const fillLight = new THREE.DirectionalLight(0xd9ecf2, 0.55);
  fillLight.position.set(-3.5, 2.5, -2.5);
  scene.add(fillLight);

  buildFactoryEnvironment(scene);
  buildOverheadTrack(scene);

  const partPrototypes = await loadAllPartPrototypes();

  const racks = [];
  let activePalette = opts.palette || 'cream';

  // paletteSpec: a palette name ('cream' | 'pearl' | 'mixed') or an explicit
  // array of CSS hex colors (used by the synthetic dataset renderer).
  const rebuildRacks = (paletteSpec) => {
    activePalette = paletteSpec;
    for (const r of racks) {
      scene.remove(r);
      disposeClusterMaterials(r);
    }
    racks.length = 0;
    const colors = Array.isArray(paletteSpec)
      ? paletteSpec.map((c) => (typeof c === 'number' ? c : parseInt(String(c).replace('#', ''), 16)))
      : PAINT_PALETTES[paletteSpec] || PAINT_PALETTES.cream;

    for (let i = 0; i < NUM_CLUSTERS; i++) {
      const classId = CLUSTER_SEQUENCE[i];
      const paintHex = colors[i % colors.length];
      const rack = createCluster(classId, partPrototypes, paintHex);
      rack.userData.baseX = -WRAP / 2 + i * RACK_SPACING;
      rack.userData.phase = i * 0.85;
      scene.add(rack);
      racks.push(rack);
    }
  };

  rebuildRacks(activePalette);

  function setPartsVisible(visible) {
    for (const rack of racks) {
      for (const part of rack.userData.parts || []) part.visible = visible;
    }
  }

  function setLook({ light = 1, exposure = 1.08, bg = null, fog = null, fogNear = 10, fogFar = 22 } = {}) {
    renderer.toneMappingExposure = exposure;
    hemiLight.intensity = 0.95 * light;
    keyLight.intensity = 1.45 * light;
    fillLight.intensity = 0.55 * light;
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

  function renderAt(t) {
    // Đi đúng 1 vòng WRAP mỗi loop -> frame cuối nối liền frame đầu (loop kín).
    const travel = ((t % DURATION) / DURATION) * WRAP;
    for (const rack of racks) {
      let x = rack.userData.baseX + travel;
      // Wrap smoothly in [-WRAP/2, WRAP/2)
      x = ((((x + WRAP / 2) % WRAP) + WRAP) % WRAP) - WRAP / 2;
      rack.position.x = x;

      // Subtle natural sway of hanging rack
      if (rack.userData.hanger) {
        const phase = rack.userData.phase;
        rack.userData.hanger.rotation.z = Math.sin((t / DURATION) * Math.PI * 2 + phase) * 0.015;
        rack.userData.hanger.rotation.x = Math.cos((t / DURATION) * Math.PI * 2 + phase * 1.3) * 0.010;
      }
    }
    renderer.render(scene, camera);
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

  renderAt(0);

  return {
    fps: FPS,
    duration: DURATION,
    frames: FRAMES,
    canvas,
    scene,
    renderer,
    camera,
    cameraTarget,
    renderAt,
    setCamera,
    setPalette: rebuildRacks,
    rebuildRacks,
    setPartsVisible,
    setLook,
    getPartBoxes,
  };
}
