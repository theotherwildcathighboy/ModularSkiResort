#!/usr/bin/env node
/*
 * After the import of the new looks, with the game closed: swap, then color, then surfaces (all rights reserved, see LICENSE).
 *   node tools/r366/after-import.js [--with gondola,pump,riser,tram] [--lists 1,2,3,fgtop]    rehearsal on a copy, changes nothing in the library
 *   ... --write                                    the same rehearsal, then the library. Backups go to --back <folder> (default: under CS2-mods-aside)
 * The copy holds the prefabs, surfaces and names of the library, not its textures. Each write must change as many files as in the rehearsal,
 * and a second look must find nothing left to change. The run stops at the first difference and prints what it wrote until then.
 * The list fgtop (fixed-grip top station) runs only when --lists names it.
 * Parts that get their yes later go in with --lists 3 --with <parts>. List 1 again would bring back the old color for a moment.
 * --data <ImportedData> and --imports <folder with the manifests> take other places than the game's and assets/import.
 */
"use strict";
const fs = require("fs");
const os = require("os");
const path = require("path");
const { spawnSync } = require("child_process");
const switches = require("./switches");

const repo = path.resolve(__dirname, "..", "..");
const arg = (n) => { const i = process.argv.indexOf(n); return i < 0 ? null : process.argv[i + 1]; };
const LIB = "c030ee3ff256df91";
const data = path.resolve(arg("--data") || path.join(os.homedir(), "AppData", "LocalLow", "Colossal Order", "Cities Skylines II", "ImportedData"));
const back = path.resolve(arg("--back") || path.join(os.homedir(), "Documents", "CS2-mods-aside", "r366-backup"));
const imports = path.resolve(arg("--imports") || path.join(repo, "assets", "import"));
const write = process.argv.includes("--write");
const on = switches.parse(arg("--with"));
const picked = (arg("--lists") || "1,2,3").split(",");
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "r366-after-"));
const wrote = [];

const walk = (d) => fs.existsSync(d) ? fs.readdirSync(d, { withFileTypes: true }).flatMap((e) => e.isDirectory() ? walk(path.join(d, e.name)) : [path.join(d, e.name)]) : [];
function stop(m) {
    console.error("\nSTOP  " + m);
    report();
    fs.rmSync(tmp, { recursive: true, force: true });
    process.exit(1);
}
function report() {
    const n = wrote.reduce((s, w) => s + w.files.length, 0);
    console.log(n ? `\n${n} files of the library were changed. Their old state:` : "\nThe library was not changed.");
    for (const w of wrote) {
        console.log(`  ${w.what}: ${w.files.length} files, ${w.folder}`);
        for (const f of w.files) console.log("    " + path.relative(w.folder, f));
    }
}
function run(what, tool, args, count) {
    const r = spawnSync(process.execPath, [path.join(repo, "tools", tool), ...args], { encoding: "utf8", maxBuffer: 1 << 28 });
    const text = (r.stdout || "") + (r.stderr || "");
    process.stdout.write(text.replace(/^(?=.)/gm, "      "));
    if (r.status !== 0) stop(`${what}: exit ${r.status}`);
    if (!count) return null;
    const m = text.match(count);
    if (!m) stop(`${what}: no count in its output`);
    return +m[1];
}

