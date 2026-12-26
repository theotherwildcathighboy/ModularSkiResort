// Writes the default steel color of catalog/steel-color.json into the mesh prefabs that the listed objects use.
//   node tools/steel-color.js --data <ImportedData>                              dry run
//   node tools/steel-color.js --data <ImportedData> --write --backup <folder>    writes, old files go to the backup
//   node tools/steel-color.js --data <ImportedData> --check                      exit 1 when a mesh has another color
// It changes three numbers in each file: recolor slot 1 of the first color set. All other bytes stay.
'use strict';
const fs = require('fs');
const path = require('path');

const arg = (n) => { const i = process.argv.indexOf(n); return i < 0 ? null : process.argv[i + 1]; };
const has = (n) => process.argv.includes(n);
const fail = (m) => { console.error('FAIL steel-color: ' + m); process.exit(1); };

const data = arg('--data');
if (!data || !fs.existsSync(data)) fail('give --data <ImportedData folder>');
const backup = arg('--backup');
if (has('--write') && !backup) fail('--write needs --backup <folder>');
const spec = JSON.parse(fs.readFileSync(path.join(__dirname, '..', 'catalog', 'steel-color.json'), 'utf8'));
const color = spec.colors[spec.use];
if (!Array.isArray(color) || color.length !== 3) fail(`no color "${spec.use}"`);

const files = [];
(function walk(d) {
  for (const e of fs.readdirSync(d, { withFileTypes: true })) {
    const p = path.join(d, e.name);
    if (e.isDirectory()) walk(p);
    else if (e.name.endsWith('.Prefab')) files.push(p);
  }
})(data);
const byCid = new Map();
for (const f of files) if (fs.existsSync(f + '.cid')) byCid.set(fs.readFileSync(f + '.cid', 'utf8').trim(), f);

const FIRST = /("m_ColorVariations"[\s\S]*?"m_Colors"[\s\S]*?\{ "\$type": (?:"[^"]*UnityEngine\.Color, [^"]*"|\d+), )([-\d.eE+]+), ([-\d.eE+]+), ([-\d.eE+]+)(, )/;
const meshes = new Map();
const missing = [];
for (const o of spec.objects) {
  const f = files.find((p) => path.basename(p).replace(/(_[0-9a-f]{32})?\.Prefab$/, '') === o);
  if (!f) { missing.push(o); continue; }
  const cids = [...new Set([...fs.readFileSync(f, 'utf8').matchAll(/CID:([0-9a-f]{32})/g)].map((m) => m[1]))];
  const own = cids.map((c) => byCid.get(c)).filter((p) => p && / Mesh/.test(path.basename(p)) && FIRST.test(fs.readFileSync(p, 'utf8')));
  if (own.length !== 1) fail(`${o}: ${own.length} colored mesh prefabs, not 1`);
  if (!meshes.has(own[0])) meshes.set(own[0], []);
  meshes.get(own[0]).push(o);
}
if (missing.length) fail('objects not found: ' + missing.join(', '));

let changed = 0;
for (const [f, objects] of meshes) {
  const t = fs.readFileSync(f, 'utf8');
  const m = t.match(FIRST);
  const now = [m[2], m[3], m[4]].map(Number);
  const same = now.every((v, i) => Math.abs(v - color[i]) < 1e-6);
  if (same) continue;
  changed++;
  console.log(`${path.basename(f)} (${objects.join(', ')}): ${now.join(' ')} -> ${color.join(' ')}`);
  if (has('--write')) {
    const b = path.join(backup, path.relative(data, f));
    fs.mkdirSync(path.dirname(b), { recursive: true });
    if (!fs.existsSync(b)) fs.copyFileSync(f, b);
    fs.writeFileSync(f, t.replace(FIRST, (_a, head, _r, _g, _b, tail) => head + color.join(', ') + tail));
  }
}
console.log(`steel-color: ${spec.use}, ${meshes.size} meshes, ${changed} ${has('--write') ? 'changed' : 'to change'}`);
if (has('--check') && changed) process.exit(1);
