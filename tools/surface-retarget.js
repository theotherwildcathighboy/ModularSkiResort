#!/usr/bin/env node
/*
 * tools/surface-retarget.js - point an imported .Surface at texture assets that already exist (r21 looks, 2026-12-07).
 * Written for this repo (all rights reserved, see LICENSE).
 *
 * Why: the Editor shares a texture set only inside ONE import action (PIPELINE section 5). A building imported later into a
 * family gets its own copy of the family sheet (about 107 MB of BC7 on the GPU). The Grand Lodge K (1.1, T304 windows) is
 * such a building: its LOD0 surface draws the shipped T family sheet (SkiSchoolT) for BaseColor, Normal, ControlMask and
 * Emissive, and its own MaskMap (the canopy fix). The Editor cannot write that, so this script does, after the import.
 *
 * The .Surface format (read from the game's own files, 1.7.0f1): a small binary list of (name, texture id) pairs. Each name is
 * a length byte + "_BaseColorMap" etc., then 0xFF, then the 16 bytes of the texture asset's id. The bytes hold the id of the
 * `<Texture>.Texture.cid` file with the two hex digits of each byte swapped (cid "2f02..." = bytes F2 20 ...). The script only
 * swaps those 16 bytes in place; the file length never changes.
 *
 *   node tools/surface-retarget.js --dir <ImportedData\c030ee3ff256df91> --surface <surface name> \
 *        --set _BaseColorMap=SkiSchoolT_BaseColor --set _NormalMap=SkiSchoolT_Normal ... [--check] [--backup <dir>]
 *
 *   --surface  the surface asset name before the "_<hash>.Surface" part (e.g. SkiLodgeSwankyBottomCommercialHighK);
 *              exactly one file must match.
 *   --set      <slot>=<texture asset name before "_<hash>.Texture">; exactly one texture must match.
 *   --check    change nothing; exit 1 when any slot does not point at its texture yet.
 *   --backup   copy the surface there before the first write.
 * Exit: 0 ok (or already done), 1 a check failed or a name did not resolve.
 */
"use strict";
const fs = require("fs");
const path = require("path");

const argv = process.argv.slice(2);
const opt = { set: [] };
for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    if (a === "--check") opt.check = true;
    else if (a === "--set") opt.set.push(argv[++i]);
    else if (a.startsWith("--")) opt[a.slice(2)] = argv[++i];
}
function fail(msg) { console.error("surface-retarget: " + msg); process.exit(1); }
// --spec <json> (tools/surface-shares.json): [{surface, set: {slot: texture}}]; runs every entry against --dir (the preflight gate
// SURFSHARE uses it with --check). An entry whose surface is not in --dir is skipped with a line.
if (opt.spec) {
    const { execFileSync } = require("child_process");
    const spec = JSON.parse(fs.readFileSync(opt.spec, "utf8"));
    let failed = 0;
    for (const e of spec.shares) {
        const has = fs.existsSync(opt.dir) && fs.readdirSync(opt.dir).some((f) => f.startsWith(e.surface + "_") && f.endsWith(".Surface") && /^[0-9a-f]{32}$/.test(f.slice(e.surface.length + 1, -8)));
        if (!has) { console.log(`skip  ${e.surface}: no .Surface in ${opt.dir}`); continue; }
        const a = [__filename, "--dir", opt.dir, "--surface", e.surface];
        for (const [slot, tex] of Object.entries(e.set)) a.push("--set", `${slot}=${tex}`);
        if (opt.check) a.push("--check");
        if (opt.backup) a.push("--backup", opt.backup);
        try { process.stdout.write(execFileSync(process.execPath, a, { encoding: "utf8" })); }
        catch (err) { process.stdout.write(err.stdout || ""); failed++; }
    }
    console.log(`surface-retarget: ${spec.shares.length} share(s), ${failed} failing`);
    process.exit(failed ? 1 : 0);
}
if (!opt.dir || !opt.surface || opt.set.length === 0) fail("usage: --dir <dir> --surface <name> --set <slot>=<texture> [...] [--check] [--backup <dir>] | --spec <json> --dir <dir> [--check]");

const esc = (s) => s.replace(/[.*+?^${}()|[\]\\]/g, "\\$&");
function one(re, what) {
    const hits = fs.readdirSync(opt.dir).filter((f) => re.test(f));
    if (hits.length !== 1) fail(`${what}: ${hits.length} match(es) in ${opt.dir}: ${hits.join(", ")}`);
    return hits[0];
}
const surfFile = one(new RegExp("^" + esc(opt.surface) + "_[0-9a-f]{32}\\.Surface$"), "surface " + opt.surface);
const surfPath = path.join(opt.dir, surfFile);
const buf = fs.readFileSync(surfPath);
const swap = (b) => ((b & 0x0f) << 4) | (b >> 4);
const idAt = (off) => [...buf.slice(off, off + 16)].map((b) => swap(b).toString(16).padStart(2, "0")).join("");

let bad = 0, wrote = 0;
for (const pair of opt.set) {
    const [slot, tex] = pair.split("=");
    if (!slot || !tex) fail("bad --set " + pair);
    const texFile = one(new RegExp("^" + esc(tex) + "_[0-9a-f]{32}\\.Texture\\.cid$"), "texture " + tex);
    const cid = fs.readFileSync(path.join(opt.dir, texFile), "utf8").trim().toLowerCase();
    if (!/^[0-9a-f]{32}$/.test(cid)) fail(`${texFile}: not a 32-digit id`);
    const key = Buffer.from(slot + "\xff", "latin1");
    const at = buf.indexOf(key);
    if (at < 0 || buf.indexOf(key, at + 1) >= 0) fail(`${surfFile}: slot ${slot} found ${at < 0 ? 0 : "2+"} times`);
    const off = at + key.length;
    const now = idAt(off);
    if (now === cid) { console.log(`ok    ${slot} -> ${tex} (${cid})`); continue; }
    if (opt.check) { console.log(`FAIL  ${slot} -> ${now}, want ${tex} (${cid})`); bad++; continue; }
    if (opt.backup && wrote === 0) {
        fs.mkdirSync(opt.backup, { recursive: true });
        const b = path.join(opt.backup, surfFile);
        if (!fs.existsSync(b)) fs.copyFileSync(surfPath, b);
    }
    for (let i = 0; i < 16; i++) buf[off + i] = swap(parseInt(cid.substr(i * 2, 2), 16));
    console.log(`set   ${slot}: ${now} -> ${tex} (${cid})`);
    wrote++;
}
if (wrote) fs.writeFileSync(surfPath, buf);
console.log(`surface-retarget: ${surfFile}: ${wrote} written, ${bad} failing` + (opt.check ? " (check)" : ""));
process.exit(bad ? 1 : 0);
