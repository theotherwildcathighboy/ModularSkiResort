// A stand-in for the Ski Bus Station while its model is not approved: the lot, the lanes and the numbers are real, the building is the small Ski Bus Stop.
// Usage: node tools/make-bus-station-standin.js <folder outside the repo>
// It writes SkiBusStation/SkiBusStation.Prefab and its .cid there. It is for tests in the game only: never put it into gamedata-mirror, the
// asset pack or tools/shipped-prefabs.json. A save with a station keeps it when the real prefab comes, because its name and type are the same.
// The bays come from Systems/SkiBusStationPlan.cs, the lane pieces follow the game's BusStation02: two side lanes, one way, and a straight lane per bay.
"use strict";
const fs = require("fs"), path = require("path");
const root = path.resolve(__dirname, ".."), target = process.argv[2] && path.resolve(process.argv[2]);
const inRepo = target && !path.relative(root, target).startsWith("..") && !path.isAbsolute(path.relative(root, target));
if (!target || inRepo) {
  console.error("usage: node tools/make-bus-station-standin.js <folder outside the repo>");
  process.exit(2);
}

const plan = fs.readFileSync(path.join(root, "mod/SkiResortMod/Systems/SkiBusStationPlan.cs"), "utf8");
const bays = [...plan.matchAll(/new Bay\((-?[\d.]+)f, (-?[\d.]+)f, (-?[\d.]+)f\)/g)].map((m) => ({ x: +m[1], z: +m[2], heading: +m[3] }));
if (bays.length !== 4 || bays.some((b) => b.heading !== 270)) throw new Error("the bay table has changed: " + JSON.stringify(bays));

const CELLS = 5, HALF = CELLS * 4, IN_X = 17.2, OUT_X = -16.3, STREET_Z = HALF - 4, STOP_Z = HALF - 4;   // STOP_Z: the small stop stands at the street
const ROAD = "81c9e0309f4803a4a954aff614f9e944", CAR = "54aa39404a85cc74cbe22cea747b59c6", PAVEMENT = "cd18afa90fdd2ed499af3dabde90708e";

// nodes: 0 in from the street, 1..4 the side lane in at each bay, 5..8 the side lane out at each bay, 9 out to the street
const pieces = [];
const piece = (net, from, to, a, b) => pieces.push({ net, from, to, a, b });
bays.forEach((b, i) => {
  piece(ROAD, i, i + 1, [IN_X, i ? bays[i - 1].z : STREET_Z], [IN_X, b.z]);
  piece(CAR, i + 1, i + 5, [IN_X, b.z], [OUT_X, b.z]);
  piece(ROAD, i + 5, i ? i + 4 : 9, [OUT_X, b.z], [OUT_X, i ? bays[i - 1].z : STREET_Z]);
});

const round = (v) => +v.toFixed(3);
let id = 1000;
const types = new Set();
const typeOf = (n, name) => (types.has(n) ? String(n) : (types.add(n), JSON.stringify(n + "|" + name)));
const FLOAT3 = 16;   // defined earlier in the stop's file
const point = (a, b, t) => `{ "$type": ${FLOAT3}, "x": ${round(a[0] + (b[0] - a[0]) * t)}, "y": 0, "z": ${round(a[1] + (b[1] - a[1]) * t)} }`;
const subNet = (p) => `{
    "$id": ${id++},
    "$type": ${typeOf(102, "Game.Prefabs.ObjectSubNetInfo, Game")},
    "m_NetPrefab": $fstrref:"UnityGUID:${p.net}",
    "m_BezierCurve": {
        "$type": ${typeOf(103, "Colossal.Mathematics.Bezier4x3, Colossal.Mathematics")},
        "a": ${point(p.a, p.b, 0)},
        "b": ${point(p.a, p.b, 1 / 3)},
        "c": ${point(p.a, p.b, 2 / 3)},
        "d": ${point(p.a, p.b, 1)}
    },
    "m_NodeIndex": { "$type": ${typeOf(104, "Unity.Mathematics.int2, Unity.Mathematics")}, "x": ${p.from}, "y": ${p.to} },
    "m_ParentMesh": { "$type": 104, "x": -1, "y": -1 },
    "m_Upgrades": { "$id": ${id++}, "$type": ${typeOf(105, "Game.Prefabs.NetPieceRequirements[], Game")}, "$rlength": 0, "$rcontent": [
    ] }
}`;
const subNets = `,
{
    "$id": ${id++},
    "$type": ${typeOf(100, "Game.Prefabs.ObjectSubNets, Game")},
    "name": "ObjectSubNets",
    "active": true,
    "m_InvertWhen": 0,
    "m_SubNets": {
        "$id": ${id++},
        "$type": ${typeOf(101, "Game.Prefabs.ObjectSubNetInfo[], Game")},
        "$rlength": ${pieces.length},
        "$rcontent": [
${pieces.map(subNet).join(",\n")}
        ]
    }
}`;
const pavement = `,
{
    "$id": ${id++},
    "$type": 21,
    "m_AreaPrefab": $fstrref:"UnityGUID:${PAVEMENT}",
    "m_NodePositions": { "$id": ${id++}, "$type": 22, "$rlength": 4, "$rcontent": [
        ${[[-HALF, -HALF], [-HALF, HALF], [HALF, HALF], [HALF, -HALF]].map((n) => point(n, n, 0)).join(",\n        ")}
    ] },
    "m_ParentMeshes": { "$id": ${id++}, "$type": 23, "$plength": 4, "$pcontent": [ -1, -1, -1, -1 ] }
}`;

