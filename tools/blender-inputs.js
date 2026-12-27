#!/usr/bin/env node
/*
 * tools/blender-inputs.js - the git-ignored files the Blender tests read (tools/blender-inputs.json), with the sha1 an asset manifest gives.
 * (default)  one summary line: missing and sha1-differing inputs (exit 0; --strict exits 1 when any is missing or differs).
 * --list  every input and its state.   --fix [--sources=<dir>;<dir>]  copy missing / differing inputs from the known sources.
 * --write <trace.jsonl>  rebuild the list from a `tools/run-blender-tests.ps1 -Trace` run.   --self-test
 * Known sources: the main checkout (from a worktree), then "sources" of the list (a file found by name and manifest sha1).
 * --fix copies a file with a manifest sha1 only when the sha1 matches; it never writes outside this checkout.
 */
"use strict";

const fs = require("fs");
const path = require("path");
const crypto = require("crypto");
const { spawnSync } = require("child_process");

const ROOT = path.resolve(__dirname, "..");
const LIST = path.join(__dirname, "blender-inputs.json");
// Reads outside the repo that matter (anything else, such as Blender's own files or a test's temp folder, is left out).
const EXTERNAL_ROOTS = ["%TEMP%/pltar", "%ProgramFiles(x86)%/Steam/steamapps/common/Cities Skylines II",
  "%USERPROFILE%/AppData/LocalLow/Colossal Order/Cities Skylines II"];

const slash = (p) => p.replace(/\\/g, "/");
const expand = (p) => p.replace(/%([^%]+)%/g, (m, k) => process.env[k] || process.env[k.toUpperCase()] || m);

function sha1(file) {
  return crypto.createHash("sha1").update(fs.readFileSync(file)).digest("hex");
}

function git(args, input) {
  const r = spawnSync("git", args, { cwd: ROOT, encoding: "utf8", input, maxBuffer: 1 << 28 });
  return { code: r.status, out: r.stdout || "", err: r.stderr || "" };
}

/** The main checkout when this one is a linked worktree, else null. */
function mainCheckout() {
  const common = git(["rev-parse", "--path-format=absolute", "--git-common-dir"]).out.trim();
  if (!common) return null;
  const main = path.dirname(common);
  return path.resolve(main).toLowerCase() === ROOT.toLowerCase() ? null : main;
}

const manifestCache = new Map();
/** The sha1 an asset manifest beside the file lists for it, or null. */
function manifestSha1(rel) {
  const dir = path.join(ROOT, path.dirname(rel));
  if (!manifestCache.has(dir)) {
    const m = new Map();
    let names = [];
    try { names = fs.readdirSync(dir).filter((f) => f.endsWith(".manifest.json")); } catch { /* no folder */ }
    for (const f of names) {
      try {
        const files = JSON.parse(fs.readFileSync(path.join(dir, f), "utf8")).files || {};
        for (const [n, rec] of Object.entries(files)) if (rec && rec.sha1) m.set(n.toLowerCase(), rec.sha1);
      } catch { /* a manifest that does not parse lists nothing */ }
    }
    manifestCache.set(dir, m);
  }
  return manifestCache.get(dir).get(path.basename(rel).toLowerCase()) || null;
}

function loadList() {
  return JSON.parse(fs.readFileSync(LIST, "utf8"));
}

function state(list) {
  const rows = [];
  for (const [rel, tests] of Object.entries(list.files || {})) {
    const abs = path.join(ROOT, rel);
    const want = manifestSha1(rel);
    let st = "ok";
    if (!fs.existsSync(abs)) st = "missing";
    else if (want && sha1(abs) !== want) st = "differs";
    rows.push({ rel, kind: "file", want, st, tests });
  }
  for (const [rel, tests] of Object.entries(list.dirs || {})) {
    rows.push({ rel, kind: "dir", want: null, st: fs.existsSync(path.join(ROOT, rel)) ? "ok" : "missing", tests });
  }
  for (const [p, tests] of Object.entries(list.external || {})) {
    rows.push({ rel: p, kind: "external", want: null, st: fs.existsSync(expand(p)) ? "ok" : "missing", tests });
  }
  return rows;
}

function summary(rows) {
  const n = (k, s) => rows.filter((r) => (!k || r.kind === k) && (!s || r.st === s)).length;
  const miss = n(null, "missing"), diff = n(null, "differs");
  const withSha = rows.filter((r) => r.want).length;
  const tests = new Set(rows.filter((r) => r.st !== "ok").flatMap((r) => r.tests));
  const verdict = miss || diff ? "WARN" : "PASS";
  return { miss, diff, verdict, line: `blender-inputs: ${rows.length} input(s) of the Blender tests (${n("file")} files, ${withSha} with a manifest sha1, ` +
    `${n("dir")} folders, ${n("external")} outside the repo): ${miss} missing, ${diff} differ` +
    (tests.size ? `, ${tests.size} test(s) affected` : "") + ` - ${verdict}` + (miss || diff ? " (node tools/blender-inputs.js --fix)" : "") };
}

// ---- --fix ---------------------------------------------------------------------------------------------------------------

