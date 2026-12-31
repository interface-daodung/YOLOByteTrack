// Demo conveyor belt counting video renderer for rounded-bottle.glb.
// Renders clean MP4 frames via headless Edge + Three.js and pipes directly to ffmpeg.
// Also exports per-frame ground-truth bounding boxes to data/bottle_video_labels.json.
//
// Usage:
//   node tools/bottle3d/render_video.mjs
//   node tools/bottle3d/render_video.mjs --duration 14 --fps 30 --width 1280 --height 720 --out data/bottle_conveyor.mp4

import fs from 'node:fs';
import path from 'node:path';
import { spawn } from 'node:child_process';
import { ROOT, startServer, launchBrowser } from './_browser.mjs';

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

// Schedule bottles entering from left (x = -7.2) and exiting right (x = +7.2) across the video.
function buildBottleSchedule(duration, speed, seed) {
  const rng = mulberry32(seed);
  const items = [];
  let id = 1;
  let t = 0.0;
  while (t < duration + 2.5) {
    // Occasionally send a pair slightly staggered in Z (top/bottom lanes).
    const pair = rng() < 0.30;
    if (pair) {
      items.push({
        id: id++,
        enterX: -6.8 - rng() * 0.6,
        z: -0.72 + (rng() - 0.5) * 0.25,
        ry: rng() * Math.PI * 2,
        startTime: t,
        scale: 0.96 + rng() * 0.08,
      });
      items.push({
        id: id++,
        enterX: -7.1 - rng() * 0.9,
        z: 0.72 + (rng() - 0.5) * 0.25,
        ry: rng() * Math.PI * 2,
        startTime: t + 0.15 + rng() * 0.25,
        scale: 0.96 + rng() * 0.08,
      });
      t += 1.55 + rng() * 0.45;
    } else {
      items.push({
        id: id++,
        enterX: -6.8,
        z: (rng() - 0.5) * 1.65,
        ry: rng() * Math.PI * 2,
        startTime: t,
        scale: 0.96 + rng() * 0.08,
      });
      t += 0.95 + rng() * 0.55;
    }
  }
  return items.map((it) => ({ ...it, speed }));
}

async function main() {
  const width = parseInt(argValue('--width', '1280'), 10);
  const height = parseInt(argValue('--height', '720'), 10);
  const fps = parseInt(argValue('--fps', '30'), 10);
  const duration = parseFloat(argValue('--duration', '12'), 10);
  const speed = parseFloat(argValue('--speed', '2.4'), 10); // world units / second
  const seed = parseInt(argValue('--seed', '42'), 10);
  const variant = argValue('--variant', 'dark');
  const outRel = argValue('--out', 'data/bottle_conveyor.mp4');
  const labelsRel = argValue('--labels', 'data/bottle_video_labels.json');

  const outVideo = path.isAbsolute(outRel) ? outRel : path.join(ROOT, outRel);
  const outLabels = path.isAbsolute(labelsRel) ? labelsRel : path.join(ROOT, labelsRel);
  fs.mkdirSync(path.dirname(outVideo), { recursive: true });
  fs.mkdirSync(path.dirname(outLabels), { recursive: true });

  const totalFrames = Math.round(duration * fps);
  const schedule = buildBottleSchedule(duration, speed, seed);
  // Pre-warm bottles already on the left edge at t=0.
  for (const it of schedule) {
    it.x0 = it.enterX - it.startTime * it.speed + 2.8;
  }

  console.log(`[video] ${width}x${height} @ ${fps}fps, ${duration}s (${totalFrames} frames), variant=${variant} -> ${outVideo}`);

  const { server, port } = await startServer();
  const browser = await launchBrowser();

  const ffmpeg = spawn(
    'ffmpeg',
    [
      '-y',
      '-f', 'image2pipe',
      '-vcodec', 'mjpeg',
      '-framerate', String(fps),
      '-i', 'pipe:0',
      '-c:v', 'libx264',
      '-pix_fmt', 'yuv420p',
      '-crf', '20',
      '-preset', 'medium',
      '-movflags', '+faststart',
      outVideo,
    ],
    { stdio: ['pipe', 'ignore', 'pipe'] }
  );

  let ffmpegErr = '';
  ffmpeg.stderr.on('data', (d) => {
    ffmpegErr += d.toString();
  });

  const frameLabels = [];
  const t0 = Date.now();
  const crossedIds = new Set();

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

    for (let f = 0; f < totalFrames; f++) {
      const t = f / fps;
      const beltOffset = t * speed;
      const activeItems = [];
      for (const it of schedule) {
        const x = it.x0 + t * it.speed;
        if (x < -8.2 || x > 8.2) continue;
        if (x >= 0.0) crossedIds.add(it.id);
        activeItems.push({
          id: it.id,
          x,
          z: it.z,
          ry: it.ry,
          scale: it.scale,
        });
      }

      const res = await page.evaluate(
        (opts) => {
          const boxes = window.__APP.setConveyorFrame(opts);
          const canvas = document.getElementById('c');
          return { boxes, dataUrl: canvas.toDataURL('image/jpeg', 0.94) };
        },
        {
          variant,
          beltOffset,
          cameraPos: [0, 4.9, 2.35],
          lookAt: [0, 0.05, 0],
          fov: 40,
          items: activeItems,
        }
      );

      const buf = Buffer.from(res.dataUrl.slice(res.dataUrl.indexOf(',') + 1), 'base64');
      if (!ffmpeg.stdin.write(buf)) {
        await new Promise((resolve) => ffmpeg.stdin.once('drain', resolve));
      }

      frameLabels.push({
        frame: f,
        time: Number(t.toFixed(4)),
        boxes: res.boxes.map((b) => ({
          id: b.id,
          class: 'rounded_bottle',
          x0: Number(b.x0.toFixed(1)),
          y0: Number(b.y0.toFixed(1)),
          x1: Number(b.x1.toFixed(1)),
          y1: Number(b.y1.toFixed(1)),
        })),
      });

      if ((f + 1) % 60 === 0 || f === totalFrames - 1) {
        const elapsed = ((Date.now() - t0) / 1000).toFixed(1);
        console.log(`[video] frame ${f + 1}/${totalFrames} (${crossedIds.size} crossed center) ${elapsed}s`);
      }
    }

    ffmpeg.stdin.end();
    await new Promise((resolve, reject) => {
      ffmpeg.on('close', (code) => {
        if (code === 0) resolve();
        else reject(new Error(`ffmpeg exited with code ${code}: ${ffmpegErr.slice(-600)}`));
      });
    });

    fs.writeFileSync(
      outLabels,
      JSON.stringify(
        {
          video: path.basename(outVideo),
          width,
          height,
          fps,
          totalFrames,
          className: 'rounded_bottle',
          groundTruthCenterLineCount: crossedIds.size,
          frames: frameLabels,
        },
        null,
        2
      ),
      'utf-8'
    );

    const mb = (fs.statSync(outVideo).size / (1024 * 1024)).toFixed(2);
    console.log(`[done] video=${outVideo} (${mb} MB), gt_crossed=${crossedIds.size}, labels=${outLabels}`);
  } finally {
    await browser.close();
    server.close();
  }
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});
