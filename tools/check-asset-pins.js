#!/usr/bin/env node
/*
 * check-asset-pins.js - gate ASSETPIN: a new asset letter may not ship less than the shipped letter. Reads tools/asset-pins.json
 * (atlas px, px/m per part class, roof seam px/m, Normal sha1, chair plate rule per shipped mesh). A later letter or a rewritten manifest
 * below a pin FAILS unless a waiver (family, letters, metric, reason, ref) lists it.
 * Usage: node tools/check-asset-pins.js [--seed | --self-test] [--root <dir>] [--pins <file>]   (exit 0 PASS, 1 FAIL, 2 read error)
 */
"use strict";
const fs = require("fs");
const os = require("os");
const path = require("path");

const TOLERANCE = 0.03; // px/m values may sit this far under a pin (a re-bake shifts the third digit)

/** { family, letter } of a mesh name; null when the name does not end in a capital letter. */
function splitName(name) {
  const m = /^(.+)([A-Z])$/.exec(name);
  return m ? { family: m[1], letter: m[2] } : null;
}

const num = (v) => (typeof v === "number" && isFinite(v) ? v : null);
const r2 = (v) => Math.round(v * 100) / 100;

/** The comparable numbers of one manifest. Manifests come from many generators, so each known density shape is read in turn. */
function extractMetrics(m, name) {
  const out = { atlas_px: null, ppm: {}, roof_seam_ppm: null, normal_sha1: null, plate: null };
  for (const k of ["atlas_px", "atlas", "texture_px", "tex"]) {
    if (num(m[k]) !== null) { out.atlas_px = m[k]; break; }
  }
  const put = (key, v) => { if (num(v) !== null) out.ppm[key] = r2(v); };
  const d1 = m.detail1 && m.detail1.density && m.detail1.density.classes;
  if (d1) for (const [c, e] of Object.entries(d1)) put(c, e && e.px_per_m);
  if (m.shipped_density) put("_w1", m.shipped_density.median_w1);
  for (const [k, pre] of [["ppm_by_material", "mat:"], ["ppm_by_prefix", "pre:"]]) {
    for (const [c, e] of Object.entries(m[k] || {})) put(pre + c, Array.isArray(e) ? e[0] : e && (e.p50 !== undefined ? e.p50 : e.median));
  }
  const dens = m.density_px_per_m;
  if (dens && typeof dens === "object") {
    if (num(dens.median) !== null) put("_all", dens.median);
    else for (const [c, e] of Object.entries(dens)) put(c, e && typeof e === "object" ? e.median : e);
  }
  for (const [c, v] of Object.entries(m.density_hero_px_per_m || {})) put("hero:" + c, v);
  if (m.px_per_m_parts) put("_all", m.px_per_m_parts.median);
  if (m.px_per_m && typeof m.px_per_m === "object") put("_all", m.px_per_m.median);
  if (m.density && typeof m.density === "object" && num(m.density.median) !== null) put("_all", m.density.median);
  if (m.texel_density_px_per_m && typeof m.texel_density_px_per_m === "object") {
    for (const [c, v] of Object.entries(m.texel_density_px_per_m)) put(c, v);
  }
  if (m.roof_seams && num(m.roof_seams.px_per_m_median) !== null) out.roof_seam_ppm = r2(m.roof_seams.px_per_m_median);
  const nf = m.files && m.files[name + "_Normal.png"];
  if (nf && nf.sha1) out.normal_sha1 = nf.sha1;
  const args = m.args;
  if (args && typeof args === "object" && !Array.isArray(args) && args.plate_number !== undefined) {
    out.plate = { value: String(args.plate_number), t124: !!(m.t124_tiles || args.t124_tiles) };
  }
  return out;
}

