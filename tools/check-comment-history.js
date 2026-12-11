#!/usr/bin/env node
/*
 * tools/check-comment-history.js - history comments only ratchet down (the comment pass C5 turned this lesson into a gate).
 *
 * A comment tells a reader why the code is the way it is today. Round tags, ticket and decision numbers, dates, "was X, now Y"
 * narration and measured-ms anecdotes belong in the commit message or the changelog (docs/COMMENT-STYLE.md).
 *
 * For every tracked .cs / .ts / .tsx file (git ls-files) this counts the comment lines that match a history pattern:
 *   - a round or ticket tag as a word: r12, R3, T222, S1a, W14 (R8, R16, R32 are texture formats and are skipped);
 *   - "DECISIONS 123", "FIX-LIST 4";
 *   - a date 20yy-mm-dd;
 *   - "was X, now Y" and a subject-led "used to";
 *   - "critique", "owner call";
 *   - a measured "N ms, was" anecdote.
 * Only comments count (// /// and block comments, also after code). String literals do not, so log text is never read.
 * A vanilla decompile citation (File.cs:123) is blanked before matching, so a citation never counts.
 *
 * tools/comment-history-baseline.json holds the count per file. FAIL (exit 1) when a file's count is above its baseline, or a file
 * that is not in the baseline has any. A file below its baseline passes and is listed: run --write to lower the baseline (it only
 * ever goes down in a review; --write records the current counts, so read the diff).
 *
 * Usage: node tools/check-comment-history.js [--write] [--verbose] [--self-test]
 *   --verbose  also print every matching comment line (file:line: text)
 *   -> `check-comment-history: N file(s), M history comment line(s), baseline K - PASS` (exit 0), else one line per file and exit 1.
 */
"use strict";

const fs = require("fs");
const path = require("path");
const { spawnSync } = require("child_process");

const ROOT = path.resolve(__dirname, "..");
const BASELINE = path.join(__dirname, "comment-history-baseline.json");
const EXT = /\.(cs|ts|tsx)$/i;

// Blanked before the history patterns run: a vanilla decompile citation (File.cs:123, File.cs:123-140) and the ids of the gates that
// read the code (gate R17, check-bundle R4, rules R5 / R13, test-hub-rules T42). Those name a check, not a round.
const CITATION = /\b[\w.]+\.cs:\d+(?:-\d+)?|\b(?:gates?|rules?|check-bundle|fail)\s+(?:rules\s+)?[RT]\d+(?:\.\d+)?(?:(?:\s*[/,]\s*|\s+and\s+)R\d+)*|\btest-hub-rules(?:\.js)?\s+T[\w.-]+/gi;

const PATTERNS = [
  /\b(?:[rR](?!8\b|16\b|32\b)\d{1,3}|[TW]\d{2,4}|S\d[a-z])[a-z]?\b/,
  /\b(?:DECISIONS|FIX-LIST)\s+\d+/,
  /\b20\d\d-\d\d-\d\d\b/,
  /\bwas\b[^,.;]{1,60},\s*now\b/i,
  /(?<!\b(?:is|are|be|was|were|been|being|get|gets|also|only|then|just|not|it's|that's|and|or))\s+used to\b/i,
  /\bcritique/i,
  /\bowner call/i,
  /\b\d+(?:\.\d+)?\s*ms,?\s*was\b/i,
];

/** Returns [{ line, text }] for every line that holds comment text. Strings and chars are skipped (a "//" in a URL is not a comment). */
function commentLines(src, isCs) {
  const out = [];
  const lines = src.split(/\r?\n/);
  let inBlock = false;
  for (let n = 0; n < lines.length; n++) {
    const s = lines[n];
    let text = "";
    let i = 0;
    while (i < s.length) {
      if (inBlock) {
        const e = s.indexOf("*/", i);
        if (e < 0) { text += s.slice(i) + " "; i = s.length; } else { text += s.slice(i, e) + " "; i = e + 2; inBlock = false; }
        continue;
      }
      const c = s[i], d = s[i + 1];
      if (c === "/" && d === "/") { text += s.slice(i + 2); i = s.length; continue; }
      if (c === "/" && d === "*") { inBlock = true; i += 2; continue; }
      if (c === '"' || c === "'" || (!isCs && c === "`")) {
        // A string or char literal on one line. A verbatim C# string (@"...") ends at a lone quote. An apostrophe in code, a TS regex
        // or a literal that never closes on the line falls through: the line is then read as code to its end.
        const verbatim = isCs && c === '"' && s[i - 1] === "@";
        let j = i + 1;
        let closed = false;
        while (j < s.length) {
          if (s[j] === "\\" && !verbatim) { j += 2; continue; }
          if (s[j] === c) {
            if (verbatim && s[j + 1] === '"') { j += 2; continue; }
            closed = true; break;
          }
          j++;
        }
        i = closed ? j + 1 : i + 1;
        continue;
      }
      i++;
    }
    if (text.trim()) out.push({ line: n + 1, text });
  }
  return out;
}

