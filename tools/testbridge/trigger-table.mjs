#!/usr/bin/env node
// trigger-table.mjs (r48): the trigger guard's table in helpers.js, generated from the mod's C# trigger registrations.
//
// Why: r45 (2026-12-09) a bridge call engine.trigger("skiResort.focusLift", <one argument>) killed the game (UI.log "V8 fatal error:
// Empty MaybeLocal", exit 0x80000003). focusLift is TriggerBinding<Entity, Entity>. Colossal.UI.Binding's TriggerBinding<T1, T2>.Callback
// reads each argument with a native cohtml call (JsonReader.Read* -> cohtmlNative.Read*(binder)); its try / catch sees managed exceptions
// only, and a V8 fatal error in the native read ends the process. So the guard sits in the page, before the native call.
//
// The table: every `new TriggerBinding<T1, ...>(Group, "name", ...)` in mod/SkiResortMod (group constants resolved: `Group` is the file's
// own `const string Group`, `X.Group` is class X's), as "group.name": ["T1", ...]. helpers.js holds it between the BEGIN / END TRIGGER
// TABLE lines, and its guard (BEGIN / END TRIGGER GUARD) refuses a call to a listed trigger with the wrong argument count or a value
// that does not fit its type (Entity = {index, version} integers, int, float, bool, string).
//
// Usage (from the repo root or anywhere):
//   node tools/testbridge/trigger-table.mjs --write      rewrites the table in helpers.js
//   node tools/testbridge/trigger-table.mjs --check      exit 1 when helpers.js differs from the C# registrations (CI, preflight TRIGGERS)
//   node tools/testbridge/trigger-table.mjs --self-test  runs the guard in a sandbox against fake triggers and plants a stale table
import fs from 'node:fs';
import path from 'node:path';
import vm from 'node:vm';
import { fileURLToPath } from 'node:url';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(HERE, '..', '..');
const MOD = path.join(ROOT, 'mod', 'SkiResortMod');
const HELPERS = path.join(HERE, 'helpers.js');
const BEGIN = '// BEGIN TRIGGER TABLE';
const END = '// END TRIGGER TABLE';

function csFiles(dir, out = []) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) { if (e.name !== 'bin' && e.name !== 'obj') csFiles(p, out); }
    else if (e.name.endsWith('.cs')) out.push(p);
  }
  return out;
}

const stripComments = (t) => t.replace(/\/\*[\s\S]*?\*\//g, '').replace(/\/\/[^\n]*/g, '');

/** The C# registrations -> { "group.name": [types] }, sorted by key. Throws on a group it cannot resolve or a name registered twice. */
export function readRegistrations(files = csFiles(MOD)) {
  const groups = new Map();   // class name -> its const string Group
  const texts = files.map((f) => ({ f, cls: path.basename(f, '.cs').split('.')[0], text: stripComments(fs.readFileSync(f, 'utf8')) }));
  for (const { cls, text } of texts) {
    const m = /\bconst\s+string\s+Group\s*=\s*"([^"]+)"/.exec(text);
    if (m) groups.set(cls, m[1]);
  }
  const table = {};
  const re = /new\s+TriggerBinding\s*(?:<([^>]*)>)?\s*\(\s*([A-Za-z_][\w.]*)\s*,\s*"([^"]+)"/g;
  for (const { f, cls, text } of texts) {
    for (const m of text.matchAll(re)) {
      const types = m[1] ? m[1].split(',').map((s) => s.trim()).filter(Boolean) : [];
      let g = m[2];
      if (g === 'Group') g = groups.get(cls);
      else if (g.endsWith('.Group')) g = groups.get(g.slice(0, -'.Group'.length).split('.').pop());
      else g = undefined;
      if (!g) throw new Error(`${path.relative(ROOT, f)}: cannot resolve the group "${m[2]}" of trigger "${m[3]}"`);
      const key = `${g}.${m[3]}`;
      if (table[key]) throw new Error(`${key} is registered twice`);
      table[key] = types;
    }
  }
  return Object.fromEntries(Object.keys(table).sort().map((k) => [k, table[k]]));
}

export function tableBlock(table) {
  const lines = Object.entries(table).map(([k, v]) => `  ${JSON.stringify(k)}: ${JSON.stringify(v)},`);
  return `${BEGIN} (generated: node tools/testbridge/trigger-table.mjs --write; --check in CI and preflight TRIGGERS)\n` +
    `window.__TRIG_TABLE = {\n${lines.join('\n')}\n};\n${END}`;
}

