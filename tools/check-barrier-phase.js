// Gate: a system never creates a command buffer from a game barrier that is closed in the phase it is registered in (Mod.cs).
// A SafeCommandBufferSystem barrier refuses CreateCommandBuffer from its own update until its AllowBarrier<T> runs. The call throws
// "Trying to create EntityCommandBuffer when it's not allowed!" and the system's catch turns it off (Game/SafeCommandBufferSystem.cs).
// OPEN below lists, per barrier, the phases where it is open (Game.Common/SystemOrder.cs, 1.7.0f1). Any other phase counts as closed.
// Entries: OnUpdate, OnUpdateBody, OnStartRunning, OnStopRunning. A tool's OnStopRunning runs at the tool switch (every barrier closed).
// The reach follows calls into other classes (check-ui-phase-deletes.js). A line that must stay carries "// BARRIERPHASE-OK: <reason>".
// Options: --root=<dir> scans another tree (a folder with Mod.cs); --self-test runs the planted fixtures.
"use strict";
const fs = require("fs");
const path = require("path");
const { strip, analyze, walk } = require("./check-ui-phase-deletes.js");

// Known limits (a net, not a proof; review these by hand): a barrier reached through GetOrCreateSystemManaged(typeof(T)), a local
// "new Helper(...)", an extension method, a parameter or a generic typed only as SafeCommandBufferSystem, another class's barrier
// property (m_Other.Barrier), a lambda or Action field; load hooks (OnGameLoadingComplete and the like) are not entries; a non-tool
// system disabled from another phase stops in that phase; vanilla APIs that make a buffer inside are covered only for
// ToolBaseSystem.DestroyDefinitions (ToolOutputBarrier) here and NameSystem.SetCustomName / RandomizeName (check-ui-phase-deletes NAMEPHASE).

