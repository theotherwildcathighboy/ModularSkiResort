// tile-lod-surgery.js - writes the LodProperties each digit tile mesh prefab needs to cull with its host (gate TILECULL,
// tools/check-tile-cull.js; r17 artfix for T4 / T5, r17 trees round for the T1-T3 tower tiles).
// Why a tool: assets/blender/number_tiles.py exports FBX only; the Editor import makes each tile's RenderPrefab with an EMPTY component
// list, so every re-export and re-import drops the LodProperties. Run this after each tile import, then tools/sync-gamedata.ps1.
// What it writes, per tile whose m_Bias differs from the needed value by more than 0.005 (check-tile-cull.js evaluate: m_Bias =
// log2(the tile's cull at bias 0 / the smallest host's cull), rounded to 0.01):
//   - no LodProperties yet: inserts one (the vanilla shape: m_Bias, m_ShadowBias 0, an EMPTY m_LodMeshes RenderPrefab[]) as component
//     $id 2 / $type 2, and renumbers the later $id / $type indices (surface assets 2 -> 4, Bounds3 3 -> 5, float3 4 -> 6), exactly the r17
//     artfix surgery. The file must be the import's template (components "$rlength": 0); anything else is refused.
//   - LodProperties present: replaces its one m_Bias value.
// Exact-text, asserted edits (PIPELINE: no sed / perl on a .Prefab), UTF-8 without BOM, the file's own line endings kept.
// Usage: node tools/tile-lod-surgery.js [--root <ImportedData>] [--write]     (default root as check-tile-cull.js; without --write: a dry run)
// Exit 0 = written or nothing to do (dry run: 0 when nothing to do, 1 when a write is due), 2 = a prefab could not be read or edited.
"use strict";
const fs = require("fs");
const path = require("path");
const { evaluate, cidIndexOf, defaultRoot } = require("./check-tile-cull.js");

function swapOnce(t, a, b, file) {
  const n = t.split(a).length - 1;
  if (n !== 1) throw new Error(`${file}: ${JSON.stringify(a.slice(0, 48))} found ${n} times (want 1): not the import template`);
  return t.replace(a, b);
}

/** The edited text of one tile mesh prefab (LF form) with m_Bias <bias>. */
function edit(t, bias, file) {
  if (/"\$type":\s*"\d+\|Game\.Prefabs\.LodProperties, Game"/.test(t)) {
    const m = t.match(/"m_Bias": ([-0-9.Ee+]+),/g);
    if (!m || m.length !== 1) throw new Error(`${file}: LodProperties with ${m ? m.length : 0} m_Bias values`);
    return t.replace(/"m_Bias": [-0-9.Ee+]+,/, `"m_Bias": ${bias},`);
  }
  t = swapOnce(t, '        "$rlength": 0,\n        "$rcontent": [\n        ]\n    },\n    "m_GeometryAsset"',
    '        "$rlength": 1,\n        "$rcontent": [\n            {\n                "$id": 2,\n                "$type": "2|Game.Prefabs.LodProperties, Game",\n' +
    '                "name": "LodProperties",\n                "active": true,\n                "m_Bias": ' + bias + ',\n                "m_ShadowBias": 0,\n' +
    '                "m_LodMeshes": {\n                    "$id": 3,\n                    "$type": "3|Game.Prefabs.RenderPrefab[], Game",\n' +
    '                    "$rlength": 0,\n                    "$rcontent": [\n                    ]\n                }\n            }\n        ]\n    },\n    "m_GeometryAsset"', file);
  t = swapOnce(t, '    "m_SurfaceAssets": {\n        "$id": 2,\n        "$type": "2|Colossal.IO.AssetDatabase.AssetReference',
    '    "m_SurfaceAssets": {\n        "$id": 4,\n        "$type": "4|Colossal.IO.AssetDatabase.AssetReference', file);
  t = swapOnce(t, '"$type": "3|Colossal.Mathematics.Bounds3, Colossal.Mathematics"', '"$type": "5|Colossal.Mathematics.Bounds3, Colossal.Mathematics"', file);
  t = swapOnce(t, '"$type": "4|Unity.Mathematics.float3, Unity.Mathematics"', '"$type": "6|Unity.Mathematics.float3, Unity.Mathematics"', file);
  t = swapOnce(t, '"$type": 4,\n', '"$type": 6,\n', file);
  return t;
}

function main(argv) {
  const ri = argv.indexOf("--root");
  const root = ri >= 0 ? argv[ri + 1] : defaultRoot();
  const write = argv.includes("--write");
  let fams;
  try { fams = evaluate(root, cidIndexOf(root)); } catch (e) { console.log(`cannot read ${root}: ${e.message}`); return 2; }
  let due = 0, done = 0, kept = 0;
  try {
    for (const f of fams)
      for (const tile of f.tiles) {
        const bias = Number(tile.need.toFixed(2));
        if (tile.bias !== null && Math.abs(tile.bias - bias) <= 0.005) { kept++; continue; }
        due++;
        let t = tile.text;
        if (t.charCodeAt(0) === 0xfeff) throw new Error(`${tile.file}: has a BOM`);
        const crlf = t.includes("\r\n");
        if (crlf) t = t.replace(/\r\n/g, "\n");
        t = edit(t, bias, tile.file);
        if (crlf) t = t.replace(/\n/g, "\r\n");
        if (write) { fs.writeFileSync(tile.file, t, { encoding: "utf8" }); done++; }
        console.log(`${write ? "wrote" : "would write"} ${tile.name} m_Bias ${tile.bias === null ? "(none)" : tile.bias} -> ${bias} ` +
          `(${f.cls}, host ${f.hostKind}) ${path.relative(root, tile.file)}`);
      }
  } catch (e) { console.log(e.message); return 2; }
  console.log(`${write ? `${done} written` : `${due} due (dry run: add --write)`}, ${kept} already right; next: node tools/check-tile-cull.js --root "${root}"`);
  return !write && due > 0 ? 1 : 0;
}

if (require.main === module) process.exit(main(process.argv.slice(2)));
