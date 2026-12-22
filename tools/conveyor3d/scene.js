import * as THREE from 'three';
import { GLTFExporter } from 'three/addons/exporters/GLTFExporter.js';

// ---------------------------------------------------------------------------
// Scene constants (metres, seconds)
// ---------------------------------------------------------------------------
export const WIDTH = 1280;
export const HEIGHT = 720;
export const FPS = 30;
export const DURATION = 10;              // seconds -> perfectly looping clip
const FRAMES = Math.round(FPS * DURATION);

const BELT_TOP = 0.012;
const BELT_WIDTH = 0.30;
const CAN_R = 0.0334;                    // 66 mm diameter (330 ml can)
const CAN_H = 0.118;                     // 118 mm tall

const WRAP = 1.6;                        // travel distance per loop
const SPEED = WRAP / DURATION;           // 0.16 m/s
const SLOT_GAPS = [0.22, 0.25, 0.20, 0.24, 0.21, 0.26, 0.22]; // sum = WRAP
const Z_OFFSETS = [0.000, 0.060, -0.050, 0.080, -0.070, 0.030, -0.040];
const YAW_OFFSETS = [0.3, -0.9, 1.7, -0.4, 0.9, -1.6, 0.1];

const TILE_WORLD = 0.20;                 // belt texture tile length in metres (WRAP/TILE = integer => seamless loop)

const PALETTES = [
  { name: 'COLA',   base: '#b5121b', dark: '#7a0a10', accent: '#f0c766', text: '#fff8e8', sub: 'CLASSIC' },
  { name: 'LIME',   base: '#1f8a4c', dark: '#106036', accent: '#c8f07a', text: '#f2ffe6', sub: 'SPARKLING' },
  { name: 'ORANGE', base: '#e2761b', dark: '#a94f0d', accent: '#ffd28a', text: '#fff6e0', sub: 'SUNRISE' },
  { name: 'AQUA',   base: '#1553a6', dark: '#0c3466', accent: '#7fd2ff', text: '#eaf7ff', sub: 'SPRING WATER' },
  { name: 'GRAPE',  base: '#5b2a86', dark: '#3a1a5a', accent: '#d6a8ff', text: '#f6ecff', sub: 'BERRY' },
  { name: 'ZERO',   base: '#d7dce2', dark: '#9aa3ad', accent: '#3b4148', text: '#25292e', sub: 'SUGAR FREE' },
  { name: 'MANGO',  base: '#d9a51c', dark: '#a57608', accent: '#fff0a8', text: '#3a2a00', sub: 'TROPICAL' },
];

