#!/usr/bin/env node
/*
 * tools/check-comment-history.js - history comments only ratchet down (the comment pass C5 turned this lesson into a gate).
 *
 * A comment tells a reader why the code is the way it is today. Round tags, ticket and decision numbers, dates, "was X, now Y"
 * narration and measured-ms anecdotes belong in the commit message or the changelog (CONTRIBUTING.md, "Remove").
 *
 * For every tracked .cs / .ts / .tsx file (git ls-files) this counts the comment lines that match a history pattern:
 *   - a round or ticket tag as a word: r12, R3, T222, S1a, W14, a plan tag P0f / P3a / B5 / B5b, "1.1 T3", "fix check M3", "fix round"
 *     (the uppercase texture formats R8, R16 and R32 are skipped);
 *   - "DECISIONS 123", "FIX-LIST 4";
 *   - a date 20yy-mm-dd;
 *   - "was X, now Y" (comma or semicolon) and "it used to";
 *   - "critique", "owner call";
 *   - a measured anecdote: "12 ms, was", "was 0.6 ms", "took 44.85 ms";
 *   - a pointer into docs/ (that folder is git-ignored: the link is dead in the public repo).
 * Only comments count (// /// and block comments, also after code). String literals do not, so log text is never read.
 * Blanked before matching: a vanilla decompile citation (File.cs:123), the ids of the gates that read the code (gate R17,
 * check-bundle R4, "(R1, R2, R16)", test-hub-rules T42), a test id such as TB-R9 or T350-*, and the rack names (R1 10 pairs).
 *
 * tools/comment-history-baseline.json holds the count per file. FAIL (exit 1) when a file's count is above its baseline, or a file
 * that is not in the baseline has any. A file moved to a new path keeps the baseline of the old path with the same file name.
 * A file below its baseline passes and is listed: run --write to lower the baseline.
 * --write only ever lowers: it refuses to raise any file's count unless --allow-raise is given (it prints the files).
 *
 * Usage: node tools/check-comment-history.js [--write [--allow-raise]] [--verbose] [--self-test]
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

// Blanked before the history patterns run (these name a check, a test or a product, not a round).
const BLANK = new RegExp([
  String.raw`\b[\w.]+\.cs:\d+(?:-\d+)?`,                                                                  // File.cs:123, File.cs:123-140
  String.raw`\b(?:gates?|rules?|check-bundle|fail)\s+(?:rules\s+)?[RT]\d+(?:\.\d+)?(?:(?:\s*[/,]\s*|\s+and\s+)R\d+)*`, // gate R17, rules R5 / R13
  String.raw`\btest-hub-rules(?:\.js)?\s+T[\w.-]+`,                                                     // test-hub-rules T42
  String.raw`\((?:R\d+(?:,\s*)?)+\)`,                                                                    // (R1, R2, R16)
  String.raw`\b[A-Z]{1,3}-[RTW]\d+\b`,                                                                   // TB-R9
  String.raw`\b[TRW]\d+-\*`,                                                                             // T350-*
  String.raw`\b[RW]\d\s+\d+\s+(?:pairs|boards)`,                                                         // rack names: R1 10 pairs
  String.raw`\bradius\s+r\d\b`,                                                                          // radius r2
].join("|"), "gi");

const PATTERNS = [
  // r12 (lowercase), R3 (uppercase, but not R8 / R16 / R32), T222, W14, S1a, "ft5-r1" is a name (no hyphen or dot before the tag).
  /(?<![-\w.=/])(?:r\d{1,3}|R(?!8\b|16\b|32\b)\d{1,3}|[TW]\d{2,4}|S\d[a-z])[a-z]?\b(?!-\*)/,
  /\b(?:P\d[a-z]|B\d[a-z]?)\b/,                  // plan tags P0f, P3a, B5, B5b
  /\b1\.\d(?:\.\d)?\s+[TSL]\d+/,                 // "1.1 T3"
  /\bfix (?:check|round)\b/i,
  /\b(?:DECISIONS|FIX-LIST)\s+\d+/,
  /\b20\d\d-\d\d-\d\d\b/,
  /\bwas\b[^;,]{1,60}[,;]\s*now\b/i,
  /(?:\b(?:it|they|we|this|that|which|he|she|who)\s|^\s*)used to\b/i,
  /\bcritique/i,
  /\bowner call\b/i,
  /\b\d+(?:\.\d+)?\s*ms,?\s*was\b/i,
  /\bwas\s+\d+(?:\.\d+)?\s*ms\b|\btook\s+\d+(?:\.\d+)?\s*ms\b/i,
  /\bdocs\/[\w-]+/,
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
  const t = text.replace(BLANK, " ");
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

/** The baseline of a path: its own entry, else the entry of an untracked path with the same file name (a moved file). */
function baselineOf(file, base, tracked) {
  if (file in base) return { n: base[file], from: null };
  const name = path.basename(file);
  for (const k of Object.keys(base)) if (path.basename(k) === name && !tracked.has(k)) return { n: base[k], from: k };
  return { n: 0, from: null };
}

