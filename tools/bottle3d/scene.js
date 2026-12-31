// 3D conveyor belt scene for assets/models/rounded-bottle.glb.
// Used by both render_dataset.mjs (200 synthetic YOLO images) and render_video.mjs (demo video).
import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';

const MODEL_URL = '/assets/models/rounded-bottle.glb';

function mulberry32(seed) {
  let a = seed >>> 0;
  return () => {
    let t = (a += 0x6d2b79f5);
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

function makeStudioEnvironment(renderer) {
  const c = document.createElement('canvas');
  c.width = 1024;
  c.height = 512;
  const g = c.getContext('2d');
  const grad = g.createLinearGradient(0, 0, 0, 512);
  grad.addColorStop(0.0, '#ffffff');
  grad.addColorStop(0.25, '#dce8f6');
  grad.addColorStop(0.48, '#7a8899');
  grad.addColorStop(0.52, '#3a4048');
  grad.addColorStop(1.0, '#181c22');
  g.fillStyle = grad;
  g.fillRect(0, 0, 1024, 512);
  // Overhead softbox panels for crisp glass reflections.
  g.fillStyle = 'rgba(255,255,255,0.96)';
  g.fillRect(100, 36, 260, 88);
  g.fillRect(540, 28, 300, 94);
  g.fillStyle = 'rgba(255,244,225,0.75)';
  g.fillRect(340, 150, 210, 52);
  const tex = new THREE.CanvasTexture(c);
  tex.mapping = THREE.EquirectangularReflectionMapping;
  tex.colorSpace = THREE.SRGBColorSpace;
  const pmrem = new THREE.PMREMGenerator(renderer);
  const rt = pmrem.fromEquirectangular(tex);
  tex.dispose();
  pmrem.dispose();
  return rt.texture;
}

function makeBeltTexture(variant = 'dark') {
  const c = document.createElement('canvas');
  c.width = 512;
  c.height = 512;
  const g = c.getContext('2d');
  const rng = mulberry32(variant === 'slate' ? 102 : variant === 'green' ? 303 : 202);

  if (variant === 'slate') {
    g.fillStyle = '#38414e';
  } else if (variant === 'green') {
    g.fillStyle = '#254a42';
  } else if (variant === 'wood') {
    g.fillStyle = '#b7ab98';
  } else {
    g.fillStyle = '#23272e';
  }
  g.fillRect(0, 0, 512, 512);

  if (variant === 'wood') {
    // Light desk wood grain matching real photos.
    for (let y = 0; y < 512; y += 2) {
      const shade = Math.floor((rng() - 0.5) * 26);
      g.fillStyle = `rgba(${165 + shade}, ${152 + shade}, ${134 + shade}, 0.55)`;
      g.fillRect(0, y, 512, 1 + Math.floor(rng() * 2));
    }
    for (let i = 0; i < 65; i++) {
      g.fillStyle = `rgba(92, 82, 68, ${0.08 + rng() * 0.14})`;
      g.fillRect(rng() * 512, rng() * 512, 40 + rng() * 140, 1.5);
    }
  } else {
    // Subtle rubber belt weave and cleats.
    const cleatColor = variant === 'green' ? 'rgba(18,38,34,0.65)' : 'rgba(10,12,16,0.55)';
    const hiColor = 'rgba(255,255,255,0.045)';
    for (let x = 0; x < 512; x += 64) {
      g.fillStyle = cleatColor;
      g.fillRect(x, 0, 4, 512);
      g.fillStyle = hiColor;
      g.fillRect(x + 4, 0, 3, 512);
    }
    // Fine grain.
    for (let i = 0; i < 3200; i++) {
      const v = rng() > 0.5 ? 255 : 0;
      g.fillStyle = `rgba(${v},${v},${v},${0.018 + rng() * 0.032})`;
      g.fillRect(rng() * 512, rng() * 512, 2 + rng() * 3, 2);
    }
    // Longitudinal wear tracks.
    g.fillStyle = 'rgba(255,255,255,0.025)';
    g.fillRect(0, 120, 512, 90);
    g.fillRect(0, 300, 512, 90);
  }

  const tex = new THREE.CanvasTexture(c);
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.wrapS = THREE.RepeatWrapping;
  tex.wrapT = THREE.RepeatWrapping;
  tex.repeat.set(variant === 'wood' ? 3 : 6, variant === 'wood' ? 2 : 1.5);
  tex.anisotropy = 4;
  return tex;
}

function makeFloorTexture() {
  const c = document.createElement('canvas');
  c.width = 512;
  c.height = 512;
  const g = c.getContext('2d');
  g.fillStyle = '#4f5660';
  g.fillRect(0, 0, 512, 512);
  g.strokeStyle = 'rgba(30,34,40,0.28)';
  g.lineWidth = 3;
  for (let i = 0; i <= 512; i += 128) {
    g.beginPath();
    g.moveTo(i, 0);
    g.lineTo(i, 512);
    g.stroke();
    g.beginPath();
    g.moveTo(0, i);
    g.lineTo(512, i);
    g.stroke();
  }
  const tex = new THREE.CanvasTexture(c);
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.wrapS = THREE.RepeatWrapping;
  tex.wrapT = THREE.RepeatWrapping;
  tex.repeat.set(6, 6);
  return tex;
}

function loadGLB(url) {
  return new Promise((resolve, reject) => {
    const loader = new GLTFLoader();
    loader.load(url, (gltf) => resolve(gltf.scene), undefined, reject);
  });
}

function buildBottlePrototype(gltfScene) {
  const proto = new THREE.Group();
  const root = gltfScene.clone(true);

  // Enhance materials so clear glass reads cleanly on dark rubber AND wood desks.
  root.traverse((o) => {
    if (!o.isMesh) return;
    o.castShadow = true;
    o.receiveShadow = true;
    const mat = o.material;
    if (!mat) return;
    const name = (mat.name || '').toLowerCase();
    if (name.includes('glass') || name.includes('clear')) {
      o.material = new THREE.MeshPhysicalMaterial({
        color: new THREE.Color(0xdaf0fa),
        metalness: 0.08,
        roughness: 0.09,
        transparent: true,
        opacity: 0.56,
        envMapIntensity: 1.85,
        clearcoat: 1.0,
        clearcoatRoughness: 0.05,
        reflectivity: 1.0,
        depthWrite: true,
      });
    } else if (name.includes('blue') || name.includes('satin')) {
      o.material = new THREE.MeshStandardMaterial({
        color: new THREE.Color(0x1e439c),
        metalness: 0.25,
        roughness: 0.34,
        envMapIntensity: 1.15,
      });
    } else if (name.includes('letter') || name.includes('print')) {
      mat.transparent = true;
      mat.depthWrite = false;
      mat.roughness = 0.25;
      mat.needsUpdate = true;
    }
  });

  // Ensure the bottle lies FLAT on the XZ plane (thin axis along Y).
  // Measure raw GLB bounds first in case the file already has a Y-up root rotation.
  const rawBox = new THREE.Box3().setFromObject(root);
  const rawSize = new THREE.Vector3();
  rawBox.getSize(rawSize);
  if (rawSize.z <= rawSize.y && rawSize.z <= rawSize.x) {
    root.rotation.x = -Math.PI / 2;
  } else if (rawSize.x <= rawSize.y && rawSize.x <= rawSize.z) {
    root.rotation.z = Math.PI / 2;
  }
  proto.add(root);
  proto.updateMatrixWorld(true);

  const box = new THREE.Box3().setFromObject(proto);
  const size = new THREE.Vector3();
  const center = new THREE.Vector3();
  box.getSize(size);
  box.getCenter(center);
  // Target bottle max horizontal span ~ 0.90 units on a 3.2-wide conveyor belt.
  const targetSpan = 0.90;
  const maxHoriz = Math.max(size.x, size.z, 1e-6);
  const s = targetSpan / maxHoriz;
  root.scale.multiplyScalar(s);
  root.position.set(-center.x * s, -box.min.y * s, -center.z * s);
  proto.updateMatrixWorld(true);

  return proto;
}

function projectObjectBBox(obj, camera, width, height) {
  obj.updateMatrixWorld(true);
  let x0 = Infinity, y0 = Infinity, x1 = -Infinity, y1 = -Infinity;
  let valid = 0;
  const v = new THREE.Vector3();
  const tmpBox = new THREE.Box3();
  const localVec = new THREE.Vector3();

  // Sample actual mesh vertices (strided) for a tight projected 2D box, even when rotated.
  obj.traverse((o) => {
    if (!o.isMesh || !o.geometry || !o.geometry.attributes.position) return;
    const pos = o.geometry.attributes.position;
    const count = pos.count;
    const step = Math.max(1, Math.floor(count / 600));
    for (let i = 0; i < count; i += step) {
      localVec.fromBufferAttribute(pos, i).applyMatrix4(o.matrixWorld);
      v.copy(localVec).project(camera);
      if (v.z < -1 || v.z > 1) continue;
      const px = (v.x * 0.5 + 0.5) * width;
      const py = (-v.y * 0.5 + 0.5) * height;
      if (px < x0) x0 = px;
      if (py < y0) y0 = py;
      if (px > x1) x1 = px;
      if (py > y1) y1 = py;
      valid++;
    }
    tmpBox.expandByObject(o);
  });

  if (valid < 10) return null;

  const rawW = x1 - x0;
  const rawH = y1 - y0;
  const cx0 = Math.max(0, x0);
  const cy0 = Math.max(0, y0);
  const cx1 = Math.min(width, x1);
  const cy1 = Math.min(height, y1);
  const cw = cx1 - cx0;
  const ch = cy1 - cy0;
  if (cw < 12 || ch < 12) return null;
  const visFrac = (cw * ch) / Math.max(rawW * rawH, 1e-6);
  if (visFrac < 0.40) return null;

  return { x0: cx0, y0: cy0, x1: cx1, y1: cy1, w: cw, h: ch, visFrac };
}

export async function init(canvas, opts = {}) {
  const width = opts.width || canvas.width || 1280;
  const height = opts.height || canvas.height || 720;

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
  renderer.toneMappingExposure = 1.08;
  renderer.shadowMap.enabled = true;
  renderer.shadowMap.type = THREE.PCFShadowMap;

  const scene = new THREE.Scene();
  scene.background = new THREE.Color(0x28303a);
  scene.environment = makeStudioEnvironment(renderer);
  scene.environmentIntensity = 1.05;

  const camera = new THREE.PerspectiveCamera(42, width / height, 0.05, 60);
  camera.position.set(0, 5.4, 3.8);
  camera.lookAt(0, 0.05, 0);

  // Lights.
  const hemi = new THREE.HemisphereLight(0xeef4ff, 0x3b4048, 0.85);
  scene.add(hemi);

  const keyLight = new THREE.DirectionalLight(0xfff6e8, 2.3);
  keyLight.position.set(3.2, 6.8, 3.6);
  keyLight.castShadow = true;
  keyLight.shadow.mapSize.set(2048, 2048);
  keyLight.shadow.camera.near = 0.5;
  keyLight.shadow.camera.far = 22;
  keyLight.shadow.camera.left = -8;
  keyLight.shadow.camera.right = 8;
  keyLight.shadow.camera.top = 5;
  keyLight.shadow.camera.bottom = -5;
  keyLight.shadow.bias = -0.0005;
  scene.add(keyLight);

  const fillLight = new THREE.DirectionalLight(0xc2dbff, 1.0);
  fillLight.position.set(-4.5, 4.2, -2.5);
  scene.add(fillLight);

  const rimLight = new THREE.DirectionalLight(0xffffff, 0.9);
  rimLight.position.set(0, 3.0, -5.5);
  scene.add(rimLight);

  // Factory floor.
  const floorTex = makeFloorTexture();
  const floor = new THREE.Mesh(
    new THREE.PlaneGeometry(36, 36),
    new THREE.MeshStandardMaterial({ map: floorTex, roughness: 0.92, metalness: 0.05 })
  );
  floor.rotation.x = -Math.PI / 2;
  floor.position.y = -1.6;
  floor.receiveShadow = true;
  scene.add(floor);

  // Conveyor belt group.
  const conveyorGroup = new THREE.Group();
  const beltWidth = 3.2;
  const beltLength = 16.0;
  const beltTextures = {
    dark: makeBeltTexture('dark'),
    slate: makeBeltTexture('slate'),
    green: makeBeltTexture('green'),
    wood: makeBeltTexture('wood'),
  };
  const beltMat = new THREE.MeshStandardMaterial({
    map: beltTextures.dark,
    roughness: 0.80,
    metalness: 0.08,
  });
  const beltMesh = new THREE.Mesh(new THREE.BoxGeometry(beltLength, 0.14, beltWidth), beltMat);
  beltMesh.position.set(0, -0.07, 0);
  beltMesh.receiveShadow = true;
  conveyorGroup.add(beltMesh);

  // Aluminum side rails.
  const railMat = new THREE.MeshStandardMaterial({
    color: 0xbac3cd,
    metalness: 0.72,
    roughness: 0.28,
  });
  const darkSteelMat = new THREE.MeshStandardMaterial({
    color: 0x3b424b,
    metalness: 0.55,
    roughness: 0.45,
  });
  for (const side of [-1, 1]) {
    const rail = new THREE.Mesh(new THREE.BoxGeometry(beltLength, 0.28, 0.16), railMat);
    rail.position.set(0, 0.02, side * (beltWidth / 2 + 0.08));
    rail.castShadow = true;
    rail.receiveShadow = true;
    conveyorGroup.add(rail);

    const lip = new THREE.Mesh(new THREE.BoxGeometry(beltLength, 0.07, 0.22), darkSteelMat);
    lip.position.set(0, 0.18, side * (beltWidth / 2 + 0.10));
    conveyorGroup.add(lip);

    // Frame legs.
    for (const lx of [-6, -2, 2, 6]) {
      const leg = new THREE.Mesh(new THREE.BoxGeometry(0.16, 1.55, 0.16), darkSteelMat);
      leg.position.set(lx, -0.82, side * (beltWidth / 2 + 0.08));
      conveyorGroup.add(leg);
    }
  }
  scene.add(conveyorGroup);

  // Subtle camera guide marker on the rear rail (for visual realism, not the counting overlay).
  const sensorMat = new THREE.MeshStandardMaterial({ color: 0xd9a21b, roughness: 0.35, metalness: 0.4 });
  const sensorBracket = new THREE.Mesh(new THREE.BoxGeometry(0.12, 0.55, 0.12), sensorMat);
  sensorBracket.position.set(0.0, 0.32, -(beltWidth / 2 + 0.16));
  conveyorGroup.add(sensorBracket);

  // Optional wide wood tabletop for desk-style dataset shots.
  const deskMat = new THREE.MeshStandardMaterial({
    map: beltTextures.wood,
    roughness: 0.72,
    metalness: 0.02,
  });
  const deskPlane = new THREE.Mesh(new THREE.PlaneGeometry(18, 18), deskMat);
  deskPlane.rotation.x = -Math.PI / 2;
  deskPlane.position.y = 0.001;
  deskPlane.receiveShadow = true;
  deskPlane.visible = false;
  scene.add(deskPlane);

  // Load bottle GLB.
  const gltfScene = await loadGLB(MODEL_URL);
  const bottleProto = buildBottlePrototype(gltfScene);

  // Bottle pool.
  const bottlesGroup = new THREE.Group();
  scene.add(bottlesGroup);
  const pool = [];
  function ensurePool(n) {
    while (pool.length < n) {
      const clone = bottleProto.clone(true);
      clone.visible = false;
      bottlesGroup.add(clone);
      pool.push(clone);
    }
  }
  ensurePool(16);

  function setBeltVariant(variant) {
    if (variant === 'wood') {
      conveyorGroup.visible = false;
      deskPlane.visible = true;
      scene.background = new THREE.Color(0xc8c0b2);
    } else {
      conveyorGroup.visible = true;
      deskPlane.visible = false;
      beltMat.map = beltTextures[variant] || beltTextures.dark;
      beltMat.needsUpdate = true;
      scene.background = new THREE.Color(variant === 'slate' ? 0x262f3b : 0x1e232b);
    }
  }

  function applyBottles(items) {
    ensurePool(items.length);
    for (let i = 0; i < pool.length; i++) {
      const obj = pool[i];
      if (i >= items.length) {
        obj.visible = false;
        continue;
      }
      const it = items[i];
      obj.visible = true;
      obj.position.set(it.x, it.y || 0, it.z);
      obj.rotation.set(it.rx || 0, it.ry || 0, it.rz || 0);
      const sc = it.scale || 1.0;
      obj.scale.set(sc, sc, sc);
      obj.userData.trackId = it.id ?? i;
    }
  }

  function renderAndMeasure(activeCount) {
    renderer.render(scene, camera);
    const boxes = [];
    for (let i = 0; i < activeCount; i++) {
      const obj = pool[i];
      if (!obj.visible) continue;
      const b = projectObjectBBox(obj, camera, width, height);
      if (b) {
        boxes.push({ id: obj.userData.trackId, classId: 0, ...b });
      }
    }
    return boxes;
  }

  return {
    width,
    height,
    setBeltVariant,
    setConveyorFrame(opts) {
      setBeltVariant(opts.variant || 'dark');
      const tex = beltTextures[opts.variant || 'dark'];
      if (tex) tex.offset.x = -(opts.beltOffset || 0) / 2.6;

      // Overhead angled factory camera looking across the moving belt.
      const camPos = opts.cameraPos || [0, 5.2, 2.2];
      const lookAt = opts.lookAt || [0, 0.05, 0];
      camera.fov = opts.fov || 40;
      camera.updateProjectionMatrix();
      camera.position.set(camPos[0], camPos[1], camPos[2]);
      camera.lookAt(lookAt[0], lookAt[1], lookAt[2]);

      keyLight.intensity = opts.keyIntensity ?? 2.3;
      renderer.toneMappingExposure = opts.exposure ?? 1.08;

      const items = opts.items || [];
      applyBottles(items);
      return renderAndMeasure(items.length);
    },

    setDatasetShot(opts) {
      const rng = mulberry32(opts.seed || 1);
      const rand = (a, b) => a + rng() * (b - a);
      const pick = (arr) => arr[Math.floor(rng() * arr.length)];

      const variant = opts.variant || pick(['dark', 'dark', 'slate', 'green', 'wood']);
      setBeltVariant(variant);
      const tex = beltTextures[variant];
      if (tex) {
        tex.offset.set(rand(0, 1), rand(0, 1));
      }

      // Randomize lighting and exposure slightly for domain generalization.
      keyLight.intensity = rand(1.6, 3.0);
      keyLight.position.set(rand(-5, 5), rand(4.5, 8.5), rand(-3, 5));
      fillLight.intensity = rand(0.6, 1.6);
      hemi.intensity = rand(0.55, 1.25);
      renderer.toneMappingExposure = rand(0.88, 1.28);

      const mode = opts.mode || pick(['conveyor_top', 'conveyor_oblique', 'conveyor_multi', 'close_orbit', 'wood_desk']);
      const items = [];

      if (mode === 'close_orbit') {
        const yaw = rand(0, Math.PI * 2);
        const pitch = rand(0.45, 1.38);
        const dist = rand(2.1, 4.0);
        camera.fov = rand(36, 48);
        camera.updateProjectionMatrix();
        camera.position.set(
          Math.cos(yaw) * Math.cos(pitch) * dist,
          Math.sin(pitch) * dist + 0.15,
          Math.sin(yaw) * Math.cos(pitch) * dist
        );
        camera.lookAt(rand(-0.2, 0.2), 0.08, rand(-0.2, 0.2));
        items.push({
          id: 0,
          x: rand(-0.35, 0.35),
          z: rand(-0.35, 0.35),
          ry: rand(0, Math.PI * 2),
          rx: rng() < 0.25 ? Math.PI : 0, // occasional underside flip
          y: rng() < 0.0 ? 0.22 : 0,
          scale: rand(0.85, 1.15),
        });
      } else if (mode === 'wood_desk') {
        setBeltVariant('wood');
        const yaw = rand(0, Math.PI * 2);
        const pitch = rand(0.55, 1.35);
        const dist = rand(2.2, 4.6);
        camera.fov = rand(38, 50);
        camera.updateProjectionMatrix();
        camera.position.set(
          Math.cos(yaw) * Math.cos(pitch) * dist,
          Math.sin(pitch) * dist,
          Math.sin(yaw) * Math.cos(pitch) * dist
        );
        camera.lookAt(rand(-0.3, 0.3), 0.05, rand(-0.3, 0.3));
        const n = pick([1, 1, 2, 2, 3]);
        const placed = [];
        for (let i = 0; i < n; i++) {
          let px = 0, pz = 0;
          for (let t = 0; t < 12; t++) {
            px = rand(-1.3, 1.3);
            pz = rand(-1.1, 1.1);
            if (placed.every(([ox, oz]) => Math.hypot(px - ox, pz - oz) > 1.05)) break;
          }
          placed.push([px, pz]);
          items.push({
            id: i,
            x: px,
            z: pz,
            ry: rand(0, Math.PI * 2),
            scale: rand(0.85, 1.12),
          });
        }
      } else if (mode === 'conveyor_top') {
        camera.fov = rand(36, 46);
        camera.updateProjectionMatrix();
        camera.position.set(rand(-0.8, 0.8), rand(4.3, 6.2), rand(-0.8, 1.4));
        camera.lookAt(rand(-0.3, 0.3), 0.05, rand(-0.2, 0.2));
        const n = pick([1, 2, 3, 4]);
        const placed = [];
        for (let i = 0; i < n; i++) {
          let px = 0, pz = 0;
          for (let t = 0; t < 16; t++) {
            px = rand(-2.8, 2.8);
            pz = rand(-1.05, 1.05);
            if (placed.every(([ox, oz]) => Math.hypot(px - ox, pz - oz) > 1.05)) break;
          }
          placed.push([px, pz]);
          items.push({
            id: i,
            x: px,
            z: pz,
            ry: rand(0, Math.PI * 2),
            scale: rand(0.92, 1.08),
          });
        }
      } else {
        // conveyor_oblique or conveyor_multi (matches counting video view closely)
        camera.fov = rand(38, 46);
        camera.updateProjectionMatrix();
        camera.position.set(rand(-1.2, 1.2), rand(3.6, 5.6), rand(1.6, 3.8));
        camera.lookAt(rand(-0.4, 0.4), 0.05, rand(-0.15, 0.15));
        const n = mode === 'conveyor_multi' ? pick([3, 4, 5, 6]) : pick([1, 2, 3]);
        const placed = [];
        for (let i = 0; i < n; i++) {
          let px = 0, pz = 0;
          for (let t = 0; t < 18; t++) {
            px = rand(-3.6, 3.6);
            pz = rand(-1.05, 1.05);
            if (placed.every(([ox, oz]) => Math.hypot(px - ox, pz - oz) > 1.08)) break;
          }
          placed.push([px, pz]);
          items.push({
            id: i,
            x: px,
            z: pz,
            ry: rand(0, Math.PI * 2),
            scale: rand(0.92, 1.08),
          });
        }
      }

      applyBottles(items);
      const boxes = renderAndMeasure(items.length);
      return { variant, mode, boxes };
    },
  };
}
