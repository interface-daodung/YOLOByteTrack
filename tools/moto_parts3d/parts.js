import * as THREE from 'three';

// ---------------------------------------------------------------------------
// 11-class taxonomy (9 base parts, 2 mirrored LH/RH parts)
// ---------------------------------------------------------------------------
export const MOTO_PART_CLASSES = [
  { id: 0, name: 'COVER_HANDLE_FRONT', file: '01_cover_handle_front.glb', label: '1. COVER_HANDLE_FRONT' },
  { id: 1, name: 'OVER_HEAD_LIGHT',    file: '02_over_head_light.glb',    label: '2. OVER_HEAD_LIGHT' },
  { id: 2, name: 'COVER_MASK',         file: '03_cover_mask.glb',         label: '3. Cover Mask' },
  { id: 3, name: 'COVER_FRONT_SHIELD', file: '04_cover_front_shield.glb', label: '4. Cover Front Shield' },
  { id: 4, name: 'FENDER_FRONT',       file: '05_fender_front.glb',       label: '5. FENDER_FRONT' },
  { id: 5, name: 'COVER_SIDE_UPR_LH',  file: '06_cover_side_upr_lh.glb',  label: '6. COVER_SIDE_UPR_LH' },
  { id: 6, name: 'COVER_SIDE_UPR_RH',  file: '07_cover_side_upr_rh.glb',  label: '6. COVER_SIDE_UPR_RH (Mirrored)' },
  { id: 7, name: 'COVER_BODY_LH',      file: '08_cover_body_lh.glb',      label: '7. COVER_BODY_LH' },
  { id: 8, name: 'COVER_BODY_RH',      file: '09_cover_body_rh.glb',      label: '7. COVER_BODY_RH (Mirrored)' },
  { id: 9, name: 'COVER_CENTER',       file: '10_cover_center.glb',       label: '8. COVER_CENTER' },
  { id: 10, name: 'COVER_TAIL_LIGHT',  file: '11_cover_tail_light.glb',  label: '9. COVER_TAIL_LIGHT' },
];

// ---------------------------------------------------------------------------
// Shared materials & geometry helpers
// ---------------------------------------------------------------------------
function makeMaterials(paintColor = 0xe8ecef) {
  const paintMat = new THREE.MeshStandardMaterial({
    name: 'PaintShell',
    color: paintColor,
    roughness: 0.28,
    metalness: 0.12,
  });
  const trimMat = new THREE.MeshStandardMaterial({
    name: 'DarkTrim',
    color: 0x2b2f36,
    roughness: 0.68,
    metalness: 0.08,
  });
  const chromeMat = new THREE.MeshStandardMaterial({
    name: 'ChromeAccent',
    color: 0xcbd2d9,
    roughness: 0.18,
    metalness: 0.75,
  });
  return { paintMat, trimMat, chromeMat };
}

/**
 * Subdivide non-indexed or indexed triangles by splitting each triangle into 4
 * so curved dome bending produces smooth surfaces without diagonal creases.
 */
function subdivideGeometry(geo, passes = 1) {
  let g = geo.index ? geo.toNonIndexed() : geo.clone();
  for (let p = 0; p < passes; p++) {
    const pos = g.attributes.position;
    const out = new Float32Array(pos.count * 4 * 3);
    let idx = 0;
    for (let i = 0; i < pos.count; i += 3) {
      const ax = pos.getX(i),     ay = pos.getY(i),     az = pos.getZ(i);
      const bx = pos.getX(i + 1), by = pos.getY(i + 1), bz = pos.getZ(i + 1);
      const cx = pos.getX(i + 2), cy = pos.getY(i + 2), cz = pos.getZ(i + 2);
      const abx = (ax + bx) * 0.5, aby = (ay + by) * 0.5, abz = (az + bz) * 0.5;
      const bcx = (bx + cx) * 0.5, bcy = (by + cy) * 0.5, bcz = (bz + cz) * 0.5;
      const cax = (cx + ax) * 0.5, cay = (cy + ay) * 0.5, caz = (cz + az) * 0.5;
      // 4 sub-triangles
      out.set([ax, ay, az, abx, aby, abz, cax, cay, caz], idx); idx += 9;
      out.set([abx, aby, abz, bx, by, bz, bcx, bcy, bcz], idx); idx += 9;
      out.set([cax, cay, caz, bcx, bcy, bcz, cx, cy, cz], idx); idx += 9;
      out.set([abx, aby, abz, bcx, bcy, bcz, cax, cay, caz], idx); idx += 9;
    }
    const next = new THREE.BufferGeometry();
    next.setAttribute('position', new THREE.BufferAttribute(out, 3));
    g = next;
  }
  g.computeVertexNormals();
  return g;
}

