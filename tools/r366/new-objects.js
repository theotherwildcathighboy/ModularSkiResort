#!/usr/bin/env node
/*
 * The two new objects after their import, with the game closed (all rights reserved, see LICENSE).
 *   node tools/r366/new-objects.js [--only cannon,bend]     checks the import and says what it would write, changes nothing
 *   ... --write                                             writes it. Old files go to --back <folder> (default: under CS2-mods-aside)
 * SkiAvalancheCannon: a building like the patrol hut, on sloped ground. SkiGondolaMidBend: a plain object like the park box; its mesh takes
 * the colors and lamps of the gondola top station. Prefab ids are fixed. Every check runs before the first write, a second run changes nothing.
 * --data <ImportedData> and --imports <folder with the manifests> take other places than the game's and assets/import.
 */
"use strict";
const fs = require("fs");
const os = require("os");
const path = require("path");
const crypto = require("crypto");
const { execFileSync } = require("child_process");

const die = (m) => { console.error("\nSTOP  " + m + "\nThe library was not changed."); process.exit(1); };
const { open, close, components, setComponents, num, bound } = require("../prefab-text")(die);

const repo = path.resolve(__dirname, "..", "..");
const argv = process.argv.slice(2);
const opt = {};
for (let i = 0; i < argv.length; i++) {
    if (argv[i] === "--write") opt.write = true;
    else if (["--data", "--back", "--imports", "--only"].includes(argv[i]) && argv[i + 1]) opt[argv[i].slice(2)] = argv[++i];
    else die("unknown argument " + argv[i]);
}
const LIB = "c030ee3ff256df91";
const data = path.resolve(opt.data || path.join(os.homedir(), "AppData", "LocalLow", "Colossal Order", "Cities Skylines II", "ImportedData"));
const back = path.resolve(opt.back || path.join(os.homedir(), "Documents", "CS2-mods-aside", "r366-backup-new"));
const imports = path.resolve(opt.imports || path.join(repo, "assets", "import"));
if (!fs.existsSync(path.join(data, LIB))) die(`no ${LIB} in ${data}`);
if (opt.write && /Cities Skylines II/i.test(fs.realpathSync(data)) && /Cities2\.exe/i.test(execFileSync("tasklist", ["/FI", "IMAGENAME eq Cities2.exe"], { encoding: "utf8" })))
    die("Cities2 runs. Close the game first.");

// ---- numbers. The code reads the same ones: AvalancheCannonRules ----------------------------------------------------------------
const CANNON = { cost: 25000, xp: 50, priority: 18, lot: 1 };
const LAMP = { purpose: 34, intensity: 0.6 };    // 34 = lit whenever the object has power; 72 needs a building
const MUZZLE_CODE = path.join(repo, "mod", "SkiResortMod", "Systems", "AvalancheCannonRules.cs");

const out = new Map();     // path in the library -> Buffer
const put = (rel, x) => out.set(rel, Buffer.isBuffer(x) ? x : Buffer.from(x, "utf8"));
const at = (rel) => path.join(data, rel);
const near = (a, b, by = 0.002) => Math.abs(a - b) <= by;
const fixedId = (name) => crypto.createHash("md5").update("ski-r366:" + name + ".Prefab").digest("hex");
const cidOf = (file) => { const c = fs.readFileSync(file + ".cid", "utf8").trim(); if (!/^[0-9a-f]{32}$/.test(c)) die(`${file}.cid holds no id`); return c; };
const prefabs = [];
(function walk(d) {
    for (const e of fs.readdirSync(d, { withFileTypes: true })) e.isDirectory() ? walk(path.join(d, e.name)) : e.name.endsWith(".Prefab") && prefabs.push(path.join(d, e.name));
})(data);

