#!/usr/bin/env node
/*
* tools/check-eol.js - the line-ending gate (r13 batch 5). The repo is byte-exact (.gitattributes `* -text`), so a tool or an editor that
* rewrites a file's line endings changes every line of it. A merge then shows a whole-file conflict for a small change (T354c turned the
* CRLF SkiHazardSystem.cs into LF: 1499 changed lines for a 75-line change). docs/PIPELINE.md, the `sed -i` rule.
*
* For every tracked .cs, .ts and .tsx file (git ls-files) in the working tree:
*   FAIL  the file mixes CRLF and lone LF line ends;
*   FAIL  the file's style (CRLF or LF) differs from the same path in the base ref (default `main`; a new path, an empty file or a base
*         copy that mixes is not compared).
* The base ref falls back to origin/main. With neither (a shallow CI checkout), the base comparison is skipped and says so.
*
* Usage: node tools/check-eol.js [--base=<ref>] [--repo=<dir>]
*   -> `check-eol: N file(s), base main (7fd6b273): 0 mixed, 0 flipped - PASS` (exit 0), else one line per file and exit 1.
* Fault fixture: mod/SkiResortUI/tools/test-gate-fixtures.js (EOL: a temp repo with a flipped and a mixed file).
*/
"use strict";

const fs = require("fs");
const path = require("path");
const { spawnSync } = require("child_process");

const EXT = /\.(cs|ts|tsx)$/i;

/** Counts CRLF and lone LF line ends. Style: "CRLF", "LF", "mixed" or "none" (no line end). */
function eolStyle(buf) {
  let crlf = 0, lf = 0;
  for (let i = 0; i < buf.length; i++) {
    if (buf[i] !== 10) continue;
    if (i > 0 && buf[i - 1] === 13) crlf++; else lf++;
  }
  return { crlf, lf, style: crlf && lf ? "mixed" : crlf ? "CRLF" : lf ? "LF" : "none" };
}

function git(repo, args, input) {
  const r = spawnSync("git", args, { cwd: repo, input, maxBuffer: 1 << 30 });
  return { code: r.status, out: r.stdout || Buffer.alloc(0), err: (r.stderr || "").toString() };
}

/** Reads every "<ref>:<path>" blob in one `git cat-file --batch`. Returns Map path -> Buffer (missing paths are absent). */
function baseBlobs(repo, ref, files) {
  const r = git(repo, ["cat-file", "--batch"], files.map((f) => `${ref}:${f}`).join("\n") + "\n");
  const map = new Map();
  if (r.code !== 0) return map;
  const out = r.out;
  let pos = 0;
  for (const f of files) {
    const nl = out.indexOf(10, pos);
    if (nl < 0) break;
    const header = out.slice(pos, nl).toString();
    pos = nl + 1;
    const m = /^\S+ blob (\d+)$/.exec(header);
    if (!m) continue;   // "<obj> missing" (a new path)
    const size = Number(m[1]);
    map.set(f, out.slice(pos, pos + size));
    pos += size + 1;   // the blob, then one LF
  }
  return map;
}

function main() {
  const arg = (name, def) => { const a = process.argv.find((x) => x.startsWith(`--${name}=`)); return a ? a.slice(name.length + 3) : def; };
  const repo = path.resolve(arg("repo", path.resolve(__dirname, "..")));
  let base = arg("base", "main");
  const ls = git(repo, ["ls-files", "-z"]);
  if (ls.code !== 0) { console.log(`check-eol: FAIL git ls-files in ${repo}: ${ls.err.trim()}`); process.exit(1); }
  const files = ls.out.toString().split("\0").filter((f) => f && EXT.test(f));

  let baseSha = null;
  for (const ref of [base, "origin/main"]) {
    const r = git(repo, ["rev-parse", "--verify", "--quiet", `${ref}^{commit}`]);
    if (r.code === 0) { base = ref; baseSha = r.out.toString().trim().slice(0, 8); break; }
  }
  const blobs = baseSha ? baseBlobs(repo, base, files) : new Map();

  const bad = [];
  let mixed = 0, flipped = 0, scanned = 0;
  for (const f of files) {
    const abs = path.join(repo, f);
    if (!fs.existsSync(abs)) continue;   // deleted in the working tree
    scanned++;
    const now = eolStyle(fs.readFileSync(abs));
    if (now.style === "mixed") {
      mixed++;
      bad.push(`${f}: mixes ${now.crlf} CRLF and ${now.lf} LF line ends (keep one style per file)`);
      continue;
    }
    const b = blobs.get(f);
    if (!b || now.style === "none") continue;
    const was = eolStyle(b).style;
    if (was !== "CRLF" && was !== "LF") continue;
    if (was !== now.style) {
      flipped++;
      bad.push(`${f}: ${now.style} here, ${was} in ${base} (a tool rewrote the line ends: restore ${was}, PIPELINE "sed -i" rule)`);
    }
  }
  for (const l of bad) console.log("FAIL  " + l);
  const where = baseSha ? `base ${base} (${baseSha})` : `no base ref (${arg("base", "main")} / origin/main not found): flips not checked`;
  console.log(`check-eol: ${scanned} file(s), ${where}: ${mixed} mixed, ${flipped} flipped - ${bad.length ? "FAIL" : "PASS"}`);
  process.exit(bad.length ? 1 : 0);
}

if (require.main === module) main();
module.exports = { eolStyle };
