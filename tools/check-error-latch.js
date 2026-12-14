// Gate ERRORLATCH: a "!!!" log line that is written once per load goes through ErrorLatch (mod/SkiResortMod/Systems/ErrorLatch.cs),
// never through a hand-rolled bool. A hand-rolled latch was reset by hand in each system's load hook, and two systems forgot it: a throw
// on a later load then disabled them with no line at all. ErrorLatch resets itself at every Game or Editor load.
// Rule 1 (LATCHPAIR): a bool field whose name contains "Logged" must not be set to true within 4 lines of a string literal holding "!!!".
// Rule 2 (LATCHCOPY): no readonly ErrorLatch or HotkeyState field (mutable structs: a call on a readonly field mutates a copy, so it never latches).
// Ratchet: BASELINE pairs may stay (0: none). Usage: node tools/check-error-latch.js [--self-test]
"use strict";
const fs = require("fs");
const path = require("path");

const ROOTS = [path.join(__dirname, "..", "mod", "SkiResortMod"), path.join(__dirname, "testbridge")];
const BASELINE = 0;
const WINDOW = 4;

function walk(dir, out) {
  if (!fs.existsSync(dir)) return out;
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) {
      if (e.name !== "bin" && e.name !== "obj" && e.name !== "node_modules") walk(p, out);
    } else if (e.name.endsWith(".cs")) out.push(p);
  }
  return out;
}

/** The code part of each line: comments dropped (a // inside a string literal is kept), string literals kept. */
function codeLines(text) {
  return text.split(/\r?\n/).map((l) => {
    const t = l.trim();
    if (t.startsWith("//") || t.startsWith("*") || t.startsWith("/*")) return "";
    let inStr = false;
    for (let i = 0; i < l.length; i++) {
      const c = l[i];
      if (c === "\\" && inStr) { i++; continue; }
      if (c === '"') inStr = !inStr;
      else if (!inStr && c === "/" && l[i + 1] === "/") return l.slice(0, i);
    }
    return l;
  });
}

/** Returns "file:line: text" findings for one file's text. */
function scan(name, text) {
  const lines = codeLines(text);
  const out = [];
  // bool fields (and locals) whose name contains Logged: "bool a, m_XLogged, b;" or "bool m_XLogged = false;"
  const flags = new Set();
  for (const l of lines) {
    const m = /\bbool\s+([^;=(){}]+?)\s*(?:=[^;]*)?;/.exec(l);
    if (!m) continue;
    for (const n of m[1].split(",")) {
      const id = n.trim().split(/\s|=/)[0];
      if (/Logged/.test(id)) flags.add(id);
    }
  }
  const bang = lines.map((l) => /"[^"]*!!!/.test(l));
  lines.forEach((l, i) => {
    for (const f of flags) {
      if (!new RegExp(`\\b${f}\\s*=\\s*true\\b|=\\s*${f}\\s*=\\s*true\\b`).test(l)) continue;
      for (let j = Math.max(0, i - WINDOW); j <= Math.min(lines.length - 1, i + WINDOW); j++) {
        if (bang[j]) {
          out.push(`${name}:${i + 1}: LATCHPAIR ${f} guards the "!!!" line at ${j + 1} (use ErrorLatch: Fail or Take)`);
          break;
        }
      }
    }
    if (/\breadonly\s+(ErrorLatch|HotkeyState)\b/.test(l)) out.push(`${name}:${i + 1}: LATCHCOPY readonly ErrorLatch / HotkeyState (a call mutates a copy)`);
  });
  return out;
}

if (process.argv.includes("--self-test")) {
  const classic =
    "class A {\n  private bool m_Armed, m_ErrorLogged;\n  void U() {\n    try { } catch (Exception e) {\n      if (!m_ErrorLogged)\n" +
    "      {\n        m_ErrorLogged = true;\n        Mod.Log.Error($\"!!! {nameof(A)} EXCEPTION — off:\\n{e}\");\n      }\n    }\n  }\n}\n";
  const early =
    "class B {\n  private bool m_PlacerErrorLogged;\n  void Fail(Exception e) {\n    if (m_PlacerErrorLogged)\n      return;\n" +
    "    m_PlacerErrorLogged = true;\n    Mod.Log.Error(\"!!! B placer EXCEPTION:\\n\" + e);\n  }\n}\n";
  const other = "class C {\n  private bool m_CapLogged;\n  void U() {\n    if (!m_CapLogged) { m_CapLogged = true; Mod.Log.Warn(\"C: capped\"); }\n  }\n}\n";
  const latch = "class D {\n  private ErrorLatch m_Error;\n  void U(Exception e) {\n    m_Error.Fail(nameof(D), \" — off\", e);\n  }\n}\n";
  const comment = "class E {\n  private bool m_SeenLogged;\n  void U() {\n    m_SeenLogged = true;   // one \"!!!\" per load\n  }\n}\n";
  const copy = "class F {\n  private readonly ErrorLatch m_Error;\n}\n";
  const results = [
    scan("classic", classic).length === 1,
    scan("early", early).length === 1,
    scan("other", other).length === 0,
    scan("latch", latch).length === 0,
    scan("comment", comment).length === 0,
    scan("copy", copy).length === 1 && scan("copy", copy)[0].includes("LATCHCOPY"),
  ];
  if (results.some((r) => !r)) {
    console.error("check-error-latch: SELF-TEST FAIL " + JSON.stringify(results));
    process.exit(1);
  }
  console.log("check-error-latch: self-test PASS (3 planted faults caught, 3 clean cases pass)");
  process.exit(0);
}

const findings = [];
let files = 0;
for (const root of ROOTS) {
  for (const file of walk(root, [])) {
    files++;
    findings.push(...scan(path.relative(path.join(__dirname, ".."), file).replace(/\\/g, "/"), fs.readFileSync(file, "utf8")));
  }
}
if (findings.length > BASELINE) {
  console.error(`check-error-latch: FAIL, ${findings.length} finding(s) (baseline ${BASELINE}):\n  ` + findings.join("\n  "));
  process.exit(1);
}
console.log(`check-error-latch: PASS (${files} file(s), ${findings.length} hand-rolled "!!!" latch(es), baseline ${BASELINE})`);
