import * as THREE from 'three';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';

export const WIDTH = 960;
export const HEIGHT = 960;

const PALETTES = [
  { name: 'cola',   base: '#b5121b', dark: '#7a0a10', accent: '#f0c766', text: '#fff8e8', sub: 'CLASSIC' },
  { name: 'lime',   base: '#1f8a4c', dark: '#106036', accent: '#c8f07a', text: '#f2ffe6', sub: 'SPARKLING' },
  { name: 'orange', base: '#e2761b', dark: '#a94f0d', accent: '#ffd28a', text: '#fff6e0', sub: 'SUNRISE' },
  { name: 'aqua',   base: '#1553a6', dark: '#0c3466', accent: '#7fd2ff', text: '#eaf7ff', sub: 'SPRING WATER' },
  { name: 'grape',  base: '#5b2a86', dark: '#3a1a5a', accent: '#d6a8ff', text: '#f6ecff', sub: 'BERRY' },
  { name: 'zero',   base: '#d7dce2', dark: '#9aa3ad', accent: '#3b4148', text: '#25292e', sub: 'SUGAR FREE' },
  { name: 'mango',  base: '#d9a51c', dark: '#a57608', accent: '#fff0a8', text: '#3a2a00', sub: 'TROPICAL' },
];

function makeLabelTexture(p, renderer) {
  const W = 1024, H = 512;
  const c = document.createElement('canvas');
  c.width = W; c.height = H;
  const g = c.getContext('2d');
  const base = g.createLinearGradient(0, 0, 0, H);
  base.addColorStop(0.00, p.dark); base.addColorStop(0.16, p.base);
  base.addColorStop(0.55, p.base); base.addColorStop(0.90, p.dark); base.addColorStop(1.00, p.dark);
  g.fillStyle = base; g.fillRect(0, 0, W, H);
  g.globalAlpha = 0.35; g.fillStyle = p.accent;
  g.beginPath(); g.moveTo(0,150); g.bezierCurveTo(220,90,500,210,W,120); g.lineTo(W,168);
  g.bezierCurveTo(500,258,220,138,0,198); g.closePath(); g.fill();
  g.globalAlpha = 0.18; g.beginPath(); g.moveTo(0,380); g.bezierCurveTo(300,320,700,440,W,360);
  g.lineTo(W,392); g.bezierCurveTo(700,472,300,352,0,412); g.closePath(); g.fill(); g.globalAlpha = 1;
  const silver = g.createLinearGradient(0,0,0,34); silver.addColorStop(0,'#e7ebef'); silver.addColorStop(1,'#a8b0b8');
  g.fillStyle = silver; g.fillRect(0,0,W,26);
  const silver2 = g.createLinearGradient(0,H-30,0,H); silver2.addColorStop(0,'#9ca4ac'); silver2.addColorStop(1,'#dde2e7');
  g.fillStyle = silver2; g.fillRect(0,H-24,W,24);
  const fitText = (text,cx,cy,size,weight,maxWidth,color) => {
    g.fillStyle = color; g.font = `${weight} ${size}px "Arial Black", Arial, sans-serif`;
    const w = g.measureText(text).width;
    if (w > maxWidth) g.font = `${weight} ${Math.floor(size*(maxWidth/w))}px "Arial Black", Arial, sans-serif`;
    g.fillText(text,cx,cy);
  };
  for (const cx of [W*0.25, W*0.75]) {
    g.save(); g.textAlign='center'; g.textBaseline='middle';
    g.beginPath(); g.arc(cx,196,40,0,Math.PI*2); g.fillStyle=p.accent; g.fill();
    g.beginPath(); g.arc(cx,196,40,0,Math.PI*2); g.lineWidth=6; g.strokeStyle=p.text; g.globalAlpha=0.9; g.stroke(); g.globalAlpha=1;
    g.fillStyle=p.dark; g.font='bold 34px Arial, sans-serif'; g.fillText('★',cx,200);
    fitText(p.name.toUpperCase(), cx, 300, 88, 'bold', 430, p.text);
    g.globalAlpha=0.85; fitText(p.sub, cx, 356, 30, 'bold', 400, p.text); g.globalAlpha=1;
    fitText('330 ml', cx, 396, 26, 'normal', 200, p.text); g.restore();
  }
  g.globalAlpha = 0.05;
  for (let x=0;x<W;x+=6){ g.fillStyle = x%12===0?'#ffffff':'#000000'; g.fillRect(x,0,1,H); }
  g.globalAlpha = 1;
  const tex = new THREE.CanvasTexture(c);
  tex.colorSpace = THREE.SRGBColorSpace;
  tex.anisotropy = renderer.capabilities.getMaxAnisotropy();
  tex.needsUpdate = true;
  return tex;
}