/** A pin is the metrics worth keeping; null when the manifest gives nothing to pin. */
function makePin(metrics, split, prefabs, since) {
  const pin = { family: split.family, letter: split.letter, since: since || new Date().toISOString().replace(/\.\d+Z$/, "Z"), prefabs: [...prefabs].sort() };
  if (metrics.atlas_px !== null) pin.atlas_px = metrics.atlas_px;
  if (Object.keys(metrics.ppm).length) pin.ppm = metrics.ppm;
  if (metrics.roof_seam_ppm !== null) pin.roof_seam_ppm = metrics.roof_seam_ppm;
  if (metrics.normal_sha1) pin.normal_sha1 = metrics.normal_sha1;
  if (metrics.plate) pin.plate_required = true;
  const measured = pin.atlas_px !== undefined || pin.ppm || pin.roof_seam_ppm !== undefined || pin.normal_sha1 || pin.plate_required;
  return measured ? pin : null;
}

/** Violations of a pin by one manifest's metrics: [{ metric, detail }]. */
function compare(pin, cand) {
  const v = [];
  if (pin.atlas_px !== undefined) {
    if (cand.atlas_px === null) v.push({ metric: "atlas_px", detail: "no atlas size in the manifest (pin " + pin.atlas_px + ")" });
    else if (cand.atlas_px < pin.atlas_px) v.push({ metric: "atlas_px", detail: cand.atlas_px + " px, pin " + pin.atlas_px + " px" });
  }
  if (pin.ppm) {
    const classes = Object.keys(pin.ppm);
    const have = classes.filter((c) => cand.ppm[c] !== undefined);
    if (classes.length && have.length === 0) v.push({ metric: "ppm:*", detail: "no pinned density class in the manifest (" + classes.length + " pinned)" });
    for (const c of have) {
      if (cand.ppm[c] < pin.ppm[c] * (1 - TOLERANCE)) v.push({ metric: "ppm:" + c, detail: cand.ppm[c] + " px/m, pin " + pin.ppm[c] + " px/m" });
    }
  }
  if (pin.roof_seam_ppm !== undefined) {
    if (cand.roof_seam_ppm === null) v.push({ metric: "roof_seam_ppm", detail: "no roof seam density in the manifest (pin " + pin.roof_seam_ppm + ")" });
    else if (cand.roof_seam_ppm < pin.roof_seam_ppm * (1 - TOLERANCE)) v.push({ metric: "roof_seam_ppm", detail: cand.roof_seam_ppm + " px/m, pin " + pin.roof_seam_ppm + " px/m" });
  }
  if (pin.normal_sha1) {
    if (cand.normal_sha1 !== pin.normal_sha1) v.push({ metric: "normal_sha1", detail: "Normal map " + (cand.normal_sha1 ? cand.normal_sha1.slice(0, 10) : "missing") + ", pin " + pin.normal_sha1.slice(0, 10) });
  }
  if (pin.plate_required) {
    const ok = cand.plate && (cand.plate.value.trim() !== "" || cand.plate.t124);
    if (!ok) v.push({ metric: "plate_number", detail: "plate_number is blank and no t124_tiles flag" });
  }
  return v;
}

function waiverMatches(w, metric, family, letter, mesh) {
  const fams = [].concat(w.for || w.family || []);
  if (!fams.some((f) => f === family || f === mesh)) return false;
  if (w.letters && !w.letters.includes(letter)) return false;
  const wm = w.metric || "*";
  return wm === "*" || wm === metric || (wm.endsWith(":*") && metric.startsWith(wm.slice(0, -1)));
}

/** Problems with the waiver list itself: a waiver needs for, metric, reason and ref. */
function waiverProblems(waivers) {
  const out = [];
  (waivers || []).forEach((w, i) => {
    for (const k of ["metric", "reason", "ref"]) if (!w[k] || !String(w[k]).trim()) out.push("waiver #" + (i + 1) + " has no " + k);
    if (![].concat(w.for || w.family || []).length) out.push("waiver #" + (i + 1) + " names no family");
  });
  return out;
}

function walk(dir, fn) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) walk(p, fn); else fn(p, e.name);
  }
}

