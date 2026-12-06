// Gate ARTSHIPPED (1.1, T355c critique L10, landed with the A1 / A2 import, round r15/art-import): every object prefab that our code
// stands by name from the code-placed art sets must ship. The sign and park systems skip a missing prefab with one log line and the
// feature still counts (a terrain park scores and bills with no art), so a release without the art would be a quiet half feature.
// The release .cok holds exactly the prefabs of tools/shipped-prefabs.json (the bridge `package` op), so the rule is:
//   every object prefab named in the art manifests below is in tools/shipped-prefabs.json (and, with --mirror, in gamedata-mirror).
// Manifests read (the object prefab names are the code's names, the manifest is their record):
//   assets/blender/park_features.manifest.json   assets[*].object_prefab           (A1: 8 features + 3 gates)
//   assets/blender/junction_signs.manifest.json  assets[*].object_prefabs           (T324 B + A2 C junction parts)
//                                                a2_trail[*].object_prefabs         (A2 C trail parts)
//                                                a2_trail[*].code_contract.anchor_object_prefabs
//                                                a2_digits.glyphs[*].prefab         (T4 / T5 digit tiles)
// Usage:
//   node tools/check-art-shipped.js            the release rule (tools/release-check.ps1 "art" runs it): names vs shipped-prefabs.json
//   node tools/check-art-shipped.js --mirror   names vs gamedata-mirror/ImportedData (an import round's proof; preflight-free)
//   node tools/check-art-shipped.js --self-test
// Exit 0 = every name found, 1 = any missing (each printed), 2 = a manifest or the list could not be read.
"use strict";
const fs = require("fs");
const path = require("path");

const root = path.join(__dirname, "..");
const MANIFESTS = {
  park: path.join(root, "assets", "blender", "park_features.manifest.json"),
  junction: path.join(root, "assets", "blender", "junction_signs.manifest.json"),
};

/** The object prefab names the art manifests give the code (sorted, unique). */
function artNames(park, junction) {
  const out = new Set();
  for (const e of Object.values((park && park.assets) || {})) {
    if (e.object_prefab) out.add(e.object_prefab);
    for (const n of e.object_prefabs || []) out.add(n);
  }
  for (const sect of ["assets", "a2_trail"]) {
    for (const e of Object.values((junction && junction[sect]) || {})) {
      for (const n of e.object_prefabs || []) out.add(n);
      for (const n of (e.code_contract && e.code_contract.anchor_object_prefabs) || []) out.add(n);
    }
  }
  for (const g of (junction && junction.a2_digits && junction.a2_digits.glyphs) || []) if (g.prefab) out.add(g.prefab);
  return [...out].sort();
}

/** Names missing from `have` (a Set). */
function missing(names, have) {
  return names.filter((n) => !have.has(n));
}

function shippedSet(file) {
  const j = JSON.parse(fs.readFileSync(file, "utf8"));
  return new Set((j.prefabs || []).map((p) => p.name));
}

/** Prefab names in the mirror: <root>/<Name>/<Name>.Prefab (the hand-made object prefabs live at the top level). */
function mirrorSet(dir) {
  const s = new Set();
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    if (e.isDirectory() && fs.existsSync(path.join(dir, e.name, e.name + ".Prefab"))) s.add(e.name);
  }
  return s;
}

function selfTest() {
  const park = { assets: { A: { object_prefab: "SkiParkKickerS" }, B: { object_prefab: "SkiParkGateS" } } };
  const junction = {
    assets: { X: { object_prefabs: ["SkiSignBlade16LiftL", "SkiSignBlade16TrailL"] } },
    a2_trail: { T: { object_prefabs: ["SkiTrailheadSign"], code_contract: { anchor_object_prefabs: ["SkiSignAnchorTrail"] } } },
    a2_digits: { glyphs: [{ prefab: "SkiNumTileT5N0" }] },
  };
  const names = artNames(park, junction);
  const fails = [];
  if (names.length !== 7) fails.push("expected 7 names, got " + names.length + ": " + names.join(", "));
  const all = new Set(names);
  if (missing(names, all).length !== 0) fails.push("a full list must miss nothing");
  all.delete("SkiParkGateS");
  const m = missing(names, all);
  if (m.length !== 1 || m[0] !== "SkiParkGateS") fails.push("a dropped gate must be the one miss, got " + m.join(", "));
  if (artNames(null, null).length !== 0) fails.push("no manifests must give no names");
  if (fails.length) { for (const f of fails) console.log("FAIL " + f); console.log("check-art-shipped self-test: FAIL"); process.exit(1); }
  console.log("check-art-shipped self-test: 4 cases PASS");
}

function main() {
  const args = process.argv.slice(2);
  if (args.includes("--self-test")) return selfTest();
  let park, junction, have, where;
  try {
    park = JSON.parse(fs.readFileSync(MANIFESTS.park, "utf8"));
    junction = JSON.parse(fs.readFileSync(MANIFESTS.junction, "utf8"));
    if (args.includes("--mirror")) {
      where = "gamedata-mirror/ImportedData";
      have = mirrorSet(path.join(root, "gamedata-mirror", "ImportedData"));
    } else {
      where = "tools/shipped-prefabs.json";
      have = shippedSet(path.join(root, "tools", "shipped-prefabs.json"));
    }
  } catch (e) {
    console.log("check-art-shipped: cannot read the manifests or the list: " + e.message);
    process.exit(2);
  }
  const names = artNames(park, junction);
  const miss = missing(names, have);
  for (const n of miss) console.log("MISSING " + n + " (named by an art manifest, not in " + where + ")");
  console.log("check-art-shipped: " + names.length + " code-placed art prefab(s), " + (names.length - miss.length) + " in " + where + ", "
    + miss.length + " missing - " + (miss.length ? "FAIL" : "PASS"));
  process.exit(miss.length ? 1 : 0);
}

main();