const CAN_PROFILE = [
  [0.0300, 0.0000],[0.0334, 0.0040],[0.0334, 0.0840],[0.0330, 0.0920],
  [0.0310, 0.1000],[0.0294, 0.1060],[0.0294, 0.1100],[0.0308, 0.1130],[0.0308, 0.1165],
];

function makeCan(palette, renderer) {
  const group = new THREE.Group();
  const labelTex = makeLabelTexture(palette, renderer);
  const bodyMat = new THREE.MeshStandardMaterial({ map: labelTex, roughness: 0.30, metalness: 0.32, envMapIntensity: 1.1 });
  const metalMat = new THREE.MeshStandardMaterial({ color: 0xb7bec7, roughness: 0.36, metalness: 1.0, envMapIntensity: 0.85 });
  const darkMetalMat = new THREE.MeshStandardMaterial({ color: 0x9aa2ab, roughness: 0.35, metalness: 1.0, envMapIntensity: 1.0 });
  const pts = CAN_PROFILE.map(([r,y]) => new THREE.Vector2(r,y));
  const body = new THREE.Mesh(new THREE.LatheGeometry(pts, 72), bodyMat);
  body.castShadow = true; body.receiveShadow = true; group.add(body);
  const lid = new THREE.Mesh(new THREE.CircleGeometry(0.0296, 64), metalMat);
  lid.rotation.x = -Math.PI/2; lid.position.y = 0.1145; group.add(lid);
  const boss = new THREE.Mesh(new THREE.CircleGeometry(0.0248, 64), darkMetalMat);
  boss.rotation.x = -Math.PI/2; boss.position.y = 0.1150; group.add(boss);
  const rim = new THREE.Mesh(new THREE.TorusGeometry(0.0302, 0.0013, 10, 72), metalMat);
  rim.rotation.x = Math.PI/2; rim.position.y = 0.1162; group.add(rim);
  const tab = new THREE.Mesh(new THREE.BoxGeometry(0.0130, 0.0011, 0.0058), darkMetalMat);
  tab.position.set(0.0055, 0.1152, 0.0); tab.rotation.y = 0.35; group.add(tab);
  const ring = new THREE.Mesh(new THREE.TorusGeometry(0.0295, 0.0010, 8, 64), metalMat);
  ring.rotation.x = Math.PI/2; ring.position.y = 0.0012; group.add(ring);
  group.userData.name = palette.name;
  return group;
}

function makeStudioEnvironment(renderer) {
  const c = document.createElement('canvas'); c.width = 1024; c.height = 512;
  const g = c.getContext('2d');
  const grad = g.createLinearGradient(0,0,0,512);
  grad.addColorStop(0.0,'#ffffff'); grad.addColorStop(0.28,'#c9d6e6'); grad.addColorStop(0.5,'#5c6672');
  grad.addColorStop(0.52,'#2b3037'); grad.addColorStop(1.0,'#101215');
  g.fillStyle = grad; g.fillRect(0,0,1024,512);
  g.fillStyle='rgba(255,255,255,0.95)'; g.fillRect(90,40,250,100); g.fillRect(660,70,210,80);
  const warm = g.createLinearGradient(300,250,720,400); warm.addColorStop(0,'rgba(255,190,120,0.28)'); warm.addColorStop(1,'rgba(255,150,80,0)');
  g.fillStyle = warm; g.fillRect(0,200,1024,220);
  const tex = new THREE.CanvasTexture(c);
  tex.mapping = THREE.EquirectangularReflectionMapping; tex.colorSpace = THREE.SRGBColorSpace;
  const pmrem = new THREE.PMREMGenerator(renderer);
  const rt = pmrem.fromEquirectangular(tex); tex.dispose(); pmrem.dispose();
  return rt.texture;
}

