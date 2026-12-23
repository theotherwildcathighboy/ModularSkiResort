#!/usr/bin/env node
/*
 * Lays the 14 asset folders of the rope line and bridge shed import side by side (all rights reserved, see LICENSE).
 *   node tools/r290/import-folder.js            check the sources against their manifests, change nothing
 *   node tools/r290/import-folder.js --write    also copy them to assets/staging/r290/import (git-ignored)
 * The shed meshes share "../SkiSnowShed16DeckPieceA/...", so all must be siblings in one import action.
 * Exit: 0 ok, 1 a source is missing or differs from its manifest, or the target holds something else.
 */
"use strict";
const fs = require("fs");
const path = require("path");
const crypto = require("crypto");

const repo = path.resolve(__dirname, "..", "..");
const target = path.join(repo, "assets", "staging", "r290", "import");
const write = process.argv.includes("--write");
const sources = [
    ["assets/import/fences/A", ["SkiRopeLineA", "SkiRopePostA"]],
    ["assets/import/snowshed/DeckA", ["08", "16", "24"].flatMap((w) => ["DeckPieceA", "DeckPortalRA", "DeckPortalLA", "JointBoxA"].map((p) => `SkiSnowShed${w}${p}`))],
];
const sha1 = (p) => crypto.createHash("sha1").update(fs.readFileSync(p)).digest("hex");
let bad = 0, files = 0, bytes = 0;
const fail = (m) => { console.log("FAIL  " + m); bad++; };
const plan = [];
for (const [dir, names] of sources) {
    for (const name of names) {
        const src = path.join(repo, dir, name);
        const mf = path.join(src, name + ".manifest.json");
        if (!fs.existsSync(mf)) { fail(`${dir}/${name}: no manifest`); continue; }
        const want = JSON.parse(fs.readFileSync(mf, "utf8")).files;
        for (const [f, rec] of Object.entries(want)) {
            const p = path.join(src, f);
            if (!fs.existsSync(p)) { fail(`${name}/${f} is missing: run the generator named in the manifest`); continue; }
            // git may check settings.json out with other line ends, the bytes of FBX and PNG are fixed
            if (!f.endsWith(".json") && sha1(p) !== rec.sha1) fail(`${name}/${f} differs from the manifest`);
            files++; bytes += fs.statSync(p).size;
            plan.push([p, path.join(target, name, f)]);
        }
        const extra = fs.readdirSync(src).filter((f) => /\.(fbx|png)$/i.test(f) && !want[f]);
        if (extra.length) fail(`${name}: files outside the manifest: ${extra.join(", ")}`);
    }
}
if (fs.existsSync(target)) {
    const known = new Set(plan.map((p) => p[1]));
    for (const d of fs.readdirSync(target)) {
        const full = path.join(target, d);
        const list = fs.statSync(full).isDirectory() ? fs.readdirSync(full).map((f) => path.join(full, f)) : [full];
        for (const f of list) if (!known.has(f)) fail(`${path.relative(repo, f)} does not belong to this import: remove it`);
    }
}
if (!bad && write) {
    for (const [a, b] of plan) { fs.mkdirSync(path.dirname(b), { recursive: true }); fs.copyFileSync(a, b); }
}
console.log(`import-folder: ${sources.reduce((n, s) => n + s[1].length, 0)} assets, ${files} files, ${(bytes / 1e6).toFixed(1)} MB, ${bad} failing, `
    + (bad ? "nothing written" : write ? `written to ${path.relative(repo, target)}` : "check only (--write copies them)"));
process.exit(bad ? 1 : 0);
