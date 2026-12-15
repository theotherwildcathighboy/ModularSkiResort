/*
 * tools/sync-listing.js - keeps the Paradox Mods listing text in step (release-prep). Written for this repo (all rights reserved, see LICENSE).
 *
 * release/DESCRIPTION.md is the source of the listing copy. mod/SkiResortMod/Properties/PublishConfiguration.xml carries the same text in
 * <ShortDescription Value="..."/> and <LongDescription>...</LongDescription>. If you copy by hand, the two drift, so this script copies it.
 * The script fills <ChangeLog> the same way from the newest entry of release/CHANGELOG.md. (It had drifted: no depot, an old layout version.)
 * The box takes at most 5,000 characters. An entry that is longer holds a short box text between the lines <!-- box --> and
 * <!-- /box --> (invisible on GitHub). With a box, the box text is the ChangeLog. Without one, the whole entry is (the old behavior).
 *   node tools/sync-listing.js            write the short and long description from DESCRIPTION.md into the XML (BOM and line endings kept)
 *   node tools/sync-listing.js --check    change nothing. Exit 1 when any of these is true:
 *                                         - the XML text differs from DESCRIPTION.md
 *                                         - the text holds a character the XML or the Paradox Mods markdown subset cannot take (< > & `)
 *                                         - a line starts with a space or tab (the platform renders leading whitespace as a code block)
 *                                         - the short description is over 200 characters (the longest on any live listing)
 *                                         - the change log is over 5,000 characters, or a box marker is unbalanced (every
 *                                           numbered entry is checked, also an "(unreleased)" one that is not synced yet)
 *                                         The check also prints the unresolved link tokens ({{DOCS_URL}}, {{GITHUB_URL}}).
 *   node tools/sync-listing.js --self-test  run the built-in cases for the change log parsing (no file is read or written)
 *   node tools/sync-listing.js --public   with --check: also FAIL while a {{token}} is left or AccessLevel is not Public (the flip gate).
 * Source text: everything between the 3rd and 4th "---" lines (the block after the "Long description" label). The short description is the
 * first non-empty line after the "**Short description**" label.
 */
"use strict";
const fs = require("fs");
const path = require("path");

const ROOT = path.resolve(__dirname, "..");
const DESC = path.join(ROOT, "release", "DESCRIPTION.md");
const XML = path.join(ROOT, "mod", "SkiResortMod", "Properties", "PublishConfiguration.xml");
const args = process.argv.slice(2);
const check = args.includes("--check");
const publicGate = args.includes("--public");

const LOG_MAX = 5000;   // ModPublisher: "changelogEntry: Must be a string between 1 and 5000 length"
const BOX_OPEN = /<!--\s*box\s*-->/g;
const BOX_CLOSE = /<!--\s*\/box\s*-->/g;
// A released entry has a PDX version in its heading. "## 1.1.0 (unreleased)" has none: it is a draft and is never synced.
// YYYY-MM-DD is the date placeholder of a patch entry until its upload day (RELEASE-CHECKLIST: fill the date at upload).
const SYNC_HEADING = /^## \d+\.\d+\.\d+ \(PDX version -?\d*, (unreleased|YYYY-MM-DD|\d{4}-\d{2}-\d{2})\)$/m;
const ANY_HEADING = /^## \d+\.\d+\.\d+ .*$/;
const TECH_LINE = /^- (Save compatible with previous|Layout versions|Do not load in older versions):/;

/** The box of one entry body: { text, error }. No markers: text is null, error is null. */
function boxOf(body) {
  const opens = [...body.matchAll(BOX_OPEN)], closes = [...body.matchAll(BOX_CLOSE)];
  if (!opens.length && !closes.length) return { text: null, error: null };
  if (opens.length !== 1 || closes.length !== 1) return { text: null, error: "box markers are unbalanced (" + opens.length + " open, " + closes.length + " close; need exactly one pair)" };
  const a = opens[0], b = closes[0];
  if (b.index < a.index) return { text: null, error: "box close marker comes before the open marker" };
  const text = body.slice(a.index + a[0].length, b.index).replace(/\n[ \t]+/g, " ").trim();
  if (!text) return { text: null, error: "box is empty" };
  return { text, error: null };
}

