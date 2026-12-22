// Headless renderer: drives the Three.js scene in Microsoft Edge (SwiftShader WebGL),
// captures one PNG per frame and encodes the result with ffmpeg.
//
// Usage:
//   node render.mjs                # render data/sample_conveyor.mp4 + assets/models/soda_can.glb
//   node render.mjs --keep-frames  # keep the raw PNG frames in tools/conveyor3d/out/frames
//   node render.mjs --dataset 600  # write a YOLO dataset into data/dataset (images/ + labels/)

import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { spawn } from 'node:child_process';
import puppeteer from 'puppeteer-core';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(__dirname, '..', '..');
const OUT = path.join(__dirname, 'out');
const FRAMES_DIR = path.join(OUT, 'frames');
const KEEP_FRAMES = process.argv.includes('--keep-frames');
const PREVIEW_ONLY = process.argv.includes('--preview');

function argValue(name) {
  const args = process.argv.slice(2);
  const idx = args.indexOf(name);
  if (idx >= 0 && idx + 1 < args.length) return args[idx + 1];
  const hit = args.find((a) => a.startsWith(name + '='));
  return hit ? hit.slice(name.length + 1) : null;
}

const DATASET_COUNT = Number(argValue('--dataset') || 0);

const MIME = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.png': 'image/png',
  '.glb': 'model/gltf-binary',
};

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

function findFfmpeg() {
  const candidates = [
    process.env.FFMPEG_PATH,
    process.env.LOCALAPPDATA + '\\Microsoft\\WinGet\\Links\\ffmpeg.exe',
    'C:\\ffmpeg\\bin\\ffmpeg.exe',
  ].filter(Boolean);
  for (const c of candidates) if (fs.existsSync(c)) return c;
  return 'ffmpeg'; // relies on PATH
}

