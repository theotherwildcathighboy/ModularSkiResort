#!/usr/bin/env node
// Puts newly imported mesh letters behind objects that exist already (all rights reserved, see LICENSE).
//   node tools/letter-swap.js --spec <swaps.json> --data <ImportedData> [--only <object,...>] [--write --backup <folder>]     default: dry run
// The Editor makes a new mesh prefab for each import, without what we added to the old one by hand. For each row (object, from, to) this tool copies
// colors, light and bones from the old mesh to the new one, keeps a tower's lower bound at the ground, and points the object at the new mesh.
// The object keeps name, type and id. The ROW FIELDS stand below. Any doubt stops it with nothing written. Exit 0 / 1.
'use strict';
const fs = require('fs');
const path = require('path');
const { execFileSync } = require('child_process');

const arg = (n) => { const i = process.argv.indexOf(n); return i < 0 ? null : process.argv[i + 1]; };
const has = (n) => process.argv.includes(n);
const die = (m) => { console.error('FAIL letter-swap: ' + m); process.exit(1); };
const LIB = 'c030ee3ff256df91';
// ROW FIELDS
//   move         [[old x, y, z], [new x, y, z]] pairs: the sub-objects (lights) that sit elsewhere on the new mesh
//   top          the wanted step of the highest point in m; without it the top may move 2 mm
//   extra_level  true: the new mesh has one far level more; it gets the parts of the last old level
//   why          for the reader
// "with" beside the rows: imported meshes that no object shows. Those with bones get an identity root.
// It stops when a mesh is missing or imported twice, or when triangles, levels, bones, surfaces or a sub-object to move do not match.
const ALL_LEVELS = ['', '_LOD1', '_LOD2'];

const data = arg('--data');
const specFile = arg('--spec');
if (!specFile || !fs.existsSync(specFile)) die('give --spec <swaps.json>');
if (!data || !fs.existsSync(path.join(data, LIB))) die(`--data must name an ImportedData folder that holds ${LIB}`);
if (has('--write') && !arg('--backup')) die('--write needs --backup <folder>');
if (has('--write') && /Cities Skylines II/i.test(fs.realpathSync(data)) &&
    /Cities2\.exe/i.test(execFileSync('tasklist', ['/FI', 'IMAGENAME eq Cities2.exe'], { encoding: 'utf8' }))) die('Cities2 runs. Close the game first.');
const only = arg('--only') ? arg('--only').split(',') : null;
const imports = path.resolve(arg('--imports') || path.join(__dirname, '..', 'assets', 'import'));

const files = [];
(function walk(d) {
  for (const e of fs.readdirSync(d, { withFileTypes: true })) {
    const p = path.join(d, e.name);
    if (e.isDirectory()) walk(p); else if (e.name.endsWith('.Prefab')) files.push(p);
  }
})(data);
const manifests = new Map();
(function walk(d) {
  if (!fs.existsSync(d)) return;
  for (const e of fs.readdirSync(d, { withFileTypes: true })) {
    const p = path.join(d, e.name);
    if (e.isDirectory()) walk(p); else if (e.name.endsWith('.manifest.json')) manifests.set(e.name.slice(0, -14), p);
  }
})(imports);

const { open, close, components, setComponents, num, bound } = require('./prefab-text')(die);
const bones = (c) => [...c.matchAll(/"name": "([^"]+)",\n\s+"position": \{\n[^\n]*\n\s+(-?[\d.eE+-]+),\n\s+(-?[\d.eE+-]+),\n\s+(-?[\d.eE+-]+)/g)]
  .map((m) => ({ name: m[1], at: m.slice(2, 5).map(Number) }));

function mesh(asset, level) {
  const re = new RegExp(`^${asset}${level} Mesh_[0-9a-f]{32}\\.Prefab$`);
  const hit = files.filter((f) => re.test(path.basename(f)));
  if (hit.length !== 1) die(`${asset}${level}: ${hit.length} mesh prefabs, not 1${hit.length > 1 ? ' (imported twice)' : ' (not imported)'}`);
  return { file: hit[0], cid: fs.readFileSync(hit[0] + '.cid', 'utf8').trim() };
}
// a small prop may have one lower level only; old and new must agree
const levelsOf = (asset) => ALL_LEVELS.filter((l) => !l || files.some((f) => new RegExp(`^${asset}${l} Mesh_[0-9a-f]{32}\\.Prefab$`).test(path.basename(f))));
function object(name) {
  const hit = files.filter((f) => path.basename(f).replace(/(_[0-9a-f]{32})?\.Prefab$/, '') === name);
  if (hit.length !== 1) die(`${name}: ${hit.length} object prefabs, not 1`);
  return hit[0];
}

