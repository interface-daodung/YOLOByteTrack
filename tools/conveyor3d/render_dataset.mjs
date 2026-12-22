import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import puppeteer from 'puppeteer-core';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(__dirname, '..', '..');

const MIME = { '.html':'text/html; charset=utf-8','.js':'text/javascript; charset=utf-8','.mjs':'text/javascript; charset=utf-8','.json':'application/json; charset=utf-8','.png':'image/png','.glb':'model/gltf-binary' };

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
    const filePath = path.join(ROOT, urlPath === '/' ? 'tools/conveyor3d/dataset.html' : urlPath);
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
  const get = (name, def) => { const i = args.indexOf(name); return i >= 0 && args[i+1] ? args[i+1] : def; };
  const outVal = get('--out', 'data/dataset_soda');
  return {
    out: path.isAbsolute(outVal) ? outVal : path.resolve(ROOT, outVal),
    count: parseInt(get('--count', '2400'), 10),
    size: parseInt(get('--size', '960'), 10),
    valRatio: parseFloat(get('--val-ratio', '0.2')),
    seed: parseInt(get('--seed', '42'), 10),
    model: get('--model', 'assets/models/soda_can.glb'),
    className: get('--class', 'soda_can'),
  };
}

function mulberry32(a){return function(){let t=a+=0x6D2B79F5;t=Math.imul(t^(t>>>15),t|1);t^=t+Math.imul(t^(t>>>7),t|61);return ((t^(t>>>14))>>>0)/4294967296;};}
const pick=(rng,arr)=>arr[Math.floor(rng()*arr.length)];
const rand=(rng,min,max)=>min+rng()*(max-min);
const randInt=(rng,min,max)=>Math.floor(rand(rng,min,max+1));
function ensureDir(p){fs.mkdirSync(p,{recursive:true});}

