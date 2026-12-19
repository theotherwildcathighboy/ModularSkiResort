// Gate NEVERSAVED (1.1, PLAN-1.1 T7; docs/PIPELINE.md "Code mod: never-saved props"): an object we make from a prefab's archetype
// without Static (a prop we place and keep up ourselves: groomers, skier gear, trail signs) must carry LivePath, the component the saver
// skips (SerializerSystem.cs:200-211, 1.7.0f1). Without it the object is written into the save, and a load stands a second copy beside
// the one the system rebuilds: every load would add a set of signs.
// Rule: a code line `RemoveComponent<Static>(x)` must be followed within LookAheadLines code lines by `AddComponent<LivePath>(x)` for
// the same x. An object vanilla must save (a carrier that holds a citizen) carries the marker "SAVED-OK: <reason>" on that line.
// Second form (r240): an archetype made without Static (`SwapTypes(..., ComponentType.ReadWrite<Static>(), new[] { ... })`, the gear and
// trail sign idiom) must name `<LivePath>()` in its add list, on the same code line or within the next 2.
// Usage: node tools/check-never-saved.js [--self-test]
"use strict";
const fs = require("fs");
const path = require("path");

const root = path.join(__dirname, "..", "mod", "SkiResortMod");
const LookAheadLines = 12;
const removeStatic = /RemoveComponent<Static>\s*\(\s*([A-Za-z_][\w.]*)\s*\)/;
const swapStatic = /SwapTypes\s*\(.*<Static>\s*\(\s*\)/;
const SwapLookAhead = 2;

function walk(dir, out) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) {
      if (e.name !== "bin" && e.name !== "obj") walk(p, out);
    } else if (e.name.endsWith(".cs")) out.push(p);
  }
  return out;
}

/** Code lines only: drops // comments (not inside a string, the rough cut the other gates use). */
function codeLines(text) {
  return text.split(/\r?\n/).map((l) => {
    const t = l.trim();
    if (t.startsWith("//") || t.startsWith("///") || t.startsWith("*")) return "";
    const c = l.indexOf("//");
    return c >= 0 && !l.slice(0, c).includes('"') ? l.slice(0, c) : l;
  });
}

/** Returns "file:line: text" failures for one file's text, and the number of sites seen. */
function scan(name, text) {
  const raw = text.split(/\r?\n/);
  const lines = codeLines(text);
  const out = [];
  let sites = 0;
  lines.forEach((l, i) => {
    if (swapStatic.test(l)) {
      sites++;
      if (raw[i].includes("SAVED-OK:")) return;
      let ok = /<LivePath>\s*\(\s*\)/.test(l);
      for (let k = i + 1, seen = 0; !ok && k < lines.length && seen < SwapLookAhead; k++) {
        if (!lines[k].trim()) continue;
        seen++;
        ok = /<LivePath>\s*\(\s*\)/.test(lines[k]);
      }
      if (!ok) out.push(`${name}:${i + 1}: ${raw[i].trim()}`);
      return;
    }
    const m = removeStatic.exec(l);
    if (!m) return;
    sites++;
    if (raw[i].includes("SAVED-OK:")) return;
    const v = m[1].replace(/[.$]/g, "\\$&");
    const live = new RegExp(`AddComponent<LivePath>\\s*\\(\\s*${v}\\s*\\)`);
    for (let k = i + 1, seen = 0; k < lines.length && seen < LookAheadLines; k++) {
      if (!lines[k].trim()) continue;
      seen++;
      if (live.test(lines[k])) return;
    }
    out.push(`${name}:${i + 1}: ${raw[i].trim()}`);
  });
  return { out, sites };
}

if (process.argv.includes("--self-test")) {
  const bad = "EntityManager.RemoveComponent<Static>(sign);\nEntityManager.AddComponent<Stopped>(sign);\nEntityManager.SetComponentData(sign, t);\n";
  const other = "em.RemoveComponent<Static>(a);\nem.AddComponent<LivePath>(b);\n";
  const ok1 = "em.RemoveComponent<Static>(gear);\nem.AddComponent<Stopped>(gear);\nem.AddComponent<LivePath>(gear);\n";
  const ok2 = "em.RemoveComponent<Static>(carrier);   // SAVED-OK: vanilla saves it with its rider\n";
  const ok3 = "// em.RemoveComponent<Static>(x);\n";
  const badSwap = "var s = SkiCarrierRules.SwapTypes(list, t => t.TypeIndex, ComponentType.ReadWrite<Static>(),\n    new[] { ComponentType.ReadWrite<Stopped>() });\nint x = 1;\nint y = 2;\nvar z = ComponentType.ReadWrite<LivePath>();\n";
  const okSwap = "var s = SkiCarrierRules.SwapTypes(list, t => t.TypeIndex, ComponentType.ReadWrite<Static>(),\n    new[] { ComponentType.ReadWrite<Stopped>(), ComponentType.ReadWrite<LivePath>() });\n";
  const r = [scan("bad", bad).out.length === 1, scan("other", other).out.length === 1, scan("ok1", ok1).out.length === 0,
             scan("ok2", ok2).out.length === 0, scan("ok3", ok3).out.length === 0, scan("badSwap", badSwap).out.length === 1,
             scan("okSwap", okSwap).out.length === 0];
  if (r.some((x) => !x)) {
    console.error("check-never-saved: SELF-TEST FAIL " + JSON.stringify(r));
    process.exit(1);
  }
  console.log("check-never-saved: self-test PASS (3 planted faults caught, 4 clean cases pass)");
  process.exit(0);
}

const failures = [];
let sites = 0;
for (const file of walk(root, [])) {
  const s = scan(path.relative(root, file), fs.readFileSync(file, "utf8"));
  sites += s.sites;
  failures.push(...s.out);
}
if (failures.length) {
  console.error("check-never-saved: FAIL, an object made without Static and without LivePath is saved with the city (add LivePath, or " +
                "mark the line SAVED-OK: <reason>):\n  " + failures.join("\n  "));
  process.exit(1);
}
console.log(`check-never-saved: PASS (${sites} object(s) made without Static, each with LivePath or a SAVED-OK reason)`);
