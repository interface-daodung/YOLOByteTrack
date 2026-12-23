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
import { spawn } from 'node:child_process';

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
    console.log(`[paintline3d] scene: ${info.frames} frames @ ${info.fps} fps (${info.duration}s)`);

    const ext = PREVIEW_ONLY ? 'png' : 'jpg';
    const mime = PREVIEW_ONLY ? 'image/png' : 'image/jpeg';
    const started = Date.now();
    const framesToRender = PREVIEW_ONLY ? 1 : info.frames;
    for (let i = 0; i < framesToRender; i++) {
      const t = PREVIEW_ONLY ? 1.5 : i / info.fps;
      const b64 = await page.evaluate((tArg, mArg) => window.__renderAt(tArg, mArg), t, mime);
      fs.writeFileSync(path.join(FRAMES_DIR, `frame_${String(i).padStart(4, '0')}.${ext}`), Buffer.from(b64, 'base64'));

      if (i % 30 === 0 || i === framesToRender - 1) {
        const pct = (((i + 1) / framesToRender) * 100).toFixed(0);
        console.log(`[paintline3d] frame ${i + 1}/${framesToRender} (${pct}%)`);
      }
    }
    console.log(`[paintline3d] frames done in ${((Date.now() - started) / 1000).toFixed(1)}s`);

    if (previewPath) {
      fs.mkdirSync(path.dirname(previewPath), { recursive: true });
      fs.copyFileSync(path.join(FRAMES_DIR, `frame_0000.${ext}`), previewPath);
      console.log(`[paintline3d] preview -> ${path.relative(ROOT, previewPath)}`);
    }

    if (PREVIEW_ONLY) return;

    fs.mkdirSync(path.dirname(outVideo), { recursive: true });
    const ffmpegBin = findFfmpeg();
    const baseInputArgs = [
      '-y',
      '-framerate', String(info.fps),
      '-i', path.join(FRAMES_DIR, `frame_%04d.${ext}`),
    ];
    let encodedWithGpu = false;
    if (!FORCE_CPU) {
      try {
        console.log('[paintline3d] encoding video with GPU (h264_nvenc, high quality)...');
        await run(ffmpegBin, [
          ...baseInputArgs,
          '-c:v', 'h264_nvenc',
          '-preset', 'p5',
          '-cq', '16',
          '-profile:v', 'high',
          '-pix_fmt', 'yuv420p',
          '-movflags', '+faststart',
          outVideo,
        ]);
        encodedWithGpu = true;
      } catch (err) {
        if (err && err.code === 'ENOENT') throw err;
        console.warn('[paintline3d] h264_nvenc unavailable, falling back to CPU (libx264)');
      }
    }
    if (!encodedWithGpu) {
      console.log('[paintline3d] encoding video with CPU (libx264, high quality)...');
      await run(ffmpegBin, [
        ...baseInputArgs,
        '-c:v', 'libx264',
        '-preset', 'slow',
        '-crf', '16',
        '-profile:v', 'high',
        '-pix_fmt', 'yuv420p',
        '-movflags', '+faststart',
        outVideo,
      ]);
    }
    console.log(`[paintline3d] video   -> ${path.relative(ROOT, outVideo)} (${(fs.statSync(outVideo).size / 1024 / 1024).toFixed(1)} MB)`);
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
        clearFrames();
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
      clearFrames();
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
