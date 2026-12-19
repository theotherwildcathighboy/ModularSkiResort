// Gate: a system never creates a command buffer from a game barrier that is closed in the phase it is registered in (Mod.cs).
// A SafeCommandBufferSystem barrier refuses CreateCommandBuffer from its own update until its AllowBarrier<T> runs. The call throws
// "Trying to create EntityCommandBuffer when it's not allowed!" and the system's catch turns it off (Game/SafeCommandBufferSystem.cs).
// Windows (Game.Common/SystemOrder.cs, 1.7.0f1): see OPEN below. The reach follows calls into other classes (check-ui-phase-deletes.js).
// Entry points: OnUpdate and OnUpdateBody of every registered system. A load hook is not checked.
// A line that must stay carries "// BARRIERPHASE-OK: <reason>" (a reason is required).
// Options: --root=<dir> scans another tree (a folder with Mod.cs); --self-test runs the planted fixtures.
"use strict";
const fs = require("fs");
const path = require("path");
const { strip, analyze, walk } = require("./check-ui-phase-deletes.js");

// EndFrameBarrier updates first in MainLoop (SystemOrder.cs:49). AllowBarrier<EndFrameBarrier> runs after PrefabSystem, ToolSystem,
// LoadGameSystem and ModificationSystem (:56, :58-60, :62). So it is closed in every phase those systems drive.
const END_FRAME_CLOSED = new Set([
  "PrefabUpdate", "PreTool", "ToolUpdate", "PostTool", "Deserialize",
  "Modification1", "Modification2", "Modification2B", "Modification3", "Modification4", "Modification4B", "Modification5", "ModificationEnd",
]);
// The other barriers open just before their phase and play back just after it (SystemOrder.cs:78-93, :735-739, :780).
const ONLY = phase => p => p === phase;
const OPEN = {
  EndFrameBarrier: p => !END_FRAME_CLOSED.has(p),
  ModificationBarrier1: ONLY("Modification1"),
  ModificationBarrier2: ONLY("Modification2"),
  ModificationBarrier2B: ONLY("Modification2B"),
  ModificationBarrier3: ONLY("Modification3"),
  ModificationBarrier4: ONLY("Modification4"),
  ModificationBarrier4B: ONLY("Modification4B"),
  ModificationBarrier5: ONLY("Modification5"),
  ModificationEndBarrier: ONLY("ModificationEnd"),
  ToolOutputBarrier: ONLY("ToolUpdate"),
  ToolReadyBarrier: ONLY("PostTool"),
  DeserializationBarrier: ONLY("Deserialize"),
};
const ANY_PHASE = /Update(?:At|Before|After)<(\w+)(?:,\s*[\w.]+)?>\(\s*SystemUpdatePhase\.(\w+)\b/g;
const OK = /\/\/\s*BARRIERPHASE-OK:\s*\S/;
const ENTRY = m => m === "OnUpdate" || m === "OnUpdateBody";

/** Mod.cs text -> Map(system -> Set(phase)). */
function phasesOf(modText) {
  const out = new Map();
  for (const m of strip(modText).matchAll(ANY_PHASE)) {
    if (!out.has(m[1])) out.set(m[1], new Set());
    out.get(m[1]).add(m[2]);
  }
  return out;
}

/** A rule for analyze(): per class, the CreateCommandBuffer calls on a field, local or inline lookup of the barrier type. */
function barrierRule(barrier) {
  const type = String.raw`(?:\w+\.)*${barrier}`;
  const inline = String.raw`Get(?:OrCreate|Existing)SystemManaged\s*<\s*${type}\s*>\s*\(\s*\)\s*\??\.\s*CreateCommandBuffer\s*\(`;
  const cache = new Map();
  return {
    ok: OK,
    entry: ENTRY,
    bannedFor(cname, c) {
      if (cache.has(cname)) return cache.get(cname);
      const ids = new Set();
      for (const b of c.bodies) {
        const t = b.file.stripped.slice(b.open, b.close);
        for (const m of t.matchAll(new RegExp(String.raw`\b${type}\??\s+(\w+)\s*(?=[;=,)])`, "g"))) ids.add(m[1]);
        for (const m of t.matchAll(new RegExp(String.raw`\b(\w+)\s*(?:\?\?)?=\s*(?:(?:base|this)\.)?World\s*\.\s*Get(?:OrCreate|Existing)SystemManaged\s*<\s*${type}\s*>`, "g")))
          ids.add(m[1]);
      }
      const alts = [inline];
      if (ids.size) alts.push(String.raw`\b(?:${[...ids].join("|")})\s*\??\.\s*CreateCommandBuffer\s*\(`);
      const re = new RegExp(alts.join("|"));
      cache.set(cname, re);
      return re;
    },
  };
}

/** files [{ name, text }], Map(system -> Set(phase)) -> failures. */
function check(files, phases) {
  const failures = [];
  let reaching = 0;
  for (const [barrier, open] of Object.entries(OPEN)) {
    const closedSystems = new Map();
    for (const [sys, set] of phases) {
      const closed = [...set].filter(p => !open(p));
      if (closed.length) closedSystems.set(sys, closed.join("/"));
    }
    if (!closedSystems.size) continue;
    const r = analyze(files, closedSystems, barrierRule(barrier));
    reaching += r.reaching;
    for (const f of r.failures) failures.push(`${barrier} closed in ${f}`);
  }
  return { failures, reaching };
}

function scan(root) {
  const phases = phasesOf(fs.readFileSync(path.join(root, "Mod.cs"), "utf8"));
  const files = walk(root, []).map(file => ({ name: path.relative(root, file).replace(/\\/g, "/"), text: fs.readFileSync(file, "utf8") }));
  return { phases, ...check(files, phases) };
}

// ---------------------------------------------------------------------------------------------------------------- self-test

function selfTest() {
  const dress = (barrier, phase, extra = "") => ({
    mod: `updateSystem.UpdateAt<SkiSeasonDressSystem>(SystemUpdatePhase.${phase});`,
    files: [{ name: "Systems/SkiSeasonDressSystem.cs", text: `public sealed partial class SkiSeasonDressSystem : GameSystemBase {
      private ${barrier} m_EventBarrier;   // the rebuild events
      protected override void OnCreate() { m_EventBarrier = World.GetOrCreateSystemManaged<${barrier}>(); }
      protected override void OnUpdate() { long t = SkiPerfMeter.Begin(); OnUpdateBody(); SkiPerfMeter.End(ref m_PerfSlot, nameof(SkiSeasonDressSystem), t); }
      private void OnUpdateBody() { if (!PerfScaleRules.QuietPassNow(m_Frame, Quiet(), 32, 8)) return; Pass(); }
      private void Pass() { EntityCommandBuffer events = default; bool have = false; Events(ref events, ref have); SubObjectRebuild.Ask(events, m_EventArchetype, b); }
      private void Events(ref EntityCommandBuffer events, ref bool have) { if (have) return; events = m_EventBarrier.CreateCommandBuffer();${extra}
        have = true; } }` }],
  });
  const cases = [
    { name: "SeasonDress at 5e425bb1: EndFrameBarrier from Modification1 fails", expect: true, ...dress("EndFrameBarrier", "Modification1") },
    { name: "SeasonDress fixed: ModificationBarrier1 from Modification1 passes", expect: false, ...dress("ModificationBarrier1", "Modification1") },
    { name: "a qualified Game.EndFrameBarrier from Modification1 fails", expect: true, ...dress("Game.EndFrameBarrier", "Modification1") },
    { name: "ModificationBarrier1 from Modification2 fails (the barrier played back after Modification1)", expect: true, ...dress("ModificationBarrier1", "Modification2") },
    { name: "EndFrameBarrier from GameSimulation passes (WetnessSystem's idiom)", expect: false, ...dress("EndFrameBarrier", "GameSimulation") },
    { name: "EndFrameBarrier from UIUpdate passes (LiftParkSystem)", expect: false, ...dress("EndFrameBarrier", "UIUpdate") },
    { name: "EndFrameBarrier from Modification4B fails (the first LiftPark version)", expect: true, ...dress("EndFrameBarrier", "Modification4B") },
    { name: "EndFrameBarrier from PostTool fails", expect: true, ...dress("EndFrameBarrier", "PostTool") },
    { name: "ToolOutputBarrier from UIUpdate fails", expect: true, ...dress("ToolOutputBarrier", "UIUpdate") },
    { name: "ToolOutputBarrier from ToolUpdate passes", expect: false, ...dress("ToolOutputBarrier", "ToolUpdate") },
    { name: "a reasoned // BARRIERPHASE-OK: passes", expect: false, ...dress("EndFrameBarrier", "Modification1", " // BARRIERPHASE-OK: test reason") },
    { name: "a bare // BARRIERPHASE-OK: fails", expect: true, ...dress("EndFrameBarrier", "Modification1", " // BARRIERPHASE-OK:") },
    {
      name: "a multi-line UpdateBefore<X, Y>( Modification3 ) with an inline EndFrameBarrier lookup fails", expect: true,
      mod: `updateSystem.UpdateBefore<HeapSys, Game.Net.LaneSystem>(\n                SystemUpdatePhase.Modification3);`,
      files: [{ name: "HeapSys.cs", text: `class HeapSys { void OnUpdate() { var ecb = World.GetOrCreateSystemManaged<EndFrameBarrier>().CreateCommandBuffer(); } }` }],
    },
    {
      name: "a reach into another class's method fails (Modification1 -> helper that uses EndFrameBarrier)", expect: true,
      mod: `updateSystem.UpdateAt<EarlySys>(SystemUpdatePhase.Modification1);\nupdateSystem.UpdateAt<LateSys>(SystemUpdatePhase.GameSimulation);`,
      files: [
        { name: "EarlySys.cs", text: `class EarlySys { private LateSys m_Late; void OnUpdate() { m_Late.Emit(); } }` },
        { name: "LateSys.cs", text: `class LateSys { private EndFrameBarrier m_EndFrameBarrier; void OnCreate() { m_EndFrameBarrier ??= World.GetOrCreateSystemManaged<EndFrameBarrier>(); }
          void OnUpdate() { Emit(); } internal void Emit() { var ecb = m_EndFrameBarrier.CreateCommandBuffer(); } }` },
      ],
    },
    {
      name: "one field name, two barrier types in two classes, each in its own phase, passes", expect: false,
      mod: `updateSystem.UpdateAt<UnlockSys>(SystemUpdatePhase.Modification1);\nupdateSystem.UpdateAt<CoachSys>(SystemUpdatePhase.GameSimulation);`,
      files: [
        { name: "UnlockSys.cs", text: `class UnlockSys { private ModificationBarrier1 m_Barrier; void OnCreate() { m_Barrier = World.GetOrCreateSystemManaged<ModificationBarrier1>(); } void OnUpdate() { var b = m_Barrier.CreateCommandBuffer(); } }` },
        { name: "CoachSys.cs", text: `class CoachSys { private EndFrameBarrier m_Barrier; void OnCreate() { m_Barrier = World.GetOrCreateSystemManaged<EndFrameBarrier>(); } void OnUpdate() { var b = m_Barrier.CreateCommandBuffer(); } }` },
      ],
    },
    {
      name: "a call in a comment or a string passes", expect: false,
      mod: `updateSystem.UpdateAt<HeapSys>(SystemUpdatePhase.Modification1);`,
      files: [{ name: "HeapSys.cs", text: `class HeapSys { private EndFrameBarrier m_E; void OnUpdate() { // m_E.CreateCommandBuffer();\n Log("m_E.CreateCommandBuffer()"); } }` }],
    },
  ];
  let bad = 0;
  for (const c of cases) {
    const r = check(c.files, phasesOf(c.mod));
    const failed = r.failures.length > 0;
    const ok = failed === c.expect;
    if (!ok) bad++;
    console.log(`  ${ok ? "ok  " : "FAIL"} ${c.name}${failed ? ": " + r.failures[0] : ""}`);
  }
  if (bad) { console.error(`check-barrier-phase --self-test: FAIL (${bad} case(s))`); process.exit(1); }
  console.log(`check-barrier-phase --self-test: PASS (${cases.length} cases)`);
}

// ---------------------------------------------------------------------------------------------------------------- main

if (process.argv.includes("--self-test")) {
  selfTest();
} else {
  const arg = process.argv.find(a => a.startsWith("--root="));
  const root = arg ? path.resolve(arg.slice("--root=".length)) : path.join(__dirname, "..", "mod", "SkiResortMod");
  const r = scan(root);
  if (r.failures.length) {
    console.error("check-barrier-phase: FAIL, a command buffer from a barrier that is closed in the system's phase:\n  " + r.failures.join("\n  "));
    process.exit(1);
  }
  console.log(`check-barrier-phase: PASS (${r.phases.size} registered systems, ${Object.keys(OPEN).length} barriers; ` +
              `${r.reaching} (method, barrier) pairs reach a buffer, none from a system in a phase where that barrier is closed)`);
}