async function main(){
  const opts = parseArgs();
  const rng = mulberry32(opts.seed);
  const imagesTrain = path.join(opts.out,'images','train');
  const imagesVal = path.join(opts.out,'images','val');
  const labelsTrain = path.join(opts.out,'labels','train');
  const labelsVal = path.join(opts.out,'labels','val');
  for (const d of [imagesTrain,imagesVal,labelsTrain,labelsVal]) ensureDir(d);
  // clean old generated files
  for (const d of [imagesTrain,imagesVal,labelsTrain,labelsVal]) {
    for (const f of fs.readdirSync(d)) { if (/^(can_|glb_|belt_)/.test(f)) fs.rmSync(path.join(d,f),{force:true}); }
  }

  const { server, port } = await startServer();
  console.log(`[dataset] server http://127.0.0.1:${port}`);

  const browser = await puppeteer.launch({
    executablePath: findEdge(), headless: true,
    args: ['--no-sandbox','--disable-dev-shm-usage','--enable-unsafe-swiftshader','--use-angle=swiftshader','--hide-scrollbars','--force-device-scale-factor=1','--disable-background-timer-throttling'],
  });

  const manifest = [];
  try {
    const page = await browser.newPage();
    page.on('pageerror', (e) => console.error('[pageerror]', e.message));
    await page.setViewport({ width: opts.size, height: opts.size, deviceScaleFactor: 1 });
    await page.goto(`http://127.0.0.1:${port}/tools/conveyor3d/dataset.html?w=${opts.size}&h=${opts.size}`, { waitUntil:'load', timeout:60000 });
    await page.waitForFunction('window.__ready === true', { timeout:120000 });

    const palettes = await page.evaluate(() => window.__APP.palettes.map(p=>p.name));
    const modelUrl = '/' + opts.model.replace(/\\/g,'/').replace(/^\//,'');

    const shots = [];
    const total = opts.count;
    const beltCount = Math.floor(total * 0.35);        // conveyor scenes (occlusion at edges)
    const glbCount = Math.max(30, Math.floor(total * 0.20));
    const perPalette = Math.max(1, Math.floor((total - beltCount - glbCount) / palettes.length));
    let idx = 0;

    const pushSingle = (kind, paletteIndex, name) => {
      const yaw = rand(rng,-180,180);
      const pitch = rand(rng,-15,75);
      const roll = rand(rng,-12,12);
      const distance = rand(rng,0.34,0.58);
      const bgs = ['#1f242b','#2a2f36','#3a3f46','#d8dce2','#eceff3','#b7c0ca','#3b2f2f','#233042','#2f3a2f'];
      const floors = ['#5a6068','#707780','#8a9199','#a6adb5','#4a4f56','#7b6a5a','#5f6d7a'];
      shots.push({ mode:'single', kind, paletteIndex, name, yaw, pitch, roll, distance, bg:pick(rng,bgs), floorColor:pick(rng,floors), cx:rand(rng,-0.02,0.02), cy:rand(rng,0.045,0.07), id:idx++ });
    };

    for (let p=0;p<palettes.length;p++) for (let i=0;i<perPalette;i++) pushSingle('procedural', p, palettes[p]);
    while (shots.filter(s=>s.mode==='single').length < total - beltCount) { const p=randInt(rng,0,palettes.length-1); pushSingle('procedural', p, palettes[p]); }
    for (let i=0;i<glbCount;i++) pushSingle('glb', 0, 'soda_can_glb');

    // conveyor shots (multi-can, realistic, includes partial occlusion at edges)
    for (let i=0;i<beltCount;i++) {
      shots.push({
        mode:'belt', name:'conveyor', id:idx++,
        t: rand(rng, 0, 10),
        camX: rand(rng, -0.12, 0.02), camY: rand(rng, 0.45, 0.70), camZ: rand(rng, 0.72, 1.05),
        lookX: rand(rng, -0.05, 0.08), lookY: rand(rng, -0.02, 0.03), lookZ: rand(rng, -0.02, 0.02),
        fov: rand(rng, 24, 38), light: rand(rng, 0.75, 1.2), exposure: rand(rng, 0.95, 1.35),
        bg: pick(rng, ['#20242a','#1c2026','#2a2f36','#252a30'])
      });
    }

    // shuffle
    for (let i=shots.length-1;i>0;i--){ const j=Math.floor(rng()*(i+1)); [shots[i],shots[j]]=[shots[j],shots[i]]; }

    const valCount = Math.max(1, Math.round(shots.length * opts.valRatio));
    const valSet = new Set(); while (valSet.size < valCount) valSet.add(Math.floor(rng()*shots.length));

    let written = 0, boxesTotal = 0;
    for (let i=0;i<shots.length;i++) {
      const s = shots[i];
      const split = valSet.has(i) ? 'val' : 'train';
      const imgDir = split==='val'?imagesVal:imagesTrain;
      const lblDir = split==='val'?labelsVal:labelsTrain;
      const base = `${s.mode==='belt' ? 'belt' : (s.kind==='glb' ? 'glb' : 'can')}_${String(i).padStart(4,'0')}_${s.name}`;

      let result;
      if (s.mode === 'belt') {
        result = await page.evaluate(async (cfg) => {
          window.__APP.setupConveyor(cfg.cam);
          window.__APP.setConveyorTime(cfg.t);
          window.__APP.render();
          const boxes = window.__APP.getBoxes(cfg.className);
          const img = window.__APP.snapshotDataUrl();
          return { boxes, img };
        }, { cam: { camX:s.camX, camY:s.camY, camZ:s.camZ, lookX:s.lookX, lookY:s.lookY, lookZ:s.lookZ, fov:s.fov, light:s.light, exposure:s.exposure, bg:s.bg }, t: s.t, className: opts.className });
      } else {
        result = await page.evaluate(async (cfg) => {
          await window.__APP.setModel(cfg.model);
          window.__APP.setPose(cfg.pose);
          window.__APP.render();
          const boxes = window.__APP.getBoxes(cfg.className);
          const img = window.__APP.snapshotDataUrl();
          return { boxes, img };
        }, {
          model: { kind:s.kind, paletteIndex:s.paletteIndex, modelUrl: s.kind==='glb'?modelUrl:null },
          pose: { yawDeg:s.yaw, pitchDeg:s.pitch, rollDeg:s.roll, distance:s.distance, bg:s.bg, floorColor:s.floorColor, cx:s.cx, cy:s.cy, cz:0 },
          className: opts.className,
        });
      }

      const boxes = (result.boxes || []).filter(b => b && b.yolo && b.yolo.w > 0.01 && b.yolo.h > 0.01);
      if (boxes.length === 0) { console.warn(`[dataset] skip ${base}: no visible box`); continue; }

      fs.writeFileSync(path.join(imgDir, base + '.png'), Buffer.from(result.img, 'base64'));
      const lines = boxes.map(b => {
        const y=b.yolo; const cx=Math.min(1,Math.max(0,y.cx)), cy=Math.min(1,Math.max(0,y.cy));
        const bw=Math.min(1,Math.max(0.001,y.w)), bh=Math.min(1,Math.max(0.001,y.h));
        return `0 ${cx.toFixed(6)} ${cy.toFixed(6)} ${bw.toFixed(6)} ${bh.toFixed(6)}`;
      });
      fs.writeFileSync(path.join(lblDir, base + '.txt'), lines.join('\n') + '\n');

      manifest.push({ file: base+'.png', split, mode:s.mode, variant:s.name, boxes: boxes.map(b=>({ ...b.yolo, visibleRatio:+(b.visibleRatio||1).toFixed(3) })) });
      written++; boxesTotal += boxes.length;
      if (written % 100 === 0 || written === shots.length) console.log(`[dataset] ${written}/${shots.length} (boxes=${boxesTotal})`);
    }

    const yaml = `# Auto-synthetic soda can dataset (generated from 3D model)\npath: ${opts.out.replace(/\\/g,'/')}\ntrain: images/train\nval: images/val\n\nnames:\n  0: ${opts.className}\n`;
    fs.writeFileSync(path.join(opts.out,'dataset.yaml'), yaml);
    fs.writeFileSync(path.join(opts.out,'manifest.json'), JSON.stringify({ seed:opts.seed, size:opts.size, count:written, boxes:boxesTotal, class:opts.className, items:manifest }, null, 2));

    const trainCount = manifest.filter(m=>m.split==='train').length;
    const valCount2 = manifest.filter(m=>m.split==='val').length;
    console.log(`[dataset] done: ${written} images (train=${trainCount}, val=${valCount2}), total boxes=${boxesTotal}`);
    console.log(`[dataset] out: ${opts.out}`);
    console.log(`[dataset] yaml: ${path.join(opts.out,'dataset.yaml')}`);
  } finally {
    await browser.close();
    server.close();
  }
}

main().catch((err)=>{ console.error(err); process.exit(1); });
