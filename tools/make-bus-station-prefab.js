#!/usr/bin/env node
/*
 * The Ski Bus Station (SkiBusStation) after the import of its model and of its digits, with the game closed (all rights reserved, see LICENSE).
 *   node tools/make-bus-station-prefab.js                     checks the import and says what it would write, changes nothing
 *   ... --write                                               writes it. Old files go to --back <folder> (default: under CS2-mods-aside)
 *   ... --no-walk-path                                        leaves out the path of the game under the red walk (the 12 lanes stay as they are)
 *   ... --draft <folder outside the repo>                     before the import: the building alone, with the small stop's model in its place
 * Writes the building, its ground (own object: plowed lot, snow on the roofs), light and levels of the meshes, 20 digits, two menu pictures.
 * Places come from assets/blender/ski_bus_station.data.json. --data <ImportedData> and --imports <manifests> take other places.
 */
"use strict";
const fs = require("fs");
const os = require("os");
const path = require("path");
const crypto = require("crypto");
const { execFileSync } = require("child_process");
const { meshCull } = require("./check-tile-cull");

const die = (m) => { console.error("\nSTOP  " + m + "\nThe library was not changed."); process.exit(1); };
const { open, close, components, setComponents, num, bound } = require("./prefab-text")(die);

const repo = path.resolve(__dirname, "..");
const opt = {};
const argv = process.argv.slice(2);
for (let i = 0; i < argv.length; i++) {
    if (argv[i] === "--write") opt.write = true;
    else if (argv[i] === "--no-walk-path") opt.noWalk = true;
    else if (["--data", "--back", "--imports", "--draft"].includes(argv[i]) && argv[i + 1]) opt[argv[i].slice(2)] = argv[++i];
    else die("unknown argument " + argv[i]);
}
const LIB = "c030ee3ff256df91";
const mirror = path.join(repo, "gamedata-mirror", "ImportedData");
const data = opt.draft ? mirror : path.resolve(opt.data || path.join(os.homedir(), "AppData", "LocalLow", "Colossal Order", "Cities Skylines II", "ImportedData"));
const back = path.resolve(opt.back || path.join(os.homedir(), "Documents", "CS2-mods-aside", "r430-backup"));
const imports = path.resolve(opt.imports || path.join(repo, "assets", "import"));
const icons = path.join(__dirname, "r430-icons");
if (!fs.existsSync(path.join(data, LIB))) die(`no ${LIB} in ${data}`);
if (opt.write && /Cities Skylines II/i.test(fs.realpathSync(data)) && /Cities2\.exe/i.test(execFileSync("tasklist", ["/FI", "IMAGENAME eq Cities2.exe"], { encoding: "utf8" })))
    die("Cities2 runs. Close the game first.");

// ---- numbers ------------------------------------------------------------------------------------------------------------------------
const NAME = "SkiBusStation", MODEL = "SkiBusStationA", GROUND = "SkiBusStationGround", GROUND_MODEL = "SkiBusStationGroundA", DIGITS = "C";
const NUMBERS = { m_Upkeep: 6000, m_ConstructionCost: 100000, m_Priority: 16 };          // the rest stays as in the small stop
const CELLS = 5, HALF = CELLS * 4, IN_X = 17.2, OUT_X = -16.3, STREET_Z = HALF - 4;       // the lanes of the block model, seen to work in the game
const ID = "b05e57a7105d4000a000000000005a1d";                                            // the block model's: a test city keeps its station
const CULL = { T6: 300, T7: 80 };                                                         // meters at which a digit goes away
const NET = { road: "81c9e0309f4803a4a954aff614f9e944", car: "54aa39404a85cc74cbe22cea747b59c6", walk: "934ebd9cc66c40041bc631f0c53821d0" };
const AREA = { asphalt: "cd18afa90fdd2ed499af3dabde90708e", stand: "eb0c6cfabb61428468ef54336829d021" };
const MARK = { spawn: "c30226ded1fc8d64abee5d0bd2554bc4", access: "d69b0d6310cb4f5469934fd93238e54b" };
// Light purpose 34 is on day and night at one value. At 1 the red letters are 16 times as bright as white and look yellow in the game
const LIGHT = { model: 0.1, digits: 0.12 };