/** name -> { file, manifest } for assets/import (the archive folder holds retired work). */
function loadManifests(importDir) {
  const out = new Map();
  if (!fs.existsSync(importDir)) return out;
  const skip = (p) => /[\\/]archive[\\/]/i.test(p);
  walk(importDir, (p, n) => {
    if (!n.endsWith(".manifest.json") || skip(p)) return;
    try { out.set(n.slice(0, -".manifest.json".length), { file: p, manifest: JSON.parse(fs.readFileSync(p, "utf8")) }); } catch (e) { /* an unreadable manifest is not an asset */ }
  });
  return out;
}

/** mesh asset name -> Set of shipped prefab names that reference its mesh prefab, read from the mirror. */
function loadShipped(root) {
  const mirror = path.join(root, "gamedata-mirror", "ImportedData");
  const shipped = JSON.parse(fs.readFileSync(path.join(root, "tools", "shipped-prefabs.json"), "utf8")).prefabs;
  const cidMesh = new Map();
  walk(mirror, (p, n) => {
    const m = /^(.+) Mesh_[0-9a-f]{32}\.Prefab\.cid$/.exec(n);
    if (m && !/_LOD\d+$/.test(m[1])) cidMesh.set(fs.readFileSync(p, "utf8").trim().toLowerCase(), m[1]);
  });
  const meshes = new Map();
  for (const s of shipped) {
    const f = path.join(mirror, s.file || (s.name + "/" + s.name + ".Prefab"));
    if (!fs.existsSync(f)) continue;
    const text = fs.readFileSync(f, "utf8");
    for (const m of text.matchAll(/CID:([0-9a-f]{32})/gi)) {
      const mesh = cidMesh.get(m[1].toLowerCase());
      if (!mesh) continue;
      if (!meshes.has(mesh)) meshes.set(mesh, new Set());
      meshes.get(mesh).add(s.name);
    }
  }
  return meshes;
}

/**
 * The whole check on plain data: pins file object, manifests Map, shipped Map (mesh -> prefab names; null skips the coverage rule).
 * Returns { lines, fails, waived, unusedWaivers }.
 */
function runCheck(pinsFile, manifests, shipped) {
  const lines = [];
  let fails = 0, waived = 0;
  const waivers = pinsFile.waivers || [];
  const used = new Set();
  for (const p of waiverProblems(waivers)) { lines.push("FAIL  " + p); fails++; }
  const pins = pinsFile.pins || {};
  const byFamily = new Map();
  for (const [mesh, pin] of Object.entries(pins)) {
    if (!byFamily.has(pin.family)) byFamily.set(pin.family, []);
    byFamily.get(pin.family).push({ mesh, pin });
  }
  for (const [family, list] of byFamily) {
    const topLetter = list.map((x) => x.pin.letter).sort().pop();
    const pinnedLetters = new Set(list.map((x) => x.pin.letter));
    for (const { mesh, pin } of list) {
      const own = manifests.get(mesh);
      if (!own) { lines.push("FAIL  " + mesh + ": pinned, but no manifest " + mesh + ".manifest.json under assets/import"); fails++; continue; }
      const cands = [{ name: mesh, letter: pin.letter, entry: own }];
      if (pin.letter === topLetter) {
        for (const [name, entry] of manifests) {
          const s = splitName(name);
          if (!s || s.family !== family || s.letter <= pin.letter || pinnedLetters.has(s.letter)) continue;
          if (shipped && shipped.has(name)) continue;
          const at = entry.manifest.written_utc;
          if (!at || !pin.since || at <= pin.since) continue;
          cands.push({ name, letter: s.letter, entry });
        }
      }
      for (const c of cands) {
        const metrics = extractMetrics(c.entry.manifest, c.name);
        for (const v of compare(pin, metrics)) {
          const wi = waivers.findIndex((w) => waiverMatches(w, v.metric, family, c.letter, c.name));
          if (wi >= 0 && waiverProblems([waivers[wi]]).length === 0) { used.add(wi); waived++; lines.push("WAIVED " + c.name + " " + v.metric + ": " + v.detail + " (" + waivers[wi].ref + ")"); continue; }
          fails++;
          lines.push("FAIL  " + c.name + " " + v.metric + ": " + v.detail + (c.name === mesh ? " [shipped letter " + pin.letter + "]" : " [pinned on " + mesh + "]"));
        }
      }
    }
  }
  if (shipped) {
    for (const [mesh, prefabs] of shipped) {
      const e = manifests.get(mesh), s = splitName(mesh);
      if (!e || !s || pins[mesh]) continue;
      if (!makePin(extractMetrics(e.manifest, mesh), s, prefabs)) continue;
      lines.push("FAIL  " + mesh + ": shipped by " + [...prefabs].sort().join(", ") + " but has no pin (node tools/check-asset-pins.js --seed)"); fails++;
      for (const [om, op] of Object.entries(pins)) {
        if (op.family !== s.family || op.letter >= s.letter) continue;
        for (const v of compare(op, extractMetrics(e.manifest, mesh))) lines.push("      below the pin of " + om + ": " + v.metric + " " + v.detail);
      }
    }
  }
  const unused = waivers.map((w, i) => i).filter((i) => !used.has(i));
  for (const i of unused) lines.push("NOTE  waiver #" + (i + 1) + " (" + waivers[i].metric + ", " + [].concat(waivers[i].for || waivers[i].family || []).join(" ") + ") matches nothing now: remove it");
  return { lines, fails, waived, unused: unused.length, pinCount: Object.keys(pins).length };
}