// ---------------------------------------------------------------------------
// Can label texture (procedural, CC0 - generated at runtime)
// ---------------------------------------------------------------------------
function makeLabelTexture(p, renderer) {
  const W = 1024;
  const H = 512;
  const c = document.createElement('canvas');
  c.width = W;
  c.height = H;
  const g = c.getContext('2d');

  // base body colour with vertical shading
  const base = g.createLinearGradient(0, 0, 0, H);
  base.addColorStop(0.00, p.dark);
  base.addColorStop(0.16, p.base);
  base.addColorStop(0.55, p.base);
  base.addColorStop(0.90, p.dark);
  base.addColorStop(1.00, p.dark);
  g.fillStyle = base;
  g.fillRect(0, 0, W, H);

  // sweeping accent bands
  g.globalAlpha = 0.35;
  g.fillStyle = p.accent;
  g.beginPath();
  g.moveTo(0, 150);
  g.bezierCurveTo(220, 90, 500, 210, W, 120);
  g.lineTo(W, 168);
  g.bezierCurveTo(500, 258, 220, 138, 0, 198);
  g.closePath();
  g.fill();
  g.globalAlpha = 0.18;
  g.beginPath();
  g.moveTo(0, 380);
  g.bezierCurveTo(300, 320, 700, 440, W, 360);
  g.lineTo(W, 392);
  g.bezierCurveTo(700, 472, 300, 352, 0, 412);
  g.closePath();
  g.fill();
  g.globalAlpha = 1;

  // metallic silver neck / base bands
  const silver = g.createLinearGradient(0, 0, 0, 34);
  silver.addColorStop(0, '#e7ebef');
  silver.addColorStop(1, '#a8b0b8');
  g.fillStyle = silver;
  g.fillRect(0, 0, W, 26);
  const silver2 = g.createLinearGradient(0, H - 30, 0, H);
  silver2.addColorStop(0, '#9ca4ac');
  silver2.addColorStop(1, '#dde2e7');
  g.fillStyle = silver2;
  g.fillRect(0, H - 24, W, 24);

  // draw a text line scaled to fit the available width
  const fitText = (text, cx, cy, size, weight, maxWidth, color) => {
    g.fillStyle = color;
    g.font = `${weight} ${size}px "Arial Black", Arial, sans-serif`;
    const w = g.measureText(text).width;
    if (w > maxWidth) {
      g.font = `${weight} ${Math.floor(size * (maxWidth / w))}px "Arial Black", Arial, sans-serif`;
    }
    g.fillText(text, cx, cy);
  };

  // brand block rendered twice so it wraps nicely around the can
  for (const cx of [W * 0.25, W * 0.75]) {
    g.save();
    g.textAlign = 'center';
    g.textBaseline = 'middle';

    // small circle badge
    g.beginPath();
    g.arc(cx, 196, 40, 0, Math.PI * 2);
    g.fillStyle = p.accent;
    g.fill();
    g.beginPath();
    g.arc(cx, 196, 40, 0, Math.PI * 2);
    g.lineWidth = 6;
    g.strokeStyle = p.text;
    g.globalAlpha = 0.9;
    g.stroke();
    g.globalAlpha = 1;
    g.fillStyle = p.dark;
    g.font = 'bold 34px Arial, sans-serif';
    g.fillText('★', cx, 200);

    // brand name
    fitText(p.name, cx, 300, 88, 'bold', 430, p.text);

    // sub label
    g.font = 'bold 30px Arial, sans-serif';
    g.globalAlpha = 0.85;
    fitText(p.sub, cx, 356, 30, 'bold', 400, p.text);
    g.globalAlpha = 1;
    fitText('330 ml', cx, 396, 26, 'normal', 200, p.text);
    g.restore();
  }

  // fine vertical print texture so labels do not look flat
  g.globalAlpha = 0.05;
  for (let x = 0; x < W; x += 6) {
    g.fillStyle = x % 12 === 0 ? '#ffffff' : '#000000';
    g.fillRect(x, 0, 1, H);
  }
  g.globalAlpha = 1;

  const tex = new THREE.CanvasTexture(c);
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = renderer.capabilities.getMaxAnisotropy();
  tex.needsUpdate = true;
  return tex;
}

// ---------------------------------------------------------------------------
// Conveyor belt texture
// ---------------------------------------------------------------------------
function makeBeltTexture(renderer) {
  const S = 256;
  const c = document.createElement('canvas');
  c.width = S;
  c.height = S;
  const g = c.getContext('2d');

  g.fillStyle = '#1c1e22';
  g.fillRect(0, 0, S, S);

  // rubber grain
  for (let i = 0; i < 2600; i++) {
    const v = 22 + Math.random() * 20;
    g.fillStyle = `rgba(${v},${v + 2},${v + 5},0.55)`;
    g.fillRect(Math.random() * S, Math.random() * S, 1.5, 1.5);
  }

  // moulded seam (across the belt) that makes belt motion visible
  g.fillStyle = '#454b54';
  g.fillRect(0, 0, 6, S);
  g.fillStyle = 'rgba(255,255,255,0.10)';
  g.fillRect(6, 0, 2, S);

  const tex = new THREE.CanvasTexture(c);
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.wrapS = THREE.RepeatWrapping;
  tex.wrapT = THREE.RepeatWrapping;
  tex.anisotropy = renderer.capabilities.getMaxAnisotropy();
  tex.repeat.set(8 / TILE_WORLD, 1);
  return tex;
}

// ---------------------------------------------------------------------------
// Soda can model
// ---------------------------------------------------------------------------
const CAN_PROFILE = [
  [0.0300, 0.0000],
  [0.0334, 0.0040],
  [0.0334, 0.0840],
  [0.0330, 0.0920],
  [0.0310, 0.1000],
  [0.0294, 0.1060],
  [0.0294, 0.1100],
  [0.0308, 0.1130],
  [0.0308, 0.1165],
];