/**
 * Bend a BufferGeometry along Z as a smooth convex dome/arch based on X/Y.
 */
function applyDomeBend(geo, { curveX = 0, curveY = 0, bulgeZ = 0, xSpan = 0.2, ySpan = 0.2, subdivide = 2 } = {}) {
  const g = subdivide > 0 ? subdivideGeometry(geo, subdivide) : geo;
  const pos = g.attributes.position;
  for (let i = 0; i < pos.count; i++) {
    const x = pos.getX(i);
    const y = pos.getY(i);
    const z = pos.getZ(i);
    const nx = x / Math.max(xSpan, 1e-4);
    const ny = y / Math.max(ySpan, 1e-4);
    const dz = -curveX * (nx * nx) - curveY * (ny * ny) + bulgeZ * Math.max(0, 1 - nx * nx * 0.75 - ny * ny * 0.75);
    pos.setZ(i, z + dz);
  }
  pos.needsUpdate = true;
  g.computeVertexNormals();
  return g;
}

/**
 * Mirror a BufferGeometry across the X=0 plane while preserving outward triangle winding.
 */
function mirrorGeometryX(geo) {
  const g = geo.clone();
  const pos = g.attributes.position;
  for (let i = 0; i < pos.count; i++) {
    pos.setX(i, -pos.getX(i));
  }
  pos.needsUpdate = true;

  if (g.index) {
    const arr = g.index.array;
    for (let i = 0; i < arr.length; i += 3) {
      const tmp = arr[i + 1];
      arr[i + 1] = arr[i + 2];
      arr[i + 2] = tmp;
    }
    g.index.needsUpdate = true;
  } else {
    for (const key of Object.keys(g.attributes)) {
      const attr = g.attributes[key];
      const itemSize = attr.itemSize;
      const arr = attr.array;
      for (let i = 0; i < pos.count; i += 3) {
        for (let k = 0; k < itemSize; k++) {
          const i1 = (i + 1) * itemSize + k;
          const i2 = (i + 2) * itemSize + k;
          const tmp = arr[i1];
          arr[i1] = arr[i2];
          arr[i2] = tmp;
        }
      }
      attr.needsUpdate = true;
    }
  }
  g.computeVertexNormals();
  return g;
}

/**
 * Mirror an entire THREE.Group across X=0 (baking geometry & mesh positions cleanly).
 */
function mirrorGroupX(sourceGroup) {
  const mirrored = new THREE.Group();
  mirrored.name = sourceGroup.name;

  sourceGroup.traverse((child) => {
    if (!child.isMesh) return;
    // Compute world matrix relative to sourceGroup
    sourceGroup.updateMatrixWorld(true);
    const localGeo = child.geometry.clone();
    localGeo.applyMatrix4(child.matrixWorld);
    const flippedGeo = mirrorGeometryX(localGeo);
    const mesh = new THREE.Mesh(flippedGeo, child.material);
    mesh.name = child.name;
    mesh.castShadow = true;
    mesh.receiveShadow = true;
    mirrored.add(mesh);
  });

  return mirrored;
}

/**
 * Center a group so its bounding box rests at X=0, Z=0 and bottom at Y=0.
 */
