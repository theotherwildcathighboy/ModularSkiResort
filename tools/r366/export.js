#!/usr/bin/env node
/*
 * Builds the assets of the new looks with Blender, one after the other, and stops at the first failed check (all rights reserved, see LICENSE).
 *   node tools/r366/export.js --group towers|buildings|cannon|bend [--with gondola,pump,riser,tram]          prints the commands, builds nothing
 *   ... --go [--from <step>] [--only <step,...>]    builds into assets/import. A folder that is there already stops the run, --again replaces it
 * Checks of each step: exit code 0, the PASS line, no validation error, the triangles of the reviewed build, the hash of the shared sheet.
 * --counts: other triangle counts are printed and do not stop the run (after a change of a generator; then correct the list below).
 * One Blender at a time at BelowNormal, started only with 6 GB of free RAM. A step over its time limit is stopped (--minutes <n>: another limit).
 */
"use strict";
const fs = require("fs");
const os = require("os");
const path = require("path");
const { spawn, execFileSync } = require("child_process");
const switches = require("./switches");

const repo = path.resolve(__dirname, "..", "..");
const gen = path.join(repo, "assets", "blender");
const imp = path.join(repo, "assets", "import");
const arg = (n) => { const i = process.argv.indexOf(n); return i < 0 ? null : process.argv[i + 1]; };
const has = (n) => process.argv.includes(n);
const die = (m) => { console.error("FAIL  " + m); process.exit(1); };
const BLENDER = arg("--blender") || "C:/Program Files (x86)/Steam/steamapps/common/Blender/blender.exe";
const FREE_GB = 6;
const X = path.resolve(arg("--scratch") || path.join(repo, "assets", "staging", "r366-scratch"));   // lodges: sheet, sheet owner, sign sets

// ---- the steps: id, script, arguments, where the asset lands, triangles per level, optional: hash, scratch (copied to `to` afterwards), minutes
const words = (s) => s.split(" ").filter(Boolean);
const into = (...p) => path.join(imp, ...p);
const LODGE = words("--tiled --weather-level auto --window-kit v2 --door-kit v2 --fittings v1 --structure v1 --trim v1 --slots v2 --ridge v2 --flags v2 " +
    "--p1-gear firewood --texpass v1 --cull v2 --look built");
const SHEET = "34668ae0a2fe3425";

function tower(variant, letter, tris, more = "", skinned = true) {
    return { id: variant + letter, script: "lift_tower.py", asset: `SkiLiftTower${variant}${letter}`, dir: into("towers", letter), tris,
        args: [...words(`--variant ${variant} --letter ${letter}`), ...(skinned ? ["--skinned"] : []), ...words(`--look built ${more} --texpass v1 --out`), into("towers", letter), "--export"] };
}
const twin = (key, tris) => ({ id: key + "B", script: "lift_tower.py", asset: `SkiLiftTower${key}B`, dir: into("towers", "S"), tris,
    pass: /^\[twin\] validate_asset_folder \S+: 0 errors/m, args: words(`--twin ${key} --letter B --look built --member-letter S --export`) });
const head = (key, tris) => ({ id: key + "W", script: "lift_head.py", asset: `SkiLiftTower${key}W`, dir: into("towers", "V"), tris,
    args: words(`--keys ${key} --letter W --look built --member-letter V --export`) });
function lodge(id, asset, letter, tris, more, extra) {
    const scratch = path.join(X, extra.sub || "");
    return { id, script: "lodge.py", asset, scratch, tris, hash: extra.hash || SHEET, dir: extra.dir && into(extra.dir, letter), minutes: extra.minutes,
        args: [...words(more), "--letter", letter, "--out", scratch, "--signset-out", path.join(X, "signs", "B"), ...LODGE] };
}
const detach = (kind, more, letter, family, asset, tris) => ({ id: asset, script: "lift_terminal_detach.py", asset, dir: into("stations", family, letter), tris,
    args: words(`--kind ${kind} --letter ${letter} --look shell --finish --lods --thin-rope --no-preview --texpass v1 --emblem mark --sign-plate pictogram ${more} --export`) });
