// Gate TILECULL (r17, test slot 11 FAIL 2): a code-placed digit tile must not vanish before the plate it is printed on.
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
// The absolute distance needs the engine's LOD factor ([U] 652, cs2_signset.LOD_FACTOR); the gate compares ratios, which do not.
// Usage:
//   node tools/check-tile-cull.js [--root <ImportedData>]   default: the game's ImportedData if it holds our prefabs, else gamedata-mirror
//   node tools/check-tile-cull.js --self-test
//   node tools/check-tile-cull.js --bias                     prints the m_Bias each tile needs (the surgery value)
// Exit 0 = every tile culls with its host, 1 = a tile does not (each printed), 2 = a prefab could not be read.
"use strict";
const fs = require("fs");
const path = require("path");
const os = require("os");

const LOD_FACTOR = 652; // [U] (cs2_signset.py LOD_FACTOR); only for the printed meters
const STEP = Math.pow(2, 1 / 6); // one CalculateLodLimit step in distance
const DIGITS = [0, 1, 2, 3, 4, 5, 6, 7, 8, 9];
const FAMILIES = [
  { cls: "T5", hosts: ["SkiTrailheadPlateCircle", "SkiTrailheadPlateSquare", "SkiTrailheadPlateDiamond", "SkiTrailheadPlateDouble", "SkiTrailheadPlateDisc"] },
  { cls: "T4", hosts: ["SkiTrailSignDisc"] },
];

/** The cull factors of one RenderPrefab JSON text: { bias0Cull, cull, bias } (bias0Cull = the cull at m_Bias 0, in LOD_FACTOR meters). */
function meshCull(text) {
  const num = (re) => { const m = text.match(re); return m ? Number(m[1]) : NaN; };
  const b = text.match(/"m_Bounds":\s*\{[\s\S]*?"min":\s*\{[^}]*"x":\s*([-0-9.Ee+]+),\s*"y":\s*([-0-9.Ee+]+),\s*"z":\s*([-0-9.Ee+]+)\s*\},\s*"max":\s*\{[^}]*"x":\s*([-0-9.Ee+]+),\s*"y":\s*([-0-9.Ee+]+),\s*"z":\s*([-0-9.Ee+]+)/);
  if (!b) throw new Error("no m_Bounds");
  const s = [b[4] - b[1], b[5] - b[2], b[6] - b[3]].map(Number).map((v) => Math.max(v, 0));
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
  return { bias0Cull: LOD_FACTOR * rs * Math.pow(2, -thin), cull: LOD_FACTOR * rs * Math.pow(2, -total), bias };
}

/** The mesh prefab text of the object prefab <name> under <root> (object prefab m_Mesh CID -> the c030ee3ff256df91 mesh prefab .cid). */
function meshTextOf(root, name, cidIndex) {
  const obj = path.join(root, name, name + ".Prefab");
  if (!fs.existsSync(obj)) throw new Error(`${name}: no object prefab`);
  const m = fs.readFileSync(obj, "utf8").match(/"m_Mesh":\s*\$fstrref:"CID:([0-9a-f]{32})"/);
  if (!m) throw new Error(`${name}: no m_Mesh`);
  const file = cidIndex.get(m[1]);
  if (!file) throw new Error(`${name}: mesh CID ${m[1]} not found`);
  return { file, text: fs.readFileSync(file, "utf8") };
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

function selfTest() {
  const mk = (sx, sy, sz, area, bias) =>
    `{ "components": { "$rcontent": [ ${bias === undefined ? "" : `{ "$type": "2|Game.Prefabs.LodProperties, Game", "m_Bias": ${bias} }`} ] },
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
  if (fails.length) { for (const f of fails) console.log("FAIL self-test: " + f); return 1; }
  console.log("self-test PASS (5 cases: plate 175 m, slot-11 tile 32 m FAILs, the fixed bias PASSes, an over-biased tile FAILs)");
  return 0;
}

function main(argv) {
  if (argv.includes("--self-test")) return selfTest();
  const ri = argv.indexOf("--root");
  let root = ri >= 0 ? argv[ri + 1] : null;
  if (!root) {
    const live = path.join(os.homedir(), "AppData", "LocalLow", "Colossal Order", "Cities Skylines II", "ImportedData");
    root = fs.existsSync(path.join(live, "SkiNumTileT5N0")) ? live : path.join(__dirname, "..", "gamedata-mirror", "ImportedData");
  }
  let idx;
  try { idx = cidIndexOf(root); } catch (e) { console.log(`cannot read ${root}: ${e.message}`); return 2; }
  const problems = [];
  let tilesSeen = 0;
  try {
    for (const fam of FAMILIES) {
      const hosts = fam.hosts.map((h) => ({ name: h, cull: meshCull(meshTextOf(root, h, idx).text).cull }));
      const tiles = DIGITS.map((d) => {
        const name = `SkiNumTile${fam.cls}N${d}`;
        const m = meshTextOf(root, name, idx);
        const c = meshCull(m.text);
        if (argv.includes("--bias")) {
          const target = Math.min(...hosts.map((h) => h.cull));
          console.log(`${name}: m_Bias ${Math.log2(c.bias0Cull / target).toFixed(2)} (now ${c.bias}; cull at bias 0 ${c.bias0Cull.toFixed(1)} m, host ${target.toFixed(1)} m) ${path.basename(m.file)}`);
        }
        return { name, cull: c.cull };
      });
      tilesSeen += tiles.length;
      problems.push(...judge(tiles, hosts));
    }
  } catch (e) { console.log(e.message); return 2; }
  for (const p of problems) console.log(p);
  if (problems.length) return 1;
  console.log(`TILECULL ${tilesSeen} digit tiles cull with their plates (within one LOD step) in ${root.includes("gamedata-mirror") ? "gamedata-mirror" : "ImportedData"}`);
  return 0;
}

if (require.main === module) process.exit(main(process.argv.slice(2)));
module.exports = { meshCull, judge };
