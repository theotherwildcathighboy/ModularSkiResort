// Gate: no system registered in a phase after ModificationSystem tags an entity Deleted, directly or through a call; and (NAMEPHASE)
// no NameSystem name write reached from a system outside UIUpdate.
// CleanUpSystem destroys Deleted entities right after MainLoop. So vanilla's Modification systems never see such a tag.
// An area then stays in Game.Areas.SearchSystem's tree, and a later Burst job crashes on it (field test 2026-10-31).
// UIUpdate is the phase a request from the hub lands in. Queue it for PostTool instead (set a flag; the PostTool system applies it).
// Two checks:
//   1. direct: a late-phase system's own files hold a banned call (the first version of this gate).
//   2. reach (UIPHASEDEL): a late-phase system calls a method, of its own class or of another class, that reaches a banned call through
//      any chain of calls. The scan strips comments and strings, splits every class (partial files merged) into methods, and follows
//      unqualified calls (same class), `x.M(` and `x?.M(` where x is a field, property, local or parameter declared with a class type
//      of the mod, `Class.M(` (static), and an inline `Get(OrCreate|Existing)SystemManaged<T>().M(`. Overloads merge (conservative).
// Late phases: every phase after ModificationSystem's Areas.SearchSystem pass or beside it (Modification5, ModificationEnd, UIUpdate,
// UITooltip, Rendering, PreCulling, Cleanup, LateUpdate) and MainLoop. The simulation phases are safe: SimulationSystem runs in LateUpdate
// after Cleanup, so their tags stand for the next frame's Modification.
// Banned: AddComponent / AddComponentData with Deleted in any form (`<Deleted>`, `default(Deleted)`, `ComponentType.ReadWrite<Deleted>()`,
// `typeof(Deleted)`), DeleteLikeBulldozer(, .DeleteTrack(.
// Known limits (the gate is a net, not a proof): a method stored in an Action / Func field or passed as a delegate, a call through an
// interface, a `var` from an unknown source, a call on a chain's tail (`a.B().C(`) and reflection are not followed. Review those by hand.
// NAMEPHASE starts only at OnUpdate: a name write from a load hook (OnGameLoadingComplete, OnGamePreload) is not checked.
// 3. NAMEPHASE (wave-2 merge, after two field failures): NameSystem.SetCustomName and NameSystem.RandomizeName create an EndFrameBarrier
//    command buffer. EndFrameBarrier refuses it from its own update (start of MainLoop) until AllowBarrier<EndFrameBarrier> (after
//    ModificationSystem, Game.Common/SystemOrder.cs:49-62, Game/SafeCommandBufferSystem.cs, 1.7.0f1): "Trying to create EntityCommandBuffer
//    when it's not allowed" at PostTool and ModificationEnd (TrailSystem's rename, wave 1 part 2; T5's CreateConverted, wave-2 merge).
//    The rule is stricter than the engine: a name write is reached only from a system registered at UIUpdate. Entry points are OnUpdate
//    of every system registered in another phase; the reach follows the same call graph as check 2. A line that must stay carries
//    "// NAMEPHASE-OK: <reason>" (a reason is required). Idiom: queue the name and write it from a UIUpdate system (TrailNameSystem,
//    SkiSignNameSystem).
// Options: --root=<dir> scans another tree (a folder with Mod.cs, for example an older commit's mod/SkiResortMod); --self-test runs the
// planted fixtures (a reach through another system must fail, a flag must pass, a call in a comment or a string must pass).
"use strict";
const fs = require("fs");
const path = require("path");

