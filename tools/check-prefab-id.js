// Gate: a name-only PrefabID lookup must not be the only way to find one of our pack prefabs (PIPELINE.md section 6, PREFABID idiom).
//
// Why (decompile 1.7.0f1, same in 1.6.4f1): PrefabSystem.TryGetPrefab(PrefabID) is an exact dictionary lookup (PrefabSystem.cs:944-953).
// A prefab is filed under PrefabID(prefab): type, name and a hash of its asset (PrefabID.cs:15-36): the pack's platformID "167215",
// or the asset guid for a local ImportedData asset. `new PrefabID(type, name)` has no hash, so it matches only:
//   - a prefab without an asset (made in code, e.g. LiftLineIconAsset; vanilla built-ins resolve this way too, field evidence: the
//     glade species pool),
//   - a pack prefab whose ObsoleteIdentifiers carry a hashless row. Editor packaging calls MarkCurrentPrefabObsolete on every prefab
//     (PackageHelper.cs:221-225); a version-0 prefab (hand-written JSON, no "version" field) gets {type, name} with no hash, a version-1
//     prefab (Editor-saved) gets {type, name, guid} (PrefabBase.cs:80-100), PrefabSystem.AddPrefab files them (:168-181).
// So on the pack the name-only key finds the 161 hand-written prefabs and misses the Editor-saved ones (runs, lodges, carriers). On a dev
// world (ImportedData, no packaging) it misses all of ours. In-game proof 2026-12-02: SkiRunLayerSystem found 0 runs with a name-only
// lookup; the catalog resolver logs "PrefabID fast path 14/37" on the pack.
//
// Rule: every two-argument `new PrefabID(` in mod/SkiResortMod either
//   (a) falls back to a name scan (GetPrefabName( or a Scan...Prefabs( helper within the next 20 lines, before the next PrefabID), or
//   (b) carries a marker on the line itself or within the 3 lines above: `// PrefabID name-only: <vanilla|code-made|version-0|scan>`.
// And every prefab a version-0 site depends on (VERSION0 below, names read from the source) must still be version-0 in
// gamedata-mirror: an Editor re-save adds "version": 1 and silently breaks the lookup on the pack.
"use strict";
const fs = require("fs");
const path = require("path");

const repo = path.join(__dirname, "..");
const root = path.join(repo, "mod", "SkiResortMod");
const mirrorCandidates = [path.join(repo, "gamedata-mirror", "ImportedData"),
  path.join(repo, "..", "ModularSkiResort", "gamedata-mirror", "ImportedData")];

// The version-0 sites and where their names live: [file, regex with one capture group per name].
const VERSION0 = [
  ["Systems/BoneRetrofitSystem.cs", /\(nameof\(\w+\), "(Ski\w+)"\)/g],
  ["Systems/SkiDarkSignalSystem.cs", /"(Ski\w+Source)"/g],
  ["Systems/LiftTowerPlanner.cs", /new LiftTowerTwin\([^"]*"(Ski\w+)"/g],
  ["Systems/RunPropPlacerRules.cs", /new PlacerProp\("(Ski\w+)"/g],
  ["Systems/TowerNumberTiles.cs", /BeaconPrefab = "(Ski\w+)"/g],
  ["Systems/SkiCoachSystem.cs", /BusPrefabName = "(Ski\w+)"/g],
];

const marker = /\/\/\s*PrefabID name-only:\s*(vanilla|code-made|version-0|scan)\b/;
const fallback = /GetPrefabName\(|Scan\w*Prefabs\(/;
const declaration = /^\s*(private|public|internal|protected|static)\s/;
const twoArg = /new PrefabID\(\s*[^,()]+(?:\([^()]*\))?\s*,\s*[^,()]+(?:\([^()]*\))?\s*\)/;

function walk(dir, out) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) { if (e.name !== "bin" && e.name !== "obj") walk(p, out); }
    else if (e.name.endsWith(".cs")) out.push(p);
  }
  return out;
}

const failures = [];
const kinds = {};
let sites = 0;
for (const file of walk(root, [])) {
  const lines = fs.readFileSync(file, "utf8").split(/\r?\n/);
  lines.forEach((line, i) => {
    const t = line.trim();
    if (t.startsWith("//") || t.startsWith("///") || !twoArg.test(line)) return;
    sites++;
    let kind = null;
    for (let k = Math.max(0, i - 3); k <= i; k++) { const m = lines[k].match(marker); if (m) kind = m[1]; }
    if (!kind) {
      for (let k = i + 1; k <= i + 20 && k < lines.length; k++) {
        if (/new PrefabID\(/.test(lines[k])) break;   // the next lookup: its own fallback, not this one
        if (declaration.test(lines[k])) continue;   // a helper's declaration is not a call
        if (fallback.test(lines[k])) { kind = "fallback"; break; }
        continue;
      }
    }
    if (!kind) failures.push(`${path.relative(repo, file)}:${i + 1}: name-only PrefabID without a name-scan fallback or a "// PrefabID name-only: <reason>" marker: ${t}`);
    else kinds[kind] = (kinds[kind] || 0) + 1;
  });
}

// Version-0 dependencies against the mirror.
const mirror = mirrorCandidates.find(p => fs.existsSync(p));
let checked = 0;
if (!mirror) {
  console.log("check-prefab-id: no gamedata-mirror found; version-0 dependencies not checked");
} else {
  const files = new Map();
  (function scan(d) {
    for (const e of fs.readdirSync(d, { withFileTypes: true })) {
      const p = path.join(d, e.name);
      if (e.isDirectory()) scan(p);
      else if (e.name.endsWith(".Prefab")) files.set(e.name.slice(0, -".Prefab".length), p);
    }
  })(mirror);
  for (const [rel, re] of VERSION0) {
    const src = fs.readFileSync(path.join(root, rel), "utf8");
    const names = [...src.matchAll(re)].map(m => m[1]);
    if (names.length === 0) failures.push(`${rel}: no version-0 prefab names matched ${re} (table moved? update VERSION0 in this check)`);
    for (const n of names) {
      const p = files.get(n);
      if (!p) { failures.push(`${rel}: version-0 dependency ${n} has no .Prefab in the mirror`); continue; }
      const head = fs.readFileSync(p, "utf8").slice(0, 600);
      if (/"version"\s*:/.test(head))
        failures.push(`${rel}: ${n} is no longer version-0 (its .Prefab has a "version" field): a name-only PrefabID no longer finds it on the pack; add a name-scan fallback`);
      checked++;
    }
  }
}

if (failures.length) {
  console.error("check-prefab-id: FAIL\n  " + failures.join("\n  "));
  process.exit(1);
}
console.log(`check-prefab-id: PASS (${sites} name-only PrefabID site(s): ${Object.entries(kinds).map(([k, v]) => `${k} ${v}`).join(", ")}; ${checked} version-0 dependencies still version-0)`);
