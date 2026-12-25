// Gate TILECULL (test slot 11 FAIL 2): a code-placed digit tile must not vanish before the plate it is printed on.
// Slot 11 saw the trailhead's T5 digit tile vanish at about 36-40 m while its plate stayed. The cull distance of a single-LOD mesh comes
// from its size and its LOD bias (decompile 1.7.0f1):
//   - ObjectInitializeSystem: renderingSize = csum(clamped bounds size) / 3 (each axis at most max(min(other two) x 8, max(other two) x 4))
//   - MeshSystem.cs:416 m_LodBias = LodProperties.m_Bias when the mesh has LodProperties; else :452-460 the small-mesh term
//     1.2 x (cmax / 5)^3 for a mesh at most 5 m; then :462-466 the thin term -log2(sqrt(surfaceArea / box surface)) is added
//   - RenderingUtils.CalculateLodLimit(renderingSize, bias): the cull distance scales with renderingSize x 2^-bias
// So the 0.2 m T5 glyph (thin term 0.8-1.2: a glyph covers a third of its box) culls at about a fifth of the 0.4 m plate's distance.
// The fix is data: each digit tile's mesh prefab carries LodProperties with an EMPTY m_LodMeshes and m_Bias = log2(cull at bias 0 /
// the host's cull), the vanilla shape (cs2_signset.py cull(), beacon.py). This gate recomputes both from the mesh prefabs and FAILs a
// tile that culls more than one LOD step (2^(1/6), the CalculateLodLimit quantum) before its host or after it.
//   T5 digits (the trailhead window): host = each trailhead plate (SkiTrailheadPlateCircle / Square / Diamond / Double / Disc), the smallest
//   T4 digits (the European disc marker): host = the marker SkiTrailSignDisc (TrailSignRules.MarkerDisc)
//   T1 / T2 / T3 tower tiles (Blank + N0..N9, r17 trees round): host = the LOD0 of each line tower of the class (TowerNumberTiles.Plates,
//     the smallest). The plate is a LOD0-only part (lift_tower.py / tram_tower.py "dp1: LOD0-only"), so the tile must go when LOD0 goes.
//     LOD0 ends where RequiredBatchesSystem.cs:752-762 (1.7.0f1) puts the base batches' m_MinLod: CalculateLodLimit(csum(mesh bounds) x
//     0.57735 / sqrt(LOD1 index count), the mesh's m_LodBias) + 1, so one step nearer than the raw size (the +1).
// The absolute distance needs the engine's LOD factor ([U] 652, cs2_signset.LOD_FACTOR); the gate compares ratios, which do not.
// A re-export from assets/blender/number_tiles.py makes new mesh prefabs WITHOUT LodProperties: run the surgery tool after every import
// (node tools/tile-lod-surgery.js --root <ImportedData> --write), then tools/sync-gamedata.ps1.
// Usage:
//   node tools/check-tile-cull.js [--root <ImportedData>]   default: the game's ImportedData if it holds our prefabs, else gamedata-mirror
//   node tools/check-tile-cull.js --self-test
//   node tools/check-tile-cull.js --bias                     prints the m_Bias each tile needs (the surgery value)
// Exit 0 = every tile culls with its host, 1 = a tile does not (each printed, with the fix command), 2 = a prefab could not be read.
"use strict";
const fs = require("fs");
const path = require("path");
const os = require("os");

const LOD_FACTOR = 652; // [U] (cs2_signset.py LOD_FACTOR); only for the printed meters
const STEP = Math.pow(2, 1 / 6); // one CalculateLodLimit step in distance
const DIGITS = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9];
const TOWER_SRC = path.join(__dirname, "..", "mod", "SkiResortMod", "Systems", "TowerNumberTiles.cs");
const FAMILIES = [
  { cls: "T5", hosts: ["SkiTrailheadPlateCircle", "SkiTrailheadPlateSquare", "SkiTrailheadPlateDiamond", "SkiTrailheadPlateDouble", "SkiTrailheadPlateDisc"] },
  { cls: "T4", hosts: ["SkiTrailSignDisc"] },
  { cls: "T1", towerClass: 0, blank: true },
  { cls: "T2", towerClass: 1, blank: true },
  { cls: "T3", towerClass: 2, blank: true },
];

function fixLine(root) {
  return `fix: node tools/tile-lod-surgery.js --root "${root}" --write   (writes LodProperties m_Bias on each tile mesh prefab; then ` +
    `tools/sync-gamedata.ps1 when the root is the game's ImportedData, and this gate again)`;
}