/** Every numbered entry as { heading, body, sync }. sync: the heading is the form this script copies into <ChangeLog>. */
function entriesOf(cl) {
  const out = [];
  const re = /^## .*$/gm;
  const marks = [...cl.matchAll(re)];
  marks.forEach((m, i) => {
    if (!ANY_HEADING.test(m[0])) return;   // the template heading in the preamble
    const end = i + 1 < marks.length ? marks[i + 1].index : cl.length;
    out.push({ heading: m[0], body: cl.slice(m.index + m[0].length, end).trim(), sync: SYNC_HEADING.test(m[0]) });
  });
  return out;
}

/** The ChangeLog text of an entry body: the box when there is one, else the whole entry without the three technical lines. */
function logOf(body) {
  const box = boxOf(body);
  if (box.text !== null) return box.text;
  const entry = body.replace(/\n[ \t]+/g, " ").replace(/ Draft notes \(check against the build at upload\):/, "");
  return entry.split("\n").filter((l) => !TECH_LINE.test(l)).join("\n").trim();
}

/** Problems of the change log box of every numbered entry (balance, length), plus the length of the entry that is synced. */
function logProblems(entries) {
  const out = [];
  for (const e of entries) {
    const box = boxOf(e.body);
    if (box.error) out.push("CHANGELOG.md " + e.heading.slice(3) + ": " + box.error);
    else if (box.text !== null && box.text.length > LOG_MAX) out.push("CHANGELOG.md " + e.heading.slice(3) + ": box is " + box.text.length + " characters (Paradox Mods takes at most " + LOG_MAX + ")");
    else if (box.text !== null && /[<>&`]/.test(box.text)) out.push("CHANGELOG.md " + e.heading.slice(3) + ": box holds one of < > & `");
  }
  return out;
}

if (args.includes("--self-test")) {
  const fails = [];
  const eq = (name, got, want) => { if (got !== want) fails.push(name + ": got " + JSON.stringify(got) + ", want " + JSON.stringify(want)); };
  const pre = "# Changelog\n\n```\n## X.Y.Z (PDX version N, YYYY-MM-DD)\n```\n\n";
  const tech = "- Save compatible with previous: yes\n- Layout versions: A 1\n- Do not load in older versions: no\n\n";
  const old = "## 1.0.5 (PDX version 6, 2026-12-03)\n" + tech + "**Fixes:**\n- One.\n- Two.\n";
  const box = "<!-- box -->\n**Skiers:**\n- Line up.\n<!-- /box -->\n";
  // 1. no box: the old behavior, the technical lines are left out
  eq("no box", logOf(entriesOf(pre + old)[0].body), "**Fixes:**\n- One.\n- Two.");
  // 2. a box: the box text is the log
  const e2 = entriesOf(pre + "## 1.1.0 (PDX version 7, 2026-12-20)\n" + tech + box + "\n**Hub:**\n- Long note.\n\n" + old);
  eq("box text", logOf(e2[0].body), "**Skiers:**\n- Line up.");
  eq("box entry is synced", e2[0].sync, true);
  eq("box problems", logProblems(e2).length, 0);
  // 3. a box over 5,000 characters fails, also when the entry is a draft
  const big = "- " + "x".repeat(LOG_MAX) + "\n";
  const e3 = entriesOf(pre + "## 1.1.0 (unreleased)\n" + tech + "<!-- box -->\n" + big + "<!-- /box -->\n\n" + old);
  eq("big box", logProblems(e3).length, 1);
  // 4. unbalanced markers fail
  eq("open only", logProblems(entriesOf(pre + "## 1.1.0 (unreleased)\n" + tech + "<!-- box -->\n- A.\n")).length, 1);
  eq("close only", logProblems(entriesOf(pre + "## 1.1.0 (unreleased)\n" + tech + "- A.\n<!-- /box -->\n")).length, 1);
  eq("close first", logProblems(entriesOf(pre + "## 1.1.0 (unreleased)\n" + tech + "<!-- /box -->\n- A.\n<!-- box -->\n")).length, 1);
  eq("two boxes", logProblems(entriesOf(pre + "## 1.1.0 (unreleased)\n" + tech + box + box)).length, 1);
  eq("empty box", logProblems(entriesOf(pre + "## 1.1.0 (unreleased)\n" + tech + "<!-- box -->\n<!-- /box -->\n")).length, 1);
  eq("angle bracket in box", logProblems(entriesOf(pre + "## 1.1.0 (unreleased)\n" + tech + "<!-- box -->\n- a < b\n<!-- /box -->\n")).length, 1);
  // 5. an "(unreleased)" heading is never synced: the newest synced entry is the released one below it
  const e5 = entriesOf(pre + "## 1.1.0 (unreleased)\n" + tech + box + "\n" + old);
  eq("unreleased not synced", e5[0].sync, false);
  eq("first synced entry", e5.find((e) => e.sync).heading, "## 1.0.5 (PDX version 6, 2026-12-03)");
  // 6. the template heading in the preamble is no entry; a PDX-version draft (the 1.0.x flow) is synced
  eq("template skipped", entriesOf(pre + old).length, 1);
  eq("pdx draft synced", entriesOf(pre + "## 1.0.6 (PDX version 7, unreleased)\n" + tech + "- A.\n")[0].sync, true);
  // 7. a box with leading marker spacing variants
  eq("marker spacing", boxOf("<!--box-->\n- A.\n<!--  /box  -->").text, "- A.");
  for (const x of fails) console.log("FAIL self-test " + x);
  console.log(fails.length ? "FAIL" : "self-test PASS");
  process.exit(fails.length ? 1 : 0);
}

const d = fs.readFileSync(DESC, "utf8").replace(/\r\n/g, "\n");
// The long description is the text between the 3rd and 4th horizontal rules ("---" lines):
// rules 1-2 wrap the short description, rule 3 follows the "Long description" label.
const rules = d.split(/^---[ \t]*$/m);
if (rules.length < 5 || !rules[3].trim()) { console.error("DESCRIPTION.md: long description markers not found (needs 4 '---' lines)"); process.exit(2); }
const long = rules[3].trim();
const sm = d.match(/\*\*Short description\*\*[^\n]*\n\n([^\n]+)\n/);
if (!sm) { console.error("DESCRIPTION.md: short description not found"); process.exit(2); }
const short = sm[1].trim();

const problems = [];
if (/[<>&`]/.test(long)) problems.push("long description holds one of < > & ` (XML or markdown-subset hazard)");
if (/[<>&`]/.test(short)) problems.push("short description holds one of < > & `");
if (/^[ \t]+\S/m.test(long)) problems.push("long description has a line starting with a space or tab (renders as a code block)");
if (short.length > 200) problems.push("short description is " + short.length + " characters (live maximum is 200)");
// Paradox Mods takes at most 10 screenshots, each name ending in jpeg / jpg / png and at most 128 characters. The 1.0.1 publish was
// refused by the server with 11 ("screenshotNames: Must have 10 or less elements").
{
  const shots = [...fs.readFileSync(XML, "utf8").matchAll(/<Screenshot Value="([^"]*)"\s*\/>/g)].map((m) => m[1]);
  if (shots.length > 10) problems.push(shots.length + " Screenshot lines (Paradox Mods takes at most 10)");
  for (const s of shots) {
    if (!/\.(jpe?g|png)$/i.test(s) || s.length > 128) problems.push("Screenshot " + s + ": must end in .jpg / .jpeg / .png, at most 128 characters");
    else if (!fs.existsSync(path.join(path.dirname(XML), "..", s))) problems.push("Screenshot " + s + " does not exist");
  }
}

const raw = fs.readFileSync(XML, "utf8");
const bom = raw.charCodeAt(0) === 0xFEFF;
const crlf = /\r\n/.test(raw);
let x = raw.replace(/\r\n/g, "\n");
const longRe = /<LongDescription>\n?([\s\S]*?)\n?<\/LongDescription>/;
const shortRe = /<ShortDescription Value="([^"]*)" \/>/;
const curLong = (x.match(longRe) || [])[1];
const curShort = (x.match(shortRe) || [])[1];
if (curLong === undefined || curShort === undefined) { console.error("PublishConfiguration.xml: ShortDescription / LongDescription not found"); process.exit(2); }
const same = curLong.trim() === long && curShort === short;

// The change log: release/CHANGELOG.md's newest synced entry (the newest with a PDX version in its heading) into <ChangeLog>. With a box
// (<!-- box --> ... <!-- /box -->) the box text goes in. Without one, the whole entry goes in, one line per bullet, without the
// three technical lines (save compatible, layout versions, do not load in older versions): players get no technical header, and the
// docs page leaves them out too. They stay in CHANGELOG.md and GitHub. The Paradox box then opens with the first improvement group;
// a plain "Saves from x load fine." line, when wanted, is an ordinary item in the entry.
const cl = fs.readFileSync(path.join(ROOT, "release", "CHANGELOG.md"), "utf8").replace(/\r\n/g, "\n");
const clEntries = entriesOf(cl);
const synced = clEntries.find((e) => e.sync);
if (!synced) { console.error("CHANGELOG.md: newest entry not found"); process.exit(2); }
const entry = synced.body;
const log = logOf(synced.body);
if (/[<>&`]/.test(log)) problems.push("change log holds one of < > & `");
// ModPublisher refuses a longer entry at the upload ("changelogEntry: Must be a string between 1 and 5000 length", 1.0.2).
if (log.length > LOG_MAX) problems.push("change log is " + log.length + " characters (Paradox Mods takes at most " + LOG_MAX + ")" + (boxOf(entry).text === null ? ": add a box (<!-- box --> ... <!-- /box -->) with the short text" : ""));
// Every numbered entry: a draft ("(unreleased)") is not synced, but its box is held to the same rules, so the publish does not find it too long.
for (const p of logProblems(clEntries)) problems.push(p);
const logRe = /<ChangeLog>\n?([\s\S]*?)\n?[ \t]*<\/ChangeLog>/;
const curLog = (x.match(logRe) || [])[1];
if (curLog === undefined) { console.error("PublishConfiguration.xml: ChangeLog not found"); process.exit(2); }
const sameLog = curLog.trim() === log;
// The docs page is for players too: no technical lines there either. They live in CHANGELOG.md and GitHub only.
if (!/^- Layout versions: /m.test(entry)) problems.push("CHANGELOG.md newest entry has no Layout versions line");
const mdx = fs.readFileSync(path.join(ROOT, "docs-site", "src", "content", "docs", "changelog.mdx"), "utf8");
if (/^- (Save compatible with previous|Layout versions|Do not load in older versions):/m.test(mdx))
  problems.push("docs-site changelog.mdx carries a technical line (save compatible / layout versions / do not load): remove it");

const tokens = (long.match(/\{\{[A-Z_]+\}\}/g) || []).concat(x.match(/\{\{[A-Z_]+\}\}/g) || []);
const access = (x.match(/<AccessLevel Value="([^"]*)"/) || [])[1];

if (check) {
  if (!same) problems.push("PublishConfiguration.xml text differs from release/DESCRIPTION.md: run node tools/sync-listing.js");
  if (!sameLog) problems.push("PublishConfiguration.xml ChangeLog differs from release/CHANGELOG.md: run node tools/sync-listing.js");
  if (publicGate) {
    if (tokens.length) problems.push("unresolved link tokens: " + [...new Set(tokens)].join(" "));
    if (access !== "Public") problems.push("AccessLevel is " + access + ", not Public");
  } else if (tokens.length) {
    console.log("note: unresolved link tokens (fine for the unlisted stage, fatal for --public): " + [...new Set(tokens)].join(" "));
  }
  console.log("long " + long.length + " chars, short " + short.length + " chars, AccessLevel " + access);
  for (const p of problems) console.log("FAIL " + p);
  console.log(problems.length ? "FAIL" : "PASS");
  process.exit(problems.length ? 1 : 0);
}

if (problems.length) { for (const p of problems) console.log("FAIL " + p); process.exit(1); }
x = x.replace(longRe, () => "<LongDescription>\n" + long + "\n</LongDescription>");
x = x.replace(shortRe, () => '<ShortDescription Value="' + short + '" />');
x = x.replace(logRe, () => "<ChangeLog>\n" + log + "\n\t</ChangeLog>");
if (crlf) x = x.replace(/\n/g, "\r\n");
if (bom && x.charCodeAt(0) !== 0xFEFF) x = "﻿" + x;
fs.writeFileSync(XML, x, "utf8");
console.log((same ? "already in step; rewrote " : "synced ") + "PublishConfiguration.xml (long " + long.length + " chars, short " + short.length + " chars)");
