#!/usr/bin/env node
/*
 * Prefab work after the T-bar import (all rights reserved, see LICENSE). New prefabs copy the fixed-grip ones, with fixed ids.
 *   node tools/r341/surgery.js --data <ImportedData> [--stage meshes,net] [--write --backup <folder>]     default: dry run
 * meshes: compares the 9 imported assets with their manifests, then sets colors, level root bones and the tower's lower bound.
 * net: line, piece, section, rope lane, tower placeholder with 5 members, hanger, stick, 2 stations, their icons (tools/r341/icons).
 * Nothing is written when a check fails: shipped names, types and ids, double ids, parse, type table, $rlength, $id, CIDs. Exit 0 / 1.
 */
"use strict";
const fs = require("fs");
const path = require("path");
const crypto = require("crypto");
const { execFileSync } = require("child_process");

const argv = process.argv.slice(2);
const opt = { stage: "meshes,net" };
for (let i = 0; i < argv.length; i++) {
    if (argv[i] === "--write") opt.write = true;
    else if (["--data", "--stage", "--backup"].includes(argv[i])) opt[argv[i].slice(2)] = argv[++i];
    else die("unknown argument " + argv[i]);
}
function die(m) { console.error("r341 surgery: " + m); process.exit(1); }
const STAGES = ["meshes", "net"];
const stages = opt.stage.split(",");
for (const s of stages) if (!STAGES.includes(s)) die(`unknown stage ${s} (${STAGES.join(", ")})`);
const LIB = "c030ee3ff256df91";
if (!opt.data || !fs.existsSync(path.join(opt.data, LIB))) die(`--data must name an ImportedData folder that holds ${LIB}`);
if (opt.write && !opt.backup) die("--write needs --backup <folder>");
// a copy elsewhere is not read by a running game
if (opt.write && /Cities Skylines II/i.test(fs.realpathSync(opt.data)) && /Cities2\.exe/i.test(execFileSync("tasklist", ["/FI", "IMAGENAME eq Cities2.exe"], { encoding: "utf8" })))
    die("Cities2 runs. Close the game first.");

const repo = path.resolve(__dirname, "..", "..");
const at = (...p) => path.join(opt.data, ...p);
const read = (rel) => fs.readFileSync(at(rel), "utf8");
const fixedId = (name) => crypto.createHash("md5").update("ski-r341:" + name).digest("hex");
const out = new Map();     // rel -> Buffer: what the stages want on disk
const notes = [];
const put = (rel, data) => out.set(rel, Buffer.isBuffer(data) ? data : Buffer.from(data, "utf8"));
const cidOf = (rel) => (out.has(rel + ".cid") ? out.get(rel + ".cid").toString() : read(rel + ".cid")).trim();

// ---- numbers (meters). The code reads the same ones: SkiCatalog, LiftTowerPlanConstants ----------------------------------------
const HALF_GAUGE = 1.5;
const HANGING = 0.01;                 // line and rope lane, equal
const SEAT = 0.2326;                  // rope axis over the wheel axle
const REST_REACH = 2.60;              // rope to crossbar at rest
const GRIP_PIVOT_Y = 2.58;            // on the hanger, rides the rope
const BAR_PIVOT_Y = 0.028;            // on the stick, the crossbar axis
const SPACING = 10.9;                 // rides about 15 m apart: the game places fewer per span than span / spacing
const LINE = { maxSpan: 50, slope: 0.6, elevationMax: 1 };
const PIECE = { cost: 30, elevationCost: 3, upkeep: 1.5, min: 1, max: 5.1 };
// rope = rope height, axle of a hold-down head = its support member's (rope - SEAT)
const TOWERS = { SkiTBarTower41A: { rope: 4.1 }, SkiTBarTower44A: { rope: 4.4 }, SkiTBarTower48A: { rope: 4.8 },
    SkiTBarTower41HoldA: { rope: 4.1 }, SkiTBarTower44HoldA: { rope: 4.4 } };
