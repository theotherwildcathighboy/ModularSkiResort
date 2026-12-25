#!/usr/bin/env node
/*
 * Lays the 9 asset folders of the T-bar import side by side (all rights reserved, see LICENSE).
 *   node tools/r341/import-folder.js            check the sources against their manifests, change nothing
 *   node tools/r341/import-folder.js --write    also write them to assets/staging/r341/import (git-ignored)
 * The towers draw the shipped maps of SkiLiftTowerFG8P, the hanger and the stick those of SkiLiftChair6O. The Editor shares maps
 * only inside one import action, so one asset of each group (41A, HangerA) gets four flat 512 px placeholders here and the others
 * share them. After the import tools/surface-retarget.js points every surface at the shipped maps (tools/surface-shares.json).
 * Exit: 0 ok, 1 a source is missing or differs from its manifest, or the target holds something else.
 */
"use strict";
const fs = require("fs");
const path = require("path");
const crypto = require("crypto");
const zlib = require("zlib");

const repo = path.resolve(__dirname, "..", "..");
const target = path.join(repo, "assets", "staging", "r341", "import");
const write = process.argv.includes("--write");
const groups = [
    { dir: "assets/import/towers/P", names: ["SkiTBarTower41A", "SkiTBarTower44A", "SkiTBarTower48A", "SkiTBarTower41HoldA", "SkiTBarTower44HoldA"], placeholders: true },
    { dir: "assets/import/chairs/O", names: ["SkiTBarHangerA", "SkiTBarStickA"], placeholders: true },
    { dir: "assets/import/stations/tbar/A", names: ["SkiTBarBaseA", "SkiTBarTopA"], placeholders: false },
];
const FLAT = { BaseColor: [200, 200, 200, 255], Normal: [128, 128, 255, 255], MaskMap: [0, 0, 0, 100], ControlMask: [0, 0, 0, 0] };
const sha1 = (b) => crypto.createHash("sha1").update(b).digest("hex");

function flatPng(rgba, n) {
    const chunk = (type, data) => {
        const body = Buffer.concat([Buffer.from(type, "latin1"), data]);
        const out = Buffer.alloc(body.length + 8);
        out.writeUInt32BE(data.length, 0);
        body.copy(out, 4);
        out.writeUInt32BE(zlib.crc32(body) >>> 0, body.length + 4);
        return out;
    };
    const head = Buffer.alloc(13);
    head.writeUInt32BE(n, 0); head.writeUInt32BE(n, 4); head[8] = 8; head[9] = 6;
    const row = Buffer.concat([Buffer.from([0]), Buffer.concat(Array(n).fill(Buffer.from(rgba)))]);
    return Buffer.concat([Buffer.from([137, 80, 78, 71, 13, 10, 26, 10]), chunk("IHDR", head),
        chunk("IDAT", zlib.deflateSync(Buffer.concat(Array(n).fill(row)))), chunk("IEND", Buffer.alloc(0))]);
}

let bad = 0;
const fail = (m) => { console.log("FAIL  " + m); bad++; };
const plan = new Map();                                       // target path -> bytes
for (const g of groups) {
    const owner = g.names[0];
    for (const name of g.names) {
        const src = path.join(repo, g.dir, name);
        const mf = path.join(src, name + ".manifest.json");
        if (!fs.existsSync(mf)) { fail(`${g.dir}/${name}: no manifest`); continue; }
        const want = JSON.parse(fs.readFileSync(mf, "utf8")).files;
        for (const [f, rec] of Object.entries(want)) {
            const p = path.join(src, f);
            if (!fs.existsSync(p)) { fail(`${name}/${f} is missing: run assets/blender/lift_tbar_finish.py`); continue; }
            let bytes = fs.readFileSync(p);
            // git may check settings.json out with other line ends, the bytes of FBX and PNG are fixed
            if (!f.endsWith(".json") && sha1(bytes) !== rec.sha1) fail(`${name}/${f} differs from the manifest`);
            if (f === "settings.json" && g.placeholders) {
                const s = JSON.parse(bytes.toString("utf8"));
                const shared = {};
                for (const key of Object.keys(s.sharedAssets)) {
                    const map = /_(BaseColor|ControlMask|MaskMap|Normal)\.png$/.exec(key)[1];
                    if (name === owner && key === `${name}_${map}.png`) continue;      // its own placeholder
                    shared[key] = (name === owner ? "" : `../${owner}/`) + `${owner}_${map}.png`;
                }
                bytes = Buffer.from(JSON.stringify({ ...s, sharedAssets: shared }, null, 2));
            }
            plan.set(path.join(target, name, f), bytes);
        }
        for (const f of fs.readdirSync(src)) if (/\.(fbx|png)$/i.test(f) && !want[f]) fail(`${name}/${f} is not in the manifest`);
        if (g.placeholders && name === owner) {
            for (const [map, rgba] of Object.entries(FLAT)) plan.set(path.join(target, name, `${name}_${map}.png`), flatPng(rgba, 512));
        }
    }
}
if (fs.existsSync(target)) {
    for (const d of fs.readdirSync(target)) {
        const full = path.join(target, d);
        const list = fs.statSync(full).isDirectory() ? fs.readdirSync(full).map((f) => path.join(full, f)) : [full];
        for (const f of list) if (!plan.has(f)) fail(`${path.relative(repo, f)} does not belong to this import: remove it`);
    }
}
if (!bad && write) for (const [p, b] of plan) { fs.mkdirSync(path.dirname(p), { recursive: true }); fs.writeFileSync(p, b); }
const mb = [...plan.values()].reduce((n, b) => n + b.length, 0) / 1e6;
console.log(`import-folder: ${groups.reduce((n, g) => n + g.names.length, 0)} assets, ${plan.size} files, ${mb.toFixed(1)} MB, ${bad} failing, `
    + (bad ? "nothing written" : write ? `written to ${path.relative(repo, target)}` : "check only (--write writes them)"));
process.exit(bad ? 1 : 0);