function normalizeGroup(group) {
  group.updateMatrixWorld(true);
  const box = new THREE.Box3().setFromObject(group);
  const center = new THREE.Vector3();
  box.getCenter(center);
  const offset = new THREE.Vector3(-center.x, -box.min.y, -center.z);
  group.traverse((child) => {
    if (child.isMesh) {
      child.geometry.translate(offset.x, offset.y, offset.z);
      child.position.set(0, 0, 0);
      child.rotation.set(0, 0, 0);
      child.scale.set(1, 1, 1);
      child.castShadow = true;
      child.receiveShadow = true;
    }
  });
  return group;
}

function extrudeShape(shape, depth, bevel = 0.004, curveSegments = 24) {
  return new THREE.ExtrudeGeometry(shape, {
    depth,
    bevelEnabled: bevel > 0,
    bevelThickness: bevel,
    bevelSize: bevel,
    bevelSegments: 3,
    curveSegments,
  });
}

// ---------------------------------------------------------------------------
// 1. COVER_HANDLE_FRONT
// ---------------------------------------------------------------------------
function buildCoverHandleFront(mats) {
  const g = new THREE.Group();
  g.name = 'COVER_HANDLE_FRONT';

  // Main handlebar cowling silhouette
  const s = new THREE.Shape();
  s.moveTo(-0.20, 0.01);
  s.quadraticCurveTo(-0.21, 0.048, -0.17, 0.056);
  s.lineTo(-0.075, 0.068);
  s.quadraticCurveTo(0.0, 0.118, 0.075, 0.068);
  s.lineTo(0.17, 0.056);
  s.quadraticCurveTo(0.21, 0.048, 0.20, 0.01);
  s.quadraticCurveTo(0.19, -0.015, 0.14, -0.018);
  s.lineTo(0.072, -0.024);
  s.quadraticCurveTo(0.0, -0.068, -0.072, -0.024);
  s.lineTo(-0.14, -0.018);
  s.quadraticCurveTo(-0.19, -0.015, -0.20, 0.01);

  const hole = new THREE.Path();
  hole.absarc(0, 0.025, 0.062, 0, Math.PI * 2, true);
  s.holes.push(hole);

  let bodyGeo = extrudeShape(s, 0.028, 0.005);
  bodyGeo = applyDomeBend(bodyGeo, { curveX: 0.045, curveY: 0.01, bulgeZ: 0.012, xSpan: 0.21, ySpan: 0.1 });
  const body = new THREE.Mesh(bodyGeo, mats.paintMat);
  g.add(body);

  // Dark recessed headlight well + lower neck skirt (flush with lower edge)
  const wellGeo = new THREE.CylinderGeometry(0.061, 0.058, 0.026, 36);
  wellGeo.rotateX(Math.PI / 2);
  wellGeo.translate(0, 0.025, 0.018);
  g.add(new THREE.Mesh(wellGeo, mats.trimMat));

  const skirt = new THREE.Shape();
  skirt.moveTo(-0.195, -0.002);
  skirt.lineTo(-0.070, -0.018);
  skirt.quadraticCurveTo(0, -0.058, 0.070, -0.018);
  skirt.lineTo(0.195, -0.002);
  skirt.lineTo(0.185, -0.022);
  skirt.lineTo(0.074, -0.036);
  skirt.lineTo(0.058, -0.088);
  skirt.quadraticCurveTo(0, -0.078, -0.058, -0.088);
  skirt.lineTo(-0.074, -0.036);
  skirt.lineTo(-0.185, -0.022);
  skirt.closePath();

  let skirtGeo = extrudeShape(skirt, 0.020, 0.002);
  skirtGeo = applyDomeBend(skirtGeo, { curveX: 0.042, curveY: 0.008, xSpan: 0.20, ySpan: 0.1, subdivide: 1 });
  skirtGeo.translate(0, 0, -0.002);
  g.add(new THREE.Mesh(skirtGeo, mats.trimMat));

  return normalizeGroup(g);
}

