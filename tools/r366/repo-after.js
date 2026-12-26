#!/usr/bin/env node
/*
 * The changes in the repository that need the imported objects in gamedata-mirror (all rights reserved, see LICENSE).
 * Run it after tools/sync-gamedata.ps1:  node tools/r366/repo-after.js [--write]     default: says what it would change
 * Chair: catalog/carriers.json names the new body. Grand lodge: tools/lod-policy.json names the new mesh. Cannon: the mod and its tests expect the prefab, the hub shows its own card.
 * Each text must be there exactly once, else nothing is written. A second run changes nothing.
 * Both new objects stay in tools/unreleased-prefabs.json until the freeze of the release.
 */
"use strict";
const fs = require("fs");
const path = require("path");
const repo = path.resolve(__dirname, "..", "..");
const die = (m) => { console.error("STOP  " + m + "\nNothing was written."); process.exit(1); };
const mirror = (...p) => path.join(repo, "gamedata-mirror", "ImportedData", ...p);

const need = (f) => { if (!fs.existsSync(f)) die(`${path.relative(repo, f)} is not there: run tools/sync-gamedata.ps1 after the import first`); return f; };
need(mirror("SkiAvalancheCannon", "SkiAvalancheCannon.Prefab"));
need(mirror("SkiGondolaMidBend", "SkiGondolaMidBend.Prefab"));
const card = fs.readFileSync(need(mirror("SkiResortIcons", "SkiAvalancheCannonCard.png.cid")), "utf8").trim();
const lib = mirror("c030ee3ff256df91", "SkiLiftChair6S");
need(lib);
const body = fs.readdirSync(lib).find((f) => /^SkiLiftChair6S Mesh_[0-9a-f]{32}\.Prefab$/.test(f));
const cid = fs.readFileSync(path.join(lib, body + ".cid"), "utf8").trim();
const dir4 = mirror("c030ee3ff256df91", "SkiLiftChair4");
const chair = fs.readdirSync(need(dir4)).filter((f) => /^SkiLiftChair4_[0-9a-f]{32}\.Prefab$/.test(f)).map((f) => fs.readFileSync(path.join(dir4, f), "utf8")).join("");
if (!chair.includes(cid)) die("SkiLiftChair4 does not show SkiLiftChair6S in the mirror: run after-import.js, then sync-gamedata.ps1");

const CATALOG = "mod/SkiResortMod/Systems/SkiCatalog.cs", TESTS = "tests/LiftBatch/CatalogTests.cs", ITEMS = "mod/SkiResortUI/src/hub/buildItems.ts";
const EDITS = [
    ["catalog/carriers.json", `"body_mesh": "SkiLiftChair6O"`, `"body_mesh": "SkiLiftChair6S"`],
    ["tools/lod-policy.json", `"SkiLodgeSwankyBottomResidentialLowP": "LOD2 keeps`, `"SkiLodgeSwankyBottomResidentialLowQ": "LOD2 keeps`],
    [CATALOG, `buildCost: AvalancheCannonRules.BuildCost, upkeep: 0, expected: false)`, `buildCost: AvalancheCannonRules.BuildCost, upkeep: 0, expected: true)`],
    [CATALOG, `// BuildingPrefab, item avalancheCannon, pending`, `// BuildingPrefab, item avalancheCannon`],
    [TESTS, `"avalancheCannon", false),  // 49 names, 38 items; pending until its prefab is in`, `"avalancheCannon", true),  // 49 names, 38 items`],
    [TESTS, `Eq(43, expected, W, "expected names");`, `Eq(44, expected, W, "expected names");`],
    [TESTS, `Eq(6, all.Count - expected, W, "pending names (the T-bar, the avalanche cannon)");`, `Eq(5, all.Count - expected, W, "pending names (the T-bar)");`],
    [TESTS, `Eq(43, SkiCatalog.ExpectedNameCount, W, "ExpectedNameCount");`, `Eq(44, SkiCatalog.ExpectedNameCount, W, "ExpectedNameCount");`],
    [TESTS, `Eq(6, SkiCatalog.PendingNameCount, W, "PendingNameCount");`, `Eq(5, SkiCatalog.PendingNameCount, W, "PendingNameCount");`],
    [ITEMS, `  // The avalanche cannon has no card art yet: the patrol hut's card stands in\n`, ``],
    [ITEMS, `  avalancheCannon: "assetdb://global/66e373cc6884cd6b423109da234c205a", // SkiPatrolHutCard.png`, `  avalancheCannon: "assetdb://global/${card}", // SkiAvalancheCannonCard.png`],
];
const files = new Map();
let todo = 0;
for (const [f, a, b] of EDITS) {
    const raw = files.has(f) ? files.get(f) : fs.readFileSync(path.join(repo, f), "utf8"), nl = raw.includes("\r\n") ? "\r\n" : "\n";
    const from = a.replace(/\n/g, nl), to = b.replace(/\n/g, nl), n = raw.split(from).length - 1;
    files.set(f, raw);
    if (n === 0 && (b === "" || raw.split(to).length === 2)) continue;
    if (n !== 1) die(`${f}: ${n} places for ${a.trim()}, not 1`);
    files.set(f, raw.replace(from, () => to));
    todo++;
    console.log(`${process.argv.includes("--write") ? "changed" : "to change"}  ${f}: ${(b || "removed: " + a).trim()}`);
}
if (process.argv.includes("--write")) for (const [f, t] of files) if (fs.readFileSync(path.join(repo, f), "utf8") !== t) fs.writeFileSync(path.join(repo, f), t);
console.log(`repo-after: ${EDITS.length} places checked, ${todo} ${process.argv.includes("--write") ? "changed" : "to change"}`);