const fixed = (kind, asset, letter, more, tris) => ({ id: asset, script: "lift_terminal.py", asset, dir: into("stations", "fixedgrip", letter), tris,
    args: [...words(`--gen M --kind ${kind} --name ${asset} --finish --lods --texpass v1 --identity built --wheels v2 --emblem mark --sign-plate pictogram`), ...more, "--out",
        into("stations", "fixedgrip", letter)] });
const OWNER = "--sheet-owner-keyword CommercialHigh";
const FOREIGN = [`${OWNER} --sheet-owner-letter L --sheet-dir`, path.join(X, "_SkiTileSheetL")];
const foreign = (s) => { s.args.push(...words(FOREIGN[0]), FOREIGN[1]); return s; };

const GROUPS = {
    towers: () => [
        tower("FG8", "S", [3556, 1324, 380]), tower("FG12", "S", [3888, 1324, 380]), tower("FG16", "S", [4250, 1324, 380]), tower("FG20", "S", [4368, 1324, 380]),
        tower("ET62", "S", [3404, 1324, 366], "--hosted-lane 5.24 --tipsign --wheels v2"), tower("ET68", "S", [3092, 1324, 380], "", false),
        twin("FG8Hold", [3556, 1324, 378]), twin("FG8Combo", [3556, 1324, 378]), twin("FG8Break", [5220, 1548, 378]),
        twin("FG12Hold", [3888, 1324, 378]), twin("FG12Combo", [3888, 1324, 378]), twin("FG12Break", [5552, 1548, 378]),
        twin("FG16Hold", [4250, 1324, 380]), twin("FG16Combo", [4250, 1324, 380]), twin("FG16Break", [5914, 1548, 380]), twin("FG20Break", [6032, 1548, 380]),
        { id: "6S", script: "lift_chair.py", asset: "SkiLiftChair6S", dir: into("chairs", "S"), tris: [504, 200, 78],
            args: [...words("--style tr --split --envelope --look bail --letter S --plate-number= --texpass v1 --verify --out"), into("chairs", "S")] },
        tower("DQ10", "V", [3918, 1664, 400]), tower("DQ12", "V", [4198, 1664, 400]), tower("DQ14", "V", [4274, 1664, 400]),
        tower("DQ16", "V", [4322, 1664, 400]), tower("DQ18", "V", [4554, 1664, 400]), tower("DQ20", "V", [4650, 1664, 400]),
        tower("ETDQ", "V", [3490, 1480, 400], "", false),
        head("DQ10", [4118, 1798, 400]), head("DQ12", [4398, 1798, 400]), head("DQ14", [4474, 1798, 400]), head("DQ16", [4522, 1798, 400]),
        head("DQ18", [4754, 1798, 400]), head("DQ20", [4850, 1798, 400]), head("DQ10Hold", [4144, 1798, 400]), head("DQ10Combo", [4126, 1798, 400]),
        head("DQ12Hold", [4424, 1798, 400]), head("DQ12Combo", [4406, 1798, 400]), head("DQ16Hold", [4548, 1798, 400]), head("DQ20Hold", [4858, 1798, 400]),
    ],
    buildings: (on) => [
        fixed("drive", "SkiLiftBaseStationU", "U", words("--thin-rope --no-hosted-tower --rig --comm-arm"), [9936, 3182, 500]),
        fixed("return", "SkiLiftTopStationV", "V", ["--rig", "--rig-hosted", into("towers", "Q", "SkiLiftTowerET62Q"), "--runout", "r147"], [3578, 1344, 153]),
        detach("base", "--no-hosted-tower", "I", "detachable", "SkiDQBaseStationI", [10906, 2085, 437]),
        detach("top", "", "I", "detachable", "SkiDQTopStationI", [10032, 2141, 420]),
        ...(on.includes("gondola") ? [
            detach("base", "--gondola --hall-frame light --seam --through --rope-knuckle --no-hosted-tower --back r130", "J", "gondola", "SkiGondolaBaseStationJ", [10308, 2453, 489]),
            detach("top", "--gondola --hall-frame light --seam --through --rope-knuckle --wx-mast flange", "J", "gondola", "SkiGondolaTopStationJ", [10334, 2315, 488]),
        ] : []),
        lodge("sheet", "SkiSchoolCommercialHighL", "L", [7362, 1106, 408], "--recipe school --glass win --interior-keyword CommercialHigh", { minutes: 45 }),
        lodge("aframe", "SkiLodgeAFrameCommercialHighL", "L", [14489, 1828, 500], `--recipe L1 --glass win --interior-keyword CommercialHigh ${OWNER}`, { dir: "lodges" }),
        lodge("mid", "SkiLodgeChaletCommercialHighL", "L", [12773, 2613, 499], `--recipe L3 --glass win --interior-keyword CommercialHigh ${OWNER}`, { dir: "buildings" }),
        lodge("summit", "SkiLodgeSwankyTopCommercialHighL", "L", [13977, 2557, 445], `--recipe L4 --glass win --interior-keyword CommercialHigh ${OWNER}`, { dir: "buildings" }),
        lodge("school", "SkiSchoolL", "L", [7658, 1148, 376], "--recipe school --glass gls", { sub: "school", dir: "buildings", hash: "515d416f2c7da8a5", minutes: 45 }),
        ...(on.includes("pump") ? [foreign(lodge("pump", "SkiPumpHouseIndustrialB", "B", [3000, 775, 372], "--recipe pumphouse --glass win --far-win lod12", { dir: "buildings" }))] : []),
        foreign(lodge("grand", "SkiLodgeSwankyBottomResidentialLowQ", "Q", [34728, 8177, 796], "--recipe L5 --interior-keyword ResidentialLow --tower-boards walnut --tower-trim truss " +
            "--clock-hands bones --room-seed SkiLodgeSwankyBottomCommercialHighL --hall-rooms bays", { dir: "buildings", minutes: 20 })),
        ...(on.includes("tram") ? [{ id: "tram", script: "tram_station.py", asset: "SkiTramTopStationG", scratch: path.join(X, "tram"), dir: into("stations", "tram", "G"),
            tris: [13758, 5000, 455], hash: "110eccd531764bad", before: tramMaps, minutes: 20,
            args: [...words("--role top --name SkiTramTopStationG --look built --texpass stone --finish --lods --atlas 2048 --tiled --emblem mark --export --out"), path.join(X, "tram")] }] : []),
        ...(on.includes("riser") ? [{ id: "riser", script: "pump_riser.py", asset: "SkiPumpRiserB", dir: into("props", "B"), tris: [548, 246, 109],
            args: [...words("--look built --letter B --out"), into("props", "B")] }] : []),
    ],
    cannon: () => [{ id: "cannon", script: "avalanche_cannon.py", asset: "SkiAvalancheCannon", dir: into("buildings", "A"), tris: [3103, 1529, 489],
        args: ["--out", into("buildings", "A")] }],
    bend: () => [{ id: "bend", script: "gondola_mid_bend.py", asset: "SkiGondolaMidBend", dir: into("props", "A"), tris: [2284, 1132, 336],
        args: ["--out", into("props", "A")] }],
};