function makeCan(palette, renderer) {
  const group = new THREE.Group();

  const labelTex = makeLabelTexture(palette, renderer);
  const bodyMat = new THREE.MeshStandardMaterial({
    map: labelTex,
    roughness: 0.30,
    metalness: 0.32,
    envMapIntensity: 1.1,
  });
  const metalMat = new THREE.MeshStandardMaterial({
    color: 0xb7bec7,
    roughness: 0.36,
    metalness: 1.0,
    envMapIntensity: 0.85,
  });
  const darkMetalMat = new THREE.MeshStandardMaterial({
    color: 0x9aa2ab,
    roughness: 0.35,
    metalness: 1.0,
    envMapIntensity: 1.0,
  });

  const pts = CAN_PROFILE.map(([r, y]) => new THREE.Vector2(r, y));
  const body = new THREE.Mesh(new THREE.LatheGeometry(pts, 72), bodyMat);
  body.castShadow = true;
  body.receiveShadow = true;
  group.add(body);

  // lid
  const lid = new THREE.Mesh(new THREE.CircleGeometry(0.0296, 64), metalMat);
  lid.rotation.x = -Math.PI / 2;
  lid.position.y = 0.1145;
  lid.castShadow = false;
  lid.receiveShadow = true;
  group.add(lid);

  // raised centre boss of the lid
  const boss = new THREE.Mesh(new THREE.CircleGeometry(0.0248, 64), darkMetalMat);
  boss.rotation.x = -Math.PI / 2;
  boss.position.y = 0.1150;
  group.add(boss);

  // rim
  const rim = new THREE.Mesh(new THREE.TorusGeometry(0.0302, 0.0013, 10, 72), metalMat);
  rim.rotation.x = Math.PI / 2;
  rim.position.y = 0.1162;
  rim.castShadow = true;
  group.add(rim);

  // pull tab
  const tab = new THREE.Mesh(new THREE.BoxGeometry(0.0130, 0.0011, 0.0058), darkMetalMat);
  tab.position.set(0.0055, 0.1152, 0.0);
  tab.rotation.y = 0.35;
  tab.castShadow = false;
  group.add(tab);

  // base ring
  const ring = new THREE.Mesh(new THREE.TorusGeometry(0.0295, 0.0010, 8, 64), metalMat);
  ring.rotation.x = Math.PI / 2;
  ring.position.y = 0.0012;
  group.add(ring);

  group.userData.palette = palette;
  return group;
}

// ---------------------------------------------------------------------------
// Scene
// ---------------------------------------------------------------------------
function buildConveyor(scene, renderer) {
  // belt top surface
  const beltTex = makeBeltTexture(renderer);
  const beltMat = new THREE.MeshStandardMaterial({
    map: beltTex,
    roughness: 0.86,
    metalness: 0.05,
    envMapIntensity: 0.35,
  });
  const belt = new THREE.Mesh(new THREE.PlaneGeometry(8, BELT_WIDTH), beltMat);
  belt.rotation.x = -Math.PI / 2;
  belt.position.y = BELT_TOP;
  belt.receiveShadow = true;
  scene.add(belt);

  // belt slab (thickness under the top surface)
  const slabMat = new THREE.MeshStandardMaterial({ color: 0x14161a, roughness: 0.9, metalness: 0.15 });
  const slab = new THREE.Mesh(new THREE.BoxGeometry(8, 0.05, BELT_WIDTH), slabMat);
  slab.position.y = BELT_TOP - 0.026;
  slab.castShadow = true;
  scene.add(slab);

  // aluminium side plates + bright top cap so the belt edges read clearly
  const plateMat = new THREE.MeshStandardMaterial({ color: 0x8b949e, roughness: 0.38, metalness: 1.0 });
  const capMat = new THREE.MeshStandardMaterial({ color: 0xc4ccd4, roughness: 0.3, metalness: 1.0 });
  for (const z of [-1, 1]) {
    const plate = new THREE.Mesh(new THREE.BoxGeometry(8, 0.11, 0.016), plateMat);
    plate.position.set(0, BELT_TOP - 0.052, z * (BELT_WIDTH / 2 + 0.009));
    plate.castShadow = true;
    plate.receiveShadow = true;
    scene.add(plate);

    const cap = new THREE.Mesh(new THREE.BoxGeometry(8, 0.012, 0.028), capMat);
    cap.position.set(0, BELT_TOP - 0.004, z * (BELT_WIDTH / 2 + 0.009));
    cap.castShadow = true;
    scene.add(cap);

    // lower frame beam
    const beam = new THREE.Mesh(new THREE.BoxGeometry(8, 0.025, 0.025), plateMat);
    beam.position.set(0, BELT_TOP - 0.28, z * 0.13);
    beam.castShadow = true;
    scene.add(beam);
  }

  // legs
  for (const x of [-3.2, -1.1, 1.1, 3.2]) {
    for (const z of [-1, 1]) {
      const leg = new THREE.Mesh(new THREE.BoxGeometry(0.04, 0.38, 0.04), plateMat);
      leg.position.set(x, BELT_TOP - 0.29, z * 0.13);
      leg.castShadow = true;
      leg.receiveShadow = true;
      scene.add(leg);
    }
    const brace = new THREE.Mesh(new THREE.BoxGeometry(0.025, 0.025, 0.28), plateMat);
    brace.position.set(x, -0.36, 0);
    brace.castShadow = true;
    scene.add(brace);
  }

  // rollers at both ends (mostly decorative)
  const rollerMat = new THREE.MeshStandardMaterial({ color: 0x8c949c, roughness: 0.4, metalness: 1.0 });
  for (const x of [-4.0, 4.0]) {
    const roller = new THREE.Mesh(new THREE.CylinderGeometry(0.035, 0.035, BELT_WIDTH, 32), rollerMat);
    roller.rotation.x = Math.PI / 2;
    roller.position.set(x, BELT_TOP - 0.03, 0);
    roller.castShadow = true;
    scene.add(roller);
  }

  return { beltTex };
}

