// Gate CUSTODY (1.1 L1, docs/PIPELINE.md "Code mod: citizens in custody"): no DestroyEntity / AddComponent<Deleted> on a creature,
// rider, resident, passenger or walker outside SkiRiderSystem and SkiCustodyHeal. Deleting a seated creature while its vehicle exists
// ends the game (spike problem 2); only the custody core and the heal may touch custody lifetimes, and neither deletes a creature.
// Rule CUSTODYRESET (W14 round 2, L1-REPORT section 9): a method that takes CurrentVehicle off a creature (a release) also calls
// ResetWalker / ResetWalkerState (SkiCustodyRelease: PathOwner, path and Blocker reset like vanilla's QueuePathfind), or carries
// "// CUSTODYRESET-OK: <reason>" on the RemoveComponent line. The enclosing method is found by its signature line and brace depth.
// (The SPARE-OK rule on `new SkiCustodyVehicle(` is tools/check-spare-rule.js, SPARERULE.)
// Heuristic by identifier names (a grep, not a type check): name a creature variable after what it is. --self-test runs the rules on
// fixed lines.
"use strict";
const fs = require("fs");
const path = require("path");

const root = path.join(__dirname, "..", "mod", "SkiResortMod");
const owners = new Set(["SkiRiderSystem", "SkiCustodyHeal"]);
const del = /(DestroyEntity|AddComponent<Deleted>)\s*\(([^)]*)\)/;
const creatureName = /creature|rider|resident|passenger|walker/i;

function check(file, text) {
  const out = [];
  const owner = path.basename(file).split(".")[0];
  text.split(/\r?\n/).forEach((line, i) => {
    const code = line.replace(/\/\/.*$/, "");
    if (!line.trim().startsWith("//")) {
      const m = code.match(del);
      if (m && creatureName.test(m[2]) && !owners.has(owner))
        out.push(`CUSTODYDEL ${file}:${i + 1}: ${line.trim()}`);
    }
  });
  return out;
}

const removeCv = /RemoveComponent<\s*(Game\.Creatures\.)?CurrentVehicle\s*>\s*\(/;
const resetCall = /\bResetWalker\w*\s*\(/;
const signature = /^\s*(public|private|internal|protected)\b[^=;{]*\([^;]*$/;

/** The text of the method around line index i: from its signature line to the brace that closes it. */
function enclosingMethod(lines, i) {
  let s = i;
  while (s > 0 && !signature.test(lines[s])) s--;
  let depth = 0, seen = false;
  const body = [];
  for (let k = s; k < lines.length; k++) {
    const code = lines[k].replace(/\/\/.*$/, "");
    body.push(code);
    for (const ch of code) {
      if (ch === "{") { depth++; seen = true; }
      else if (ch === "}") depth--;
    }
    if (seen && depth <= 0) break;
  }
  return body.join("\n");
}

function checkReset(file, text) {
  const out = [];
  const lines = text.split(/\r?\n/);
  lines.forEach((line, i) => {
    if (line.trim().startsWith("//") || !removeCv.test(line.replace(/\/\/.*$/, "")) || /CUSTODYRESET-OK:/.test(line))
      return;
    if (!resetCall.test(enclosingMethod(lines, i)))
      out.push(`CUSTODYRESET ${file}:${i + 1}: a release without SkiCustodyRelease.ResetWalker in its method: ${line.trim()}`);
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
  ];
  let bad = 0;
  for (const [f, line, want] of cases) {
    const got = check(f, line).length;
    if (got !== want) { console.error(`check-custody self-test: '${line}' in ${f}: ${got} findings, want ${want}`); bad++; }
  }
  const resetCases = [
    ["private void Release(Entity c)\n{\n    em.RemoveComponent<CurrentVehicle>(c);\n}", 1],
    ["private void Release(Entity c)\n{\n    SkiCustodyRelease.ResetWalker(em, c);\n    em.RemoveComponent<CurrentVehicle>(c);\n}", 0],
    ["private void Release(Entity c)\n{\n    if (x)\n    {\n        ResetWalkerState(c);\n    }\n    Commands.RemoveComponent<CurrentVehicle>(c);\n}", 0],
    ["private void A(Entity c)\n{\n    ResetWalkerState(c);\n}\nprivate void B(Entity c)\n{\n    em.RemoveComponent<CurrentVehicle>(c);\n}", 1],
    ["private void B(Entity c)\n{\n    em.RemoveComponent<CurrentVehicle>(c);   // CUSTODYRESET-OK: re-seat, not a release\n}", 0],
    ["// em.RemoveComponent<CurrentVehicle>(c);", 0],
  ];
  for (const [text, want] of resetCases) {
    const got = checkReset("X.cs", text).length;
    if (got !== want) { console.error(`check-custody self-test (reset): ${JSON.stringify(text)}: ${got} findings, want ${want}`); bad++; }
  }
  if (bad) process.exit(1);
  console.log(`check-custody self-test: PASS (${cases.length + resetCases.length} cases)`);
  process.exit(0);
}

const failures = [];
const files = walk(root, []);
for (const file of files) {
  const text = fs.readFileSync(file, "utf8");
  failures.push(...check(path.relative(root, file), text), ...checkReset(path.relative(root, file), text));
}
if (failures.length) {
  console.error("check-custody: FAIL\n  " + failures.join("\n  "));
  process.exit(1);
}
console.log(`check-custody: PASS (${files.length} files; creature deletes only in ${[...owners].join(" / ")}; every release resets the walker)`);
