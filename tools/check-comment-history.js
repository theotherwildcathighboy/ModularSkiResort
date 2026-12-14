#!/usr/bin/env node
/*
 * tools/check-comment-history.js - history comments and long file headers only ratchet down (CONTRIBUTING.md, "Remove" and "Form").
 * A comment says why the code is the way it is today. Round tags, ticket / decision / contract numbers, dates, review and playtest
 * narration and "was X, now Y" belong in the commit message or the changelog.
 * Files: every tracked .cs .ts .tsx .js .cjs .mjs (// and block comments) and .ps1 .py (# comments; .ps1 also <# #>). Strings do not count.
 * Three checks, each per file: HISTORY lines (patterns below; a stacked /** *\/ pair in TS / JS counts too) and the HEADER length (the
 * comment lines before the first code line, delimiters not counted; over 8 only ratchets down) against tools/comment-history-baseline.json,
 * and LOGBRACE (no baseline, must be 0): a {Name} inside a non-interpolated piece of a C# log call prints literally.
 * Usage: node tools/check-comment-history.js [--write [--allow-raise]] [--verbose] [--self-test]
 */
"use strict";

const fs = require("fs");
const path = require("path");
const { spawnSync } = require("child_process");

const ROOT = path.resolve(__dirname, "..");
const BASELINE = path.join(__dirname, "comment-history-baseline.json");
const EXT = /\.(cs|ts|tsx|js|cjs|mjs|ps1|py)$/i;
const HEADER_MAX = 8;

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

