import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';

export const WIDTH = 640;
export const HEIGHT = 640;

function makeStudioEnvironment(renderer) {
  const c = document.createElement('canvas');
  c.width = 1024; c.height = 512;
  const g = c.getContext('2d');
  const grad = g.createLinearGradient(0, 0, 0, 512);
  grad.addColorStop(0.0, '#ffffff');
  grad.addColorStop(0.28, '#c9d6e6');
  grad.addColorStop(0.5, '#5c6672');
  grad.addColorStop(0.52, '#2b3037');
  grad.addColorStop(1.0, '#101215');
  g.fillStyle = grad; g.fillRect(0, 0, 1024, 512);
  g.fillStyle = 'rgba(255,255,255,0.95)';
  g.fillRect(90, 40, 250, 100);
  g.fillRect(660, 70, 210, 80);
  const warm = g.createLinearGradient(300, 250, 720, 400);
  warm.addColorStop(0, 'rgba(255,190,120,0.28)');
  warm.addColorStop(1, 'rgba(255,150,80,0)');
  g.fillStyle = warm; g.fillRect(0, 200, 1024, 220);
  const tex = new THREE.CanvasTexture(c);
  tex.mapping = THREE.EquirectangularReflectionMapping;
  tex.colorSpace = THREE.SRGBColorSpace;
  const pmrem = new THREE.PMREMGenerator(renderer);
  const rt = pmrem.fromEquirectangular(tex);
  tex.dispose();
  pmrem.dispose();
  return rt.texture;
}

function loadGLB(url) {
  return new Promise((resolve, reject) => {
    const loader = new GLTFLoader();
    loader.load(url, (gltf) => resolve(gltf.scene), undefined, reject);
  });
}

function normalizeModel(obj, targetMaxDim = 1.0) {
  const wrapper = new THREE.Group();
  const clone = obj.clone(true);
  clone.traverse((o) => {
    if (o.isMesh) {
      o.castShadow = true;
      o.receiveShadow = true;
    }
  });
  wrapper.add(clone);
  wrapper.updateMatrixWorld(true);
  const box = new THREE.Box3().setFromObject(wrapper);
  const size = new THREE.Vector3();
  const center = new THREE.Vector3();
  box.getSize(size);
  box.getCenter(center);
  const maxDim = Math.max(size.x, size.y, size.z, 1e-6);
  const scale = targetMaxDim / maxDim;
  clone.scale.multiplyScalar(scale);
  clone.position.set(-center.x * scale, -box.min.y * scale, -center.z * scale);
  wrapper.updateMatrixWorld(true);
  return wrapper;
}

