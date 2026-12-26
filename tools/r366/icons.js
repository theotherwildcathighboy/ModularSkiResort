#!/usr/bin/env node
/*
 * The menu icons of the objects with a new look, two pictures each: <icon>.png (prefab, transparent) and <icon>Card.png (hub).
 *   node tools/r366/icons.js --commands <folder with the packs> <out folder>     one Blender call per line, for ski_icons_3d.py
 *   node tools/r366/icons.js --install [--data <ImportedData>] [--with <parts>]  what it would replace; with --write it does, after a backup
 * The pictures are in tools/r366/icons. Only .png files are replaced: the .cid files stay, so every link to an icon stays. The cannon is
 * not here, tools/r366/new-objects.js brings its two files. --with as in after-import.js: the gondola and pump icons go with their models.
 */
"use strict";
const fs = require("fs");
const os = require("os");
const path = require("path");
const crypto = require("crypto");
const switches = require("./switches");

const repo = path.resolve(__dirname, "..", "..");
const argv = process.argv.slice(2);
const arg = (n) => { const i = argv.indexOf(n); return i < 0 ? null : argv[i + 1]; };
const die = (m) => { console.error("icons: " + m); process.exit(1); };
const MIRROR = path.join(repo, "gamedata-mirror", "ImportedData");
const LIB = "c030ee3ff256df91";
const NEW = path.join(__dirname, "icons");
const imp = (p) => path.join(repo, "assets", "import", p);
const DQ = `y=11,z=3.7,lanes=-2.6;2.6,cabin=${imp("chairs/M/SkiLiftChairDQ4M/SkiLiftChairDQ4M.fbx")},hang=3.3,at=4,cabscale=1.4`;
const GONDOLA = `y=11,z=4.85,lanes=-3;3,cabin=${imp("cabins/A/SkiGondolaCabin8A/SkiGondolaCabin8A.fbx")},at=6,cabscale=1.5,focus=14`;
const TBAR = "z=3.4,lanes=-1.5;1.5,r=0.04";

// icon (= object), pack, mesh whose recolor slots the picture shows, view, line, small: the small picture has a pack of its own,
// windows: glow of the panes, ground: cut off what lies lower (m)
const ICONS = [
    { icon: "SkiBaseStationBuilding", pack: "SkiLiftBaseStationU", color: "SkiLiftBaseStationT" },
    { icon: "SkiTopStationBuilding", pack: "SkiLiftTopStationV", color: "SkiLiftTopStationU" },
    { icon: "SkiTBarBaseStationBuilding", pack: "SkiTBarBaseA", az: -156, line: "line=base,y=3.25," + TBAR, small: "_small" },
    { icon: "SkiTBarTopStationBuilding", pack: "SkiTBarTopA", az: -143, line: "line=top,y=2.28," + TBAR, small: "_small" },
    { icon: "SkiDQBaseStationBuilding", pack: "SkiDQBaseStationI", color: "SkiDQBaseStationH", az: 22, line: "line=base," + DQ },
    { icon: "SkiDQTopStationBuilding", pack: "SkiDQTopStationI", color: "SkiDQTopStationH", az: 158, line: "line=top," + DQ },
    { icon: "SkiGondolaBaseStationBuilding", pack: "SkiGondolaBaseStationJ", color: "SkiGondolaBaseStationH", az: 22, line: "line=base," + GONDOLA },
    { icon: "SkiGondolaTopStationBuilding", pack: "SkiGondolaTopStationJ", color: "SkiGondolaTopStationI", az: 158, line: "line=top," + GONDOLA },
    { icon: "SkiAFrameDayLodge", pack: "SkiLodgeAFrameCommercialHighL", color: "SkiLodgeAFrameCommercialHighK", windows: 0.35 },
    { icon: "SkiLodgeMid", pack: "SkiLodgeChaletCommercialHighL", color: "SkiLodgeChaletCommercialHighK", windows: 0.35 },
    { icon: "SkiLodgeSummit", pack: "SkiLodgeSwankyTopCommercialHighL", color: "SkiLodgeSwankyTopCommercialHighK", windows: 0.35 },
    { icon: "SkiLodgeGrand", pack: "SkiLodgeSwankyBottomResidentialLowQ", color: "SkiLodgeSwankyBottomResidentialLowP", windows: 0.35 },
    { icon: "SkiSchool", pack: "SkiSchoolL", color: "SkiSchoolT", windows: 0.35 },
    { icon: "SkiPumpHouse", pack: "SkiPumpHouseIndustrialB", color: "SkiPumpHouseIndustrialA" },
    { icon: "SkiAvalancheCannon", pack: "SkiAvalancheCannon", az: -130, ground: 0, manifest: "buildings/A/SkiAvalancheCannon/SkiAvalancheCannon.manifest.json" },
];

