// Gate CUSTODY (1.1 L1, docs/PIPELINE.md "Code mod: citizens in custody"): no DestroyEntity / AddComponent<Deleted> on a creature,
// rider, resident, passenger or walker outside SkiRiderSystem and SkiCustodyHeal. Deleting a seated creature while its vehicle exists
// ends the game (spike problem 2); only the custody core and the heal may touch custody lifetimes, and neither deletes a creature.
// Rule CUSTODYRESET (W14 round 2, L1-REPORT section 9): a method that takes CurrentVehicle off a creature (a release) also calls
// ResetWalker / ResetWalkerState (SkiCustodyRelease: PathOwner, path and Blocker reset like vanilla's QueuePathfind), or carries
// "// CUSTODYRESET-OK: <reason>" on the RemoveComponent line. The enclosing method is found by its signature line and brace depth.
// Rule LANEOBJECT (W14 round 3, L1-REPORT section 10): a method that writes `new HumanCurrentLane(` (a placement: the creature's lane
// changes behind vanilla's back) either takes CurrentVehicle off it (a vehicle exit: a seated creature is in no lane's buffer) or takes
// it out of its old lane's LaneObject buffer first (LeaveWalkPlace / NetUtils.RemoveLaneObject), or carries
// "// LANEOBJECT-OK: <reason>" on the write. A walker left in its old lane's buffer stays there as a stale entry, a dead one once it is
// deleted; the round 3 control placement did that to 300 walkers and the game exited silently seconds after they were deleted.
// It scans the mod and tools/testbridge (the dev seams place creatures too).
// Rule LANEBOUND (r8 perf): a NearestOnCubic call (a curve walk, ~80 curve points) has SkiCustodyRules.LowerBoundXZ on its line or the
// 3 lines above (skip a lane whose bound already loses), or carries "// LANEBOUND-OK: <reason>". The release pick walked ~1,000 base-ring
// lanes per release without it: the ~7 ms and ~28 ms skier spikes (WAVE1-MERGE 5.11).
// Rule GROUPCUT (T335): see checkGroupCut below.
// Rule LUNCHWRITE (1.1 T351a, T351-DESIGN section 5.1): SkiDayLunchShareSystem is the only writer of our lodges' LocationVisitor buffers.
// Anywhere else (mod and bridge) a writable LocationVisitor lookup, type handle or buffer, or a new entry, is a finding. A second writer
// would race the lunch job (its own handle) and would break the one rule per entry (a mod-made entry is removed by the mod).
// Rule HAZARDCUSTODY (1.1 T354a, T354-DESIGN section 8): the mountain hazard files (Hazard*.cs, SkiHazardSystem*.cs, SkiTrailHazard.cs,
// AvalancheRules.cs, PatrolCoverageRules.cs) call no custody API: no Release*/Board*/Seat* call, no CurrentVehicle write, no
// AddComponent<Deleted> or DestroyEntity. A hazard closure is entry-only and reaches riders only through TrailRunSource Open and
// IsLiftClosedForRiders (the Close lift path the custody core already owns).
// (The SPARE-OK rule on `new SkiCustodyVehicle(` is tools/check-spare-rule.js, SPARERULE.)
// Heuristic by identifier names (a grep, not a type check): name a creature variable after what it is. --self-test runs the rules on
// fixed lines.
"use strict";
const fs = require("fs");
const path = require("path");

const root = path.join(__dirname, "..", "mod", "SkiResortMod");
const owners = new Set(["SkiRiderSystem", "SkiCustodyHeal"]);
const del = /(DestroyEntity|AddComponent<Deleted>)\s*\(([^)]*)\)/;
const creatureName = /creature|rider|resident|passenger|walker/i;

function check(file, text) {
  const out = [];
  const owner = path.basename(file).split(".")[0];
  text.split(/\r?\n/).forEach((line, i) => {
    const code = line.replace(/\/\/.*$/, "");
    if (!line.trim().startsWith("//")) {
      const m = code.match(del);
      if (m && creatureName.test(m[2]) && !owners.has(owner))
        out.push(`CUSTODYDEL ${file}:${i + 1}: ${line.trim()}`);
    }
  });
  return out;
}

