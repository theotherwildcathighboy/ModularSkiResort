// Gate LODCOVER: every live mesh prefab carries the LOD chain the policy table asks for.
// The table is tools/lod-policy.json (one source for this gate, cs2_asset.finish_with_lods and cs2_validate's expected_lods default).
// What it reads (gamedata-mirror, or the game's ImportedData), modeled on check-tile-cull.js (TILECULL):
//   - every RenderPrefab / NetPiecePrefab (mesh prefab) and its .Prefab.cid; tris = m_IndexCount / 3. The count covers every sub-mesh of the geometry
//     (m_MeshCount: the body + _Win / _Gls), the same number the shipped .cok holds (LOD-AUDIT: Grand lodge LOD2 4,866 / 3 = 1,622).
//   - LodProperties.m_LodMeshes of each mesh prefab: the chain (LOD1, LOD2, ...), each a RenderPrefab with its own m_IndexCount.
//   - live = a mesh prefab CID that a non-mesh prefab references (object prefabs: m_Meshes), minus the meshes that are another
//     mesh's LOD. The same join as the LOD audit (236 mesh dirs vs the .cok's 234 render roots).
// Verdicts per live mesh:
//   FAIL  the chain is shorter than the band asks (unless the mesh is in "pending" -> WARN, or "reviewed" -> OK with its reason)
//   FAIL  LOD1 > lod1_ratio_max x LOD0; LODk > LOD(k-1); LOD2 > lod2_ratio_max x LOD0
//   WARN  LOD2 (body + sub-meshes) > lod2_submesh_warn (the window sub-mesh of the big buildings, LOD-AUDIT section 5)
//   WARN  a "pending" or "reviewed" line that names no live mesh, or a pending mesh that now has its chain (shrink the list)
// Usage:
//   node tools/check-lod-cover.js [--root <ImportedData>] [--list]   default root: gamedata-mirror/ImportedData
//   node tools/check-lod-cover.js --self-test
// Exit 0 = no FAIL (WARN lines may print; the last line is the summary), 1 = a FAIL, 2 = the mirror or the policy could not be read.
"use strict";
const fs = require("fs");
const path = require("path");

const POLICY = path.join(__dirname, "lod-policy.json");
// NetPiecePrefab derives from RenderPrefab and carries LodProperties the same way (NetPiecePrefab.cs:35-50, SNOWSHED-ROAD-SPIKE).
const MESH_TYPES = new Set(["Game.Prefabs.RenderPrefab", "Game.Prefabs.NetPiecePrefab"]);

function loadPolicy(file) {
  const p = JSON.parse(fs.readFileSync(file || POLICY, "utf8"));
  if (!Array.isArray(p.bands) || !p.bands.length || !p.gate) throw new Error("lod-policy.json: no bands / gate");
  p.bands.sort((a, b) => a.min - b.min);
  p.pending = (p.pending && p.pending.meshes) || {};
  p.reviewed = (p.reviewed && p.reviewed.meshes) || {};
  return p;
}

/** The LOD levels the band of <tris> asks for (e.g. [1, 2]). */
function requiredLevels(policy, tris) {
  let lv = [];
  for (const b of policy.bands) if (tris >= b.min) lv = b.levels;
  return lv;
}

/** Every *.Prefab.cid under <root> -> { cid -> prefab file }. */
function cidIndex(root) {
  const idx = new Map();
  const walk = (dir, depth) => {
    for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
      const p = path.join(dir, e.name);
      if (e.isDirectory()) { if (depth < 3) walk(p, depth + 1); continue; }
      if (!e.name.endsWith(".Prefab.cid")) continue;
      idx.set(fs.readFileSync(p, "utf8").trim(), p.slice(0, -4));
    }
  };
  walk(root, 0);
  return idx;
}

const typeOf = (text) => { const m = text.match(/"\$type":\s*"0\|([^",]+)/); return m ? m[1] : ""; };
const nameOf = (text) => { const m = text.match(/"name":\s*"([^"]*)"/); return m ? m[1] : ""; };

