#!/usr/bin/env node
// trail-terrain-check.mjs: the trail tool's terrain test for the bridge. Pass = the terrain checksum does not change: 0 points.
// The first T2a build raised the terrain by up to 92 m along 3 strokes, and the next save kept it (T2a-REPORT 8). Since then the tool is
// our own ToolBaseSystem (preflight TRAILTERRAIN). This script is the in-game proof, run by hand in a game slot (dev build, bridge* save):
//   1  node tools/testbridge/trail-terrain-check.mjs snap  <scratch>/t-before.json     heights + checksum on the grid
//   2  powershell -File tools/testbridge/focus-game.ps1                                (the strokes need real input focus)
//   3  node tools/testbridge/trail-terrain-check.mjs strokes                           opens the tool, draws 3 strokes, closes it
//   4  node tools/testbridge/trail-terrain-check.mjs snap  <scratch>/t-after.json
//   5  node tools/testbridge/trail-terrain-check.mjs diff  <scratch>/t-before.json <scratch>/t-after.json
//   6  save under a new bridge-* name (__dsave), quit (__dexit), start-game.ps1, load it from the MAIN MENU (__dload), wait-ready.ps1,
//      snap t-load.json, diff before vs t-load. Not a load from the pause menu: on this site a load from inside a city reads 63 points
//      up to 0.8 m off even for the untouched original save (a vanilla load-path effect, T2a re-check 2026-12-03), so it cannot pass.
//   The `before` snap must come from a city loaded from the main menu too.
// Options: --x0 --z0 --x1 --z1 --step (default the T2a site: x -1440..-1060, z -2840..-2560, 5 m; bridgerel105corwen) and, for strokes,
// --zoom / --tilt are not set here: frame the camera on the site first (the T2a slot used wx -1250, wz -2700, zoom 900, tilt 55, yaw 0).
// The strokes run along +x at three z rows of the grid, the middle one with Ctrl + wheel twice mid-drag (a width change while drawing).
// catstroke [--skiway] [--create]: the same site in the trail tool's Cat track mode (r247). It opens the mode (dev trigger "tool cat"),
// draws two pieces as real strokes (the second branches off the first's middle), waits for their full solves, prints the grade status
// ("tool grade") and, with --create, presses the dock's Create: the pieces are graded and built in join order in one PostTool apply.
// The terrain diff of the steps above then shows the graded ground (a FAIL there is expected after --create).
// Exit: 0 pass (or snap / strokes / catstroke done), 1 fail or a bridge error. Prints one RESULT line.
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const args = process.argv.slice(2);
const opt = (name, def) => { const i = args.indexOf('--' + name); return i >= 0 ? Number(args[i + 1]) : def; };
const grid = { x0: opt('x0', -1440), z0: opt('z0', -2840), x1: opt('x1', -1060), z1: opt('z1', -2560), step: opt('step', 5) };

function call(kind, payload, timeout = 60) {
  const b = Buffer.from(payload, 'utf8').toString('base64');
  const out = execFileSync(process.execPath, [path.join(here, 'bridge-call.mjs'), kind, b, '--timeout', String(timeout)], { encoding: 'utf8' });
  return JSON.parse(out.trim());
}
const op = (o, timeout) => call('--op', JSON.stringify(o), timeout);
const js = (e, timeout) => call('--js', e, timeout);
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

/** Heights rounded to 0.1 m (the bridge's own rounding) and an order-sensitive checksum of them. */
function checksum(rows) {
  let h = 2166136261 >>> 0, n = 0;
  for (const row of rows) for (const v of row) { h = Math.imul(h ^ Math.round(v * 10), 16777619) >>> 0; n++; }
  return { points: n, fnv: h.toString(16) };
}

function diff(a, b) {
  let changed = 0, max = 0;
  for (let i = 0; i < a.rows.length; i++) for (let j = 0; j < a.rows[i].length; j++) {
    const d = Math.abs(a.rows[i][j] - b.rows[i][j]);
    if (d > 0) changed++;
    max = Math.max(max, d);
  }
  return { changed, max };
}