export async function init(canvas, opts = {}) {
  const width = opts.width || WIDTH;
  const height = opts.height || HEIGHT;
  const renderer = new THREE.WebGLRenderer({
    canvas,
    antialias: true,
    preserveDrawingBuffer: true,
    alpha: false,
  });
  renderer.setPixelRatio(1);
  renderer.setSize(width, height, false);
  renderer.outputColorSpace = THREE.SRGBColorSpace;
  renderer.toneMapping = THREE.ACESFilmicToneMapping;
  renderer.toneMappingExposure = 1.1;
  renderer.shadowMap.enabled = true;
  renderer.shadowMap.type = THREE.PCFShadowMap;

  const scene = new THREE.Scene();
  scene.environment = makeStudioEnvironment(renderer);
  scene.environmentIntensity = 0.9;

  // Studio floor & wall for single-part shots
  const floorMat = new THREE.MeshStandardMaterial({ color: 0x6f7680, roughness: 0.85, metalness: 0.05 });
  const floor = new THREE.Mesh(new THREE.PlaneGeometry(20, 20), floorMat);
  floor.rotation.x = -Math.PI / 2;
  floor.position.y = -0.001;
  floor.receiveShadow = true;
  scene.add(floor);

  const wallMat = new THREE.MeshStandardMaterial({ color: 0x2a2f36, roughness: 0.95 });
  const wall = new THREE.Mesh(new THREE.PlaneGeometry(20, 12), wallMat);
  wall.position.set(0, 4, -4.0);
  wall.receiveShadow = true;
  scene.add(wall);

  const hemi = new THREE.HemisphereLight(0xdfe8ff, 0x2a2d33, 0.8);
  scene.add(hemi);

  const key = new THREE.DirectionalLight(0xfff4e2, 2.5);
  key.position.set(2.0, 3.8, 2.2);
  key.castShadow = true;
  key.shadow.mapSize.set(2048, 2048);
  key.shadow.camera.near = 0.1;
  key.shadow.camera.far = 14;
  key.shadow.camera.left = -2.2;
  key.shadow.camera.right = 2.2;
  key.shadow.camera.top = 2.2;
  key.shadow.camera.bottom = -2.2;
  scene.add(key);

  const rim = new THREE.DirectionalLight(0x99c2ff, 1.4);
  rim.position.set(-2.5, 1.8, -2.0);
  scene.add(rim);

  const fill = new THREE.DirectionalLight(0xffffff, 1.2);
  fill.position.set(0.8, 1.2, 3.0);
  scene.add(fill);

  const camera = new THREE.PerspectiveCamera(35, width / height, 0.01, 100);
  const singleRoot = new THREE.Group();
  scene.add(singleRoot);

  const modelCache = new Map(); // url -> { raw, size, maxDim }
  let currentSingle = null;
  let currentSingleMeta = null;
  let conveyor = null;

  async function preloadModels(models) {
    const info = [];
    for (const m of models) {
      if (!modelCache.has(m.url)) {
        const raw = await loadGLB(m.url);
        const box = new THREE.Box3().setFromObject(raw);
        const size = new THREE.Vector3();
        box.getSize(size);
        modelCache.set(m.url, { raw, size, name: m.name, classId: m.classId });
      }
      const entry = modelCache.get(m.url);
      info.push({
        classId: m.classId,
        name: m.name,
        size: [
          +entry.size.x.toFixed(4),
          +entry.size.y.toFixed(4),
          +entry.size.z.toFixed(4),
        ],
      });
    }
    return info;
  }

  function clearSingle() {
    if (currentSingle) {
      singleRoot.remove(currentSingle);
      currentSingle = null;
      currentSingleMeta = null;
    }
  }

  function clearConveyor() {
    if (conveyor) {
      scene.remove(conveyor.group);
      conveyor.beltTex?.dispose?.();
      conveyor.floorTex?.dispose?.();
      conveyor = null;
    }
  }

  function makeBeltTexture() {
    const S = 256;
    const c = document.createElement('canvas');
    c.width = S; c.height = S;
    const g = c.getContext('2d');
    g.fillStyle = '#1c1e22';
    g.fillRect(0, 0, S, S);
    for (let i = 0; i < 2400; i++) {
      const v = 24 + Math.random() * 22;
      g.fillStyle = `rgba(${v},${v + 2},${v + 5},0.55)`;
      g.fillRect(Math.random() * S, Math.random() * S, 1.5, 1.5);
    }
    g.fillStyle = '#454b54';
    g.fillRect(0, 0, 6, S);
    g.fillStyle = 'rgba(255,255,255,0.10)';
    g.fillRect(6, 0, 2, S);
    const tex = new THREE.CanvasTexture(c);
    tex.colorSpace = THREE.SRGBColorSpace;
    tex.wrapS = tex.wrapT = THREE.RepeatWrapping;
    tex.anisotropy = renderer.capabilities.getMaxAnisotropy();
    return tex;
  }

  function renderSingle(cfg) {
    clearConveyor();
    clearSingle();
    floor.visible = true;
    wall.visible = true;
    scene.fog = null;

    const entry = modelCache.get(cfg.url);
    if (!entry) throw new Error(`Model not preloaded: ${cfg.url}`);

    renderer.toneMappingExposure = cfg.exposure ?? 1.1;
    const l = cfg.light ?? 1.0;
    hemi.intensity = 0.8 * l;
    key.intensity = 2.5 * l;
    rim.intensity = 1.4 * l;
    fill.intensity = 1.2 * l;

    scene.background = new THREE.Color(cfg.bg || '#2a2f36');
    floorMat.color.set(cfg.floorColor || '#6f7680');
    wallMat.color.set(cfg.wallColor || cfg.bg || '#2a2f36');

    const obj = normalizeModel(entry.raw, cfg.targetDim ?? 1.0);
    singleRoot.rotation.set(
      THREE.MathUtils.degToRad(cfg.pitchDeg ?? 20),
      THREE.MathUtils.degToRad(cfg.yawDeg ?? 0),
      THREE.MathUtils.degToRad(cfg.rollDeg ?? 0),
    );
    singleRoot.position.set(0, 0, 0);
    singleRoot.add(obj);
    singleRoot.updateMatrixWorld(true);

    const box = new THREE.Box3().setFromObject(singleRoot);
    singleRoot.position.y -= box.min.y;
    singleRoot.updateMatrixWorld(true);

    const box2 = new THREE.Box3().setFromObject(singleRoot);
    const center = new THREE.Vector3();
    const size = new THREE.Vector3();
    box2.getCenter(center);
    box2.getSize(size);
    const maxDim = Math.max(size.x, size.y, size.z, 0.01);

    const fov = cfg.fov ?? 35;
    camera.fov = fov;
    camera.updateProjectionMatrix();

    const halfFov = THREE.MathUtils.degToRad(fov / 2);
    const fitDist = (maxDim / 2) / Math.tan(halfFov);
    const dist = fitDist * (cfg.distFactor ?? 1.65);

    const elev = THREE.MathUtils.degToRad(cfg.camElevDeg ?? 22);
    const azim = THREE.MathUtils.degToRad(cfg.camAzimDeg ?? 18);
    const target = new THREE.Vector3(
      center.x + (cfg.offsetX ?? 0) * maxDim,
      center.y + (cfg.offsetY ?? 0) * maxDim,
      center.z,
    );
    camera.position.set(
      target.x + Math.sin(azim) * Math.cos(elev) * dist,
      Math.max(0.08, target.y + Math.sin(elev) * dist),
      target.z + Math.cos(azim) * Math.cos(elev) * dist,
    );
    camera.lookAt(target);
    camera.updateMatrixWorld(true);

    currentSingle = obj;
    currentSingleMeta = { classId: cfg.classId, name: cfg.name };
    renderer.render(scene, camera);
  }

  function renderConveyor(cfg) {
    clearSingle();
    clearConveyor();
    floor.visible = false;
    wall.visible = false;

    const group = new THREE.Group();
    scene.add(group);
    scene.background = new THREE.Color(cfg.bg || '#20242a');
    scene.fog = new THREE.Fog(cfg.bg || '#20242a', 2.4, 6.5);
    renderer.toneMappingExposure = cfg.exposure ?? 1.15;

    const l = cfg.light ?? 1.0;
    hemi.intensity = 0.7 * l;
    key.intensity = 2.8 * l;
    rim.intensity = 1.6 * l;
    fill.intensity = 1.3 * l;

    // Industrial floor
    const fc = document.createElement('canvas');
    fc.width = 256; fc.height = 256;
    const fg = fc.getContext('2d');
    fg.fillStyle = cfg.floorColor || '#3a3f46';
    fg.fillRect(0, 0, 256, 256);
    for (let i = 0; i < 3000; i++) {
      const v = 42 + Math.random() * 28;
      fg.fillStyle = `rgba(${v},${v + 2},${v + 5},0.5)`;
      fg.fillRect(Math.random() * 256, Math.random() * 256, 2, 2);
    }
    const floorTex = new THREE.CanvasTexture(fc);
    floorTex.colorSpace = THREE.SRGBColorSpace;
    floorTex.wrapS = floorTex.wrapT = THREE.RepeatWrapping;
    floorTex.repeat.set(18, 18);
    const floor2 = new THREE.Mesh(
      new THREE.PlaneGeometry(30, 30),
      new THREE.MeshStandardMaterial({ map: floorTex, color: 0x8b9199, roughness: 0.92, metalness: 0.05 }),
    );
    floor2.rotation.x = -Math.PI / 2;
    floor2.position.y = -0.45;
    floor2.receiveShadow = true;
    group.add(floor2);

    const wall2 = new THREE.Mesh(
      new THREE.PlaneGeometry(30, 8),
      new THREE.MeshStandardMaterial({ color: cfg.wallColor || '#22262c', roughness: 0.95 }),
    );
    wall2.position.set(0, 2.2, -2.8);
    group.add(wall2);

    // Belt
    const BELT_TOP = 0.012;
    const BELT_WIDTH = 0.56;
    const TILE_WORLD = 0.35;
    const beltTex = makeBeltTexture();
    beltTex.repeat.set(8 / TILE_WORLD, 1);
    beltTex.offset.x = cfg.beltOffset ?? 0;

    const belt = new THREE.Mesh(
      new THREE.PlaneGeometry(8, BELT_WIDTH),
      new THREE.MeshStandardMaterial({
        map: beltTex,
        color: cfg.beltTint || '#ffffff',
        roughness: 0.86,
        metalness: 0.05,
        envMapIntensity: 0.35,
      }),
    );
    belt.rotation.x = -Math.PI / 2;
    belt.position.y = BELT_TOP;
    belt.receiveShadow = true;
    group.add(belt);

    const slab = new THREE.Mesh(
      new THREE.BoxGeometry(8, 0.05, BELT_WIDTH),
      new THREE.MeshStandardMaterial({ color: 0x14161a, roughness: 0.9, metalness: 0.15 }),
    );
    slab.position.y = BELT_TOP - 0.026;
    group.add(slab);

    const plateMat = new THREE.MeshStandardMaterial({ color: 0x8b949e, roughness: 0.38, metalness: 1.0 });
    const capMat = new THREE.MeshStandardMaterial({ color: 0xc4ccd4, roughness: 0.3, metalness: 1.0 });
    for (const z of [-1, 1]) {
      const plate = new THREE.Mesh(new THREE.BoxGeometry(8, 0.11, 0.016), plateMat);
      plate.position.set(0, BELT_TOP - 0.052, z * (BELT_WIDTH / 2 + 0.009));
      plate.receiveShadow = true;
      group.add(plate);
      const cap = new THREE.Mesh(new THREE.BoxGeometry(8, 0.012, 0.028), capMat);
      cap.position.set(0, BELT_TOP - 0.004, z * (BELT_WIDTH / 2 + 0.009));
      group.add(cap);
      const beam = new THREE.Mesh(new THREE.BoxGeometry(8, 0.025, 0.025), plateMat);
      beam.position.set(0, BELT_TOP - 0.28, z * (BELT_WIDTH / 2 - 0.02));
      group.add(beam);
    }

    // Place moto parts on the belt
    const items = [];
    for (const p of cfg.items) {
      const entry = modelCache.get(p.url);
      if (!entry) continue;
      const obj = normalizeModel(entry.raw, p.scale ?? 0.25);
      obj.rotation.set(
        THREE.MathUtils.degToRad(p.pitchDeg ?? 0),
        THREE.MathUtils.degToRad(p.yawDeg ?? 0),
        THREE.MathUtils.degToRad(p.rollDeg ?? 0),
      );
      obj.position.set(p.x ?? 0, BELT_TOP, p.z ?? 0);
      group.add(obj);
      obj.updateMatrixWorld(true);
      const b = new THREE.Box3().setFromObject(obj);
      obj.position.y += BELT_TOP - b.min.y;
      obj.updateMatrixWorld(true);
      obj.userData.classId = p.classId;
      obj.userData.name = p.name;
      items.push(obj);
    }

    camera.fov = cfg.fov ?? 34;
    camera.updateProjectionMatrix();
    camera.position.set(cfg.camX ?? 0, cfg.camY ?? 0.85, cfg.camZ ?? 1.15);
    camera.lookAt(cfg.lookX ?? 0, cfg.lookY ?? 0.04, cfg.lookZ ?? 0);
    camera.updateMatrixWorld(true);

    conveyor = { group, items, beltTex, floorTex };
    renderer.render(scene, camera);
  }

  function projectBox(object3d) {
    const box = new THREE.Box3().setFromObject(object3d);
    const v = new THREE.Vector3();
    let minX = Infinity, minY = Infinity, maxX = -Infinity, maxY = -Infinity;
    const corners = [
      [box.min.x, box.min.y, box.min.z], [box.max.x, box.min.y, box.min.z],
      [box.min.x, box.max.y, box.min.z], [box.max.x, box.max.y, box.min.z],
      [box.min.x, box.min.y, box.max.z], [box.max.x, box.min.y, box.max.z],
      [box.min.x, box.max.y, box.max.z], [box.max.x, box.max.y, box.max.z],
    ];
    let inFront = 0;
    for (const [x, y, z] of corners) {
      v.set(x, y, z).project(camera);
      if (v.z >= -1 && v.z <= 1) inFront++;
      const px = (v.x * 0.5 + 0.5) * width;
      const py = (-v.y * 0.5 + 0.5) * height;
      if (px < minX) minX = px;
      if (px > maxX) maxX = px;
      if (py < minY) minY = py;
      if (py > maxY) maxY = py;
    }
    if (inFront === 0) return null;
    const rawMinX = minX, rawMaxX = maxX, rawMinY = minY, rawMaxY = maxY;
    minX = Math.max(0, Math.min(width, minX));
    maxX = Math.max(0, Math.min(width, maxX));
    minY = Math.max(0, Math.min(height, minY));
    maxY = Math.max(0, Math.min(height, maxY));
    const bw = maxX - minX, bh = maxY - minY;
    if (bw < 4 || bh < 4) return null;
    const rawW = rawMaxX - rawMinX, rawH = rawMaxY - rawMinY;
    const visibleRatio = (bw * bh) / Math.max(1, rawW * rawH);
    if (visibleRatio < 0.25) return null;
    return {
      x1: minX, y1: minY, x2: maxX, y2: maxY,
      yolo: {
        cx: (minX + maxX) / 2 / width,
        cy: (minY + maxY) / 2 / height,
        w: bw / width,
        h: bh / height,
      },
      visibleRatio,
    };
  }

  function getBoxes() {
    if (conveyor) {
      const out = [];
      for (const item of conveyor.items) {
        const b = projectBox(item);
        if (b) out.push({ classId: item.userData.classId, name: item.userData.name, ...b });
      }
      return out;
    }
    if (currentSingle && currentSingleMeta) {
      const b = projectBox(currentSingle);
      if (!b) return [];
      return [{ classId: currentSingleMeta.classId, name: currentSingleMeta.name, ...b }];
    }
    return [];
  }

  function snapshotDataUrl() {
    return canvas.toDataURL('image/png').split(',')[1];
  }

  return { renderer, scene, camera, preloadModels, renderSingle, renderConveyor, getBoxes, snapshotDataUrl, width, height };
}