/** The pins file after --seed. Returns { file, added, replaced, lines, fails }. */
function seed(pinsFile, manifests, shipped) {
  const next = { ...pinsFile, pins: { ...(pinsFile.pins || {}) } };
  const lines = [];
  let fails = 0, added = 0, replaced = 0;
  const fresh = [];
  for (const [mesh, prefabs] of [...shipped].sort((a, b) => a[0].localeCompare(b[0]))) {
    const e = manifests.get(mesh), s = splitName(mesh);
    if (!e || !s) continue;
    if (next.pins[mesh]) { next.pins[mesh].prefabs = [...prefabs].sort(); continue; }
    const pin = makePin(extractMetrics(e.manifest, mesh), s, prefabs);
    if (pin) fresh.push([mesh, pin]);
  }
  for (const [mesh, pin] of fresh) {
    const older = Object.entries(next.pins).filter(([m, p]) => p.family === pin.family && p.letter < pin.letter && !shipped.has(m));
    for (const [om, op] of older) {
      const cand = extractMetrics(manifests.get(mesh).manifest, mesh);
      for (const v of compare(op, cand)) {
        const waived = (next.waivers || []).some((w) => waiverMatches(w, v.metric, pin.family, pin.letter, mesh) && waiverProblems([w]).length === 0);
        if (!waived) { lines.push("FAIL  " + mesh + " " + v.metric + ": " + v.detail + " [below the pin of " + om + "; add a waiver with a reason first]"); fails++; }
      }
      if (fails === 0) { delete next.pins[om]; replaced++; lines.push("REPLACED pin " + om + " by " + mesh); }
    }
    if (fails === 0) { next.pins[mesh] = pin; added++; lines.push("ADDED pin " + mesh); }
  }
  const sorted = {};
  for (const k of Object.keys(next.pins).sort()) sorted[k] = next.pins[k];
  next.pins = sorted;
  return { file: next, added, replaced, lines, fails };
}

/** One line per pin and per waiver, so a pin change reads as one changed line in a diff. */
function serialize(file) {
  const parts = Object.entries(file).filter(([k]) => k !== "pins" && k !== "waivers").map(([k, v]) => "  " + JSON.stringify(k) + ": " + JSON.stringify(v));
  const rows = (o) => Object.entries(o).map(([k, v]) => "    " + JSON.stringify(k) + ": " + JSON.stringify(v)).join(",\n");
  parts.push("  \"pins\": {\n" + rows(file.pins) + "\n  }");
  parts.push("  \"waivers\": [\n" + (file.waivers || []).map((w) => "    " + JSON.stringify(w)).join(",\n") + "\n  ]");
  return "{\n" + parts.join(",\n") + "\n}\n";
}