async function strokes() {
  const zs = [grid.z0 + 40, (grid.z0 + grid.z1) / 2, grid.z1 - 40];
  const xa = grid.x0 + 40, xm = (grid.x0 + grid.x1) / 2, xb = grid.x1 - 40;
  const steps = [];
  zs.forEach((z, k) => {
    steps.push({ op: 'move', wx: xa, wz: z }, { op: 'wait', frames: 10 }, { op: 'down' }, { op: 'move', wx: xm, wz: z + 10, frames: 45 });
    if (k === 1) steps.push({ op: 'keydown', key: 'ctrl' }, { op: 'wheel', delta: 120 }, { op: 'wait', frames: 4 }, { op: 'wheel', delta: 120 }, { op: 'keyup', key: 'ctrl' });
    steps.push({ op: 'move', wx: xb, wz: z, frames: 45 }, { op: 'wait', frames: 5 }, { op: 'up' }, { op: 'wait', frames: 40 });
  });
  const open = js('(engine.trigger("skiResortDev.trail", "tool on 30"), "ok")');
  if (!open.ok) throw new Error('tool on: ' + JSON.stringify(open));
  await sleep(500);
  const started = op({ op: 'seq', steps });
  if (started.ok === false) throw new Error('seq: ' + JSON.stringify(started));
  for (let i = 0; i < 120; i++) {
    await sleep(500);
    const s = op({ op: 'seqStatus' });
    if (s.done) {
      js('(engine.trigger("skiResortDev.trail", "tool off"), "ok")');
      if (s.error) throw new Error('seq error: ' + s.error);
      return;
    }
  }
  throw new Error('seq did not finish in 60 s');
}

/** Two Cat track pieces drawn with the mouse, graded (and built with --create). */
async function catStroke() {
  const zm = (grid.z0 + grid.z1) / 2, xa = grid.x0 + 40, xm = (grid.x0 + grid.x1) / 2, xb = grid.x1 - 40;
  const steps = [
    { op: 'move', wx: xa, wz: zm }, { op: 'wait', frames: 10 }, { op: 'down' }, { op: 'move', wx: xb, wz: zm + 20, frames: 60 },
    { op: 'wait', frames: 5 }, { op: 'up' }, { op: 'wait', frames: 40 },
    { op: 'move', wx: xm, wz: zm + 10 }, { op: 'wait', frames: 10 }, { op: 'down' }, { op: 'move', wx: xm + 30, wz: grid.z1 - 30, frames: 45 },
    { op: 'wait', frames: 5 }, { op: 'up' }, { op: 'wait', frames: 40 },
  ];
  const dev = (c) => js('(engine.trigger("skiResortDev.trail", ' + JSON.stringify(c) + '), "ok")');
  if (!dev('tool cat' + (args.includes('--skiway') ? ' skiway' : '')).ok) throw new Error('tool cat failed');
  await sleep(500);
  const started = op({ op: 'seq', steps });
  if (started.ok === false) throw new Error('seq: ' + JSON.stringify(started));
  for (let i = 0; i < 120; i++) {
    await sleep(500);
    const s = op({ op: 'seqStatus' });
    if (s.done) {
      if (s.error) throw new Error('seq error: ' + s.error);
      break;
    }
  }
  await sleep(3000);   // the debounced full solves on the worker
  dev('tool grade');
  if (args.includes('--create')) {
    js('(engine.trigger("skiResort.setDrawRun", "create", 1), "ok")');
    await sleep(1500);
    dev('tool grade');
  }
}

try {
  const cmd = args[0];
  if (cmd === 'snap') {
    const r = op({ op: 'heights', ...grid });
    if (!r.rows) throw new Error('heights: ' + JSON.stringify(r).slice(0, 300));
    const c = checksum(r.rows);
    fs.writeFileSync(args[1], JSON.stringify({ grid, checksum: c, rows: r.rows }));
    console.log(`RESULT snap ${c.points} points, checksum ${c.fnv}, min ${r.min} max ${r.max} -> ${args[1]}`);
  } else if (cmd === 'strokes') {
    await strokes();
    console.log('RESULT strokes: 3 drawn (see the [create] lines in SkiResortMod.Mod.log)');
  } else if (cmd === 'catstroke') {
    await catStroke();
    console.log('RESULT catstroke: 2 pieces drawn' + (args.includes('--create') ? ' and created' : '') + ' (see the [grade] and [track] lines in SkiResortMod.Mod.log)');
  } else if (cmd === 'diff') {
    const a = JSON.parse(fs.readFileSync(args[1], 'utf8')), b = JSON.parse(fs.readFileSync(args[2], 'utf8'));
    if (JSON.stringify(a.grid) !== JSON.stringify(b.grid)) throw new Error('the two snaps use different grids');
    const d = diff(a, b);
    const pass = d.changed === 0 && a.checksum.fnv === b.checksum.fnv;
    console.log(`RESULT ${pass ? 'PASS' : 'FAIL'} terrain: ${d.changed} of ${a.checksum.points} points changed, max |dh| ${d.max.toFixed(2)} m, ` +
                `checksum ${a.checksum.fnv} -> ${b.checksum.fnv}`);
    process.exit(pass ? 0 : 1);
  } else {
    console.log('usage: trail-terrain-check.mjs snap <file> | strokes | catstroke [--skiway] [--create] | diff <before> <after>  [--x0 --z0 --x1 --z1 --step]');
    process.exit(1);
  }
} catch (e) {
  console.log('RESULT ERROR ' + e.message);
  process.exit(1);
}
