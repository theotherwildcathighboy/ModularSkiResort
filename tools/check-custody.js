// Gate CUSTODY (1.1 L1, docs/PIPELINE.md "custody"): two machine-checkable custody lessons.
//   CUSTODYDEL  no DestroyEntity / AddComponent<Deleted> on a creature, rider, resident, passenger or walker outside SkiRiderSystem and
//               SkiCustodyHeal. Deleting a seated creature while its vehicle exists ends the game (spike problem 2); only the custody
//               core and the heal may touch custody lifetimes, and neither deletes a creature.
//   SPARERULE   every `new SkiCustodyVehicle(` carries `// SPARE-OK: <reason>` on its line (layout review P3: over an existing value use
//               WithKind / WithHost, never a new value).
// Heuristic by identifier names (a grep, not a type check): name a creature variable after what it is. --self-test runs the rules on
// fixed lines.
"use strict";
const fs = require("fs");
const path = require("path");

const root = path.join(__dirname, "..", "mod", "SkiResortMod");
const owners = new Set(["SkiRiderSystem", "SkiCustodyHeal"]);
const del = /(DestroyEntity|AddComponent<Deleted>)\s*\(([^)]*)\)/;
const creatureName = /creature|rider|resident|passenger|walker/i;
const spare = /new\s+SkiCustodyVehicle\s*\(/;

function check(file, text) {
  const out = [];
  const owner = path.basename(file).split(".")[0];
  text.split(/\r?\n/).forEach((line, i) => {
    const code = line.replace(/\/\/.*$/, "");
    if (!line.trim().startsWith("//")) {
      const m = code.match(del);
      if (m && creatureName.test(m[2]) && !owners.has(owner))
        out.push(`CUSTODYDEL ${file}:${i + 1}: ${line.trim()}`);
      if (spare.test(code) && owner !== "SkiCustodyVehicle" && !/\/\/\s*SPARE-OK:\s*\S/.test(line))
        out.push(`SPARERULE ${file}:${i + 1}: new SkiCustodyVehicle without "// SPARE-OK: <reason>": ${line.trim()}`);
    }
  });
  return out;
}

function walk(dir, out) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) { if (e.name !== "bin" && e.name !== "obj") walk(p, out); }
    else if (e.name.endsWith(".cs")) out.push(p);
  }
  return out;
}

if (process.argv.includes("--self-test")) {
  const cases = [
    ["X.cs", "EntityManager.AddComponent<Deleted>(creature);", 1],
    ["X.cs", "em.DestroyEntity(rider.Body);", 1],
    ["X.cs", "EntityManager.AddComponent<Deleted>(edge);", 0],
    ["SkiRiderSystem.cs", "em.AddComponent<Deleted>(walker);", 0],
    ["X.cs", "// EntityManager.AddComponent<Deleted>(creature);", 0],
    ["X.cs", "var m = new SkiCustodyVehicle(1, host);", 1],
    ["X.cs", "var m = new SkiCustodyVehicle(1, host);   // SPARE-OK: a new anchor", 0],
    ["SkiCustodyVehicle.cs", "var m = new SkiCustodyVehicle(1, host);", 0],
  ];
  let bad = 0;
  for (const [f, line, want] of cases) {
    const got = check(f, line).length;
    if (got !== want) { console.error(`check-custody self-test: '${line}' in ${f}: ${got} findings, want ${want}`); bad++; }
  }
  if (bad) process.exit(1);
  console.log(`check-custody self-test: PASS (${cases.length} cases)`);
  process.exit(0);
}

const failures = [];
const files = walk(root, []);
for (const file of files)
  failures.push(...check(path.relative(root, file), fs.readFileSync(file, "utf8")));
if (failures.length) {
  console.error("check-custody: FAIL\n  " + failures.join("\n  "));
  process.exit(1);
}
console.log(`check-custody: PASS (${files.length} files; custody deletes only in ${[...owners].join(" / ")}, every new SkiCustodyVehicle marked SPARE-OK)`);
