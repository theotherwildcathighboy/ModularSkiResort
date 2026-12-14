#!/usr/bin/env node
/*
 * tools/blender-tests.js - the Blender suite's version pin and the tests a change can break (tools/run-blender-tests.ps1 runs them).
 * --version-check   `blender --version` against tools/blender-version.txt: exit 1 on a mismatch, 3 when Blender is absent.
 * --affected [--base=<ref>] [--json]   the tests that reach a file of assets/blender changed since the merge base with <ref>.
 * --graph   each test with the files it reaches.   --self-test   the parser on fixtures.
 * Reach: a Python import, importlib / __import__ by name, or a quoted file name of the folder ("lodge.py", "poses.json"), transitively.
 * Blender: $env:SRM_BLENDER, else the Steam install.
 */
"use strict";

const fs = require("fs");
const path = require("path");
const { spawnSync } = require("child_process");

const ROOT = path.resolve(__dirname, "..");
const BDIR = "assets/blender";
const PIN = path.join(__dirname, "blender-version.txt");
const STEAM_BLENDER = "C:\\Program Files (x86)\\Steam\\steamapps\\common\\Blender\\blender.exe";
const BUMP_HINT = "run the Blender suite (tools/run-blender-tests.ps1 -BumpPin), then bump the pin in the same commit";

function git(args, cwd = ROOT) {
  const r = spawnSync("git", args, { cwd, encoding: "utf8", maxBuffer: 1 << 28 });
  return { code: r.status, out: (r.stdout || "").trim(), err: (r.stderr || "").trim() };
}

function blenderExe() {
  return process.env.SRM_BLENDER || STEAM_BLENDER;
}

/** "5.3.0" from the first "Blender X.Y.Z" line of `blender --version`, or null. */
function parseVersion(text) {
  const m = /^Blender\s+(\d+\.\d+\.\d+)/m.exec(text || "");
  return m ? m[1] : null;
}

function readPin() {
  return fs.readFileSync(PIN, "utf8").trim();
}

function versionCheck() {
  const pin = readPin();
  const exe = blenderExe();
  if (!fs.existsSync(exe)) {
    console.log(`blender-pin: SKIP, no Blender at ${exe} (set SRM_BLENDER); pin ${pin}`);
    return 3;
  }
  const r = spawnSync(exe, ["--version"], { encoding: "utf8", timeout: 60000 });
  const got = parseVersion(r.stdout);
  if (!got) {
    console.log(`blender-pin: FAIL, cannot read the version from \`blender --version\` (exit ${r.status}): ${(r.stdout || r.stderr || "").split(/\r?\n/)[0]}`);
    return 1;
  }
  if (got !== pin) {
    console.log(`blender-pin: FAIL, Blender ${got} != the pin ${pin} (tools/blender-version.txt): ${BUMP_HINT}`);
    return 1;
  }
  console.log(`blender-pin: Blender ${got} = the pin - PASS`);
  return 0;
}

// ---- the import graph ----------------------------------------------------------------------------------------------------

