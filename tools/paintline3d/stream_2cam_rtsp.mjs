// Real-time 2-camera opposite RTSP simulator for the hanging paintline 3D scene.
//
// 1. Ensures both synchronized videos exist (renders via render.mjs if missing):
//    - data/paint_conveyor_real_cam1.mp4  (front_line:       pos=[-0.293, 1.75, -1.963], target=[0, 1.54, 0], fov=42)
//    - data/paint_conveyor_real_cam2.mp4  (front_line_close: pos=[0, 1.58, 1.9],         target=[0, 1.58, 0], fov=42)
// 2. Publishes BOTH streams simultaneously via ffmpeg to MediaMTX on port 554:
//    - rtsp://127.0.0.1:554/front_line
//    - rtsp://127.0.0.1:554/front_line_close
// 3. Computes the EXACT ground-truth count directly from scene.js's deterministic
//    conveyor motion equation and POSTs it to the dashboard /api/ground-truth.
//
// Usage:
//   node tools/paintline3d/stream_2cam_rtsp.mjs --dashboard http://127.0.0.1:8090

import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { spawn, spawnSync } from 'node:child_process';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(__dirname, '..', '..');

function argValue(name, fallback) {
  const args = process.argv.slice(2);
  const idx = args.indexOf(name);
  if (idx >= 0 && idx + 1 < args.length) return args[idx + 1];
  const hit = args.find((a) => a.startsWith(name + '='));
  return hit ? hit.slice(name.length + 1) : fallback;
}

const DASHBOARD_URL = argValue('--dashboard', 'http://127.0.0.1:8090').replace(/\/+$/, '');
const RTSP_PORT = argValue('--rtsp-port', '554');
const RENDER_IF_MISSING = !process.argv.includes('--no-render');

// Read deterministic scene parameters directly from scene.js (single source of truth).
const sceneSrc = fs.readFileSync(path.join(__dirname, 'scene.js'), 'utf8');
function readConstNum(name, fallback) {
  const m = sceneSrc.match(new RegExp(`export\\s+const\\s+${name}\\s*=\\s*([0-9.]+)`));
  return m ? Number(m[1]) : fallback;
}
const PARTS_PER_TIER = readConstNum('PARTS_PER_TIER', 4);
const CLUSTER_TIERS = readConstNum('CLUSTER_TIERS', 2);
const CLUSTER_SIZE = PARTS_PER_TIER * CLUSTER_TIERS; // 8 parts per cluster
const CLUSTERS_PER_TYPE = readConstNum('CLUSTERS_PER_TYPE', 2);
const RACK_SPACING = readConstNum('RACK_SPACING', 1.5);
const SECONDS_PER_CLUSTER = readConstNum('SECONDS_PER_CLUSTER', 2.5);

const partNames = [...sceneSrc.matchAll(/name:\s*'([A-Z0-9_]+)'/g)].map((m) => m[1]);
const NUM_CLUSTERS = partNames.length * CLUSTERS_PER_TYPE;
const WRAP = RACK_SPACING * NUM_CLUSTERS;
const DURATION = NUM_CLUSTERS * SECONDS_PER_CLUSTER;

const CAM1 = {
  id: 'front_line',
  video: path.join(ROOT, 'data', 'paint_conveyor_real_cam1.mp4'),
  pos: '-0.293,1.75,-1.963',
  target: '0,1.54,0',
  fov: '42',
  palette: 'cream',
  rtsp: `rtsp://127.0.0.1:${RTSP_PORT}/front_line`,
};

const CAM2 = {
  id: 'front_line_close',
  video: path.join(ROOT, 'data', 'paint_conveyor_real_cam2.mp4'),
  pos: '0,1.58,1.9',
  target: '0,1.58,0',
  fov: '42',
  palette: 'cream',
  rtsp: `rtsp://127.0.0.1:${RTSP_PORT}/front_line_close`,
};