// ---------------------------------------------------------------------------
// 2. OVER_HEAD_LIGHT
// ---------------------------------------------------------------------------
function buildOverHeadLight(mats) {
  const g = new THREE.Group();
  g.name = 'OVER_HEAD_LIGHT';

  // Sculpted headlight bezel ring using LatheGeometry around Z
  const profile = [
    new THREE.Vector2(0.068, -0.010),
    new THREE.Vector2(0.068, 0.010),
    new THREE.Vector2(0.074, 0.018),
    new THREE.Vector2(0.083, 0.016),
    new THREE.Vector2(0.088, 0.004),
    new THREE.Vector2(0.086, -0.010),
    new THREE.Vector2(0.075, -0.012),
    new THREE.Vector2(0.068, -0.010),
  ];
  const ringGeo = new THREE.LatheGeometry(profile, 48);
  ringGeo.rotateX(Math.PI / 2);
  g.add(new THREE.Mesh(ringGeo, mats.paintMat));

  // Inner subtle dark lip
  const innerRimGeo = new THREE.TorusGeometry(0.0685, 0.0025, 12, 48);
  innerRimGeo.translate(0, 0, 0.002);
  g.add(new THREE.Mesh(innerRimGeo, mats.chromeMat));

  return normalizeGroup(g);
}

// ---------------------------------------------------------------------------
// 3. COVER_MASK
// ---------------------------------------------------------------------------
function buildCoverMask(mats) {
  const g = new THREE.Group();
  g.name = 'COVER_MASK';

  const s = new THREE.Shape();
  s.moveTo(-0.088, 0.115);
  s.quadraticCurveTo(0, 0.132, 0.088, 0.115);
  s.quadraticCurveTo(0.094, 0.02, 0.068, -0.065);
  s.quadraticCurveTo(0.040, -0.115, 0.014, -0.125);
  s.lineTo(0.010, -0.138);
  s.lineTo(-0.010, -0.138);
  s.lineTo(-0.014, -0.125);
  s.quadraticCurveTo(-0.040, -0.115, -0.068, -0.065);
  s.quadraticCurveTo(-0.094, 0.02, -0.088, 0.115);

  let shellGeo = extrudeShape(s, 0.018, 0.004);
  shellGeo = applyDomeBend(shellGeo, { curveX: 0.022, curveY: 0.012, bulgeZ: 0.018, xSpan: 0.095, ySpan: 0.13 });
  g.add(new THREE.Mesh(shellGeo, mats.paintMat));

  // 4 horizontal louver vents on the lower half
  const ventYs = [-0.018, -0.042, -0.066, -0.090];
  const ventWs = [0.068, 0.058, 0.046, 0.032];
  for (let i = 0; i < ventYs.length; i++) {
    const vShape = new THREE.Shape();
    const w = ventWs[i];
    const h = 0.007;
    vShape.moveTo(-w, ventYs[i] - h * 0.4);
    vShape.quadraticCurveTo(0, ventYs[i] - h * 1.1, w, ventYs[i] - h * 0.4);
    vShape.lineTo(w * 0.94, ventYs[i] + h * 0.6);
    vShape.quadraticCurveTo(0, ventYs[i] + h * 0.1, -w * 0.94, ventYs[i] + h * 0.6);
    vShape.closePath();

    let vGeo = extrudeShape(vShape, 0.010, 0.001);
    vGeo = applyDomeBend(vGeo, { curveX: 0.020, curveY: 0.012, bulgeZ: 0.018, xSpan: 0.095, ySpan: 0.13, subdivide: 1 });
    vGeo.translate(0, 0, 0.014);
    g.add(new THREE.Mesh(vGeo, mats.trimMat));
  }

  return normalizeGroup(g);
}