// the tram top draws the sheet of base H: its maps must lie beside the build under the name of letter G. Git ignores maps, so they are looked for in every checkout
function tramMaps() {
    const H = "SkiTramBaseStationH", rel = path.join("assets", "import", "stations", "tram", "H", H);
    const files = JSON.parse(fs.readFileSync(path.join(repo, rel, H + ".manifest.json"), "utf8")).files;
    const trees = execFileSync("git", ["-C", repo, "worktree", "list", "--porcelain"], { encoding: "utf8" }).split(/\r?\n/).filter((l) => l.startsWith("worktree ")).map((l) => l.slice(9));
    const maps = ["BaseColor", "Normal", "MaskMap", "ControlMask", "Emissive"].map((m) => `${H}_${m}.png`);
    const from = trees.map((t) => path.join(t, rel)).find((d) => maps.every((m) => fs.existsSync(path.join(d, m)) && sha1(path.join(d, m)) === files[m].sha1));
    if (!from) die(`tram: no checkout holds the maps of ${H} as its manifest lists them`);
    const to = path.join(X, "tram", "SkiTramBaseStationG");
    fs.mkdirSync(to, { recursive: true });
    for (const m of maps) fs.copyFileSync(path.join(from, m), path.join(to, m.replace(H, "SkiTramBaseStationG")));
}
const sha1 = (f) => require("crypto").createHash("sha1").update(fs.readFileSync(f)).digest("hex");

