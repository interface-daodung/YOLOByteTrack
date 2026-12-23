import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import puppeteer from 'puppeteer-core';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(__dirname, '..', '..');

const MIME = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.png': 'image/png',
  '.glb': 'model/gltf-binary',
};

function findBrowser() {
  const candidates = [
    'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe',
    'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe',
    process.env.EDGE_PATH,
    'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
    'C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe',
    process.env.LOCALAPPDATA ? path.join(process.env.LOCALAPPDATA, 'Google\\Chrome\\Application\\chrome.exe') : '',
  ].filter(Boolean);
  for (const c of candidates) if (fs.existsSync(c)) return c;
  throw new Error('No Edge/Chrome found. Set EDGE_PATH.');
}

function startServer() {
  const server = http.createServer((req, res) => {
    const urlPath = decodeURIComponent(new URL(req.url, 'http://x').pathname);
    const filePath = path.join(ROOT, urlPath === '/' ? 'tools/conveyor3d/moto_dataset.html' : urlPath);
    if (!filePath.startsWith(ROOT)) { res.writeHead(403).end('forbidden'); return; }
    fs.readFile(filePath, (err, data) => {
      if (err) { res.writeHead(404).end('not found: ' + urlPath); return; }
      res.writeHead(200, { 'Content-Type': MIME[path.extname(filePath)] || 'application/octet-stream' });
      res.end(data);
    });
  });
  return new Promise((resolve, reject) => {
    server.on('error', reject);
    server.listen(0, '127.0.0.1', () => resolve({ server, port: server.address().port }));
  });
}

function parseArgs() {
  const args = process.argv.slice(2);
  const get = (name, def) => {
    const i = args.indexOf(name);
    return i >= 0 && args[i + 1] ? args[i + 1] : def;
  };
  const outVal = get('--out', 'data/dataset');
  const modelsDirVal = get('--models-dir', 'assets/models/moto_parts');
  return {
    out: path.isAbsolute(outVal) ? outVal : path.resolve(ROOT, outVal),
    modelsDir: path.isAbsolute(modelsDirVal) ? modelsDirVal : path.resolve(ROOT, modelsDirVal),
    count: parseInt(get('--count', '2400'), 10),
    size: parseInt(get('--size', '640'), 10),
    valRatio: parseFloat(get('--val-ratio', '0.2')),
    beltRatio: parseFloat(get('--belt-ratio', '0.40')),
    seed: parseInt(get('--seed', '42'), 10),
    clean: args.includes('--clean'),
    cpu: args.includes('--cpu'),
  };
}