// EndFrameBarrier updates first in MainLoop (SystemOrder.cs:49). AllowBarrier<EndFrameBarrier> runs at :62, after RaycastSystem (:55),
// PrefabSystem (:56), ToolSystem (:58, which drives PreTool, PostTool, ToolUpdate and, through ToolOutputSystem, ClearTool / ApplyTool),
// LoadGameSystem (:59) and ModificationSystem (:60). Open: the phases driven after :62 in MainLoop (PreRenderSystem :63, UIUpdateSystem
// :67 with UITooltip :962, RenderingSystem :68, SaveGameSystem :69), then Cleanup, LateUpdate (SimulationSystem :74,
// CompleteRenderingSystem) and DebugGizmos (GameManager.cs:2493-2510).
const END_FRAME_OPEN = [
  "PreSimulation", "GameSimulation", "PostSimulation", "EditorSimulation", "LoadSimulation", "UIUpdate", "UITooltip", "PreCulling",
  "Rendering", "CompleteRendering", "Serialize", "LateUpdate", "Cleanup", "DebugGizmos",
];
// The other barriers open just before their phase and play back just after it (SystemOrder.cs:78-93, :735-739, :780). ToolOutputBarrier
// also covers ClearTool and ApplyTool: ToolOutputSystem drives them inside ToolUpdate (ToolOutputSystem.cs:25, :28; SystemOrder.cs:736-737).
const OPEN = {
  EndFrameBarrier: END_FRAME_OPEN,
  ModificationBarrier1: ["Modification1"],
  ModificationBarrier2: ["Modification2"],
  ModificationBarrier2B: ["Modification2B"],
  ModificationBarrier3: ["Modification3"],
  ModificationBarrier4: ["Modification4"],
  ModificationBarrier4B: ["Modification4B"],
  ModificationBarrier5: ["Modification5"],
  ModificationEndBarrier: ["ModificationEnd"],
  ToolOutputBarrier: ["ToolUpdate", "ClearTool", "ApplyTool"],
  ToolReadyBarrier: ["PostTool"],
  DeserializationBarrier: ["Deserialize"],
};
// The old tool stops inside ToolSystem's own update (Enabled = false, then Update: ToolSystem.cs:311-317), before the ToolUpdate phase
// and its AllowBarrier<ToolOutputBarrier> (:326): no barrier is open there. LiftLineToolSystem.ClearOwnTemps hit it in the field. The new
// tool starts in its first update inside ToolUpdate (:322-326), so OnStartRunning counts in the tool's own phase.
const TOOL_SWITCH = "tool switch";
const TOOL_PHASES = new Set(["ToolUpdate"]);
// Vanilla helpers that create a buffer of the barrier inside: ToolBaseSystem.DestroyDefinitions(query, ToolOutputBarrier, deps)
// (ToolBaseSystem.cs:556-565).
const VANILLA_MAKERS = { ToolOutputBarrier: String.raw`\bDestroyDefinitions\s*\(` };
const ANY_PHASE = /Update(?:At|Before|After)<(\w+)(?:,\s*[\w.]+)?>\(\s*SystemUpdatePhase\.(\w+)\b/g;
const OK = /\/\/\s*BARRIERPHASE-OK:\s*\S/;
const RUN_ENTRY = m => m === "OnUpdate" || m === "OnUpdateBody" || m === "OnStartRunning" || m === "OnStopRunning";
const SWITCH_ENTRY = m => m === "OnStopRunning";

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
function barrierRule(barrier, entry) {
  const type = String.raw`(?:\w+\.)*${barrier}`;
  const inline = String.raw`Get(?:OrCreate|Existing)SystemManaged\s*<\s*${type}\s*>\s*\(\s*\)\s*\??\.\s*CreateCommandBuffer\s*\(`;
  const cache = new Map();
  return {
    ok: OK,
    entry,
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
      if (VANILLA_MAKERS[barrier]) alts.push(VANILLA_MAKERS[barrier]);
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
  for (const [barrier, openList] of Object.entries(OPEN)) {
    const open = new Set(openList);
    const closedSystems = new Map();
    const switchSystems = new Map();
    for (const [sys, set] of phases) {
      const closed = [...set].filter(p => !open.has(p));
      if (closed.length) closedSystems.set(sys, closed.join("/"));
      if ([...set].some(p => TOOL_PHASES.has(p))) switchSystems.set(sys, TOOL_SWITCH);
    }
    for (const [systems, entry] of [[closedSystems, RUN_ENTRY], [switchSystems, SWITCH_ENTRY]]) {
      if (!systems.size) continue;
      const r = analyze(files, systems, barrierRule(barrier, entry));
      reaching += r.reaching;
      for (const f of r.failures) failures.push(`${barrier} closed in ${f}`);
    }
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
  // Tool phases, unknown phases, the tool switch and DestroyDefinitions
  const one = (name, expect, barrier, mod, extra = "") => cases.push({
    name, expect, mod,
    files: [{ name: "PlantSys.cs", text: `class PlantSys { private ${barrier} m_B; ${extra}
      protected override void OnUpdate() { var e = m_B.CreateCommandBuffer(); } }` }],
  });
  const at = (phase, how = "UpdateAt<PlantSys>") => `updateSystem.${how}(SystemUpdatePhase.${phase});`;
  one("Q1 EndFrameBarrier from ApplyTool fails", true, "EndFrameBarrier", at("ApplyTool", "UpdateBefore<PlantSys, Game.Tools.ApplyObjectsSystem>"));
  one("Q2 EndFrameBarrier from ClearTool fails", true, "EndFrameBarrier", at("ClearTool"));
  one("Q3 EndFrameBarrier from Raycast fails", true, "EndFrameBarrier", at("Raycast"));
  one("Q4 ToolOutputBarrier from ApplyTool passes (open inside ToolUpdate)", false, "ToolOutputBarrier", at("ApplyTool", "UpdateBefore<PlantSys, Game.Tools.ApplyObjectsSystem>"));
  one("ToolOutputBarrier from ClearTool passes", false, "ToolOutputBarrier", at("ClearTool"));
  one("an unknown phase counts as closed (EndFrameBarrier from PrefabReferences fails)", true, "EndFrameBarrier", at("PrefabReferences"));
  one("EndFrameBarrier from MainLoop fails (the order against :62 is not known)", true, "EndFrameBarrier", at("MainLoop"));
  const tool = (name, expect, body, phase = "ToolUpdate") => cases.push({
    name, expect, mod: at(phase),
    files: [{ name: "PlantSys.cs", text: `class PlantSys : ToolBaseSystem { private ToolOutputBarrier m_B; private EndFrameBarrier m_E; ${body} }` }],
  });
  tool("P8 a tool's OnStopRunning with a ToolOutputBarrier buffer fails (the tool switch)", true,
    `protected override void OnStopRunning() { ClearOwn(); } private void ClearOwn() { var e = m_B.CreateCommandBuffer(); } protected override void OnUpdate() { }`);
  tool("a tool's OnStartRunning with a ToolOutputBarrier buffer passes (it starts inside ToolUpdate)", false,
    `protected override void OnStartRunning() { var e = m_B.CreateCommandBuffer(); } protected override void OnUpdate() { }`);
  tool("a tool's OnStartRunning with an EndFrameBarrier buffer fails (closed in ToolUpdate)", true,
    `protected override void OnStartRunning() { var e = m_E.CreateCommandBuffer(); } protected override void OnUpdate() { }`);
  tool("DestroyDefinitions from a tool's OnUpdate in ToolUpdate passes", false,
    `protected override JobHandle OnUpdate(JobHandle deps) { return DestroyDefinitions(m_DefinitionQuery, m_B, deps); }`);
  tool("DestroyDefinitions from a tool's OnStopRunning fails (ToolOutputBarrier inside, ToolBaseSystem.cs:556-565)", true,
    `protected override void OnStopRunning() { m_Deps = DestroyDefinitions(m_DefinitionQuery, m_B, m_Deps); }`);
  tool("DestroyDefinitions from a UIUpdate system fails", true,
    `protected override void OnUpdate() { m_Deps = DestroyDefinitions(m_DefinitionQuery, m_B, m_Deps); }`, "UIUpdate");
  tool("a tool switch line with a reasoned // BARRIERPHASE-OK: passes (the barrier allowed by hand)", false,
    `protected override void OnStopRunning() { m_B.AllowUsage(); var e = m_B.CreateCommandBuffer(); // BARRIERPHASE-OK: AllowUsage on the line before (test)
    } protected override void OnUpdate() { }`);
  cases.push({
    name: "OnStopRunning of a GameSimulation system with EndFrameBarrier passes (it stops in its own phase)", expect: false,
    mod: at("GameSimulation"),
    files: [{ name: "PlantSys.cs", text: `class PlantSys { private EndFrameBarrier m_E; protected override void OnStopRunning() { var e = m_E.CreateCommandBuffer(); } }` }],
  });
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