const plan = JSON.parse(fs.readFileSync(path.join(repo, "assets", "blender", "ski_bus_station.data.json"), "utf8"));
if (plan.lot.join() !== `${CELLS},${CELLS}`) die(`the model's lot is ${plan.lot}`);
if (!(plan.flush > 0.031 && plan.flush < 0.1)) die(`the asphalt stands ${plan.flush} m over the lot`);
const LANE_Y = plan.flush;                             // wheels stand on the asphalt slab of the ground object. The game adds this y to the lot's height
const bays = [6.6, -0.6, -7.8, -15].map((z) => ({ x: -0.95, z }));
const rules = path.join(repo, "mod", "SkiResortMod", "Systems", "SkiBusStationPlan.cs");
if (fs.existsSync(rules)) {
    const got = [...fs.readFileSync(rules, "utf8").matchAll(/new Bay\((-?[\d.]+)f, (-?[\d.]+)f, (-?[\d.]+)f\)/g)].map((m) => m.slice(1, 4).map(Number));
    if (JSON.stringify(got) !== JSON.stringify(bays.map((b) => [b.x, b.z, 270]))) die("the bays of SkiBusStationPlan.cs differ from this script: " + JSON.stringify(got));
}

// ---- text in the game's form. A string that starts with $ is written as it is ----------------------------------------------------------
const M = "Unity.Mathematics.", F3 = `${M}float3, Unity.Mathematics`;
const r3 = (v) => { const n = +v.toFixed(4); return Object.is(n, -0) ? 0 : n; };
const ref = (id) => id.startsWith("CID:") ? `$fstrref:"${id}"` : `$fstrref:"UnityGUID:${id}"`;
const v3 = (p) => ({ $type: "@" + F3, x: r3(p[0]), y: r3(p[1]), z: r3(p[2]) });
const turn = (deg) => ({ $type: `@${M}quaternion, Unity.Mathematics`, value: { $type: `@${M}float4, Unity.Mathematics`, x: 0, y: +Math.sin(deg * Math.PI / 360).toFixed(7), z: 0, w: +Math.cos(deg * Math.PI / 360).toFixed(7) } });
const int2 = (x, y) => ({ $type: `@${M}int2, Unity.Mathematics`, x, y });
const row = (type, o) => ({ $id: 0, $type: `@Game.Prefabs.${type}, Game`, ...o });
const list = (type, items) => ({ $id: 0, $type: "@" + type, $rlength: items.length, $rcontent: items });
const ints = (items) => ({ $id: 0, $type: "@System.Int32[], mscorlib", $plength: items.length, $pcontent: items });
const curve = (a, b) => {
    const at = (t) => v3([0, 1, 2].map((i) => a[i] + (b[i] - a[i]) * t));
    return { $type: "@Colossal.Mathematics.Bezier4x3, Colossal.Mathematics", a: at(0), b: at(1 / 3), c: at(2 / 3), d: at(1) };
};
function text(v, pad) {
    if (typeof v === "string" && v.startsWith("$")) return v;
    if (v === null || typeof v !== "object") return JSON.stringify(v);
    const deep = pad + "    ", arr = Array.isArray(v), items = arr ? v.map((x) => deep + text(x, deep)) : Object.entries(v).map(([k, x]) => `${deep}"${k}": ${text(x, deep)}`);
    return items.length ? `${arr ? "[" : "{"}\n${items.join(",\n")}\n${pad}${arr ? "]" : "}"}` : `[\n${pad}]`;
}
const block = (type, o) => " ".repeat(12) + text(row(type, { name: type, active: true, ...o }), " ".repeat(12));