/** Every reference a Python source makes: module names (imports) and quoted file names. Comments are left out. */
function pyRefs(src) {
  const mods = new Set();
  const files = new Set();
  const lines = src.split(/\r?\n/);
  for (const raw of lines) {
    const line = raw.replace(/(^|\s)#.*$/, "$1");
    let m = /^\s*from\s+(\.*[\w.]*)\s+import\s+\(?\s*([\w\s,.*]+)/.exec(line);
    if (m) {
      const base = m[1];
      mods.add(base);
      for (const n of m[2].split(",")) {
        const name = n.trim().split(/\s+as\s+/)[0].trim();
        if (/^\w+$/.test(name)) mods.add(base.endsWith(".") ? base + name : `${base}.${name}`);
      }
    } else if ((m = /^\s*import\s+([\w.]+(?:\s+as\s+\w+)?(?:\s*,\s*[\w.]+(?:\s+as\s+\w+)?)*)\s*$/.exec(line))) {
      for (const n of m[1].split(",")) mods.add(n.trim().split(/\s+as\s+/)[0].trim());
    }
    const dyn = /(?:import_module|__import__)\(\s*["']([\w.]+)["']/g;
    while ((m = dyn.exec(line))) mods.add(m[1]);
    // A quoted name counts only where the line builds a path or runs a script ("lodge.py" compared with a manifest field does not).
    if (!/os\.path\.join\(|\bopen\(|run_path\(|spec_from_file_location\(|["']--python["']|\b_?(?:HERE|here|ROOT|REPO)\b|__file__/.test(line)) continue;
    const q = /["']([\w./\\-]+\.(?:py|json))["']/g;
    while ((m = q.exec(line))) files.add(m[1].replace(/\\/g, "/"));
  }
  return { mods: [...mods].filter(Boolean), files: [...files] };
}

/** The files of assets/blender (tracked and untracked, not ignored), repo-relative with "/" separators. */
function blenderFiles() {
  const r = git(["ls-files", "--cached", "--others", "--exclude-standard", "--", BDIR]);
  if (r.code !== 0) throw new Error(`git ls-files: ${r.err}`);
  return [...new Set(r.out.split(/\r?\n/).filter((f) => f && fs.existsSync(path.join(ROOT, f))))];
}

/** Module name -> file, for the folder (top level, tests/, packages like recipes). */
function moduleIndex(files) {
  const idx = new Map();
  for (const f of files) {
    if (!f.endsWith(".py")) continue;
    const rel = f.slice(BDIR.length + 1);
    const parts = rel.replace(/\.py$/, "").split("/");
    if (parts[parts.length - 1] === "__init__") parts.pop();
    if (parts[0] === "tests") parts.shift();
    if (!parts.length) continue;
    const name = parts.join(".");
    if (!idx.has(name)) idx.set(name, f);
  }
  return idx;
}

function buildGraph(files, readFile) {
  const idx = moduleIndex(files);
  const byBase = new Map();
  for (const f of files) {
    const b = path.posix.basename(f);
    if (!byBase.has(b)) byBase.set(b, []);
    byBase.get(b).push(f);
  }
  const edges = new Map();
  for (const f of files) {
    const out = new Set();
    if (f.endsWith(".py")) {
      const { mods, files: names } = pyRefs(readFile(f));
      const pkg = path.posix.dirname(f).slice(BDIR.length + 1).split("/").filter((p) => p && p !== "tests").join(".");
      for (let m of mods) {
        if (m.startsWith(".")) m = (pkg ? pkg + "." : "") + m.replace(/^\.+/, "");
        for (let n = m; n; n = n.includes(".") ? n.slice(0, n.lastIndexOf(".")) : "") {
          if (idx.has(n)) { out.add(idx.get(n)); break; }
        }
      }
      for (const n of names) {
        for (const g of byBase.get(path.posix.basename(n)) || []) {
          if (n.includes("/") && !g.endsWith(n.replace(/^(\.\.?\/)+/, ""))) continue;
          out.add(g);
        }
      }
    }
    out.delete(f);
    edges.set(f, out);
  }
  return edges;
}

function closure(edges, start) {
  const seen = new Set([start]);
  const stack = [start];
  while (stack.length) {
    for (const n of edges.get(stack.pop()) || []) if (!seen.has(n)) { seen.add(n); stack.push(n); }
  }
  return seen;
}

function testFiles(files) {
  return files.filter((f) => /^assets\/blender\/tests\/test_[\w-]+\.py$/.test(f)).sort();
}

function testName(f) {
  return path.posix.basename(f, ".py");
}

function readRepo(f) {
  return fs.readFileSync(path.join(ROOT, f), "utf8");
}

/** Paths under assets/blender that differ from the merge base with <ref> (committed, staged, unstaged, untracked). */
function changedFiles(base) {
  const refs = base ? [base] : ["origin/main", "main"];
  for (const ref of refs) {
    const mb = git(["merge-base", ref, "HEAD"]);
    if (mb.code !== 0) continue;
    const d = git(["diff", "--name-only", mb.out, "--", BDIR]);
    const u = git(["ls-files", "--others", "--exclude-standard", "--", BDIR]);
    const files = [...new Set([...d.out.split(/\r?\n/), ...u.out.split(/\r?\n/)].filter(Boolean))].sort();
    return { ref, mergeBase: mb.out.slice(0, 8), files };
  }
  throw new Error(`no merge base with ${refs.join(" or ")}`);
}

function affected(base) {
  const files = blenderFiles();
  const edges = buildGraph(files, readRepo);
  const ch = changedFiles(base);
  const tests = [];
  const reached = new Set();
  for (const t of testFiles(files)) {
    const c = closure(edges, t);
    const hit = ch.files.filter((f) => c.has(f));
    if (hit.length) { tests.push(testName(t)); hit.forEach((f) => reached.add(f)); }
  }
  const untested = ch.files.filter((f) => !reached.has(f) && fs.existsSync(path.join(ROOT, f)));
  const deleted = ch.files.filter((f) => !fs.existsSync(path.join(ROOT, f)));
  return { base: ch.ref, mergeBase: ch.mergeBase, changed: ch.files, deleted, tests, untested };
}

// ---- self-test -----------------------------------------------------------------------------------------------------------

function selfTest() {
  const fx = {
    "assets/blender/a.py": "import os\nimport b, c as cc\nfrom recipes import school\nx = os.path.join(HERE, 'lodge.py')  # 'ignored.py'\nif gen == 'ignored.py': pass\n",
    "assets/blender/b.py": "from d import thing\n",
    "assets/blender/c.py": "pass\n",
    "assets/blender/d.py": "data = json.load(open(os.path.join(HERE, 'tests', 'data', 'poses.json')))\n",
    "assets/blender/lodge.py": "m = importlib.import_module(\"e\")\n",
    "assets/blender/e.py": "pass\n",
    "assets/blender/ignored.py": "pass\n",
    "assets/blender/recipes/__init__.py": "from . import school\n",
    "assets/blender/recipes/school.py": "from ._civic import X\n",
    "assets/blender/recipes/_civic.py": "pass\n",
    "assets/blender/tests/data/poses.json": "{}\n",
    "assets/blender/tests/test_one.py": "import a\n",
    "assets/blender/tests/test_two.py": "import c\n",
    "assets/blender/tests/test_three.py": "spec = spec_from_file_location('x', os.path.join(HERE, 'recipes', '_civic.py'))\n",
  };
  const files = Object.keys(fx);
  const edges = buildGraph(files, (f) => fx[f]);
  const reach = (t) => [...closure(edges, t)].map((f) => f.slice(BDIR.length + 1)).sort().join(",");
  const cases = [
    ["test_one", reach("assets/blender/tests/test_one.py"),
      "a.py,b.py,c.py,d.py,e.py,lodge.py,recipes/__init__.py,recipes/_civic.py,recipes/school.py,tests/data/poses.json,tests/test_one.py"],
    ["test_two", reach("assets/blender/tests/test_two.py"), "c.py,tests/test_two.py"],
    ["test_three", reach("assets/blender/tests/test_three.py"), "recipes/_civic.py,tests/test_three.py"],
    ["version", String(parseVersion("Blender 5.3.0\n\tbuild date: x")), "5.3.0"],
    ["version none", String(parseVersion("garbage")), "null"],
  ];
  let bad = 0;
  for (const [name, got, want] of cases) {
    if (got !== want) { bad++; console.log(`self-test FAIL ${name}: got ${got}, want ${want}`); }
  }
  console.log(`blender-tests self-test: ${cases.length - bad}/${cases.length} - ${bad ? "FAIL" : "PASS"}`);
  return bad ? 1 : 0;
}

// ---- main ----------------------------------------------------------------------------------------------------------------

function main(argv) {
  const opt = (k) => { const a = argv.find((x) => x.startsWith(`--${k}=`)); return a ? a.slice(k.length + 3) : null; };
  if (argv.includes("--self-test")) return selfTest();
  if (argv.includes("--version-check")) return versionCheck();
  if (argv.includes("--graph")) {
    const files = blenderFiles();
    const edges = buildGraph(files, readRepo);
    for (const t of testFiles(files)) {
      const c = [...closure(edges, t)].filter((f) => f !== t).map((f) => f.slice(BDIR.length + 1)).sort();
      console.log(`${testName(t)}: ${c.join(" ")}`);
    }
    return 0;
  }
  if (argv.includes("--affected")) {
    const a = affected(opt("base"));
    if (argv.includes("--json")) { console.log(JSON.stringify(a)); return 0; }
    for (const t of a.tests) console.log(t);
    console.error(`blender-tests: ${a.changed.length} changed file(s) under ${BDIR} since ${a.base} (${a.mergeBase}), ${a.tests.length} test(s) reach them` +
      (a.untested.length ? `; reached by no test: ${a.untested.join(", ")}` : ""));
    return 0;
  }
  console.log("usage: node tools/blender-tests.js --version-check | --affected [--base=<ref>] [--json] | --graph | --self-test");
  return 2;
}

if (require.main === module) process.exit(main(process.argv.slice(2)));

module.exports = { pyRefs, buildGraph, closure, parseVersion, affected };