function indexByName(roots, names) {
  const idx = new Map();
  const walk = (d, depth) => {
    let ents = [];
    try { ents = fs.readdirSync(d, { withFileTypes: true }); } catch { return; }
    for (const e of ents) {
      const p = path.join(d, e.name);
      if (e.isDirectory()) { if (depth < 12 && e.name !== ".git" && e.name !== "node_modules") walk(p, depth + 1); }
      else if (names.has(e.name.toLowerCase())) {
        if (!idx.has(e.name.toLowerCase())) idx.set(e.name.toLowerCase(), []);
        idx.get(e.name.toLowerCase()).push(p);
      }
    }
  };
  for (const r of roots) if (fs.existsSync(r)) walk(r, 0);
  return idx;
}

function fix(list, extraSources) {
  const rows = state(list).filter((r) => r.kind === "file" && r.st !== "ok");
  const main = mainCheckout();
  const roots = [...(extraSources || []), ...(list.sources || [])].map(expand);
  const idx = rows.some((r) => r.want) ? indexByName(roots, new Set(rows.filter((r) => r.want).map((r) => path.basename(r.rel).toLowerCase()))) : new Map();
  let copied = 0, left = 0;
  for (const r of rows) {
    const dst = path.join(ROOT, r.rel);
    const cands = [];
    if (main) cands.push(path.join(main, r.rel));
    if (r.want) cands.push(...(idx.get(path.basename(r.rel).toLowerCase()) || []));
    let src = null;
    for (const c of cands) {
      if (!fs.existsSync(c) || path.resolve(c).toLowerCase() === path.resolve(dst).toLowerCase()) continue;
      if (r.want && sha1(c) !== r.want) continue;
      src = c; break;
    }
    if (!src) { left++; console.log(`  not found  ${r.rel}`); continue; }
    fs.mkdirSync(path.dirname(dst), { recursive: true });
    // the list also holds folders that a test only looks up by name; a copy adds what is missing in them
    if (fs.statSync(src).isDirectory()) fs.cpSync(src, dst, { recursive: true, force: false });
    else fs.copyFileSync(src, dst);
    if (r.want && sha1(dst) !== r.want) { left++; console.log(`  copy differs  ${r.rel}`); continue; }
    copied++;
    console.log(`  copied  ${r.rel}  <- ${src}`);
  }
  console.log(`blender-inputs --fix: ${copied} copied, ${left} still missing or differing (sources: ${main ? "the main checkout, " : ""}${roots.length} search root(s))`);
  return left ? 1 : 0;
}

// ---- --write -------------------------------------------------------------------------------------------------------------

/** Trace entries -> { files, dirs, external } keyed by repo-relative (or %VAR%) path, each with its sorted tests. */
function fromTrace(entries, rootAbs, isIgnored, externalRoots) {
  const rootL = slash(rootAbs).toLowerCase().replace(/\/$/, "") + "/";
  const ext = externalRoots.map((e) => ({ raw: e, abs: slash(expand(e)).toLowerCase().replace(/\/$/, "") + "/" }));
  const out = { files: {}, dirs: {}, external: {} };
  const canon = new Map();     // lower-case key -> first spelling seen
  const add = (bucket, key, test) => {
    const k = `${bucket}:${key.toLowerCase()}`;
    if (!canon.has(k)) canon.set(k, key);
    const name = canon.get(k);
    (out[bucket][name] = out[bucket][name] || new Set()).add(test);
  };
  const repoPaths = [];
  for (const e of entries) {
    const writes = new Set((e.writes || []).map((w) => slash(w).toLowerCase()));
    const each = (p, isDir) => {
      const s = slash(p), l = s.toLowerCase();
      if (writes.has(l) || /\/__pycache__\/|\.pyc$/.test(l)) return;
      if (l.startsWith(rootL)) { repoPaths.push({ rel: s.slice(rootL.length), isDir, test: e.test }); return; }
      for (const x of ext) {
        if (l.startsWith(x.abs) || l + "/" === x.abs) { add("external", x.raw + s.slice(x.abs.length - 1), e.test); return; }
      }
    };
    for (const p of e.reads || []) each(p, false);
    for (const p of e.dirs || []) each(p, true);
  }
  const ignored = isIgnored([...new Set(repoPaths.map((r) => r.rel))]);
  for (const r of repoPaths) {
    if (!ignored.has(r.rel)) continue;
    const isDir = r.isDir || (fs.existsSync(path.join(rootAbs, r.rel)) && fs.statSync(path.join(rootAbs, r.rel)).isDirectory());
    add(isDir ? "dirs" : "files", r.rel, r.test);
  }
  const sortObj = (o) => Object.fromEntries(Object.keys(o).sort().map((k) => [k, [...o[k]].sort()]));
  return { files: sortObj(out.files), dirs: sortObj(out.dirs), external: sortObj(out.external) };
}

function gitIgnored(rels) {
  if (!rels.length) return new Set();
  // -z: without it git quotes a path with a non-ASCII letter, and the path is lost.
  const r = git(["check-ignore", "--no-index", "-z", "--stdin"], rels.join("\0") + "\0");
  return new Set(r.out.split("\0").filter(Boolean).map(slash));
}