// ---- the parts of the building ----------------------------------------------------------------------------------------------------------
function subObjects() {
    const out = [], add = (id, p, yaw) => out.push(row("ObjectSubObjectInfo", { m_Object: ref(id), m_Position: v3(p), m_Rotation: turn(yaw), m_ParentMesh: p[1] > 0 ? 0 : -1, m_GroupIndex: 0, m_Probability: 100 }));
    add("CID:" + fixedId(GROUND), [0, 0, 0], 0);
    out[0].m_ParentMesh = 0;                           // fixed to the building, not to the terrain
    for (const o of plan.objects) add(o.ref, o.at, o.yaw);
    for (const p of plan.spawn) add(MARK.spawn, p, 0);
    for (const p of plan.access) add(MARK.access, p, 0);
    return block("ObjectSubObjects", { m_SubObjects: list("Game.Prefabs.ObjectSubObjectInfo[], Game", out) });
}
function subAreas() {
    const area = (id, pts, mesh) => {
        const twice = pts.reduce((s, p, i) => { const q = pts[(i + 1) % pts.length]; return s + p[0] * q[2] - q[0] * p[2]; }, 0);
        if (twice >= 0) die("an area runs the other way around than the areas of the game");
        return row("ObjectSubAreaInfo", { m_AreaPrefab: ref(id), m_NodePositions: list(`${M}float3[], Unity.Mathematics`, pts.map(v3)), m_ParentMeshes: ints(mesh ? pts.map(() => 0) : []) });
    };
    return block("ObjectSubAreas", { m_SubAreas: list("Game.Prefabs.ObjectSubAreaInfo[], Game", [...plan.stand.map((p) => area(AREA.stand, p, true)), area(AREA.asphalt, plan.asphalt, false)]) });
}
/** Nodes: 0 in from the street, 1..4 the lane in at each bay, 5..8 the lane out at each bay, 9 out to the street, 10.. the red walk. */
function subNets() {
    const out = [], add = (net, a, b, p, q) => out.push(row("ObjectSubNetInfo", { m_NetPrefab: ref(net), m_BezierCurve: curve(p, q), m_NodeIndex: int2(a, b), m_ParentMesh: int2(-1, -1), m_Upgrades: list("Game.Prefabs.NetPieceRequirements[], Game", []) }));
    bays.forEach((b, i) => {
        const near = i ? bays[i - 1].z : STREET_Z;
        add(NET.road, i, i + 1, [IN_X, LANE_Y, near], [IN_X, LANE_Y, b.z]);
        add(NET.car, i + 1, i + 5, [IN_X, LANE_Y, b.z], [OUT_X, LANE_Y, b.z]);
        add(NET.road, i + 5, i ? i + 4 : 9, [OUT_X, LANE_Y, b.z], [OUT_X, LANE_Y, near]);
    });
    if (!opt.noWalk) for (let i = 0; i + 1 < plan.walk.length; i++) add(NET.walk, 10 + i, 11 + i, plan.walk[i], plan.walk[i + 1]);
    return block("ObjectSubNets", { m_InvertWhen: 0, m_SubNets: list("Game.Prefabs.ObjectSubNetInfo[], Game", out) });
}

// ---- the library ------------------------------------------------------------------------------------------------------------------------
const files = new Map();     // path in the library -> Buffer
const put = (rel, x) => files.set(rel, Buffer.isBuffer(x) ? x : Buffer.from(x, "utf8"));
const at = (rel) => path.join(data, rel);
const fixedId = (name) => crypto.createHash("md5").update("ski-r430:" + name + ".Prefab").digest("hex");
const cidOf = (file) => { const c = fs.readFileSync(file + ".cid", "utf8").trim(); if (!/^[0-9a-f]{32}$/.test(c)) die(`${file}.cid holds no id`); return c; };
const prefabs = [];
(function walk(d) {
    for (const e of fs.readdirSync(d, { withFileTypes: true })) e.isDirectory() ? walk(path.join(d, e.name)) : e.name.endsWith(".Prefab") && prefabs.push(path.join(d, e.name));
})(data);
function mesh(asset, lod = "") {
    const dir = at(path.join(LIB, asset)), re = new RegExp(`^${asset}${lod} Mesh_[0-9a-f]{32}\\.Prefab$`);
    const hits = fs.existsSync(dir) ? fs.readdirSync(dir).filter((f) => re.test(f)) : [];
    if (hits.length !== 1) die(`${asset}${lod}: ${hits.length} mesh prefabs, not 1 (${hits.length ? "imported twice" : "not imported"})`);
    const file = path.join(dir, hits[0]);
    return { file, rel: path.relative(data, file), cid: cidOf(file) };
}
const field = (t, name, value, what) => {
    const re = new RegExp(`("${name}": )[^,\\n]+`, "g"), n = (t.match(re) || []).length;
    if (n !== 1) die(`${what}: ${n} fields ${name}, not 1`);
    return t.replace(re, (_m, h) => h + value);
};
function rename(t, from, to) {
    const line = `\n    "name": "${from}",`;
    if (t.split(line).length !== 2) die(`${from}: its name is not where it was`);
    return t.replace(line, () => `\n    "name": "${to}",`);
}
function newPrefab(name, body, id) {
    const own = path.join(name, name + ".Prefab"), now = close({ file: own, text: body, crlf: false });
    for (const f of prefabs) {
        const rel = path.relative(data, f);
        if (rel === own) { if (cidOf(f) !== id) die(`${own} is there with another id`); continue; }
        if (path.basename(f).replace(/(_[0-9a-f]{32})?\.Prefab$/, "") === name) die(`the library has another prefab with the name ${name}: ${rel}. If the Editor made it, delete the file and its .cid`);
        if (cidOf(f) === id) die(`${rel} has the id of ${name}`);
    }
    JSON.parse(now.replace(/\$fstrref:/g, ""));       // else it throws
    const ids = [...now.matchAll(/"\$id": (\d+)/g)].map((m) => m[1]);
    if (new Set(ids).size !== ids.length) die(`${name}: an $id is there twice`);
    put(own, now);
    put(own + ".cid", id);
}
const known = ["LodProperties", "ColorProperties", "EmissiveProperties"];
const light = (value) => {                             // the light block of the small stop with our own value
    const e = components(open(mesh("SkiBusDepotB").file)).get("EmissiveProperties");
    if (!e || !/"purpose": 34,/.test(e) || !/"intensity": 1,/.test(e)) die("the small stop's light has changed");
    return field(e, "intensity", value, "SkiBusDepotB");
};