function ensureVideo(cam) {
  if (fs.existsSync(cam.video)) return;
  if (!RENDER_IF_MISSING) {
    throw new Error(`Missing video ${cam.video}. Remove --no-render to generate it.`);
  }
  console.log(`[stream_2cam_rtsp] Rendering ${cam.id} -> ${path.relative(ROOT, cam.video)} ...`);
  const res = spawnSync(
    process.execPath,
    [
      path.join(__dirname, 'render.mjs'),
      '--pos', cam.pos,
      '--target', cam.target,
      '--fov', cam.fov,
      '--palette', cam.palette,
      '--out', cam.video,
    ],
    { stdio: 'inherit', cwd: ROOT }
  );
  if (res.status !== 0) {
    throw new Error(`Failed to render ${cam.id} (exit ${res.status})`);
  }
}

function findFfmpeg() {
  const candidates = [
    process.env.FFMPEG_PATH,
    process.env.LOCALAPPDATA + '\\Microsoft\\WinGet\\Links\\ffmpeg.exe',
    'C:\\ffmpeg\\bin\\ffmpeg.exe',
  ].filter(Boolean);
  for (const c of candidates) if (fs.existsSync(c)) return c;
  return 'ffmpeg';
}

function publishVideo(ffmpegBin, cam) {
  const args = [
    '-hide_banner', '-loglevel', 'warning',
    '-re', '-stream_loop', '-1',
    '-i', cam.video,
    '-an',
    '-c:v', 'libx264', '-preset', 'veryfast', '-tune', 'zerolatency',
    '-pix_fmt', 'yuv420p', '-g', '30', '-b:v', '1500k',
    '-f', 'rtsp', '-rtsp_transport', 'tcp',
    cam.rtsp,
  ];
  console.log(`[stream_2cam_rtsp] Publishing ${path.basename(cam.video)} -> ${cam.rtsp}`);
  return spawn(ffmpegBin, args, { stdio: 'inherit' });
}

ensureVideo(CAM1);
ensureVideo(CAM2);

const ffmpegBin = findFfmpeg();
const p1 = publishVideo(ffmpegBin, CAM1);
const p2 = publishVideo(ffmpegBin, CAM2);

// Exact deterministic ground-truth tracker matching scene.js renderAt(t):
//   travel = ((t % DURATION) / DURATION) * WRAP
//   x = ((((baseX + travel + WRAP / 2) % WRAP) + WRAP) % WRAP) - WRAP / 2
const racks = Array.from({ length: NUM_CLUSTERS }, (_, i) => ({
  index: i,
  className: partNames[i % partNames.length],
  baseX: -WRAP / 2 + i * RACK_SPACING,
  prevX: null,
}));

function computeX(baseX, t) {
  const travel = ((t % DURATION) / DURATION) * WRAP;
  return ((((baseX + travel + WRAP / 2) % WRAP) + WRAP) % WRAP) - WRAP / 2;
}

let groundTruth = 0;
let clustersPassed = 0;
const byClass = {};
const startMs = Date.now();
let lastPosted = -1;

async function postGroundTruth(simTimeSec) {
  try {
    await fetch(`${DASHBOARD_URL}/api/ground-truth`, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        groundTruth,
        clusters: clustersPassed,
        clusterSize: CLUSTER_SIZE,
        simTimeSec: +simTimeSec.toFixed(2),
        byClass,
      }),
    });
  } catch {
    // Dashboard may not be up yet
  }
}

// Reset GT to 0 at stream start
postGroundTruth(0);

const timer = setInterval(() => {
  const t = (Date.now() - startMs) / 1000;
  let changed = false;
  for (const r of racks) {
    const x = computeX(r.baseX, t);
    // Detect exact crossing of X = 0 moving left-to-right (ignore wrap jump from +WRAP/2 to -WRAP/2)
    if (r.prevX !== null && r.prevX < 0 && x >= 0 && Math.abs(x - r.prevX) < WRAP / 2) {
      groundTruth += CLUSTER_SIZE;
      clustersPassed += 1;
      byClass[r.className] = (byClass[r.className] || 0) + CLUSTER_SIZE;
      changed = true;
      console.log(`[GT] t=${t.toFixed(1)}s | cluster #${clustersPassed} ${r.className} (+${CLUSTER_SIZE}) -> total=${groundTruth}`);
    }
    r.prevX = x;
  }
  if (changed || t - lastPosted >= 1.0) {
    lastPosted = t;
    postGroundTruth(t);
  }
}, 50);

function shutdown() {
  clearInterval(timer);
  p1.kill();
  p2.kill();
  process.exit(0);
}
process.on('SIGINT', shutdown);
process.on('SIGTERM', shutdown);
