// Gate TRAILTERRAIN (1.1, PLAN-1.1 T2a): a trail stroke never writes the terrain, and the trail files reach it through one reviewed door only.
// The trail tool is our own ToolBaseSystem with a terrain raycast only. This gate keeps the terrain-writing types out of the trail files.
// Rule: no code line (comments stripped) in mod/SkiResortMod/**/Trail*.cs names the vanilla terrain tool, a terraforming type, a brush,
// a creation definition, a brush apply call or our HeightmapWriter. The doors (DOORS): only TrailSystem.PipeEarth.cs names PipeBedWriter,
// only TrailSystem.TrackEarth.cs names TrackBed. A door file names its own writer only. No exception marker.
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

/** The writer each door file may name, and no other file. */
const DOORS = [
  { file: "TrailSystem.PipeEarth.cs", writer: "PipeBedWriter" },
  { file: "TrailSystem.TrackEarth.cs", writer: "TrackBed" },
];
const doorRe = DOORS.map((d) => ({ file: d.file, re: new RegExp("\\b" + d.writer + "\\b") }));

/** Returns "file:line: text" failures for one file's text. */
function scan(name, text) {
  const out = [];
  const raw = text.split(/\r?\n/);
  const base = path.basename(name);
  codeLines(text).forEach((l, i) => {
    let m = forbidden.exec(l);
    for (const d of doorRe) if (!m && d.file !== base) m = d.re.exec(l);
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
    ["TrailSystem.PipeEarth.cs", "private PipeBedWriter m_Bed;\n", 0],
    ["TrailSystem.PipeEarth.cs", "var w = new HeightmapWriter(a, b);\n", 1],
    ["TrailSystem.TrackEarth.cs", "private TrackBed m_TrackBed;\n", 0],
    ["bad6", "TrackBed bed = m_Trails.Bed;\n", 1],   // a TrackBed outside its door
    ["TrailSystem.TrackEarth.cs", "var w = new HeightmapWriter(a, b);\n", 1],   // a HeightmapWriter in the door
    ["TrailSystem.TrackEarth.cs", "private PipeBedWriter m_Bed;\n", 1],   // a door names its own writer only
    ["ok1", "// the vanilla TerrainToolSystem is not used (history)\nint x = 1;\n", 0],
    ["ok2", "Mod.Log.Info(\"no Brush entities, no TerraformingData\");\n", 0],
    ["ok3", "float brushSize = 3f; // BrushPrefab is not named in code\n", 0],
  ];
  const results = cases.map(([n, t, want]) => scan(n, t).length === want);
  if (results.some((r) => !r)) {
    console.error("check-trail-terrain: SELF-TEST FAIL " + JSON.stringify(results));
    process.exit(1);
  }
  console.log("check-trail-terrain: self-test PASS (9 planted faults caught, 5 clean cases pass)");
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