/** Parse the mirror: { meshes: Map(cid -> {name, tris, subs, lods: [cid]}), refs: Set(cid referenced by a non-mesh prefab) }. */
function readMirror(root) {
  const idx = cidIndex(root);
  const meshes = new Map();
  const refs = new Set();
  for (const [cid, file] of idx) {
    let text;
    try { text = fs.readFileSync(file, "utf8"); } catch { continue; }
    if (MESH_TYPES.has(typeOf(text))) {
      const n = text.match(/"m_IndexCount":\s*(\d+)/);
      const mc = text.match(/"m_MeshCount":\s*(\d+)/);
      const lm = text.match(/"m_LodMeshes":[\s\S]*?"\$rcontent":\s*\[([\s\S]*?)\]/);
      meshes.set(cid, {
        name: nameOf(text).replace(/ Mesh$/, ""), file,
        tris: n ? Math.round(Number(n[1]) / 3) : null,
        subs: mc ? Number(mc[1]) : 1,
        lods: lm ? [...lm[1].matchAll(/CID:([0-9a-f]{32})/g)].map((x) => x[1]) : [],
      });
    } else {
      for (const m of text.matchAll(/CID:([0-9a-f]{32})/g)) refs.add(m[1]);
    }
  }
  return { meshes, refs };
}

/** The live root meshes: [{ name, tris: [LOD0, LOD1, ...], subs }]; throws on a LOD CID that names no mesh prefab. */
function liveMeshes(mirror) {
  const lodCids = new Set();
  for (const m of mirror.meshes.values()) for (const c of m.lods) lodCids.add(c);
  const out = [];
  for (const [cid, m] of mirror.meshes) {
    if (!mirror.refs.has(cid) || lodCids.has(cid)) continue;
    if (m.tris === null) throw new Error(`${m.name}: no m_IndexCount (${path.basename(m.file)})`);
    const tris = [m.tris];
    for (const c of m.lods) {
      const l = mirror.meshes.get(c);
      if (!l || l.tris === null) throw new Error(`${m.name}: LOD mesh CID ${c} not found or without m_IndexCount`);
      tris.push(l.tris);
    }
    out.push({ name: m.name, tris, subs: m.subs });
  }
  out.sort((a, b) => (a.name < b.name ? -1 : a.name > b.name ? 1 : 0));
  return out;
}

/** Judge the live meshes: { fails: [], warns: [], oks: [], pendingSeen: Set, reviewedSeen: Set }. */
function judge(policy, live) {
  const g = policy.gate;
  const r = { fails: [], warns: [], oks: [], pendingSeen: new Set(), reviewedSeen: new Set(), rows: [] };
  for (const m of live) {
    const t = m.tris;
    const need = requiredLevels(policy, t[0]);
    const have = t.length - 1;
    const missing = need.filter((lv) => lv > have);
    const row = `${m.name} ${t.join(" / ")} tris (needs ${need.length ? "LOD" + need.join("+LOD") : "no chain"})`;
    r.rows.push(row);
    if (missing.length) {
      if (policy.pending[m.name] !== undefined) { r.pendingSeen.add(m.name); r.warns.push(`pending ${row}: ${policy.pending[m.name]}`); }
      else if (policy.reviewed[m.name] !== undefined) { r.reviewedSeen.add(m.name); r.oks.push(`reviewed ${row}: ${policy.reviewed[m.name]}`); }
      else r.fails.push(`${row}: LOD${missing.join(", LOD")} missing (build it with cs2_asset.finish_with_lods)`);
    } else {
      if (policy.pending[m.name] !== undefined) { r.pendingSeen.add(m.name); r.warns.push(`${m.name} has its chain now: remove it from lod-policy.json pending`); }
      if (policy.reviewed[m.name] !== undefined) r.reviewedSeen.add(m.name);
    }
    if (have >= 1 && t[1] > g.lod1_ratio_max * t[0]) r.fails.push(`${m.name}: LOD1 ${t[1]} > ${g.lod1_ratio_max} x LOD0 ${t[0]}`);
    for (let k = 1; k <= have; k++) if (t[k] > t[k - 1]) r.fails.push(`${m.name}: LOD${k} ${t[k]} > LOD${k - 1} ${t[k - 1]}`);
    if (have >= 2) {
      if (t[2] > g.lod2_ratio_max * t[0]) r.fails.push(`${m.name}: LOD2 ${t[2]} > ${g.lod2_ratio_max} x LOD0 ${t[0]}`);
      if (t[2] > g.lod2_submesh_warn) r.warns.push(`${m.name}: LOD2 ${t[2]} tris with its ${m.subs - 1} sub-mesh(es) > ${g.lod2_submesh_warn} (cap ${g.lod2_abs_max}; drop the window sub-mesh at LOD2)`);
    }
  }
  for (const n of Object.keys(policy.pending)) if (!r.pendingSeen.has(n)) r.warns.push(`pending ${n} names no live mesh (stale line)`);
  for (const n of Object.keys(policy.reviewed)) if (!r.reviewedSeen.has(n)) r.warns.push(`reviewed ${n} names no live mesh (stale line)`);
  return r;
}

