#!/usr/bin/env node
// Puts newly imported mesh letters behind objects that exist already (all rights reserved, see LICENSE).
//   node tools/letter-swap.js --spec <swaps.json> --data <ImportedData> [--only <object,...>] [--write --backup <folder>]     default: dry run
// The Editor makes a new mesh prefab for each import. It lacks what we added to the old one by hand. For each row of the spec
// (object, from, to) this tool copies BaseProperties, ColorProperties, EmissiveProperties and the bones from the old mesh prefabs
// to the new ones, keeps the tower's lower bound at the ground, and points the object at the new mesh. The object keeps name, type and id.
// "move" of a row: [[old x, y, z], [new x, y, z]] pairs, the sub-objects (lights) that sit elsewhere on the new mesh.
// It stops, and writes nothing, when: a sub-object to move is not there once, a mesh is missing or imported twice, a triangle count differs from the manifest of the
// export, bones have other names or places, the top moved more than 2 mm ("top" of the row: the step in m that is wanted), the level list is wrong, or the game runs. Exit 0 / 1.
'use strict';
const fs = require('fs');
const path = require('path');
const { execFileSync } = require('child_process');

const arg = (n) => { const i = process.argv.indexOf(n); return i < 0 ? null : process.argv[i + 1]; };
const has = (n) => process.argv.includes(n);
const die = (m) => { console.error('FAIL letter-swap: ' + m); process.exit(1); };
const LIB = 'c030ee3ff256df91';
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

// ---- text of a prefab with type names in place of the type numbers --------------------------------------------------------------
function open(file) {
  const raw = fs.readFileSync(file, 'utf8');
  if (raw.charCodeAt(0) === 0xfeff) die(file + ' has a BOM');
  const names = {};
  for (const m of raw.matchAll(/"\$type": "(\d+)\|([^"]+)"/g)) names[m[1]] = m[2];
  const text = raw.replace(/\r\n/g, '\n').replace(/"\$type": (?:"\d+\|([^"]+)"|(\d+))/g, (m, full, n) => {
    if (!full && !names[n]) die(`${file}: type ${n} is not declared`);
    return `"$type": "@${full || names[n]}"`;
  });
  return { file, text, crlf: raw.includes('\r\n') };
}
function close(p) {
  const types = new Map();
  let id = 0;
  const text = p.text.replace(/"\$id": \d+/g, () => `"$id": ${id++}`).replace(/"\$type": "@([^"]+)"/g, (m, name) => {
    if (types.has(name)) return `"$type": ${types.get(name)}`;
    types.set(name, types.size);
    return `"$type": "${types.get(name)}|${name}"`;
  });
  if (/\$iref/.test(text)) die(p.file + ' has inner references, the ids may not be numbered again');
  return p.crlf ? text.replace(/\n/g, '\r\n') : text;
}
const HEAD = /("components": \{\n[^\n]*\n[^\n]*\n\s+"\$rlength": )(\d+)(,\n\s+"\$rcontent": \[)\n?([\s\S]*?)\n?(        \]\n    \},\n    "m_GeometryAsset")/;
function components(p) {
  const m = p.text.match(HEAD);
  if (!m) die(p.file + ': no component list');
  const list = m[4].trim() ? m[4].split(/,\n(?=            \{\n)/) : [];
  if (list.length !== Number(m[2])) die(`${p.file}: ${list.length} components, $rlength ${m[2]}`);
  const map = new Map();
  for (const c of list) map.set(c.match(/"\$type": "@Game\.Prefabs\.(\w+), Game"/)[1], c);
  return map;
}
const setComponents = (p, map) => { p.text = p.text.replace(HEAD, (_m, a, _n, b, _c, z) => `${a}${map.size}${b}\n${[...map.values()].join(',\n')}\n${z}`); };
const num = (t, re, what) => { const m = t.match(re); if (!m) die('no ' + what); return Number(m[1]); };
const bound = (p, side, axis) => num(p.text, new RegExp(`"m_Bounds": \\{[\\s\\S]*?"${side}": \\{[\\s\\S]*?"${axis}": (-?[\\d.eE+-]+)`), 'bounds in ' + p.file);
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
const rows = JSON.parse(fs.readFileSync(specFile, 'utf8')).swaps.filter((r) => !only || only.includes(r.object));
if (!rows.length) die('no row to do');
for (const r of rows) {
  if (!manifests.has(r.to)) die(`${r.to}: no manifest under ${imports}`);
  const man = JSON.parse(fs.readFileSync(manifests.get(r.to), 'utf8'));
  const LEVELS = levelsOf(r.from);
  if (levelsOf(r.to).join() !== LEVELS.join()) die(`${r.to}: levels ${levelsOf(r.to).join(' ') || 'none'}, the old mesh has ${LEVELS.join(' ')}`);
  const oldMesh = LEVELS.map((l) => mesh(r.from, l)), newMesh = LEVELS.map((l) => mesh(r.to, l));
  const notes = [];
  LEVELS.forEach((l, k) => {
    const a = open(oldMesh[k].file), b = open(newMesh[k].file), ca = components(a), cb = components(b);
    const want = man.tris[k] !== undefined ? man.tris[k] : man.tris['LOD' + k];
    const got = num(b.text, /"m_IndexCount": (\d+)/, 'index count') / 3;
    const ma = num(a.text, /"m_MeshCount": (\d+)/, 'mesh count'), mb = num(b.text, /"m_MeshCount": (\d+)/, 'mesh count');
    if (ma !== mb) die(`${r.to}${l}: ${mb} surfaces, the old mesh has ${ma}`);
    // the count in the prefab includes the window panes, the manifest's does not
    if (mb === 1 ? got !== want : got <= want || got > want * 1.05 + 300) die(`${r.to}${l}: ${got} triangles, the export has ${want}`);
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