function mesh(asset, lod = "") {
    const dir = path.join(data, LIB, asset), re = new RegExp(`^${asset}${lod} Mesh_[0-9a-f]{32}\\.Prefab$`);
    const hits = fs.existsSync(dir) ? fs.readdirSync(dir).filter((f) => re.test(f)) : [];
    if (hits.length !== 1) die(`${asset}${lod}: ${hits.length} mesh prefabs, not 1 (${hits.length ? "imported twice" : "not imported"})`);
    const file = path.join(dir, hits[0]);
    return { file, rel: path.relative(data, file), cid: cidOf(file) };
}
/** The mesh prefab that an object of the library shows. */
function shownBy(object) {
    const file = at(path.join(object, object + ".Prefab"));
    if (!fs.existsSync(file)) die(`${object} is not in the library`);
    const ids = [...fs.readFileSync(file, "utf8").matchAll(/"m_Mesh": \$fstrref:"CID:([0-9a-f]{32})"/g)].map((m) => m[1]);
    const hits = prefabs.filter((f) => ids.includes(cidOf(f)));
    if (ids.length !== 1 || hits.length !== 1) die(`${object}: ${ids.length} mesh rows, ${hits.length} mesh prefabs, not 1`);
    return hits[0];
}
/** A .Surface: its first 28 bytes, the slot names in order, the rest behind the slots (the shader keywords). */
function surface(asset) {
    const re = new RegExp(`^${asset}_[0-9a-f]{32}\\.Surface$`), hits = fs.readdirSync(path.join(data, LIB)).filter((f) => re.test(f));
    if (hits.length !== 1) die(`${asset}: ${hits.length} surfaces, not 1`);
    const b = fs.readFileSync(path.join(data, LIB, hits[0])), n = b.readUInt32LE(28), slots = [];
    let p = 32;
    for (let i = 0; i < n; i++) { const len = b[p]; slots.push(b.toString("latin1", p + 1, p + 1 + len)); p += 1 + len + 1 + 16; }
    if (p > b.length) die(`${hits[0]}: not the format this script knows`);
    return { head: b.toString("hex", 0, 28), slots, tail: b.toString("hex", p) };
}
function sameSurface(asset, like, slots) {
    const a = surface(asset), b = surface(like);
    if (a.head !== b.head || a.tail !== b.tail) die(`${asset}: its surface has other settings than ${like}`);
    if (a.slots.join() !== slots.join()) die(`${asset}: surface slots ${a.slots.join(" ")}, wanted ${slots.join(" ")}`);
}
/** The three levels of an import against its manifest. Returns the open LOD0 prefab, its components and the manifest. */
function imported(asset, folder) {
    const file = path.join(imports, folder, asset, asset + ".manifest.json");
    if (!fs.existsSync(file)) die(`${asset}: no manifest at ${file}`);
    const man = JSON.parse(fs.readFileSync(file, "utf8")), levels = ["", "_LOD1", "_LOD2"].map((l) => mesh(asset, l));
    levels.forEach((m, k) => {
        const p = open(m.file), got = num(p.text, /"m_IndexCount": (\d+)/, "index count") / 3;
        if (got !== man.tris[k]) die(`${asset} level ${k}: ${got} triangles, the export has ${man.tris[k]}`);
        if (num(p.text, /"m_MeshCount": (\d+)/, "mesh count") !== 1) die(`${asset} level ${k}: more than one surface`);
        if (k && components(p).size) die(`${asset} level ${k}: has components ${[...components(p).keys()].join(", ")}, wanted none`);
    });
    const p = open(levels[0].file), c = components(p);
    for (const side of ["min", "max"]) ["x", "y", "z"].forEach((axis, i) => {
        const v = bound(p, side, axis), w = man.bounds_game_m[side][i];
        if (!near(v, w)) die(`${asset}: ${side} ${axis} is ${v} m, the export has ${w} m`);
    });
    const lods = (c.get("LodProperties") || "").match(/[0-9a-f]{32}/g) || [];
    if (lods.join() !== levels.slice(1).map((m) => m.cid).join()) die(`${asset}: the import did not list its two lower levels in order`);
    for (const k of c.keys()) if (!["LodProperties", "ColorProperties", "EmissiveProperties", "BaseProperties"].includes(k)) die(`${asset}: the import made ${k}, this script does not know it`);
    return { p, c, man, ...levels[0] };
}
function newPrefab(name, text) {
    const id = fixedId(name), own = path.join(name, name + ".Prefab");
    for (const f of prefabs) {
        const rel = path.relative(data, f);
        if (rel === own) { if (cidOf(f) !== id) die(`${own} is there with another id`); continue; }
        if (path.basename(f).replace(/(_[0-9a-f]{32})?\.Prefab$/, "") === name) die(`the library has another prefab with the name ${name}: ${rel}. If the Editor made it, delete the file and its .cid`);
        if (cidOf(f) === id) die(`${rel} has the id of ${name}`);
    }
    if (!text.includes(`\n    "name": "${name}",`)) die(`${name}: the name was not set`);
    const now = close({ file: own, text, crlf: false });
    if (fs.existsSync(at(own)) && fs.readFileSync(at(own), "utf8") !== now) die(`${own} is there with other content`);
    put(own, now);
    put(own + ".cid", id);
}
function once(text, from, to, what) {
    if (text.split(from).length !== 2) die(`${what}: ${text.split(from).length - 1} places for ${String(from).trim()}, not 1`);
    return text.replace(from, () => to);
}
const field = (text, name, value, what) => {
    const re = new RegExp(`("${name}": )[^,\\n]+`, "g"), n = (text.match(re) || []).length;
    if (n !== 1) die(`${what}: ${n} fields ${name}, not 1`);
    return text.replace(re, (_m, h) => h + value);
};
const meshRow = (text, cid, what) => field(text, "m_Mesh", `$fstrref:"CID:${cid}"`, what);