// The hub's rule tests name their cases T1, T12.34 (test ids, not tickets): blanked in those files only.
const TEST_ID_FILE = /(?:^|\/)mod\/SkiResortUI\/tools\/test-[\w-]+\.js$/;
const TEST_ID = /\bT\d+(?:\.\d+)*[a-z]?\b/g;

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
  /\bcritics?\b/i,                               // "the critic flagged", "CRITIC RULE"
  /\bowner call\b/i,
  /\bthe owner(?:'s)?\s+(?:verdict|picks?|picked|call|go|rulings?|ruled|review|words|sheet|choice|chose|decided|decides|asks?|asked|said|says|wants?|wanted|approved|liked|saw|reported|playtest|tested|requested)\b/i, // not the ECS owner
  /\bplaytest/i,
  /\b\d{1,2}-\d{2} (?:check|playtest)\b/i,       // "the 12-12 check"
  /\bcontract \d+/i,                             // hub contract numbers: tools/contract.lock keeps the history
  // Most "is gone" / "no longer" comments name run-time state (a batch, a lodge, a pid). Only these forms narrate an older version
  // (examples in the self-test):
  /\b(?:is|are) gone since\b/i,                                                       // the gone-since form
  /\b(?:(?:is|are) gone|no longer)\b[^.;]{0,80}?\b(?:since|after)\s+(?:[rRT]\d|v?\d|the (?:fix|rewrite|redesign|change|round|patch|split|merge|move|cleanup)\b)/i, // a version or change after since / after
  /\b(?:(?:is|are) gone|no longer)\b[^.]{0,80}?\((?:r|T)\d/,                         // a round or ticket tag in parentheses
  /\b(?:(?:is|are) gone|no longer)\b[^.]{0,80}?[,;:]\s*(?:now|instead)\b/i,            // the new behavior after a comma, semicolon or colon
  /\b\d+(?:\.\d+)?\s*ms,?\s*was\b/i,
  /\bwas\s+\d+(?:\.\d+)?\s*ms\b|\btook\s+\d+(?:\.\d+)?\s*ms\b/i,
  /\bdocs\/[\w-]+/,
];

const kindOf = (f) => /\.cs$/i.test(f) ? "cs" : /\.(ps1)$/i.test(f) ? "ps1" : /\.py$/i.test(f) ? "py" : "c";

/** C-like files (.cs, .ts, .js): [{ line, text, code, open, close }] per line. Strings and chars are skipped ("//" in a URL is not a comment). */
function commentLines(src, isCs) {
  const out = [];
  const lines = src.split(/\r?\n/);
  let inBlock = false;
  for (let n = 0; n < lines.length; n++) {
    const s = lines[n];
    let text = "", code = false, open = false, close = false;
    let i = 0;
    while (i < s.length) {
      if (inBlock) {
        const e = s.indexOf("*/", i);
        if (e < 0) { text += s.slice(i) + " "; i = s.length; } else { text += s.slice(i, e) + " "; i = e + 2; inBlock = false; close = true; }
        continue;
      }
      const c = s[i], d = s[i + 1];
      if (c === " " || c === "\t") { i++; continue; }
      if (c === "/" && d === "/") { text += s.slice(i + 2); i = s.length; continue; }
      if (c === "/" && d === "*") { inBlock = true; open = s[i + 2] === "*" && s[i + 3] !== "/" ? "doc" : "block"; i += 2; continue; }
      code = true;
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
    out.push({ line: n + 1, text, code, open, close: close && !inBlock });
  }
  return out;
}

/** .py / .ps1: the same per-line shape. # starts a comment outside a string; .ps1 also has <# #> blocks and @" "@ here-strings,
 *  .py has ''' / """ strings over several lines (a docstring is a string, not a comment). */
function hashLines(src, isPs) {
  const out = [];
  const lines = src.split(/\r?\n/);
  let inBlock = false;      // .ps1 <# #>
  let inStr = null;         // the closing token of a multi-line string
  for (let n = 0; n < lines.length; n++) {
    const s = lines[n];
    let text = "", code = false, open = false, close = false;
    let i = 0;
    if (inStr) {
      code = true;
      if (isPs) { if (/^\s*["']@/.test(s) && s.trimStart()[0] === inStr) inStr = null; out.push({ line: n + 1, text, code, open, close }); continue; }
      const e = s.indexOf(inStr);
      if (e < 0) { out.push({ line: n + 1, text, code, open, close }); continue; }
      i = e + 3; inStr = null;
    }
    while (i < s.length) {
      if (inBlock) {
        const e = s.indexOf("#>", i);
        if (e < 0) { text += s.slice(i) + " "; i = s.length; } else { text += s.slice(i, e) + " "; i = e + 2; inBlock = false; close = true; }
        continue;
      }
      const c = s[i];
      if (c === " " || c === "\t") { i++; continue; }
      if (isPs && c === "<" && s[i + 1] === "#") { inBlock = true; open = "block"; i += 2; continue; }
      if (c === "#") { text += s.slice(i + 1); i = s.length; continue; }
      code = true;
      if (isPs && c === "@" && (s[i + 1] === '"' || s[i + 1] === "'") && s.slice(i + 2).trim() === "") { inStr = s[i + 1]; i = s.length; continue; }
      if (!isPs && (s.startsWith('"""', i) || s.startsWith("'''", i))) {
        const q = s.slice(i, i + 3);
        const e = s.indexOf(q, i + 3);
        if (e < 0) { inStr = q; i = s.length; } else i = e + 3;
        continue;
      }
      if (c === '"' || c === "'") {
        let j = i + 1, closed = false;
        while (j < s.length) {
          if (!isPs && s[j] === "\\") { j += 2; continue; }
          if (isPs && c === '"' && s[j] === "`") { j += 2; continue; }
          if (s[j] === c) { if (isPs && s[j + 1] === c) { j += 2; continue; } closed = true; break; }
          j++;
        }
        i = closed ? j + 1 : s.length;
        continue;
      }
      i++;
    }
    out.push({ line: n + 1, text, code, open, close: close && !inBlock });
  }
  return out;
}

function readLines(src, kind) {
  return kind === "py" || kind === "ps1" ? hashLines(src, kind === "ps1") : commentLines(src, kind === "cs");
}

function isHistory(text, file) {
  let t = text.replace(BLANK, " ");
  if (file && TEST_ID_FILE.test(file)) t = t.replace(TEST_ID, " ");
  return PATTERNS.some((p) => p.test(t));
}

/** The header: comment lines from the top of the file to the first code line. Blank lines, a shebang / "use strict" / coding line,
 *  C# usings and namespace / brace lines are passed over; a line with only a delimiter (/*, *\/, <#, #>) does not count. */
function headerLength(rows, src, kind) {
  const lines = src.split(/\r?\n/);
  let n = 0;
  for (const r of rows) {
    const raw = lines[r.line - 1].trim();
    if (/^#!|^#\s*-\*-|^#requires\b/i.test(raw)) continue;
    const content = /\w/.test(r.text);
    if (!r.code) { if (content) n++; continue; }
    const passOver = /^["']use strict["'];?(\s*\/\/.*)?$/.test(raw)
      || (kind === "cs" && (/^using\s[\w.=\s]+;/.test(raw) || /^namespace\s[\w.]+\s*;?/.test(raw) || /^\{/.test(raw)));
    if (!passOver) break;
    if (content) n++;
  }
  return n;
}

/** Stacked doc blocks (TS / JS): a /** *\/ block followed, past blank lines only, by another one documents nothing. One hit per pair. */
function stackedDocs(rows, src) {
  const lines = src.split(/\r?\n/);
  const hits = [];
  // A doc block before any code is the file header: it documents the file, so it does not start a pair.
  let lastDocEnd = -1, inDoc = false, sawCode = false, header = false;
  for (let k = 0; k < rows.length; k++) {
    const r = rows[k];
    const blank = !lines[k].trim();
    if (r.open === "doc" && !r.code) {
      if (lastDocEnd >= 0) hits.push(r.line);
      header = !sawCode;
      inDoc = !r.close; lastDocEnd = r.close && !header ? k : -1;
      continue;
    }
    if (inDoc) { if (r.close) { inDoc = false; lastDocEnd = r.code || header ? -1 : k; } if (r.code) sawCode = true; continue; }
    if (blank) continue;
    if (r.code) sawCode = true;
    lastDocEnd = -1;
  }
  return hits;
}

// ---- LOGBRACE: {Name} inside a non-interpolated piece of a C# log call (it prints literally) ----
const LOG_CALL = /\b(?:Mod\.Log\.\w+|SkiLog\.\w+|LogAfterFrame|ErrorLatch\.\w+|Log\.(?:Info|Warn|Error|Debug))\s*\(/g;
// A hole: a name or a call, with an optional numeric format (F0, N2, 0.00). "{on:false}" (bridge op text) is not one.
const NAME_HOLE = /\{[A-Za-z_][\w.]*(?:\([^)]*\))?(?::(?:[A-Za-z]\d{0,2}|[0#.,%]+))?\}/;

/** Returns the non-interpolated string literals of the call that starts at `at` (the index of its open paren), and the call's end. */
function logPieces(code, at) {
  const plain = [];
  let depth = 0, i = at;
  for (; i < code.length; i++) {
    const c = code[i];
    if (c === "(") depth++;
    else if (c === ")") { if (--depth === 0) break; }
    else if (c === '"') {
      let j = i - 1, interp = false, verbatim = false;
      while (j >= 0 && (code[j] === "$" || code[j] === "@")) { if (code[j] === "$") interp = true; else verbatim = true; j--; }
      const end = skipString(code, i, interp, verbatim);
      if (!interp) plain.push(code.slice(i + 1, end - 1));
      i = end - 1;
    } else if (c === "'") { i = code.indexOf("'", i + (code[i + 1] === "\\" ? 3 : 2)); if (i < 0) break; }
  }
  return { plain, end: i };
}

/** Index after the closing quote of the literal whose opening quote is at i. Interpolation holes may hold nested strings. */
function skipString(code, i, interp, verbatim) {
  let j = i + 1;
  while (j < code.length) {
    const c = code[j];
    if (!verbatim && c === "\\") { j += 2; continue; }
    if (c === '"') { if (verbatim && code[j + 1] === '"') { j += 2; continue; } return j + 1; }
    if (interp && c === "{") {
      if (code[j + 1] === "{") { j += 2; continue; }
      let d = 1; j++;
      while (j < code.length && d > 0) {
        if (code[j] === '"') { j = skipString(code, j, code[j - 1] === "$", code[j - 1] === "@"); continue; }
        if (code[j] === "{") d++; else if (code[j] === "}") d--;
        j++;
      }
      continue;
    }
    j++;
  }
  return j;
}

/** C# source with every comment replaced by spaces (strings kept), so a log call can be read across lines. \`str\` marks the
 *  string spans: a log call quoted inside a string (a source-pinning test) is not a call. */
function stripCsComments(src) {
  let out = "", i = 0;
  const str = [];
  while (i < src.length) {
    const c = src[i], d = src[i + 1];
    if (c === "/" && d === "/") { while (i < src.length && src[i] !== "\n") { out += " "; i++; } continue; }
    if (c === "/" && d === "*") { const e = src.indexOf("*/", i + 2); const stop = e < 0 ? src.length : e + 2; out += src.slice(i, stop).replace(/[^\n]/g, " "); i = stop; continue; }
    if (c === '"') {
      let j = i - 1, interp = false, verbatim = false;
      while (j >= 0 && (src[j] === "$" || src[j] === "@")) { if (src[j] === "$") interp = true; else verbatim = true; j--; }
      const e = skipString(src, i, interp, verbatim);
      str.push([i, e]); out += src.slice(i, e); i = e; continue;
    }
    if (c === "'" ) { const e = src.indexOf("'", i + (src[i + 1] === "\\" ? 3 : 2)); const stop = e < 0 ? i + 1 : e + 1; out += src.slice(i, stop); i = stop; continue; }
    out += c; i++;
  }
  return { code: out, str };
}

function logBraces(src) {
  const { code, str } = stripCsComments(src);
  const inString = (k) => str.some(([a, b]) => k > a && k < b);
  const hits = [];
  LOG_CALL.lastIndex = 0;
  let m;
  while ((m = LOG_CALL.exec(code))) {
    if (inString(m.index)) continue;
    const at = m.index + m[0].length - 1;
    const { plain, end } = logPieces(code, at);
    for (const p of plain) {
      const h = NAME_HOLE.exec(p);
      if (h) hits.push({ line: code.slice(0, m.index).split("\n").length, text: h[0] });
    }
    if (end > at) LOG_CALL.lastIndex = end;
  }
  return hits;
}

function trackedFiles() {
  const r = spawnSync("git", ["ls-files", "-z", "--", "*.cs", "*.ts", "*.tsx", "*.js", "*.cjs", "*.mjs", "*.ps1", "*.py"], { cwd: ROOT, maxBuffer: 1 << 28 });
  if (r.status !== 0) throw new Error("git ls-files failed: " + (r.stderr || "").toString());
  return r.stdout.toString("utf8").split("\0").filter((f) => f && EXT.test(f)).sort();
}

/** Scans one file's text. Pure, so the self-test can feed it. */
function scanText(file, src, verbose) {
  const kind = kindOf(file);
  const rows = readLines(src, kind);
  let history = 0;
  for (const c of rows) {
    if (!c.text.trim() || !isHistory(c.text, file)) continue;
    history++;
    if (verbose) console.log(`${file}:${c.line}: ${c.text.trim()}`);
  }
  if (/\.(ts|tsx|js|cjs|mjs)$/i.test(file)) for (const l of stackedDocs(rows, src)) {
    history++;
    if (verbose) console.log(`${file}:${l}: stacked /** */ block (the one above documents nothing)`);
  }
  const header = headerLength(rows, src, kind);
  const braces = kind === "cs" ? logBraces(src) : [];
  return { history, header, braces };
}

function scan(files, verbose) {
  const counts = {}, headers = {}, braces = [];
  for (const f of files) {
    const p = path.join(ROOT, f);
    if (!fs.existsSync(p)) continue;
    const r = scanText(f, fs.readFileSync(p, "utf8"), verbose);
    if (r.history > 0) counts[f] = r.history;
    if (r.header > HEADER_MAX) headers[f] = r.header;
    for (const b of r.braces) braces.push(`${f}:${b.line}: ${b.text} in a non-interpolated piece of a log call prints literally (add $ to that piece)`);
  }
  return { counts, headers, braces };
}

/** The baseline of a path: its own entry, else the entry of an untracked path with the same file name (a moved file). */
function baselineOf(file, base, tracked, floor) {
  if (file in base) return { n: base[file], from: null };
  const name = path.basename(file);
  for (const k of Object.keys(base)) if (path.basename(k) === name && !tracked.has(k)) return { n: base[k], from: k };
  return { n: floor, from: null };
}

/** Compares counts with the baseline. Pure, so the self-test can feed it. `floor` = what a file not in the baseline may have. */
function evaluate(counts, base, tracked, what = "history comment line(s)", floor = 0) {
  const fails = [], below = [], raises = [];
  for (const [f, n] of Object.entries(counts)) {
    const b = baselineOf(f, base, tracked, floor);
    if (n > b.n) {
      const why = f in base ? "" : b.from ? ` (moved from ${b.from})` : " (not in the baseline: new file? a moved one: run --write --allow-raise)";
      fails.push(`${f}: ${n} ${what}, baseline ${b.n}${why}`);
      raises.push(f);
    } else if (n < b.n) below.push(`${f}: ${n} (baseline ${b.n})`);
  }
  for (const [f, b] of Object.entries(base)) if (tracked.has(f) && !(f in counts) && b > floor) below.push(`${f}: ${counts[f] || floor} (baseline ${b})`);
  return { fails, below, raises };
}

function selfTest() {
  let ok = true;
  const say = (m) => { console.log("self-test: " + m); ok = false; };
  const bad = [
    "r96: day log spike", "fix R3 here", "T222 follow-up", "S1a plan", "W14 wave", "see DECISIONS 858", "FIX-LIST 12",
    "since 2026-12-10 it", "was 5 m, now 3 m", "was 0.61 ms; now 0.2", "this used to run first", "critique M1", "owner call 3",
    "0.61 ms, was 5.7", "took 44.85 ms", "r8-testpass B2", "P0f then P3a", "B5b rule", "1.1 T3 plan", "fix check M3", "fix round 2",
    "see docs/research/foo", "the r2 cost", "the bar (contract 33)", "Hub contract 76: a rider", "the critic flagged it", "CRITIC RULE",
    "the lever is gone since the rewrite", "it no longer scrolls after 1.0.4", "no longer drawn (T96)", "the chip is gone; now the dock holds it",
    "the strip no longer jumps since T246", "the 12-12 check showed", "seen in the playtest", "the owner picked it",
  ];
  const good = [
    "Vanilla Game.cs:1512 sets this", "R8 texture, R16 height", "the value is used to place it", "it is used to seed", "the seed used to pick",
    "sample 100 ms apart", "was an int before", "uses 4 threads", "gate R17 reads it", "check-bundle R4 finds", "fails gate T29.2",
    "rules R5 / R13", "The owner calls Request", "radius r2 of the disc", "name ft5-r1", "tests TB-R9 and T350-*", "keys (R1, R2, R16)",
    "rack V1 = R1 10 pairs + 3 boards", "was an old name, so now we use it", "the binding contract holds", "a critical path",
    "the owner entity of a sub-object",
    "until the batch is gone or stopped", "the tool no longer holds the plan", "a run gone or no longer in the catalog since the click is refused",
    "a lock whose pid is gone is stale", "a rider who may no longer board leaves", "every lodge is gone: no stale seat rows",
  ];
  for (const t of bad) if (!isHistory(t)) say("should match: " + t);
  for (const t of good) if (isHistory(t)) say("should NOT match: " + t);
  if (!isHistory("T12.34 the lit chip", "mod/SkiResortUI/src/hub/a.ts")) say("a T12.34 outside the rule tests must match");
  if (isHistory("T12.34 the lit chip", "mod/SkiResortUI/tools/test-hub-rules.js")) say("a test id in test-hub-rules.js must not match");
  if (!isHistory("T12 (r25 hubbuild) the families", "mod/SkiResortUI/tools/test-hub-rules.js")) say("a round tag in test-hub-rules.js must still match");
  // C#: a trailing comment after a string, a block comment, a verbatim string with quotes and slashes.
  const cs = commentLines('var u = "http://x/y"; // r5 tag\n/* a\n T99 */\nvar s = @"a ""//"" b"; // fine\n', true).filter((r) => r.text.trim());
  if (cs.length !== 4) say("C# scanner found " + cs.length + " comment lines, want 4");
  else if (!isHistory(cs[0].text) || !isHistory(cs[2].text) || isHistory(cs[3].text)) say("C# comment text mis-read");
  // TS with CRLF: a template literal and a regex-free string hold // without being a comment.
  const ts = commentLines("const a = `x // r7 ${1}`;\r\nconst b = 'http://y'; // T123 note\r\n/** r4 */\r\n", false).filter((r) => r.text.trim());
  if (ts.length !== 2 || !isHistory(ts[0].text) || !isHistory(ts[1].text)) say("TS / CRLF scanner found " + ts.length + " comment lines, want 2");
  // .py: # after code counts, # in a string and in a """ string over two lines does not.
  const py = hashLines('x = "a # r5"  # T123 note\ns = """\n# r7 in a docstring\n"""\n# r9 real\n', false).filter((r) => r.text.trim());
  if (py.length !== 2 || !/T123/.test(py[0].text) || !/r9/.test(py[1].text)) say("py scanner found " + py.map((r) => r.text).join("|") + ", want T123 and r9");
  // .ps1: <# #> block, # after code, # in a string and in a here-string does not.
  const ps = hashLines("<#\n r5 synopsis\n#>\n$a = 'x # r6' # T124 note\n$h = @\"\n# r7 here\n\"@\n", true).filter((r) => r.text.trim());
  if (ps.length !== 2 || !/r5/.test(ps[0].text) || !/T124/.test(ps[1].text)) say("ps1 scanner found " + ps.map((r) => r.text).join("|") + ", want r5 and T124");
  // Header length: delimiters do not count; C# usings are passed over; code ends it.
  const h1 = scanText("a/X.cs", "// one\n// two\nusing System;\n// three\nnamespace A\n{\n    /// four\n    class X {}\n}\n// not header\n").header;
  if (h1 !== 4) say("C# header length " + h1 + ", want 4");
  const h2 = scanText("a/x.ts", "/*\n * one\n * two\n */\nimport x from 'y';\n// not header\n").header;
  if (h2 !== 2) say("TS header length " + h2 + ", want 2");
  const h3 = scanText("a/x.ps1", "<#\n.SYNOPSIS\n  one\n#>\n# two\nparam()\n# no\n").header;
  if (h3 !== 3) say("ps1 header length " + h3 + ", want 3");
  const h4 = scanText("a/x.py", "#!/usr/bin/env python\n# one\n# two\nimport os\n").header;
  if (h4 !== 2) say("py header length " + h4 + ", want 2");
  // Stacked doc blocks: two /** */ blocks with only a blank line between count once; a doc block before code does not.
  const st = scanText("a/x.ts", "/** header */\nconst z = 0;\n/** a */\n\n/**\n * b\n */\nexport const x = 1;\n/** c */\nexport const y = 2;\n").history;
  if (st !== 1) say("stacked doc blocks counted " + st + ", want 1");
  // LOGBRACE: a {Name} in a plain piece of a log call fails; in a $ piece, a format {0} and a nested string do not.
  const lb = scanText("a/L.cs", [
    'Mod.Log.Info($"A {x} " +',
    '    "B {SkiRunOwnershipSystem.TetherMeters:F0} m");',
    'Mod.Log.Info($"C {(ok ? "yes" : "no")} {{literal}}" + " D {0}");',
    'SkiLog.Ent("E [tag]: plain {on:false}");',
    'Check(o.Contains("LogAfterFrame(\$\\"R {m_Day}\\")"));',
    '// Mod.Log.Info("F {x}") in a comment',
  ].join("\n")).braces;
  if (lb.length !== 1 || lb[0].line !== 1 || !/TetherMeters/.test(lb[0].text)) say("LOGBRACE found " + JSON.stringify(lb) + ", want one hit at line 1 (TetherMeters)");
  // Ratchet: a rise fails, a new file fails, a decrease passes, a moved file keeps its baseline.
  const base = { "a/One.cs": 3, "a/Gone.cs": 2 };
  const tracked = new Set(["a/One.cs", "b/Moved.cs", "c/New.cs"]);
  if (evaluate({ "a/One.cs": 4 }, base, tracked).fails.length !== 1) say("a rise must fail");
  const r2 = evaluate({ "c/New.cs": 1 }, base, tracked);
  if (r2.fails.length !== 1 || !/new file/.test(r2.fails[0])) say("a new file with history must fail");
  const r3 = evaluate({ "a/One.cs": 1 }, base, tracked);
  if (r3.fails.length !== 0 || r3.below.length !== 1) say("a decrease must pass and be listed");
  if (evaluate({ "b/Gone.cs": 2 }, base, new Set(["b/Gone.cs"])).fails.length !== 0) say("a moved file must keep the baseline of its old path");
  // Header ratchet: a new file may have 8 header lines, not 9; a baselined header may shrink, not grow.
  if (evaluate({ "c/New.cs": 9 }, {}, tracked, "header line(s)", HEADER_MAX).fails.length !== 1) say("a new 9-line header must fail");
  if (evaluate({ "a/One.cs": 12 }, { "a/One.cs": 11 }, tracked, "header line(s)", HEADER_MAX).fails.length !== 1) say("a grown header must fail");
  if (evaluate({}, { "a/One.cs": 11 }, tracked, "header line(s)", HEADER_MAX).below.length !== 1) say("a header cut to 8 must be listed below");
  console.log(ok ? "check-comment-history self-test: PASS" : "check-comment-history self-test: FAIL");
  return ok;
}

function readBaseline() {
  if (!fs.existsSync(BASELINE)) return { history: {}, header: {} };
  const j = JSON.parse(fs.readFileSync(BASELINE, "utf8"));
  // The older form was the history map alone.
  return j.history || j.header ? { history: j.history || {}, header: j.header || {} } : { history: j, header: {} };
}

function main() {
  const args = process.argv.slice(2);
  if (args.includes("--self-test")) process.exit(selfTest() ? 0 : 1);
  const verbose = args.includes("--verbose");
  const t0 = Date.now();
  const files = trackedFiles();
  const tracked = new Set(files);
  const { counts, headers, braces } = scan(files, verbose);
  const total = Object.values(counts).reduce((a, b) => a + b, 0);
  const hTotal = Object.values(headers).reduce((a, b) => a + b - HEADER_MAX, 0);
  const base = readBaseline();
  const baseTotal = Object.values(base.history).reduce((a, b) => a + b, 0);
  const res = evaluate(counts, base.history, tracked);
  const hres = evaluate(headers, base.header, tracked, "header line(s)", HEADER_MAX);
  if (args.includes("--write")) {
    const raises = [...res.fails, ...hres.fails];
    if (raises.length && !args.includes("--allow-raise")) {
      for (const l of raises) console.log("RAISE " + l);
      console.log("check-comment-history: --write refuses to raise a count (the baseline only goes down). Remove the history comments or cut the header, or pass --allow-raise for a moved file.");
      process.exit(1);
    }
    const sort = (m) => { const o = {}; for (const k of Object.keys(m).sort()) o[k] = m[k]; return o; };
    fs.writeFileSync(BASELINE, JSON.stringify({ history: sort(counts), header: sort(headers) }, null, 2) + "\n");
    console.log(`check-comment-history: wrote ${Object.keys(counts).length} file(s), ${total} history comment line(s), ${Object.keys(headers).length} header(s) over ${HEADER_MAX} to tools/comment-history-baseline.json`);
    return;
  }
  const fails = [...res.fails, ...hres.fails.map((l) => "HEADER " + l), ...braces.map((l) => "LOGBRACE " + l)];
  for (const l of fails) console.log("FAIL " + l);
  if (res.fails.length) console.log("Remove the round tag / decision or contract number / date / review or was-now narration from the comment (CONTRIBUTING.md, \"Remove\"); --verbose lists the lines.");
  if (hres.fails.length) console.log(`Cut the file header to ${HEADER_MAX} lines: purpose and constraints; a long engine explanation goes to mod/SkiResortMod/EngineNotes/<File>.md.`);
  const below = res.below.length + hres.below.length;
  if (below && !fails.length) console.log(`note: ${below} file(s) below baseline; run --write to lower it`);
  console.log(`check-comment-history: ${files.length} file(s), ${total} history comment line(s), baseline ${baseTotal}; ${Object.keys(headers).length} header(s) over ${HEADER_MAX} (+${hTotal} lines); ${braces.length} log brace(s), ${Date.now() - t0} ms - ${fails.length ? "FAIL" : "PASS"}`);
  process.exit(fails.length ? 1 : 0);
}

if (require.main === module) main();
else module.exports = { scanText, isHistory, HEADER_MAX };