function buildStudio(scene, renderer) {
  // concrete floor with procedural grain
  const fc = document.createElement('canvas');
  fc.width = 256;
  fc.height = 256;
  const fg = fc.getContext('2d');
  fg.fillStyle = '#3a3f46';
  fg.fillRect(0, 0, 256, 256);
  for (let i = 0; i < 4000; i++) {
    const v = 42 + Math.random() * 26;
    fg.fillStyle = `rgba(${v},${v + 2},${v + 5},0.5)`;
    fg.fillRect(Math.random() * 256, Math.random() * 256, 2, 2);
  }
  const floorTex = new THREE.CanvasTexture(fc);
  floorTex.colorSpace = THREE.SRGBColorSpace;
  floorTex.wrapS = floorTex.wrapT = THREE.RepeatWrapping;
  floorTex.repeat.set(18, 18);
  floorTex.anisotropy = renderer.capabilities.getMaxAnisotropy();

  const floorMat = new THREE.MeshStandardMaterial({ map: floorTex, color: 0x8b9199, roughness: 0.92, metalness: 0.05 });
  const floor = new THREE.Mesh(new THREE.PlaneGeometry(30, 30), floorMat);
  floor.rotation.x = -Math.PI / 2;
  floor.position.y = -0.45;
  floor.receiveShadow = true;
  scene.add(floor);

  const wallMat = new THREE.MeshStandardMaterial({ color: 0x2a2f37, roughness: 0.95, metalness: 0.0 });
  const wall = new THREE.Mesh(new THREE.PlaneGeometry(30, 8), wallMat);
  wall.position.set(0, 2.2, -1.8);
  wall.receiveShadow = true;
  scene.add(wall);
}

// Procedural studio environment: bright ceiling + two softboxes -> believable
// brushed-aluminium reflections on the cans, no HDR file needed.
function makeStudioEnvironment(renderer) {
  const c = document.createElement('canvas');
  c.width = 1024;
  c.height = 512;
  const g = c.getContext('2d');

  const grad = g.createLinearGradient(0, 0, 0, 512);
  grad.addColorStop(0.0, '#ffffff');
  grad.addColorStop(0.28, '#c9d6e6');
  grad.addColorStop(0.5, '#5c6672');
  grad.addColorStop(0.52, '#2b3037');
  grad.addColorStop(1.0, '#101215');
  g.fillStyle = grad;
  g.fillRect(0, 0, 1024, 512);

  // softbox 1
  g.fillStyle = 'rgba(255,255,255,0.95)';
  g.fillRect(90, 40, 250, 100);
  // softbox 2
  g.fillRect(660, 70, 210, 80);
  // warm bounce
  const warm = g.createLinearGradient(300, 250, 720, 400);
  warm.addColorStop(0, 'rgba(255,190,120,0.28)');
  warm.addColorStop(1, 'rgba(255,150,80,0)');
  g.fillStyle = warm;
  g.fillRect(0, 200, 1024, 220);

  const tex = new THREE.CanvasTexture(c);
  tex.mapping = THREE.EquirectangularReflectionMapping;
  tex.colorSpace = THREE.SRGBColorSpace;

  const pmrem = new THREE.PMREMGenerator(renderer);
  const rt = pmrem.fromEquirectangular(tex);
  tex.dispose();
  return rt.texture;
}