const steel = JSON.parse(fs.readFileSync(path.join(repo, "catalog", "steel-color.json"), "utf8"));
/** The three slots (sRGB) as the mesh prefab gets them: those of the mesh before it, the lift steel by catalog/steel-color.json. */
function tint(r) {
    if (r.manifest) { const t = JSON.parse(fs.readFileSync(imp(r.manifest), "utf8")).tint; return ["R", "G", "B"].map((c) => t[c]); }
    const dir = path.join(MIRROR, LIB, r.color);
    const f = fs.readdirSync(dir).find((n) => new RegExp(`^${r.color} Mesh_[0-9a-f]{32}\\.Prefab$`).test(n));
    const text = fs.readFileSync(path.join(dir, f), "utf8");
    const at = text.indexOf('"m_Colors"');
    const rows = [...text.slice(at, text.indexOf('"m_VariationGroup"', at)).matchAll(/"UnityEngine\.Color, UnityEngine\.CoreModule",|"\$type": (?:\d+|"[^"]*UnityEngine\.Color, [^"]*"),\s*([-\d.eE]+),\s*([-\d.eE]+),\s*([-\d.eE]+)/g)]
        .filter((m) => m[1]).map((m) => m.slice(1, 4).map(Number));
    if (rows.length !== 3) die(`${r.color}: ${rows.length} colors, not 3`);
    if (steel.objects.includes(r.icon)) rows[0] = steel.colors[steel.use];
    return rows;
}

if (argv[0] === "--commands") {
    const [, packs, out] = argv;
    if (!out) die("--commands <packs> <out>");
    for (const r of ICONS) for (const card of [true, false]) {
        const env = [`ICON_MODE=${card ? "card" : "bare"}`, ...(r.color || r.manifest ? [`ICON_TINT="${tint(r).map((c) => c.join(",")).join(";")}"`] : []),
            ...(r.windows ? [`ICON_WINDOWS=${r.windows}`] : []), ...("ground" in r ? [`ICON_GROUND=${r.ground}`] : [])];
        const args = [path.join(packs, `${r.pack}${card ? "" : r.small || ""}.blend`), out, r.icon + (card ? "Card" : ""), String(r.az ?? "-"), ...(card && r.line ? [r.line] : [])];
        console.log(`${env.join(" ")} | ${args.map((a) => `"${a.replace(/\\/g, "/")}"`).join(" ")}`);
    }
} else if (argv[0] === "--install") {
    const data = path.resolve(arg("--data") || path.join(os.homedir(), "AppData", "LocalLow", "Colossal Order", "Cities Skylines II", "ImportedData"));
    const back = path.resolve(arg("--back") || path.join(os.homedir(), "Documents", "CS2-mods-aside", "r366-backup-icons"));
    const write = argv.includes("--write"), on = switches.parse(arg("--with"));
    const live = path.join(data, "SkiResortIcons"), md5 = (f) => crypto.createHash("md5").update(fs.readFileSync(f)).digest("hex");
    if (write && /Cities Skylines II/i.test(data) && /Cities2\.exe/i.test(require("child_process").execFileSync("tasklist", ["/FI", "IMAGENAME eq Cities2.exe"], { encoding: "utf8" }))) die("Cities2 runs. Close the game first.");
    const todo = [];
    let same = 0;
    for (const r of ICONS) {
        if (r.manifest) continue;
        const off = Object.keys(switches.SWITCHES).find((s) => switches.SWITCHES[s].includes(r.icon) && !on.includes(s));
        if (off) { console.log(`${r.icon}: waits for --with ${off}`); continue; }
        for (const n of [r.icon, r.icon + "Card"]) {
            const from = path.join(NEW, n + ".png"), to = path.join(live, n + ".png"), old = path.join(MIRROR, "SkiResortIcons", n + ".png");
            for (const f of [from, to, to + ".cid", old]) if (!fs.existsSync(f)) die("missing " + f);
            if (md5(to + ".cid") !== md5(old + ".cid")) die(`${n}.png.cid differs from the mirror`);
            if (md5(to) === md5(from)) { same++; continue; }
            if (md5(to) !== md5(old)) die(`${n}.png in the library is neither the old nor the new picture`);
            todo.push({ n, from, to });
        }
    }
    if (write && todo.length) {
        if (fs.existsSync(back)) die(`${back} is there already: move it away or give another --back`);
        fs.mkdirSync(back, { recursive: true });
        for (const t of todo) { fs.copyFileSync(t.to, path.join(back, t.n + ".png")); fs.copyFileSync(t.from, t.to); }
        for (const t of todo) if (md5(t.to) !== md5(t.from)) die(`${t.n}.png was not written`);
        console.log("backup: " + back);
    }
    for (const t of todo) console.log(`${write ? "replaced" : "to replace"}  ${t.n}.png`);
    console.log(`icons: ${todo.length} ${write ? "replaced" : "to replace"}, ${same} already new`);
} else die("--commands or --install, see the head of this file");