const LATE = /Update(?:At|Before|After)<(\w+)(?:,\s*[\w.]+)?>\(\s*SystemUpdatePhase\.(UIUpdate|UITooltip|Rendering|PreCulling|Cleanup|LateUpdate|ModificationEnd|Modification5|MainLoop)\b/g;
const BANNED = /AddComponent(?:Data)?\s*(?:<Deleted>|\([^;]*\bDeleted\b)|DeleteLikeBulldozer\(|\.DeleteTrack\(/;
// NAMEPHASE: the NameSystem writes that take an EndFrameBarrier command buffer (NameSystem.cs:214-241 SetCustomName, :252-261 RandomizeName).
const NAME_WRITE = /\.\s*(?:SetCustomName|RandomizeName)\s*\(/;
const NAME_OK = /\/\/\s*NAMEPHASE-OK:\s*\S/;
const NAME_PHASES = new Set(["UIUpdate"]);
const ANY_PHASE = /Update(?:At|Before|After)<(\w+)(?:,\s*[\w.]+)?>\(\s*SystemUpdatePhase\.(\w+)\b/g;
const DELETE_RULE = { banned: BANNED, ok: null, entry: () => true };
const NAME_RULE = { banned: NAME_WRITE, ok: NAME_OK, entry: m => m === "OnUpdate" || m === "OnUpdateBody" };   // OnUpdateBody: the body under the perf timing wrapper

/** Mod.cs text -> Map(system -> phase) of the systems registered in any phase other than UIUpdate (NAMEPHASE entry points). */
function nonUiSystemsOf(modText) {
  const phases = new Map();
  for (const m of strip(modText).matchAll(ANY_PHASE)) {
    if (!phases.has(m[1])) phases.set(m[1], new Set());
    phases.get(m[1]).add(m[2]);
  }
  const out = new Map();
  for (const [sys, set] of phases) {
    const other = [...set].filter(p => !NAME_PHASES.has(p));
    if (other.length) out.set(sys, other.join("/"));
  }
  return out;
}

/** Mod.cs text -> Map(system -> phase) of the late-phase registrations. */
function lateSystemsOf(modText) {
  const systems = new Map();
  for (const m of strip(modText).matchAll(LATE)) systems.set(m[1], m[2]);
  return systems;
}
const KEYWORDS = new Set([
  "if", "for", "foreach", "while", "switch", "catch", "using", "lock", "return", "new", "base", "this", "nameof", "typeof", "sizeof",
  "default", "checked", "unchecked", "fixed", "when", "throw", "await", "is", "as", "in", "out", "ref", "get", "set", "where", "stackalloc",
]);

// ---------------------------------------------------------------------------------------------------------------- lexing

/** Comments, strings and chars become spaces (newlines kept, so line numbers hold). Interpolation holes are blanked with their string. */
function strip(src) {
  const out = src.split("");
  const n = src.length;
  const blank = (a, b) => { for (let k = a; k < b; k++) if (out[k] !== "\n" && out[k] !== "\r") out[k] = " "; };

  // Returns the index after the string that starts at i (i at the first prefix char or the quote).
  function skipString(i) {
    let interp = false, verbatim = false, j = i;
    while (src[j] === "$" || src[j] === "@") { if (src[j] === "$") interp = true; else verbatim = true; j++; }
    let raw = 0;
    while (src[j + raw] === '"') raw++;
    if (raw >= 3) {   // raw string literal: ends at the same count of quotes
      j += raw;
      while (j < n) {
        if (src[j] === '"') { let q = 0; while (src[j + q] === '"') q++; if (q >= raw) return j + q; j += q; continue; }
        j++;
      }
      return n;
    }
    j++;   // the opening quote
    while (j < n) {
      const c = src[j];
      if (!verbatim && c === "\\") { j += 2; continue; }
      if (c === '"') {
        if (verbatim && src[j + 1] === '"') { j += 2; continue; }
        return j + 1;
      }
      if (interp && c === "{") {
        if (src[j + 1] === "{") { j += 2; continue; }
        j = skipCode(j + 1, "}");
        continue;
      }
      if (!verbatim && c === "\n") return j;   // broken literal: stop at the line end
      j++;
    }
    return n;
  }

  // Code inside an interpolation hole: up to the matching close char, strings nested.
  function skipCode(i, close) {
    let depth = 0, j = i;
    while (j < n) {
      const c = src[j];
      if (c === '"' || ((c === "$" || c === "@") && /["$@]/.test(src[j + 1] || ""))) { j = skipString(j); continue; }
      if (c === "'") { j = skipChar(j); continue; }
      if (c === "{" || c === "(" || c === "[") depth++;
      else if (c === ")" || c === "]") depth--;
      else if (c === "}") { if (depth === 0 && close === "}") return j + 1; depth--; }
      j++;
    }
    return n;
  }

  function skipChar(i) {
    let j = i + 1;
    while (j < n && j < i + 12) {
      if (src[j] === "\\") { j += 2; continue; }
      if (src[j] === "'") return j + 1;
      if (src[j] === "\n") return j;
      j++;
    }
    return i + 1;   // a lone apostrophe: leave it
  }

  let i = 0;
  while (i < n) {
    const c = src[i];
    if (c === "/" && src[i + 1] === "/") { let j = i; while (j < n && src[j] !== "\n") j++; blank(i, j); i = j; continue; }
    if (c === "/" && src[i + 1] === "*") { const e = src.indexOf("*/", i + 2); const j = e < 0 ? n : e + 2; blank(i, j); i = j; continue; }
    if (c === '"' || ((c === "$" || c === "@") && /["$@]/.test(src[i + 1] || "") && /["$@]/.test(src[i + 1]) && (src[i + 1] === '"' || src[i + 2] === '"'))) {
      const j = skipString(i); blank(i, j); i = j; continue;
    }
    if (c === "'") { const j = skipChar(i); blank(i, j); i = j; continue; }
    i++;
  }
  return out.join("");
}

function matchClose(text, open) {
  const pairs = { "{": "}", "(": ")" };
  const o = text[open], cl = pairs[o];
  let d = 0;
  for (let k = open; k < text.length; k++) {
    if (text[k] === o) d++;
    else if (text[k] === cl) { d--; if (d === 0) return k; }
  }
  return text.length - 1;
}

const lineOf = (text, idx) => { let l = 1; for (let k = 0; k < idx; k++) if (text.charCodeAt(k) === 10) l++; return l; };

// ---------------------------------------------------------------------------------------------------------------- model

/** files: [{ name, text }] -> { classes: Map(className -> { methods: Map(name -> [{ file, start, end, body }]), decls: Map(ident -> Set(type)) }) } */
function model(files) {
  const classes = new Map();
  const cls = name => {
    if (!classes.has(name)) classes.set(name, { methods: new Map(), decls: new Map(), bodies: [] });
    return classes.get(name);
  };
  const typeRanges = [];   // per file, every type body, to skip nested types when reading members
  for (const f of files) {
    const t = strip(f.text);
    f.stripped = t;
    const re = /\b(?:class|struct|record|interface)\s+(\w+)[^{;=()]*\{/g;
    let m;
    while ((m = re.exec(t))) {
      const open = m.index + m[0].length - 1;
      const close = matchClose(t, open);
      typeRanges.push({ file: f, name: m[1], open, close });
    }
  }
  for (const r of typeRanges) {
    const c = cls(r.name);
    const t = r.file.stripped;
    const nested = typeRanges.filter(o => o.file === r.file && o.open > r.open && o.close < r.close);
    c.bodies.push({ file: r.file, open: r.open, close: r.close });
    // Members at depth 1 of this type body
    let depth = 0;
    for (let k = r.open + 1; k < r.close; k++) {
      const inNested = nested.find(o => k >= o.open && k <= o.close);
      if (inNested) { k = inNested.close; continue; }
      const ch = t[k];
      if (ch === "{") { depth++; continue; }
      if (ch === "}") { depth--; continue; }
      if (depth !== 0 || !/[A-Za-z_]/.test(ch) || /\w/.test(t[k - 1])) continue;
      const head = /^(\w+)\s*(?:<[^<>(){};]*>)?\s*\(/.exec(t.slice(k, k + 300));
      if (!head || KEYWORDS.has(head[1])) continue;
      const parOpen = k + head[0].length - 1;
      const parClose = matchClose(t, parOpen);
      let j = parClose + 1;
      while (j < r.close && /\s/.test(t[j])) j++;
      if (t[j] === ":") {   // constructor initializer (": base(" / ": this("); else the ":" of a ternary "? X.M(a) : b" in a member body
        if (!/^:\s*(?:base|this)\s*\(/.test(t.slice(j, j + 40))) { k = parClose; continue; }
        const b = t.indexOf("{", j); if (b < 0 || b > r.close) continue; j = b;
      }
      if (t.startsWith("where", j)) { const b = t.slice(j, r.close).search(/\{|=>/); if (b < 0) continue; j += b; }
      let start, end;
      if (t[j] === "{") { start = j; end = matchClose(t, j); }
      else if (t[j] === "=" && t[j + 1] === ">") {
        start = j + 2; let d = 0; end = start;
        for (; end < r.close; end++) {
          const e = t[end];
          if (e === "(" || e === "{" || e === "[") d++;
          else if (e === ")" || e === "}" || e === "]") d--;
          else if (e === ";" && d <= 0) break;
        }
      } else { k = parClose; continue; }
      const name = head[1];
      if (!c.methods.has(name)) c.methods.set(name, []);
      c.methods.get(name).push({ file: r.file, start, end, header: k });
      k = end;
    }
  }
  const known = new Set(classes.keys());
  // Declarations: ident -> types, per class (fields, properties, locals, parameters; scopes merge)
  for (const [name, c] of classes) {
    for (const b of c.bodies) {
      const t = b.file.stripped.slice(b.open, b.close);
      const add = (ident, type) => { if (!c.decls.has(ident)) c.decls.set(ident, new Set()); c.decls.get(ident).add(type); };
      for (const m of t.matchAll(/\b([A-Z]\w*)(?:<[^<>;{}()]*>)?\??\s+(\w+)\s*(?=[;=,)]|=>|\{|\bin\b)/g))
        if (known.has(m[1])) add(m[2], m[1]);
      for (const m of t.matchAll(/\bvar\s+(\w+)\s*=\s*[\w.]*Get(?:OrCreate|Existing)SystemManaged<(\w+)>/g))
        if (known.has(m[2])) add(m[1], m[2]);
      for (const pass of [0, 1])
        for (const m of t.matchAll(/\bvar\s+(\w+)\s*=\s*(\w+)\s*;/g))
          if (c.decls.has(m[2])) for (const ty of c.decls.get(m[2])) add(m[1], ty);
    }
  }
  return classes;
}

// ---------------------------------------------------------------------------------------------------------------- reach

// The class model and the call edges depend on the files only: built once per files array (check-barrier-phase.js runs many rules).
const graphs = new WeakMap();
function graphOf(files) {
  if (graphs.has(files)) return graphs.get(files);
  const classes = model(files);
  const key = (c, m) => `${c}.${m}`;
  const calls = new Map();    // key -> [{ to, line }]
  for (const [cname, c] of classes) {
    for (const [mname, defs] of c.methods) {
      const k = key(cname, mname);
      const edges = [];
      for (const d of defs) {
        const t = d.file.stripped;
        const body = t.slice(d.start, d.end + 1);
        // An inline system lookup: World.GetOrCreateSystemManaged<T>().M( or ?.M(
        for (const m of body.matchAll(/Get(?:OrCreate|Existing)SystemManaged\s*<\s*(\w+)\s*>\s*\(\s*\)\s*\??\.\s*(\w+)\s*(?:<[^<>(){};]*>)?\s*\(/g)) {
          if (classes.has(m[1]) && classes.get(m[1]).methods.has(m[2]))
            edges.push({ to: key(m[1], m[2]), line: `${d.file.name}:${lineOf(t, d.start + m.index)}` });
        }
        for (const m of body.matchAll(/(?:(\w+)\s*\??\.\s*)?(\w+)\s*(?:<[^<>(){};]*>)?\s*\(/g)) {
          const q = m[1], callee = m[2];
          if (KEYWORDS.has(callee)) continue;
          const line = `${d.file.name}:${lineOf(t, d.start + m.index)}`;
          if (!q || q === "this") {
            if (m.index > 0 && body[m.index - 1] === ".") continue;   // a chain's tail (a.b().c): unknown receiver
            if (c.methods.has(callee)) edges.push({ to: key(cname, callee), line });
            continue;
          }
          const types = new Set();
          if (c.decls.has(q)) for (const ty of c.decls.get(q)) types.add(ty);
          if (classes.has(q)) types.add(q);   // static call
          for (const ty of types) if (classes.get(ty).methods.has(callee)) edges.push({ to: key(ty, callee), line });
        }
      }
      calls.set(k, edges);
    }
  }
  const g = { classes, calls, key };
  graphs.set(files, g);
  return g;
}

function analyze(files, lateSystems, rule = DELETE_RULE) {
  const { classes, calls, key } = graphOf(files);
  const direct = new Map();   // key -> "file:line: text"
  for (const [cname, c] of classes) {
    const banned = rule.bannedFor ? rule.bannedFor(cname, c) : rule.banned;   // bannedFor: a per-class pattern (check-barrier-phase.js)
    if (!banned) continue;
    for (const [mname, defs] of c.methods) {
      const k = key(cname, mname);
      for (const d of defs) {
        if (direct.has(k)) break;
        const t = d.file.stripped;
        const body = t.slice(d.start, d.end + 1);
        const lines = d.file.lines || (d.file.lines = d.file.text.split(/\r?\n/));
        for (const hit of body.matchAll(new RegExp(banned.source, "g"))) {
          const ln = lineOf(t, d.start + hit.index);
          if (rule.ok && rule.ok.test(lines[ln - 1] || "")) continue;   // a reasoned exception on the line itself
          direct.set(k, `${d.file.name}:${ln}: ${(lines[ln - 1] || "").trim()}`);
          break;
        }
      }
    }
  }
  // Fixpoint: a method reaches a delete when it deletes or calls one that does
  const reach = new Map();   // key -> { via, line } | { direct }
  for (const [k, v] of direct) reach.set(k, { direct: v });
  let changed = true;
  while (changed) {
    changed = false;
    for (const [k, edges] of calls) {
      if (reach.has(k)) continue;
      const e = edges.find(x => reach.has(x.to));
      if (e) { reach.set(k, { via: e.to, line: e.line }); changed = true; }
    }
  }
  const chain = k => {
    const parts = [];
    let cur = k, guard = 0;
    while (cur && guard++ < 40) {
      const r = reach.get(cur);
      if (!r) break;
      if (r.direct) { parts.push(`${cur} [${r.direct}]`); break; }
      parts.push(`${cur} (${r.line})`);
      cur = r.via;
    }
    return parts.join(" -> ");
  };
  const failures = [];
  for (const [sys, phase] of lateSystems) {
    const c = classes.get(sys);
    if (!c) continue;
    for (const mname of c.methods.keys()) {
      if (!rule.entry(mname)) continue;
      const k = key(sys, mname);
      if (reach.has(k)) failures.push(`${sys} (${phase}): ${chain(k)}`);
    }
  }
  return { failures, classes: classes.size, methods: calls.size, reaching: reach.size };
}

// ---------------------------------------------------------------------------------------------------------------- tree scan

function walk(dir, out) {
  for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
    const p = path.join(dir, e.name);
    if (e.isDirectory()) { if (e.name !== "bin" && e.name !== "obj") walk(p, out); }
    else if (e.name.endsWith(".cs")) out.push(p);
  }
  return out;
}

function scan(root) {
  const systems = lateSystemsOf(fs.readFileSync(path.join(root, "Mod.cs"), "utf8"));
  const failures = [];
  const files = [];
  for (const file of walk(root, [])) {
    const text = fs.readFileSync(file, "utf8");
    const name = path.relative(root, file).replace(/\\/g, "/");
    files.push({ name, text });
    // 1. direct (kept from the first version: a late system's own files, by file name)
    const owner = path.basename(file).split(".")[0];
    if (!systems.has(owner)) continue;
    const stripped = strip(text).split(/\r?\n/);
    text.split(/\r?\n/).forEach((line, i) => {
      if (BANNED.test(stripped[i] || "")) failures.push(`direct: ${name}:${i + 1} (${systems.get(owner)}): ${line.trim()}`);
    });
  }
  // 2. reach
  const r = analyze(files, systems);
  for (const f of r.failures) failures.push(`reach: ${f}`);
  // 3. NAMEPHASE
  const modText = fs.readFileSync(path.join(root, "Mod.cs"), "utf8");
  const nameSystems = nonUiSystemsOf(modText);
  const n = analyze(files, nameSystems, NAME_RULE);
  for (const f of n.failures) failures.push(`namephase: ${f}`);
  return { systems, failures, stats: r, names: { systems: nameSystems.size, reaching: n.reaching } };
}

// ---------------------------------------------------------------------------------------------------------------- self-test

function selfTest() {
  const late = new Map([["HubSys", "UIUpdate"]]);
  const late2 = new Map([["HubSys", "UIUpdate"]]);
  const cases = [
    {
      name: "reach through another system's public method fails",
      expect: true, late,
      files: [
        { name: "HubSys.cs", text: `class HubSys { private LateSys m_Late; void OnUpdate() { Apply(); } void Apply() { LateSys s = m_Late; s.Ask("hub"); } }` },
        { name: "LateSys.cs", text: `partial class LateSys { internal void Ask(string w) { if (w != "x") Do(); } }` },
        { name: "LateSys.Part.cs", text: `partial class LateSys { private void Do() { EntityManager.AddComponent<Deleted>(e); } }` },
      ],
    },
    {
      name: "a flag applied by the PostTool system passes",
      expect: false, late,
      files: [
        { name: "HubSys.cs", text: `class HubSys { private LateSys m_Late; void Apply() { m_Late.Ask("hub"); } }` },
        { name: "LateSys.cs", text: `class LateSys { bool m_Asked; internal void Ask(string w) { m_Asked = true; } void OnUpdate() { if (m_Asked) Do(); } void Do() { EntityManager.AddComponent<Deleted>(e); } }` },
      ],
    },
    {
      name: "a call in a comment or a string passes",
      expect: false, late,
      files: [
        { name: "HubSys.cs", text: `class HubSys { private LateSys m_Late; void Apply() { // m_Late.Do();\n Log($"{(true ? "m_Late.Do(" : "x")} AddComponent<Deleted>"); /* m_Late.Do(); */ } }` },
        { name: "LateSys.cs", text: `class LateSys { internal void Do() { EntityManager.AddComponent<Deleted>(e); } }` },
      ],
    },
    {
      name: "a static call and an own-class call that delete fail",
      expect: true, late: late2,
      files: [
        { name: "HubSys.cs", text: `class HubSys { void Apply() => Helper.Kill(); }` },
        { name: "Helper.cs", text: `static class Helper { internal static void Kill() { em.AddComponent<Deleted>(x); } }` },
      ],
    },
    {
      name: "a null-conditional call (m_W?.Kill) fails",
      expect: true, late,
      files: [
        { name: "HubSys.cs", text: `class HubSys { private Worker m_W; void Apply() { m_W?.Kill(e); } }` },
        { name: "Worker.cs", text: `class Worker { internal void Kill(Entity e) { EntityManager.AddComponent<Deleted>(e); } }` },
      ],
    },
    {
      name: "an inline GetOrCreateSystemManaged<T>().Kill fails",
      expect: true, late,
      files: [
        { name: "HubSys.cs", text: `class HubSys { void Apply() { World.GetOrCreateSystemManaged<Worker>().Kill(e); } }` },
        { name: "Worker.cs", text: `class Worker { internal void Kill(Entity e) { EntityManager.AddComponent<Deleted>(e); } }` },
      ],
    },
    {
      name: "the non-generic AddComponent(e, default(Deleted)) fails",
      expect: true, late,
      files: [
        { name: "HubSys.cs", text: `class HubSys { private Worker m_W; void Apply() { m_W.Kill(e); } }` },
        { name: "Worker.cs", text: `class Worker { internal void Kill(Entity e) { m_Buffer.AddComponent(0, e, default(Deleted)); } }` },
      ],
    },
    {
      name: "AddComponent(e, ComponentType.ReadWrite<Deleted>()) fails, also direct",
      expect: true, late,
      files: [
        { name: "HubSys.cs", text: `class HubSys { void Apply() { EntityManager.AddComponent(e, ComponentType.ReadWrite<Deleted>()); } }` },
      ],
    },
    {
      name: "a query that names Deleted (None = ReadOnly<Deleted>) passes",
      expect: false, late,
      files: [
        { name: "HubSys.cs", text: `class HubSys { void Create() { q = GetEntityQuery(new EntityQueryDesc { None = new[] { ComponentType.ReadOnly<Deleted>() } }); EntityManager.AddComponent<Updated>(e); } }` },
      ],
    },
  ];
  // The phase list: a system registered in ModificationEnd, Modification5 or MainLoop is late (Mod.cs registrations parsed)
  for (const phase of ["ModificationEnd", "Modification5", "MainLoop"]) {
    const mod = `updateSystem.UpdateAt<HubSys>(SystemUpdatePhase.${phase});`;
    cases.push({
      name: `a system registered in ${phase} is late`,
      expect: true, late: lateSystemsOf(mod),
      files: [
        { name: "HubSys.cs", text: `class HubSys { private Worker m_W; void OnUpdate() { m_W.Kill(e); } }` },
        { name: "Worker.cs", text: `class Worker { internal void Kill(Entity e) { EntityManager.AddComponent<Deleted>(e); } }` },
      ],
    });
  }
  cases.push({
    name: "a system registered in Modification4 (before the area search) is not late",
    expect: false, late: lateSystemsOf(`updateSystem.UpdateAt<HubSys>(SystemUpdatePhase.Modification4);`),
    files: [
      { name: "HubSys.cs", text: `class HubSys { private Worker m_W; void OnUpdate() { m_W.Kill(e); } }` },
      { name: "Worker.cs", text: `class Worker { internal void Kill(Entity e) { EntityManager.AddComponent<Deleted>(e); } }` },
    ],
  });
  // NAMEPHASE cases (rule: NAME_RULE; systems from a Mod.cs text)
  const postTool = `updateSystem.UpdateBefore<TrailSys, Game.Objects.SubElementDeleteSystem>(SystemUpdatePhase.PostTool);
    updateSystem.UpdateBefore<ConvertSys, Game.Objects.SubElementDeleteSystem>(SystemUpdatePhase.PostTool);
    updateSystem.UpdateAt<NameSys>(SystemUpdatePhase.UIUpdate);`;
  const named = (name, expect, files, mod = postTool) => cases.push({ name: "NAMEPHASE: " + name, expect, rule: NAME_RULE, late: nonUiSystemsOf(mod), files });
  named("a PostTool system that renames in its request handler fails (TrailSystem before wave 1 round 5)", true, [
    { name: "TrailSys.cs", text: `class TrailSys { private NameSystem m_Names; void OnUpdate() { foreach (var r in m_Requests) Apply(r); }
      void Apply(Request r) { switch (r.Op) { case Op.Rename: m_Names.SetCustomName(r.Target, r.Text ?? string.Empty); break; } } }` },
  ]);
  named("a PostTool system that names through another system's method fails (T5 CreateConverted before the wave-2 fix)", true, [
    { name: "ConvertSys.cs", text: `class ConvertSys { private TrailSys m_Trails; void OnUpdate() { if (m_Apply) Apply(); } void Apply() { Entity e = m_Trails.CreateConverted(t, a, true); } }` },
    { name: "TrailSys.Convert.cs", text: `partial class TrailSys { internal Entity CreateConverted(T t, Entity s, bool first) { if (first && m_Names.TryGetCustomName(s, out string c)) m_Names.SetCustomName(e, c); return e; } }` },
  ]);
  named("a queued name written by a UIUpdate system passes (TrailNameSystem)", false, [
    { name: "TrailSys.cs", text: `partial class TrailSys { void OnUpdate() { Apply(); } void Apply() { QueueName(e, "x", "hub"); } void QueueName(Entity e, string n, string s) { m_Pending.Add(n); }
      internal void FlushPendingNames() { foreach (var n in m_Pending) m_Names.SetCustomName(n.Trail, n.Name); } }` },
    { name: "NameSys.cs", text: `class NameSys { private TrailSys m_Trails; void OnUpdate() { m_Trails.FlushPendingNames(); } }` },
  ]);
  named("a line with a reasoned // NAMEPHASE-OK: passes", false, [
    { name: "TrailSys.cs", text: `class TrailSys { void OnUpdate() { m_Names.SetCustomName(e, n); // NAMEPHASE-OK: runs only when the barrier is allowed (test)
    } }` },
  ]);
  named("a bare // NAMEPHASE-OK: without a reason fails", true, [
    { name: "TrailSys.cs", text: `class TrailSys { void OnUpdate() { m_Names.SetCustomName(e, n); // NAMEPHASE-OK:
    } }` },
  ]);
  named("RandomizeName from a ModificationEnd system fails", true, [
    { name: "TrailSys.cs", text: `class TrailSys { private Worker m_W; void OnUpdate() { m_W.Name(e); } }` },
    { name: "Worker.cs", text: `class Worker { internal void Name(Entity e) { m_NameSystem.RandomizeName(e); } }` },
  ], `updateSystem.UpdateAt<TrailSys>(SystemUpdatePhase.ModificationEnd);`);
  named("a name write in a comment or a string passes", false, [
    { name: "TrailSys.cs", text: `class TrailSys { void OnUpdate() { // m_Names.SetCustomName(e, n);
      Log("m_Names.SetCustomName(e, n)"); } }` },
  ]);
  named("a UIUpdate system that writes a name passes", false, [
    { name: "NameSys.cs", text: `class NameSys { void OnUpdate() { m_Names.SetCustomName(e, n); } }` },
  ]);
  let bad = 0;
  for (const c of cases) {
    const r = analyze(c.files, c.late, c.rule || DELETE_RULE);
    const failed = r.failures.length > 0;
    const ok = failed === c.expect;
    if (!ok) bad++;
    console.log(`  ${ok ? "ok  " : "FAIL"} ${c.name}${failed ? ": " + r.failures[0] : ""}`);
  }
  if (bad) { console.error(`check-ui-phase-deletes --self-test: FAIL (${bad} case(s))`); process.exit(1); }
  console.log(`check-ui-phase-deletes --self-test: PASS (${cases.length} cases)`);
}

// ---------------------------------------------------------------------------------------------------------------- main

module.exports = { strip, analyze, walk, graphOf, matchClose };   // check-barrier-phase.js and check-first-sync.js reuse the lexer, model and reach

if (require.main !== module) {
  // required as a library: no run
} else if (process.argv.includes("--self-test")) {
  selfTest();
} else {
  const arg = process.argv.find(a => a.startsWith("--root="));
  const root = arg ? path.resolve(arg.slice("--root=".length)) : path.join(__dirname, "..", "mod", "SkiResortMod");
  const r = scan(root);
  if (r.failures.length) {
    console.error("check-ui-phase-deletes: FAIL, a Deleted tag after ModificationSystem or a name write outside UIUpdate (NAMEPHASE):\n  " +
                  r.failures.join("\n  "));
    process.exit(1);
  }
  console.log(`check-ui-phase-deletes: PASS (${r.systems.size} late-phase systems; reach over ${r.stats.classes} classes, ` +
              `${r.stats.methods} methods, ${r.stats.reaching} reach a delete; NAMEPHASE: ${r.names.systems} systems outside UIUpdate, ` +
              `${r.names.reaching} methods reach a name write)`);
}
