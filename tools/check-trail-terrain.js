// Gate TRAILTERRAIN (1.1, PLAN-1.1 T2a): a trail stroke never writes the terrain, and the trail files reach it through one reviewed door only.
// History: the first T2a build drove the vanilla terrain tool with a runtime terraforming prefab whose target was meant to be None. In game,
// 3 strokes raised the terrain by up to 92 m and the next save kept it (T2a-REPORT 8). The tool is now our own ToolBaseSystem with a
// terrain raycast only (weekend call, T2a-REPORT 3). This gate keeps the terrain-writing types out of the trail files for good.
// Rule: no code line (comments stripped) in mod/SkiResortMod/**/Trail*.cs names the vanilla terrain tool, a terraforming type, a brush,
// a creation definition, a brush apply call or our HeightmapWriter. The one door: a halfpipe's bed goes through
// PipeBedWriter, and only TrailSystem.PipeEarth.cs may name it (BED_DOOR). No exception marker: a trail stroke never edits terrain.
// Usage: node tools/check-trail-terrain.js [--self-test]
"use strict";
const fs = require("fs");
const path = require("path");

const root = path.join(__dirname, "..", "mod", "SkiResortMod");
const forbidden = /\b(TerrainToolSystem|Terraforming\w*|Brush|BrushDefinition|BrushPrefab|BrushData|CreationDefinition|ApplyBrush\w*|HeightmapWriter)\b/;

function walk(dir, out) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) {
      if (e.name !== "bin" && e.name !== "obj") walk(p, out);
    } else if (/^Trail[\w.]*\.cs$/.test(e.name)) out.push(p);   // partials too (TrailSystem.Edit.cs, T2b)
  }
  return out;
}

/** Code lines only: drops // comments and string literals (a log line may name the history). */
function codeLines(text) {
  return text.split(/\r?\n/).map((l) => {
    const t = l.trim();
    if (t.startsWith("//") || t.startsWith("*")) return "";
    let s = l.replace(/@?\$?"(?:[^"\\]|\\.)*"/g, '""');
    const c = s.indexOf("//");
    return c >= 0 ? s.slice(0, c) : s;
  });
}

const BED_DOOR = "TrailSystem.PipeEarth.cs";
const door = /\bPipeBedWriter\b/;

/** Returns "file:line: text" failures for one file's text. */
function scan(name, text) {
  const out = [];
  const raw = text.split(/\r?\n/);
  const isDoor = path.basename(name) === BED_DOOR;
  codeLines(text).forEach((l, i) => {
    const m = forbidden.exec(l) || (isDoor ? null : door.exec(l));
    if (m) out.push(`${name}:${i + 1}: ${m[1] || m[0]} in: ${raw[i].trim()}`);
  });
  return out;
}

if (process.argv.includes("--self-test")) {
  const cases = [
    ["bad1", "private TerrainToolSystem m_T;\n", 1],
    ["bad2", "var d = new TerraformingData { m_Target = TerraformingTarget.None };\n", 1],
    ["bad3", "foreach (Brush b in brushes) { }\n", 1],
    ["bad4", "m_Writer = new HeightmapWriter(a, b); // grade\n", 1],
    ["bad5", "private PipeBedWriter m_Bed;\n", 1],
    [BED_DOOR, "private PipeBedWriter m_Bed;\n", 0],
    [BED_DOOR, "var w = new HeightmapWriter(a, b);\n", 1],
    ["ok1", "// the vanilla TerrainToolSystem is not used (history)\nint x = 1;\n", 0],
    ["ok2", "Mod.Log.Info(\"no Brush entities, no TerraformingData\");\n", 0],
    ["ok3", "float brushSize = 3f; // BrushPrefab is not named in code\n", 0],
  ];
  const results = cases.map(([n, t, want]) => scan(n, t).length === want);
  if (results.some((r) => !r)) {
    console.error("check-trail-terrain: SELF-TEST FAIL " + JSON.stringify(results));
    process.exit(1);
  }
  console.log("check-trail-terrain: self-test PASS (6 planted faults caught, 4 clean cases pass)");
  process.exit(0);
}

const files = walk(root, []);
const failures = [];
for (const file of files) failures.push(...scan(path.relative(root, file), fs.readFileSync(file, "utf8")));
if (files.length === 0) {
  console.error("check-trail-terrain: FAIL, no Trail*.cs file found under mod/SkiResortMod (the gate would pass on nothing)");
  process.exit(1);
}
if (failures.length) {
  console.error("check-trail-terrain: FAIL, a trail file names a terrain-writing type (the trail tool never writes the terrain):\n  " + failures.join("\n  "));
  process.exit(1);
}
console.log(`check-trail-terrain: PASS (${files.length} trail file(s) scanned, no terrain-writing type)`);