function selfTest() {
  const policy = {
    bands: [{ min: 0, levels: [] }, { min: 300, levels: [1] }, { min: 400, levels: [1, 2] }],
    gate: { lod1_ratio_max: 0.5, lod2_ratio_max: 0.32, lod2_abs_max: 500, lod2_submesh_warn: 750 },
    pending: {}, reviewed: {},
  };
  const withLists = { ...policy, pending: { LancePending: "lod1 round" }, reviewed: { RopeReviewed: "a lane, no LOD" } };
  const fails = [];
  const one = (live, p) => judge(p || policy, live);
  const expect = (label, r, f, w) => { if (r.fails.length !== f || r.warns.length !== w) fails.push(`${label}: ${r.fails.length} FAIL / ${r.warns.length} WARN, want ${f} / ${w} (${[...r.fails, ...r.warns].join(" | ")})`); };
  expect("tiny sign, no chain", one([{ name: "Sign", tris: [166], subs: 1 }]), 0, 0);
  expect("586-tri lance, no chain", one([{ name: "Lance", tris: [586], subs: 1 }]), 1, 0);
  expect("272-tri hydrant, no chain", one([{ name: "Hyd", tris: [272], subs: 1 }]), 0, 0);
  expect("372-tri rope, no chain", one([{ name: "Rope", tris: [372], subs: 1 }]), 1, 0);
  expect("372-tri rope with LOD1", one([{ name: "Rope", tris: [372, 160], subs: 1 }]), 0, 0);
  expect("444-tri hydrant with LOD1 only", one([{ name: "Hyd", tris: [444, 200], subs: 1 }]), 1, 0);
  expect("LOD1 over half", one([{ name: "Gun", tris: [1710, 900, 300], subs: 1 }]), 1, 0);
  expect("LOD2 over 0.32", one([{ name: "Gun", tris: [1000, 450, 400], subs: 1 }]), 1, 0);
  expect("LOD2 above LOD1", one([{ name: "Gun", tris: [1000, 100, 200], subs: 1 }]), 1, 0);
  expect("pending lance -> WARN", one([{ name: "LancePending", tris: [586], subs: 1 }, { name: "RopeReviewed", tris: [372], subs: 1 }], withLists), 0, 1);
  expect("pending lance now chained -> WARN (shrink)", one([{ name: "LancePending", tris: [586, 260, 110], subs: 1 }, { name: "RopeReviewed", tris: [372], subs: 1 }], withLists), 0, 1);
  expect("reviewed rope -> OK", one([{ name: "RopeReviewed", tris: [372], subs: 1 }, { name: "LancePending", tris: [586], subs: 1 }], withLists), 0, 1);
  expect("stale pending + reviewed lines", one([{ name: "Sign", tris: [30], subs: 1 }], withLists), 0, 2);
  expect("Grand lodge LOD2 with windows -> WARN", one([{ name: "Grand", tris: [34797, 11533, 1622], subs: 2 }]), 0, 1);
  // the mirror reader on a planted mesh chain (two RenderPrefabs, one object prefab)
  const os = require("os");
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "lodcover-"));
  try {
    const lib = path.join(tmp, "c030ee3ff256df91", "Planted");
    fs.mkdirSync(lib, { recursive: true });
    const mesh = (name, idx, lods) => `{ "$id": 0, "$type": "0|Game.Prefabs.RenderPrefab, Game", "name": "${name} Mesh", "components": { "$rcontent": [ ${lods ? `{ "$type": "2|Game.Prefabs.LodProperties, Game", "m_Bias": 0, "m_LodMeshes": { "$type": "3|Game.Prefabs.RenderPrefab[], Game", "$rcontent": [ ${lods.map((c) => `$fstrref:"CID:${c}"`).join(", ")} ] } }` : ""} ] }, "m_IndexCount": ${idx}, "m_MeshCount": 1 }`;
    const a = "a".repeat(32), b = "b".repeat(32), o = "c".repeat(32), d = "d".repeat(32);
    const put = (file, text, cid) => { fs.writeFileSync(file, text); fs.writeFileSync(file + ".cid", cid); };
    put(path.join(lib, "Planted Mesh_1.Prefab"), mesh("Planted", 1758, [b]), a);
    put(path.join(lib, "Planted_LOD1 Mesh_2.Prefab"), mesh("Planted_LOD1", 1200, null), b);
    put(path.join(lib, "Orphan Mesh_3.Prefab"), mesh("Orphan", 3000, null), d);
    fs.mkdirSync(path.join(tmp, "Planted"));
    put(path.join(tmp, "Planted", "Planted.Prefab"), `{ "$type": "0|Game.Prefabs.StaticObjectPrefab, Game", "name": "Planted", "m_Mesh": $fstrref:"CID:${a}" }`, o);
    const live = liveMeshes(readMirror(tmp));
    if (live.length !== 1 || live[0].name !== "Planted" || live[0].tris.join("/") !== "586/400")
      fails.push(`planted mirror read ${JSON.stringify(live)}, want Planted 586/400 only (the orphan is not live, the LOD is not a root)`);
    const r = judge({ ...policy, pending: {}, reviewed: {} }, live);
    if (r.fails.length !== 2) fails.push(`planted chain: ${r.fails.length} FAIL, want 2 (LOD2 missing, LOD1 over half): ${r.fails.join(" | ")}`);
  } finally { fs.rmSync(tmp, { recursive: true, force: true }); }
  // the shipped policy file parses and keeps the documented bands
  const real = loadPolicy();
  if (requiredLevels(real, 299).length !== 0 || requiredLevels(real, 300).join() !== "1" || requiredLevels(real, 586).join() !== "1,2")
    fails.push(`lod-policy.json bands moved: 299 -> ${requiredLevels(real, 299)}, 300 -> ${requiredLevels(real, 300)}, 586 -> ${requiredLevels(real, 586)}`);
  if (fails.length) { for (const f of fails) console.log("FAIL self-test: " + f); return 1; }
  console.log("self-test PASS (17 cases: bands, ratios, LOD order, pending / reviewed / stale lines, the window WARN, a planted mirror chain, the policy file)");
  return 0;
}