// ---------------------------------------------------------------------------
// 4. COVER_FRONT_SHIELD
// ---------------------------------------------------------------------------
function buildCoverFrontShield(mats) {
  const g = new THREE.Group();
  g.name = 'COVER_FRONT_SHIELD';

  const s = new THREE.Shape();
  s.moveTo(-0.088, 0.195);
  s.quadraticCurveTo(0, 0.205, 0.088, 0.195);
  s.quadraticCurveTo(0.145, 0.11, 0.165, -0.02);
  s.quadraticCurveTo(0.162, -0.14, 0.132, -0.205);
  s.lineTo(0.105, -0.205);
  // Wheel arch cutout
  s.quadraticCurveTo(0.092, -0.075, 0.0, -0.068);
  s.quadraticCurveTo(-0.092, -0.075, -0.105, -0.205);
  s.lineTo(-0.132, -0.205);
  s.quadraticCurveTo(-0.162, -0.14, -0.165, -0.02);
  s.quadraticCurveTo(-0.145, 0.11, -0.088, 0.195);

  // Two side teardrop vent holes
  for (const sign of [-1, 1]) {
    const vent = new THREE.Path();
    vent.moveTo(sign * 0.105, 0.115);
    vent.quadraticCurveTo(sign * 0.132, 0.095, sign * 0.128, 0.048);
    vent.quadraticCurveTo(sign * 0.112, 0.032, sign * 0.095, 0.055);
    vent.quadraticCurveTo(sign * 0.092, 0.095, sign * 0.105, 0.115);
    s.holes.push(vent);
  }

  let shieldGeo = extrudeShape(s, 0.022, 0.005);
  shieldGeo = applyDomeBend(shieldGeo, { curveX: 0.055, curveY: 0.015, bulgeZ: 0.025, xSpan: 0.165, ySpan: 0.205 });
  g.add(new THREE.Mesh(shieldGeo, mats.paintMat));

  // Top dark V-notch accent
  const topNotch = new THREE.Shape();
  topNotch.moveTo(-0.038, 0.198);
  topNotch.lineTo(0.038, 0.198);
  topNotch.lineTo(0.020, 0.125);
  topNotch.quadraticCurveTo(0, 0.115, -0.020, 0.125);
  topNotch.closePath();
  let topGeo = extrudeShape(topNotch, 0.012, 0.002);
  topGeo = applyDomeBend(topGeo, { curveX: 0.055, curveY: 0.015, bulgeZ: 0.025, xSpan: 0.165, ySpan: 0.205, subdivide: 1 });
  topGeo.translate(0, 0, 0.015);
  g.add(new THREE.Mesh(topGeo, mats.trimMat));

  // Center V-emblem accent
  const vEmblem = new THREE.Shape();
  vEmblem.moveTo(-0.024, 0.036);
  vEmblem.lineTo(0.0, 0.012);
  vEmblem.lineTo(0.024, 0.036);
  vEmblem.lineTo(0.005, -0.012);
  vEmblem.lineTo(-0.005, -0.012);
  vEmblem.closePath();
  let vGeo = extrudeShape(vEmblem, 0.010, 0.001);
  vGeo = applyDomeBend(vGeo, { curveX: 0.055, curveY: 0.015, bulgeZ: 0.025, xSpan: 0.165, ySpan: 0.205, subdivide: 1 });
  vGeo.translate(0, 0, 0.016);
  g.add(new THREE.Mesh(vGeo, mats.trimMat));

  return normalizeGroup(g);
}