const FIRST = "SkiTBarTower41A";
const LAMP = "cfc12fde01d9da24b86ddedd657eaae1";     // vanilla wall lamp
// The lot is 16 x 16 m: the stub tip lies near the rope anchor, so the first tower can stand 15 to 20 m from the station.
const LOT_DEPTH = 2, STUB_Z = [-5, -6, -7, -8];
// The cut window of a pad: x from, x to, z from, z to. Around it the game draws a soft edge 8 m wide, and nothing past 8 m from the lot. Both
// stations only cut. The base: its lot, so that the rope can follow the bank on the line side. The top: 1 m around its mesh at the sides and
// uphill, because the bank behind it grows with every meter. On the line side it goes on for steep hills (StationAlign.LevelPlane).
const LOT = 8, BASE_CUT = [-LOT, LOT, -LOT, LOT], TOP_CUT = [-6.5, 6.5, -20, 5.5];
// The power pole with its wires and the gray box stand behind the hut, in the rear corner of the lot. In the donor they stand at the front
// on the other side, so they turn half around the wheel. The low-voltage stub goes there too, its outer end stays the one toward the line side.
const POLE = "3880b17eed0efbd448e640f6353a7f7b", BOX = "12633b57802d4a84a8e8c08bbef9091d", SERVICE_ROT = [0, -0.7071068, 0, 0.7071068];
const LV_STUB = { from: [[5.7, 0, 4.5], [5.7, 0, 1.5]], x: -5.7, z: [-4.5, -5.5, -6.5, -7.5] };
const STATIONS = {
    SkiTBarBaseStationBuilding: { from: "SkiBaseStationBuilding", mesh: "SkiTBarBaseA", oldMesh: "SkiLiftBaseStationT", cost: [60000, 30000], upkeep: [3000, 1500], power: [1500, 700],
        ropeZ: -3.26, lamp: [-4.46, 2.36, -2.31], lampRot: [0, 1, 0, 0], cut: BASE_CUT, service: true },
    SkiTBarTopStationBuilding: { from: "SkiTopStationBuilding", mesh: "SkiTBarTopA", oldMesh: "SkiLiftTopStationU", cost: [30000, 15000], upkeep: [1000, 500], power: [0, 0],
        ropeZ: -2.28, lamp: [-4.13, 2.36, -0.17], lampRot: [0, 0, 0, 1], cut: TOP_CUT },
};
const STATION_ROPE_Y = 3.4;
const ASSETS = { SkiTBarHangerA: "chairs/O", SkiTBarStickA: "chairs/O", SkiTBarTower41A: "towers/P", SkiTBarTower44A: "towers/P", SkiTBarTower48A: "towers/P",
    SkiTBarTower41HoldA: "towers/P", SkiTBarTower44HoldA: "towers/P", SkiTBarBaseA: "stations/tbar/A", SkiTBarTopA: "stations/tbar/A" };

// ---- prefab text: type numbers resolved to names while editing, numbered again at the end ------------------------------------
function open(rel) {
    const raw = read(rel);
    if (raw.charCodeAt(0) === 0xfeff) die(rel + " has a BOM");
    const names = {};
    for (const m of raw.matchAll(/"\$type": "(\d+)\|([^"]+)"/g)) names[m[1]] = m[2];
    const t = raw.replace(/\r\n/g, "\n").replace(/"\$type": (?:"\d+\|([^"]+)"|(\d+))/g, (m, full, n) => {
        const name = full || names[n];
        if (!name) die(`${rel}: type ${n} is not declared`);
        return `"$type": "@${name}"`;
    });
    return { text: t, crlf: raw.includes("\r\n") };
}
function close(text, crlf) {
    const ids = new Map();
    const t = text.replace(/"\$type": "@([^"]+)"/g, (m, name) => {
        if (ids.has(name)) return `"$type": ${ids.get(name)}`;
        ids.set(name, ids.size);
        return `"$type": "${ids.get(name)}|${name}"`;
    });
    return crlf ? t.replace(/\n/g, "\r\n") : t;
}
function swap(t, a, b, count = 1) {
    const n = t.split(a).length - 1;
    if (n !== count) die(`expected ${count} x "${a.slice(0, 70)}", found ${n}`);
    return t.split(a).join(b);
}
function sub(t, re, b) {
    const n = (t.match(new RegExp(re.source, re.flags.replace("g", "") + "g")) || []).length;
    if (n !== 1) die(`expected one match of ${re}, found ${n}`);
    return t.replace(re, () => b);
}
const grab = (t, re) => { const m = t.match(re); if (!m) die(`no match of ${re}`); return m[1]; };
const near = (a, b, e = 0.0011) => Math.abs(a - b) <= e;
const r4 = (v) => Math.round(v * 1e4) / 1e4;