function blockRange(text) {
  const a = text.indexOf(BEGIN), b = text.indexOf(END);
  if (a < 0 || b < a) throw new Error('helpers.js has no BEGIN / END TRIGGER TABLE block');
  return [a, b + END.length];
}

/** The table helpers.js holds now (evaluated in a sandbox). */
export function helpersTable(text) {
  const [a, b] = blockRange(text);
  const ctx = { window: {} };
  vm.runInNewContext(text.slice(a, b), ctx);
  return ctx.window.__TRIG_TABLE;
}

/** Differences between two tables, one line each ([] = equal). */
export function diffTables(want, have) {
  const out = [];
  for (const k of Object.keys(want)) {
    if (!have || !(k in have)) out.push(`missing in helpers.js: ${k}(${want[k].join(', ')})`);
    else if (JSON.stringify(want[k]) !== JSON.stringify(have[k])) out.push(`${k}: C# takes (${want[k].join(', ')}), helpers.js says (${have[k].join(', ')})`);
  }
  for (const k of Object.keys(have || {})) if (!(k in want)) out.push(`not registered in C#: ${k}`);
  return out;
}

/** Runs the guard block of helpers.js in a sandbox with a fake engine. Returns { ctx, calls }. */
export function sandbox(text, table) {
  const g0 = text.indexOf('// BEGIN TRIGGER GUARD'), g1 = text.indexOf('// END TRIGGER GUARD');
  if (g0 < 0 || g1 < g0) throw new Error('helpers.js has no BEGIN / END TRIGGER GUARD block');
  const calls = [];
  const engine = { trigger(name, ...args) { calls.push([name, ...args]); } };
  const ctx = { window: { __TRIG_TABLE: table }, engine, console: { error() {}, warn() {} } };
  ctx.window.engine = engine;
  vm.createContext(ctx);
  vm.runInContext('var window = this.window; ' + text.slice(g0, g1), ctx);
  return { ctx, calls };
}