function building(meshId) {
    const p = open(at("SkiBusDepot/SkiBusDepot.Prefab")), c = components(p);
    const same = ["ServiceConsumption", "ServiceObject", "PlaceableObject", "CityServiceBuilding", "Park", "Attraction", "LeisureProvider", "UIObject"];
    const all = [...same, "ObjectSubObjects", "ObjectSubAreas"];
    if ([...c.keys()].join() !== all.join()) die(`the small stop has other parts now: ${[...c.keys()].join(", ")}`);
    const set = (k, f, v) => c.set(k, field(c.get(k), f, v, `SkiBusDepot ${k}`));
    set("ServiceConsumption", "m_Upkeep", NUMBERS.m_Upkeep);
    set("PlaceableObject", "m_ConstructionCost", NUMBERS.m_ConstructionCost);
    set("UIObject", "m_Priority", NUMBERS.m_Priority);
    const pic = path.join(icons, NAME + ".png");
    if (fs.existsSync(pic + ".cid")) set("UIObject", "m_Icon", `"assetdb://global/${cidOf(pic)}"`);
    else if (!opt.draft) die("missing " + pic);
    c.set("ObjectSubObjects", subObjects());
    c.set("ObjectSubAreas", subAreas());
    c.set("ObjectSubNets", subNets());
    // The game levels only the ground under the building's own mesh. The slab is an object of its own, so the whole lot is named here
    if (meshId) {
        const m = open(mesh(MODEL).file), v2 = (x, y) => ({ $type: `@${M}float2, Unity.Mathematics`, x: r3(x), y: r3(y) }), none = v2(0, 0);
        c.set("BuildingTerraformOverride", block("BuildingTerraformOverride", {
            m_LevelMinOffset: v2(-HALF - bound(m, "min", "x"), -HALF - bound(m, "min", "z")),
            m_LevelMaxOffset: v2(HALF - bound(m, "max", "x"), HALF - bound(m, "max", "z")),
            m_LevelFrontLeft: none, m_LevelFrontRight: none, m_LevelBackLeft: none, m_LevelBackRight: none,
            m_SmoothMinOffset: none, m_SmoothMaxOffset: none, m_HeightOffset: 0, m_AdditionalSmoothAreas: null, m_DontRaise: false, m_DontLower: false }));
    }
    setComponents(p, c);
    let t = rename(p.text, "SkiBusDepot", NAME);
    if (meshId) t = field(t, "m_Mesh", ref("CID:" + meshId), "SkiBusDepot");
    newPrefab(NAME, field(field(t, "m_LotWidth", CELLS, NAME), "m_LotDepth", CELLS, NAME), ID);
    console.log(`${NAME}: lot ${CELLS} x ${CELLS}, 12 lanes${opt.noWalk ? "" : `, ${plan.walk.length - 1} pieces of path under the red walk`}, ${plan.objects.length + 1} objects, ` +
        `${plan.spawn.length} places to wait, ${plan.access.length} ways in, ${plan.stand.length + 1} areas`);
}
/** The imported mesh of the station or of its ground, checked against its export. light = the glow of its emissive map, 0 = none. */
function model(MODEL, glow) {
    const man = JSON.parse(fs.readFileSync(path.join(imports, "buildings", "A", MODEL, MODEL + ".manifest.json"), "utf8")), glass = man.tris.glass || 0;
    const want = [man.tris.lod0 + glass, man.tris.lod1 + glass, man.tris.lod2];
    const levels = ["", "_LOD1", "_LOD2"].map((l) => mesh(MODEL, l));
    levels.forEach((m, k) => {
        const p = open(m.file), got = num(p.text, /"m_IndexCount": (\d+)/, "index count") / 3;
        if (got !== want[k]) die(`${MODEL} level ${k}: ${got} triangles, the export has ${want[k]}`);
        if (k && components(p).size) die(`${MODEL} level ${k}: has components, wanted none`);
    });
    const p = open(levels[0].file), c = components(p), b = man.bounds_game_m;
    for (const side of ["min", "max"]) ["x", "y", "z"].forEach((axis, i) => {
        const v = bound(p, side, axis);
        if (Math.abs(v - b[side][i]) > 0.01) die(`${MODEL}: ${side} ${axis} is ${v} m, the export has ${b[side][i]} m`);
    });
    for (const k of c.keys()) if (!known.includes(k)) die(`${MODEL}: the import made ${k}, this script does not know it`);
    const lods = (c.get("LodProperties") || "").match(/[0-9a-f]{32}/g) || [];
    // A middle level over half of the first one saves nothing (tools/lod-policy.json): the far level takes its place
    const lower = levels.slice(1), used = want[1] > 0.5 * want[0] ? lower.slice(1) : lower, ids = (list) => list.map((m) => m.cid).join();
    if (lods.join() !== ids(lower) && lods.join() !== ids(used)) die(`${MODEL}: the import did not list its two lower levels in order`);
    let lod = c.get("LodProperties");
    if (lods.join() !== ids(used)) {
        lod = lod.replace(new RegExp(`\\n *\\$fstrref:"CID:${lower[0].cid}",`), "").replace('"$rlength": 2', '"$rlength": 1');
        if ((lod.match(/[0-9a-f]{32}/g) || []).join() !== ids(used) || !lod.includes('"$rlength": 1')) die(`${MODEL}: could not take its middle level out`);
    }
    c.clear();                                         // no recolor: the control mask is black, as at the small stop
    if (glow) c.set("EmissiveProperties", light(glow));
    c.set("LodProperties", lod);
    setComponents(p, c);
    put(levels[0].rel, close(p));
    return levels[0].cid;
}
/**
 * The ground: a plain static object, so the game gives it a snow value of its own, and the code holds that one at zero. Its CollisionVolume is
 * smaller than the lot, else the game hides the whole slab when a road touches it, and nobody goes around it (ObjectUtils.GetCollisionGeometry).
 */
