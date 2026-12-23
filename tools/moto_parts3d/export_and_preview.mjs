import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { createRequire } from 'node:module';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(__dirname, '..', '..');
const PAINTLINE3D = path.resolve(ROOT, 'tools', 'paintline3d');
const MODELS_OUT = path.resolve(ROOT, 'assets', 'models', 'moto_parts');
const PREVIEW_OUT = path.resolve(ROOT, 'assets', 'moto_parts_preview.png');

const require = createRequire(path.join(PAINTLINE3D, 'package.json'));
const puppeteer = require('puppeteer-core');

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
    process.env.EDGE_PATH,
    'C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe',
    'C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe',
    'C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe',
    'C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe',
    process.env.LOCALAPPDATA ? path.join(process.env.LOCALAPPDATA, 'Google', 'Chrome', 'Application', 'chrome.exe') : null,
  ].filter(Boolean);
  for (const c of candidates) if (fs.existsSync(c)) return c;
  throw new Error('No Edge or Chrome executable found. Set EDGE_PATH.');
}

function startServer() {
  return new Promise((resolve) => {
    const server = http.createServer((req, res) => {
      const urlPath = decodeURIComponent((req.url || '/').split('?')[0]);
      let filePath;
      if (urlPath.startsWith('/node_modules/')) {
        filePath = path.join(PAINTLINE3D, urlPath);
      } else {
        filePath = path.join(__dirname, urlPath === '/' ? 'preview.html' : urlPath);
      }
      if (!fs.existsSync(filePath) || fs.statSync(filePath).isDirectory()) {
        res.writeHead(404);
        res.end('Not found');
        return;
      }
      const ext = path.extname(filePath).toLowerCase();
      res.writeHead(200, { 'Content-Type': MIME[ext] || 'application/octet-stream' });
      fs.createReadStream(filePath).pipe(res);
    });
    server.listen(0, '127.0.0.1', () => {
      const { port } = server.address();
      resolve({ server, url: `http://127.0.0.1:${port}/preview.html` });
    });
  });
}

async function main() {
  fs.mkdirSync(MODELS_OUT, { recursive: true });
  const { server, url } = await startServer();
  const executablePath = findBrowser();

  const browser = await puppeteer.launch({
    executablePath,
    headless: 'new',
    args: [
      '--no-sandbox',
      '--use-gl=angle',
      '--use-angle=swiftshader',
      '--enable-webgl',
      '--ignore-gpu-blocklist',
      '--window-size=1600,1200',
    ],
  });

  try {
    const page = await browser.newPage();
    await page.setViewport({ width: 1600, height: 1200, deviceScaleFactor: 1 });
    page.on('console', (msg) => {
      if (msg.type() === 'error') console.error('[browser]', msg.text());
    });
    page.on('pageerror', (err) => console.error('[pageerror]', err));

    await page.goto(url, { waitUntil: 'networkidle0' });
    const exported = await page.evaluate(() => window.runAll());

    for (const item of exported) {
      const outFile = path.join(MODELS_OUT, item.file);
      const buf = Buffer.from(item.base64, 'base64');
      fs.writeFileSync(outFile, buf);
      console.log(`[GLB] [${item.id}] ${item.name.padEnd(20)} -> ${path.relative(ROOT, outFile)} (${(buf.length / 1024).toFixed(1)} KB)`);
    }

    const wrap = await page.$('#wrap');
    await wrap.screenshot({ path: PREVIEW_OUT });
    console.log(`[PNG] Preview sheet saved -> ${path.relative(ROOT, PREVIEW_OUT)}`);
  } finally {
    await browser.close();
    server.close();
  }
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});
