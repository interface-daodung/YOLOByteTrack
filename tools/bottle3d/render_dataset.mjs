// Synthetic YOLO dataset generator for rounded-bottle.glb (1 class: rounded_bottle).
//
// Usage:
//   node tools/bottle3d/render_dataset.mjs --count 200
//   node tools/bottle3d/render_dataset.mjs --count 200 --out data/bottle_dataset --width 640 --height 480 --val-ratio 0.2

import fs from 'node:fs';
import path from 'node:path';
import { ROOT, startServer, launchBrowser } from './_browser.mjs';

const CLASS_NAME = 'rounded_bottle';

function argValue(name, fallback = null) {
  const args = process.argv.slice(2);
  const idx = args.indexOf(name);
  if (idx >= 0 && idx + 1 < args.length && !args[idx + 1].startsWith('--')) return args[idx + 1];
  const hit = args.find((a) => a.startsWith(name + '='));
  return hit ? hit.slice(name.length + 1) : fallback;
}

function mulberry32(seed) {
  let a = seed >>> 0;
  return () => {
    let t = (a += 0x6d2b79f5);
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

function toYoloLines(boxes, imgW, imgH) {
  const lines = [];
  for (const b of boxes) {
    const cx = ((b.x0 + b.x1) * 0.5) / imgW;
    const cy = ((b.y0 + b.y1) * 0.5) / imgH;
    const bw = (b.x1 - b.x0) / imgW;
    const bh = (b.y1 - b.y0) / imgH;
    if (bw <= 0.01 || bh <= 0.01) continue;
    lines.push(`0 ${cx.toFixed(6)} ${cy.toFixed(6)} ${bw.toFixed(6)} ${bh.toFixed(6)}`);
  }
  return lines.join('\n') + (lines.length ? '\n' : '');
}

async function main() {
  const count = parseInt(argValue('--count', '200'), 10);
  const width = parseInt(argValue('--width', '640'), 10);
  const height = parseInt(argValue('--height', '480'), 10);
  const valRatio = parseFloat(argValue('--val-ratio', '0.2'));
  const seed = parseInt(argValue('--seed', '20261226'), 10);
  const outRel = argValue('--out', 'data/bottle_dataset');
  const outDir = path.isAbsolute(outRel) ? outRel : path.join(ROOT, outRel);

  for (const sp of ['train', 'val']) {
    fs.mkdirSync(path.join(outDir, 'images', sp), { recursive: true });
    fs.mkdirSync(path.join(outDir, 'labels', sp), { recursive: true });
  }
  fs.writeFileSync(path.join(outDir, 'classes.txt'), CLASS_NAME + '\n', 'utf-8');
  fs.writeFileSync(
    path.join(outDir, 'data.yaml'),
    `path: ${outDir.replace(/\\/g, '/')}\ntrain: images/train\nval: images/val\nnc: 1\nnames: ['${CLASS_NAME}']\n`,
    'utf-8'
  );

  const rng = mulberry32(seed);
  const modes = [
    'conveyor_oblique',
    'conveyor_oblique',
    'conveyor_multi',
    'conveyor_multi',
    'conveyor_top',
    'wood_desk',
    'close_orbit',
  ];

  const { server, port } = await startServer();
  const browser = await launchBrowser();
  const t0 = Date.now();

  try {
    const page = await browser.newPage();
    page.on('console', (msg) => {
      if (msg.type() === 'error') console.error('[page]', msg.text());
    });
    await page.setViewport({ width, height, deviceScaleFactor: 1 });
    await page.goto(`http://127.0.0.1:${port}/scene.html?w=${width}&h=${height}`, { waitUntil: 'domcontentloaded' });
    await page.waitForFunction(() => window.__ready === true || !!window.__initError, { timeout: 60000 });
    const initErr = await page.evaluate(() => window.__initError || null);
    if (initErr) throw new Error('Scene init failed: ' + initErr);

    let saved = 0;
    let trainCount = 0;
    let valCount = 0;
    let totalBoxes = 0;
    let shotIdx = 0;

    while (saved < count) {
      const mode = modes[Math.floor(rng() * modes.length)];
      const shotSeed = (seed + shotIdx * 7919) >>> 0;
      shotIdx++;

      const result = await page.evaluate((opts) => {
        const res = window.__APP.setDatasetShot(opts);
        const canvas = document.getElementById('c');
        const dataUrl = canvas.toDataURL('image/jpeg', 0.92);
        return { ...res, dataUrl };
      }, { seed: shotSeed, mode });

      if (!result.boxes || result.boxes.length === 0) continue;

      const split = saved < Math.round(count * valRatio) ? 'val' : 'train';
      const stem = `bottle_${String(saved).padStart(4, '0')}_${mode}`;
      const imgPath = path.join(outDir, 'images', split, `${stem}.jpg`);
      const lblPath = path.join(outDir, 'labels', split, `${stem}.txt`);

      const b64 = result.dataUrl.slice(result.dataUrl.indexOf(',') + 1);
      fs.writeFileSync(imgPath, Buffer.from(b64, 'base64'));
      fs.writeFileSync(lblPath, toYoloLines(result.boxes, width, height), 'utf-8');

      saved++;
      totalBoxes += result.boxes.length;
      if (split === 'val') valCount++;
      else trainCount++;

      if (saved % 25 === 0 || saved === count) {
        const elapsed = ((Date.now() - t0) / 1000).toFixed(1);
        console.log(`[dataset] ${saved}/${count} (train=${trainCount}, val=${valCount}, boxes=${totalBoxes}) ${elapsed}s`);
      }
    }
    console.log(`[done] saved ${saved} synthetic images (${totalBoxes} boxes) -> ${outDir}`);
  } finally {
    await browser.close();
    server.close();
  }
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});