function ground(meshId) {
    const like = open(at("SkiNumTileT5N0/SkiNumTileT5N0.Prefab"));
    if (components(like).size) die("the trail sign's digit prefab has changed");
    setComponents(like, new Map([["CollisionVolume", block("CollisionVolume", { m_Size: v3([38, 0.1, 38]), m_Circular: false, m_PedestrianAvoidance: false, m_VehicleAvoidance: false, m_OccupyZone: false })]]));
    newPrefab(GROUND, field(rename(like.text, "SkiNumTileT5N0", GROUND), "m_Mesh", ref("CID:" + meshId), "SkiNumTileT5N0"), fixedId(GROUND));
    console.log(`${GROUND}: ${fixedId(GROUND)}, ${LANE_Y} m over the lot`);
}
function digits() {
    const like = open(at("SkiNumTileT5N0/SkiNumTileT5N0.Prefab"));
    const near = components(open(mesh("SkiNumTileT5N0B").file)).get("LodProperties");
    if (components(like).size || !/"\$rlength": 0,/.test(near)) die("the trail sign's digits have changed");
    const man = JSON.parse(fs.readFileSync(path.join(imports, "numtiles", DIGITS + ".manifest.json"), "utf8"));
    for (const cls of Object.keys(CULL)) for (let d = 0; d < 10; d++) {
        const name = `SkiNumTile${cls}N${d}`, m = mesh(name + DIGITS), p = open(m.file), c = components(p);
        const tris = (man.glyphs.find((g) => g.name === name + DIGITS) || {}).tris, got = num(p.text, /"m_IndexCount": (\d+)/, "index count") / 3;
        if (got !== tris) die(`${name}${DIGITS}: ${got} triangles, the export has ${tris}`);
        for (const k of c.keys()) if (!known.includes(k)) die(`${name}${DIGITS}: the import made ${k}, this script does not know it`);
        const bias = Math.round(20 * Math.log2(meshCull(fs.readFileSync(m.file, "utf8")).bias0Cull / CULL[cls])) / 20;
        c.clear();
        c.set("EmissiveProperties", light(LIGHT.digits));
        c.set("LodProperties", field(near, "m_Bias", bias, "SkiNumTileT5N0B"));
        setComponents(p, c);
        put(m.rel, close(p));
        newPrefab(name, field(rename(like.text, "SkiNumTileT5N0", name), "m_Mesh", ref("CID:" + m.cid), "SkiNumTileT5N0"), fixedId(name));
    }
    console.log(`digits: 20, the pylon's go away at ${CULL.T6} m, the screens' at ${CULL.T7} m`);
}
function pictures() {
    for (const n of [NAME, NAME + "Card"]) for (const e of [".png", ".png.cid"]) {
        const from = path.join(icons, n + e);
        if (!fs.existsSync(from)) die("missing " + from);
        put(path.join("SkiResortIcons", n + e), fs.readFileSync(from));
    }
}

