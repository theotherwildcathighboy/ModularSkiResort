#!/usr/bin/env node
/*
 * Prefab work after the rope line and bridge shed import (all rights reserved, see LICENSE). New prefabs copy shipped ones, with fixed ids.
 *   node tools/r290/surgery.js --data <ImportedData> [--stage rope,shed-new,surfaces] [--write --backup <folder>]     default: dry run
 * rope: tiling, 5 prefabs, 2 icons. shed-new: 3 net pieces, 6 portals. surfaces: 18 surfaces draw the shipped sheet.
 * joint-box (only when named): 3 objects. joint-box-remove (alone): the box objects and the box import move to the backup folder.
 * shed-switch (only when named): 3 sections and 3 nets draw the deck piece high above the ground. OLD SAVES CHANGE HERE.
 * Nothing is written when a check fails: shipped names, types and ids, double ids, parse, type table, $rlength, $id, CIDs. Exit 0 / 1.
 */
"use strict";
const fs = require("fs");
const path = require("path");
const crypto = require("crypto");
const { execFileSync } = require("child_process");

const argv = process.argv.slice(2);
const opt = { stage: "rope,shed-new,surfaces" };
for (let i = 0; i < argv.length; i++) {
    if (argv[i] === "--write") opt.write = true;
    else if (["--data", "--stage", "--backup"].includes(argv[i])) opt[argv[i].slice(2)] = argv[++i];
    else die("unknown argument " + argv[i]);
}
function die(m) { console.error("r290 surgery: " + m); process.exit(1); }
const STAGES = ["rope", "shed-new", "surfaces", "shed-switch", "joint-box", "joint-box-remove"];
const stages = opt.stage.split(",");
for (const s of stages) if (!STAGES.includes(s)) die(`unknown stage ${s} (${STAGES.join(", ")})`);
if (stages.includes("joint-box-remove") && stages.length > 1) die("joint-box-remove runs alone");
if (!opt.data || !fs.existsSync(path.join(opt.data, "c030ee3ff256df91"))) die("--data must name an ImportedData folder that holds c030ee3ff256df91");
if (opt.write && !opt.backup) die("--write needs --backup <folder>");
// a copy elsewhere (a test) is not read by a running game
if (opt.write && /Cities Skylines II/i.test(fs.realpathSync(opt.data)) && /Cities2\.exe/i.test(execFileSync("tasklist", ["/FI", "IMAGENAME eq Cities2.exe"], { encoding: "utf8" })))
    die("Cities2 runs. Close the game first.");