/** Compares counts with the baseline. Pure, so the self-test can feed it. */
function evaluate(counts, base, tracked) {
  const fails = [], below = [], raises = [];
  for (const [f, n] of Object.entries(counts)) {
    const b = baselineOf(f, base, tracked);
    if (n > b.n) {
      const why = f in base ? "" : b.from ? ` (moved from ${b.from})` : " (new file; moved? run --write --allow-raise)";
      fails.push(`${f}: ${n} history comment line(s), baseline ${b.n}${why}`);
      raises.push(f);
    } else if (n < b.n) below.push(`${f}: ${n} (baseline ${b.n})`);
  }
  for (const [f, b] of Object.entries(base)) if (tracked.has(f) && !(f in counts) && b > 0) below.push(`${f}: ${counts[f] || 0} (baseline ${b})`);
  return { fails, below, raises };
}

function selfTest() {
  let ok = true;
  const bad = [
    "r96: day log spike", "fix R3 here", "T222 follow-up", "S1a plan", "W14 wave", "see DECISIONS 858", "FIX-LIST 12",
    "since 2026-12-10 it", "was 5 m, now 3 m", "was 0.61 ms; now 0.2", "this used to run first", "critique M1", "owner call 3",
    "0.61 ms, was 5.7", "took 44.85 ms", "r8-testpass B2", "P0f then P3a", "B5b rule", "1.1 T3 plan", "fix check M3", "fix round 2",
    "see docs/research/foo", "the r2 cost",
  ];
  const good = [
    "Vanilla Game.cs:1512 sets this", "R8 texture, R16 height", "the value is used to place it", "it is used to seed", "the seed used to pick",
    "sample 100 ms apart", "was an int before", "uses 4 threads", "gate R17 reads it", "check-bundle R4 finds", "fails gate T29.2",
    "rules R5 / R13", "The owner calls Request", "radius r2 of the disc", "name ft5-r1", "tests TB-R9 and T350-*", "keys (R1, R2, R16)",
    "rack V1 = R1 10 pairs + 3 boards", "was an old name, so now we use it",
  ];
  for (const t of bad) if (!isHistory(t)) { console.log("self-test: should match: " + t); ok = false; }
  for (const t of good) if (isHistory(t)) { console.log("self-test: should NOT match: " + t); ok = false; }
  // C#: a trailing comment after a string, a block comment, a verbatim string with quotes and slashes.
  const cs = commentLines('var u = "http://x/y"; // r5 tag\n/* a\n T99 */\nvar s = @"a ""//"" b"; // fine\n', true);
  if (cs.length !== 4) { console.log("self-test: C# scanner found " + cs.length + " comment lines, want 4"); ok = false; }
  else if (!isHistory(cs[0].text) || !isHistory(cs[2].text) || isHistory(cs[3].text)) { console.log("self-test: C# comment text mis-read"); ok = false; }
  // TS with CRLF: a template literal and a regex-free string hold // without being a comment.
  const ts = commentLines("const a = `x // r7 ${1}`;\r\nconst b = 'http://y'; // T123 note\r\n/** r4 */\r\n", false);
  if (ts.length !== 2 || !isHistory(ts[0].text) || !isHistory(ts[1].text)) { console.log("self-test: TS / CRLF scanner found " + ts.length + " comment lines, want 2"); ok = false; }
  // Ratchet: a rise fails, a new file fails, a decrease passes, a moved file keeps its baseline.
  const base = { "a/One.cs": 3, "a/Gone.cs": 2 };
  const tracked = new Set(["a/One.cs", "b/Moved.cs", "c/New.cs"]);
  const r1 = evaluate({ "a/One.cs": 4 }, base, tracked);
  if (r1.fails.length !== 1) { console.log("self-test: a rise must fail"); ok = false; }
  const r2 = evaluate({ "c/New.cs": 1 }, base, tracked);
  if (r2.fails.length !== 1 || !/new file/.test(r2.fails[0])) { console.log("self-test: a new file with history must fail"); ok = false; }
  const r3 = evaluate({ "a/One.cs": 1 }, base, tracked);
  if (r3.fails.length !== 0 || r3.below.length !== 1) { console.log("self-test: a decrease must pass and be listed"); ok = false; }
  const r4 = evaluate({ "b/Gone.cs": 2 }, base, new Set(["b/Gone.cs"]));
  if (r4.fails.length !== 0) { console.log("self-test: a moved file must keep the baseline of its old path"); ok = false; }
  console.log(ok ? "check-comment-history self-test: PASS" : "check-comment-history self-test: FAIL");
  return ok;
}