function isHistory(text) {
  const t = text.replace(CITATION, " ");
  return PATTERNS.some((p) => p.test(t));
}

function trackedFiles() {
  const r = spawnSync("git", ["ls-files", "-z", "--", "*.cs", "*.ts", "*.tsx"], { cwd: ROOT, maxBuffer: 1 << 28 });
  if (r.status !== 0) throw new Error("git ls-files failed: " + (r.stderr || "").toString());
  return r.stdout.toString("utf8").split("\0").filter((f) => f && EXT.test(f)).sort();
}

function scan(files, verbose) {
  const counts = {};
  for (const f of files) {
    const p = path.join(ROOT, f);
    if (!fs.existsSync(p)) continue;
    const src = fs.readFileSync(p, "utf8");
    let n = 0;
    for (const c of commentLines(src, /\.cs$/i.test(f))) {
      if (!isHistory(c.text)) continue;
      n++;
      if (verbose) console.log(`${f}:${c.line}: ${c.text.trim()}`);
    }
    if (n > 0) counts[f] = n;
  }
  return counts;
}

function selfTest() {
  const bad = [
    "r96: day log spike", "fix R3 here", "T222 follow-up", "S1a plan", "W14 wave", "see DECISIONS 858", "FIX-LIST 12",
    "since 2026-12-10 it", "was 5 m, now 3 m", "this used to run first", "critique M1", "owner call 3", "0.61 ms, was 5.7",
  ];
  const good = [
    "Vanilla Game.cs:1512 sets this", "R8 texture, R16 height", "gate R17 reads it", "check-bundle R4 finds", "fails gate T29.2", "rules R5 / R13", "the value is used to place it", "it is used to seed",
    "sample 100 ms apart", "was an int before", "uses 4 threads",
  ];
  let ok = true;
  for (const t of bad) if (!isHistory(t)) { console.log("self-test: should match: " + t); ok = false; }
  for (const t of good) if (isHistory(t)) { console.log("self-test: should NOT match: " + t); ok = false; }
  const cl = commentLines('var u = "http://x/y"; // r5 tag\n/* a\n T99 */\nvar s = @"a ""//"" b"; // fine\n', true);
  if (cl.length !== 4) { console.log("self-test: scanner found " + cl.length + " comment lines, want 4"); ok = false; }
  else {
    if (!isHistory(cl[0].text)) { console.log("self-test: trailing comment after a string not read"); ok = false; }
    if (!isHistory(cl[2].text)) { console.log("self-test: block comment line not read"); ok = false; }
    if (isHistory(cl[3].text)) { console.log("self-test: verbatim string mis-read"); ok = false; }
  }
  console.log(ok ? "check-comment-history self-test: PASS" : "check-comment-history self-test: FAIL");
  return ok;
}

function main() {
  const args = process.argv.slice(2);
  if (args.includes("--self-test")) process.exit(selfTest() ? 0 : 1);
  const verbose = args.includes("--verbose");
  const t0 = Date.now();
  const files = trackedFiles();
  const counts = scan(files, verbose);
  const total = Object.values(counts).reduce((a, b) => a + b, 0);
  if (args.includes("--write")) {
    const sorted = {};
    for (const k of Object.keys(counts).sort()) sorted[k] = counts[k];
    fs.writeFileSync(BASELINE, JSON.stringify(sorted, null, 2) + "\n");
    console.log(`check-comment-history: wrote ${Object.keys(sorted).length} file(s), ${total} history comment line(s) to tools/comment-history-baseline.json`);
    return;
  }
  const base = fs.existsSync(BASELINE) ? JSON.parse(fs.readFileSync(BASELINE, "utf8")) : {};
  const baseTotal = Object.values(base).reduce((a, b) => a + b, 0);
  const fails = [], below = [];
  for (const [f, n] of Object.entries(counts)) {
    const b = base[f] || 0;
    if (n > b) fails.push(`${f}: ${n} history comment line(s), baseline ${b}${f in base ? "" : " (new file)"}`);
  }
  for (const [f, b] of Object.entries(base)) if ((counts[f] || 0) < b) below.push(`${f}: ${counts[f] || 0} (baseline ${b})`);
  for (const l of fails) console.log("FAIL " + l);
  if (fails.length) {
    console.log("Remove the round tag / decision number / date / was-now narration from the comment (docs/COMMENT-STYLE.md); run with --verbose to list the lines.");
  }
  if (below.length && !fails.length) console.log(`note: ${below.length} file(s) below baseline; run --write to lower it`);
  console.log(`check-comment-history: ${files.length} file(s), ${total} history comment line(s), baseline ${baseTotal}, ${Date.now() - t0} ms - ${fails.length ? "FAIL" : "PASS"}`);
  process.exit(fails.length ? 1 : 0);
}

main();