/** The mesh bounds size [x, y, z] of a RenderPrefab JSON text. */
function boundsSize(text) {
  const b = text.match(/"m_Bounds":\s*\{[\s\S]*?"min":\s*\{[^}]*"x":\s*([-0-9.Ee+]+),\s*"y":\s*([-0-9.Ee+]+),\s*"z":\s*([-0-9.Ee+]+)\s*\},\s*"max":\s*\{[^}]*"x":\s*([-0-9.Ee+]+),\s*"y":\s*([-0-9.Ee+]+),\s*"z":\s*([-0-9.Ee+]+)/);
  if (!b) throw new Error("no m_Bounds");
  return [b[4] - b[1], b[5] - b[2], b[6] - b[3]].map(Number).map((v) => Math.max(v, 0));
}

/** The cull factors of one RenderPrefab JSON text: { bias0Cull, cull, bias, total } (bias0Cull = the cull at m_Bias 0, in LOD_FACTOR
 *  meters; total = the mesh's m_LodBias as MeshSystem computes it). */
function meshCull(text) {
  const num = (re) => { const m = text.match(re); return m ? Number(m[1]) : NaN; };
  const s = boundsSize(text);
  const area = num(/"m_SurfaceArea":\s*([-0-9.Ee+]+)/);
  if (!(area >= 0)) throw new Error("no m_SurfaceArea");
  const lp = /"\$type":\s*"\d+\|Game\.Prefabs\.LodProperties, Game"/.test(text);
  const bias = lp ? num(/"m_Bias":\s*([-0-9.Ee+]+)/) : null;
  if (lp && !Number.isFinite(bias)) throw new Error("LodProperties without m_Bias");
  const sc = s.map((v, i) => { const a = s[(i + 1) % 3], c = s[(i + 2) % 3]; return Math.min(v, Math.max(Math.min(a, c) * 8, Math.max(a, c) * 4)); });
  const rs = (sc[0] + sc[1] + sc[2]) / 3;
  const surf = 2 * (s[0] * s[1] + s[1] * s[2] + s[2] * s[0]);
  const thin = surf > 0 ? -Math.log2(Math.sqrt(Math.min(Math.max(area / surf, 1e-6), 1))) : 0;
  const cmax = Math.max(...s);
  const small = !lp && cmax > 0 && cmax <= 5 ? 1.2 * Math.pow(cmax / 5, 3) : 0;
  const total = (lp ? bias : small) + thin;
  return { bias0Cull: LOD_FACTOR * rs * Math.pow(2, -thin), cull: LOD_FACTOR * rs * Math.pow(2, -total), bias, total };
}

/** Where LOD0 of a multi-LOD mesh ends (LOD_FACTOR meters): RequiredBatchesSystem.cs:752-762, the LOD1 mesh's index count, one step
 *  nearer for the + 1. <lodIndexCounts> = the m_IndexCount of each m_LodMeshes entry (LOD1 = the largest). */
function lod0End(text, lodIndexCounts) {
  if (!lodIndexCounts.length) throw new Error("no LOD meshes (a single-LOD mesh has no LOD0 end)");
  const s = boundsSize(text).map((v) => Math.max(v, 0.01)); // RenderingUtils.SafeBounds
  const i1 = Math.max(...lodIndexCounts);
  return LOD_FACTOR * (s[0] + s[1] + s[2]) * 0.57735026 / Math.sqrt(i1) * Math.pow(2, -meshCull(text).total) / STEP;
}

function cidIndexOf(root) {
  const idx = new Map();
  const dir = path.join(root, "c030ee3ff256df91");
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    if (!e.isDirectory()) continue;
    for (const f of fs.readdirSync(path.join(dir, e.name))) {
      if (!f.endsWith(".Prefab.cid")) continue;
      const cid = fs.readFileSync(path.join(dir, e.name, f), "utf8").trim();
      idx.set(cid, path.join(dir, e.name, f.slice(0, -4)));
    }
  }
  return idx;
}

/** The object prefab file of <name>: <root>/<name>/<name>.Prefab, else the Editor library's <lib>/<name>/<name>_<hash>.Prefab. */
function objectFile(root, name) {
  const obj = path.join(root, name, name + ".Prefab");
  if (fs.existsSync(obj)) return obj;
  const lib = path.join(root, "c030ee3ff256df91", name);
  const f = fs.existsSync(lib) ? fs.readdirSync(lib).find((x) => x.startsWith(name + "_") && x.endsWith(".Prefab")) : null;
  if (!f) throw new Error(`${name}: no object prefab`);
  return path.join(lib, f);
}

/** The mesh prefab { file, text } of the object prefab <name> (its first m_Mesh CID -> the c030ee3ff256df91 mesh prefab .cid). */
function meshTextOf(root, name, cidIndex) {
  const m = fs.readFileSync(objectFile(root, name), "utf8").match(/"m_Mesh":\s*\$fstrref:"CID:([0-9a-f]{32})"/);
  if (!m) throw new Error(`${name}: no m_Mesh`);
  const file = cidIndex.get(m[1]);
  if (!file) throw new Error(`${name}: mesh CID ${m[1]} not found`);
  return { file, text: fs.readFileSync(file, "utf8") };
}

