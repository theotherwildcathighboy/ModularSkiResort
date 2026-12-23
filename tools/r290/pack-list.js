#!/usr/bin/env node
/*
 * The prefab list of a TEST pack: tools/shipped-prefabs.json plus every owned prefab not frozen yet (all rights reserved, see LICENSE).
 *   node tools/r290/pack-list.js --data <ImportedData>      writes assets/staging/r290/pack-list.json (git-ignored)
 * The frozen list itself is not touched: freeze-shipped.ps1 adds the new rows on release day. Same ownership rule as that script.
 * Exit: 0 written, 1 a prefab cannot be read, or a frozen row is missing or has another id.
 */
"use strict";
const fs = require("fs");
const path = require("path");

const data = process.argv[process.argv.indexOf("--data") + 1];
if (!process.argv.includes("--data") || !fs.existsSync(data)) { console.error("pack-list: --data <ImportedData>"); process.exit(1); }
const repo = path.resolve(__dirname, "..", "..");
const LIB = "c030ee3ff256df91";
const list = JSON.parse(fs.readFileSync(path.join(repo, "tools", "shipped-prefabs.json"), "utf8").replace(/^\uFEFF/, ""));
function walk(rel) {
    return fs.readdirSync(path.join(data, rel), { withFileTypes: true }).flatMap((e) => (e.isDirectory() ? walk(`${rel}/${e.name}`) : [`${rel}/${e.name}`]));
}
const owned = (d) => d.startsWith("Ski") || d === "FixedGripChairLift";
const files = fs.readdirSync(data).filter(owned).flatMap(walk)
    .concat(fs.readdirSync(path.join(data, LIB), { withFileTypes: true }).filter((e) => e.name.startsWith("Ski"))
        .flatMap((e) => (e.isDirectory() ? walk(`${LIB}/${e.name}`) : [`${LIB}/${e.name}`])))
    .filter((f) => f.endsWith(".Prefab"));
const live = new Map();
let bad = 0;
for (const file of files) {
    const t = fs.readFileSync(path.join(data, file), "utf8");
    const type = (t.match(/"\$type":\s*"0\|Game\.Prefabs\.(\w+), Game"/) || [])[1], name = (t.match(/^ {4}"name":\s*"([^"]+)"/m) || [])[1];
    if (!type || !name || !fs.existsSync(path.join(data, file + ".cid"))) { console.log(`FAIL  ${file}: no type, name or .cid`); bad++; continue; }
    if (type !== "RenderPrefab") live.set(`${type}:${name}`, { name, type, cid: fs.readFileSync(path.join(data, file + ".cid"), "utf8").trim(), file });
}
for (const p of list.prefabs) {
    const k = `${p.type}:${p.name}`, l = live.get(k);
    if (!l || l.cid !== p.cid) { console.log(`FAIL  frozen ${k} is ${l ? "another id" : "missing"}`); bad++; }
    live.delete(k);
}
const extra = [...live.values()].sort((a, b) => (a.name < b.name ? -1 : 1));
for (const e of extra) console.log(`add   ${e.type} ${e.name}`);
if (!bad) {
    const out = path.join(repo, "assets", "staging", "r290", "pack-list.json");
    fs.mkdirSync(path.dirname(out), { recursive: true });
    fs.writeFileSync(out, JSON.stringify({ comment: "test pack only", prefabs: list.prefabs.concat(extra) }, null, 1));
}
console.log(`pack-list: ${list.prefabs.length} frozen + ${extra.length} new, ${bad} failing` + (bad ? ", nothing written" : " -> assets/staging/r290/pack-list.json"));
process.exit(bad ? 1 : 0);