let text = fs.readFileSync(path.join(root, "gamedata-mirror/ImportedData/SkiBusDepot/SkiBusDepot.Prefab"), "utf8").replace(/\r\n/g, "\n");
function once(from, to) {
  const n = text.split(from).length - 1;
  if (n !== 1) throw new Error(n + " x " + from);
  text = text.replace(from, () => to);
}
// the stop's parts move to the street side of the larger lot, before the new parts come in
const at = text.indexOf('"$type": "13|Game.Prefabs.ObjectSubObjects, Game"');
if (at < 0) throw new Error("the stop's file has changed");
text = text.slice(0, at) + text.slice(at).replace(/("m_Position": \{\s*"\$type": (?:16|"16\|[^"]*"),\s*"x": -?[\d.]+,\s*"y": -?[\d.]+,\s*"z": )(-?[\d.]+)/g, (_, head, z) => head + round(+z + STOP_Z))
  .replace(/(\{ "\$type": 16, "x": -?[\d.]+, "y": -?[\d.]+, "z": )(-?[\d.]+)/g, (_, head, z) => head + round(+z + STOP_Z));
once('"name": "SkiBusDepot"', '"name": "SkiBusStation"');
once('"m_Upkeep": 2000', '"m_Upkeep": 6000');
once('"m_ConstructionCost": 60000', '"m_ConstructionCost": 100000');
once('"m_LotWidth": 2', '"m_LotWidth": ' + CELLS);
once('"m_LotDepth": 1', '"m_LotDepth": ' + CELLS);
once('"$rlength": 10,', '"$rlength": 11,');
once('"$type": "20|Game.Prefabs.ObjectSubAreaInfo[], Game",\n                    "$rlength": 1,', '"$type": "20|Game.Prefabs.ObjectSubAreaInfo[], Game",\n                    "$rlength": 2,');
const areasEnd = "\n                    ]\n                }\n            }\n        ]\n    },\n    \"m_Meshes\"";
once(areasEnd, pavement + "\n                    ]\n                }\n            }" + subNets + "\n        ]\n    },\n    \"m_Meshes\"");

const ids = [...text.matchAll(/"\$id": (\d+)/g)].map((m) => m[1]);
if (new Set(ids).size !== ids.length) throw new Error("an $id is there twice");
JSON.parse(text.replace(/\$fstrref:/g, ""));   // else it throws
const folder = path.join(target, "SkiBusStation");
fs.mkdirSync(folder, { recursive: true });
fs.writeFileSync(path.join(folder, "SkiBusStation.Prefab"), text);
fs.writeFileSync(path.join(folder, "SkiBusStation.Prefab.cid"), "b05e57a7105d4000a000000000005a1d");
console.log("stand-in: " + pieces.length + " lane pieces, " + path.join(folder, "SkiBusStation.Prefab"));