function mulberry32(a) {
  return function () {
    let t = a += 0x6D2B79F5;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}
const pick = (rng, arr) => arr[Math.floor(rng() * arr.length)];
const rand = (rng, min, max) => min + rng() * (max - min);
const randInt = (rng, min, max) => Math.floor(rand(rng, min, max + 1));
function ensureDir(p) { fs.mkdirSync(p, { recursive: true }); }

function discoverModels(modelsDir) {
  const files = fs.readdirSync(modelsDir)
    .filter((f) => f.toLowerCase().endsWith('.glb'))
    .sort();
  if (files.length === 0) throw new Error(`No .glb files found in ${modelsDir}`);
  return files.map((file, idx) => {
    const abs = path.join(modelsDir, file);
    const rel = path.relative(ROOT, abs).replace(/\\/g, '/');
    const name = path.basename(file, path.extname(file)).replace(/^\d+_/, '');
    return { classId: idx, name, file, url: '/' + rel };
  });
}

async function main() {
  const opts = parseArgs();
  const rng = mulberry32(opts.seed);
  const models = discoverModels(opts.modelsDir);
  console.log(`[moto-dataset] discovered ${models.length} models in ${opts.modelsDir}`);
  for (const m of models) console.log(`  ${m.classId}: ${m.name} (${m.file})`);

  const imagesTrain = path.join(opts.out, 'images', 'train');
  const imagesVal = path.join(opts.out, 'images', 'val');
  const labelsTrain = path.join(opts.out, 'labels', 'train');
  const labelsVal = path.join(opts.out, 'labels', 'val');
  for (const d of [imagesTrain, imagesVal, labelsTrain, labelsVal]) ensureDir(d);

  if (opts.clean) {
    for (const d of [imagesTrain, imagesVal, labelsTrain, labelsVal]) {
      for (const f of fs.readdirSync(d)) fs.rmSync(path.join(d, f), { force: true });
    }
  }

  const { server, port } = await startServer();
  console.log(`[moto-dataset] server http://127.0.0.1:${port}`);

  const launchArgs = [
    '--no-sandbox',
    '--disable-dev-shm-usage',
    '--hide-scrollbars',
    '--force-device-scale-factor=1',
    '--disable-background-timer-throttling',
    ...(opts.cpu
      ? ['--enable-unsafe-swiftshader', '--use-angle=swiftshader']
      : ['--ignore-gpu-blocklist', '--enable-webgl', '--use-gl=angle', '--use-angle=d3d11']),
  ];
  console.log(`[moto-dataset] renderer backend: ${opts.cpu ? 'CPU (SwiftShader)' : 'GPU (ANGLE D3D11)'}`);

  const browser = await puppeteer.launch({
    executablePath: findBrowser(),
    headless: true,
    args: launchArgs,
  });

  const bgs = ['#1f242b', '#2a2f36', '#3a3f46', '#d8dce2', '#eceff3', '#b7c0ca', '#3b2f2f', '#233042', '#2f3a2f', '#444950'];
  const floors = ['#5a6068', '#707780', '#8a9199', '#a6adb5', '#4a4f56', '#7b6a5a', '#5f6d7a', '#63686f'];
  const beltBgs = ['#20242a', '#1c2026', '#2a2f36', '#252a30', '#313740'];
  const beltTints = ['#ffffff', '#e6e8ec', '#d4d8de', '#c8ccd2'];

  const manifest = [];
  const classCounts = new Array(models.length).fill(0);
  const startTime = Date.now();

  try {
    const page = await browser.newPage();
    page.on('pageerror', (e) => console.error('[pageerror]', e.message));
    await page.setViewport({ width: opts.size, height: opts.size, deviceScaleFactor: 1 });
    await page.goto(
      `http://127.0.0.1:${port}/tools/conveyor3d/moto_dataset.html?w=${opts.size}&h=${opts.size}`,
      { waitUntil: 'load', timeout: 60000 },
    );
    await page.waitForFunction('window.__ready === true', { timeout: 120000 });

    console.log('[moto-dataset] preloading GLB models...');
    const preloadInfo = await page.evaluate((ms) => window.__APP.preloadModels(ms), models);
    for (const p of preloadInfo) {
      console.log(`  loaded [${p.classId}] ${p.name} size=${p.size.join('x')}`);
    }

    const total = opts.count;
    const beltCount = Math.floor(total * opts.beltRatio);
    const singleCount = total - beltCount;
    const shots = [];

    // Single-part shots: balanced across all classes
    for (let i = 0; i < singleCount; i++) {
      const m = models[i % models.length];
      shots.push({
        mode: 'single',
        classId: m.classId,
        name: m.name,
        url: m.url,
        yawDeg: rand(rng, -180, 180),
        pitchDeg: rand(rng, -25, 70),
        rollDeg: rand(rng, -20, 20),
        fov: rand(rng, 28, 42),
        distFactor: rand(rng, 1.35, 2.35),
        camElevDeg: rand(rng, 8, 52),
        camAzimDeg: rand(rng, -35, 35),
        offsetX: rand(rng, -0.10, 0.10),
        offsetY: rand(rng, -0.08, 0.08),
        bg: pick(rng, bgs),
        floorColor: pick(rng, floors),
        wallColor: pick(rng, bgs),
        light: rand(rng, 0.65, 1.15),
        exposure: rand(rng, 0.78, 1.18),
        targetDim: 1.0,
      });
    }

    // Conveyor-belt multi-part shots: 2 to 5 random parts per image
    for (let i = 0; i < beltCount; i++) {
      const nItems = randInt(rng, 2, 5);
      const items = [];
      const xSlots = [];
      for (let k = 0; k < nItems; k++) {
        xSlots.push(-0.55 + (1.10 * (k + 0.5)) / nItems + rand(rng, -0.06, 0.06));
      }
      for (let k = 0; k < nItems; k++) {
        const m = pick(rng, models);
        items.push({
          classId: m.classId,
          name: m.name,
          url: m.url,
          x: xSlots[k],
          z: rand(rng, -0.15, 0.15),
          scale: rand(rng, 0.20, 0.34),
          yawDeg: rand(rng, -180, 180),
          pitchDeg: rand(rng, -12, 12),
          rollDeg: rand(rng, -10, 10),
        });
      }
      shots.push({
        mode: 'belt',
        name: 'conveyor',
        items,
        fov: rand(rng, 30, 44),
        camX: rand(rng, -0.25, 0.25),
        camY: rand(rng, 0.70, 1.35),
        camZ: rand(rng, 1.05, 1.75),
        lookX: rand(rng, -0.08, 0.08),
        lookY: rand(rng, 0.00, 0.08),
        lookZ: rand(rng, -0.06, 0.06),
        light: rand(rng, 0.65, 1.15),
        exposure: rand(rng, 0.78, 1.18),
        bg: pick(rng, beltBgs),
        floorColor: pick(rng, floors),
        wallColor: pick(rng, beltBgs),
        beltTint: pick(rng, beltTints),
        beltOffset: rand(rng, 0, 1),
      });
    }

    // Shuffle deterministically
    for (let i = shots.length - 1; i > 0; i--) {
      const j = Math.floor(rng() * (i + 1));
      [shots[i], shots[j]] = [shots[j], shots[i]];
    }

    const valCount = Math.max(1, Math.round(shots.length * opts.valRatio));
    const valSet = new Set();
    while (valSet.size < valCount) valSet.add(Math.floor(rng() * shots.length));

    let written = 0;
    let boxesTotal = 0;
    let skipped = 0;

    for (let i = 0; i < shots.length; i++) {
      const s = shots[i];
      const split = valSet.has(i) ? 'val' : 'train';
      const imgDir = split === 'val' ? imagesVal : imagesTrain;
      const lblDir = split === 'val' ? labelsVal : labelsTrain;
      const base = `${s.mode === 'belt' ? 'belt' : 'part'}_${String(i).padStart(4, '0')}_${s.name}`;

      const result = await page.evaluate((cfg) => {
        if (cfg.mode === 'belt') {
          window.__APP.renderConveyor(cfg);
        } else {
          window.__APP.renderSingle(cfg);
        }
        const boxes = window.__APP.getBoxes();
        const img = window.__APP.snapshotDataUrl();
        return { boxes, img };
      }, s);

      const boxes = (result.boxes || []).filter((b) => b && b.yolo && b.yolo.w > 0.015 && b.yolo.h > 0.015);
      if (boxes.length === 0) {
        skipped++;
        console.warn(`[moto-dataset] skip ${base}: no visible box`);
        continue;
      }

      fs.writeFileSync(path.join(imgDir, base + '.png'), Buffer.from(result.img, 'base64'));
      const lines = boxes.map((b) => {
        const y = b.yolo;
        const cx = Math.min(1, Math.max(0, y.cx));
        const cy = Math.min(1, Math.max(0, y.cy));
        const bw = Math.min(1, Math.max(0.001, y.w));
        const bh = Math.min(1, Math.max(0.001, y.h));
        classCounts[b.classId] = (classCounts[b.classId] || 0) + 1;
        return `${b.classId} ${cx.toFixed(6)} ${cy.toFixed(6)} ${bw.toFixed(6)} ${bh.toFixed(6)}`;
      });
      fs.writeFileSync(path.join(lblDir, base + '.txt'), lines.join('\n') + '\n');

      manifest.push({
        file: base + '.png',
        split,
        mode: s.mode,
        boxes: boxes.map((b) => ({
          classId: b.classId,
          name: b.name,
          ...b.yolo,
          visibleRatio: +(b.visibleRatio || 1).toFixed(3),
        })),
      });
      written++;
      boxesTotal += boxes.length;

      if (written % 100 === 0 || i === shots.length - 1) {
        const elapsed = ((Date.now() - startTime) / 1000).toFixed(1);
        console.log(`[moto-dataset] ${written}/${shots.length} (skipped=${skipped}, boxes=${boxesTotal}, elapsed=${elapsed}s)`);
      }
    }

    const yamlLines = [
      '# Auto-synthetic moto_parts dataset (generated from 3D GLB models)',
      `path: ${opts.out.replace(/\\/g, '/')}`,
      'train: images/train',
      'val: images/val',
      '',
      'names:',
      ...models.map((m) => `  ${m.classId}: ${m.name}`),
      '',
    ];
    fs.writeFileSync(path.join(opts.out, 'dataset.yaml'), yamlLines.join('\n'));
    fs.writeFileSync(
      path.join(opts.out, 'manifest.json'),
      JSON.stringify({
        seed: opts.seed,
        size: opts.size,
        count: written,
        skipped,
        boxes: boxesTotal,
        classes: models.map((m, idx) => ({ id: m.classId, name: m.name, file: m.file, boxes: classCounts[idx] })),
      }, null, 2),
    );

    const trainCount = manifest.filter((m) => m.split === 'train').length;
    const valCount2 = manifest.filter((m) => m.split === 'val').length;
    const totalElapsed = ((Date.now() - startTime) / 1000).toFixed(1);
    console.log(`[moto-dataset] DONE in ${totalElapsed}s: ${written} images (train=${trainCount}, val=${valCount2}, skipped=${skipped}), total boxes=${boxesTotal}`);
    console.log('[moto-dataset] class box counts:');
    for (const m of models) console.log(`  ${m.classId} ${m.name}: ${classCounts[m.classId]}`);
    console.log(`[moto-dataset] out: ${opts.out}`);
    console.log(`[moto-dataset] yaml: ${path.join(opts.out, 'dataset.yaml')}`);
  } finally {
    await browser.close();
    server.close();
  }
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});