function main(argv) {
  if (argv.includes("--self-test")) return selfTest();
  const ri = argv.indexOf("--root");
  const root = ri >= 0 ? argv[ri + 1] : path.join(__dirname, "..", "gamedata-mirror", "ImportedData");
  let policy, live;
  try { policy = loadPolicy(); } catch (e) { console.log(`cannot read ${POLICY}: ${e.message}`); return 2; }
  try { live = liveMeshes(readMirror(root)); } catch (e) { console.log(`cannot read ${root}: ${e.message}`); return 2; }
  if (!live.length) { console.log(`no live mesh prefabs under ${root}`); return 2; }
  const r = judge(policy, live);
  if (argv.includes("--list")) for (const row of r.rows) console.log("  " + row);
  for (const f of r.fails) console.log("FAIL " + f);
  for (const w of r.warns) console.log("WARN " + w);
  for (const o of r.oks) console.log("OK   " + o);
  const chained = live.filter((m) => m.tris.length > 1).length;
  const where = root.includes("gamedata-mirror") ? "gamedata-mirror" : root;
  console.log(`LODCOVER ${live.length} live meshes in ${where} (${chained} with a chain): ${r.fails.length} FAIL, ${r.warns.length} WARN, ` +
    `${r.pendingSeen.size} pending import, ${r.oks.length} reviewed - ${r.fails.length ? "FAIL" : r.warns.length ? "WARN" : "PASS"}`);
  return r.fails.length ? 1 : 0;
}

if (require.main === module) process.exit(main(process.argv.slice(2)));
module.exports = { loadPolicy, requiredLevels, readMirror, liveMeshes, judge };