// ---- the cannon -----------------------------------------------------------------------------------------------------------------
const BASE = `            {
                "$id": 900,
                "$type": "@Game.Prefabs.BaseProperties, Game",
                "name": "BaseProperties",
                "active": true,
                "m_BaseType": null,
                "m_UseMinBounds": false
            }`;
function cannon() {
    const name = "SkiAvalancheCannon", m = imported(name, "buildings/A");
    sameSurface(name, "SkiPumpHouseIndustrialA", ["_BaseColorMap", "_ControlMask", "_MaskMap", "_NormalMap"]);
    const code = fs.readFileSync(MUZZLE_CODE, "utf8"), mz = code.match(/MuzzleLocal = new float3\(([-\d.]+)f, ([-\d.]+)f, ([-\d.]+)f\)/), cost = code.match(/const int BuildCost = (\d+);/);
    if (!mz || !m.man.muzzle_game.position.every((v, i) => near(v, +mz[i + 1]))) die(`${name}: the muzzle of the model is at ${m.man.muzzle_game.position}, the code has ${mz && mz.slice(1, 4)}`);
    if (!cost || +cost[1] !== CANNON.cost) die(`${name}: the code has the build cost ${cost && cost[1]}, this script ${CANNON.cost}`);

    // the pump house has the block with one color set and no freedom: only the numbers change
    const like = components(open(mesh("SkiPumpHouseIndustrialA").file)).get("ColorProperties");
    let i = 0;
    const tint = ["R", "G", "B"].flatMap((k) => [m.man.tint[k]]);
    const colors = like.replace(/("\$type": "@UnityEngine\.Color, UnityEngine\.CoreModule",\s*)[-\d.eE]+(,\s*)[-\d.eE]+(,\s*)[-\d.eE]+(,\s*)1(?=\s)/g,
        (_m, h, a, b, c) => { const t = tint[i++] || []; return h + t[0] + a + t[1] + b + t[2] + c + 1; });
    if (i !== 3 || (like.match(/m_VariationGroup/g) || []).length !== 1) die(`${name}: the color block of the pump house has another form`);
    m.c.set("BaseProperties", BASE);
    m.c.set("ColorProperties", colors);
    setComponents(m.p, m.c);
    put(m.rel, close(m.p));

    const hut = open(at("SkiPatrolHut/SkiPatrolHut.Prefab")), c = components(hut), W = ["ServiceConsumption", "ServiceObject", "PlaceableObject", "CityServiceBuilding", "UIObject", "BuildingTerraformOverride"];
    for (const k of c.keys()) if (!W.includes(k) && !["Park", "Attraction", "ObjectSubObjects"].includes(k)) die(`SkiPatrolHut has ${k}, this script does not know it`);
    for (const k of W) if (!c.has(k)) die(`SkiPatrolHut has no ${k}`);
    for (const k of ["Park", "Attraction", "ObjectSubObjects"]) c.delete(k);
    const set = (k, f, v) => c.set(k, field(c.get(k), f, v, `SkiPatrolHut ${k}`));
    for (const f of ["m_Upkeep", "m_ElectricityConsumption", "m_WaterConsumption", "m_GarbageAccumulation", "m_TelecomNeed"]) set("ServiceConsumption", f, 0);
    set("PlaceableObject", "m_ConstructionCost", CANNON.cost);
    set("PlaceableObject", "m_XPReward", CANNON.xp);
    set("UIObject", "m_Priority", CANNON.priority);
    for (const n of [name, name + "Card"]) for (const e of [".png", ".png.cid"]) {
        const from = path.join(__dirname, "icons", n + e), rel = path.join("SkiResortIcons", n + e);
        if (!fs.existsSync(from)) die("missing " + from);
        put(rel, fs.readFileSync(from));
    }
    set("UIObject", "m_Icon", `"assetdb://global/${cidOf(path.join(__dirname, "icons", name + ".png"))}"`);
    if (!/"m_Upkeeps": \{[^}]*"\$rlength": 0,/.test(c.get("CityServiceBuilding"))) die("SkiPatrolHut: its upkeep list is not empty");
    if (!/"m_DontRaise": true,\s+"m_DontLower": true/.test(c.get("BuildingTerraformOverride"))) die("SkiPatrolHut no longer stands on sloped ground");
    setComponents(hut, c);
    let t = once(hut.text, '\n    "name": "SkiPatrolHut",', `\n    "name": "${name}",`, "SkiPatrolHut");
    t = meshRow(t, m.cid, "SkiPatrolHut");
    t = field(field(t, "m_LotWidth", CANNON.lot, "SkiPatrolHut"), "m_LotDepth", CANNON.lot, "SkiPatrolHut");
    newPrefab(name, t);
    console.log(`${name}: building, ${CANNON.cost} to build, no upkeep, ${CANNON.xp} XP, menu place ${CANNON.priority}, mesh with 3 colors and no foundation of the game`);
}

