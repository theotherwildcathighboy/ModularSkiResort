#!/usr/bin/env node
/*
 * Lays the asset folders of the new looks side by side for one import (all rights reserved, see LICENSE).
 *   node tools/r366/import-folder.js            check the sources against their manifests, change nothing
 *   node tools/r366/import-folder.js --write    also write them to assets/staging/r366/import (git-ignored)
 * --spec <file> takes another list than tools/r366/swaps.json, for example swaps-detach.json; it goes to its own folder.
 * The assets are the "to" names of the list, and its "with" names: plain masts that only lend their maps. The tower twins draw the maps of their member ("../<member>/..."), so
 * all must be siblings in one import action. The A-frame draws the shipped lodge sheet: its LOD0 maps go in as flat 64 px
 * placeholders, and tools/surface-retarget.js points the surface at the shipped sheet after the import.
 * Exit: 0 ok, 1 a source is missing or differs from its manifest, or the target holds something else.
 */
"use strict";
const fs = require("fs");
const path = require("path");
const crypto = require("crypto");
const zlib = require("zlib");

const repo = path.resolve(__dirname, "..", "..");
const at = process.argv.indexOf("--spec");
const specFile = at < 0 ? path.join(__dirname, "swaps.json") : path.resolve(process.argv[at + 1]);
const spec = JSON.parse(fs.readFileSync(specFile, "utf8"));
const target = path.join(repo, "assets", "staging", path.basename(specFile, ".json").replace(/^swaps/, "r366"), "import");
const write = process.argv.includes("--write");
const names = spec.swaps.map((s) => s.to).concat(spec.with || []);
const FLAT = { BaseColor: [200, 200, 200, 255], Normal: [128, 128, 255, 255], MaskMap: [0, 0, 0, 100], ControlMask: [0, 0, 0, 0], Emissive: [0, 0, 0, 255] };
const PLACEHOLDER = /^(SkiLodgeAFrame\w+?)_(BaseColor|Normal|MaskMap|ControlMask|Emissive)\.png$/;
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

const found = new Map();
(function walk(d) {
    if (!fs.existsSync(d)) return;
    for (const e of fs.readdirSync(d, { withFileTypes: true })) {
        if (!e.isDirectory()) continue;
        const p = path.join(d, e.name);
        if (names.includes(e.name) && fs.existsSync(path.join(p, e.name + ".manifest.json"))) {
            if (found.has(e.name)) { console.log(`FAIL  ${e.name} exists twice: ${found.get(e.name)} and ${p}`); process.exit(1); }
            found.set(e.name, p);
        } else walk(p);
    }
})(path.join(repo, "assets", "import"));

let bad = 0;
const fail = (m) => { console.log("FAIL  " + m); bad++; };
const plan = new Map();
for (const name of names) {
    const src = found.get(name);
    if (!src) { fail(`${name}: no folder with a manifest under assets/import`); continue; }
    const want = JSON.parse(fs.readFileSync(path.join(src, name + ".manifest.json"), "utf8")).files;
    for (const [f, rec] of Object.entries(want)) {
        const p = path.join(src, f), ph = f.match(PLACEHOLDER);
        if (ph && ph[1] === name) { plan.set(path.join(target, name, f), flatPng(FLAT[ph[2]], 64)); continue; }
        if (!fs.existsSync(p)) { fail(`${name}/${f} is missing`); continue; }
        const bytes = fs.readFileSync(p);
        if (!f.endsWith(".json") && sha1(bytes) !== rec.sha1) fail(`${name}/${f} differs from the manifest`);
        plan.set(path.join(target, name, f), bytes);
    }
    const s = path.join(src, "settings.json");
    if (!fs.existsSync(s)) { fail(`${name}: no settings.json`); continue; }
    plan.set(path.join(target, name, "settings.json"), fs.readFileSync(s));
    for (const v of Object.values(JSON.parse(fs.readFileSync(s, "utf8")).sharedAssets || {})) {
        const m = v.match(/^\.\.\/([^/]+)\//);
        if (m && !names.includes(m[1])) fail(`${name} shares from ${m[1]}, which is not in this import`);
    }
}
(function walk(d) {
    if (!fs.existsSync(d)) return;
    for (const e of fs.readdirSync(d, { withFileTypes: true })) {
        const p = path.join(d, e.name);
        if (e.isDirectory()) walk(p); else if (!plan.has(p)) fail(`${path.relative(repo, p)} is not part of this import: move it away`);
    }
})(target);
let bytes = 0;
for (const [p, b] of plan) {
    bytes += b.length;
    if (write && !bad) { fs.mkdirSync(path.dirname(p), { recursive: true }); fs.writeFileSync(p, b); }
}
console.log(`${names.length} assets, ${plan.size} files, ${(bytes / 1048576).toFixed(0)} MB, ${bad} failing${write && !bad ? ", written to " + path.relative(repo, target) : ""}`);
process.exit(bad ? 1 : 0);
