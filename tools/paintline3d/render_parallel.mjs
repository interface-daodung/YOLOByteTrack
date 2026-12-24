// Parallel multi-worker launcher for tools/paintline3d/render.mjs.
// Splits each camera across N parallel headless GPU/WebGL + NVENC workers
// and joins the chunks losslessly via ffmpeg concat demuxer.
//
// Usage:
//   node tools/paintline3d/render_parallel.mjs --two-cam --chunks-per-cam 2 \
//     --width 1280 --height 720 --quality ultra --ss 1.5 --finish metallic \
//     --palette cream --fps 30 --speed 0.0225 --cq 23 --out data/paint_conveyor_real.mp4

import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { spawn } from 'node:child_process';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(__dirname, '..', '..');
const RENDER_SCRIPT = path.join(__dirname, 'render.mjs');

function argValue(name, fallback = null) {
  const args = process.argv.slice(2);
  const idx = args.indexOf(name);
  if (idx >= 0 && idx + 1 < args.length && !args[idx + 1].startsWith('--')) return args[idx + 1];
  const hit = args.find((a) => a.startsWith(name + '='));
  return hit ? hit.slice(name.length + 1) : fallback;
}

function findFfmpeg() {
  const candidates = [
    process.env.FFMPEG_PATH,
    process.env.LOCALAPPDATA + '\\Microsoft\\WinGet\\Links\\ffmpeg.exe',
    'C:\\ffmpeg\\bin\\ffmpeg.exe',
  ].filter(Boolean);
  for (const c of candidates) if (fs.existsSync(c)) return c;
  const wingetPkgDir = process.env.LOCALAPPDATA + '\\Microsoft\\WinGet\\Packages';
  if (fs.existsSync(wingetPkgDir)) {
    for (const pkg of fs.readdirSync(wingetPkgDir)) {
      if (!pkg.toLowerCase().includes('ffmpeg')) continue;
      const pkgPath = path.join(wingetPkgDir, pkg);
      for (const entry of fs.readdirSync(pkgPath, { withFileTypes: true })) {
        if (!entry.isDirectory()) continue;
        const binFfmpeg = path.join(pkgPath, entry.name, 'bin', 'ffmpeg.exe');
        if (fs.existsSync(binFfmpeg)) return binFfmpeg;
      }
    }
  }
  return 'ffmpeg';
}

function formatDuration(sec) {
  const s = Math.max(0, Math.round(sec));
  const h = Math.floor(s / 3600);
  const m = Math.floor((s % 3600) / 60);
  const r = s % 60;
  if (h > 0) return `${h}h${String(m).padStart(2, '0')}m${String(r).padStart(2, '0')}s`;
  if (m > 0) return `${m}m${String(r).padStart(2, '0')}s`;
  return `${r}s`;
}

const TWO_CAM = process.argv.includes('--two-cam');
const CHUNKS_PER_CAM = Math.max(1, parseInt(argValue('--chunks-per-cam', '2'), 10));
const WIDTH = argValue('--width', '1280');
const HEIGHT = argValue('--height', '720');
const QUALITY = argValue('--quality', 'ultra');
const SS = argValue('--ss', '1.5');
const FINISH = argValue('--finish', 'metallic');
const PALETTE = argValue('--palette', 'cream');
const FPS = Number(argValue('--fps', '30'));
const SPEED = Number(argValue('--speed', '0.0225'));
const CQ = argValue('--cq', '23');
const CODEC = argValue('--codec', 'h264');
const GOP = parseInt(argValue('--gop', String(Math.round(FPS * 4))), 10);
const OUT_ARG = argValue('--out', 'data/paint_conveyor_real.mp4');

// Read WRAP directly from scene.js so total frame count always matches scene.js.
const sceneSrc = fs.readFileSync(path.join(__dirname, 'scene.js'), 'utf8');
const partCount = [...sceneSrc.matchAll(/name:\s*'([A-Z0-9_]+)'/g)].length || 11;
const numFrom = (name, fb) => {
  const m = sceneSrc.match(new RegExp(`export\\s+const\\s+${name}\\s*=\\s*([0-9.]+)`));
  return m ? Number(m[1]) : fb;
};
const WRAP = numFrom('RACK_SPACING', 1.5) * (partCount * numFrom('CLUSTERS_PER_TYPE', 2));
const DURATION = SPEED > 0 ? WRAP / SPEED : numFrom('DURATION', 55);
const TOTAL_FRAMES = Math.round(FPS * DURATION);

const cams = TWO_CAM
  ? [
      { name: 'cam1', preset: 'front_line', pos: '-0.3,2.15,-1.75', target: '0,1.54,0', fov: '44' },
      { name: 'cam2', preset: 'front_line_close', pos: '0.3,2.15,1.75', target: '0,1.54,0', fov: '44' },
    ]
  : [{ name: 'single', preset: 'front_line', pos: '-0.3,2.15,-1.75', target: '0,1.54,0', fov: '44' }];

function splitRanges(total, n, gop) {
  const ranges = [];
  const rawStep = Math.ceil(total / n);
  const alignedStep = Math.max(gop, Math.round(rawStep / gop) * gop);
  let cur = 0;
  for (let i = 0; i < n; i++) {
    const start = cur;
    const end = i === n - 1 ? total : Math.min(total, cur + alignedStep);
    if (start < end) ranges.push({ idx: i, start, end });
    cur = end;
  }
  return ranges;
}

const outBase = path.isAbsolute(OUT_ARG) ? OUT_ARG : path.resolve(ROOT, OUT_ARG);
const tmpDir = path.join(path.dirname(outBase), '_parallel_chunks');
fs.mkdirSync(tmpDir, { recursive: true });