if (!fs.existsSync(path.join(data, LIB))) stop(`no ${LIB} in ${data}`);
for (const n of picked) if (!["1", "2", "3", "fgtop"].includes(n)) stop(`--lists ${n}: not 1, 2, 3 or fgtop`);
const read = (f) => JSON.parse(fs.readFileSync(path.join(__dirname, f), "utf8"));
const lists = [["1", "swaps.json", ""], ["fgtop", "swaps-fgtop.json", "-fgtop"], ["2", "swaps-detach.json", "-detach"], ["3", "swaps-next.json", "-next"]].filter(([n]) => picked.includes(n)).map(([n, spec, tail]) => {
    const s = read(spec), only = switches.objects(s, on);
    return { n, spec, tail, only, to: s.swaps.filter((r) => only.includes(r.object)).map((r) => r.to) };
});
const meshes = lists.flatMap((l) => l.to);
const shares = { shares: read("shares-next.json").shares.filter((s) => meshes.includes(s.surface)) };
const shareFile = path.join(tmp, "shares.json");
fs.writeFileSync(shareFile, JSON.stringify(shares));
console.log(`library ${data}\nswitches on: ${on.join(", ") || "none"}`);
for (const l of lists) console.log(`list ${l.n}: ${l.only.length} objects`);
console.log(`surfaces: ${shares.shares.map((s) => s.surface).join(", ") || "none"}`);
for (const s of shares.shares)
    if (!fs.readdirSync(path.join(data, LIB)).some((f) => f.startsWith(s.surface + "_") && /^[0-9a-f]{32}\.Surface$/.test(f.slice(s.surface.length + 1)))) stop(`${s.surface} has no surface in the library: it was not imported`);
if (write) for (const b of ["", "-fgtop", "-detach", "-next", "-color", "-surfaces"]) if (fs.existsSync(back + b)) stop(`${back + b} is there already: move it away or give another --back`);

// one pass over a library: returns the number of changed files of each step
function pass(where, backup, expect) {
    const counts = [], real = expect !== null;
    const step = (what, tool, args, folder, count, again) => {
        console.log(`\n${real ? "WRITE" : "rehearsal"}  ${what}`);
        const left = () => again(run(`${what}, second look`, tool, args, count));
        const n = run(what, tool, [...args, ...(tool === "surface-retarget.js" ? [] : ["--write"]), "--backup", folder], tool === "surface-retarget.js" ? null : count);
        const files = walk(folder);
        if (real && files.length) wrote.push({ what, folder, files });
        if (n !== null && n !== files.length) stop(`${what}: ${n} files changed, ${files.length} in the backup`);
        counts.push(files.length);
        if (real && files.length !== expect[counts.length - 1]) stop(`${what}: ${files.length} files changed, ${expect[counts.length - 1]} in the rehearsal`);
        left();
    };
    for (const l of lists)
        step(`swap of list ${l.n}`, "letter-swap.js", ["--spec", path.join(__dirname, l.spec), "--data", where, "--imports", imports, "--only", l.only.join(",")],
            backup + l.tail, /, (\d+) (?:changed|to change)/, (n) => { if (n) stop(`list ${l.n}: ${n} files still to change after the write`); });
    step("steel color", "steel-color.js", ["--data", where], backup + "-color", /, (\d+) (?:changed|to change)/,
        (n) => { if (n) stop(`color: ${n} files still to change after the write`); });
    if (shares.shares.length) {
        const args = ["--spec", shareFile, "--dir", path.join(where, LIB)];
        step("surfaces", "surface-retarget.js", args, backup + "-surfaces", null, () => run("surfaces, check", "surface-retarget.js", [...args, "--check"]));
    }
    return counts;
}

const copy = path.join(tmp, "data");
for (const f of walk(data)) {
    const to = path.join(copy, path.relative(data, f));
    const name = /\.(Prefab|Surface|cid)$/.test(f) ? "copy" : /\.Texture$/.test(f) ? "empty" : null;
    if (!name) continue;
    fs.mkdirSync(path.dirname(to), { recursive: true });
    if (name === "copy") fs.copyFileSync(f, to); else fs.writeFileSync(to, "");
}
const counts = pass(copy, path.join(tmp, "back"), null);
console.log(`\nrehearsal done, files changed per step: ${counts.join(", ")}`);
if (write) pass(data, back, counts);
report();
fs.rmSync(tmp, { recursive: true, force: true });
console.log(write ? "DONE" : "Nothing was written. Add --write for the library.");
