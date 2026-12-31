// Shared headless-browser helpers for the rounded-bottle 3D conveyor studio.
import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createRequire } from 'node:module';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
export const ROOT = path.resolve(__dirname, '..', '..');
export const BOTTLE3D = __dirname;
// Reuse the already-installed Three.js and puppeteer-core from tools/paintline3d.
export const NODE_MODULES = path.join(ROOT, 'tools', 'paintline3d', 'node_modules');
export const ASSETS_DIR = path.join(ROOT, 'assets');

const require = createRequire(path.join(ROOT, 'tools', 'paintline3d', 'package.json'));
export const puppeteer = require('puppeteer-core');

const MIME = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'text/javascript; charset=utf-8',
  '.mjs': 'text/javascript; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
  '.glb': 'model/gltf-binary',
};

export function findEdge() {
  const candidates = [
    'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe',
    'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe',
    process.env.EDGE_PATH,
    'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
    'C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe',
    process.env.LOCALAPPDATA ? process.env.LOCALAPPDATA + '\\Google\\Chrome\\Application\\chrome.exe' : null,
  ].filter(Boolean);
  for (const c of candidates) if (fs.existsSync(c)) return c;
  throw new Error('No Edge/Chrome found. Set EDGE_PATH.');
}

export function startServer() {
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
      baseDir = BOTTLE3D;
      rel = urlPath === '/' ? 'scene.html' : urlPath.replace(/^\//, '');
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

export async function launchBrowser() {
  return puppeteer.launch({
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
}
