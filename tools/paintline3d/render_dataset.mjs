// Synthetic YOLO dataset generator for the 11 motorcycle body parts.
//
// Renders randomized views of the hanging paint-line scene (same 3D parts used
// by paint_conveyor.mp4) and writes tight YOLO labels projected from the 3D
// geometry, so no manual box annotation is needed.
//
// Usage:
//   node tools/paintline3d/render_dataset.mjs --count 1200
//   node tools/paintline3d/render_dataset.mjs --count 40 --out data/moto_parts_test
//   node tools/paintline3d/render_dataset.mjs --count 1200 --val-ratio 0.2 --seed 42

import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createRequire } from 'node:module';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(__dirname, '..', '..');
const NODE_MODULES = path.join(__dirname, 'node_modules');
const ASSETS_DIR = path.join(ROOT, 'assets');

const require = createRequire(path.join(__dirname, 'package.json'));
const puppeteer = require('puppeteer-core');

export const CLASS_NAMES = [
  'COVER_HANDLE_FRONT',
  'OVER_HEAD_LIGHT',
  'COVER_MASK',
  'COVER_FRONT_SHIELD',
  'FENDER_FRONT',
  'COVER_SIDE_UPR_LH',
  'COVER_SIDE_UPR_RH',
  'COVER_BODY_LH',
  'COVER_BODY_RH',
  'COVER_CENTER',
  'COVER_TAIL_LIGHT',
];

const MIME = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
  '.glb': 'model/gltf-binary',
};

function argValue(name) {
  const args = process.argv.slice(2);
  const idx = args.indexOf(name);
  if (idx >= 0 && idx + 1 < args.length && !args[idx + 1].startsWith('--')) return args[idx + 1];
  const hit = args.find((a) => a.startsWith(name + '='));
  return hit ? hit.slice(name.length + 1) : null;
}

function findEdge() {
  const candidates = [
    'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe',
    'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe',
    process.env.EDGE_PATH,
    'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
    'C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe',
    process.env.LOCALAPPDATA + '\\Google\\Chrome\\Application\\chrome.exe',
  ].filter(Boolean);
  for (const c of candidates) if (fs.existsSync(c)) return c;
  throw new Error('No Edge/Chrome found. Set EDGE_PATH.');
}

