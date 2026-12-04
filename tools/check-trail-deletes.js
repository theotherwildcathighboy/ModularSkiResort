// Gate TRAILDEL (1.1, PLAN-1.1 T2a): a trail is deleted with the Deleted tag, never DestroyEntity.
// The vanilla NameSystem drops a custom name only for an entity tagged Deleted (NameSystem.cs:176-197, 1.7.0f1); a destroyed trail would
// leave its typed name in the NameSystem's table, saved with the city. CleanUpSystem destroys a Deleted entity at the end of the frame
// (PrepareCleanUpSystem.cs:21-51), so nothing of ours needs DestroyEntity on a trail.
// Rule: no code line in a mod file that names SkiTrail / SkiTrailPoint may call DestroyEntity. A file that must destroy something else
// names it on the same line with the marker "TRAILDEL-OK: <reason>".
// Usage: node tools/check-trail-deletes.js [--self-test]
"use strict";
const fs = require("fs");
const path = require("path");

const root = path.join(__dirname, "..", "mod", "SkiResortMod");
const names = /\bSkiTrail(?:Point)?\b/;
const destroy = /\bDestroyEntity\s*\(/;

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

/** Returns "file:line: text" failures for one file's text. */
function scan(name, text) {
  const lines = codeLines(text);
  if (!lines.some((l) => names.test(l))) return [];
  const out = [];
  text.split(/\r?\n/).forEach((raw, i) => {
    if (destroy.test(lines[i]) && !raw.includes("TRAILDEL-OK:")) out.push(`${name}:${i + 1}: ${raw.trim()}`);
  });
  return out;
}

if (process.argv.includes("--self-test")) {
  const bad = "using X;\nvar t = EntityManager.GetComponentData<SkiTrail>(e);\nEntityManager.DestroyEntity(e);\n";
  const ok1 = "// SkiTrail is never destroyed\nEntityManager.DestroyEntity(e);\n";
  const ok2 = "var t = GetBuffer<SkiTrailPoint>(e);\nEntityManager.DestroyEntity(tmp); // TRAILDEL-OK: a scratch entity\n";
  const ok3 = "var t = GetBuffer<SkiTrailPoint>(e);\n// EntityManager.DestroyEntity(e);\n";
  const results = [scan("bad", bad).length === 1, scan("ok1", ok1).length === 0, scan("ok2", ok2).length === 0, scan("ok3", ok3).length === 0];
  if (results.some((r) => !r)) {
    console.error("check-trail-deletes: SELF-TEST FAIL " + JSON.stringify(results));
    process.exit(1);
  }
  console.log("check-trail-deletes: self-test PASS (1 planted fault caught, 3 clean cases pass)");
  process.exit(0);
}

const failures = [];
let scanned = 0;
for (const file of walk(root, [])) {
  const text = fs.readFileSync(file, "utf8");
  if (names.test(text)) scanned++;
  failures.push(...scan(path.relative(root, file), text));
}
if (failures.length) {
  console.error("check-trail-deletes: FAIL, DestroyEntity in a file that handles trails (delete trails with the Deleted tag):\n  " + failures.join("\n  "));
  process.exit(1);
}
console.log(`check-trail-deletes: PASS (${scanned} trail file(s) scanned, no DestroyEntity)`);