const repo = path.resolve(__dirname, "..", "..");
const LIB = "c030ee3ff256df91";
const at = (...p) => path.join(opt.data, ...p);
const read = (rel) => fs.readFileSync(at(rel), "utf8");
const fixedId = (name) => crypto.createHash("md5").update("ski-r290:" + name).digest("hex");
const out = new Map();     // rel -> Buffer: what the stages want on disk
const notes = [];
const moves = [];          // rel: files that leave the library for the backup folder
const put = (rel, data) => out.set(rel, Buffer.isBuffer(data) ? data : Buffer.from(data, "utf8"));
const have = (rel) => out.has(rel) || fs.existsSync(at(rel));
const cidOf = (rel) => (out.has(rel + ".cid") ? out.get(rel + ".cid").toString() : read(rel + ".cid")).trim();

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
function newPrefab(name, text, crlf) {
    put(`${name}/${name}.Prefab`, close(text, crlf));
    put(`${name}/${name}.Prefab.cid`, fixedId(name + ".Prefab"));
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
const tris = (t) => Number(grab(t, /"m_IndexCount": (\d+)/)) / 3;
function expectTris(asset, t, want) {
    if (tris(t) !== want) die(`${asset}: ${tris(t)} triangles, the export has ${want}`);
}

// ---- rope --------------------------------------------------------------------------------------------------------------------
const CURVE = `            {
                "$id": 900,
                "$type": "@Game.Prefabs.CurveProperties, Game",
                "name": "CurveProperties",
                "active": true,
                "m_TilingCount": 1,
                "m_OverrideLength": 0,
                "m_SmoothingDistance": 0,
                "m_GeometryTiling": true,
                "m_StraightTiling": true,
                "m_InvertCurve": false,
                "m_SubFlow": false,
                "m_HangingSwaying": false
            }`;
const ROPE = { SkiSafetyFence: "SkiRopeLine", SkiSafetyFenceSection: "SkiRopeLineSection", SkiSafetyFencePiece: "SkiRopeLinePiece",
    SkiSafetyFenceLane: "SkiRopeLineLane", SkiNetPost: "SkiRopePost" };
const ROPE_TEXT = [["Assets.NAME[SkiRopeLine]", "Rope Line"],
    ["Assets.DESCRIPTION[SkiRopeLine]", "Orange rope with pennants on bamboo poles. Purely decorative."]];

function rope() {
    for (const [lod, want] of [["", 68], ["_LOD1", 34]]) {
        const m = mesh("SkiRopeLineA", lod), p = open(m.rel);
        expectTris("SkiRopeLineA" + lod, p.text, want);
        if (p.text.includes("Game.Prefabs.CurveProperties")) {
            if (!p.text.includes(CURVE)) die(`${m.rel}: another CurveProperties than ours`);
            continue;
        }
        const n = Number(grab(p.text, /"components": \{[\s\S]*?"\$rlength": (\d+)/));
        let t = sub(p.text, /("components": \{[\s\S]*?"\$rlength": )\d+/, grab(p.text, /("components": \{[\s\S]*?"\$rlength": )\d+/) + (n + 1));
        const end = "\n        ]\n    },\n    \"m_GeometryAsset\"";
        t = swap(t, end, (n ? ",\n" : "\n") + CURVE + end);
        put(m.rel, close(t, p.crlf));
    }
    const post = mesh("SkiRopePostA");
    expectTris("SkiRopePostA", open(post.rel).text, 28);
    const ids = { "8958bff531a22233e1dc5697301be649": mesh("SkiRopeLineA").cid, c3bf24f16b5cf4a3e23120dc1aee4455: post.cid };
    for (const [a, b] of Object.entries(ROPE)) ids[cidOf(`${a}/${a}.Prefab`)] = fixedId(b + ".Prefab");
    const icon = fs.readFileSync(path.join(__dirname, "icons", "SkiRopeLine.png.cid"), "utf8");
    for (const [a, b] of Object.entries(ROPE)) {
        const p = open(`${a}/${a}.Prefab`);
        let t = swap(p.text, `\n    "name": "${a}",`, `\n    "name": "${b}",`);
        t = t.replace(/CID:([0-9a-f]{32})/g, (m, c) => {
            if (/^0+$/.test(c)) return m;
            if (!ids[c]) die(`${a}: refers to ${c}, which has no rope twin`);
            return "CID:" + ids[c];
        });
        if (a === "SkiSafetyFence") t = sub(t, /assetdb:\/\/global\/[0-9a-f]{32}/, "assetdb://global/" + icon);
        if (a === "SkiSafetyFencePiece") t = swap(t, `"max": 1.6\n`, `"max": 1.22\n`);
        newPrefab(b, t, p.crlf);
    }
    const str = (s) => { const b = Buffer.from(s, "utf8"); if (b.length > 127) die("loc text over 127 bytes"); return Buffer.concat([Buffer.from([b.length]), b]); };
    const u32 = (n) => { const b = Buffer.alloc(4); b.writeUInt32LE(n); return b; };
    const loc = (rows) => Buffer.concat([Buffer.from([1, 0]), str("English"), str("en-US"), str("English"), u32(rows.length),
        ...rows.flatMap((r) => r.map(str)), u32(0)]);
    // the writer is proven on the fence's file before it writes ours
    const old = [["Assets.NAME[SkiSafetyFence]", "Safety Net Fence"],
        ["Assets.DESCRIPTION[SkiSafetyFence]", "Orange plastic safety netting on thin poles. Purely decorative."]];
    if (!loc(old).equals(fs.readFileSync(at("SkiSafetyFence/SkiSafetyFence_en-US.loc")))) die("the .loc writer does not reproduce SkiSafetyFence_en-US.loc");
    put("SkiRopeLine/SkiRopeLine_en-US.loc", loc(ROPE_TEXT));
    put("SkiRopeLine/SkiRopeLine_en-US.loc.cid", fixedId("SkiRopeLine_en-US.loc"));
    for (const f of fs.readdirSync(path.join(__dirname, "icons"))) put("SkiResortIcons/" + f, fs.readFileSync(path.join(__dirname, "icons", f)));
}

// ---- sheds -------------------------------------------------------------------------------------------------------------------
const SHEDS = { "08": { tris: [1248, 624, 312], portal: 150, width: 11.2 }, 16: { tris: [1632, 816, 408], portal: 178, width: 19.4 },
    24: { tris: [1984, 992, 496], portal: 202, width: 27.6 } };
const shedKeys = ["08", "16", "24"];
const BODY = /    "m_GeometryAsset": [\s\S]*?"m_ManualVTRequired": (?:true|false)/;

function shedNew() {
    for (const w of shedKeys) {
        const c = SHEDS[w], name = `SkiSnowShed${w}DeckPieceA`;
        const m = mesh(name), lods = [mesh(name, "_LOD1"), mesh(name, "_LOD2")];
        const raw = open(m.rel);
        expectTris(name, raw.text, c.tris[0]);
        lods.forEach((l, i) => {
            expectTris(`${name}_LOD${i + 1}`, open(l.rel).text, c.tris[i + 1]);
            if (!raw.text.includes(`CID:${l.cid}`)) die(`${name}: the import did not list LOD${i + 1}`);
        });
        // the ground piece of the same class with this mesh's geometry, surface, bounds and counts, and the deck width
        const ground = open(mesh(`SkiSnowShed${w}PieceC`).rel);
        let t = swap(ground.text, `"name": "SkiSnowShed${w}PieceC Mesh"`, `"name": "${name} Mesh"`);
        const body = raw.text.match(BODY), id = grab(ground.text.match(BODY)[0], /"m_SurfaceAssets": \{\n\s+"\$id": (\d+)/);
        t = sub(t, BODY, body[0].replace(/("m_SurfaceAssets": \{\n\s+"\$id": )\d+/, `$1${id}`));
        const list = grab(t, /"m_LodMeshes": \{[\s\S]*?"\$rcontent": \[\n([\s\S]*?)\n\s+\]/);
        t = swap(t, list, lods.map((l) => `                        $fstrref:"CID:${l.cid}"`).join(",\n"));
        t = sub(t, /"m_Width": [\d.]+/, `"m_Width": ${c.width}`);
        put(m.rel, close(t, ground.crlf));
        for (const h of ["R", "L"]) {
            const pm = mesh(`SkiSnowShed${w}DeckPortal${h}A`), from = `SkiSnowShed${w}Portal${h}`, to = `SkiSnowShed${w}DeckPortal${h}`;
            expectTris(to, open(pm.rel).text, c.portal);
            const p = open(`${from}/${from}.Prefab`);
            newPrefab(to, sub(swap(p.text, `\n    "name": "${from}",`, `\n    "name": "${to}",`), /CID:[0-9a-f]{32}/, "CID:" + pm.cid), p.crlf);
        }
    }
}

function jointBox() {
    for (const w of shedKeys) {
        const m = mesh(`SkiSnowShed${w}JointBoxA`), from = `SkiSnowShed${w}PortalR`, to = `SkiSnowShed${w}JointBox`;
        expectTris(to, open(m.rel).text, 12);
        const p = open(`${from}/${from}.Prefab`);
        newPrefab(to, sub(swap(p.text, `\n    "name": "${from}",`, `\n    "name": "${to}",`), /CID:[0-9a-f]{32}/, "CID:" + m.cid), p.crlf);
    }
}
function jointBoxRemove() {
    for (const rel of walk(opt.data)) if (/^(c030ee3ff256df91\/)?SkiSnowShed\d\dJointBox(A?[_/]|A?\.)/.test(rel)) moves.push(rel);
    if (!moves.length) notes.push("no joint box is in this folder");
    notes.push("take the 3 JointBox rows out of tools/surface-shares.json, else surface-retarget.js --check fails");
}

// NetPieceRequirements: Elevated 11, Raised 13 (the piece's own right side), OppositeRaised 66 (its left side). Raised means 4 m above
// the ground on that side, Elevated 8 m on both sides. A shed on a slope is Raised on the valley side only and must keep the wedge, so
// the deck piece needs both sides. Exactly one row matches any combination of the three flags.
const RULES = [["ground", [], [11, 13]], ["ground", [13], [66, 11]], ["deck", [11], []], ["deck", [13, 66], [11]]];

function shedSwitch() {
    for (const w of shedKeys) {
        for (let k = 0; k < 8; k++) {
            const on = [11, 13, 66].filter((f, i) => k & (1 << i));
            const hit = RULES.filter((r) => r[1].every((f) => on.includes(f)) && !r[2].some((f) => on.includes(f)));
            const want = on.includes(11) || (on.includes(13) && on.includes(66)) ? "deck" : "ground";
            if (hit.length !== 1 || hit[0][0] !== want) die(`piece rules: ${hit.length} rows match [${on}]`);
        }
        const ids = { ground: mesh(`SkiSnowShed${w}PieceC`).cid, deck: mesh(`SkiSnowShed${w}DeckPieceA`).cid };
        const deck = mesh(`SkiSnowShed${w}DeckPieceA`).rel;
        if (!(out.has(deck) ? out.get(deck).toString() : read(deck)).includes("Game.Prefabs.NetPiecePrefab")) die(`${deck} is not a net piece yet: run stage shed-new first`);
        let next = 4;
        const arr = (field, vals) => `                "${field}": {
                    "$id": ${next++},
                    "$type": "@Game.Prefabs.NetPieceRequirements[], Game",
                    "$rlength": ${vals.length},
                    "$rcontent": [
${vals.map((v) => "                        " + v).join(",\n")}${vals.length ? "\n" : ""}                    ]
                }`;
        const rows = RULES.map(([piece, all, none]) => `            {
                "$id": ${next++},
                "$type": "@Game.Prefabs.NetPieceInfo, Game",
                "m_Piece": $fstrref:"CID:${ids[piece]}",
${arr("m_RequireAll", all)},
${arr("m_RequireAny", [])},
${arr("m_RequireNone", none)},
                "m_Offset": {
                    "$type": "@Unity.Mathematics.float3, Unity.Mathematics",
                    "x": 0,
                    "y": 0,
                    "z": 0
                }
            }`).join(",\n");
        const sRel = `SkiSnowShed${w}Section/SkiSnowShed${w}Section.Prefab`, s = open(sRel);
        const content = /("m_Pieces": \{\n\s+"\$id": 3,\n\s+"\$type": "[^"]+",\n\s+"\$rlength": )\d+(,\n\s+"\$rcontent": \[\n)[\s\S]*(\n        \]\n    \}\n\}\s*)$/;
        const m = s.text.match(content);
        if (!m) die(`${sRel}: m_Pieces not found`);
        put(sRel, close(s.text.replace(content, () => m[1] + RULES.length + m[2] + rows + m[3]), s.crlf));
        const nRel = `SkiSnowShed${w}/SkiSnowShed${w}.Prefab`, n = open(nRel);
        put(nRel, close(sub(n.text, /("m_ElevationRange": \{\n[^\n]+\n\s+"min": 0,\n\s+"max": )(?:0|50)(?=\n)/,
            grab(n.text, /("m_ElevationRange": \{\n[^\n]+\n\s+"min": 0,\n\s+"max": )(?:0|50)\n/) + "50"), n.crlf));
    }
}

// ---- surfaces ----------------------------------------------------------------------------------------------------------------
function surfaces() {
    const spec = JSON.parse(fs.readFileSync(path.join(repo, "tools", "surface-shares.json"), "utf8")).shares.filter((s) => /^SkiSnowShed\d\d(Deck|JointBox)/.test(s.surface));
    if (spec.length !== 18 && spec.length !== 15) die(`tools/surface-shares.json lists ${spec.length} deck surfaces, not 18 (15 without the joint boxes)`);
    const dir = at(LIB), all = fs.readdirSync(dir);
    const nib = (b) => ((b & 15) << 4) | (b >> 4);
    const one = (re, what) => { const h = all.filter((f) => re.test(f)); if (h.length !== 1) die(`${what}: ${h.length} files, not 1`); return h[0]; };
    for (const e of spec) {
        const f = one(new RegExp(`^${e.surface}_[0-9a-f]{32}\\.Surface$`), "surface " + e.surface);
        const buf = fs.readFileSync(path.join(dir, f));
        for (const [slot, tex] of Object.entries(e.set)) {
            const cid = read(`${LIB}/${one(new RegExp(`^${tex}_[0-9a-f]{32}\\.Texture\\.cid$`), "texture " + tex)}`).trim();
            const key = Buffer.from(slot + "\xff", "latin1"), k = buf.indexOf(key);
            if (k < 0 || buf.indexOf(key, k + 1) >= 0) die(`${f}: slot ${slot} not found exactly once`);
            for (let i = 0; i < 16; i++) buf[k + key.length + i] = nib(parseInt(cid.substr(i * 2, 2), 16));
        }
        put(`${LIB}/${f}`, buf);
    }
    const old = all.filter((f) => /^SkiSnowShed16DeckPieceA_(BaseColor|Normal|MaskMap|ControlMask)_[0-9a-f]{32}\.Texture(\.cid)?$/.test(f));
    if (old.length !== 8 && old.length !== 0) die(`placeholder textures: ${old.length} files, not 8 (or 0 after a first run)`);
    const ids = old.filter((f) => f.endsWith(".cid")).map((f) => Buffer.from(read(`${LIB}/${f}`).trim().match(/../g).map((h) => nib(parseInt(h, 16)))));
    for (const f of all.filter((x) => x.endsWith(".Surface"))) {
        const b = out.get(`${LIB}/${f}`) || fs.readFileSync(path.join(dir, f));
        if (ids.some((i) => b.indexOf(i) >= 0)) die(`${f} still draws a placeholder texture`);
    }
    for (const f of old) moves.push(`${LIB}/${f}`);
    if (old.length) notes.push(`${old.length / 2} placeholder textures (+ .cid) move to the backup folder`);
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
    const lines = text.replace(/\r\n/g, "\n"), names = {};
    if (text.includes("\r\n") && /[^\r]\n/.test(text)) die(`${rel}: mixed line ends`);
    let doc;
    try { doc = JSON.parse(lines.replace(/\$fstrref:"([^"]+)"/g, '"ref:$1"')); } catch (e) { die(`${rel}: does not parse: ${e.message}`); }
    const ids = new Set();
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
function finalText(rel) { return out.has(rel) ? out.get(rel).toString("utf8") : read(rel); }
function check() {
    const files = walk(opt.data), known = new Map();
    for (const rel of new Set([...files, ...out.keys()])) {
        if (!rel.endsWith(".cid") || moves.includes(rel)) continue;
        const c = (out.has(rel) ? out.get(rel).toString() : read(rel)).trim();
        if (known.has(c) && (out.has(rel) || out.has(known.get(c)))) die(`id ${c} is used by ${rel} and ${known.get(c)}`);
        known.set(c, rel);
    }
    for (const [rel, b] of out) {
        if (rel.endsWith(".cid") && !/^[0-9a-f]{32}$/.test(b.toString())) die(`${rel}: not 32 hex digits`);
        if (rel.endsWith(".Prefab")) checkPrefab(rel, b.toString("utf8"), known);
    }
    const ship = JSON.parse(fs.readFileSync(path.join(repo, "tools", "shipped-prefabs.json"), "utf8").replace(/^\uFEFF/, "")).prefabs;
    for (const p of ship) {
        if (!have(p.file)) die(`shipped prefab ${p.name}: ${p.file} is missing`);
        const t = finalText(p.file);
        const name = grab(t, /\n    "name": "([^"]+)"/), type = grab(t, /"\$type": "0\|Game\.Prefabs\.([^,]+),/);
        if (name !== p.name || type !== p.type || cidOf(p.file) !== p.cid) die(`shipped prefab ${p.name} would change its name, type or id`);
    }
    notes.push(`${ship.length} shipped prefabs keep name, type and id`);
}

if (stages.includes("rope")) rope();
if (stages.includes("shed-new")) shedNew();
if (stages.includes("surfaces")) surfaces();
if (stages.includes("shed-switch")) shedSwitch();
if (stages.includes("joint-box")) jointBox();
if (stages.includes("joint-box-remove")) jointBoxRemove();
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
for (const f of moves) {
    console.log(`move    ${f}`);
    if (!opt.write) continue;
    const k = path.join(opt.backup, "removed", f);
    fs.mkdirSync(path.dirname(k), { recursive: true });
    fs.copyFileSync(at(f), k);
    fs.unlinkSync(at(f));
    if (!fs.readdirSync(path.dirname(at(f))).length) fs.rmdirSync(path.dirname(at(f)));
}
for (const n of notes) console.log("note    " + n);
console.log(`r290 surgery [${stages.join(", ")}]: ${nu} new, ${ch} changed, ${same} already right, ${moves.length} moved` + (opt.write ? `. Written, backup in ${opt.backup}` : ". Dry run, nothing written"));
