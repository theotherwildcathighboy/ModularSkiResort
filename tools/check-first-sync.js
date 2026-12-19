// Gate FIRSTSYNC: a system takes every component type it uses in OnCreate, never for the first time in an update.
// The first take of a type in an update (Get*Lookup, Get*TypeHandle, GetEntityQuery) completes every job of the city on every type the
// system lists (SystemState.AddReaderWriter), once per game process: 191-195 ms in SkiCoachSystem, 60-133 ms in SkiHazardSystem on the
// 1M city at 4 cores (perf-r242/R242-FIXES.md). Vanilla systems assign every handle in OnCreateForCompiler and never pay it.
// Rule: OnCreate, or a same-class method it calls, takes each type with the same access or read-write. "// FIRSTSYNC-OK: <reason>" on
// the line keeps a take. Options: --root=<dir>, --self-test, --list (every failure, not only the first per class), --json (with --list).
// Engine details and the known limits: the block below the requires.
"use strict";
const fs = require("fs");
const path = require("path");
const { strip, walk, graphOf, matchClose } = require("./check-ui-phase-deletes.js");

// Engine (the game's Unity.Entities.dll, ilspycmd): AddReaderWriter runs CompleteDependencyInternal when CalculateReaderWriterDependency.Add
// returns true: the type is new to the lists, or a read-only type is now taken read-write. CompleteDependencyInternal completes the writers
// of every read type and the readers and writers of every written type. The lists live as long as the system. A query made outside
// OnCreate counts the same (GetEntityQueryInternal -> AddReaderWriters); an identical query made before is returned without a change.
// Query types that register: ComponentType.ReadOnly<T>() / ReadWrite<T>() / typeof(T) in the params form and in All = { ... }. Any and None
// count as not taken (EntityQueryManager.CalculateRequiredComponentsFromQuery: All, Disabled, Present, enableable None).
// Read-write in OnCreate covers a read-only take later. A read-only take in OnCreate does not cover a read-write take (the upgrade completes).
// Not checked: EntityManager.GetComponentLookup (no system receiver, it registers nothing), a take through another class or a SystemState
// parameter. A query from a desc variable outside OnCreate fails (the gate cannot read its types).