// ---------------------------------------------------------------------------
// Public API
// ---------------------------------------------------------------------------
export async function init(canvas) {
  const renderer = new THREE.WebGLRenderer({
    canvas,
    antialias: true,
    preserveDrawingBuffer: true,
    alpha: false,
  });
  renderer.setPixelRatio(1);
  renderer.setSize(WIDTH, HEIGHT, false);
  renderer.outputColorSpace = THREE.SRGBColorSpace;
  renderer.toneMapping = THREE.ACESFilmicToneMapping;
  renderer.toneMappingExposure = 1.15;
  renderer.shadowMap.enabled = true;
  renderer.shadowMap.type = THREE.PCFShadowMap;

  const scene = new THREE.Scene();
  scene.background = new THREE.Color(0x20242a);
  scene.fog = new THREE.Fog(0x20242a, 1.6, 4.8);

  const pmrem = new THREE.PMREMGenerator(renderer);
  scene.environment = makeStudioEnvironment(renderer);
  scene.environmentIntensity = 0.9;

  buildStudio(scene, renderer);
  const { beltTex } = buildConveyor(scene, renderer);

  // lighting
  const hemi = new THREE.HemisphereLight(0xdfe8ff, 0x24262b, 0.6);
  scene.add(hemi);

  const key = new THREE.DirectionalLight(0xfff4e2, 2.9);
  key.position.set(1.2, 2.6, 1.4);
  key.castShadow = true;
  key.shadow.mapSize.set(2048, 2048);
  key.shadow.camera.near = 0.2;
  key.shadow.camera.far = 7;
  key.shadow.camera.left = -1.6;
  key.shadow.camera.right = 1.6;
  key.shadow.camera.top = 1.6;
  key.shadow.camera.bottom = -1.6;
  key.shadow.bias = -0.0005;
  key.shadow.normalBias = 0.002;
  scene.add(key);

  const rim = new THREE.DirectionalLight(0x99c2ff, 1.7);
  rim.position.set(-1.8, 1.2, -1.4);
  scene.add(rim);

  const fill = new THREE.DirectionalLight(0xffffff, 1.35);
  fill.position.set(0.6, 0.9, 2.0);
  scene.add(fill);

  const fill2 = new THREE.DirectionalLight(0xffe2c4, 0.5);
  fill2.position.set(-1.2, 0.6, 1.2);
  scene.add(fill2);

  // camera
  const camera = new THREE.PerspectiveCamera(30, WIDTH / HEIGHT, 0.01, 100);
  camera.position.set(-0.06, 0.56, 0.88);
  camera.lookAt(0.02, 0.0, 0);

  // cans
  const cans = [];
  let x = -WRAP / 2;
  for (let i = 0; i < PALETTES.length; i++) {
    const can = makeCan(PALETTES[i], renderer);
    can.userData.x0 = x;
    can.userData.z0 = Z_OFFSETS[i];
    can.userData.yaw0 = YAW_OFFSETS[i];
    scene.add(can);
    cans.push(can);
    x += SLOT_GAPS[i];
  }

  const wrapX = (v) => ((v + WRAP / 2) % WRAP + WRAP) % WRAP - WRAP / 2;

  function renderAt(t) {
    const dist = SPEED * t;
    for (const can of cans) {
      can.position.set(wrapX(can.userData.x0 + dist), BELT_TOP, can.userData.z0);
      can.rotation.y = can.userData.yaw0; // fixed orientation -> seamless loop
    }
    beltTex.offset.x = -(dist / TILE_WORLD);
    renderer.render(scene, camera);
  }

  // Ground-truth 2D boxes of visible cans (pixel coordinates) - handy for checks
  function computeBoxes() {
    camera.updateMatrixWorld(true);
    const box = new THREE.Box3();
    const v = new THREE.Vector3();
    const out = [];
    for (const can of cans) {
      if (!can.visible) continue;
      can.updateMatrixWorld(true);
      box.setFromObject(can);
      let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
      for (let i = 0; i < 8; i++) {
        v.set(
          i & 1 ? box.max.x : box.min.x,
          i & 2 ? box.max.y : box.min.y,
          i & 4 ? box.max.z : box.min.z
        ).project(camera);
        const px = (v.x * 0.5 + 0.5) * WIDTH;
        const py = (-v.y * 0.5 + 0.5) * HEIGHT;
        minX = Math.min(minX, px); maxX = Math.max(maxX, px);
        minY = Math.min(minY, py); maxY = Math.max(maxY, py);
      }
      if (maxX < 0 || minX > WIDTH || maxY < 0 || minY > HEIGHT) continue;
      out.push({
        name: can.userData.palette.name,
        x1: Math.round(Math.max(0, minX)),
        y1: Math.round(Math.max(0, minY)),
        x2: Math.round(Math.min(WIDTH, maxX)),
        y2: Math.round(Math.min(HEIGHT, maxY)),
      });
    }
    return out;
  }

  function truth(t) {
    const dist = SPEED * t;
    for (const can of cans) {
      can.position.set(wrapX(can.userData.x0 + dist), BELT_TOP, can.userData.z0);
      can.rotation.y = can.userData.yaw0;
    }
    return computeBoxes();
  }

  // Synthetic dataset mode (used to fine-tune the YOLO model on this exact scene):
  // random camera, lighting, exposure, can placement and orientation.
  function datasetFrame(seed) {
    const rnd = mulberry32((seed >>> 0) + 1);

    const camX = (rnd() - 0.5) * 0.46;
    const camY = 0.40 + rnd() * 0.42;
    const camZ = 0.66 + rnd() * 0.56;
    camera.position.set(camX, camY, camZ);
    camera.fov = 27 + rnd() * 14;
    camera.updateProjectionMatrix();
    camera.lookAt(camX * 0.2 + (rnd() - 0.5) * 0.14, rnd() * 0.10 - 0.04, (rnd() - 0.5) * 0.14);

    renderer.toneMappingExposure = 0.85 + rnd() * 0.55;
    key.intensity = 1.7 + rnd() * 2.1;
    rim.intensity = 0.6 + rnd() * 1.7;
    hemi.intensity = 0.3 + rnd() * 0.7;
    scene.environmentIntensity = 0.55 + rnd() * 0.75;

    beltTex.offset.x = rnd() * 8;

    const phase = rnd() * WRAP;
    for (let i = 0; i < cans.length; i++) {
      const can = cans[i];
      can.visible = rnd() > 0.12;
      const x = wrapX(can.userData.x0 + phase + (rnd() - 0.5) * 0.16);
      const z = THREE.MathUtils.clamp(can.userData.z0 + (rnd() - 0.5) * 0.11, -0.112, 0.112);
      can.position.set(x, BELT_TOP, z);
      can.rotation.y = rnd() * Math.PI * 2;
    }

    renderer.render(scene, camera);
    return computeBoxes();
  }


  async function exportCanGLB() {
    // export a single can with a baked label texture
    const can = makeCan(PALETTES[0], renderer);
    const exporter = new GLTFExporter();
    const buffer = await new Promise((resolve, reject) => {
      exporter.parse(can, resolve, reject, { binary: true });
    });
    return arrayBufferToBase64(buffer);
  }

  renderAt(0);
  return {
    canvas,
    fps: FPS,
    duration: DURATION,
    frames: FRAMES,
    renderAt,
    truth,
    datasetFrame,
    exportCanGLB,
  };
}

// Small deterministic PRNG so dataset generation is reproducible from a seed index.
function mulberry32(a) {
  return function () {
    a |= 0;
    a = (a + 0x6d2b79f5) | 0;
    let t = Math.imul(a ^ (a >>> 15), 1 | a);
    t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

function arrayBufferToBase64(buffer) {
  const bytes = new Uint8Array(buffer);
  let binary = '';
  const chunk = 0x8000;
  for (let i = 0; i < bytes.length; i += chunk) {
    binary += String.fromCharCode.apply(null, bytes.subarray(i, i + chunk));
  }
  return btoa(binary);
}