const removeCv = /RemoveComponent<\s*(Game\.Creatures\.)?CurrentVehicle\s*>\s*\(/;
const resetCall = /\bResetWalker\w*\s*\(/;
const signature = /^\s*(public|private|internal|protected)\b[^=;{]*\([^;]*$/;

/** The text of the method around line index i: from its signature line to the brace that closes it. */
function enclosingMethod(lines, i) {
  let s = i;
  while (s > 0 && !signature.test(lines[s])) s--;
  let depth = 0, seen = false;
  const body = [];
  for (let k = s; k < lines.length; k++) {
    const code = lines[k].replace(/\/\/.*$/, "");
    body.push(code);
    for (const ch of code) {
      if (ch === "{") { depth++; seen = true; }
      else if (ch === "}") depth--;
    }
    if (seen && depth <= 0) break;
  }
  return body.join("\n");
}

function checkReset(file, text) {
  const out = [];
  const lines = text.split(/\r?\n/);
  lines.forEach((line, i) => {
    if (line.trim().startsWith("//") || !removeCv.test(line.replace(/\/\/.*$/, "")) || /CUSTODYRESET-OK:/.test(line))
      return;
    if (!resetCall.test(enclosingMethod(lines, i)))
      out.push(`CUSTODYRESET ${file}:${i + 1}: a release without SkiCustodyRelease.ResetWalker in its method: ${line.trim()}`);
  });
  return out;
}

const laneWrite = /new\s+(Game\.Creatures\.)?HumanCurrentLane\s*\(/;
const leaveLane = /\b(LeaveWalkPlace|RemoveLaneObject)\s*\(/;

function checkLaneObject(file, text) {
  const out = [];
  const lines = text.split(/\r?\n/);
  lines.forEach((line, i) => {
    if (line.trim().startsWith("//") || !laneWrite.test(line.replace(/\/\/.*$/, "")) || /LANEOBJECT-OK:/.test(line))
      return;
    const body = enclosingMethod(lines, i);
    if (!removeCv.test(body) && !leaveLane.test(body))
      out.push(`LANEOBJECT ${file}:${i + 1}: a placement that leaves the creature in its old lane's LaneObject buffer ` +
               `(no vehicle exit, no LeaveWalkPlace / RemoveLaneObject in its method): ${line.trim()}`);
  });
  return out;
}

// Rule SEAT (wave 1, WAVE1-MERGE section 5.8): a method that writes `new CurrentVehicle(` (a seat) clears the exit-trigger Resident flags
// (SkiCustodyRelease.SeatClearFlags, or ResidentFlags.Disembarking spelled out where the mod's constant is out of reach), or carries
// "// SEAT-OK: <reason>" on the write (a hand between our own vehicles: the rider was seated, and cleared, before). A walker that just
// left a car keeps Disembarking until its first walking tick; seated with it, vanilla's TickInVehicle walks it out of our vehicle.
// Rule GROUPSEAT: custody never seats a walking group member (vanilla moves a follower into and out of its leader's vehicle). Every method
// that calls `Board(` also calls `CanSeat(`, and the CanSeat method checks `InWalkingGroup(`.
const seatWrite = /new\s+(Game\.Creatures\.)?CurrentVehicle\s*\(/;
const seatClear = /\bSeatClearFlags\b|ResidentFlags\.Disembarking/;
const boardCall = /(^|[^\w.])Board\s*\(/;
const boardDef = /\bvoid\s+Board\s*\(/;

function checkSeat(file, text) {
  const out = [];
  const lines = text.split(/\r?\n/);
  lines.forEach((line, i) => {
    const code = line.replace(/\/\/.*$/, "");
    if (line.trim().startsWith("//"))
      return;
    if (seatWrite.test(code) && !/SEAT-OK:/.test(line) && !seatClear.test(enclosingMethod(lines, i)))
      out.push(`SEAT ${file}:${i + 1}: a seat that leaves the exit-trigger flags (SkiCustodyRelease.SeatClearFlags: Disembarking) on the rider: ${line.trim()}`);
    if (boardCall.test(code) && !boardDef.test(code) && !/\bCanSeat\s*\(/.test(enclosingMethod(lines, i)))
      out.push(`GROUPSEAT ${file}:${i + 1}: a Board without CanSeat in its method (custody never seats a walking group member): ${line.trim()}`);
    if (/\bbool\s+CanSeat\s*\(/.test(code) && !/\bInWalkingGroup\s*\(/.test(enclosingMethod(lines, i)))
      out.push(`GROUPSEAT ${file}:${i + 1}: CanSeat does not check InWalkingGroup: ${line.trim()}`);
  });
  return out;
}

// Rule GROUPCUT (T335, families ride: docs/research/1.1/T335-PLAN.md section 4.1 and risks 1-2): custody takes a family by dissolving its
// vanilla walking group first, all or nothing, and only SkiRiderSystem.DissolveGroup writes vanilla group state. A write of GroupMember /
// GroupCreature (RemoveComponent / AddComponent / AddBuffer of either, a `new GroupMember(` or `new GroupCreature(` value, a writable
// `GetBuffer<GroupCreature>(x)` with one argument) outside a method named DissolveGroup is a finding. DissolveGroup clears the leader
// buffer (`GetBuffer<GroupCreature>(..).Clear()`) and never removes it (risk 2: a saved follower whose leader has no buffer is an
// unchecked index at load). Every DissolveGroup call sits in a method that also calls CanSeat( and Board( (the members are seated in the
// same frame: risk 1, a follower left walking beside a seated leader boards our vehicle).
// r75 (the r73 crash): a second writer, SkiRiderSystem.CutFromGroups, cuts a follower out of a group that vanilla formed around a seated
// creature (SkiGroupCutSystem, ModificationEnd). It only removes: no AddComponent / AddBuffer / new GroupMember or GroupCreature value,
// and never removes the GroupCreature buffer (risk 2).
const groupWrite = new RegExp([
  /RemoveComponent<\s*(Game\.Creatures\.)?Group(Member|Creature)\s*>/.source,
  /AddComponent(Data)?<\s*(Game\.Creatures\.)?Group(Member|Creature)\s*>/.source,
  /AddBuffer<\s*(Game\.Creatures\.)?GroupCreature\s*>/.source,
  /\bnew\s+(Game\.Creatures\.)?Group(Member|Creature)\s*\(/.source,
  /GetBuffer<\s*(Game\.Creatures\.)?GroupCreature\s*>\s*\(\s*[^,()]*\)/.source,
].join("|"));
const bufferClear = /GetBuffer<\s*(Game\.Creatures\.)?GroupCreature\s*>\s*\([^)]*\)\s*\.Clear\s*\(\s*\)/;
const bufferRemove = /RemoveComponent<\s*(Game\.Creatures\.)?GroupCreature\s*>/;
const dissolveDef = /\bDissolveGroup\s*\([^)]*\b(Entity|List<)/;
const dissolveCall = /(^|[^\w.])DissolveGroup\s*\(/;
const cutDef = /\bCutFromGroups\s*\([^)]*\bList</;
const groupAdd = new RegExp([
  /AddComponent(Data)?<\s*(Game\.Creatures\.)?Group(Member|Creature)\s*>/.source,
  /AddBuffer<\s*(Game\.Creatures\.)?GroupCreature\s*>/.source,
  /\bnew\s+(Game\.Creatures\.)?Group(Member|Creature)\s*\(/.source,
].join("|"));

/** The signature line of the method around line index i. */
function enclosingSignature(lines, i) {
  let s = i;
  while (s > 0 && !signature.test(lines[s])) s--;
  return lines[s];
}

function checkGroupCut(file, text) {
  const out = [];
  const lines = text.split(/\r?\n/);
  lines.forEach((line, i) => {
    if (line.trim().startsWith("//"))
      return;
    const code = line.replace(/\/\/.*$/, "");
    const isDef = signature.test(line) && dissolveDef.test(code);
    const sig = enclosingSignature(lines, i);
    const inCut = signature.test(sig) && cutDef.test(sig);
    if (groupWrite.test(code) && !/\bDissolveGroup\s*\(/.test(sig) && !inCut)
      out.push(`GROUPCUT ${file}:${i + 1}: vanilla group state written outside DissolveGroup / CutFromGroups: ${line.trim()}`);
    if (inCut && groupAdd.test(code))
      out.push(`GROUPCUT ${file}:${i + 1}: CutFromGroups adds group state (it only removes): ${line.trim()}`);
    if (inCut && bufferRemove.test(code))
      out.push(`GROUPCUT ${file}:${i + 1}: CutFromGroups removes the GroupCreature buffer (remove the entry, never the buffer: risk 2): ${line.trim()}`);
    if (isDef) {
      const body = enclosingMethod(lines, i);
      if (!bufferClear.test(body))
        out.push(`GROUPCUT ${file}:${i + 1}: DissolveGroup does not clear the leader's GroupCreature buffer: ${line.trim()}`);
      if (bufferRemove.test(body))
        out.push(`GROUPCUT ${file}:${i + 1}: DissolveGroup removes the GroupCreature buffer (clear it, never remove it: risk 2): ${line.trim()}`);
    } else if (dissolveCall.test(code)) {
      const body = enclosingMethod(lines, i);
      if (!/\bCanSeat\s*\(/.test(body) || !boardCall.test(body))
        out.push(`GROUPCUT ${file}:${i + 1}: DissolveGroup called from a method without CanSeat and Board (dissolve and seat in one frame): ${line.trim()}`);
    }
  });
  return out;
}

const lunchOwner = "SkiDayLunchShareSystem";
const lunchWrites = [
  /\bGetBufferLookup\s*<\s*(Game\.Buildings\.)?LocationVisitor\s*>\s*\(\s*(false)?\s*\)/,         // writable lookup (the default is writable)
  /\bGetBufferTypeHandle\s*<\s*(Game\.Buildings\.)?LocationVisitor\s*>\s*\(\s*(false)?\s*\)/,
  /\bGetBuffer\s*<\s*(Game\.Buildings\.)?LocationVisitor\s*>\s*\([^,()]*(\([^()]*\))?[^,()]*(,\s*false\s*)?\)/,   // EntityManager: no "true"
  /\b(AddBuffer|SetBuffer|AppendToBuffer)\s*<\s*(Game\.Buildings\.)?LocationVisitor\s*>/,
  /\bnew\s+(Game\.Buildings\.)?LocationVisitor\b/,
  // critique L6: EntityManager TryGetBuffer with isReadOnly false, and a named writable argument
  /\bTryGetBuffer\s*(<\s*(Game\.Buildings\.)?LocationVisitor\s*>)?\s*\([^;]*\b(false|isReadOnly\s*:\s*false)\s*,\s*out\s+(DynamicBuffer\s*<\s*(Game\.Buildings\.)?LocationVisitor\s*>|var\b)/,
  /\bGetBuffer\s*<\s*(Game\.Buildings\.)?LocationVisitor\s*>\s*\([^;]*isReadOnly\s*:\s*false/,
];
function checkLunchWrite(file, text) {
  const out = [];
  if (path.basename(file).split(".")[0] === lunchOwner)
    return out;
  text.split(/\r?\n/).forEach((line, i) => {
    if (line.trim().startsWith("//"))
      return;
    const code = line.replace(/\/\/.*$/, "");
    if (lunchWrites.some(re => re.test(code)))
      out.push(`LUNCHWRITE ${file}:${i + 1}: a LocationVisitor write outside ${lunchOwner} (the one writer of our lodges' buffers): ${line.trim()}`);
  });
  return out;
}

const curveWalk = /\bNearestOnCubic\s*\(/;
const curveDef = /\bstatic\s+float3\s+NearestOnCubic\s*\(/;
const laneBound = /\bLowerBoundXZ\s*\(/;
function checkLaneBound(file, text) {
  const out = [], lines = text.split(/\r?\n/);
  for (let i = 0; i < lines.length; i++) {
    const line = lines[i];
    if (line.trim().startsWith("//") || !curveWalk.test(line.replace(/\/\/.*$/, "")) || curveDef.test(line) || /LANEBOUND-OK:/.test(line))
      continue;
    if (!laneBound.test(lines.slice(Math.max(0, i - 3), i + 1).join("\n")))
      out.push(`LANEBOUND ${file}:${i + 1}: a curve walk (NearestOnCubic) without a LowerBoundXZ skip on its line or the 3 above ` +
               `(or "// LANEBOUND-OK: <reason>")`);
  }
  return out;
}

const hazardFile = /^(Hazard\w*|SkiHazard\w*|SkiTrailHazard|AvalancheRules|PatrolCoverageRules)(\.\w+)?\.cs$/;
const hazardCustody = [
  /\bRelease\w*\s*\(/,
  /\bBoard\w*\s*\(/,
  /\bSeat\w*\s*\(/,
  /\bAddComponent\s*<\s*(Unity\.Entities\.)?Deleted\s*>|\bDestroyEntity\s*\(/,
  /\b(Add|Remove|Set)Component(Data)?\s*<\s*(Game\.Creatures\.)?CurrentVehicle\s*>/,
];
function checkHazardCustody(file, text) {
  const out = [];
  if (!hazardFile.test(path.basename(file)))
    return out;
  text.split(/\r?\n/).forEach((line, i) => {
    if (line.trim().startsWith("//"))
      return;
    const code = line.replace(/\/\/.*$/, "");
    if (hazardCustody.some(re => re.test(code)))
      out.push(`HAZARDCUSTODY ${file}:${i + 1}: a custody call in a hazard file (closures are entry-only: Open and IsLiftClosedForRiders): ${line.trim()}`);
  });
  return out;
}

// Rule INJUREORDER (1.1 r21/avaworld, R21-AVAWORLD-REPORT): an avalanche injury comes only after a release by the custody core. Vanilla's
// AddHealthProblem event is made only in SkiHurtSystem.cs (mod and bridge); SkiHurtSystem.NoteReleased (the injury queue) is called only
// from SkiRiderSystem.Hurt.cs, and only in a method that calls ReleaseRider on an earlier line. The hazard files never call ReleaseHurt
// (HAZARDCUSTODY's Release* rule). "// INJUREORDER-OK: <reason>" on the line waives it.
const injureOwner = "SkiHurtSystem.cs", noteOwner = "SkiRiderSystem.Hurt.cs";
const makesInjury = /\bnew\s+(Game\.Events\.)?AddHealthProblem\b|<\s*(Game\.Events\.)?AddHealthProblem\s*>/;
const noteCall = /\bNoteReleased\s*\(/;
const noteDef = /\b(void|bool)\s+NoteReleased\s*\(/;
const releaseCall = /\bReleaseRider\s*\(/;
function checkInjureOrder(file, text) {
  const out = [], lines = text.split(/\r?\n/), base = path.basename(file);
  lines.forEach((line, i) => {
    if (line.trim().startsWith("//") || /INJUREORDER-OK:/.test(line))
      return;
    const code = line.replace(/\/\/.*$/, "");
    if (makesInjury.test(code) && base !== injureOwner)
      out.push(`INJUREORDER ${file}:${i + 1}: an AddHealthProblem event made outside ${injureOwner} (injure only after a custody release): ${line.trim()}`);
    if (!noteCall.test(code) || noteDef.test(code))
      return;
    if (base !== noteOwner) {
      out.push(`INJUREORDER ${file}:${i + 1}: NoteReleased called outside ${noteOwner} (the custody core queues the injury): ${line.trim()}`);
      return;
    }
    let s = i;
    while (s > 0 && !signature.test(lines[s])) s--;
    if (!lines.slice(s, i).some(l => releaseCall.test(l.replace(/\/\/.*$/, ""))))
      out.push(`INJUREORDER ${file}:${i + 1}: NoteReleased without a ReleaseRider call above it in the same method (release first): ${line.trim()}`);
  });
  return out;
}

function walk(dir, out) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) { if (e.name !== "bin" && e.name !== "obj") walk(p, out); }
    else if (e.name.endsWith(".cs")) out.push(p);
  }
  return out;
}

if (process.argv.includes("--self-test")) {
  const cases = [
    ["X.cs", "EntityManager.AddComponent<Deleted>(creature);", 1],
    ["X.cs", "em.DestroyEntity(rider.Body);", 1],
    ["X.cs", "EntityManager.AddComponent<Deleted>(edge);", 0],
    ["SkiRiderSystem.cs", "em.AddComponent<Deleted>(walker);", 0],
    ["X.cs", "// EntityManager.AddComponent<Deleted>(creature);", 0],
  ];
  let bad = 0;
  for (const [f, line, want] of cases) {
    const got = check(f, line).length;
    if (got !== want) { console.error(`check-custody self-test: '${line}' in ${f}: ${got} findings, want ${want}`); bad++; }
  }
  const resetCases = [
    ["private void Release(Entity c)\n{\n    em.RemoveComponent<CurrentVehicle>(c);\n}", 1],
    ["private void Release(Entity c)\n{\n    SkiCustodyRelease.ResetWalker(em, c);\n    em.RemoveComponent<CurrentVehicle>(c);\n}", 0],
    ["private void Release(Entity c)\n{\n    if (x)\n    {\n        ResetWalkerState(c);\n    }\n    Commands.RemoveComponent<CurrentVehicle>(c);\n}", 0],
    ["private void A(Entity c)\n{\n    ResetWalkerState(c);\n}\nprivate void B(Entity c)\n{\n    em.RemoveComponent<CurrentVehicle>(c);\n}", 1],
    ["private void B(Entity c)\n{\n    em.RemoveComponent<CurrentVehicle>(c);   // CUSTODYRESET-OK: re-seat, not a release\n}", 0],
    ["// em.RemoveComponent<CurrentVehicle>(c);", 0],
  ];
  for (const [text, want] of resetCases) {
    const got = checkReset("X.cs", text).length;
    if (got !== want) { console.error(`check-custody self-test (reset): ${JSON.stringify(text)}: ${got} findings, want ${want}`); bad++; }
  }
  const laneCases = [
    // the round 3 control placement: a walker on a lane moved without leaving its lane
    ["public bool DevReleaseControl(Entity walker, float3 at)\n{\n    em.SetComponentData(walker, t);\n    em.SetComponentData(walker, new HumanCurrentLane(CreatureLaneFlags.Obsolete));\n}", 1],
    ["public bool DevReleaseControl(Entity walker, float3 at)\n{\n    LeaveWalkPlace(walker);\n    em.SetComponentData(walker, new HumanCurrentLane(CreatureLaneFlags.Obsolete));\n}", 0],
    ["private void Move(Entity c)\n{\n    NetUtils.RemoveLaneObject(em.GetBuffer<LaneObject>(lane), c);\n    em.SetComponentData(c, new HumanCurrentLane(CreatureLaneFlags.Obsolete));\n}", 0],
    // a vehicle exit: the creature sat in a vehicle, in no lane's buffer
    ["private void Release(Entity c)\n{\n    Commands.SetComponent(c, new HumanCurrentLane(CreatureLaneFlags.Obsolete));\n    Commands.RemoveComponent<CurrentVehicle>(c);\n}", 0],
    ["private void Place(Entity c)\n{\n    em.SetComponentData(c, new Game.Creatures.HumanCurrentLane(0));   // LANEOBJECT-OK: spawned this frame, on no lane yet\n}", 0],
    ["// em.SetComponentData(c, new HumanCurrentLane(CreatureLaneFlags.Obsolete));", 0],
  ];
  for (const [text, want] of laneCases) {
    const got = checkLaneObject("X.cs", text).length;
    if (got !== want) { console.error(`check-custody self-test (lane object): ${JSON.stringify(text)}: ${got} findings, want ${want}`); bad++; }
  }
  const seatCases = [
    // wave 1: the seat cleared WaitingTransport | Arrived | Hangaround only, a car arrival kept Disembarking
    ["private void Board(Rider r, Entity vehicle)\n{\n    res.m_Flags &= ~(ResidentFlags.WaitingTransport | ResidentFlags.Arrived);\n    Set(c, new CurrentVehicle(vehicle, CreatureVehicleFlags.Ready));\n}", 1],
    ["private void Board(Rider r, Entity vehicle)\n{\n    res.m_Flags &= ~SkiCustodyRelease.SeatClearFlags;\n    Set(c, new CurrentVehicle(vehicle, CreatureVehicleFlags.Ready));\n}", 0],
    ["private void Hand(Rider r, Entity vehicle)\n{\n    em.SetComponentData(c, new CurrentVehicle(vehicle, 0));   // SEAT-OK: between our vehicles\n}", 0],
    ["private void Intercept()\n{\n    Board(r, a.Entity, float3.zero, ActivityType.Standing);\n}", 1],
    ["private void Intercept()\n{\n    if (!CanSeat(creature)) return;\n    Board(r, a.Entity, float3.zero, ActivityType.Standing);\n}", 0],
    ["private bool CanSeat(Entity c)\n{\n    return Live(c) && !em.HasComponent<CurrentVehicle>(c);\n}", 1],
    ["private bool CanSeat(Entity c)\n{\n    return Live(c) && !InWalkingGroup(em, c);\n}", 0],
  ];
  for (const [text, want] of seatCases) {
    const got = checkSeat("X.cs", text).length;
    if (got !== want) { console.error(`check-custody self-test (seat): ${JSON.stringify(text)}: ${got} findings, want ${want}`); bad++; }
  }
  const boundCases = [
    // the pre-r8 base pick: one curve walk per lane
    ["for (int i = 0; i < baseLanes.Count; i++)\n{\n    WalkLane l = baseLanes[i];\n    float3 p = NearestOnCubic(l.A, l.B, l.C, l.D, composed, out _);\n}", 1],
    ["for (int i = 0; i < baseLanes.Count; i++)\n{\n    WalkLane l = baseLanes[i];\n    if (LowerBoundXZ(l, composed) > best) continue;\n    float3 p = NearestOnCubic(l.A, l.B, l.C, l.D, composed, out _);\n}", 0],
    ["float3 q = SkiCustodyRules.NearestOnCubic(a, b, c, d, p, out _);   // LANEBOUND-OK: one lane, not a loop", 0],
    ["public static float3 NearestOnCubic(float3 a, float3 b, float3 c, float3 d, float3 p, out float t)", 0],
  ];
  for (const [text, want] of boundCases) {
    const got = checkLaneBound("X.cs", text).length;
    if (got !== want) { console.error(`check-custody self-test (lane bound): ${JSON.stringify(text)}: ${got} findings, want ${want}`); bad++; }
  }
  const groupCases = [
    // T335 PT-8: vanilla group state is written only in DissolveGroup, which clears (never removes) the leader buffer and is called
    // from a method that seats the members in the same frame
    ["private void Split(Entity c)\n{\n    em.RemoveComponent<GroupMember>(c);\n}", 1],
    ["private DissolveRefusal DissolveGroup(Entity leader, List<Entity> members)\n{\n    em.RemoveComponent<GroupMember>(m);\n    em.GetBuffer<GroupCreature>(leader).Clear();\n}", 0],
    ["private DissolveRefusal DissolveGroup(Entity leader, List<Entity> members)\n{\n    em.RemoveComponent<GroupMember>(m);\n}", 1],
    ["private DissolveRefusal DissolveGroup(Entity leader, List<Entity> members)\n{\n    em.GetBuffer<GroupCreature>(leader).Clear();\n    em.RemoveComponent<GroupCreature>(leader);\n}", 1],
    ["private bool TakeParty(Entity leader)\n{\n    if (DissolveGroup(leader, m_GroupMembers) != DissolveRefusal.None) return false;\n}", 1],
    ["private bool TakeParty(Entity leader)\n{\n    if (DissolveGroup(leader, m_GroupMembers) != DissolveRefusal.None) return false;\n    foreach (Entity m in m_GroupMembers) { if (CanSeat(m)) Board(r, carrier, float3.zero, ActivityType.Standing); }\n}", 0],
    ["private static bool InGroup(EntityManager em, Entity c)\n{\n    return em.HasBuffer<GroupCreature>(c) && em.GetBuffer<GroupCreature>(c, true).Length > 0;\n}", 0],
    ["private void Reset(Entity leader)\n{\n    em.GetBuffer<GroupCreature>(leader).Clear();\n}", 1],
    // r75: CutFromGroups only removes (GroupMember off, the leader's entry out), never adds and never removes the buffer
    ["internal int CutFromGroups(List<GroupCut> cuts)\n{\n    em.RemoveComponent<GroupMember>(f);\n    DynamicBuffer<GroupCreature> g = em.GetBuffer<GroupCreature>(c.Leader);\n}", 0],
    ["internal int CutFromGroups(List<GroupCut> cuts)\n{\n    em.AddComponentData(c.Follower, new GroupMember(c.Leader));\n}", 1],
    ["internal int CutFromGroups(List<GroupCut> cuts)\n{\n    em.RemoveComponent<GroupCreature>(c.Leader);\n}", 1],
    ["private int CutOne(Entity follower)\n{\n    em.RemoveComponent<GroupMember>(follower);\n}", 1],
    ["private void Rejoin(Entity c, Entity leader)\n{\n    em.AddComponentData(c, new GroupMember(leader));\n}", 1],
    ["// em.RemoveComponent<GroupMember>(c) belongs in DissolveGroup only", 0],
  ];
  for (const [text, want] of groupCases) {
    const got = checkGroupCut("X.cs", text).length;
    if (got !== want) { console.error(`check-custody self-test (group cut): ${JSON.stringify(text)}: ${got} findings, want ${want}`); bad++; }
  }
  const lunchCases = [
    ["X.cs", "m_Visitors = GetBufferLookup<LocationVisitor>(false);", 1],
    ["X.cs", "m_Visitors = GetBufferLookup<Game.Buildings.LocationVisitor>();", 1],
    ["X.cs", "m_Visitors = GetBufferLookup<LocationVisitor>(true);", 0],
    ["X.cs", "var h = GetBufferTypeHandle<LocationVisitor>(false);", 1],
    ["X.cs", "var h = GetBufferTypeHandle<LocationVisitor>(true);", 0],
    ["X.cs", "DynamicBuffer<LocationVisitor> b = em.GetBuffer<LocationVisitor>(lodge);", 1],
    ["X.cs", "DynamicBuffer<LocationVisitor> b = em.GetBuffer<LocationVisitor>(PosOf(lodge));", 1],
    ["X.cs", "DynamicBuffer<LocationVisitor> b = em.GetBuffer<LocationVisitor>(lodge, false);", 1],
    ["X.cs", "DynamicBuffer<LocationVisitor> b = em.GetBuffer<LocationVisitor>(lodge, true);", 0],
    ["X.cs", "Commands.AppendToBuffer<LocationVisitor>(lodge, v);", 1],
    ["X.cs", "buf.Add(new LocationVisitor { m_Visitor = c });", 1],
    ["X.cs", "// buf.Add(new LocationVisitor { m_Visitor = c });", 0],
    ["SkiDayLunchShareSystem.cs", "buf.Add(new LocationVisitor { m_Visitor = c });", 0],
    ["X.cs", "if (em.TryGetBuffer(lodge, false, out DynamicBuffer<LocationVisitor> b)) {}", 1],
    ["X.cs", "if (em.TryGetBuffer<LocationVisitor>(lodge, isReadOnly: false, out var b)) {}", 1],
    ["X.cs", "if (em.TryGetBuffer(lodge, true, out DynamicBuffer<LocationVisitor> b)) {}", 0],
    ["X.cs", "if (m_Lookup.TryGetBuffer(lodge, out DynamicBuffer<LocationVisitor> b)) {}", 0],
    ["X.cs", "var b = SystemAPI.GetBuffer<LocationVisitor>(lodge);", 1],
    ["X.cs", "var b = em.GetBuffer<LocationVisitor>(lodge, isReadOnly: false);", 1],
    ["X.cs", "var b = em.GetBuffer<LocationVisitor>(lodge, isReadOnly: true);", 0],
    ["SkiDayLunchShareSystem.cs", "m_VisitorLookup = GetBufferLookup<LocationVisitor>(false);", 0],
  ];
  for (const [f, line, want] of lunchCases) {
    const got = checkLunchWrite(f, line).length;
    if (got !== want) { console.error(`check-custody self-test (lunch write): '${line}' in ${f}: ${got} findings, want ${want}`); bad++; }
  }
  const hazardCases = [
    ["SkiHazardSystem.cs", "m_Riders.ReleaseRider(c);", 1],
    ["HazardRules.cs", "Board(rider, lift);", 1],
    ["AvalancheRules.cs", "SeatAt(carrier, 2);", 1],
    ["SkiHazardSystem.Debris.cs", "EntityManager.AddComponent<Deleted>(slide);", 1],
    ["SkiTrailHazard.cs", "em.RemoveComponent<CurrentVehicle>(c);", 1],
    ["SkiHazardSystem.cs", "if (EntityManager.HasComponent<Deleted>(trail)) continue;", 0],
    ["HazardRules.cs", "public static bool TopBlocksBoarding(int a, int b, int c) =>", 0],
    ["SkiHazardSystem.cs", "// m_Riders.ReleaseRider(c);", 0],
    ["SkiRiderSystem.cs", "m_Riders.ReleaseRider(c);", 0],
    ["SkiHazardSystem.Daytime.cs", "m_Riders.ReleaseHurt(c.Body, c.Carrier, host, bottom);", 1],
    ["SkiHazardSystem.Daytime.cs", "m_Carriers.QueueSlideCatch(new SkiCarrierSystem.SlideCatch { Trail = trail });", 0],
  ];
  const injureCases = [
    ["SkiHazardSystem.Daytime.cs", "em.SetComponentData(e, new Game.Events.AddHealthProblem { m_Target = citizen });", 1],
    ["SkiCarrierSystem.Slide.cs", "var a = em.CreateArchetype(ComponentType.ReadWrite<AddHealthProblem>());", 1],
    ["SkiHurtSystem.cs", "em.SetComponentData(e, new Game.Events.AddHealthProblem { m_Target = citizen });", 0],
    ["SkiHurtSystem.cs", "internal void NoteReleased(Entity creature, Entity citizen, uint frame)", 0],
    ["SkiCarrierSystem.Slide.cs", "SkiHurtSystem.Current?.NoteReleased(c.Body, citizen, now);", 1],
    ["SkiRiderSystem.Hurt.cs", "internal bool ReleaseHurt(Entity creature)\n{\n    SkiHurtSystem.Current?.NoteReleased(creature, citizen, f);\n    ReleaseRider(r, \"x\");\n}", 1],
    ["SkiRiderSystem.Hurt.cs", "internal bool ReleaseHurt(Entity creature)\n{\n    ReleaseRider(r, \"x\");\n    SkiHurtSystem.Current?.NoteReleased(creature, citizen, f);\n}", 0],
    ["SkiRiderSystem.Hurt.cs", "internal void A()\n{\n    ReleaseRider(r, \"x\");\n}\ninternal void B()\n{\n    SkiHurtSystem.Current?.NoteReleased(creature, citizen, f);\n}", 1],
    ["X.cs", "// new AddHealthProblem { }", 0],
  ];
  for (const [f, text, want] of injureCases) {
    const got = checkInjureOrder(f, text).length;
    if (got !== want) { console.error(`check-custody self-test (injure order): ${JSON.stringify(text)} in ${f}: ${got} findings, want ${want}`); bad++; }
  }
  for (const [f, line, want] of hazardCases) {
    const got = checkHazardCustody(f, line).length;
    if (got !== want) { console.error(`check-custody self-test (hazard custody): '${line}' in ${f}: ${got} findings, want ${want}`); bad++; }
  }
  if (bad) process.exit(1);
  console.log(`check-custody self-test: PASS (${cases.length + resetCases.length + laneCases.length + seatCases.length + boundCases.length + groupCases.length + lunchCases.length + hazardCases.length + injureCases.length} cases)`);
  process.exit(0);
}

const failures = [];
const files = walk(root, []);
for (const file of files) {
  const text = fs.readFileSync(file, "utf8");
  failures.push(...check(path.relative(root, file), text), ...checkReset(path.relative(root, file), text),
                ...checkLaneObject(path.relative(root, file), text), ...checkSeat(path.relative(root, file), text),
                ...checkLaneBound(path.relative(root, file), text), ...checkGroupCut(path.relative(root, file), text),
                ...checkLunchWrite(path.relative(root, file), text), ...checkHazardCustody(path.relative(root, file), text),
                ...checkInjureOrder(path.relative(root, file), text));
}
const bridgeRoot = path.join(__dirname, "testbridge");
const bridgeFiles = fs.existsSync(bridgeRoot) ? walk(bridgeRoot, []) : [];
for (const file of bridgeFiles) {
  const rel = path.relative(path.join(__dirname, ".."), file), text = fs.readFileSync(file, "utf8");
  failures.push(...checkLaneObject(rel, text), ...checkSeat(rel, text), ...checkGroupCut(rel, text), ...checkLunchWrite(rel, text),
                ...checkInjureOrder(rel, text));
}
if (failures.length) {
  console.error("check-custody: FAIL\n  " + failures.join("\n  "));
  process.exit(1);
}
console.log(`check-custody: PASS (${files.length} mod + ${bridgeFiles.length} bridge files; creature deletes only in ${[...owners].join(" / ")}; ` +
            `every release resets the walker; every placement leaves its old lane; every seat clears Disembarking and skips walking groups; every curve walk is bound-pruned; vanilla groups are cut only in DissolveGroup / CutFromGroups (removes only); LocationVisitor written only in ${lunchOwner}; no custody call in the hazard files; an injury only after a custody release)`);