function main() {
  const args = process.argv.slice(2);
  if (args.includes("--self-test")) process.exit(selfTest() ? 0 : 1);
  const verbose = args.includes("--verbose");
  const t0 = Date.now();
  const files = trackedFiles();
  const tracked = new Set(files);
  const counts = scan(files, verbose);
  const total = Object.values(counts).reduce((a, b) => a + b, 0);
  const base = fs.existsSync(BASELINE) ? JSON.parse(fs.readFileSync(BASELINE, "utf8")) : {};
  const baseTotal = Object.values(base).reduce((a, b) => a + b, 0);
  const res = evaluate(counts, base, tracked);
  if (args.includes("--write")) {
    if (res.raises.length && !args.includes("--allow-raise")) {
      for (const l of res.fails) console.log("RAISE " + l);
      console.log("check-comment-history: --write refuses to raise a count (the baseline only goes down). Remove the history comments, or pass --allow-raise for a moved file.");
      process.exit(1);
    }
    const sorted = {};
    for (const k of Object.keys(counts).sort()) sorted[k] = counts[k];
    fs.writeFileSync(BASELINE, JSON.stringify(sorted, null, 2) + "\n");
    console.log(`check-comment-history: wrote ${Object.keys(sorted).length} file(s), ${total} history comment line(s) to tools/comment-history-baseline.json`);
    return;
  }
  for (const l of res.fails) console.log("FAIL " + l);
  if (res.fails.length) {
    console.log("Remove the round tag / decision number / date / was-now narration from the comment (CONTRIBUTING.md, \"Remove\"); run with --verbose to list the lines.");
  }
  if (res.below.length && !res.fails.length) console.log(`note: ${res.below.length} file(s) below baseline; run --write to lower it`);
  console.log(`check-comment-history: ${files.length} file(s), ${total} history comment line(s), baseline ${baseTotal}, ${Date.now() - t0} ms - ${res.fails.length ? "FAIL" : "PASS"}`);
  process.exit(res.fails.length ? 1 : 0);
}

main();
