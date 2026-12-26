#!/usr/bin/env node
// Gate UNRELEASED: a lift type that only developer builds offer (SkiCatalog.cs, DevOnly = true) cannot ship by accident. A shipped
// prefab name is permanent, so a freeze that takes such a name in too early cannot be undone.
//   1. The line, station, carrier and piece names of every DevOnly type start with a prefix of tools/unreleased-prefabs.json.
//   2. Every prefix belongs to such a type (a released type leaves the list).
//   3. No name in tools/shipped-prefabs.json starts with a prefix.
//   4. tools/freeze-shipped.ps1 and tools/preflight.ps1 read the list.
//   5. "objects" are single objects that belong to no lift type: rule 3 holds for them, rule 2 does not. No type's name may hide there.
// Usage: node tools/check-unreleased.js [--self-test]. Exit 0 = pass, 1 = a rule fails, 2 = a file could not be read.
"use strict";
const fs = require("fs");
const path = require("path");

/** The prefab names of every DevOnly lift type: its spec block, its station rows. */
function devOnlyNames(catalog) {
  const names = {};
  for (const m of catalog.matchAll(/public const string (\w+) = "([^"]+)";/g)) names[m[1]] = m[2];
  const out = [];
  for (const block of catalog.split(/(?=\bId = "\w+", LinePrefab\b)/).slice(1)) {
    const spec = block.split(/\n\s*\}\),?|\n\s*\},?\s*\n/)[0];
    if (!/\bDevOnly = true\b/.test(spec)) continue;
    const id = /\bId = "(\w+)"/.exec(spec)[1];
    const found = [];
    for (const m of spec.matchAll(/\b(?:LinePrefab|PiecePrefab|GripPrefab|CarrierPrefabs) = (?:new\[\] \{ )?(?:Names\.(\w+)|"([^"]+)")/g)) found.push(m[2] || names[m[1]] || m[1]);
    for (const m of catalog.matchAll(new RegExp("Station\\(lifts, Names\\.(\\w+), StationRole\\.\\w+, \"" + id + "\"", "g"))) found.push(names[m[1]] || m[1]);
    out.push({ id, names: found });
  }
  return out;
}

function check(catalog, prefixes, shipped, scripts, objects = []) {
  const bad = [];
  const types = devOnlyNames(catalog);
  if ((catalog.match(/\bDevOnly = true\b/g) || []).length !== types.length) bad.push("a DevOnly row of SkiCatalog.cs was not understood");
  const has = (n) => prefixes.some((p) => n.startsWith(p));
  for (const t of types) {
    if (t.names.length < 4) bad.push(`${t.id}: only ${t.names.length} prefab name(s) read from its rows`);
    for (const n of t.names) if (!has(n)) bad.push(`${t.id}: ${n} has no prefix in unreleased-prefabs.json, so a freeze would ship it`);
  }
  for (const p of prefixes) if (!types.some((t) => t.names.some((n) => n.startsWith(p)))) bad.push(`prefix ${p}: no DevOnly type uses it, take it out and run the freeze`);
  for (const o of objects) if (types.some((t) => t.names.some((n) => n.startsWith(o)))) bad.push(`object ${o}: it belongs to a lift type, so it goes under prefixes`);
  for (const n of shipped) if (has(n) || objects.some((o) => n.startsWith(o))) bad.push(`${n} is frozen in shipped-prefabs.json, but it is not released`);
  for (const [name, text] of Object.entries(scripts)) if (!text.includes("unreleased-prefabs.json")) bad.push(`${name} does not read unreleased-prefabs.json`);
  return { bad, types };
}

if (process.argv.includes("--self-test")) {
  const row = (dev) => 'public const string L = "SkiNewHV"; public const string A = "SkiNewBase";\n new LiftTypeSpec\n {\n Id = "new", LinePrefab = Names.L, PiecePrefab = "SkiNewPiece",\n GripPrefab = Names.G, X = 1' +
    (dev ? ", DevOnly = true" : "") + ',\n },\n Station(lifts, Names.A, StationRole.Base, "new", 1)';
  const s = { a: "unreleased-prefabs.json" };
  const cases = [
    ["a covered type", check(row(true), ["SkiNew", "G"], [], s).bad.length === 0],
    ["a name without a prefix", check(row(true), ["SkiOld"], [], s).bad.some((b) => b.includes("SkiNewHV has no prefix"))],
    ["a released type leaves the list", check(row(false), ["SkiNew"], [], s).bad.some((b) => b.startsWith("prefix SkiNew"))],
    ["a frozen name", check(row(true), ["SkiNew", "G"], ["SkiNewBase"], s).bad.some((b) => b.includes("is frozen"))],
    ["a script that ignores the list", check(row(true), ["SkiNew", "G"], [], { a: "" }).bad.some((b) => b.includes("does not read"))],
    ["an object of no type", check(row(true), ["SkiNew", "G"], ["SkiOther"], s, ["SkiThing"]).bad.length === 0],
    ["a frozen object", check(row(true), ["SkiNew", "G"], ["SkiThing"], s, ["SkiThing"]).bad.some((b) => b.includes("is frozen"))],
    ["a type among the objects", check(row(true), ["SkiNew", "G"], [], s, ["SkiNewBase"]).bad.some((b) => b.includes("belongs to a lift type"))],
  ];
  const fails = cases.filter((c) => !c[1]);
  for (const f of fails) console.log("FAIL self-test: " + f[0]);
  console.log(`check-unreleased self-test: ${fails.length ? "FAIL" : cases.length + " cases PASS"}`);
  process.exit(fails.length ? 1 : 0);
}

let r;
try {
  const read = (f) => fs.readFileSync(path.join(__dirname, f), "utf8").replace(/^\uFEFF/, "").replace(/\r\n/g, "\n");
  const list = JSON.parse(read("unreleased-prefabs.json"));
  r = check(read("../mod/SkiResortMod/Systems/SkiCatalog.cs"), list.prefixes,
    JSON.parse(read("shipped-prefabs.json")).prefabs.map((p) => p.name), { "freeze-shipped.ps1": read("freeze-shipped.ps1"), "preflight.ps1": read("preflight.ps1") }, list.objects);
} catch (e) {
  console.log("check-unreleased: cannot read: " + e.message);
  process.exit(2);
}
for (const b of r.bad) console.log("FAIL " + b);
console.log(`check-unreleased: ${r.types.length} developer type(s), ${r.types.reduce((n, t) => n + t.names.length, 0)} prefab name(s) - ${r.bad.length ? "FAIL" : "PASS"}`);
process.exit(r.bad.length ? 1 : 0);
