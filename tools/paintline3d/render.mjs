// Headless renderer & interactive camera-placement server for the 3D hanging paint line.
//
// Usage:
//   node tools/paintline3d/render.mjs                  # render data/paint_conveyor.mp4
//   node tools/paintline3d/render.mjs --preview        # render assets/paint_conveyor_preview.jpg only
//   node tools/paintline3d/render.mjs --two-cam        # render Cam 1 + Cam 2 synchronized MP4s
//   node tools/paintline3d/render.mjs --serve [8095]   # interactive 3D camera placement UI
//   node tools/paintline3d/render.mjs --preset side_close --quality ultra --finish gloss --ss 1.5
//   node tools/paintline3d/render.mjs --pos "0,1.5,2.15" --target "0,1.42,0" --fov 42

import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createRequire } from 'node:module';
import { spawn, spawnSync } from 'node:child_process';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(__dirname, '..', '..');
const NODE_MODULES = path.join(__dirname, 'node_modules');
const ASSETS_DIR = path.join(ROOT, 'assets');
const FRAMES_DIR = path.join(__dirname, 'out', 'frames');
const CAMERA_CFG_PATH = path.join(__dirname, 'camera.json');

const require = createRequire(path.join(__dirname, 'package.json'));
const puppeteer = require('puppeteer-core');

function argValue(name) {
  const args = process.argv.slice(2);
  const idx = args.indexOf(name);
  if (idx >= 0 && idx + 1 < args.length && !args[idx + 1].startsWith('--')) return args[idx + 1];
  const hit = args.find((a) => a.startsWith(name + '='));
  return hit ? hit.slice(name.length + 1) : null;
}

const PREVIEW_ONLY = process.argv.includes('--preview');
const KEEP_FRAMES = process.argv.includes('--keep-frames');
const SERVE_MODE = process.argv.includes('--serve');
const FORCE_CPU = process.argv.includes('--cpu');
const TWO_CAM = process.argv.includes('--two-cam');
const MAX_FRAMES = argValue('--max-frames') ? parseInt(argValue('--max-frames'), 10) : null;
const START_FRAME = argValue('--start-frame') ? parseInt(argValue('--start-frame'), 10) : 0;
const END_FRAME = argValue('--end-frame') ? parseInt(argValue('--end-frame'), 10) : null; // exclusive
const NO_PREVIEW = process.argv.includes('--no-preview');
const CQ = argValue('--cq') || '16';
const CODEC = (argValue('--codec') || 'h264').toLowerCase(); // 'h264' | 'hevc'
const GOP = argValue('--gop') ? parseInt(argValue('--gop'), 10) : null;

const BASE_BROWSER_ARGS = [
  '--no-sandbox',
  '--disable-dev-shm-usage',
  '--hide-scrollbars',
  '--force-device-scale-factor=1',
  '--disable-background-timer-throttling',
];

const GPU_BROWSER_ARGS = [
  ...BASE_BROWSER_ARGS,
  '--use-gl=angle',
  '--use-angle=d3d11',
  '--enable-webgl',
  '--ignore-gpu-blocklist',
  '--enable-gpu-rasterization',
  '--disable-gpu-vsync',
];

const CPU_BROWSER_ARGS = [
  ...BASE_BROWSER_ARGS,
  '--enable-unsafe-swiftshader',
  '--use-angle=swiftshader',
];

function isSoftwareRenderer(renderer) {
  if (!renderer) return true;
  return /swiftshader|llvmpipe|software|basic render driver/i.test(renderer);
}

async function detectWebGLRenderer(page) {
  return page.evaluate(() => {
    const canvas = document.createElement('canvas');
    const gl = canvas.getContext('webgl2') || canvas.getContext('webgl');
    if (!gl) return { ok: false, renderer: null };
    const ext = gl.getExtension('WEBGL_debug_renderer_info');
    const renderer = ext
      ? gl.getParameter(ext.UNMASKED_RENDERER_WEBGL)
      : gl.getParameter(gl.RENDERER);
    return { ok: true, renderer: String(renderer || '') };
  });
}