function startServer() {
  const server = http.createServer((req, res) => {
    const urlPath = decodeURIComponent(new URL(req.url, 'http://x').pathname);
    const filePath = path.join(__dirname, urlPath === '/' ? 'index.html' : urlPath);
    if (!filePath.startsWith(__dirname)) {
      res.writeHead(403).end('forbidden');
      return;
    }
    fs.readFile(filePath, (err, data) => {
      if (err) {
        res.writeHead(404).end('not found');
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

function run(cmd, args, opts = {}) {
  return new Promise((resolve, reject) => {
    const p = spawn(cmd, args, { stdio: ['ignore', 'pipe', 'pipe'], ...opts });
    let err = '';
    p.stderr.on('data', (d) => (err += d.toString()));
    p.stdout.on('data', () => {});
    p.on('error', reject);
    p.on('close', (code) => (code === 0 ? resolve() : reject(new Error(`${cmd} exited ${code}\n${err.slice(-3000)}`))));
  });
}

async function renderDataset(page, count) {
  const datasetDir = path.join(ROOT, 'data', 'dataset');
  const dirs = {
    trainImg: path.join(datasetDir, 'images', 'train'),
    trainLbl: path.join(datasetDir, 'labels', 'train'),
    valImg: path.join(datasetDir, 'images', 'val'),
    valLbl: path.join(datasetDir, 'labels', 'val'),
  };

  fs.rmSync(datasetDir, { recursive: true, force: true });
  for (const dir of Object.values(dirs)) fs.mkdirSync(dir, { recursive: true });

  const valEvery = count >= 100 ? 10 : Math.max(3, Math.round(count / 10));
  let totalBoxes = 0;
  let emptyLabels = 0;
  const started = Date.now();

  for (let i = 0; i < count; i++) {
    const { jpg, boxes } = await page.evaluate((seed) => window.__datasetFrame(seed), i + 1);
    const isVal = i % valEvery === 0;
    const name = `img_${String(i).padStart(5, '0')}`;

    fs.writeFileSync(path.join(isVal ? dirs.valImg : dirs.trainImg, name + '.jpg'), Buffer.from(jpg, 'base64'));

    const lines = [];
    for (const b of boxes) {
      const w = b.x2 - b.x1;
      const h = b.y2 - b.y1;
      const cx = (b.x1 + b.x2) / 2 / 1280;
      const cy = (b.y1 + b.y2) / 2 / 720;
      if (w < 12 || h < 16 || cx < 0 || cx > 1 || cy < 0 || cy > 1) continue;
      lines.push(`0 ${cx.toFixed(6)} ${cy.toFixed(6)} ${(w / 1280).toFixed(6)} ${(h / 720).toFixed(6)}`);
    }

    if (lines.length === 0) emptyLabels++;
    totalBoxes += lines.length;
    fs.writeFileSync(path.join(isVal ? dirs.valLbl : dirs.trainLbl, name + '.txt'), lines.join('\n') + (lines.length ? '\n' : ''));

    if (i % 25 === 0 || i === count - 1) {
      const pct = (((i + 1) / count) * 100).toFixed(0);
      console.log(`[dataset] ${i + 1}/${count} (${pct}%) - ${totalBoxes} boxes`);
    }
  }

  console.log(`[dataset] done: ${count} images (${Math.ceil(count / valEvery) - 1} val) in ` +
    `${((Date.now() - started) / 1000).toFixed(1)}s`);
  console.log(`[dataset] boxes: ${totalBoxes}, empty labels: ${emptyLabels}`);
  console.log(`[dataset] -> ${path.relative(ROOT, datasetDir)}`);
}

async function main() {
  fs.mkdirSync(FRAMES_DIR, { recursive: true });
  for (const f of fs.readdirSync(FRAMES_DIR)) fs.rmSync(path.join(FRAMES_DIR, f), { force: true });
  fs.mkdirSync(path.join(ROOT, 'assets', 'models'), { recursive: true });

  const { server, port } = await startServer();
  console.log(`[render] static server on http://127.0.0.1:${port}`);

  const browser = await puppeteer.launch({
    executablePath: findEdge(),
    headless: true,
    args: [
      '--no-sandbox',
      '--disable-dev-shm-usage',
      '--enable-unsafe-swiftshader',
      '--use-angle=swiftshader',
      '--hide-scrollbars',
      '--force-device-scale-factor=1',
      '--disable-background-timer-throttling',
    ],
  });

  try {
    const page = await browser.newPage();
    page.on('console', (m) => console.log('[page]', m.text()));
    page.on('pageerror', (e) => console.error('[pageerror]', e.message));
    await page.setViewport({ width: 1280, height: 720, deviceScaleFactor: 1 });
    await page.goto(`http://127.0.0.1:${port}/index.html`, { waitUntil: 'load', timeout: 60000 });
    await page.waitForFunction('window.__ready === true', { timeout: 120000 });

    const info = await page.evaluate(() => window.__SCENE);
    console.log(`[render] scene: ${info.frames} frames @ ${info.fps} fps (${info.duration}s)`);

    if (DATASET_COUNT > 0) {
      await renderDataset(page, DATASET_COUNT);
      return;
    }

    // 1) export a reusable GLB model of the can
    const glbB64 = await page.evaluate(() => window.__exportCanGLB());
    const glbPath = path.join(ROOT, 'assets', 'models', 'soda_can.glb');
    fs.writeFileSync(glbPath, Buffer.from(glbB64, 'base64'));
    console.log(`[render] model  -> ${path.relative(ROOT, glbPath)} (${(fs.statSync(glbPath).size / 1024).toFixed(0)} KB)`);

    // 2) render frames
    const started = Date.now();
    const truth = [];
    const framesToRender = PREVIEW_ONLY ? 1 : info.frames;
    for (let i = 0; i < framesToRender; i++) {
      const t = (PREVIEW_ONLY ? 2.5 : i / info.fps);
      const b64 = await page.evaluate((tArg) => window.__renderAt(tArg), t);
      fs.writeFileSync(path.join(FRAMES_DIR, `frame_${String(i).padStart(4, '0')}.png`), Buffer.from(b64, 'base64'));

      const boxes = await page.evaluate((tArg) => window.__truth(tArg), t);
      truth.push({ frame: i, time: Number(t.toFixed(3)), boxes });

      if (i % 30 === 0 || i === framesToRender - 1) {
        const pct = (((i + 1) / framesToRender) * 100).toFixed(0);
        console.log(`[render] frame ${i + 1}/${framesToRender} (${pct}%)`);
      }
    }
    console.log(`[render] frames done in ${((Date.now() - started) / 1000).toFixed(1)}s`);

    fs.writeFileSync(path.join(OUT, 'truth.json'), JSON.stringify(truth, null, 2));
    fs.copyFileSync(path.join(FRAMES_DIR, 'frame_0000.png'), path.join(ROOT, 'assets', 'preview.png'));

    if (PREVIEW_ONLY) {
      console.log('[render] preview mode: skipping video encode');
      return;
    }

    // 3) encode
    const outVideo = path.join(ROOT, 'data', 'sample_conveyor.mp4');
    fs.mkdirSync(path.dirname(outVideo), { recursive: true });
    await run(findFfmpeg(), [
      '-y',
      '-framerate', String(info.fps),
      '-i', path.join(FRAMES_DIR, 'frame_%04d.png'),
      '-c:v', 'libx264',
      '-preset', 'slow',
      '-crf', '18',
      '-pix_fmt', 'yuv420p',
      '-movflags', '+faststart',
      outVideo,
    ]);
    console.log(`[render] video  -> ${path.relative(ROOT, outVideo)} (${(fs.statSync(outVideo).size / 1024 / 1024).toFixed(1)} MB)`);
  } finally {
    await browser.close();
    server.close();
  }

  if (!KEEP_FRAMES) {
    fs.rmSync(FRAMES_DIR, { recursive: true, force: true });
    console.log('[render] removed raw frames (use --keep-frames to keep them)');
  }
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});