function writeList(traceFile) {
  const entries = fs.readFileSync(traceFile, "utf8").split(/\r?\n/).filter(Boolean).map((l) => JSON.parse(l));
  const got = fromTrace(entries, ROOT, gitIgnored, EXTERNAL_ROOTS);
  const old = fs.existsSync(LIST) ? loadList() : {};
  const tests = [...new Set(entries.map((e) => e.test))].sort();
  const doc = {
    about: "Git-ignored inputs of the Blender tests: tools/blender-inputs.js. Rebuild: tools/run-blender-tests.ps1 -Trace, then --write <trace.jsonl>.",
    traced_tests: tests.length,
    sources: old.sources || ["%USERPROFILE%/Documents/CS2-mods-aside", "%TEMP%/claude"],
    files: got.files, dirs: got.dirs, external: got.external,
  };
  const lines = ["{", `  "about": ${JSON.stringify(doc.about)},`, `  "traced_tests": ${doc.traced_tests},`, `  "sources": ${JSON.stringify(doc.sources)},`];
  for (const k of ["files", "dirs", "external"]) {
    const ent = Object.entries(doc[k]).map(([p, t]) => `    ${JSON.stringify(p)}: ${JSON.stringify(t)}`);
    lines.push(`  "${k}": {${ent.length ? "\n" + ent.join(",\n") + "\n  " : ""}}${k === "external" ? "" : ","}`);
  }
  lines.push("}");
  fs.writeFileSync(LIST, lines.join("\n") + "\n");
  console.log(`blender-inputs --write: ${Object.keys(doc.files).length} files, ${Object.keys(doc.dirs).length} folders, ` +
    `${Object.keys(doc.external).length} outside the repo, from ${tests.length} traced test(s)`);
  return 0;
}

// ---- self-test -----------------------------------------------------------------------------------------------------------

function selfTest() {
  const root = "C:\\repo";
  const entries = [
    { test: "test_a", reads: ["C:\\repo\\assets\\import\\x\\A.fbx", "C:\\repo\\assets\\blender\\cs2_asset.py", "C:\\repo\\assets\\preview\\out.png",
      "C:\\repo\\assets\\blender\\__pycache__\\m.cpython-313.pyc", "C:\\Program Files\\Blender\\5.3\\x.py"], dirs: ["C:\\repo\\assets\\import\\props\\B"],
      writes: ["C:\\repo\\assets\\preview\\out.png"] },
    { test: "test_b", reads: ["c:\\repo\\assets\\import\\x\\a.fbx", "C:\\ext\\dump.zip"], dirs: [], writes: [] },
  ];
  const ign = (rels) => new Set(rels.filter((r) => /^assets\/(import|preview)\//.test(r)));
  const got = fromTrace(entries, root, ign, ["C:/ext"]);
  const cases = [
    ["files", JSON.stringify(got.files), JSON.stringify({ "assets/import/x/A.fbx": ["test_a", "test_b"] })],
    ["dirs", JSON.stringify(got.dirs), JSON.stringify({ "assets/import/props/B": ["test_a"] })],
    ["external", JSON.stringify(got.external), JSON.stringify({ "C:/ext/dump.zip": ["test_b"] })],
    ["summary", summary([{ kind: "file", st: "missing", want: "x", tests: ["t"] }, { kind: "dir", st: "ok", tests: [] }]).verdict, "WARN"],
    ["non-ASCII path", [...gitIgnored(["assets/external/x/textures/Si\u00e8ge.png"])].join(), "assets/external/x/textures/Si\u00e8ge.png"],
  ];
  let bad = 0;
  for (const [n, g, w] of cases) if (g !== w) { bad++; console.log(`self-test FAIL ${n}: got ${g}, want ${w}`); }
  console.log(`blender-inputs self-test: ${cases.length - bad}/${cases.length} - ${bad ? "FAIL" : "PASS"}`);
  return bad ? 1 : 0;
}

function main(argv) {
  if (argv.includes("--self-test")) return selfTest();
  const wi = argv.indexOf("--write");
  if (wi >= 0) return writeList(argv[wi + 1]);
  if (!fs.existsSync(LIST)) { console.log("blender-inputs: tools/blender-inputs.json is missing (rebuild with --write)"); return 1; }
  const list = loadList();
  if (argv.includes("--fix")) {
    const s = argv.find((a) => a.startsWith("--sources="));
    return fix(list, s ? s.slice(10).split(";").filter(Boolean) : []);
  }
  const rows = state(list);
  if (argv.includes("--list")) for (const r of rows) console.log(`${r.st.padEnd(8)} ${r.kind.padEnd(8)} ${r.rel}${r.want ? "  sha1 " + r.want : ""}  (${r.tests.join(", ")})`);
  else for (const r of rows.filter((x) => x.st !== "ok").slice(0, 10)) console.log(`  ${r.st} ${r.rel}`);
  const s = summary(rows);
  console.log(s.line);
  return argv.includes("--strict") && (s.miss || s.diff) ? 1 : 0;
}

if (require.main === module) process.exit(main(process.argv.slice(2)));

module.exports = { fromTrace, summary };