const TAKE = /(?<![.\w])(?:(?:this|base)\s*\.\s*)?(GetComponentLookup|GetBufferLookup|GetComponentTypeHandle|GetBufferTypeHandle|GetBuffer)\s*<\s*([\w.]+)\s*>\s*\(([^()]*)\)/g;
const QUERY = /(?<![.\w])(?:(?:this|base)\s*\.\s*)?GetEntityQuery\s*\(/g;
const OK = /\/\/\s*FIRSTSYNC-OK:\s*\S/;
const CREATE_ROOTS = ["OnCreate", "OnCreateForCompiler"];
// Empty vanilla tags (no field, not enableable: Game.Common/Deleted.cs, Created.cs, Updated.cs, Game.Tools/Hidden.cs, 1.7.0f1) never enter
// the lists (CalculateReaderWriterDependency.Add returns false for a zero-sized type), so a first take of one completes nothing.
const TAGS = new Set(["Deleted", "Created", "Updated", "Hidden"]);

const short = t => t.replace(/^.*\./, "");   // Game.Net.SubLane and SubLane are one type here (the mod has no two types of one name in a system)

/** The access of a Get*(args) take: "r" for isReadOnly true, else "w" (the default is read-write). */
function accessOf(args) {
  const parts = args.split(",");   // GetBuffer<T>(entity, isReadOnly): the flag is the last argument
  const a = parts[parts.length - 1].replace(/isReadOnly\s*:/, "").trim();
  return a === "true" ? "r" : "w";
}

/** The (type, access) pairs a query text registers: params form or the All = { } of an EntityQueryDesc. */
function queryTypes(text) {
  const out = [];
  const scan = seg => {
    for (const m of seg.matchAll(/ComponentType\s*\.\s*(ReadOnly|ReadWrite)\s*<\s*([\w.]+)\s*>\s*\(\s*\)|typeof\s*\(\s*([\w.]+)\s*\)/g)) {
      if (m[3]) out.push([short(m[3]), "w", m[3]]);
      else out.push([short(m[2]), m[1] === "ReadOnly" ? "r" : "w", m[2]]);
    }
  };
  if (/\b(?:All|Any|None|Disabled|Present)\s*=/.test(text)) {
    for (const m of text.matchAll(/\b(?:All|Disabled|Present)\s*=\s*new[^{]*\{/g)) {
      const open = m.index + m[0].length - 1;
      scan(text.slice(open, matchClose(text, open) + 1));
    }
  } else scan(text);
  return out;
}

/** files [{ name, text }] -> { failures, systems, takes } */
function check(files, listAll) {
  const { classes, calls, key } = graphOf(files);
  const failures = [], rows = [];
  let systems = 0, takes = 0;
  for (const [cname, c] of classes) {
    if (!CREATE_ROOTS.some(r => c.methods.has(r))) continue;
    // OnCreate and the same-class methods it calls
    const create = new Set();
    const stack = CREATE_ROOTS.filter(r => c.methods.has(r)).map(r => key(cname, r));
    while (stack.length) {
      const k = stack.pop();
      if (create.has(k)) continue;
      create.add(k);
      for (const e of calls.get(k) || []) if (e.to.startsWith(cname + ".")) stack.push(e.to);
    }
    const reg = new Map();   // type -> "r" | "w"
    const add = (t, a) => { if (reg.get(t) !== "w") reg.set(t, a); };
    const sites = [];        // outside OnCreate: { type, access, where, query }
    let any = false;
    for (const [mname, defs] of c.methods) {
      const inCreate = create.has(key(cname, mname));
      for (const d of defs) {
        const t = d.file.stripped;
        const body = t.slice(d.start, d.end + 1);
        const lines = d.file.lines || (d.file.lines = d.file.text.split(/\r?\n/));
        const where = idx => {
          let l = 1;
          for (let k = 0; k < d.start + idx; k++) if (t.charCodeAt(k) === 10) l++;
          return { ln: l, at: `${d.file.name}:${l}`, text: (lines[l - 1] || "").trim() };
        };
        for (const m of body.matchAll(TAKE)) {
          any = true;
          const type = short(m[2]), access = accessOf(m[3]);
          if (inCreate) add(type, access);
          else sites.push({ type, access, idx: m.index, where, method: mname, call: m[1], text: m[2] });
        }
        for (const m of body.matchAll(QUERY)) {
          any = true;
          const open = m.index + m[0].length - 1;
          const inner = body.slice(open, matchClose(body, open) + 1);
          const types = queryTypes(inner);
          if (inCreate) for (const [ty, a] of types) add(ty, a);
          else if (!types.length) sites.push({ type: "(a query whose types the gate cannot read)", access: "q", idx: m.index, where, method: mname });
          else for (const [ty, a, text] of types) sites.push({ type: ty, access: a, idx: m.index, where, method: mname, query: true, text });
        }
        // A query description built apart and passed in (new EntityQueryDesc { All = ... } in OnCreate)
        if (inCreate) for (const m of body.matchAll(/new\s+EntityQueryDesc\s*\{/g)) {
          const open = m.index + m[0].length - 1;
          for (const [ty, a] of queryTypes(body.slice(open, matchClose(body, open) + 1))) add(ty, a);
        }
      }
    }
    if (!any) continue;
    systems++;
    const seen = new Set();
    let shown = 0;
    for (const s of sites) {
      takes++;
      const w = s.where(s.idx);
      if (OK.test(w.text) || TAGS.has(s.type)) continue;
      const have = reg.get(s.type);
      if (s.access !== "q" && (have === "w" || (have === "r" && s.access === "r"))) continue;
      const id = `${s.type}/${s.access}`;
      if (seen.has(id)) continue;
      seen.add(id);
      if (!listAll && shown++ > 0) continue;
      const need = s.access === "q" ? s.type :
        `${s.type} ${s.access === "r" ? "read-only" : "read-write"}${have === "r" ? " (OnCreate has it read-only)" : ""}${s.query ? " in a query made outside OnCreate" : ""}`;
      failures.push(`${cname}.${s.method}: ${need} first taken in an update [${w.at}: ${w.text}]`);
      rows.push({ cls: cname, method: s.method, file: w.at.replace(/:\d+$/, ""), line: w.ln, type: s.type, text: s.text, access: s.access, call: s.call || null });
    }
  }
  return { failures, rows, systems, takes };
}

function scan(root) {
  const files = walk(root, []).map(file => ({ name: path.relative(root, file).replace(/\\/g, "/"), text: fs.readFileSync(file, "utf8") }));
  return check(files, process.argv.includes("--list"));
}

// ---------------------------------------------------------------------------------------------------------------- self-test

function selfTest() {
  const sys = body => [{ name: "Systems/PlantSys.cs", text: `public sealed partial class PlantSys : GameSystemBase { ${body} }` }];
  const cases = [
    { name: "the Coach at 4b078aa5: a read-write lookup first taken in the job's schedule fails", expect: true, files: sys(`
      private EntityQuery m_Q; protected override void OnCreate() { m_Q = GetEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<CarCurrentLane>() } }); }
      protected override void OnUpdate() { Schedule(); } private void Schedule() { var j = new J { Lanes = GetComponentLookup<CarCurrentLane>(isReadOnly: false) }; }`) },
    { name: "the Coach fixed: the same lookup taken read-write in OnCreate passes", expect: false, files: sys(`
      protected override void OnCreate() { RegisterTypes(); } private void RegisterTypes() { GetComponentLookup<CarCurrentLane>(isReadOnly: false); }
      protected override void OnUpdate() { var j = new J { Lanes = GetComponentLookup<CarCurrentLane>(isReadOnly: false) }; }`) },
    { name: "the Hazard sweep: a read-only lookup of a new type in an update fails", expect: true, files: sys(`
      protected override void OnCreate() { m_Q = GetEntityQuery(ComponentType.ReadOnly<Composition>()); }
      protected override void OnUpdate() { var j = new J { T = GetComponentLookup<TrackLane>(true), C = GetComponentTypeHandle<Composition>(isReadOnly: true) }; }`) },
    { name: "a read-only take covered by a params query in OnCreate passes", expect: false, files: sys(`
      protected override void OnCreate() { m_Q = GetEntityQuery(ComponentType.ReadOnly<Composition>(), typeof(TrackLane)); }
      protected override void OnUpdate() { var j = new J { T = GetComponentLookup<TrackLane>(true), C = GetComponentTypeHandle<Composition>(true) }; }`) },
    { name: "a Game.Net.SubLane buffer take covered by SubLane in OnCreate passes", expect: false, files: sys(`
      protected override void OnCreate() { m_Q = GetEntityQuery(ComponentType.ReadOnly<Game.Net.SubLane>()); }
      protected override void OnUpdate() { var b = GetBufferTypeHandle<SubLane>(isReadOnly: true); }`) },
    { name: "a type only in a query's Any does not register", expect: true, files: sys(`
      protected override void OnCreate() { m_Q = GetEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Edge>() }, Any = new[] { ComponentType.ReadOnly<Road>() } }); }
      protected override void OnUpdate() { var r = GetComponentLookup<Road>(true); }`) },
    { name: "a read-only OnCreate take does not cover a read-write take (the upgrade completes too)", expect: true, files: sys(`
      protected override void OnCreate() { m_L = GetComponentLookup<Target>(true); }
      protected override void OnUpdate() { var t = GetComponentLookup<Target>(); }`) },
    { name: "a query made in an update over the types OnCreate took passes", expect: false, files: sys(`
      protected override void OnCreate() { m_Q = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ObjectData>()); }
      protected override void OnUpdate() { var q = GetEntityQuery(ComponentType.ReadOnly<PrefabData>(), ComponentType.ReadOnly<ObjectData>()); }`) },
    { name: "a query made in an update from a desc the gate cannot read fails", expect: true, files: sys(`
      protected override void OnCreate() { }
      protected override void OnUpdate() { m_Q = GetEntityQuery(m_Desc); }`) },
    { name: "a query made in an update with a new type fails", expect: true, files: sys(`
      protected override void OnCreate() { }
      protected override void OnUpdate() { if (!m_Made) m_Q = GetEntityQuery(ComponentType.ReadOnly<Building>()); }`) },
    { name: "an EntityManager lookup is not a system take (passes)", expect: false, files: sys(`
      protected override void OnCreate() { }
      protected override void OnUpdate() { var l = EntityManager.GetComponentLookup<Building>(true); }`) },
    { name: "an empty tag (Deleted) first taken in an update passes (it never enters the lists)", expect: false, files: sys(`
      protected override void OnCreate() { }
      protected override void OnUpdate() { var d = GetComponentLookup<Deleted>(true); }`) },
    { name: "a reasoned // FIRSTSYNC-OK: passes", expect: false, files: sys(`
      protected override void OnCreate() { }
      protected override void OnUpdate() { var l = GetComponentLookup<Building>(true); // FIRSTSYNC-OK: test reason
      }`) },
    { name: "a system GetBuffer<T>(e, true) of a new type in an update fails (SystemBase.GetBuffer takes the type too)", expect: true, files: sys(`
      protected override void OnCreate() { }
      protected override void OnUpdate() { var b = GetBuffer<Renter>(m_E, true); }`) },
    { name: "a system GetBuffer<T>(e) covered by a read-write take in OnCreate passes", expect: false, files: sys(`
      protected override void OnCreate() { GetBufferLookup<Renter>(isReadOnly: false); }
      protected override void OnUpdate() { var b = GetBuffer<Renter>(m_E); var c = EntityManager.GetBuffer<Renter>(m_E); }`) },
    { name: "a take in a comment or a string passes", expect: false, files: sys(`
      protected override void OnCreate() { }
      protected override void OnUpdate() { // GetComponentLookup<Building>(true)
        Log("GetComponentLookup<Building>(true)"); }`) },
  ];
  let bad = 0;
  for (const c of cases) {
    const r = check(c.files, false);
    const failed = r.failures.length > 0;
    const ok = failed === c.expect;
    if (!ok) bad++;
    console.log(`  ${ok ? "ok  " : "FAIL"} ${c.name}${failed ? ": " + r.failures[0] : ""}`);
  }
  if (bad) { console.error(`check-first-sync --self-test: FAIL (${bad} case(s))`); process.exit(1); }
  console.log(`check-first-sync --self-test: PASS (${cases.length} cases)`);
}

// ---------------------------------------------------------------------------------------------------------------- main

if (process.argv.includes("--self-test")) {
  selfTest();
} else {
  const arg = process.argv.find(a => a.startsWith("--root="));
  const root = arg ? path.resolve(arg.slice("--root=".length)) : path.join(__dirname, "..", "mod", "SkiResortMod");
  const r = scan(root);
  if (process.argv.includes("--json")) { console.log(JSON.stringify(r.rows, null, 1)); process.exit(0); }
  if (r.failures.length) {
    console.error(`check-first-sync: FAIL, ${r.failures.length} type(s) first taken in an update (each completes every job of the system's types once per game):\n  ` +
                  r.failures.join("\n  "));
    process.exit(1);
  }
  console.log(`check-first-sync: PASS (${r.systems} systems take types; ${r.takes} takes outside OnCreate, each covered by an OnCreate take)`);
}