async function launchBrowserWithFallback() {
  const executablePath = findEdge();
  if (!FORCE_CPU) {
    let browser;
    try {
      browser = await puppeteer.launch({
        executablePath,
        headless: true,
        args: GPU_BROWSER_ARGS,
      });
      const probe = await browser.newPage();
      const glInfo = await detectWebGLRenderer(probe);
      await probe.close();
      if (glInfo.ok && !isSoftwareRenderer(glInfo.renderer)) {
        console.log(`[paintline3d] WebGL mode: GPU (${glInfo.renderer})`);
        return { browser, mode: 'gpu', renderer: glInfo.renderer };
      }
      console.warn(
        `[paintline3d] GPU WebGL unavailable (${glInfo.ok ? glInfo.renderer : 'no context'}), falling back to CPU (SwiftShader)`
      );
      await browser.close();
    } catch (err) {
      if (browser) await browser.close().catch(() => {});
      console.warn(`[paintline3d] GPU launch failed (${err.message}), falling back to CPU (SwiftShader)`);
    }
  } else {
    console.log('[paintline3d] WebGL mode: CPU (SwiftShader, forced by --cpu)');
  }

  const browser = await puppeteer.launch({
    executablePath,
    headless: true,
    args: CPU_BROWSER_ARGS,
  });
  if (!FORCE_CPU) {
    console.log('[paintline3d] WebGL mode: CPU (SwiftShader)');
  }
  return { browser, mode: 'cpu', renderer: 'SwiftShader' };
}

const MIME = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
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

function probeEncoder(ffmpegBin, encoder) {
  const res = spawnSync(
    ffmpegBin,
    ['-hide_banner', '-loglevel', 'error', '-f', 'lavfi', '-i', 'color=black:s=256x256:d=0.1', '-frames:v', '1', '-c:v', encoder, '-f', 'null', '-'],
    { stdio: ['ignore', 'ignore', 'pipe'] }
  );
  return res.status === 0;
}

function chooseVideoEncoder(ffmpegBin) {
  const wantHevc = CODEC === 'hevc' || CODEC === 'h265';
  const gpuEnc = wantHevc ? 'hevc_nvenc' : 'h264_nvenc';
  const cpuEnc = wantHevc ? 'libx265' : 'libx264';
  if (!FORCE_CPU && probeEncoder(ffmpegBin, gpuEnc)) {
    return { encoder: gpuEnc, mode: 'gpu', wantHevc };
  }
  return { encoder: cpuEnc, mode: 'cpu', wantHevc };
}

function buildEncodeArgs({ encoder, mode, wantHevc, fps, outVideo }) {
  const gop = GOP || Math.round(fps * 4);
  const common = [
    '-vf', 'scale=in_range=full:out_range=limited:out_color_matrix=bt709,format=yuv420p',
    '-color_range', 'tv',
    '-colorspace', 'bt709',
    '-color_primaries', 'bt709',
    '-color_trc', 'bt709',
    '-g', String(gop),
    '-pix_fmt', 'yuv420p',
    '-movflags', '+faststart',
  ];
  if (mode === 'gpu') {
    const args = ['-c:v', encoder, '-preset', 'p5', '-rc', 'vbr', '-cq', String(CQ), '-b:v', '0'];
    if (!wantHevc) args.push('-profile:v', 'high');
    return [...args, ...common, outVideo];
  }
  const args = ['-c:v', encoder, '-preset', wantHevc ? 'medium' : 'slow', '-crf', String(CQ)];
  if (!wantHevc) args.push('-profile:v', 'high');
  return [...args, ...common, outVideo];
}