/** The m_IndexCount of each m_LodMeshes entry of a mesh prefab text. */
function lodIndexCounts(text, cidIndex) {
  const lm = text.match(/"m_LodMeshes":[\s\S]*?"\$rcontent":\s*\[([\s\S]*?)\]/);
  if (!lm) return [];
  return [...lm[1].matchAll(/CID:([0-9a-f]{32})/g)].map((x) => {
    const f = cidIndex.get(x[1]);
    if (!f) throw new Error(`LOD mesh CID ${x[1]} not found`);
    const n = fs.readFileSync(f, "utf8").match(/"m_IndexCount":\s*(\d+)/);
    if (!n) throw new Error(`${path.basename(f)}: no m_IndexCount`);
    return Number(n[1]);
  });
}

/** The line towers of a plate class (0 T1, 1 T2, 2 T3) from TowerNumberTiles.Plates (the tile system's own list). */
function towersOf(towerClass) {
  const src = fs.readFileSync(TOWER_SRC, "utf8");
  const out = [];
  // The T-bar's plate is no LOD0-only part (lift_tbar.py TOWER_LOD1_DROP keeps it), so it still stands where the tiles go.
  for (const m of src.matchAll(/new TowerPlate\("([A-Za-z0-9]+)", (\d+),/g)) if (Number(m[2]) === towerClass && !m[1].startsWith("SkiTBar")) out.push(m[1]);
  if (!out.length) throw new Error(`no towers of class ${towerClass} in TowerNumberTiles.cs`);
  return out;
}

/** Problems for one family: tiles { name, cull }, hosts { name, cull }. */
function judge(tiles, hosts) {
  const out = [];
  const host = Math.min(...hosts.map((h) => h.cull));
  for (const t of tiles) {
    if (t.cull < host / STEP) out.push(`${t.name}: culls at ${t.cull.toFixed(0)} m, before its host (${host.toFixed(0)} m): vanishes off a standing plate`);
    else if (t.cull > host * STEP) out.push(`${t.name}: culls at ${t.cull.toFixed(0)} m, after its host (${host.toFixed(0)} m): floats with no plate`);
  }
  return out;
}

/** Every family's hosts and tiles under <root>: [{ cls, hostKind, hosts: [{name, cull}], tiles: [{name, file, text, cull, bias0Cull,
 *  bias, need}] }] (need = the m_Bias that makes the tile cull with the smallest host). */
function evaluate(root, idx) {
  const fams = [];
  for (const fam of FAMILIES) {
    const tower = fam.towerClass !== undefined;
    const hostNames = tower ? towersOf(fam.towerClass) : fam.hosts;
    const hosts = hostNames.map((h) => {
      const m = meshTextOf(root, h, idx);
      return { name: h, cull: tower ? lod0End(m.text, lodIndexCounts(m.text, idx)) : meshCull(m.text).cull };
    });
    const target = Math.min(...hosts.map((h) => h.cull));
    const names = (fam.blank ? ["Blank"] : []).concat(DIGITS.map((d) => `N${d}`)).map((s) => `SkiNumTile${fam.cls}${s}`);
    const tiles = names.map((name) => {
      const m = meshTextOf(root, name, idx);
      const c = meshCull(m.text);
      return { name, file: m.file, text: m.text, cull: c.cull, bias0Cull: c.bias0Cull, bias: c.bias, need: Math.log2(c.bias0Cull / target) };
    });
    fams.push({ cls: fam.cls, hostKind: tower ? "tower LOD0" : "plate", hosts, tiles });
  }
  return fams;
}

function selfTest() {
  const mk = (sx, sy, sz, area, bias, lodCids) =>
    `{ "components": { "$rcontent": [ ${bias === undefined ? "" : `{ "$type": "2|Game.Prefabs.LodProperties, Game", "m_Bias": ${bias},
       "m_LodMeshes": { "$type": "3|Game.Prefabs.RenderPrefab[], Game", "$rcontent": [ ${(lodCids || []).map((c) => `$fstrref:"CID:${c}"`).join(", ")} ] } }`} ] },
      "m_Bounds": { "$type": "3|B", "min": { "$type": "4|f", "x": 0, "y": 0, "z": 0 }, "max": { "$type": 4, "x": ${sx}, "y": ${sy}, "z": ${sz} } },
      "m_SurfaceArea": ${area} }`;
  const plate = meshCull(mk(0.4, 0.4, 0.006, 0.3296));
  const tile = meshCull(mk(0.068, 0.201, 0, 0.0083));
  const fails = [];
  if (Math.abs(plate.cull - 175.1) > 1) fails.push(`plate cull ${plate.cull}`);
  if (Math.abs(tile.cull - 32.2) > 1) fails.push(`tile cull ${tile.cull} (slot 11 saw it vanish at about 36-40 m)`);
  if (judge([{ name: "t", cull: tile.cull }], [{ name: "p", cull: plate.cull }]).length !== 1) fails.push("a short tile must FAIL");
  const need = Math.log2(tile.bias0Cull / plate.cull);
  const fixed = meshCull(mk(0.068, 0.201, 0, 0.0083, need.toFixed(2)));
  if (judge([{ name: "t", cull: fixed.cull }], [{ name: "p", cull: plate.cull }]).length !== 0) fails.push(`the fixed tile must PASS (${fixed.cull})`);
  const far = meshCull(mk(0.068, 0.201, 0, 0.0083, -5));
  if (judge([{ name: "t", cull: far.cull }], [{ name: "p", cull: plate.cull }]).length !== 1) fails.push("a floating tile must FAIL");
  // r17 trees round: a T1 tower (FG12: 3.77 x 13.02 x 2.08 m, 106.5 m2, LOD1 3972 indices) ends LOD0 at about 80 m; its digit tile
  // (0.067 x 0.148 x 0, 0.0099 m2) culls at about 33 m without LodProperties (the field's 33-53 m for T1-T3 tiles)
  const tower = mk(3.77, 13.024, 2.08, 106.470711, 0, ["a"]);
  const end = lod0End(tower, [3972, 1140]);
  if (Math.abs(end - 80) > 2) fails.push(`FG12 LOD0 end ${end.toFixed(1)} m (want about 80)`);
  const t1 = meshCull(mk(0.0666667, 0.148, 0, 0.009866719));
  if (Math.abs(t1.cull - 33) > 1.5) fails.push(`T1 digit cull ${t1.cull.toFixed(1)} m (want about 33)`);
  if (judge([{ name: "t1", cull: t1.cull }], [{ name: "FG12", cull: end }]).length !== 1) fails.push("the unbiased T1 tile must FAIL against its tower");
  const t1fixed = meshCull(mk(0.0666667, 0.148, 0, 0.009866719, Math.log2(t1.bias0Cull / end).toFixed(2)));
  if (judge([{ name: "t1", cull: t1fixed.cull }], [{ name: "FG12", cull: end }]).length !== 0) fails.push(`the biased T1 tile must PASS (${t1fixed.cull})`);
  if (fails.length) { for (const f of fails) console.log("FAIL self-test: " + f); return 1; }
  console.log("self-test PASS (9 cases: plate 175 m, slot-11 tile 32 m FAILs, the fixed bias PASSes, an over-biased tile FAILs; " +
    "FG12 LOD0 ends at 80 m, the T1 tile 33 m FAILs, its bias PASSes)");
  return 0;
}

function defaultRoot() {
  const live = path.join(os.homedir(), "AppData", "LocalLow", "Colossal Order", "Cities Skylines II", "ImportedData");
  return fs.existsSync(path.join(live, "SkiNumTileT5N0")) ? live : path.join(__dirname, "..", "gamedata-mirror", "ImportedData");
}

function main(argv) {
  if (argv.includes("--self-test")) return selfTest();
  const ri = argv.indexOf("--root");
  const root = ri >= 0 ? argv[ri + 1] : defaultRoot();
  let idx, fams;
  try { idx = cidIndexOf(root); } catch (e) { console.log(`cannot read ${root}: ${e.message}`); return 2; }
  try { fams = evaluate(root, idx); } catch (e) { console.log(e.message); return 2; }
  const problems = [];
  let tilesSeen = 0;
  const spans = [];
  for (const f of fams) {
    const target = Math.min(...f.hosts.map((h) => h.cull)), top = Math.max(...f.hosts.map((h) => h.cull));
    if (argv.includes("--bias"))
      for (const t of f.tiles)
        console.log(`${t.name}: m_Bias ${t.need.toFixed(2)} (now ${t.bias}; cull at bias 0 ${t.bias0Cull.toFixed(1)} m, host ${target.toFixed(1)} m) ${path.basename(t.file)}`);
    tilesSeen += f.tiles.length;
    problems.push(...judge(f.tiles, f.hosts));
    spans.push(`${f.cls} ${target.toFixed(0)}${top > target * STEP ? `-${top.toFixed(0)}` : ""} m (${f.hostKind})`);
  }
  for (const p of problems) console.log(p);
  if (problems.length) { console.log(fixLine(root)); return 1; }
  console.log(`TILECULL ${tilesSeen} digit tiles cull with their hosts (within one LOD step) in ${root.includes("gamedata-mirror") ? "gamedata-mirror" : root}: ${spans.join(", ")}`);
  return 0;
}

if (require.main === module) process.exit(main(process.argv.slice(2)));
module.exports = { meshCull, lod0End, judge, evaluate, cidIndexOf, defaultRoot, STEP };