// ---- the bend of the angled mid station -----------------------------------------------------------------------------------------
function bend() {
    const name = "SkiGondolaMidBend", m = imported(name, "props/A");
    const from = shownBy("SkiGondolaTopStationBuilding"), station = path.basename(from).split(" Mesh_")[0], s = components(open(from));
    for (const k of ["ColorProperties", "EmissiveProperties"]) if (!s.has(k)) die(`${station} has no ${k}: run after-import.js with the gondola first`);
    sameSurface(name, station, ["_BaseColorMap", "_ControlMask", "_EmissiveColorMap", "_MaskMap", "_NormalMap"]);
    if ((s.get("ColorProperties").match(/m_VariationGroup/g) || []).length !== 1) die(`${station}: more than one color set`);
    const lamps = field(field(s.get("EmissiveProperties"), "purpose", LAMP.purpose, station), "intensity", LAMP.intensity, station);
    m.c.set("ColorProperties", s.get("ColorProperties"));
    m.c.set("EmissiveProperties", lamps);
    setComponents(m.p, m.c);
    put(m.rel, close(m.p));

    const box = open(at("SkiParkBox/SkiParkBox.Prefab"));
    if (components(box).size) die("SkiParkBox has components now, the bend must have none");
    if (!box.text.includes('"$type": "@Game.Prefabs.StaticObjectPrefab, Game"')) die("SkiParkBox is no plain object");
    newPrefab(name, meshRow(once(box.text, '\n    "name": "SkiParkBox",', `\n    "name": "${name}",`, "SkiParkBox"), m.cid, "SkiParkBox"));
    console.log(`${name}: plain object, mesh with the colors of ${station}, lamps ${LAMP.purpose} at ${LAMP.intensity}`);
}

// ---- checks of the finished text, then the files ----------------------------------------------------------------------------------
const TODO = { cannon, bend };
const picked = (opt.only || "cannon,bend").split(",");
for (const k of picked) if (!TODO[k]) die(`--only ${k}: not one of ${Object.keys(TODO).join(", ")}`);
console.log(`library ${data}`);
for (const k of picked) TODO[k]();
const changed = [...out].filter(([rel, b]) => !fs.existsSync(at(rel)) || !fs.readFileSync(at(rel)).equals(b));
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "r366-new-"));
for (const [rel, b] of out) if (rel.endsWith(".Prefab")) {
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
console.log(`new-objects: ${out.size} files checked, ${changed.length} ${opt.write ? "written" : "to write"}`);