function load(root, pinsPath) {
  const pinsFile = JSON.parse(fs.readFileSync(pinsPath, "utf8"));
  return { pinsFile, manifests: loadManifests(path.join(root, "assets", "import")), shipped: loadShipped(root) };
}

function main(argv) {
  const opt = (k, d) => { const i = argv.indexOf(k); return i >= 0 ? argv[i + 1] : d; };
  if (argv.includes("--self-test")) return selfTest();
  const root = path.resolve(opt("--root", path.join(__dirname, "..")));
  const pinsPath = path.resolve(opt("--pins", path.join(root, "tools", "asset-pins.json")));
  let data;
  try {
    if (argv.includes("--seed") && !fs.existsSync(pinsPath)) fs.writeFileSync(pinsPath, JSON.stringify({ comment: "", tolerance: TOLERANCE, pins: {}, waivers: [] }, null, 2));
    data = load(root, pinsPath);
  } catch (e) { console.error("check-asset-pins: " + e.message); return 2; }
  if (argv.includes("--seed")) {
    const r = seed(data.pinsFile, data.manifests, data.shipped);
    for (const l of r.lines) console.log(l);
    if (r.fails) { console.log("check-asset-pins --seed: refused, pins file not written"); return 1; }
    fs.writeFileSync(pinsPath, serialize(r.file));
    console.log("check-asset-pins --seed: " + r.added + " added, " + r.replaced + " replaced, " + Object.keys(r.file.pins).length + " pins");
    return 0;
  }
  const r = runCheck(data.pinsFile, data.manifests, data.shipped);
  for (const l of r.lines) console.log(l);
  console.log("check-asset-pins: " + r.pinCount + " pinned shipped meshes, " + r.waived + " waived, " + r.fails + " fail - " + (r.fails ? "FAIL" : "PASS"));
  return r.fails ? 1 : 0;
}