// ---------------------------------------------------------------------------
// 5. FENDER_FRONT
// ---------------------------------------------------------------------------
function buildFenderFront(mats) {
  const g = new THREE.Group();
  g.name = 'FENDER_FRONT';

  // Build arched fender along X using a custom parametric shell
  const segU = 28; // along arc
  const segV = 14; // across width
  const thickness = 0.007;

  const positions = [];
  const indices = [];

  function evalPoint(u, v, tOffset) {
    // u in [0, 1] from front tip to rear tail
    const angle = THREE.MathUtils.lerp(Math.PI * 0.86, Math.PI * 0.14, u);
    const radius = 0.215 + 0.018 * Math.sin(u * Math.PI);
    const x = Math.cos(angle) * radius;
    const y = Math.sin(angle) * radius - 0.075;
    const halfW = 0.038 + 0.044 * Math.sin(Math.pow(u, 0.72) * Math.PI * 0.85);
    const z = v * halfW;
    const crown = Math.cos(v * Math.PI * 0.5) * 0.026;
    const nx = Math.cos(angle);
    const ny = Math.sin(angle);
    return [
      x + nx * (crown + tOffset),
      y + ny * (crown + tOffset),
      z,
    ];
  }

  // Outer surface (layer 0) and inner surface (layer 1)
  for (let layer = 0; layer < 2; layer++) {
    const tOff = layer === 0 ? thickness * 0.5 : -thickness * 0.5;
    for (let iu = 0; iu <= segU; iu++) {
      const u = iu / segU;
      for (let iv = 0; iv <= segV; iv++) {
        const v = (iv / segV) * 2 - 1;
        positions.push(...evalPoint(u, v, tOff));
      }
    }
  }

  const stride = segV + 1;
  const layerOffset = (segU + 1) * stride;
  for (let iu = 0; iu < segU; iu++) {
    for (let iv = 0; iv < segV; iv++) {
      const a = iu * stride + iv;
      const b = a + 1;
      const c = (iu + 1) * stride + iv;
      const d = c + 1;
      // Outer
      indices.push(a, c, b, b, c, d);
      // Inner (reversed)
      const ia = a + layerOffset;
      const ib = b + layerOffset;
      const ic = c + layerOffset;
      const id = d + layerOffset;
      indices.push(ia, ib, ic, ib, id, ic);
    }
  }

  // Stitch side rims
  for (let iu = 0; iu < segU; iu++) {
    for (const iv of [0, segV]) {
      const a = iu * stride + iv;
      const c = (iu + 1) * stride + iv;
      const ia = a + layerOffset;
      const ic = c + layerOffset;
      if (iv === 0) indices.push(a, ia, c, c, ia, ic);
      else indices.push(a, c, ia, c, ic, ia);
    }
  }

  const fenderGeo = new THREE.BufferGeometry();
  fenderGeo.setAttribute('position', new THREE.Float32BufferAttribute(positions, 3));
  fenderGeo.setIndex(indices);
  fenderGeo.computeVertexNormals();
  g.add(new THREE.Mesh(fenderGeo, mats.paintMat));

  // Dark rear mounting bracket / flap (conforms to rear arch)
  const flapShape = new THREE.Shape();
  flapShape.moveTo(0.095, 0.095);
  flapShape.lineTo(0.168, 0.070);
  flapShape.lineTo(0.202, -0.030);
  flapShape.lineTo(0.135, -0.012);
  flapShape.closePath();
  const flapGeo = extrudeShape(flapShape, 0.096, 0.002);
  flapGeo.translate(0, 0, -0.048);
  g.add(new THREE.Mesh(flapGeo, mats.trimMat));

  return normalizeGroup(g);
}

// ---------------------------------------------------------------------------
// 6. COVER_SIDE_UPR_LH (and mirrored RH)
// ---------------------------------------------------------------------------
function buildCoverSideUprLH(mats) {
  const g = new THREE.Group();
  g.name = 'COVER_SIDE_UPR_LH';

  // Sweeping side-skirt profile (left-side view)
  const s = new THREE.Shape();
  s.moveTo(-0.22, 0.085);
  s.lineTo(-0.15, 0.088);
  s.quadraticCurveTo(-0.12, 0.015, -0.06, 0.008);
  s.quadraticCurveTo(0.06, 0.012, 0.18, 0.055);
  s.lineTo(0.21, 0.045);
  s.lineTo(0.225, -0.012);
  s.quadraticCurveTo(0.08, -0.065, -0.14, -0.085);
  s.quadraticCurveTo(-0.185, -0.092, -0.195, -0.055);
  s.lineTo(-0.22, 0.085);

  let bodyGeo = extrudeShape(s, 0.024, 0.005);
  bodyGeo = applyDomeBend(bodyGeo, { curveX: 0.015, curveY: 0.012, bulgeZ: 0.022, xSpan: 0.225, ySpan: 0.09 });
  g.add(new THREE.Mesh(bodyGeo, mats.paintMat));

  // Dark upper inner trim flange
  const flange = new THREE.Shape();
  flange.moveTo(-0.14, 0.012);
  flange.quadraticCurveTo(0.04, 0.012, 0.19, 0.058);
  flange.lineTo(0.185, 0.072);
  flange.quadraticCurveTo(0.04, 0.024, -0.145, 0.024);
  flange.closePath();

  let flangeGeo = extrudeShape(flange, 0.018, 0.002);
  flangeGeo = applyDomeBend(flangeGeo, { curveX: 0.015, curveY: 0.012, bulgeZ: 0.022, xSpan: 0.225, ySpan: 0.09, subdivide: 1 });
  flangeGeo.translate(0, 0, -0.004);
  g.add(new THREE.Mesh(flangeGeo, mats.trimMat));

  return normalizeGroup(g);
}

