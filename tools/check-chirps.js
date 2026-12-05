// Gate CHIRPS (1.1 T321, docs/research/1.1/DESIGN-HUB-LIFE.md section 3.4): the chirp text in mod/SkiResortMod/LocaleEN.Chirps.cs
// matches the chirp catalog in mod/SkiResortMod/Systems/SkiChirpRules.cs and follows the chirp text rules.
//   Catalog  every SkiChirpKind has exactly the keys "SkiResort.Chirp[<Kind>]:0".."n-1", n = SkiChirpRules.Variants(kind), n >= 2;
//            no chirp key for an unknown kind; every account but None has a non-empty "SkiResort.ChirpAccount[<Account>]" name.
//   Text     exactly one {LINK_1} and no other placeholder (the chirp has one target: a lift, a ski area or a citizen); no digit;
//            no em dash or en dash; no semicolon; at most MaxChars characters; ends on . ! ? or a #hashtag; no double space;
//            "trail", never "run" as a noun (the rule of test-hub-rules T44); the variants of one kind differ.
// Usage: node tools/check-chirps.js [--self-test]
"use strict";
const fs = require("fs");
const path = require("path");

const ROOT = path.join(__dirname, "..");
const RULES_CS = path.join(ROOT, "mod", "SkiResortMod", "Systems", "SkiChirpRules.cs");
const TEXT_CS = path.join(ROOT, "mod", "SkiResortMod", "LocaleEN.Chirps.cs");
const MaxChars = 140;
const CHIRP_KEY = /^SkiResort\.Chirp\[([^\]]+)\]:(\d+)$/;
const ACCOUNT_KEY = /^SkiResort\.ChirpAccount\[([^\]]+)\]$/;
// test-hub-rules T44: "run"/"runs" only as a verb after these words.
const KEEP_PHRASE = /rise over run|\b(chairs|guns|they|time|game|lift|line|rope|part|which|would)( still)? runs?\b/gi;
const nounRun = (v) => /\b[Rr]uns?\b/.test(String(v).replace(KEEP_PHRASE, ""));

function enumMembers(text, name) {
  const m = new RegExp(`\\benum\\s+${name}\\s*(?::\\s*\\w+\\s*)?\\{([^}]*)\\}`).exec(text.replace(/\/\/[^\n]*/g, ""));
  if (!m) throw new Error(`no enum ${name} in SkiChirpRules.cs`);
  return m[1].split(",").map((s) => s.trim().split(/\s*=/)[0]).filter(Boolean);
}

/** SkiChirpRules.Variants: case groups that end in "return N;", and "default: return N;". Kind -> n. */
function readVariants(text, kinds) {
  const m = /static\s+int\s+Variants\s*\(\s*SkiChirpKind\s+\w+\s*\)\s*\{([\s\S]*?)\n\s{8}\}/.exec(text);
  if (!m) throw new Error("no SkiChirpRules.Variants(SkiChirpKind) in SkiChirpRules.cs");
  const out = new Map();
  let pending = [], def = null, isDefault = false;
  for (const tok of m[1].matchAll(/case\s+SkiChirpKind\.(\w+)\s*:|default\s*:|return\s+(\d+)\s*;/g)) {
    if (tok[1]) pending.push(tok[1]);
    else if (tok[0].startsWith("default")) isDefault = true;
    else {
      const n = parseInt(tok[2], 10);
      for (const k of pending) out.set(k, n);
      if (isDefault) def = n;
      pending = []; isDefault = false;
    }
  }
  for (const k of kinds) if (!out.has(k)) {
    if (def === null) throw new Error(`Variants: no count for ${k} and no default`);
    out.set(k, def);
  }
  return out;
}