/** A scalar field that occurs once: checks the donor's value, writes ours. */
const field = (t, name, was, now) => swap(t, `"${name}": ${was}`, `"${name}": ${now}`);
/** The numbers x, y, z (w) of the block after `"key": {` that starts at the first match of `key`. */
function setVec(t, key, vals) {
    const re = new RegExp(`("${key}": \\{\\n[^\\n]*"\\$type"[^\\n]*\\n)((?:\\s+"[xyzw]": -?[\\d.eE-]+,?\\n)+)`);
    const m = t.match(re);
    if (!m) die(`no vector ${key}`);
    const lines = m[2].split("\n").filter(Boolean);
    if (lines.length !== vals.length) die(`${key}: ${lines.length} numbers, not ${vals.length}`);
    return t.replace(re, () => m[1] + lines.map((l, i) => l.replace(/-?[\d.eE-]+(,?)$/, (x, c) => vals[i] + c)).join("\n") + "\n");
}
const getVec = (t, key) => {
    const m = t.match(new RegExp(`"${key}": \\{\\n[^\\n]*\\n((?:\\s+"[xyzw]": -?[\\d.eE-]+,?\\n)+)`));
    if (!m) die(`no vector ${key}`);
    return [...m[1].matchAll(/: (-?[\d.eE-]+)/g)].map((x) => Number(x[1]));
};
const setRot = (t, q) => sub(t, /"m_Rotation": \{[\s\S]*?"w": -?[\d.]+/, grab(t, /("m_Rotation": \{[\s\S]*?"w": )-?[\d.]+/).replace(/("[xyz]": )-?[\d.]+/g,
    (m, k) => k + q["xyz".indexOf(k[1])]) + q[3]);
/** Runs fn over the entries of the array field `name` (must occur once). null drops an entry. $rlength follows. */
function mapEntries(t, name, fn) {
    const re = new RegExp(`("${name}": \\{\\n(?:[^\\n]*\\n){2}\\s+"\\$rlength": )(\\d+)(,\\n\\s+"\\$rcontent": \\[\\n)`, "g");
    const hits = [...t.matchAll(re)];
    if (hits.length !== 1) die(`array ${name}: ${hits.length} matches`);
    const h = hits[0], from = h.index + h[0].length, pad = t.slice(from).match(/^ */)[0];
    const entries = [];
    let p = from;
    for (;;) {
        const tail = "\n" + pad + "}", e = t.indexOf(tail, p);
        if (e < 0 || !t.startsWith(pad + "{\n", p)) die(`array ${name}: entry ${entries.length} not found`);
        entries.push(t.slice(p, e + tail.length));
        p = e + tail.length;
        if (t[p] !== ",") break;
        p += 2;
    }
    if (entries.length !== Number(h[2])) die(`array ${name}: ${entries.length} entries, $rlength ${h[2]}`);
    const next = entries.map(fn).filter((x) => x !== null);
    return t.slice(0, h.index) + h[1] + next.length + h[3] + next.join(",\n") + t.slice(p);
}
const ICONS = path.join(__dirname, "icons");
/** The menu icon: <icon>.png of assets/blender/ski_icons.py and ski_icons_3d.py. */
const setIcon = (t, icon) => sub(t, /assetdb:\/\/global\/[0-9a-f]{32}/, "assetdb://global/" + fs.readFileSync(path.join(ICONS, icon + ".png.cid"), "utf8"));
function newPrefab(name, text, crlf) {
    if (!text.includes(`\n    "name": "${name}",`)) die(`${name}: the name was not set`);
    put(`${name}/${name}.Prefab`, close(text, crlf));
    put(`${name}/${name}.Prefab.cid`, fixedId(name + ".Prefab"));
}
/** The text of a shipped donor under a new name. */
function donor(from, to, rel = `${from}/${from}.Prefab`) {
    const p = open(rel);
    return { text: swap(p.text, `\n    "name": "${from}",`, `\n    "name": "${to}",`), crlf: p.crlf };
}
/** The imported mesh prefab `<asset><lod> Mesh_<hash>.Prefab` of an asset: { rel, cid }. */
function mesh(asset, lod = "") {
    const dir = at(LIB, asset);
    if (!fs.existsSync(dir)) die(`${asset} is not imported (no ${LIB}\\${asset})`);
    const re = new RegExp(`^${asset}${lod} Mesh_[0-9a-f]{32}\\.Prefab$`);
    const hits = fs.readdirSync(dir).filter((f) => re.test(f));
    if (hits.length !== 1) die(`${asset}${lod}: ${hits.length} mesh prefabs, not 1 (imported twice?)`);
    const rel = `${LIB}/${asset}/${hits[0]}`;
    return { rel, cid: cidOf(rel) };
}
const manifest = (asset) => JSON.parse(fs.readFileSync(path.join(repo, "assets", "import", ASSETS[asset], asset, asset + ".manifest.json"), "utf8"));

// ---- meshes --------------------------------------------------------------------------------------------------------------------
const colorBlock = (colors) => `            {
                "$id": 900,
                "$type": "@Game.Prefabs.ColorProperties, Game",
                "name": "ColorProperties",
                "active": true,
                "m_ColorVariations": {
                    "$id": 901,
                    "$type": "@System.Collections.Generic.List\`1[[Game.Prefabs.ColorProperties+VariationSet, Game]], mscorlib",
                    "$rlength": 1,
                    "$rcontent": [
                        {
                            "$id": 902,
                            "$type": "@Game.Prefabs.ColorProperties+VariationSet, Game",
                            "m_Colors": {
                                "$id": 903,
                                "$type": "@UnityEngine.Color[], UnityEngine.CoreModule",
                                "$rlength": 3,
                                "$rcontent": [
${colors.map((c) => `                                    { "$type": "@UnityEngine.Color, UnityEngine.CoreModule", ${c.join(", ")}, 1 }`).join(",\n")}
                                ]
                            },
                            "m_VariationGroup": ""
                        }
                    ]
                },
                "m_ChannelsBinding": {
                    "$id": 904,
                    "$type": "@System.Collections.Generic.List\`1[[Game.Prefabs.ColorProperties+ColorChannelBinding, Game]], mscorlib",
                    "$rlength": 3,
                    "$rcontent": [
${[0, 1, 2].map((i) => `                        { "$id": ${905 + i}, "$type": "@Game.Prefabs.ColorProperties+ColorChannelBinding, Game", "m_ChannelId": ${i}, "m_CanBeModifiedByExternal": false }`).join(",\n")}
                    ]
                },
                "m_VariationRanges": { "$type": "@Unity.Mathematics.int3, Unity.Mathematics", "x": 0, "y": 0, "z": 0 },
                "m_AlphaRanges": { "$type": "@Unity.Mathematics.int3, Unity.Mathematics", "x": 0, "y": 0, "z": 0 },
                "m_ExternalColorSource": 0
            }`;
const ROOT_BONE = /("name": "Root",\n\s+"position": \{\n[^\n]*\n)((?:\s+-?[\d.eE-]+,?\n)+)(\s+\},\n\s+"rotation": \{\n[^\n]*\n)((?:\s+-?[\d.eE-]+,?\n)+)(\s+\},\n\s+"scale": \{\n[^\n]*\n)((?:\s+-?[\d.eE-]+,?\n)+)/;
const nums = (s) => s.trim().split(/,?\s+/).map(Number);
const setNums = (s, vals) => { let i = 0; return s.replace(/-?[\d.eE-]+(?=,?\n)/g, () => vals[i++]); };

function meshes() {
    let bones = 0;
    for (const asset of Object.keys(ASSETS)) {
        const man = manifest(asset), tower = asset.includes("Tower");
        for (const [k, lod] of ["", "_LOD1", "_LOD2"].entries()) {
            const m = mesh(asset, lod), p = open(m.rel), id = asset + lod;
            let t = p.text;
            const tris = Number(grab(t, /"m_IndexCount": (\d+)/)) / 3;
            if (tris !== man.tris["LOD" + k]) die(`${id}: ${tris} triangles, the export has ${man.tris["LOD" + k]}`);
            if (Number(grab(t, /"m_MeshCount": (\d+)/)) !== 1) die(`${id}: more than one surface`);
            const names = [...t.matchAll(/"name": "([^"]+)",\n\s+"position"/g)].map((x) => x[1]);
            const want = man.bones ? Object.keys(man.bones.heads_game) : [];
            if (names.join() !== want.join()) die(`${id}: bones [${names}], the export has [${want}]`);
            for (const [bone, head] of Object.entries(man.bones ? man.bones.heads_game : {})) {
                const pos = nums(grab(t, new RegExp(`"name": "${bone}",\\n\\s+"position": \\{\\n[^\\n]*\\n((?:\\s+-?[\\d.eE-]+,?\\n)+)`)));
                if (!pos.every((v, i) => near(v, head[i]))) die(`${id}: bone ${bone} at [${pos}], the export has [${head}]`);
            }
            if ((t.match(/"m_Type": 0,/g) || []).length !== want.length) die(`${id}: a bone turns on its own (m_Type is not 0)`);
            if (want.length) {
                const b = t.match(ROOT_BONE);
                if (!b) die(`${id}: root bone not found`);
                const known = [[-0.707106769, 0, 0, 0.707106769], [0, 0, 0, 1]].some((q) => nums(b[4]).every((v, i) => near(v, q[i], 1e-6)));
                if (!known) die(`${id}: root rotation [${nums(b[4])}] is new to this script`);
                t = t.replace(ROOT_BONE, () => b[1] + b[2] + b[3] + setNums(b[4], [0, 0, 0, 1]) + b[5] + setNums(b[6], [1, 1, 1]));
                bones++;
            }
            if (k === 0) {
                const lo = getVec(t, "min"), hi = getVec(t, "max"), g = man.bounds_game;
                if (!lo.every((v, i) => near(v, g.min[i]) || (tower && i === 1 && v === -0.01)) || !hi.every((v, i) => near(v, g.max[i])))
                    die(`${id}: bounds [${lo}] to [${hi}], the export has [${g.min}] to [${g.max}]`);
                // the skirt under the ground must not lift the tower
                if (tower) t = setVec(t, "min", [lo[0], -0.01, lo[2]]);
                const lods = grab(t, /"m_LodMeshes": \{[\s\S]*?"\$rcontent": \[\n([\s\S]*?)\n\s+\]/).match(/[0-9a-f]{32}/g).join();
                if (lods !== [mesh(asset, "_LOD1").cid, mesh(asset, "_LOD2").cid].join()) die(`${id}: the import did not list its two lower levels in order`);
                const c = colorBlock(man.colors_srgb);
                if (t.includes("Game.Prefabs.ColorProperties,")) {
                    // a new color in the manifest replaces the numbers of ours, nothing else in the block may differ
                    let i = 0;
                    t = t.replace(/("@UnityEngine\.Color, UnityEngine\.CoreModule",) [\d., ]+ \}/g, (_, h) => `${h} ${(man.colors_srgb[i++] || []).join(", ")}, 1 }`);
                    if (i !== 3 || !t.replace(/"\$id": \d+/g, "").includes(c.replace(/"\$id": \d+/g, ""))) die(`${id}: other ColorProperties than ours`);
                } else {
                    const n = Number(grab(t, /"components": \{[\s\S]*?"\$rlength": (\d+)/));
                    t = sub(t, /("components": \{\n[^\n]*\n[^\n]*\n\s+"\$rlength": )\d+/, grab(t, /("components": \{\n[^\n]*\n[^\n]*\n\s+"\$rlength": )\d+/) + (n + 1));
                    const end = "\n        ]\n    },\n    \"m_GeometryAsset\"";
                    t = swap(t, end, (n ? ",\n" : "\n") + c + end);
                }
            } else if (t.includes("Game.Prefabs.ColorProperties,")) die(`${id}: a lower level carries colors (the game takes the ones of the full mesh)`);
            put(m.rel, close(t, p.crlf));
        }
    }
    notes.push(`9 assets x 3 levels match the export (triangles, bones, bounds, level list). ${bones} root bones level, colors on 9 full meshes`);
}

// ---- network -------------------------------------------------------------------------------------------------------------------
const FG = { rope: "SkiFixedGripHaulRope", piece: "SkiChairliftPiece", section: "SkiChairliftSection", line: "SkiChairliftHV", holder: "SkiLiftTowerPlaceholder",
    member: "SkiLiftTowerFG12", chair: "SkiLiftChair4", grip: "SkiLiftChair4Grip" };
const OURS = { rope: "SkiTBarHaulRope", piece: "SkiTBarPiece", section: "SkiTBarSection", line: "SkiTBarHV", holder: "SkiTBarTowerPlaceholder", chair: "SkiTBarStickA", grip: "SkiTBarHangerA" };
/** The donor's file. The chair is the one the Editor made, so it lies with its mesh. */
function donorRel(k) {
    if (k !== "chair") return `${FG[k]}/${FG[k]}.Prefab`;
    const hits = fs.readdirSync(at(LIB, FG.chair)).filter((f) => new RegExp(`^${FG.chair}_[0-9a-f]{32}\\.Prefab$`).test(f));
    if (hits.length !== 1) die(`${FG.chair}: ${hits.length} object prefabs, not 1`);
    return `${LIB}/${FG.chair}/${hits[0]}`;
}
const oldId = (k) => "CID:" + cidOf(donorRel(k));
const newId = (k) => "CID:" + fixedId(OURS[k] + ".Prefab");
const WIRE = "UnityGUID:37c8abdb015384f4e8b7ce9b5b2b6c9b";     // the low-voltage wire
const isWire = (e) => e.includes(WIRE);
const side = (e, key) => { const x = getVec(e, key)[0]; if (Math.abs(x) !== 1.8) die(`a donor row at x ${x}, not 1.8`); return Math.sign(x); };
const topOf = (asset) => manifest(asset).bounds_game.max[1];

function plainObject(k) {
    const from = FG[k], to = OURS[k], p = donor(from, to, donorRel(k)), y = getVec(p.text, "m_UtilityPosition")[1];
    if (!(y > 0)) die(`${from}: utility position at ${y}`);
    const t = setVec(p.text, "m_UtilityPosition", [0, topOf(to), 0]);
    newPrefab(to, mapEntries(t, "m_Meshes", (e) => sub(e, /CID:[0-9a-f]{32}/, "CID:" + mesh(to).cid)), p.crlf);
}

function net() {
    const tops = Object.keys(TOWERS).map(topOf);
    tops.forEach((a, i) => tops.forEach((b, j) => { if (i < j && Math.abs(a - b) < 0.1) die(`two towers with tops ${a} and ${b}: the game cannot tell them apart`); }));
    if (Math.max(...tops) - topOf(FIRST) > LINE.elevationMax) die("the elevation range does not reach the highest tower");

    const rope = donor(FG.rope, OURS.rope);
    newPrefab(OURS.rope, field(rope.text, "m_Hanging", 0.02, HANGING), rope.crlf);

    const piece = donor(FG.piece, OURS.piece);
    let t = mapEntries(piece.text, "m_Lanes", (e) => isWire(e) ? null     // the low towers have no post for a second wire
        : setVec(swap(e, oldId("rope"), newId("rope")), "m_Position", [side(e, "m_Position") * HALF_GAUGE, TOWERS[FIRST].rope, 0]));
    t = field(t, "m_ConstructionCost", 60, PIECE.cost);
    t = field(t, "m_ElevationCost", 5, PIECE.elevationCost);
    t = field(t, "m_UpkeepCost", 3, PIECE.upkeep);
    t = sub(t, /"m_HeightRange": \{\n[^\n]*\n\s+"min": 4,\n\s+"max": 8\.5/, grab(t, /("m_HeightRange": \{\n[^\n]*\n\s+"min": )4,/) + `${PIECE.min},\n        "max": ${PIECE.max}`);
    newPrefab(OURS.piece, t, piece.crlf);

    const section = donor(FG.section, OURS.section);
    newPrefab(OURS.section, swap(section.text, oldId("piece"), newId("piece")), section.crlf);

    const line = donor(FG.line, OURS.line);
    const barY = TOWERS[FIRST].rope - REST_REACH;
    // the game lowers a row marked AnchorTop by the height of its object
    const rowY = { grip: r4(TOWERS[FIRST].rope + topOf(OURS.grip) - GRIP_PIVOT_Y), chair: r4(barY - BAR_PIVOT_Y + topOf(OURS.chair)) };
    const seen = { holder: 0, grip: 0, chair: 0 };
    t = mapEntries(line.text, "m_SubObjects", (e) => {
        const k = ["holder", "chair", "grip"].find((x) => e.includes(oldId(x)));
        if (!k) die("a row of the donor line that this script does not know");
        seen[k]++;
        e = swap(e, oldId(k), newId(k));
        if (k === "holder") return setVec(e, "m_Position", [0, topOf(FIRST), 0]);
        return field(setVec(e, "m_Position", [side(e, "m_Position") * HALF_GAUGE, rowY[k], 0]), "m_Spacing", 11, SPACING);
    });
    if (Object.values(seen).some((n) => n !== 2)) die(`the donor line has ${JSON.stringify(seen)} rows, not 2 each`);
    t = swap(t, oldId("section"), newId("section"));
    t = sub(t, /"m_ElevationRange": \{\n[^\n]*\n\s+"min": 0,\n\s+"max": 16/, grab(t, /("m_ElevationRange": \{\n[^\n]*\n\s+"min": 0,\n\s+"max": )16/) + LINE.elevationMax);
    t = field(t, "m_MaxSlopeSteepness", 0.8, LINE.slope);
    t = field(t, "m_MaxPylonDistance", 60, LINE.maxSpan);
    t = field(t, "m_Hanging", 0.02, HANGING);
    newPrefab(OURS.line, setIcon(t, "SkiTBarLine"), line.crlf);

    const holder = donor(FG.holder, OURS.holder);
    newPrefab(OURS.holder, mapEntries(holder.text, "m_Meshes", (e) => sub(e, /CID:[0-9a-f]{32}/, "CID:" + mesh(FIRST).cid)), holder.crlf);
    for (const [name, c] of Object.entries(TOWERS)) {
        const p = donor(FG.member, name);
        if (/\n {4}"version"/.test(p.text)) die(`${FG.member} carries a version: a head copied from it is not found by name`);
        t = setVec(p.text, "m_UtilityPosition", [0, r4(c.rope - SEAT), 0]);
        t = mapEntries(t, "m_SubLanes", (e) => {
            if (isWire(e)) return null;
            const x = side(e, "a") * HALF_GAUGE;
            for (const k of "abcd") e = setVec(e, k, [x, c.rope, 0]);
            return swap(e, oldId("rope"), newId("rope"));
        });
        t = swap(t, oldId("holder"), newId("holder"));
        newPrefab(name, mapEntries(t, "m_Meshes", (e) => sub(e, /CID:[0-9a-f]{32}/, "CID:" + mesh(name).cid)), p.crlf);
    }

    plainObject("grip");
    plainObject("chair");
    for (const [name, c] of Object.entries(STATIONS)) station(name, c);
    for (const f of fs.readdirSync(ICONS)) put("SkiResortIcons/" + f, fs.readFileSync(path.join(ICONS, f)));
    notes.push(`rows of the line: placeholder y ${topOf(FIRST)}, hanger y ${rowY.grip}, stick y ${rowY.chair}, x +-${HALF_GAUGE}, spacing ${SPACING}`);
}

function station(name, c) {
    const p = donor(c.from, name);
    let t = field(p.text, "m_ConstructionCost", ...c.cost);
    t = field(t, "m_Upkeep", ...c.upkeep);
    t = field(t, "m_ElectricityConsumption", ...c.power);
    t = field(t, "m_LotDepth", 3, LOT_DEPTH);
    const turn = (e, key) => { const v = getVec(e, key); return setVec(e, key, [0 - v[0], v[1], 0 - v[2]]); };
    const service = { stub: 0, wires: 0, meshes: 0 };
    // the stub of the line (z -9 to -12 in the donor) and the low-voltage stub of the base
    t = mapEntries(t, "m_SubNets", (e) => {
        if (getVec(e, "a")[0] !== 0) {
            if (!c.service || [getVec(e, "a"), getVec(e, "d")].join() !== LV_STUB.from.join()) die(`${c.from}: a low-voltage stub that this script does not know`);
            [..."abcd"].forEach((k, i) => { e = setVec(e, k, [LV_STUB.x, 0, LV_STUB.z[i]]); });
            service.stub++;
            return e;
        }
        if (getVec(e, "d")[2] !== -12) die(`${c.from}: the stub ends at z ${getVec(e, "d")[2]}`);
        [..."abcd"].forEach((k, i) => { e = setVec(e, k, [0, 0, STUB_Z[i]]); });
        return e;
    });
    let ropes = 0;
    t = mapEntries(t, "m_SubLanes", (e) => {
        if (isWire(e)) {
            if (getVec(e, "a")[0] === 0) return null;     // drops the second wire of the line, keeps the pole's
            for (const k of "abcd") e = turn(e, k);
            service.wires++;
            return e;
        }
        const x = side(e, "a") * HALF_GAUGE;
        [..."abcd"].forEach((k, i) => { e = setVec(e, k, [x, r4(STATION_ROPE_Y + i * 0.01), r4(c.ropeZ + [0, 0.085, 0.165, 0.25][i])]); });
        ropes++;
        return swap(e, oldId("rope"), newId("rope"));
    });
    if (ropes !== 2) die(`${c.from}: ${ropes} rope anchors, not 2`);
    // the hut models its own props: only the wall lamp stays
    let lamps = 0;
    t = mapEntries(t, "m_SubObjects", (e) => {
        if (!e.includes(LAMP) || lamps++) return null;
        return setRot(setVec(e, "m_Position", c.lamp), c.lampRot);
    });
    if (!lamps) die(`${c.from}: no wall lamp row`);
    t = swap(t, "CID:" + mesh(c.oldMesh).cid, "CID:" + mesh(c.mesh).cid);
    t = mapEntries(t, "m_Meshes", (e) => {
        if (!e.includes(POLE) && !e.includes(BOX)) return e;
        service.meshes++;
        return setRot(turn(e, "m_Position"), SERVICE_ROT);
    });
    const want = c.service ? { stub: 1, wires: 4, meshes: 2 } : { stub: 0, wires: 0, meshes: 0 };
    if (JSON.stringify(service) !== JSON.stringify(want)) die(`${c.from}: power service rows ${JSON.stringify(service)}, not ${JSON.stringify(want)}`);
    // the pad: its cut window is counted from the lot, its level part from the mesh. The ground between the two is level as well
    const [x0, x1, z0, z1] = c.cut, b = manifest(c.mesh).bounds_game;
    if (b.min[0] < x0 || b.max[0] > x1 || b.min[2] < z0 || b.max[2] > z1) die(`${name}: the mesh stands past its pad`);
    t = setVec(t, "m_SmoothMinOffset", [x0 + LOT, z0 + LOT]);
    t = setVec(t, "m_SmoothMaxOffset", [x1 - LOT, z1 - LOT]);
    t = setVec(t, "m_LevelMinOffset", [0, r4(z0 - b.min[2])]);
    t = sub(t, /"m_DontLower": (?:true|false)/, '"m_DontLower": false');
    t = sub(t, /"m_DontRaise": (?:true|false)/, '"m_DontRaise": true');
    newPrefab(name, setIcon(t, name), p.crlf);
}

// ---- checks ------------------------------------------------------------------------------------------------------------------
function walk(dir, rel = "") {
    return fs.readdirSync(path.join(dir, rel), { withFileTypes: true }).flatMap((e) => {
        const r = rel ? `${rel}/${e.name}` : e.name;
        return e.isDirectory() ? walk(dir, r) : [r];
    });
}
function checkPrefab(rel, text, known) {
    if (text.includes('"@')) die(`${rel}: a type name was left unnumbered`);
    if (text.includes("\r\n") && /[^\r]\n/.test(text)) die(`${rel}: mixed line ends`);
    // Unity's own structs hold bare numbers
    const plain = text.replace(/\r\n/g, "\n").replace(/\$fstrref:"([^"]+)"/g, '"ref:$1"')
        .replace(/("\$type": (?:"\d+\|UnityEngine\.[^"]*"|\d+)),\s*((?:-?[\d.]+(?:[eE][+-]?\d+)?,?\s*)+)\}/g, '$1, "bare": "$2"}').replace(/"bare": "[^"]*"/g, '"bare": 0');
    let doc;
    try { doc = JSON.parse(plain); } catch (e) { die(`${rel}: does not parse: ${e.message}`); }
    const ids = new Set(), names = {};
    (function visit(v) {
        if (Array.isArray(v)) return v.forEach(visit);
        if (!v || typeof v !== "object") return;
        if ("$id" in v) { if (ids.has(v.$id)) die(`${rel}: $id ${v.$id} twice`); ids.add(v.$id); }
        if ("$rcontent" in v && v.$rcontent.length !== v.$rlength) die(`${rel}: $rlength ${v.$rlength}, ${v.$rcontent.length} entries`);
        if (typeof v.$type === "string") { const [n, t] = v.$type.split("|"); if (names[n]) die(`${rel}: type ${n} declared twice`); names[n] = t; }
        else if (typeof v.$type === "number" && !names[v.$type]) die(`${rel}: type ${v.$type} used before its declaration`);
        Object.values(v).forEach(visit);
    })(doc);
    for (const m of text.matchAll(/CID:([0-9a-f]{32})/g)) if (!/^0+$/.test(m[1]) && !known.has(m[1])) die(`${rel}: CID ${m[1]} exists nowhere`);
}
function check() {
    const known = new Map();
    for (const rel of new Set([...walk(opt.data), ...out.keys()])) {
        if (!rel.endsWith(".cid")) continue;
        const c = (out.has(rel) ? out.get(rel).toString() : read(rel)).trim();
        if (known.has(c) && (out.has(rel) || out.has(known.get(c)))) die(`id ${c} is used by ${rel} and ${known.get(c)}`);
        known.set(c, rel);
    }
    const shipped = JSON.parse(fs.readFileSync(path.join(repo, "tools", "shipped-prefabs.json"), "utf8").replace(/^\uFEFF/, "")).prefabs;
    for (const [rel, b] of out) {
        if (!/(^|\/)SkiTBar/.test(rel)) die(`${rel}: not a T-bar file`);
        if (shipped.some((p) => p.file === rel)) die(`${rel} is a shipped prefab`);
        if (rel.endsWith(".cid") && !/^[0-9a-f]{32}$/.test(b.toString())) die(`${rel}: not 32 hex digits`);
        if (rel.endsWith(".Prefab")) checkPrefab(rel, b.toString("utf8"), known);
        // no way back to the fixed-grip lift: a rope end on another lane has no anchor
        if (rel.endsWith(".Prefab")) for (const k of Object.keys(FG)) if (b.includes(oldId(k))) die(`${rel} still refers to ${FG[k]}`);
    }
}

if (stages.includes("meshes")) meshes();
if (stages.includes("net")) net();
check();
let nu = 0, ch = 0, same = 0;
for (const [rel, b] of out) {
    const p = at(rel), old = fs.existsSync(p) ? fs.readFileSync(p) : null;
    if (old && old.equals(b)) { same++; continue; }
    console.log(`${old ? "change" : "new   "}  ${rel}`);
    old ? ch++ : nu++;
    if (!opt.write) continue;
    if (old) {
        const k = path.join(opt.backup, rel);
        fs.mkdirSync(path.dirname(k), { recursive: true });
        if (!fs.existsSync(k)) fs.copyFileSync(p, k);
    }
    fs.mkdirSync(path.dirname(p), { recursive: true });
    fs.writeFileSync(p, b);
}
for (const n of notes) console.log("note    " + n);
console.log(`r341 surgery [${stages.join(", ")}]: ${nu} new, ${ch} changed, ${same} already right` + (opt.write ? `. Written, backup in ${opt.backup}` : ". Dry run, nothing written"));