function selfTest() {
  const text = fs.readFileSync(HELPERS, 'utf8');
  const want = readRegistrations();
  let fails = 0;
  const check = (cond, what) => { if (!cond) { fails++; console.log(`FAIL  self-test: ${what}`); } };
  check(Object.keys(want).length >= 60, `at least 60 triggers read from C# (got ${Object.keys(want).length})`);
  check(JSON.stringify(want['skiResort.focusLift']) === '["Entity","Entity"]', 'focusLift reads as (Entity, Entity)');
  check(JSON.stringify(want['skiResort.toggleHub']) === '[]', 'toggleHub reads as ()');
  check(JSON.stringify(want['skiResortDev.trail']) === '["string"]', 'skiResortDev.trail reads its group through StationPlaceProbeUISystem.Group');
  // A planted stale table must fail the comparison.
  const stale = { ...want, 'skiResort.focusLift': ['Entity'] };
  delete stale['skiResort.toggleHub'];
  stale['skiResort.gone'] = [];
  check(diffTables(want, stale).length === 3, 'a stale table gives three differences');
  check(diffTables(want, JSON.parse(JSON.stringify(want))).length === 0, 'an equal table gives none');

  const { ctx, calls } = sandbox(text, want);
  const w = ctx.window, e = ctx.engine;
  const E = { index: 12, version: 1 };
  const throws = (f) => { try { f(); return null; } catch (err) { return String(err.message || err); } };
  check(w.__trigGuard && w.__trigGuard.armed === true, 'the guard arms on engine.trigger');
  check(throws(() => e.trigger('skiResort.focusLift', E, { index: 0, version: 0 })) === null && calls.length === 1, 'focusLift with two entities goes through');
  const r45 = throws(() => e.trigger('skiResort.focusLift', E));
  check(r45 !== null && /focusLift/.test(r45) && /2/.test(r45) && calls.length === 1, 'the r45 call (focusLift, one argument) is refused before the game sees it');
  check(throws(() => e.trigger('skiResort.focusLift', null, E)) !== null && calls.length === 1, 'a null Entity is refused');
  check(throws(() => e.trigger('skiResort.focusLift', 12, E)) !== null && calls.length === 1, 'a bare number for an Entity is refused');
  check(throws(() => e.trigger('skiResort.focusLift', { index: 1.5, version: 1 }, E)) !== null, 'a fractional entity index is refused');
  check(throws(() => e.trigger('skiResort.setTicketPrice', '40')) !== null, 'a string for an int is refused');
  check(throws(() => e.trigger('skiResort.setTicketPrice', 40.5)) !== null, 'a fraction for an int is refused');
  check(throws(() => e.trigger('skiResort.setHubOpen', 1)) !== null, 'a number for a bool is refused');
  check(throws(() => e.trigger('skiResort.setHubOpen', true)) === null, 'a bool goes through');
  check(throws(() => e.trigger('skiResort.toggleHub', true)) !== null, 'an extra argument is refused');
  check(throws(() => e.trigger('skiResort.toggleHub')) === null, 'no argument goes through');
  check(throws(() => e.trigger('skiResortDev.trail', 'list')) === null, 'a dev trigger with its string goes through');
  const before = calls.length;
  check(throws(() => e.trigger('menu.saveGame', 'x')) === null && calls.length === before + 1, 'a vanilla trigger is not checked');
  check(throws(() => e.trigger('skiResort.notAThing', 1)) === null && w.__trigGuard.unknown >= 1, 'an unlisted skiResort trigger passes with a count (it cannot crash: no binding reads it)');
  // r58: a value binding's subscribe / unsubscribe (the game's bindValue / bindMap, with or without a key) is not a mod trigger: it
  // passes, warns not and counts in bindings. Field Player.log 2026-12-09 had one "not in the table" line per subscribe.
  const unknown0 = w.__trigGuard.unknown, sent0 = calls.length;
  check(throws(() => e.trigger('skiResort.liftRiders.subscribe')) === null && throws(() => e.trigger('skiResort.liftRiders.unsubscribe')) === null
    && throws(() => e.trigger('skiResort.lodgeSeats.unsubscribe', 'k', false)) === null && calls.length === sent0 + 3, 'binding subscribe / unsubscribe calls go through');
  check(w.__trigGuard.unknown === unknown0 && w.__trigGuard.bindings === 3, 'binding subscribe / unsubscribe calls count as bindings, not as unknown triggers');
  check(throws(() => e.trigger('skiResort.liftRiders.notASubscribe')) === null && w.__trigGuard.unknown === unknown0 + 1, 'another dotted skiResort name still counts as unknown');
  check(throws(() => e.trigger('skiResort.subscribe')) === null && w.__trigGuard.unknown === unknown0 + 2, 'a bare "skiResort.subscribe" is no binding call: unknown');
  // A listed trigger keeps its check even when its name ends like a binding call.
  const { ctx: ctx2 } = sandbox(text, { ...want, 'skiResort.planted.subscribe': ['Entity'] });
  check(throws(() => ctx2.engine.trigger('skiResort.planted.subscribe')) !== null, 'a listed trigger named like a subscribe call is still checked');
  check(throws(() => w.__trig('skiResort.focusLift', E)) !== null, '__trig refuses too');
  check(w.__trigGuard.refused >= 8 && /focusLift|toggleHub/.test(w.__trigGuard.last), 'the guard counts refusals and keeps the last');
  // Injecting helpers.js again must not wrap twice.
  vm.runInContext(text.slice(text.indexOf('// BEGIN TRIGGER GUARD'), text.indexOf('// END TRIGGER GUARD')), ctx);
  const n = calls.length;
  e.trigger('skiResort.toggleHub');
  check(calls.length === n + 1 && ctx.engine.__rawTrigger && !ctx.engine.__rawTrigger.__guard, 'a second injection keeps one wrapper');
  if (fails) { console.log(`FAIL  trigger-table self-test: ${fails} failure(s)`); process.exit(1); }
  console.log('PASS  trigger-table self-test (C# read, stale table, guard refusals, vanilla pass-through, re-injection)');
}

function main() {
  const argv = process.argv.slice(2);
  if (argv.includes('--self-test')) return selfTest();
  const want = readRegistrations();
  const text = fs.readFileSync(HELPERS, 'utf8');
  if (argv.includes('--write')) {
    const [a, b] = blockRange(text);
    const next = text.slice(0, a) + tableBlock(want) + text.slice(b);
    if (next !== text) fs.writeFileSync(HELPERS, next);
    console.log(`PASS  trigger table written: ${Object.keys(want).length} trigger(s)${next === text ? ' (no change)' : ''}`);
    return;
  }
  const diff = diffTables(want, helpersTable(text));
  if (diff.length) {
    for (const l of diff) console.log(`FAIL  ${l}`);
    console.log(`FAIL  helpers.js trigger table is stale (${diff.length} difference(s)): run node tools/testbridge/trigger-table.mjs --write`);
    process.exit(1);
  }
  console.log(`PASS  trigger table matches the C# registrations: ${Object.keys(want).length} trigger(s)`);
}

main();