// ---- running ------------------------------------------------------------------------------------------------------------------------
const wait = (ms) => new Promise((r) => setTimeout(r, ms));
const blenderRuns = () => /blender\.exe/i.test(execFileSync("tasklist", ["/FI", "IMAGENAME eq blender.exe"], { encoding: "utf8" }));

async function run(step, limit, log) {
    let said = false;
    while (blenderRuns() || os.freemem() < FREE_GB * 2 ** 30) {
        if (!said) console.log(`      waiting: ${blenderRuns() ? "another Blender runs" : (os.freemem() / 2 ** 30).toFixed(1) + " GB free"}`);
        said = true;
        await wait(5000);
    }
    const fd = fs.openSync(log, "w");
    const p = spawn(BLENDER, ["--background", "--factory-startup", "-t", arg("--threads") || "4", "--python-exit-code", "1", "--python", path.join(gen, step.script), "--", ...step.args],
        { cwd: gen, stdio: ["ignore", fd, fd], windowsHide: true });
    if (p.pid) os.setPriority(p.pid, os.constants.priority.PRIORITY_BELOW_NORMAL);
    let late = false;
    const timer = setTimeout(() => { late = true; p.kill(); }, limit * 60000);
    const code = await new Promise((r) => { p.on("exit", r); p.on("error", (e) => { console.error(String(e)); r(-1); }); });
    clearTimeout(timer);
    fs.closeSync(fd);
    return late ? "late" : code;
}

// git holds the manifests: paths in the repo become relative, others under the home folder start with %USERPROFILE%
function relativePaths(manifest) {
    const home = fs.realpathSync.native(os.homedir());
    const text = fs.readFileSync(manifest, "utf8").replace(/"[A-Za-z]:(?:\\\\|\/)(?:[^"\\]|\\.)*"/g, (m) => {
        let p = path.resolve(JSON.parse(m));
        const tail = [];
        for (let up = p; ; up = path.dirname(up)) {                    // the 8.3 name of the home folder, also when the end of the path is gone
            if (fs.existsSync(up)) { p = path.join(fs.realpathSync.native(up), ...tail); break; }
            if (path.dirname(up) === up) break;
            tail.unshift(path.basename(up));
        }
        const under = (root) => p.toLowerCase().startsWith(root.toLowerCase() + path.sep);
        const out = under(repo) ? path.relative(repo, p) : under(home) ? "%USERPROFILE%" + p.slice(home.length) : null;
        return out === null ? m : JSON.stringify(out.replace(/\\/g, "/"));
    });
    JSON.parse(text);
    fs.writeFileSync(manifest, text);
}

function check(step, started, code, log) {
    const text = fs.readFileSync(log, "utf8"), bad = [];
    if (code === "late") return [`over its time limit, stopped`];
    if (code !== 0) bad.push(`exit code ${code}`);
    if (!(step.pass || /^(\[\w+\] )?PASS /m).test(text)) bad.push("no PASS line");
    const err = text.split(/\r?\n/).find((l) => /^\S*(Error|Exception)\b.*:/.test(l) && !/Not freed/.test(l));
    if (err) bad.push(err.slice(0, 300));
    const dir = path.join(step.scratch || step.dir, step.asset), mf = path.join(dir, step.asset + ".manifest.json");
    if (!fs.existsSync(mf)) return bad.concat(`${path.relative(repo, mf)} was not written`);
    if (fs.statSync(mf).mtimeMs < started) bad.push("the manifest is older than this run");
    const man = JSON.parse(fs.readFileSync(mf, "utf8")), tris = [0, 1, 2].map((k) => man.tris[k] !== undefined ? man.tris[k] : man.tris["LOD" + k]);
    if (tris.join() !== step.tris.join()) {
        const m = `triangles ${tris.join(" / ")}, the reviewed build has ${step.tris.join(" / ")}`;
        if (has("--counts")) console.log("      NEW   " + m); else bad.push(m);
    }
    const hash = step.hash && (((man.tiled || {}).sheet || {}).hash);
    if (step.hash && hash !== step.hash) bad.push(`sheet hash ${hash}, not ${step.hash}`);
    for (const [f, rec] of Object.entries(man.files)) {
        const p = path.join(dir, f);
        if (!fs.existsSync(p)) bad.push(`${f} is missing`); else if (!f.endsWith(".json") && sha1(p) !== rec.sha1) bad.push(`${f} differs from the manifest`);
    }
    return bad;
}