/** { "key", "value" } pairs of the initializer. */
function readEntries(text) {
  const out = [];
  for (const m of text.matchAll(/\{\s*"([^"]+)"\s*,\s*"((?:[^"\\]|\\.)*)"\s*\}/g)) out.push({ key: m[1], value: JSON.parse(`"${m[2]}"`) });
  return out;
}

/** All problems of one rules text + one locale text. */
function check(rulesText, localeText) {
  const problems = [];
  const kinds = enumMembers(rulesText, "SkiChirpKind");
  const accounts = enumMembers(rulesText, "SkiChirpAccount").filter((a) => a !== "None");
  const variants = readVariants(rulesText, kinds);
  const entries = readEntries(localeText);
  const seen = new Map();
  const keys = new Set();
  for (const e of entries) {
    if (keys.has(e.key)) problems.push(`${e.key}: the key repeats`);
    keys.add(e.key);
    const c = CHIRP_KEY.exec(e.key);
    const a = ACCOUNT_KEY.exec(e.key);
    if (a) {
      if (!accounts.includes(a[1])) problems.push(`${e.key}: no such SkiChirpAccount`);
      if (!e.value.trim()) problems.push(`${e.key}: the account name is empty`);
      continue;
    }
    if (!c) { problems.push(`${e.key}: not a chirp or account key`); continue; }
    if (!kinds.includes(c[1])) { problems.push(`${e.key}: no such SkiChirpKind`); continue; }
    if (!seen.has(c[1])) seen.set(c[1], []);
    seen.get(c[1]).push({ index: parseInt(c[2], 10), value: e.value });
    const v = e.value;
    const where = `${e.key} "${v}"`;
    const ph = v.match(/\{[^}]*\}/g) || [];
    if (ph.length !== 1 || ph[0] !== "{LINK_1}") problems.push(`${where}: needs exactly one {LINK_1} and no other placeholder`);
    const plain = v.replace(/\{[^}]*\}/g, "");
    if (/\d/.test(plain)) problems.push(`${where}: a digit (write numbers as words)`);
    if (/[—–]/.test(v)) problems.push(`${where}: an em or en dash`);
    if (v.includes(";")) problems.push(`${where}: a semicolon`);
    if (v.length > MaxChars) problems.push(`${where}: ${v.length} characters, at most ${MaxChars}`);
    if (!/([.!?]|#[a-z]+)$/.test(v)) problems.push(`${where}: does not end on . ! ? or a #hashtag`);
    if (/ {2}|^\s|\s$/.test(v)) problems.push(`${where}: a double, leading or trailing space`);
    if (nounRun(v)) problems.push(`${where}: "run" as a noun; say "trail"`);
  }
  for (const k of kinds) {
    const n = variants.get(k);
    if (!(n >= 2)) problems.push(`SkiChirpRules.Variants(${k}) = ${n}: at least 2`);
    const got = (seen.get(k) || []).map((x) => x.index).sort((x, y) => x - y);
    const want = Array.from({ length: n }, (_, i) => i);
    if (got.join(",") !== want.join(",")) problems.push(`SkiResort.Chirp[${k}]: variants ${got.join(",") || "none"}, SkiChirpRules.Variants says 0..${n - 1}`);
    const texts = (seen.get(k) || []).map((x) => x.value);
    if (new Set(texts).size !== texts.length) problems.push(`SkiResort.Chirp[${k}]: two variants have the same text`);
  }
  for (const a of accounts) if (!keys.has(`SkiResort.ChirpAccount[${a}]`)) problems.push(`SkiResort.ChirpAccount[${a}]: the account has no name`);
  const variantKeys = [...seen.values()].reduce((s, l) => s + l.length, 0);
  return { problems, summary: `${kinds.length} kinds, ${variantKeys} variants, ${accounts.length} accounts` };
}

function selfTest(rulesText, localeText) {
  const base = check(rulesText, localeText);
  if (base.problems.length) return `the real files fail: ${base.problems[0]}`;
  const swapValue = (key, value) => localeText.replace(new RegExp(`(\\{\\s*"${key.replace(/[[\]]/g, "\\$&")}"\\s*,\\s*")((?:[^"\\\\]|\\\\.)*)(")`), `$1${value}$3`);
  const plants = [
    ["a digit", swapValue("SkiResort.Chirp[RecordDay]:0", "{LINK_1} had 500 skiers."), /a digit/],
    ["an em dash", swapValue("SkiResort.Chirp[RecordDay]:0", "{LINK_1} — a record."), /em or en dash/],
    ["too long", swapValue("SkiResort.Chirp[RecordDay]:0", "{LINK_1} " + "is busy ".repeat(20) + "today."), /characters, at most/],
    ["a run noun", swapValue("SkiResort.Chirp[RecordDay]:0", "{LINK_1} has a new black run."), /as a noun/],
    ["a second placeholder", swapValue("SkiResort.Chirp[RecordDay]:0", "{LINK_1} and {LINK_2} are busy."), /exactly one \{LINK_1\}/],
    ["no placeholder", swapValue("SkiResort.Chirp[RecordDay]:0", "The mountain is busy."), /exactly one \{LINK_1\}/],
    ["a missing variant", localeText.replace(/\{\s*"SkiResort\.Chirp\[RecordDay\]:2"[^\n]*\n/, ""), /RecordDay\]: variants 0,1,/],
    ["an extra variant", localeText.replace(/(\{\s*"SkiResort\.Chirp\[NewLifts\]:1"[^\n]*\n)/, `$1{ "SkiResort.Chirp[NewLifts]:2", "{LINK_1} has more lifts." },\n`), /NewLifts\]: variants 0,1,2/],
    ["an unknown kind", localeText.replace(/"SkiResort\.Chirp\[LocalUp\]:0"/, `"SkiResort.Chirp[LocalUpp]:0"`), /no such SkiChirpKind/],
    ["a missing account name", localeText.replace(/\{\s*"SkiResort\.ChirpAccount\[Patrol\]"[^\n]*\n/, ""), /Patrol\]: the account has no name/],
    ["a twin variant", swapValue("SkiResort.Chirp[RecordDay]:1", "This is the busiest day ever at {LINK_1}. Thank you, skiers!"), /same text/],
  ];
  const missed = [];
  for (const [name, text, expect] of plants) {
    if (text === localeText) { missed.push(`${name} (the plant did not apply)`); continue; }
    const r = check(rulesText, text);
    if (!r.problems.some((p) => expect.test(p))) missed.push(`${name} (got: ${r.problems.join(" | ") || "no problem"})`);
  }
  const rulesPlant = rulesText.replace(/case SkiChirpKind\.NewLifts:\s*\n/, "");
  const r = check(rulesPlant, localeText);
  if (!r.problems.some((p) => /NewLifts\]: variants 0,1, SkiChirpRules\.Variants says 0\.\.2/.test(p))) missed.push("a Variants change in SkiChirpRules.cs");
  const nounCases = [["Runs open", true], ["a black run", true], ["the lift runs", false], ["Fox trail", false]];
  for (const [v, want] of nounCases) if (nounRun(v) !== want) missed.push(`the run-noun rule on "${v}"`);
  return missed.length ? `missed: ${missed.join("; ")}` : `${plants.length + 1} planted faults caught, ${nounCases.length} run-noun cases right`;
}

function main() {
  const rulesText = fs.readFileSync(RULES_CS, "utf8");
  const localeText = fs.readFileSync(TEXT_CS, "utf8");
  if (process.argv.includes("--self-test")) {
    const msg = selfTest(rulesText, localeText);
    if (msg.startsWith("missed") || msg.startsWith("the real")) { console.log(`FAIL check-chirps self-test: ${msg}`); process.exit(1); }
    console.log(`check-chirps: self-test PASS (${msg})`);
    return;
  }
  const r = check(rulesText, localeText);
  for (const p of r.problems) console.log(`FAIL ${p}`);
  if (r.problems.length) { console.log(`FAIL check-chirps: ${r.problems.length} problem(s) (${r.summary})`); process.exit(1); }
  console.log(`PASS check-chirps: ${r.summary}; every text has one {LINK_1}, no digit, no dash, at most ${MaxChars} characters`);
}

main();