function writePipe(stream, buf) {
  return new Promise((resolve, reject) => {
    if (stream.destroyed || !stream.writable) {
      reject(new Error('ffmpeg stdin closed unexpectedly'));
      return;
    }
    const ok = stream.write(buf, (err) => {
      if (err) reject(err);
    });
    if (ok) {
      resolve();
      return;
    }
    const onDrain = () => {
      cleanup();
      resolve();
    };
    const onError = (err) => {
      cleanup();
      reject(err);
    };
    const cleanup = () => {
      stream.off('drain', onDrain);
      stream.off('error', onError);
    };
    stream.once('drain', onDrain);
    stream.once('error', onError);
  });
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

function startServer(listenPort = 0) {
  const server = http.createServer((req, res) => {
    const urlPath = decodeURIComponent(new URL(req.url, 'http://x').pathname);

    if (req.method === 'POST' && urlPath === '/save-camera') {
      let body = '';
      req.on('data', (chunk) => (body += chunk));
      req.on('end', () => {
        try {
          const parsed = JSON.parse(body);
          fs.writeFileSync(CAMERA_CFG_PATH, JSON.stringify(parsed, null, 2) + '\n');
          console.log('[paintline3d] saved camera config ->', path.relative(ROOT, CAMERA_CFG_PATH));
          res.writeHead(200, { 'Content-Type': 'application/json' }).end('{"ok":true}');
        } catch (err) {
          res.writeHead(400).end(err.message);
        }
      });
      return;
    }

    let filePath;
    let baseDir;
    if (urlPath.startsWith('/node_modules/')) {
      baseDir = NODE_MODULES;
      filePath = path.join(NODE_MODULES, urlPath.slice('/node_modules/'.length));
    } else if (urlPath.startsWith('/assets/')) {
      baseDir = ASSETS_DIR;
      filePath = path.join(ASSETS_DIR, urlPath.slice('/assets/'.length));
    } else {
      baseDir = __dirname;
      filePath = path.join(__dirname, urlPath === '/' ? 'index.html' : urlPath);
    }

    if (!filePath.startsWith(baseDir)) {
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
    server.listen(listenPort, '127.0.0.1', () => resolve({ server, port: server.address().port }));
  });
}

function buildQueryFromOptions() {
  let cfg = {};
  if (fs.existsSync(CAMERA_CFG_PATH)) {
    try {
      cfg = JSON.parse(fs.readFileSync(CAMERA_CFG_PATH, 'utf8'));
    } catch {
      // ignore invalid config
    }
  }
  const preset = argValue('--preset') || cfg.preset;
  const pos = argValue('--pos') || (Array.isArray(cfg.pos) ? cfg.pos.join(',') : null);
  const target = argValue('--target') || (Array.isArray(cfg.target) ? cfg.target.join(',') : null);
  const fov = argValue('--fov') || (cfg.fov ? String(cfg.fov) : null);
  const palette = argValue('--palette') || cfg.palette;
  const quality = argValue('--quality') || cfg.quality || 'ultra';
  const ss = argValue('--ss') || cfg.ss;
  const finish = argValue('--finish') || cfg.finish || 'metallic';
  const postfx = argValue('--postfx') || cfg.postfx;
  const rt = argValue('--rt') || cfg.rt;
  const width = argValue('--width') || cfg.width || '2560';
  const height = argValue('--height') || cfg.height || '1440';
  const fps = argValue('--fps');
  const speed = argValue('--speed');
  const duration = argValue('--duration');
  const layout = argValue('--layout');
  const seed = argValue('--seed');

  const q = new URLSearchParams();
  if (preset) q.set('preset', preset);
  if (pos) q.set('pos', pos);
  if (target) q.set('target', target);
  if (fov) q.set('fov', fov);
  if (palette) q.set('palette', palette);
  q.set('quality', quality);
  if (ss) q.set('ss', ss);
  q.set('finish', finish);
  if (postfx != null) q.set('postfx', postfx);
  if (rt != null) q.set('rt', rt);
  if (fps) q.set('fps', fps);
  if (speed) q.set('speed', speed);
  if (duration) q.set('duration', duration);
  if (layout) q.set('layout', layout);
  if (seed) q.set('seed', seed);
  q.set('w', width);
  q.set('h', height);
  return q.toString();
}

function clearFrames() {
  fs.mkdirSync(FRAMES_DIR, { recursive: true });
  for (const f of fs.readdirSync(FRAMES_DIR)) fs.rmSync(path.join(FRAMES_DIR, f), { force: true });
}

async function renderPass({ port, query, outVideo, previewPath, viewport }) {
  const { browser } = await launchBrowserWithFallback();
  let ffmpegProc = null;
  let ffmpegDone = null;
  let ffmpegErr = '';
  try {
    const page = await browser.newPage();
    page.on('console', (m) => console.log('[page]', m.text()));
    page.on('pageerror', (e) => console.error('[pageerror]', e.message));
    await page.setViewport({ width: viewport.width, height: viewport.height, deviceScaleFactor: 1 });
    await page.goto(`http://127.0.0.1:${port}/index.html${query ? '?' + query : ''}`, {
      waitUntil: 'load',
      timeout: 60000,
    });
    await page.waitForFunction('window.__ready === true', { timeout: 180000 });

    const info = await page.evaluate(() => window.__SCENE);
    const startIdx = Math.max(0, START_FRAME || 0);
    const endIdx = END_FRAME != null
      ? Math.min(info.frames, END_FRAME)
      : (MAX_FRAMES ? Math.min(info.frames, startIdx + MAX_FRAMES) : info.frames);
    const totalFrames = Math.max(0, endIdx - startIdx);
    const speedStr = info.speed ? ` @ ${info.speed.toFixed(4)} m/s (${(info.speed * 60).toFixed(2)} m/min)` : '';
    const layoutStr = info.layout && info.layout !== 'standard'
      ? ` | layout=${info.layout} seed=${info.seed} totalParts=${info.totalParts}`
      : ` | totalParts=${info.totalParts}`;
    console.log(`[paintline3d] scene: frames [${startIdx}..${endIdx}) = ${totalFrames}/${info.frames} @ ${info.fps} fps (${info.duration.toFixed(2)}s)${speedStr}${layoutStr}`);
    if (info.layout === 'irregular' && Array.isArray(info.manifest)) {
      console.log('[paintline3d] manifest:', info.manifest.map((m) => `#${m.rackIndex}:${m.classId}[${m.tierCounts.join('+')}=${m.total}]`).join(' '));
    }

    const ext = PREVIEW_ONLY ? 'png' : 'jpg';
    const mime = PREVIEW_ONLY ? 'image/png' : 'image/jpeg';

    if (!PREVIEW_ONLY) {
      fs.mkdirSync(path.dirname(outVideo), { recursive: true });
      const ffmpegBin = findFfmpeg();
      const enc = chooseVideoEncoder(ffmpegBin);
      const encodeArgs = buildEncodeArgs({ ...enc, fps: info.fps, outVideo });
      const ffmpegArgs = [
        '-y',
        '-f', 'image2pipe',
        '-vcodec', 'mjpeg',
        '-framerate', String(info.fps),
        '-i', 'pipe:0',
        ...encodeArgs,
      ];
      console.log(`[paintline3d] piping directly to ffmpeg (${enc.encoder}, cq=${CQ}, gop=${GOP || Math.round(info.fps * 4)}) -> ${path.relative(ROOT, outVideo)}`);
      ffmpegProc = spawn(ffmpegBin, ffmpegArgs, { stdio: ['pipe', 'ignore', 'pipe'] });
      ffmpegProc.stderr.on('data', (d) => {
        ffmpegErr += d.toString();
        if (ffmpegErr.length > 8000) ffmpegErr = ffmpegErr.slice(-8000);
      });
      ffmpegProc.stdin.on('error', () => {
        // Handled by writePipe / ffmpegDone
      });
      ffmpegDone = new Promise((resolve, reject) => {
        ffmpegProc.on('error', reject);
        ffmpegProc.on('close', (code) =>
          code === 0 ? resolve() : reject(new Error(`ffmpeg exited ${code}\n${ffmpegErr.slice(-3000)}`))
        );
      });
    }

    const started = Date.now();
    const framesToRender = PREVIEW_ONLY ? 1 : totalFrames;
    const logEvery = framesToRender >= 600 ? 120 : 30;
    for (let i = 0; i < framesToRender; i++) {
      const frameIdx = startIdx + i;
      const t = PREVIEW_ONLY ? 1.5 : frameIdx / info.fps;
      const b64 = await page.evaluate((tArg, mArg) => window.__renderAt(tArg, mArg), t, mime);
      const buf = Buffer.from(b64, 'base64');

      if (i === 0 && previewPath && !NO_PREVIEW) {
        fs.mkdirSync(path.dirname(previewPath), { recursive: true });
        fs.writeFileSync(previewPath, buf);
        console.log(`[paintline3d] preview -> ${path.relative(ROOT, previewPath)}`);
      }

      if (KEEP_FRAMES) {
        fs.writeFileSync(path.join(FRAMES_DIR, `frame_${String(frameIdx).padStart(6, '0')}.${ext}`), buf);
      }

      if (!PREVIEW_ONLY) {
        await writePipe(ffmpegProc.stdin, buf);
      }

      if (i % logEvery === 0 || i === framesToRender - 1) {
        const done = i + 1;
        const elapsed = (Date.now() - started) / 1000;
        const rate = elapsed > 0 ? done / elapsed : 0;
        const eta = rate > 0 ? (framesToRender - done) / rate : 0;
        const pct = ((done / framesToRender) * 100).toFixed(1);
        console.log(
          `[paintline3d] frame ${done}/${framesToRender} (${pct}%) | ${rate.toFixed(2)} fps | elapsed ${formatDuration(elapsed)} | ETA ${formatDuration(eta)}`
        );
      }
    }

    if (PREVIEW_ONLY) return;

    ffmpegProc.stdin.end();
    await ffmpegDone;
    const totalSec = (Date.now() - started) / 1000;
    const sizeMb = (fs.statSync(outVideo).size / 1024 / 1024).toFixed(1);
    console.log(`[paintline3d] video   -> ${path.relative(ROOT, outVideo)} (${sizeMb} MB, ${formatDuration(totalSec)})`);
  } catch (err) {
    if (ffmpegProc && !ffmpegProc.killed) {
      ffmpegProc.stdin.destroy();
      ffmpegProc.kill('SIGKILL');
    }
    throw err;
  } finally {
    await browser.close();
  }
}

async function main() {
  if (SERVE_MODE) {
    const requestedPort = Number(argValue('--serve') || 8095);
    const { port } = await startServer(requestedPort);
    const q = buildQueryFromOptions();
    const url = `http://127.0.0.1:${port}/?ui=1${q ? '&' + q : ''}`;
    console.log(`[paintline3d] Interactive 3D camera studio running at: ${url}`);
    console.log('[paintline3d] Press Ctrl+C to stop.');
    return;
  }

  const width = parseInt(argValue('--width') || '2560', 10);
  const height = parseInt(argValue('--height') || '1440', 10);
  const viewport = { width, height };
  const outArg = argValue('--out');
  const defaultPreview = path.join(ASSETS_DIR, `paint_conveyor_preview.${PREVIEW_ONLY ? 'png' : 'jpg'}`);

  const { server, port } = await startServer(0);
  try {
    if (TWO_CAM) {
      const cams = [
        { name: 'cam1', preset: 'front_line', pos: [-0.30, 2.15, -1.75], target: [0, 1.54, 0], fov: 44 },
        { name: 'cam2', preset: 'front_line_close', pos: [0.30, 2.15, 1.75], target: [0, 1.54, 0], fov: 44 },
      ];
      for (let idx = 0; idx < cams.length; idx++) {
        const c = cams[idx];
        if (KEEP_FRAMES) clearFrames();
        const q = new URLSearchParams(buildQueryFromOptions());
        q.set('preset', c.preset);
        q.set('pos', c.pos.join(','));
        q.set('target', c.target.join(','));
        q.set('fov', String(c.fov));
        const outVideo = outArg
          ? (path.isAbsolute(outArg) ? outArg : path.resolve(ROOT, outArg)).replace(/\.mp4$/i, `_${c.name}.mp4`)
          : path.join(ROOT, 'data', `paint_conveyor_${c.name}.mp4`);
        const previewPath = idx === 0 ? defaultPreview : null;
        console.log(`[paintline3d] === ${c.name} (${q.toString()}) ===`);
        await renderPass({ port, query: q.toString(), outVideo, previewPath, viewport });
      }
    } else {
      if (KEEP_FRAMES) clearFrames();
      const query = buildQueryFromOptions();
      console.log(`[paintline3d] server on http://127.0.0.1:${port} (${query || 'default camera'})`);
      const outVideo = outArg
        ? (path.isAbsolute(outArg) ? outArg : path.resolve(ROOT, outArg))
        : path.join(ROOT, 'data', 'paint_conveyor.mp4');
      await renderPass({ port, query, outVideo, previewPath: defaultPreview, viewport });
    }
  } finally {
    server.close();
  }

  if (!KEEP_FRAMES) {
    fs.rmSync(FRAMES_DIR, { recursive: true, force: true });
  }
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});