function startServer() {
  const server = http.createServer((req, res) => {
    const urlPath = decodeURIComponent(new URL(req.url, 'http://x').pathname);
    let baseDir;
    let rel;
    if (urlPath.startsWith('/node_modules/')) {
      baseDir = NODE_MODULES;
      rel = urlPath.slice('/node_modules/'.length);
    } else if (urlPath.startsWith('/assets/')) {
      baseDir = ASSETS_DIR;
      rel = urlPath.slice('/assets/'.length);
    } else {
      baseDir = __dirname;
      rel = urlPath === '/' ? 'dataset.html' : urlPath.replace(/^\//, '');
    }
    const filePath = path.join(baseDir, rel);
    if (!filePath.startsWith(baseDir)) {
      res.writeHead(403).end('forbidden');
      return;
    }
    fs.readFile(filePath, (err, data) => {
      if (err) {
        res.writeHead(404).end('not found: ' + urlPath);
        return;
      }
      res.writeHead(200, { 'Content-Type': MIME[path.extname(filePath)] || 'application/octet-stream' });
      res.end(data);
    });
  });
  return new Promise((resolve, reject) => {
    server.on('error', reject);
    server.listen(0, '127.0.0.1', () => resolve({ server, port: server.address().port }));
  });
}

function mulberry32(a) {
  return function () {
    let t = (a += 0x6d2b79f5);
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}
const pick = (rng, arr) => arr[Math.floor(rng() * arr.length)];
const rand = (rng, min, max) => min + rng() * (max - min);

const PAINT_COLORS = ['#1c1f24', '#2b3038', '#182947', '#f3f5f7', '#efe8d2', '#e8ecef', '#c93838', '#264878', '#3b4048', '#e2b318', '#7ba8a6', '#d8dee6', '#8a2f2f', '#2f4f8a'];

function pickPalette(rng) {
  const r = rng();
  if (r < 0.20) return 'cream'; // matches data/paint_conveyor.mp4
  if (r < 0.30) return 'pearl';
  if (r < 0.60) return 'mixed';
  const n = 1 + Math.floor(rng() * 3);
  return Array.from({ length: n }, () => pick(rng, PAINT_COLORS));
}

function ensureDir(p) {
  fs.mkdirSync(p, { recursive: true });
}

function cleanOld(dir, pattern) {
  if (!fs.existsSync(dir)) return;
  for (const f of fs.readdirSync(dir)) if (pattern.test(f)) fs.rmSync(path.join(dir, f), { force: true });
}

async function main() {
  const outVal = argValue('--out') || 'data/moto_parts_dataset';
  const out = path.isAbsolute(outVal) ? outVal : path.resolve(ROOT, outVal);
  const count = parseInt(argValue('--count') || '1200', 10);
  const width = parseInt(argValue('--width') || '1280', 10);
  const height = parseInt(argValue('--height') || '720', 10);
  const valRatio = parseFloat(argValue('--val-ratio') || '0.2');
  const seed = parseInt(argValue('--seed') || '42', 10);
  const lineRatio = parseFloat(argValue('--line-ratio') || '0.7');
  const negativeRatio = parseFloat(argValue('--negatives') || '0.04');
  const jpegQuality = parseFloat(argValue('--jpeg-quality') || '0.95');
  const quality = argValue('--quality') || 'high';
  const ss = argValue('--ss');
  const finish = argValue('--finish') || 'gloss';
  const postfx = argValue('--postfx');
  const rt = argValue('--rt');
  const realistic = process.argv.includes('--realistic');
  const lightRange = (argValue('--light-range') || '').split(',').map(Number).filter((v) => !Number.isNaN(v));
  const exposureRange = (argValue('--exposure-range') || '').split(',').map(Number).filter((v) => !Number.isNaN(v));

  const rng = mulberry32(seed);
  const dirs = {
    imagesTrain: path.join(out, 'images', 'train'),
    imagesVal: path.join(out, 'images', 'val'),
    labelsTrain: path.join(out, 'labels', 'train'),
    labelsVal: path.join(out, 'labels', 'val'),
  };
  for (const d of Object.values(dirs)) ensureDir(d);
  for (const d of Object.values(dirs)) cleanOld(d, /^moto_/);

  const { server, port } = await startServer();
  console.log(`[moto-dataset] server http://127.0.0.1:${port}`);

  const browser = await puppeteer.launch({
    executablePath: findEdge(),
    headless: true,
    args: [
      '--no-sandbox',
      '--disable-dev-shm-usage',
      '--enable-webgl',
      '--ignore-gpu-blocklist',
      '--use-gl=angle',
      '--use-angle=d3d11',
      '--hide-scrollbars',
      '--force-device-scale-factor=1',
      '--disable-background-timer-throttling',
    ],
  });

  const manifest = [];
  const classCounts = new Array(CLASS_NAMES.length).fill(0);
  let boxesTotal = 0;

  try {
    const page = await browser.newPage();
    page.on('pageerror', (e) => console.error('[pageerror]', e.message));
    await page.setViewport({ width, height, deviceScaleFactor: 1 });
    const renderQuery = new URLSearchParams({ w: String(width), h: String(height) });
    renderQuery.set('quality', realistic ? 'ultra' : quality);
    if (ss) renderQuery.set('ss', ss);
    renderQuery.set('finish', finish);
    if (postfx != null) renderQuery.set('postfx', postfx);
    if (rt != null) renderQuery.set('rt', rt);
    else if (realistic) renderQuery.set('rt', '1');
    await page.goto(`http://127.0.0.1:${port}/dataset.html?${renderQuery.toString()}`, {
      waitUntil: 'load',
      timeout: 60000,
    });
    await page.waitForFunction('window.__ready === true', { timeout: 180000 });
    const presets = await page.evaluate(() => Object.keys(window.__DATASET.presets));
    const linePresets = ['front_line', 'front_line', 'front_line', 'side_wide', 'side_wide', 'side_close', 'front_angled', 'upper_tier', 'lower_tier']
      .filter((p) => presets.includes(p));

    const valCount = Math.max(1, Math.round(count * valRatio));
    const valSet = new Set();
    while (valSet.size < valCount) valSet.add(Math.floor(rng() * count));

    const twoCam = process.argv.includes('--two-cam');
    const TWO_CAM_PRESETS = [
      { pos: [-0.30, 2.15, -1.75], target: [0, 1.54, 0], fov: 44 },
      { pos: [0.30, 2.15, 1.75], target: [0, 1.54, 0], fov: 44 },
    ];

    const started = Date.now();
    for (let i = 0; i < count; i++) {
      const split = valSet.has(i) ? 'val' : 'train';
      const isLine = twoCam ? true : rng() < lineRatio;
      const isNegative = twoCam ? false : rng() < negativeRatio;
      const palette = twoCam ? 'cream' : pickPalette(rng);
      // Lấy mẫu đều trên toàn bộ vòng lặp 55s của scene.js (bản cũ rand(0, 10) bỏ mất 45s -> 4 class bị 0 ảnh!).
      const t = twoCam
        ? (Math.floor(i / 2) / Math.max(1, Math.ceil(count / 2))) * 55
        : rand(rng, 0, 55);

      let camera;
      if (twoCam) {
        const p = TWO_CAM_PRESETS[i % 2];
        const posJit = 0.02;
        const tgtJit = 0.015;
        camera = {
          pos: p.pos.map((v) => +(v + rand(rng, -posJit, posJit)).toFixed(4)),
          target: p.target.map((v) => +(v + rand(rng, -tgtJit, tgtJit)).toFixed(4)),
          fov: +(p.fov + rand(rng, -0.5, 0.5)).toFixed(2),
        };
      } else if (isLine) {
        const preset = pick(rng, linePresets);
        const p = await page.evaluate((key) => window.__DATASET.presets[key], preset);
        const posJit = 0.09;
        const tgtJit = 0.06;
        camera = {
          pos: p.pos.map((v) => +(v + rand(rng, -posJit, posJit)).toFixed(4)),
          target: p.target.map((v) => +(v + rand(rng, -tgtJit, tgtJit)).toFixed(4)),
          fov: Math.max(24, Math.min(75, p.fov + rand(rng, -2.5, 2.5))),
        };
      } else {
        const radius = rand(rng, 1.3, 4.2);
        const azimuth = rand(rng, -Math.PI, Math.PI);
        const elevation = rand(rng, -0.05, 1.05);
        const target = [rand(rng, -0.4, 0.4), rand(rng, 1.1, 1.7), rand(rng, -0.2, 0.2)];
        camera = {
          pos: [
            +(target[0] + Math.cos(elevation) * Math.sin(azimuth) * radius).toFixed(4),
            +(target[1] + Math.sin(elevation) * radius).toFixed(4),
            +(target[2] + Math.cos(elevation) * Math.cos(azimuth) * radius).toFixed(4),
          ],
          target: target.map((v) => +v.toFixed(4)),
          fov: rand(rng, 30, 65),
        };
      }

      const minLight = lightRange.length === 2 ? lightRange[0] : 0.55;
      const maxLight = lightRange.length === 2 ? lightRange[1] : 1.45;
      const minExp = exposureRange.length === 2 ? exposureRange[0] : 0.8;
      const maxExp = exposureRange.length === 2 ? exposureRange[1] : 1.35;
      const look = {
        light: +rand(rng, minLight, maxLight).toFixed(3),
        exposure: +rand(rng, minExp, maxExp).toFixed(3),
      };

      const cfg = {
        t: +t.toFixed(4),
        palette,
        showParts: !isNegative,
        camera,
        look,
        jpegQuality,
        labelFilter: { minSide: 6, minArea: 80, minVisible: 0.35, maxSideRatio: 0.85 },
      };

      const result = await page.evaluate((c) => window.__DATASET.applyShot(c), cfg);
      const boxes = (result.boxes || []).filter((b) => b && b.yolo && b.yolo.w > 0.002 && b.yolo.h > 0.002);
      if (!isNegative && boxes.length === 0) {
        console.warn(`[moto-dataset] skip ${i}: no visible box`);
        continue;
      }

      const base = `moto_${String(i).padStart(5, '0')}_${isLine ? 'line' : 'orbit'}`;
      const imgDir = split === 'val' ? dirs.imagesVal : dirs.imagesTrain;
      const lblDir = split === 'val' ? dirs.labelsVal : dirs.labelsTrain;
      fs.writeFileSync(path.join(imgDir, base + '.jpg'), Buffer.from(result.img, 'base64'));

      const lines = boxes.map((b) => {
        const y = b.yolo;
        const cx = Math.min(1, Math.max(0, y.cx));
        const cy = Math.min(1, Math.max(0, y.cy));
        const bw = Math.min(1, Math.max(0.001, y.w));
        const bh = Math.min(1, Math.max(0.001, y.h));
        return `${b.classId} ${cx.toFixed(6)} ${cy.toFixed(6)} ${bw.toFixed(6)} ${bh.toFixed(6)}`;
      });
      fs.writeFileSync(path.join(lblDir, base + '.txt'), lines.length ? lines.join('\n') + '\n' : '');

      for (const b of boxes) classCounts[b.classId] = (classCounts[b.classId] || 0) + 1;
      boxesTotal += boxes.length;
      manifest.push({
        file: base + '.jpg',
        split,
        mode: isLine ? 'line' : 'orbit',
        palette: Array.isArray(palette) ? palette.join(',') : palette,
        t: cfg.t,
        camera,
        boxes: boxes.map((b) => ({ classId: b.classId, className: b.className, ...b.yolo, visibleRatio: +b.visibleRatio.toFixed(3) })),
      });

      if ((i + 1) % 50 === 0 || i === count - 1) {
        console.log(`[moto-dataset] ${i + 1}/${count} (boxes=${boxesTotal}, ${((Date.now() - started) / 1000).toFixed(0)}s)`);
      }
    }

    const names = CLASS_NAMES.map((n, i) => `  ${i}: ${n}`).join('\n');
    const yaml = `# Synthetic motorcycle body parts dataset (auto-labelled from 3D models)\npath: ${out.replace(/\\/g, '/')}\ntrain: images/train\nval: images/val\n\nnames:\n${names}\n`;
    fs.writeFileSync(path.join(out, 'dataset.yaml'), yaml);
    fs.writeFileSync(
      path.join(out, 'manifest.json'),
      JSON.stringify(
        {
          seed,
          width,
          height,
          count: manifest.length,
          boxes: boxesTotal,
          classNames: CLASS_NAMES,
          classCounts,
          items: manifest,
        },
        null,
        2
      )
    );

    const trainCount = manifest.filter((m) => m.split === 'train').length;
    const valCount2 = manifest.filter((m) => m.split === 'val').length;
    console.log(`[moto-dataset] done: ${manifest.length} images (train=${trainCount}, val=${valCount2}), boxes=${boxesTotal}`);
    console.log(`[moto-dataset] per class: ${CLASS_NAMES.map((n, i) => `${n}=${classCounts[i] || 0}`).join(', ')}`);
    console.log(`[moto-dataset] out: ${out}`);
    console.log(`[moto-dataset] yaml: ${path.join(out, 'dataset.yaml')}`);
  } finally {
    await browser.close();
    server.close();
  }
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});