(async () => {
    const group = arg("--group");
    if (!GROUPS[group]) die("give --group towers, buildings, cannon or bend");
    const on = switches.parse(arg("--with"));
    if (on.length && group !== "buildings") die("--with belongs to --group buildings");
    let steps = GROUPS[group](on);
    for (const n of ["--from", "--only"]) for (const s of (arg(n) || "").split(",").filter(Boolean)) if (!steps.some((x) => x.id === s)) die(`${n} ${s}: the steps are ${steps.map((x) => x.id).join(", ")}`);
    if (arg("--from")) steps = steps.slice(steps.findIndex((s) => s.id === arg("--from")));
    if (arg("--only")) steps = steps.filter((s) => arg("--only").split(",").includes(s.id));
    const git = (...a) => execFileSync("git", ["-C", repo, ...a], { encoding: "utf8" }).trim();
    const dirty = git("status", "--porcelain", "--", "assets/blender", "assets/materials");
    console.log(`${steps.length} steps from commit ${git("log", "-1", "--format=%h", "--", "assets/blender")} (assets/blender)${dirty ? ", WITH UNCOMMITTED CHANGES" : ""}`);
    if (!has("--go")) {
        for (const s of steps) console.log(`\n${s.id}  -> ${s.dir ? path.relative(repo, path.join(s.dir, s.asset)) : "scratch only"}  ${s.tris.join(" / ")}\n  ${s.script} -- ${s.args.map((a) => /[\s]/.test(a) ? `"${a}"` : a).join(" ")}`);
        console.log("\ndry run, nothing built. --go builds.");
        return;
    }
    if (dirty) die("assets/blender has uncommitted changes: commit first, so that the export can be repeated\n" + dirty);
    if (!fs.existsSync(path.join(repo, "assets", "textures"))) die("assets/textures is missing: link it to the main checkout (cmd /c mklink /J)");
    if (steps.some((s) => /^lift_(tower|head)/.test(s.script)) && !fs.existsSync(path.join(repo, "assets", "external", "kagelok-chair-lift", "source")))
        die("assets/external/kagelok-chair-lift/source is missing: link it to the main checkout (cmd /c mklink /J)");
    for (const s of steps) if (s.dir && !has("--again") && fs.existsSync(path.join(s.dir, s.asset))) die(`${path.relative(repo, path.join(s.dir, s.asset))} is there already: --from the next step, or --again`);
    const logs = path.join(repo, "assets", "staging", "r366-logs");
    fs.mkdirSync(logs, { recursive: true });
    for (const [k, s] of steps.entries()) {
        const log = path.join(logs, s.id + ".log"), limit = Number(arg("--minutes") || s.minutes || 10);
        console.log(`${new Date().toTimeString().slice(0, 8)}  ${k + 1}/${steps.length} ${s.id}`);
        fs.mkdirSync(s.scratch || s.dir, { recursive: true });
        if (s.before) s.before();
        const started = Date.now() - 1000, code = await run(s, limit, log), bad = check(s, started, code, log);
        if (bad.length) { for (const b of bad) console.error("FAIL  " + b); die(`${s.id} stopped the run after ${((Date.now() - started) / 60000).toFixed(1)} min, log ${path.relative(repo, log)}`); }
        if (s.scratch && s.dir) {
            const to = path.join(s.dir, s.asset);
            fs.rmSync(to, { recursive: true, force: true });
            fs.cpSync(path.join(s.scratch, s.asset), to, { recursive: true });
            relativePaths(path.join(to, s.asset + ".manifest.json"));
        }
        console.log(`      PASS  ${((Date.now() - started) / 60000).toFixed(1)} min${s.dir ? "  " + path.relative(repo, path.join(s.dir, s.asset)) : ""}`);
    }
    console.log(`${steps.length} steps, all checks held`);
})();