function loadGLB(url) {
  return new Promise((resolve, reject) => {
    const loader = new GLTFLoader();
    loader.load(url, (gltf) => resolve(gltf.scene), undefined, reject);
  });
}

export async function init(canvas, opts = {}) {
  const width = opts.width || WIDTH;
  const height = opts.height || HEIGHT;
  const renderer = new THREE.WebGLRenderer({ canvas, antialias: true, preserveDrawingBuffer: true, alpha: false });
  renderer.setPixelRatio(1); renderer.setSize(width, height, false);
  renderer.outputColorSpace = THREE.SRGBColorSpace;
  renderer.toneMapping = THREE.ACESFilmicToneMapping;
  renderer.toneMappingExposure = 1.1;
  renderer.shadowMap.enabled = true; renderer.shadowMap.type = THREE.PCFShadowMap;

  const scene = new THREE.Scene();
  scene.environment = makeStudioEnvironment(renderer);
  scene.environmentIntensity = 0.9;

  const floorMat = new THREE.MeshStandardMaterial({ color: 0x6f7680, roughness: 0.85, metalness: 0.05 });
  const floor = new THREE.Mesh(new THREE.PlaneGeometry(10,10), floorMat);
  floor.rotation.x = -Math.PI/2; floor.position.y = -0.001; floor.receiveShadow = true; scene.add(floor);
  const wall = new THREE.Mesh(new THREE.PlaneGeometry(10,6), new THREE.MeshStandardMaterial({ color: 0x2a2f36, roughness: 0.95 }));
  wall.position.set(0,2,-1.2); wall.receiveShadow = true; scene.add(wall);

  const hemi = new THREE.HemisphereLight(0xdfe8ff, 0x2a2d33, 0.75); scene.add(hemi);
  const key = new THREE.DirectionalLight(0xfff4e2, 2.6); key.position.set(1.2,2.4,1.4);
  key.castShadow = true; key.shadow.mapSize.set(2048,2048);
  key.shadow.camera.near=0.1; key.shadow.camera.far=8; key.shadow.camera.left=-1; key.shadow.camera.right=1; key.shadow.camera.top=1; key.shadow.camera.bottom=-1;
  scene.add(key);
  const rim = new THREE.DirectionalLight(0x99c2ff, 1.4); rim.position.set(-1.8,1.2,-1.2); scene.add(rim);
  const fill = new THREE.DirectionalLight(0xffffff, 1.1); fill.position.set(0.5,0.8,2.0); scene.add(fill);

  const camera = new THREE.PerspectiveCamera(35, width/height, 0.01, 100);
  const root = new THREE.Group();
  scene.add(root);
  let current = null;
  let conveyor = null; // {group, cans, beltTex, wrapX, speed, tileWorld}

  function disposeObj(obj) {
    if (!obj) return;
    obj.traverse((o) => {
      if (o.isMesh) { o.geometry?.dispose?.(); if (Array.isArray(o.material)) o.material.forEach(m=>{m.map?.dispose?.(); m.dispose?.();}); else { o.material?.map?.dispose?.(); o.material?.dispose?.(); } }
    });
  }
  function clearCurrent() { if (current) { root.remove(current); disposeObj(current); current = null; } }
  function clearConveyor() { if (conveyor) { scene.remove(conveyor.group); disposeObj(conveyor.group); conveyor = null; } }

  async function setModel({ kind, paletteIndex = 0, modelUrl = null }) {
    clearConveyor();
    clearCurrent();
    floor.visible = true; wall.visible = true;
    if (kind === 'glb' && modelUrl) {
      current = await loadGLB(modelUrl);
      const box = new THREE.Box3().setFromObject(current);
      const center = new THREE.Vector3(); box.getCenter(center);
      current.position.sub(center);
      const box2 = new THREE.Box3().setFromObject(current);
      current.position.y -= box2.min.y;
      current.userData.name = 'soda_can';
    } else {
      const p = PALETTES[paletteIndex % PALETTES.length];
      current = makeCan(p, renderer);
      current.userData.name = p.name;
    }
    current.traverse((o) => { if (o.isMesh) { o.castShadow = true; o.receiveShadow = true; } });
    root.add(current);
    return current.userData.name;
  }

  function setPose({ yawDeg=0, pitchDeg=20, rollDeg=0, distance=0.42, bg='#2a2f36', floorColor='#6f7680', cx=0, cy=0.058, cz=0 }) {
    scene.background = new THREE.Color(bg);
    floorMat.color.set(floorColor);
    wall.material.color.set(bg);
    root.rotation.set(THREE.MathUtils.degToRad(pitchDeg), THREE.MathUtils.degToRad(yawDeg), THREE.MathUtils.degToRad(rollDeg));
    root.position.set(0,0,0);
    const box = new THREE.Box3().setFromObject(root);
    root.position.y -= box.min.y;
    const target = new THREE.Vector3(cx, cy, cz);
    const camYaw = THREE.MathUtils.degToRad(20);
    camera.position.set(target.x + Math.sin(camYaw) * distance * 0.15, target.y + distance * 0.28, target.z + distance);
    camera.lookAt(target);
    camera.updateMatrixWorld();
  }

  function render() { renderer.render(scene, camera); }

  function projectBox(object3d) {
    const box = new THREE.Box3().setFromObject(object3d);
    const v = new THREE.Vector3();
    let minX=Infinity,minY=Infinity,maxX=-Infinity,maxY=-Infinity;
    const corners = [
      [box.min.x, box.min.y, box.min.z], [box.max.x, box.min.y, box.min.z],
      [box.min.x, box.max.y, box.min.z], [box.max.x, box.max.y, box.min.z],
      [box.min.x, box.min.y, box.max.z], [box.max.x, box.min.y, box.max.z],
      [box.min.x, box.max.y, box.max.z], [box.max.x, box.max.y, box.max.z],
    ];
    for (const [x,y,z] of corners) {
      v.set(x,y,z).project(camera);
      const px = (v.x * 0.5 + 0.5) * width;
      const py = (-v.y * 0.5 + 0.5) * height;
      if (px < minX) minX = px; if (px > maxX) maxX = px;
      if (py < minY) minY = py; if (py > maxY) maxY = py;
    }
    // clamp to image
    const rawMinX=minX, rawMaxX=maxX, rawMinY=minY, rawMaxY=maxY;
    minX = Math.max(0, Math.min(width, minX));
    maxX = Math.max(0, Math.min(width, maxX));
    minY = Math.max(0, Math.min(height, minY));
    maxY = Math.max(0, Math.min(height, maxY));
    const bw = maxX - minX, bh = maxY - minY;
    if (bw < 2 || bh < 2) return null;
    // reject boxes mostly outside frame
    const rawW = rawMaxX-rawMinX, rawH = rawMaxY-rawMinY;
    const visibleRatio = (bw*bh) / Math.max(1, rawW*rawH);
    if (visibleRatio < 0.25) return null;
    const cx = (minX + maxX) / 2 / width;
    const cy = (minY + maxY) / 2 / height;
    const nw = bw / width;
    const nh = bh / height;
    return { x1:minX,y1:minY,x2:maxX,y2:maxY, yolo:{cx,cy,w:nw,h:nh}, visibleRatio };
  }

  function getBox(className = 'soda_can') {
    if (conveyor) return null; // use getBoxes
    if (!current) return null;
    const b = projectBox(current);
    if (!b) return null;
    return { name: className, ...b };
  }

  function getBoxes(className = 'soda_can') {
    if (!conveyor) {
      const b = getBox(className);
      return b ? [b] : [];
    }
    const out = [];
    for (const can of conveyor.cans) {
      const b = projectBox(can);
      if (b) out.push({ name: className, ...b, variant: can.userData.name });
    }
    return out;
  }

  // ---- Conveyor scene (for realistic counting-on-belt images, includes partial occlusion at frame edges) ----
  function makeBeltTexture() {
    const S = 256; const c = document.createElement('canvas'); c.width=S; c.height=S; const g=c.getContext('2d');
    g.fillStyle='#1c1e22'; g.fillRect(0,0,S,S);
    for (let i=0;i<2600;i++){ const v=22+Math.random()*20; g.fillStyle=`rgba(${v},${v+2},${v+5},0.55)`; g.fillRect(Math.random()*S,Math.random()*S,1.5,1.5); }
    g.fillStyle='#454b54'; g.fillRect(0,0,6,S); g.fillStyle='rgba(255,255,255,0.10)'; g.fillRect(6,0,2,S);
    const tex = new THREE.CanvasTexture(c); tex.colorSpace=THREE.SRGBColorSpace; tex.wrapS=tex.wrapT=THREE.RepeatWrapping; tex.anisotropy=renderer.capabilities.getMaxAnisotropy();
    return tex;
  }

  function setupConveyor({ beltSpeed = 0.16, camX= -0.06, camY=0.56, camZ=0.88, lookX=0.02, lookY=0.0, lookZ=0, fov=30, light=1.0, exposure=1.15, bg='#20242a' } = {}) {
    clearCurrent(); clearConveyor();
    floor.visible = false; wall.visible = false;
    root.rotation.set(0,0,0); root.position.set(0,0,0);

    const group = new THREE.Group();
    scene.add(group);
    scene.background = new THREE.Color(bg);
    scene.fog = new THREE.Fog(bg, 1.6, 4.8);
    renderer.toneMappingExposure = exposure;
    hemi.intensity = 0.6 * light; key.intensity = 2.9 * light; rim.intensity = 1.7 * light; fill.intensity = 1.35 * light;

    // studio
    const fc = document.createElement('canvas'); fc.width=256; fc.height=256; const fg=fc.getContext('2d');
    fg.fillStyle='#3a3f46'; fg.fillRect(0,0,256,256); for(let i=0;i<4000;i++){ const v=42+Math.random()*26; fg.fillStyle=`rgba(${v},${v+2},${v+5},0.5)`; fg.fillRect(Math.random()*256,Math.random()*256,2,2);} 
    const floorTex = new THREE.CanvasTexture(fc); floorTex.colorSpace=THREE.SRGBColorSpace; floorTex.wrapS=floorTex.wrapT=THREE.RepeatWrapping; floorTex.repeat.set(18,18);
    const floor2 = new THREE.Mesh(new THREE.PlaneGeometry(30,30), new THREE.MeshStandardMaterial({map:floorTex,color:0x8b9199,roughness:0.92,metalness:0.05}));
    floor2.rotation.x=-Math.PI/2; floor2.position.y=-0.45; floor2.receiveShadow=true; group.add(floor2);
    const wall2 = new THREE.Mesh(new THREE.PlaneGeometry(30,8), new THREE.MeshStandardMaterial({color:0x22262c,roughness:0.95}));
    wall2.position.set(0,2.2,-2.4); group.add(wall2);

    // belt
    const BELT_TOP=0.012, BELT_WIDTH=0.30, TILE_WORLD=0.25;
    const beltTex = makeBeltTexture(); beltTex.repeat.set(8/TILE_WORLD, 1);
    const belt = new THREE.Mesh(new THREE.PlaneGeometry(8, BELT_WIDTH), new THREE.MeshStandardMaterial({map:beltTex, roughness:0.86, metalness:0.05, envMapIntensity:0.35}));
    belt.rotation.x=-Math.PI/2; belt.position.y=BELT_TOP; belt.receiveShadow=true; group.add(belt);
    const slab = new THREE.Mesh(new THREE.BoxGeometry(8,0.05,BELT_WIDTH), new THREE.MeshStandardMaterial({color:0x14161a,roughness:0.9,metalness:0.15}));
    slab.position.y=BELT_TOP-0.026; group.add(slab);
    const plateMat = new THREE.MeshStandardMaterial({color:0x8b949e,roughness:0.38,metalness:1.0});
    const capMat = new THREE.MeshStandardMaterial({color:0xc4ccd4,roughness:0.3,metalness:1.0});
    for (const z of [-1,1]) {
      const plate = new THREE.Mesh(new THREE.BoxGeometry(8,0.11,0.016), plateMat); plate.position.set(0,BELT_TOP-0.052,z*(BELT_WIDTH/2+0.009)); plate.receiveShadow=true; group.add(plate);
      const cap = new THREE.Mesh(new THREE.BoxGeometry(8,0.012,0.028), capMat); cap.position.set(0,BELT_TOP-0.004,z*(BELT_WIDTH/2+0.009)); group.add(cap);
      const beam = new THREE.Mesh(new THREE.BoxGeometry(8,0.025,0.025), plateMat); beam.position.set(0,BELT_TOP-0.28,z*0.13); group.add(beam);
    }
    for (const x of [-3.2,-1.1,1.1,3.2]) {
      for (const z of [-1,1]) { const leg=new THREE.Mesh(new THREE.BoxGeometry(0.04,0.38,0.04), plateMat); leg.position.set(x,BELT_TOP-0.29,z*0.13); group.add(leg); }
      const brace=new THREE.Mesh(new THREE.BoxGeometry(0.025,0.025,0.28), plateMat); brace.position.set(x,-0.36,0); group.add(brace);
    }
    for (const x of [-4.0,4.0]) { const roller=new THREE.Mesh(new THREE.CylinderGeometry(0.035,0.035,BELT_WIDTH,32), new THREE.MeshStandardMaterial({color:0x8c949c,roughness:0.4,metalness:1.0})); roller.rotation.x=Math.PI/2; roller.position.set(x,BELT_TOP-0.03,0); group.add(roller); }

    // cans
    const WRAP = 1.6; const SLOT_GAPS = [0.22,0.25,0.20,0.24,0.21,0.26,0.22];
    const Z_OFFSETS = [0.000,0.060,-0.050,0.080,-0.070,0.030,-0.040];
    const YAW_OFFSETS = [0.3,-0.9,1.7,-0.4,0.9,-1.6,0.1];
    const cans = [];
    let x = -WRAP/2;
    for (let i=0;i<PALETTES.length;i++) {
      const can = makeCan(PALETTES[i], renderer);
      can.userData.x0 = x; can.userData.z0 = Z_OFFSETS[i]; can.userData.yaw0 = YAW_OFFSETS[i];
      can.traverse((o)=>{ if(o.isMesh){o.castShadow=true; o.receiveShadow=true;} });
      group.add(can); cans.push(can); x += SLOT_GAPS[i];
    }
    const wrapX = (v) => ((v + WRAP/2) % WRAP + WRAP) % WRAP - WRAP/2;

    camera.fov = fov; camera.updateProjectionMatrix();
    camera.position.set(camX, camY, camZ);
    camera.lookAt(lookX, lookY, lookZ);
    camera.updateMatrixWorld();

    conveyor = { group, cans, beltTex, wrapX, WRAP, beltSpeed, BELT_TOP, TILE_WORLD };
  }

  function setConveyorTime(t) {
    if (!conveyor) return;
    const dist = conveyor.beltSpeed * t;
    for (const can of conveyor.cans) {
      can.position.set(conveyor.wrapX(can.userData.x0 + dist), conveyor.BELT_TOP, can.userData.z0);
      can.rotation.y = can.userData.yaw0;
    }
    conveyor.beltTex.offset.x = -(dist / conveyor.TILE_WORLD);
  }

  function snapshotDataUrl() {
    return canvas.toDataURL('image/png').split(',')[1];
  }

  return { renderer, scene, camera, setModel, setPose, render, getBox, getBoxes, setupConveyor, setConveyorTime, snapshotDataUrl, width, height, palettes: PALETTES };
}