const jobs = [];
const camMeta = new Map();
for (const cam of cams) {
  const finalOut = TWO_CAM ? outBase.replace(/\.mp4$/i, `_${cam.name}.mp4`) : outBase;
  const ranges = splitRanges(TOTAL_FRAMES, CHUNKS_PER_CAM, GOP);
  const chunkFiles = [];
  for (const r of ranges) {
    const outFile = path.join(tmpDir, `${path.basename(outBase, '.mp4')}_${cam.name}_p${r.idx}.mp4`);
    chunkFiles.push(outFile);
    jobs.push({
      id: `${cam.name}_p${r.idx}`,
      cam,
      start: r.start,
      end: r.end,
      total: r.end - r.start,
      done: 0,
      outFile,
      finished: false,
    });
  }
  camMeta.set(cam.name, { finalOut, chunkFiles });
}

const grandTotal = jobs.reduce((acc, j) => acc + j.total, 0);
const started = Date.now();
console.log(
  `[parallel] Launching ${jobs.length} workers (${cams.length} cam x ${CHUNKS_PER_CAM} chunks) | ` +
  `${TOTAL_FRAMES} frames/cam @ ${FPS} fps | ${SPEED} m/s | ${WIDTH}x${HEIGHT} ss=${SS} cq=${CQ} gop=${GOP}`
);

let lastReport = 0;
function reportProgress(force = false) {
  const now = Date.now();
  if (!force && now - lastReport < 10000) return;
  lastReport = now;
  const totalDone = jobs.reduce((acc, j) => acc + j.done, 0);
  const elapsed = (now - started) / 1000;
  const rate = elapsed > 0 ? totalDone / elapsed : 0;
  const eta = rate > 0 ? (grandTotal - totalDone) / rate : 0;
  const pct = ((totalDone / grandTotal) * 100).toFixed(1);
  const perJob = jobs.map((j) => `${j.id}:${((j.done / j.total) * 100).toFixed(0)}%`).join(' ');
  console.log(
    `[parallel] ${totalDone}/${grandTotal} (${pct}%) | combined ${rate.toFixed(1)} fps | ` +
    `elapsed ${formatDuration(elapsed)} | ETA ${formatDuration(eta)} | ${perJob}`
  );
}

function runWorker(job) {
  return new Promise((resolve, reject) => {
    const args = [
      RENDER_SCRIPT,
      '--preset', job.cam.preset,
      '--pos', job.cam.pos,
      '--target', job.cam.target,
      '--fov', job.cam.fov,
      '--palette', PALETTE,
      '--quality', QUALITY,
      '--ss', SS,
      '--finish', FINISH,
      '--width', WIDTH,
      '--height', HEIGHT,
      '--fps', String(FPS),
      '--speed', String(SPEED),
      '--cq', String(CQ),
      '--codec', CODEC,
      '--gop', String(GOP),
      '--start-frame', String(job.start),
      '--end-frame', String(job.end),
      '--no-preview',
      '--out', job.outFile,
    ];
    const p = spawn(process.execPath, args, { stdio: ['ignore', 'pipe', 'pipe'] });
    let tail = '';
    const onData = (chunk) => {
      const text = chunk.toString();
      tail = (tail + text).slice(-2500);
      for (const line of text.split(/\r?\n/)) {
        const m = line.match(/frame\s+(\d+)\/(\d+)/);
        if (m) {
          job.done = parseInt(m[1], 10);
          reportProgress(false);
        }
        if (line.includes('video   ->') || line.includes('WebGL mode:')) {
          console.log(`[${job.id}] ${line.replace(/^\[paintline3d\]\s*/, '')}`);
        }
      }
    };
    p.stdout.on('data', onData);
    p.stderr.on('data', onData);
    p.on('error', reject);
    p.on('close', (code) => {
      if (code === 0) {
        job.done = job.total;
        job.finished = true;
        reportProgress(true);
        resolve();
      } else {
        reject(new Error(`Worker ${job.id} exited with code ${code}\n${tail}`));
      }
    });
  });
}

function concatChunks(finalOut, chunkFiles) {
  return new Promise((resolve, reject) => {
    const ffmpegBin = findFfmpeg();
    const listFile = finalOut + '.concat.txt';
    const content = chunkFiles.map((f) => `file '${f.replace(/\\/g, '/').replace(/'/g, "'\\''")}'`).join('\n') + '\n';
    fs.writeFileSync(listFile, content);
    console.log(`[parallel] concat -> ${path.relative(ROOT, finalOut)}`);
    const p = spawn(
      ffmpegBin,
      ['-y', '-f', 'concat', '-safe', '0', '-i', listFile, '-c', 'copy', '-movflags', '+faststart', finalOut],
      { stdio: ['ignore', 'ignore', 'pipe'] }
    );
    let err = '';
    p.stderr.on('data', (d) => (err = (err + d.toString()).slice(-3000)));
    p.on('error', reject);
    p.on('close', (code) => {
      fs.rmSync(listFile, { force: true });
      if (code === 0) {
        const sizeMb = (fs.statSync(finalOut).size / 1024 / 1024).toFixed(1);
        console.log(`[parallel] READY  -> ${path.relative(ROOT, finalOut)} (${sizeMb} MB)`);
        resolve();
      } else {
        reject(new Error(`ffmpeg concat exited ${code}\n${err}`));
      }
    });
  });
}

const activeWorkers = jobs.map((j) => runWorker(j));
await Promise.all(activeWorkers);

for (const [, meta] of camMeta) {
  await concatChunks(meta.finalOut, meta.chunkFiles);
  for (const f of meta.chunkFiles) fs.rmSync(f, { force: true });
}
fs.rmSync(tmpDir, { recursive: true, force: true });

console.log(`[parallel] ALL DONE in ${formatDuration((Date.now() - started) / 1000)}!`);