// ---------------------------------------------------------------------------
// 7. COVER_BODY_LH (and mirrored RH)
// ---------------------------------------------------------------------------
function buildCoverBodyLH(mats) {
  const g = new THREE.Group();
  g.name = 'COVER_BODY_LH';

  // Classic scooter rear side body panel
  const s = new THREE.Shape();
  s.moveTo(-0.21, 0.068);
  s.quadraticCurveTo(-0.04, 0.125, 0.12, 0.105);
  s.quadraticCurveTo(0.225, 0.088, 0.235, 0.025);
  s.quadraticCurveTo(0.220, -0.035, 0.115, -0.048);
  s.quadraticCurveTo(0.02, -0.062, -0.065, -0.115);
  s.lineTo(-0.215, -0.122);
  s.lineTo(-0.215, -0.082);
  s.quadraticCurveTo(-0.17, -0.065, -0.175, -0.01);
  s.quadraticCurveTo(-0.18, 0.035, -0.21, 0.068);

  let bodyGeo = extrudeShape(s, 0.032, 0.007);
  bodyGeo = applyDomeBend(bodyGeo, { curveX: 0.028, curveY: 0.018, bulgeZ: 0.038, xSpan: 0.235, ySpan: 0.125 });
  g.add(new THREE.Mesh(bodyGeo, mats.paintMat));

  // Dark inner mounting lip along top/bottom edge
  const lip = new THREE.Shape();
  lip.moveTo(-0.205, 0.072);
  lip.quadraticCurveTo(-0.04, 0.130, 0.12, 0.110);
  lip.lineTo(0.115, 0.098);
  lip.quadraticCurveTo(-0.04, 0.116, -0.205, 0.060);
  lip.closePath();

  let lipGeo = extrudeShape(lip, 0.020, 0.002);
  lipGeo = applyDomeBend(lipGeo, { curveX: 0.028, curveY: 0.018, bulgeZ: 0.038, xSpan: 0.235, ySpan: 0.125, subdivide: 1 });
  lipGeo.translate(0, 0, -0.006);
  g.add(new THREE.Mesh(lipGeo, mats.trimMat));

  return normalizeGroup(g);
}

// ---------------------------------------------------------------------------
// 8. COVER_CENTER
// ---------------------------------------------------------------------------
function buildCoverCenter(mats) {
  const g = new THREE.Group();
  g.name = 'COVER_CENTER';

  const s = new THREE.Shape();
  s.moveTo(-0.088, 0.128);
  s.lineTo(-0.052, 0.128);
  s.quadraticCurveTo(-0.045, 0.078, 0.0, 0.078);
  s.quadraticCurveTo(0.045, 0.078, 0.052, 0.128);
  s.lineTo(0.088, 0.128);
  s.quadraticCurveTo(0.115, 0.02, 0.102, -0.118);
  s.quadraticCurveTo(0, -0.135, -0.102, -0.118);
  s.quadraticCurveTo(-0.115, 0.02, -0.088, 0.128);

  let bodyGeo = extrudeShape(s, 0.022, 0.005);
  bodyGeo = applyDomeBend(bodyGeo, { curveX: 0.032, curveY: 0.012, bulgeZ: 0.015, xSpan: 0.115, ySpan: 0.135 });
  g.add(new THREE.Mesh(bodyGeo, mats.paintMat));

  // Dark upper ears + lower mounting rim
  const earL = new THREE.BoxGeometry(0.032, 0.022, 0.020);
  earL.translate(-0.070, 0.126, 0.006);
  g.add(new THREE.Mesh(earL, mats.trimMat));

  const earR = new THREE.BoxGeometry(0.032, 0.022, 0.020);
  earR.translate(0.070, 0.126, 0.006);
  g.add(new THREE.Mesh(earR, mats.trimMat));

  const botRim = new THREE.BoxGeometry(0.175, 0.016, 0.022);
  botRim.translate(0, -0.122, 0.002);
  g.add(new THREE.Mesh(botRim, mats.trimMat));

  return normalizeGroup(g);
}