// ---------------------------------------------------------------------------------------------------------------- self-test
function selfTest() {
  const assert = require("assert");
  const station = (letter, o = {}) => ({
    name: "SkiFooStation" + letter, written_utc: o.at || "2999-01-01T00:00:00Z", atlas_px: o.atlas === undefined ? 2048 : o.atlas,
    detail1: { density: { classes: { trim: { px_per_m: o.trim === undefined ? 36 : o.trim }, deck: { px_per_m: 24 } } } },
    roof_seams: { px_per_m_median: o.roof === undefined ? 130 : o.roof },
    files: { ["SkiFooStation" + letter + "_Normal.png"]: { sha1: o.normal || "aaaa111122223333" } },
  });
  const chair = (letter, plate, extra = {}) => ({ name: "SkiFooChair" + letter, written_utc: "2999-01-01T00:00:00Z", density: { median: 120 }, args: { plate_number: plate }, ...extra });
  const mk = (obj) => new Map(Object.entries(obj).map(([k, v]) => [k, { file: k, manifest: v }]));

  // extraction of the known shapes
  const em = extractMetrics(station("H"), "SkiFooStationH");
  assert.strictEqual(em.atlas_px, 2048); assert.strictEqual(em.ppm.trim, 36); assert.strictEqual(em.roof_seam_ppm, 130);
  assert.strictEqual(em.normal_sha1, "aaaa111122223333");
  assert.strictEqual(extractMetrics({ ppm_by_material: { cedar: [172.5, 39.9, 28, 2] } }, "x").ppm["mat:cedar"], 172.5);
  assert.strictEqual(extractMetrics({ density_px_per_m: { leg_: { median: 24.4, min: 24.4 } } }, "x").ppm["leg_"], 24.4);
  assert.strictEqual(extractMetrics({ px_per_m_parts: { min: 99, median: 235.8 } }, "x").ppm._all, 235.8);
  assert.strictEqual(extractMetrics({ density: { pad: 1, deck: 0.8 } }, "x").ppm.pad, undefined, "class weights are not px/m");
  assert.strictEqual(splitName("SkiLiftTowerETDQS").family, "SkiLiftTowerETDQ");
  assert.strictEqual(splitName("SkiLiftChair2"), null);

  // pins from the shipped letter, checked against fixtures
  const pinH = makePin(em, splitName("SkiFooStationH"), ["SkiFooStationBuilding"]);
  assert.deepStrictEqual(compare(pinH, em), [], "the shipped manifest passes its own pin");
  assert.strictEqual(compare(pinH, extractMetrics(station("I", { trim: 20 }), "SkiFooStationI"))[0].metric, "ppm:trim", "a fixture that drops density fails");
  assert.deepStrictEqual(compare(pinH, extractMetrics(station("I", { trim: 35.5 }), "SkiFooStationI")), [], "a drop inside the tolerance passes");
  assert.strictEqual(compare(pinH, extractMetrics(station("I", { atlas: 1024 }), "SkiFooStationI"))[0].metric, "atlas_px");
  assert.strictEqual(compare(pinH, extractMetrics(station("I", { roof: 90 }), "SkiFooStationI"))[0].metric, "roof_seam_ppm");
  assert.strictEqual(compare(pinH, extractMetrics(station("I", { normal: "bbbb" }), "SkiFooStationI"))[0].metric, "normal_sha1");
  const pinC = makePin(extractMetrics(chair("N", "27"), "SkiFooChairN"), splitName("SkiFooChairN"), ["SkiFooChair"]);
  assert.strictEqual(pinC.plate_required, true);
  assert.strictEqual(compare(pinC, extractMetrics(chair("R", ""), "SkiFooChairR"))[0].metric, "plate_number", "a blank chair plate fails");
  assert.deepStrictEqual(compare(pinC, extractMetrics(chair("R", "", { t124_tiles: true }), "SkiFooChairR")), [], "a t124 tile flag stands in for the plate");

  // the whole check: fail, waiver, wrong waiver
  const pinsFile = { pins: { SkiFooStationH: pinH, SkiFooChairN: pinC }, waivers: [] };
  const good = mk({ SkiFooStationH: station("H"), SkiFooChairN: chair("N", "27") });
  assert.strictEqual(runCheck(pinsFile, good, null).fails, 0, "the shipped state passes");
  const bad = mk({ SkiFooStationH: station("H"), SkiFooStationI: station("I", { trim: 20 }), SkiFooChairN: chair("N", "27"), SkiFooChairR: chair("R", "") });
  const r1 = runCheck(pinsFile, bad, null);
  assert.strictEqual(r1.fails, 2, "dropped density and blank plate both fail: " + r1.lines.join(" | "));
  const w = { for: ["SkiFooChair"], letters: ["R"], metric: "plate_number", reason: "blank on purpose", ref: "owner call" };
  const r2b = runCheck({ ...pinsFile, waivers: [w] }, bad, null);
  assert.strictEqual(r2b.fails, 1, "the plate waiver passes the plate and leaves the density failure");
  assert.strictEqual(r2b.waived, 1);
  const wDens = { for: ["SkiFooStation"], letters: ["I"], metric: "ppm:*", reason: "texture pass moves detail to the trim", ref: "owner yes" };
  assert.strictEqual(runCheck({ ...pinsFile, waivers: [w, wDens] }, bad, null).fails, 0, "both waivers: PASS");
  const wrongLetter = runCheck({ ...pinsFile, waivers: [{ ...w, letters: ["S"] }] }, bad, null);
  assert.strictEqual(wrongLetter.fails, 2, "a waiver for letter S does not cover R");
  assert.ok(runCheck({ ...pinsFile, waivers: [{ ...w, reason: "" }] }, bad, null).fails >= 3, "a waiver without a reason is a failure and waives nothing");
  assert.ok(runCheck({ ...pinsFile, waivers: [w, wDens] }, good, null).lines.some((l) => l.startsWith("NOTE")), "an unused waiver is reported");
  const oldDraft = mk({ SkiFooStationH: station("H"), SkiFooStationI: station("I", { trim: 20, at: "2000-01-01T00:00:00Z" }), SkiFooChairN: chair("N", "27") });
  assert.strictEqual(runCheck(pinsFile, oldDraft, null).fails, 0, "a draft written before the pin was seeded is history");
  const placeholder = { pins: { SkiFooStationH: pinH, SkiFooStationP: { ...pinH, letter: "P" } }, waivers: [] };
  const twoLetters = mk({ SkiFooStationH: station("H"), SkiFooStationP: station("P") });
  assert.strictEqual(runCheck(placeholder, twoLetters, null).fails, 0, "letters pinned by their own mesh are judged on their own pin");
  const shippedNew = new Map([["SkiFooStationH", new Set(["A"])], ["SkiFooStationJ", new Set(["A"])]]);
  assert.strictEqual(runCheck(pinsFile, mk({ SkiFooStationH: station("H"), SkiFooStationJ: station("J"), SkiFooChairN: chair("N", "27") }), shippedNew).fails, 1, "a shipped mesh without a pin fails");

  // seeding: a new shipped letter replaces the superseded pin only when it holds
  const sd = seed({ pins: { SkiFooStationH: pinH }, waivers: [] }, mk({ SkiFooStationH: station("H"), SkiFooStationJ: station("J") }), new Map([["SkiFooStationJ", new Set(["A"])]]));
  assert.strictEqual(sd.fails, 0); assert.ok(sd.file.pins.SkiFooStationJ && !sd.file.pins.SkiFooStationH);
  const sdBad = seed({ pins: { SkiFooStationH: pinH }, waivers: [] }, mk({ SkiFooStationH: station("H"), SkiFooStationJ: station("J", { trim: 10 }) }), new Map([["SkiFooStationJ", new Set(["A"])]]));
  assert.ok(sdBad.fails > 0, "seeding never lowers a pin without a waiver");

  // end to end on a temp tree: the CLI path with real files
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "assetpins-"));
  try {
    const w2 = (rel, text) => { const f = path.join(tmp, rel); fs.mkdirSync(path.dirname(f), { recursive: true }); fs.writeFileSync(f, text); };
    w2("tools/shipped-prefabs.json", JSON.stringify({ prefabs: [{ name: "SkiFooStationBuilding", file: "SkiFooStationBuilding/SkiFooStationBuilding.Prefab" }] }));
    w2("gamedata-mirror/ImportedData/SkiFooStationBuilding/SkiFooStationBuilding.Prefab", '{ "m_Mesh": $fstrref:"CID:' + "1".repeat(32) + '" }');
    w2("gamedata-mirror/ImportedData/c030/SkiFooStationH/SkiFooStationH Mesh_" + "2".repeat(32) + ".Prefab.cid", "1".repeat(32));
    w2("assets/import/s/H/SkiFooStationH/SkiFooStationH.manifest.json", JSON.stringify(station("H")));
    const pinsPath = path.join(tmp, "tools", "asset-pins.json");
    w2("tools/asset-pins.json", JSON.stringify({ pins: {}, waivers: [] }));
    const log = console.log; console.log = () => {};
    try {
      assert.strictEqual(main(["--root", tmp, "--seed"]), 0);
      assert.ok(JSON.parse(fs.readFileSync(pinsPath, "utf8")).pins.SkiFooStationH);
      assert.strictEqual(main(["--root", tmp]), 0, "seeded tree passes");
      w2("assets/import/s/I/SkiFooStationI/SkiFooStationI.manifest.json", JSON.stringify(station("I", { trim: 12 })));
      assert.strictEqual(main(["--root", tmp]), 1, "a new letter with less density fails");
    } finally { console.log = log; }
  } finally { fs.rmSync(tmp, { recursive: true, force: true }); }
  console.log("check-asset-pins --self-test: PASS");
  return 0;
}

if (require.main === module) process.exit(main(process.argv.slice(2)));
module.exports = { loadManifests, splitName, extractMetrics, makePin, compare, runCheck, seed, waiverMatches };