// ---- the run ----------------------------------------------------------------------------------------------------------------------------
if (opt.draft) {
    const to = path.resolve(opt.draft), rel = path.relative(repo, to);
    if (!rel.startsWith("..") && !path.isAbsolute(rel)) die("--draft writes only outside the repo");
    building(null);
    for (const [f, b] of files) { fs.mkdirSync(path.dirname(path.join(to, f)), { recursive: true }); fs.writeFileSync(path.join(to, f), b); }
    console.log(`draft: ${path.join(to, NAME, NAME + ".Prefab")}`);
    process.exit(0);
}
console.log(`library ${data}`);
building(model(MODEL, LIGHT.model));
ground(model(GROUND_MODEL, 0));
digits();
pictures();
const changed = [...files].filter(([rel, b]) => !fs.existsSync(at(rel)) || !fs.readFileSync(at(rel)).equals(b));
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "r430-new-"));
for (const [rel, b] of changed) if (rel.endsWith(".Prefab") && !/SkiNumTileT\dN[1-9]/.test(rel)) {      // one digit of each kind stands for the ten
    const f = path.join(tmp, path.basename(rel));
    fs.writeFileSync(f, b);
    try { execFileSync("powershell", ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", path.join(repo, "tools", "validate_prefab.ps1"), "-Path", f], { encoding: "utf8", stdio: "pipe" }); }
    catch (e) { fs.rmSync(tmp, { recursive: true, force: true }); die(`${rel} does not pass validate_prefab.ps1\n${e.stdout || e.message}`); }
}
fs.rmSync(tmp, { recursive: true, force: true });
if (opt.write && changed.length) {
    if (fs.existsSync(back)) die(`${back} is there already: move it away or give another --back`);
    const made = [];
    fs.mkdirSync(back, { recursive: true });
    for (const [rel] of changed) if (fs.existsSync(at(rel))) {
        fs.mkdirSync(path.dirname(path.join(back, rel)), { recursive: true });
        fs.copyFileSync(at(rel), path.join(back, rel));
    } else made.push(rel);
    fs.writeFileSync(path.join(back, "new-files.txt"), made.join("\r\n") + "\r\n");
    for (const [rel, b] of changed) {
        fs.mkdirSync(path.dirname(at(rel)), { recursive: true });
        fs.writeFileSync(at(rel), b);
    }
    for (const [rel, b] of changed) if (!fs.readFileSync(at(rel)).equals(b)) { console.error(`\nSTOP  ${rel} was not written. Old files and the list of new ones: ${back}`); process.exit(1); }
    console.log(`old files and the list of the new ones: ${back}`);
}
for (const [rel] of changed) console.log(`${opt.write ? "written" : "to write"}  ${rel}`);
console.log(`make-bus-station-prefab: ${files.size} files checked, ${changed.length} ${opt.write ? "written" : "to write"}`);
