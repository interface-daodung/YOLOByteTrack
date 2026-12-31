// Auto-label every frame of data/paint_conveyor.mp4 from the 3D scene.
//
// The video is a deterministic render of this scene, so frame i at t = i/fps
// has the exact same geometry. Labels are projected from the 3D parts and
// written as JSON for scripts/eval_moto_video.py.
//
// Usage:
//   node tools/paintline3d/label_video.mjs
//   node tools/paintline3d/label_video.mjs --out data/moto_video_labels.json --preset side_wide

import fs from 'node:fs';
import path from 'node:path';
import { ROOT, startServer, launchBrowser } from './_browser.mjs';

function argValue(name) {
  const args = process.argv.slice(2);
  const idx = args.indexOf(name);
  if (idx >= 0 && idx + 1 < args.length && !args[idx + 1].startsWith('--')) return args[idx + 1];
  const hit = args.find((a) => a.startsWith(name + '='));
  return hit ? hit.slice(name.length + 1) : null;
}

const outVal = argValue('--out') || 'data/moto_video_labels.json';
const out = path.isAbsolute(outVal) ? outVal : path.resolve(ROOT, outVal);
const presetName = argValue('--preset') || 'front_line';
const fpsArg = argValue('--fps');
const durationArg = argValue('--duration');
const layoutArg = argValue('--layout') || 'standard';
const seedArg = argValue('--seed');
const width = parseInt(argValue('--width') || '1280', 10);
const height = parseInt(argValue('--height') || '720', 10);

const { server, port } = await startServer();
const browser = await launchBrowser();
try {
  const page = await browser.newPage();
  page.on('pageerror', (e) => console.error('[pageerror]', e.message));
  await page.setViewport({ width, height, deviceScaleFactor: 1 });
  const q = new URLSearchParams({ w: String(width), h: String(height), layout: layoutArg });
  if (seedArg) q.set('seed', seedArg);
  await page.goto(`http://127.0.0.1:${port}/dataset.html?${q.toString()}`, { waitUntil: 'load', timeout: 60000 });
  await page.waitForFunction('window.__ready === true', { timeout: 180000 });

  // Lấy đúng thông số của scene (fps / độ dài loop) nếu CLI không chỉ định.
  const timing = await page.evaluate(() => ({
    fps: window.__DATASET.fps,
    duration: window.__DATASET.duration,
    layout: window.__DATASET.layout,
    seed: window.__DATASET.seed,
    totalParts: window.__DATASET.totalParts,
    manifest: window.__DATASET.manifest,
  }));
  const fps = Number(fpsArg || timing.fps || 60);
  const duration = Number(durationArg || timing.duration || 15);

  const preset = await page.evaluate((key) => window.__DATASET.presets[key], presetName);
  if (!preset) throw new Error(`Unknown preset: ${presetName}`);

  const frames = Math.round(fps * duration);
  const items = [];
  const classCounts = {};
  for (let f = 0; f < frames; f++) {
    const boxes = await page.evaluate(
      (cfg) => window.__DATASET.labelFrame(cfg),
      {
        t: f / fps,
        showParts: true,
        camera: { pos: preset.pos, target: preset.target, fov: preset.fov },
        look: {},
        labelFilter: { minSide: 6, minArea: 60, minVisible: 0.45, maxSideRatio: 0.9 },
      }
    );
    for (const b of boxes) classCounts[b.classId] = (classCounts[b.classId] || 0) + 1;
    items.push({
      frame: f,
      boxes: boxes.map((b) => ({
        classId: b.classId,
        className: b.className,
        x1: +b.x1.toFixed(2),
        y1: +b.y1.toFixed(2),
        x2: +b.x2.toFixed(2),
        y2: +b.y2.toFixed(2),
      })),
    });
    if ((f + 1) % 30 === 0) console.log(`[label-video] ${f + 1}/${frames}`);
  }

  fs.mkdirSync(path.dirname(out), { recursive: true });
  fs.writeFileSync(
    out,
    JSON.stringify({
      video: 'data/paint_conveyor.mp4',
      width,
      height,
      fps,
      frames,
      preset: presetName,
      layout: timing.layout,
      seed: timing.seed,
      totalParts: timing.totalParts,
      manifest: timing.manifest,
      classCounts,
      items,
    }, null, 0)
  );
  console.log(`[label-video] done: ${frames} frames -> ${out}`);
} finally {
  await browser.close();
  server.close();
}