// moves sub-objects by their place; a second run finds them at the new place and changes nothing
function moveSubObjects(text, moves, name) {
  const re = /("m_Object": [^\n]+\n\s+"m_Position": \{\r?\n[^\n]*\n\s+"x": )(-?[\d.eE+-]+)(,\r?\n\s+"y": )(-?[\d.eE+-]+)(,\r?\n\s+"z": )(-?[\d.eE+-]+)/g;
  const all = [...text.matchAll(re)].map((m) => [m[2], m[4], m[6]].map(Number));
  const at = (p, q) => p.every((v, i) => Math.abs(v - q[i]) < 0.0015);
  for (const [a, b] of moves) {
    const old = all.filter((p) => at(p, a)).length, now = all.filter((p) => at(p, b)).length;
    if (old + now !== 1) die(`${name}: ${old} sub-objects at ${a}, ${now} at ${b}, not 1 in all`);
  }
  return text.replace(re, (m, h, x, i, y, j, z) => {
    const hit = moves.find(([a]) => at([x, y, z].map(Number), a));
    return hit ? h + hit[1][0] + i + hit[1][1] + j + hit[1][2] : m;
  });
}

const out = new Map();
const spec = JSON.parse(fs.readFileSync(specFile, 'utf8'));
const rows = spec.swaps.filter((r) => !only || only.includes(r.object));
if (!rows.length) die('no row to do');
for (const r of rows) {
  if (!manifests.has(r.to)) die(`${r.to}: no manifest under ${imports}`);
  const man = JSON.parse(fs.readFileSync(manifests.get(r.to), 'utf8'));
  const notes = [], old = levelsOf(r.from), LEVELS = r.extra_level ? levelsOf(r.to) : old;
  if (levelsOf(r.to).join() !== LEVELS.join() || LEVELS.slice(0, old.length).join() !== old.join() || (r.extra_level && LEVELS.length !== old.length + 1)) die(`${r.to}: levels ${levelsOf(r.to).join(' ') || 'none'}, the old mesh has ${old.join(' ')}`);
  if (r.extra_level) notes.push(`one more far level, ${LEVELS[LEVELS.length - 1]}`);
  const oldMesh = LEVELS.map((l) => old.includes(l) ? l : old[old.length - 1]).map((l) => mesh(r.from, l)), newMesh = LEVELS.map((l) => mesh(r.to, l));
  LEVELS.forEach((l, k) => {
    const a = open(oldMesh[k].file), b = open(newMesh[k].file), ca = components(a), cb = components(b);
    const want = man.tris[k] !== undefined ? man.tris[k] : man.tris['LOD' + k];
    const got = num(b.text, /"m_IndexCount": (\d+)/, 'index count') / 3;
    const ma = num(a.text, /"m_MeshCount": (\d+)/, 'mesh count'), mb = num(b.text, /"m_MeshCount": (\d+)/, 'mesh count');
    if (ma !== mb) die(`${r.to}${l}: ${mb} surfaces, the old mesh has ${ma}`);
    // the count in the prefab includes the window panes (two triangles each, far levels join some), the manifest's does not
    const panes = man.window_kit ? 2 * man.window_kit.panes : 0;
    if (mb === 1 ? got !== want : got <= want || got - want > Math.max(want * 0.05 + 300, panes)) die(`${r.to}${l}: ${got} triangles, the export has ${want}`);
    if (mb > 1 && k === 0) notes.push(`${got - want} pane triangles`);
    const P = 'ProceduralAnimationProperties';
    if (ca.has(P) !== cb.has(P)) die(`${r.to}${l}: bones in only one of the two meshes`);
    if (ca.has(P)) {
      const x = bones(ca.get(P)), y = bones(cb.get(P));
      if (!x.length || x.length !== y.length || !x.every((v, i) => v.name === y[i].name && v.at.every((q, j) => Math.abs(q - y[i].at[j]) <= 0.0011)))
        die(`${r.to}${l}: bones ${JSON.stringify(y)}, the old mesh has ${JSON.stringify(x)}`);
      cb.set(P, ca.get(P));
    }
    for (const c of ['BaseProperties', 'EmissiveProperties', 'ColorProperties']) if (ca.has(c)) cb.set(c, ca.get(c));
    for (const c of ca.keys()) if (!cb.has(c)) die(`${r.to}${l}: the old mesh has ${c}, this tool does not know it`);
    if (k === 0) {
      const lods = (cb.get('LodProperties') || '').match(/[0-9a-f]{32}/g) || [];
      if (lods.join() !== newMesh.slice(1).map((m) => m.cid).join()) die(`${r.to}: the import did not list its lower levels in order`);
      const ya = bound(a, 'max', 'y'), yb = bound(b, 'max', 'y');
      if (Math.abs(yb - ya - (r.top || 0)) > (r.top ? 0.02 : 0.002)) die(`${r.to}: the top is at ${yb} m, the old one at ${ya} m, wanted step ${r.top || 0}`);
      if (r.top) notes.push(`top +${(yb - ya).toFixed(2)} m`);
      for (const [s, x] of [['min', 'x'], ['max', 'x'], ['min', 'z'], ['max', 'z']]) {
        const d = bound(b, s, x) - bound(a, s, x);
        if (Math.abs(d) > 0.02) notes.push(`${s} ${x} ${d > 0 ? '+' : ''}${d.toFixed(2)} m`);
      }
      const lowA = bound(a, 'min', 'y'), lowB = bound(b, 'min', 'y');
      if (Math.abs(lowA + 0.01) < 1e-6 && lowB < lowA)
        b.text = b.text.replace(/("m_Bounds": \{[\s\S]*?"min": \{[\s\S]*?"y": )-?[\d.eE+-]+/, (_m, h) => h + '-0.01');
      else if (Math.abs(lowA - lowB) > 0.02) notes.push(`min y ${lowA} -> ${lowB}`);
    }
    setComponents(b, cb);
    out.set(b.file, close(b));
  });
  const f = object(r.object), was = out.has(f) ? out.get(f) : fs.readFileSync(f, 'utf8');
  const n = was.split('CID:' + oldMesh[0].cid).length - 1;
  if (n === 1) out.set(f, was.replace('CID:' + oldMesh[0].cid, 'CID:' + newMesh[0].cid));
  else if (n !== 0 || was.split('CID:' + newMesh[0].cid).length !== 2) die(`${r.object}: ${n} rows with ${r.from}, not 1`);
  if (r.move) {
    out.set(f, moveSubObjects(out.has(f) ? out.get(f) : was, r.move, r.object));
    notes.push(`${r.move.length} sub-objects moved`);
  }
  console.log(`${r.object}: ${r.from} -> ${r.to}${notes.length ? ' (' + notes.join(', ') + ')' : ''}`);
}

// a mesh with bones that no object shows still needs an identity root (gate BONEROOT of check-lift-align.js)
for (const name of spec.with || []) {
  if (!levelsOf(name).length) die(`${name}: not in the library`);
  for (const l of levelsOf(name)) {
    const { file } = mesh(name, l), was = fs.readFileSync(file, 'utf8');
    if (!was.includes('Game.Prefabs.ProceduralAnimationProperties')) continue;
    const N = '-?[0-9.]+(?:[eE][-+]?[0-9]+)?', T = '\\{\\s*"\\$type": (?:"[^"]*"|\\d+),\\s*';
    const re = new RegExp(`("name": "Root",\\s*"position": ${T}${N},\\s*${N},\\s*${N}\\s*\\},\\s*"rotation": ${T})${N}(,\\s*)${N}(,\\s*)${N}(,\\s*)${N}(\\s*\\},\\s*"scale": ${T})${N}(,\\s*)${N}(,\\s*)${N}`, 'g');
    if ((was.match(re) || []).length !== 1) die(`${name}${l}: no single root bone`);
    out.set(file, was.replace(re, '$010$020$030$041$051$061$071'));
  }
}

let changed = 0;
for (const [f, text] of out) {
  if (fs.readFileSync(f, 'utf8') === text) continue;
  changed++;
  if (!has('--write')) continue;
  const b = path.join(arg('--backup'), path.relative(data, f));
  fs.mkdirSync(path.dirname(b), { recursive: true });
  if (!fs.existsSync(b)) fs.copyFileSync(f, b);
  fs.writeFileSync(f, text);
}
console.log(`letter-swap: ${rows.length} objects, ${out.size} files checked, ${changed} ${has('--write') ? 'changed' : 'to change'}`);
