import fs from 'fs';
import path from 'path';

const root = 'C:/Users/MiniPC/Project/YOLOByteTrack/data/dataset_soda';
const manifest = JSON.parse(fs.readFileSync(path.join(root,'manifest.json'),'utf8'));
const items = manifest.items.slice(0, 16);
const cols = 4, rows = 4;
const size = 320; // tile
// We'll generate an SVG that references images via file:// and draw boxes
const W = cols*size, H = rows*size;
let svg = `<svg xmlns="http://www.w3.org/2000/svg" width="${W}" height="${H}" font-family="Arial" font-size="12">`;
svg += `<rect width="100%" height="100%" fill="#111"/>`;
items.forEach((it, i) => {
  const col = i % cols; const row = Math.floor(i/cols);
  const x0 = col*size, y0 = row*size;
  const imgPath = path.join(root, 'images', it.split, it.file).replace(/\\/g,'/');
  // draw image
  svg += `<image href="file:///${imgPath}" x="${x0}" y="${y0}" width="${size}" height="${size}" preserveAspectRatio="xMidYMid meet"/>`;
  // draw box
  const b = it.box; // normalized cx,cy,w,h
  const bx = x0 + (b.cx - b.w/2)*size;
  const by = y0 + (b.cy - b.h/2)*size;
  const bw = b.w*size; const bh = b.h*size;
  svg += `<rect x="${bx}" y="${by}" width="${bw}" height="${bh}" fill="none" stroke="#00ff66" stroke-width="2"/>`;
  svg += `<rect x="${x0}" y="${y0}" width="${size}" height="18" fill="rgba(0,0,0,0.55)"/>`;
  svg += `<text x="${x0+4}" y="${y0+13}" fill="#fff">${it.variant} p${it.pitch} y${it.yaw}</text>`;
});
svg += `</svg>`;
fs.mkdirSync(path.join(root,'preview'), {recursive:true});
fs.writeFileSync(path.join(root,'preview','contact_sheet.svg'), svg);
console.log('ok');