// ---------------------------------------------------------------------------
// 9. COVER_TAIL_LIGHT
// ---------------------------------------------------------------------------
function buildCoverTailLight(mats) {
  const g = new THREE.Group();
  g.name = 'COVER_TAIL_LIGHT';

  const s = new THREE.Shape();
  s.moveTo(-0.095, 0.125);
  s.quadraticCurveTo(-0.065, 0.082, 0.0, 0.082);
  s.quadraticCurveTo(0.065, 0.082, 0.095, 0.125);
  s.quadraticCurveTo(0.105, 0.02, 0.072, -0.115);
  s.quadraticCurveTo(0.045, -0.140, 0.0, -0.140);
  s.quadraticCurveTo(-0.045, -0.140, -0.072, -0.115);
  s.quadraticCurveTo(-0.105, 0.02, -0.095, 0.125);

  // Oval tail light cutout
  const hole = new THREE.Path();
  hole.moveTo(-0.036, -0.010);
  hole.quadraticCurveTo(-0.038, 0.035, 0.0, 0.038);
  hole.quadraticCurveTo(0.038, 0.035, 0.036, -0.010);
  hole.quadraticCurveTo(0.032, -0.092, 0.0, -0.096);
  hole.quadraticCurveTo(-0.032, -0.092, -0.036, -0.010);
  s.holes.push(hole);

  let bodyGeo = extrudeShape(s, 0.022, 0.005);
  bodyGeo = applyDomeBend(bodyGeo, { curveX: 0.030, curveY: 0.014, bulgeZ: 0.016, xSpan: 0.105, ySpan: 0.14 });
  g.add(new THREE.Mesh(bodyGeo, mats.paintMat));

  // Dark upper collar
  const collar = new THREE.Shape();
  collar.moveTo(-0.094, 0.128);
  collar.quadraticCurveTo(-0.060, 0.088, 0.0, 0.088);
  collar.quadraticCurveTo(0.060, 0.088, 0.094, 0.128);
  collar.lineTo(0.088, 0.108);
  collar.quadraticCurveTo(0.055, 0.074, 0.0, 0.074);
  collar.quadraticCurveTo(-0.055, 0.074, -0.088, 0.108);
  collar.closePath();

  let collarGeo = extrudeShape(collar, 0.018, 0.002);
  collarGeo = applyDomeBend(collarGeo, { curveX: 0.030, curveY: 0.014, bulgeZ: 0.016, xSpan: 0.105, ySpan: 0.14, subdivide: 1 });
  collarGeo.translate(0, 0, -0.003);
  g.add(new THREE.Mesh(collarGeo, mats.trimMat));

  return normalizeGroup(g);
}

// ---------------------------------------------------------------------------
// Public factory for all 11 classes
// ---------------------------------------------------------------------------
export function createMotoPart(classId, options = {}) {
  const mats = makeMaterials(options.paintColor ?? 0xe8ecef);

  switch (classId) {
    case 0: return buildCoverHandleFront(mats);
    case 1: return buildOverHeadLight(mats);
    case 2: return buildCoverMask(mats);
    case 3: return buildCoverFrontShield(mats);
    case 4: return buildFenderFront(mats);
    case 5: return buildCoverSideUprLH(mats);
    case 6: {
      const rh = mirrorGroupX(buildCoverSideUprLH(mats));
      rh.name = 'COVER_SIDE_UPR_RH';
      return normalizeGroup(rh);
    }
    case 7: return buildCoverBodyLH(mats);
    case 8: {
      const rh = mirrorGroupX(buildCoverBodyLH(mats));
      rh.name = 'COVER_BODY_RH';
      return normalizeGroup(rh);
    }
    case 9: return buildCoverCenter(mats);
    case 10: return buildCoverTailLight(mats);
    default:
      throw new Error(`Unknown moto part classId: ${classId}`);
  }
}
