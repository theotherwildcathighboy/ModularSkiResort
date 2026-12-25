#!/usr/bin/env node
// Gate SIMSYNC (PIPELINE "No new main-thread wait in a simulation system"): in a GameSimulation system's members, .Complete(),
// CompleteDependency*, an EntityManager call (RE_EM, through any alias: local, parameter, field of any partial file; not Has* / Exists), a
// SystemAPI read (SYSAPI_CALLS) and a non-Async query read (RE_QUERY) are sync points. A split receiver line is joined; nested types are
// scanned under their own names, a nested IJob* struct is not. Not flagged: our own components and prefab *Data (QUIET), but never in a
// structural change (STRUCT_CALLS: it completes every job); lifecycle and dump methods (EXEMPT_METHOD). A remaining line carries
// "perf-sync-ok: <reason>" (or "main-thread ok: <reason>") or its method sits in
// tools/sim-sync-allowlist.txt with an exact count. Limits: a call into another class is not followed unless the callee is a GameSimulation
// system; SystemAPI.Query<RefRO<T>> is always flagged. Usage: node tools/check-sim-sync.js [--list] [--self-test] (exit 1 on a problem)
'use strict';
const fs = require('fs');
const path = require('path');

const repo = path.join(__dirname, '..');
const modDir = path.join(repo, 'mod', 'SkiResortMod');

const EM_CALLS = 'GetComponentData|GetComponentDataRW|GetBuffer|TryGetComponent|TryGetBuffer|SetComponentData|SetBuffer|AddComponent\\w*|AddBuffer|' +
    'RemoveComponent|DestroyEntity|CreateEntity|Instantiate|GetSharedComponent\\w*|SetSharedComponent\\w*|GetComponentObject|SetComponentEnabled|' +
    'SetEnabled|GetAllEntities|IsComponentEnabled|SetSetting';   // IsComponentEnabled: taken as a wait for the type's writers (unverified)
const EM_NAMES = ['EntityManager', 'em', 'entityManager', 'm_EntityManager'];
// SystemAPI in a SystemBase: the source generator completes the dependency of T before the read or write. GetComponentLookup,
// GetBufferLookup, *TypeHandle and Has* / IsComponentEnabled / Exists are not listed (no wait, like Has* on the EntityManager).
const SYSAPI_CALLS = 'GetComponent(?:RO|RW)?|TryGetComponent|GetBuffer|TryGetBuffer|SetComponent|SetBuffer|SetComponentEnabled|GetAspect\\w*|' +
    'GetSingleton\\w*|TryGetSingleton\\w*|SetSingleton\\w*|Query';
const emRegex = (names) => new RegExp(`\\b(?:(?:${names.join('|')})\\s*\\.\\s*(?:${EM_CALLS})|SystemAPI\\s*\\.\\s*(?:${SYSAPI_CALLS}))\\b`);
// A receiver (or "SystemAPI") at the end of a line, maybe with its ".": the call goes on on the next line.
const tailRegex = (names) => new RegExp(`\\b(?:${names.join('|')}|SystemAPI)\\s*\\.?\\s*$`);
const RE_EM = emRegex(EM_NAMES);
// Query reads that are not Async (EntityQueryImpl, the game's Unity.Entities.dll). ToComponentDataArray<T> and GetSingletonBuffer<T>
// complete the jobs that write T. The entity list, the count and GetSingleton / GetSingletonEntity complete the jobs on the query's
// change-filter and enableable types only (SyncFilterTypes; enableable: PrefabData, Locked, CurrentVisit and a few citizen tags).
const RE_QUERY = /\.\s*(?:ToComponentDataArray|ToComponentDataList|ToEntityArray|ToEntityList|CalculateEntityCount|CalculateChunkCount|GetSingleton\w*|TryGetSingleton\w*|SetSingleton\w*|CopyFromComponentDataArray)\b/;
// A local, a parameter, a field or a property that holds the EntityManager: "var mgr = EntityManager;", "EntityManager mgr = World.EntityManager;",
// "(EntityManager mgr)", "private EntityManager m_Mgr;", "private readonly EntityManager m_Em = ...;", "EntityManager Mgr => ...".
const RE_ALIAS = /\bvar\s+(\w+)\s*=\s*(?:[\w.]+\.)?EntityManager\s*;|\bEntityManager\s+(\w+)\s*(?:[,);={]|=>)/g;
// A nested type head inside a system: its members run in the system's update code (a worker IJob* struct excepted, see methodOf).
const RE_TYPE_HEAD = new RegExp('^\\s*(?:\\[[^\\]]*\\]\\s*)*(?:(?:public|private|protected|internal|static|sealed|unsafe|new|partial|abstract|readonly|ref)\\s+)*' +
    '(?:class|struct|interface|record(?:\\s+(?:class|struct))?)\\s+(\\w+)');
const RE_COMPLETE = /\.\s*Complete\s*\(\s*\)/;
// An EntityManager structural change: EntityDataAccess.BeforeStructuralChange -> CompleteAllJobsAndInvalidateArrays (the game's
// Unity.Entities.dll, 1.7.0f1). It waits for every job of the city, so our own types and prefab *Data types are no exception.
const STRUCT_CALLS = 'AddComponent\\w*|AddBuffer|RemoveComponent|DestroyEntity|CreateEntity|Instantiate|SetSharedComponent\\w*|AddSharedComponent\\w*|SetArchetype|SetSetting';   // SetSetting: SkiEntityExtensions, the first one adds a buffer
const structRegex = (names) => new RegExp(`\\b(?:${names.join('|')})\\s*\\.\\s*(?:${STRUCT_CALLS})\\s*[<(]`);
// CompleteDependency*, EntityManager.CompleteAllTrackedJobs, JobHandle.CompleteAll and an EntityCommandBuffer played back on the main
// thread (Playback(EntityManager): structural, it completes every job) wait whatever the type
const RE_COMPLETE_DEP = /\bCompleteDependency\w*\s*[<(]|\bCompleteAll\w*\s*\(|\.\s*Playback\s*\(/;
const RE_ALLOW = /(?:perf-sync-ok|main-thread ok):\s*(\S+\s+\S+\s+\S+.*)$/;
// Prefab-side types: vanilla writes them when prefabs initialize, not in the simulation, so a read waits for nothing. By the name
// convention (*Data, the prefab buffers); a vanilla job that writes one of them in the simulation would be a gap of this rule.
const QUIET = /^(?:\w+Data|Effect|SubMesh|SubObject|ServiceUpgradeBuilding|BuildingUpgradeElement|UpdateFrame|PrefabData)$/;
const EXEMPT_METHOD = /^(OnCreate|OnDestroy|OnGameLoadingComplete|OnGamePreload|OnGameLoaded|OnStartRunning|OnStopRunning|OnCreateForCompiler|Dump\w*|Dev\w*|\w*Dump|\w*DevRead)$/;
const RE_MEMBER_MODS = '^\\s*(?:\\[[^\\]]*\\]\\s*)*(?:(?:public|private|protected|internal|static|override|virtual|sealed|unsafe|new|async|extern|partial|abstract|readonly)\\s+)+';
const RE_METHOD_HEAD = new RegExp(RE_MEMBER_MODS + '[\\w<>\\[\\],.?\\s]+?\\b(\\w+)\\s*(?:<[^>]*>)?\\s*\\(');
// A property or indexer head: a type and a name, then "{", "=>" or the end of the line. Never a type declaration or a field.
// An indexer head: "internal T this[Entity e]". Its member name is "this".
const RE_INDEXER_HEAD = new RegExp(RE_MEMBER_MODS + '[\\w<>\\[\\],.?\\s]+?\\b(this)\\s*\\[');
const RE_PROPERTY_HEAD = new RegExp('^(?!.*\\b(?:class|struct|enum|interface|record|delegate|event|const)\\b)' + RE_MEMBER_MODS.slice(1) +
    '[\\w<>\\[\\],.?\\s]+?\\b(\\w+)\\s*(?:\\{.*|=>.*)?$');

function walk(dir) {
    return fs.readdirSync(dir, { withFileTypes: true }).flatMap((e) =>
        e.isDirectory() ? walk(path.join(dir, e.name)) : e.name.endsWith('.cs') ? [path.join(dir, e.name)] : []);
}

/** The classes Mod.cs registers in SystemUpdatePhase.GameSimulation. */
function simSystems(modCs) {
    const re = /updateSystem\s*\.\s*Update(?:At|After|Before)\s*<\s*([\w.]+)(?:\s*,\s*[\w.]+)?\s*>\s*\(\s*SystemUpdatePhase\.(\w+)/g;
    const out = new Set();
    let m;
    while ((m = re.exec(modCs)) !== null) {
        if (m[2] === 'GameSimulation')
            out.add(m[1].split('.').pop());
    }
    return out;
}

/** The mod's own component types (only our jobs write them). */
function ownTypes(files) {
    const out = new Set();
    const re = /\bstruct\s+(\w+)\s*:\s*[^{]*\b(?:IComponentData|IBufferElementData)\b/g;
    for (const f of files) {
        const text = fs.readFileSync(f, 'utf8');
        let m;
        while ((m = re.exec(text)) !== null)
            out.add(m[1]);
    }
    return out;
}

/** Line ranges [start, end] (0-based, inclusive) of each class body named in `names`, per file. */
function classRanges(lines, names) {
    const out = [];
    for (let i = 0; i < lines.length; i++) {
        const m = /\b(?:partial\s+)?class\s+(\w+)\b/.exec(lines[i].replace(/\/\/.*$/, ''));
        if (!m || !names.has(m[1]))
            continue;
        let depth = 0, started = false;
        for (let j = i; j < lines.length; j++) {
            const code = stripStrings(lines[j]).replace(/\/\/.*$/, '');
            for (const ch of code) {
                if (ch === '{') { depth++; started = true; }
                else if (ch === '}') depth--;
            }
            if (started && depth === 0) {
                out.push([i, j, m[1]]);
                i = j;
                break;
            }
        }
    }
    return out;
}

function stripStrings(line) {
    return line.replace(/@?\$?"(?:[^"\\]|\\.)*"/g, '""').replace(/'(?:[^'\\]|\\.)'/g, "''");
}

/**
 * The name of the member (method, property accessor, => member) that holds each line, null outside one, by brace depth in the class.
 * A type nested in the class (class, struct, record, interface) opens a new member level: its members are found the same way, under their
 * own name. A nested IJob* struct runs on a worker, so its members (and anything nested in it) stay null.
 */
function methodOf(lines, start, end) {
    const owner = new Array(lines.length).fill(null);
    let depth = 0, current = null, currentDepth = -1, pending = null, arrow = null, pendingType = null;
    const types = [{ body: 1, job: false }];   // the type bodies we are in: the system class, then nested types
    for (let i = start; i <= end; i++) {
        const code = stripStrings(lines[i]).replace(/\/\/.*$/, '');
        if (arrow !== null) {
            owner[i] = arrow;   // the body of a multi-line => member runs to its ";"
            if (/;\s*$/.test(code))
                arrow = null;
            continue;
        }
        const top = types[types.length - 1];
        if (pendingType !== null) {
            if (/\bIJob\w*/.test(code))
                pendingType.job = true;   // a base list over several lines
        } else if (current === null && depth === top.body && i > start) {
            const t = RE_TYPE_HEAD.exec(code);
            if (t) {
                pendingType = { job: top.job || /\bIJob\w*/.test(code) };
                pending = null;
            } else if (!top.job) {
                const h = RE_INDEXER_HEAD.exec(code) || RE_METHOD_HEAD.exec(code) || RE_PROPERTY_HEAD.exec(code);
                if (h)
                    pending = h[1];
            }
        }
        for (const ch of code) {
            if (ch === '{') {
                depth++;
                if (pendingType !== null && current === null) {
                    types.push({ body: depth, job: pendingType.job });
                    pendingType = null;
                } else if (pending !== null && current === null) {
                    current = pending;
                    currentDepth = depth;
                    pending = null;
                }
            } else if (ch === '}') {
                if (current !== null && depth === currentDepth) {
                    owner[i] = current;
                    current = null;
                } else if (current === null && types.length > 1 && depth === types[types.length - 1].body) {
                    types.pop();   // the end of a nested type
                }
                depth--;
            }
        }
        if (current !== null)
            owner[i] = current;
        if (pendingType !== null && /;\s*$/.test(code))
            pendingType = null;   // a body-less type declaration ("record R(int A);")
        if (pending !== null && /;\s*$/.test(code) && current === null && !/=>/.test(code))
            pending = null;   // an abstract / expression-free declaration, or a field initializer
        if (pending !== null && /=>/.test(code) && current === null) {
            owner[i] = pending;   // an expression-bodied member; a body without its ";" on this line goes on over the next lines
            if (!/;\s*$/.test(code))
                arrow = pending;
            pending = null;
        }
    }
    return owner;
}

/** The component type a call names: its generic argument, else its out variable's type, else a new value's type (null when none). */
function typeOf(code, reEm) {
    const at = code.search(reEm);
    if (at < 0) {
        const q = RE_QUERY.exec(code);   // a query read: its generic argument or out type (none on an entity list or a count)
        const rest = q ? code.slice(q.index) : '';
        const g = /^\.\s*\w+\s*<\s*(?:[\w.]+\.)?(\w+)\s*>/.exec(rest) || /^\.\s*\w+\s*\(\s*out\s+(?:[\w.]+\.)?(\w+)/.exec(rest);
        return g ? g[1] : null;
    }
    const rest = code.slice(at);
    const g = /^[\w.\s]*?\.\s*\w+\s*<\s*(?:[\w.]+\.)?(\w+)\s*>/.exec(rest);
    if (g)
        return g[1];
    const o = /\bout\s+(?:DynamicBuffer\s*<\s*)?(?:[\w.]+\.)?(\w+)/.exec(rest);
    if (o)
        return o[1];
    const n = /\bnew\s+(?:[\w.]+\.)?(\w+)\s*[{(]/.exec(rest);
    return n ? n[1] : null;
}

/** True when the call touches a type no city job writes: one of ours (only our jobs write it) or a quiet prefab type. */
function quietCall(code, own, reEm, reStruct) {
    if (reStruct && reStruct.test(code))
        return false;   // a structural change completes every job of the city, whatever its type
    const type = typeOf(code, reEm);
    if (type !== null)
        return own.has(type) || QUIET.test(type);
    // no type on the line (SetComponentData(e, value)): one of ours named on it counts
    for (const w of code.match(/\b[A-Z]\w+/g) || [])
        if (own.has(w))
            return true;
    return false;
}

/** The EntityManager aliases a file declares: locals, parameters, fields and properties of type EntityManager. */
function aliasesOf(fileText) {
    const names = new Set();
    const code = fileText.split(/\r?\n/).map((l) => stripStrings(l).replace(/\/\/.*$/, '')).join('\n');
    for (const a of code.matchAll(RE_ALIAS))
        names.add(a[1] || a[2]);
    return names;
}

/** The classes a file declares (partial parts included). */
function classesOf(fileText) {
    const code = fileText.split(/\r?\n/).map((l) => stripStrings(l).replace(/\/\/.*$/, '')).join('\n');
    return [...code.matchAll(/\bclass\s+(\w+)/g)].map((m) => m[1]);
}

/** Class name -> the EntityManager aliases declared in any file of that class, so a field of a partial class counts in all its files. */
function classAliasMap(texts) {
    const out = new Map();
    for (const text of texts) {
        const names = aliasesOf(text);
        for (const c of classesOf(text)) {
            if (!out.has(c))
                out.set(c, new Set());
            for (const n of names)
                out.get(c).add(n);
        }
    }
    return out;
}

/** The EntityManager receivers of a file: the usual names, its own aliases and the aliases of its classes in their other files. */
function receiversOf(fileText, aliasMap) {
    const names = new Set([...EM_NAMES, ...aliasesOf(fileText)]);
    for (const c of classesOf(fileText))
        for (const n of (aliasMap && aliasMap.get(c)) || [])
            names.add(n);
    return [...names];
}

function scan(fileText, simClasses, own, aliasMap) {
    const lines = fileText.split(/\r?\n/);
    const receivers = receiversOf(fileText, aliasMap);
    const reEm = emRegex(receivers);
    const reTail = tailRegex(receivers);
    const reStruct = structRegex(receivers);
    const codes = lines.map((l) => stripStrings(l).replace(/\/\/.*$/, ''));
    const hits = [];
    for (const [start, end] of classRanges(lines, simClasses)) {
        const owner = methodOf(lines, start, end);
        for (let i = start; i <= end; i++) {
            let raw = lines[i];
            let code = codes[i];
            let allowRaw = raw;
            // "EntityManager" (or "SystemAPI.") at the end of the line, ".GetComponentData<T>(e)" on the next: match them as one line
            if (i < end && reTail.test(code) && (/^\s*\./.test(codes[i + 1]) || /\.\s*$/.test(code)) && /\S/.test(codes[i + 1])) {
                code = code.replace(/\s+$/, '') + ' ' + codes[i + 1].trim();
                raw = raw.trim() + ' ' + lines[i + 1].trim();
                allowRaw = lines[i + 1];   // the marker sits at the end of the call, on the next line
                if (RE_ALLOW.test(lines[i]))
                    allowRaw = lines[i];
            }
            const call = reEm.test(code) || RE_QUERY.test(code);
            const complete = RE_COMPLETE.test(code) || RE_COMPLETE_DEP.test(code);
            if (!call && !complete)
                continue;
            if (owner[i] === null || EXEMPT_METHOD.test(owner[i]))
                continue;
            if (call && !complete && quietCall(code, own, reEm, reStruct))
                continue;
            const allow = RE_ALLOW.exec(allowRaw);
            hits.push({ line: i + 1, method: owner[i], text: raw.trim(), allowed: !!allow, reason: allow ? allow[1].trim() : null });
        }
    }
    return hits;
}

function selfTest() {
    const own = new Set(['SkiTrail']);
    const sim = new Set(['A']);
    const src = [
        'public sealed partial class A : GameSystemBase',
        '{',
        '    protected override void OnCreate()',
        '    {',
        '        var t = EntityManager.GetComponentData<Transform>(e);',
        '    }',
        '    private void Pass()',
        '    {',
        '        var t = EntityManager.GetComponentData<Transform>(e);',
        '        var s = EntityManager.GetComponentData<SkiTrail>(e);',
        '        bool h = EntityManager.HasComponent<Transform>(e);',
        '        m_Job.Complete();',
        '        m_Query.CompleteDependency();',
        '        EntityManager.TryGetComponent(e, out Building b);   // perf-sync-ok: once per load, a prefab entity',
        '        EntityManager.TryGetComponent(e, out Building c);   // perf-sync-ok: short',
        '        // EntityManager.GetComponentData<Transform>(e) in a comment',
        '        string x = "EntityManager.GetBuffer<Y>(e)";',
        '    }',
        '    internal string DumpState() { return EntityManager.GetComponentData<Transform>(e).ToString(); }',
        // the forms a review planted in a scratch copy, which the first version of this gate missed
        '    private Transform Getter',
        '    {',
        '        get { return EntityManager.GetComponentData<Transform>(m_E); }',
        '    }',
        '    private Transform Arrow(Entity e) =>',
        '        EntityManager.GetComponentData<Transform>(e);',
        '    private void Queries()',
        '    {',
        '        var a = m_Query.ToComponentDataArray<Transform>(Allocator.Temp);',
        '        var b = m_Query.ToComponentDataArrayAsync<Transform>(Allocator.TempJob, out JobHandle h);',
        '        var c = m_Query.GetSingleton<TimeSettingsData>();',
        '        var d = m_Query.GetSingleton<Building>();',
        '        int n = m_Query.CalculateEntityCount();',
        '        var mgr = EntityManager;',
        '        var t = mgr.GetComponentData<Transform>(e);',
        '        var s = mgr.GetComponentData<SkiTrail>(e);',
        '    }',
        '    internal bool Ready { get; private set; }',
        '    private int m_Field = 3;',
        '    private int Expr => EntityManager.GetComponentData<Building>(e).m_X;',
        '    private void Quiet() { bool ok = m_Query.TryGetSingleton(out TimeData td); }',
        // the forms review nit V1 named (field alias, split receiver, SystemAPI), and members of a nested type
        '    private EntityManager m_Mgr;',
        '    private void FieldAlias()',
        '    {',
        '        var t = m_Mgr.GetComponentData<Transform>(e);',
        '        var s = m_Mgr.GetComponentData<SkiTrail>(e);',
        '        var u = EntityManager',
        '            .GetComponentData<Transform>(e);',
        '        var w = World.EntityManager.',
        '            GetBuffer<SkiTrail>(e);',
        '        var v = EntityManager',
        '            .GetComponentData<Transform>(e);   // perf-sync-ok: once per tool click',
        '        var p = SystemAPI.GetComponent<Transform>(e);',
        '        SystemAPI.SetComponent(e, new Building());',
        '        var q = SystemAPI.GetSingleton<TimeData>();',
        '        var r = SystemAPI.GetBuffer<SkiTrail>(e);',
        '        var lk = SystemAPI.GetComponentLookup<Transform>(true);',
        '        bool hc = SystemAPI.HasComponent<Transform>(e);',
        '    }',
        '    private sealed class Nested',
        '    {',
        '        private int m_N;',
        '        internal void Inner(EntityManager mgr2)',
        '        {',
        '            mgr2.AddComponent<Transform>(e);',
        '        }',
        '        internal int Prop => EntityManager.GetComponentData<Building>(e).m_X;',
        '    }',
        '    private struct Job : IJobChunk',
        '    {',
        '        public void Execute() { m_Handle.Complete(); }',
        '    }',
        '    private void After() { EntityManager.SetComponentData(e, new Transform()); }',
        // the forms the second review planted: whole-world waits, playback, enable bits, a non-Async copy into a query, indexers
        '    private void Waits()',
        '    {',
        '        EntityManager.CompleteAllTrackedJobs();',
        '        JobHandle.CompleteAll(ref m_A, ref m_B);',
        '        m_Ecb.Playback(EntityManager);',
        '        EntityManager.SetEnabled(e, false);',
        '        using var all = EntityManager.GetAllEntities(Allocator.Temp);',
        '        m_Query.CopyFromComponentDataArray(values);',
        '        m_Query.CopyFromComponentDataArrayAsync(values, out JobHandle h2);',
        '        bool en = EntityManager.IsComponentEnabled<Transform>(e);',
        '        bool en2 = EntityManager.IsComponentEnabled<SkiTrail>(e);',
        '    }',
        '    internal Transform this[Entity e] => EntityManager.GetComponentData<Transform>(e);',
        '    internal Building this[int i]',
        '    {',
        '        get { return EntityManager.GetComponentData<Building>(m_List[i]); }',
        '    }',
        // a structural change counts whatever its type (our own included); a command buffer's does not
        '    private void Structural()',
        '    {',
        '        EntityManager.AddComponent<SkiTrail>(e);',
        '        EntityManager.RemoveComponent<SkiTrail>(e);',
        '        m_Ecb.AddComponent<SkiTrail>(e);',
        '        var c = commands.CreateEntity(EntityManager.GetComponentData<SkiTrail>(p).m_A);',
        '        EntityManager.AddComponentData(e, new SkiTrail());',
        '    }',
        '}',
        'public sealed partial class B : GameSystemBase',
        '{',
        '    private void Pass() { EntityManager.GetComponentData<Transform>(e); }',
        '}',
    ].join('\n');
    // another partial file of A: the field alias m_Mgr declared in the first file counts here too
    const src2 = [
        'public sealed partial class A',
        '{',
        '    private void Other() { m_Mgr.GetComponentData<Transform>(e); }',
        '    private void OtherQuiet() { m_Mgr.GetComponentData<SkiTrail>(e); }',
        '}',
    ].join('\n');
    const aliasMap = classAliasMap([src, src2]);
    const hits = scan(src, sim, own, aliasMap);
    const bad = hits.filter((h) => !h.allowed).map((h) => h.line);
    const hits2 = scan(src2, sim, own, aliasMap);
    // 9 Get, 12 Complete, 13 CompleteDependency, 15 short reason, 22 getter, 25 => body, 28 ToComponentDataArray, 31 GetSingleton of a
    // city type, 32 CalculateEntityCount, 34 alias read, 39 one-line => member. Not: 29 Async, 30 and 40 a *Data singleton, 35 an own type.
    // V1 and nested: 44 field alias, 46 split receiver (reported at its first line), 52 SystemAPI.GetComponent, 53 SystemAPI.SetComponent,
    // 64 nested method (Inner), 66 nested => member (Prop), 72 a method after the nested types (After). Not: 45 own type through the field
    // alias, 48 split receiver of an own type, 50 split receiver allowed on its second line, 54 SystemAPI *Data singleton, 55 SystemAPI
    // own buffer, 56 a lookup, 57 Has, 70 a worker IJob struct. Second file: 3 the field alias of the partial class, not 4 (own type).
    // Second review: 75 CompleteAllTrackedJobs, 76 JobHandle.CompleteAll, 77 Playback, 78 SetEnabled, 79 GetAllEntities, 80 a non-Async
    // CopyFromComponentDataArray, 82 IsComponentEnabled, 85 a one-line indexer, 88 an indexer getter. Not: 81 Async, 83 own type.
    // Structural: 92, 93, 96 structural changes of an own type. Not: 94 a command buffer, 95 an own-type read inside a command buffer's create.
    const want = [9, 12, 13, 15, 22, 25, 28, 31, 32, 34, 39, 44, 46, 52, 53, 64, 66, 72, 75, 76, 77, 78, 79, 80, 82, 85, 88, 92, 93, 96];
    const wantMethods = { 46: 'FieldAlias', 64: 'Inner', 66: 'Prop', 72: 'After', 75: 'Waits', 85: 'this', 88: 'this' };
    const methodsOk = Object.entries(wantMethods).every(([l, m]) => hits.some((h) => h.line === +l && h.method === m));
    const ok2 = JSON.stringify(hits2.map((h) => [h.line, h.method])) === JSON.stringify([[3, 'Other']]);
    const ok = JSON.stringify(bad) === JSON.stringify(want) && hits.filter((h) => h.allowed).length === 2 && methodsOk && ok2;
    console.log(ok ? `self-test OK (${want.length} unexplained + 1 in a second partial file, 2 allowed: lifecycle / own type / Has / comments / ` +
        'strings / dump / Async / *Data singleton / lookup / worker job / other class skipped; getter, => body, query reads, local and ' +
        'field aliases, split receiver, SystemAPI, nested members, whole-world waits, playback, enable bits, indexers and own-type structural changes caught)'
        : `self-test FAIL: unexplained lines ${JSON.stringify(bad)}, expected ${JSON.stringify(want)}; ` +
          `allowed ${hits.filter((h) => h.allowed).map((h) => h.line)}; nested methods ${methodsOk ? 'OK' : 'WRONG ' +
          JSON.stringify(hits.map((h) => [h.line, h.method]))}; second file ${JSON.stringify(hits2.map((h) => [h.line, h.method]))}`);
    return ok;
}

/** tools/sim-sync-allowlist.txt: "<file> <method> <count> | <reason>" -> Map("file method" -> {count, reason}). */
function readAllowlist(file, problems) {
    const out = new Map();
    if (!fs.existsSync(file))
        return out;
    fs.readFileSync(file, 'utf8').split(/\r?\n/).forEach((line, i) => {
        if (/^\s*(#|$)/.test(line))
            return;
        const m = /^(\S+)\s+(\w+)\s+(\d+)\s*\|\s*(\S+\s+\S+\s+\S+.*)$/.exec(line);
        if (!m) {
            problems.push(`FAIL  tools/sim-sync-allowlist.txt:${i + 1}: not "<file> <method> <count> | <reason of 3 words or more>": ${line.trim()}`);
            return;
        }
        out.set(m[1] + ' ' + m[2], { count: +m[3], reason: m[4], line: i + 1 });
    });
    return out;
}

function main() {
    if (process.argv.includes('--self-test'))
        process.exit(selfTest() ? 0 : 1);
    const files = walk(modDir);
    const sim = simSystems(fs.readFileSync(path.join(modDir, 'Mod.cs'), 'utf8'));
    const own = ownTypes(files);
    let unexplained = 0, allowed = 0, listed = 0;
    const list = process.argv.includes('--list');
    const problems = [];
    const allow = readAllowlist(path.join(__dirname, 'sim-sync-allowlist.txt'), problems);
    const byMethod = new Map();   // "file method" -> unexplained hits
    const texts = new Map(files.map((f) => [f, fs.readFileSync(f, 'utf8')]));
    const aliasMap = classAliasMap(texts.values());
    for (const f of files) {
        const text = texts.get(f);
        if (!/\bclass\s+\w+/.test(text))
            continue;
        for (const h of scan(text, sim, own, aliasMap)) {
            const where = `${path.relative(repo, f).replace(/\\/g, '/')}:${h.line} (${h.method})`;
            if (h.allowed) {
                allowed++;
                if (list)
                    console.log(`ALLOW ${where}: ${h.reason}`);
                continue;
            }
            const key = path.relative(path.join(modDir, 'Systems'), f).replace(/\\/g, '/') + ' ' + h.method;
            if (!byMethod.has(key))
                byMethod.set(key, []);
            byMethod.get(key).push({ where, text: h.text });
        }
    }
    for (const [key, hits] of byMethod) {
        const entry = allow.get(key);
        if (entry && entry.count === hits.length) {
            listed += hits.length;
            if (list)
                console.log(`LIST  ${key} ${hits.length}: ${entry.reason}`);
            continue;
        }
        if (entry && hits.length < entry.count) {
            problems.push(`FAIL  tools/sim-sync-allowlist.txt:${entry.line}: ${key} lists ${entry.count}, the code has ${hits.length}: lower the count`);
            listed += hits.length;
            continue;
        }
        for (const hit of entry ? hits.slice(0) : hits) {
            unexplained++;
            problems.push(`FAIL  ${hit.where}: ${hit.text}  -> move it into a job / a read-only lookup / an EndFrameBarrier buffer, or add "perf-sync-ok: <reason>"` +
                (entry ? ` (the allowlist holds ${entry.count} for this method, the code has ${hits.length})` : ''));
        }
    }
    for (const [key, entry] of allow)
        if (!byMethod.has(key))
            problems.push(`FAIL  tools/sim-sync-allowlist.txt:${entry.line}: ${key} has no sync point left: drop the line`);
    for (const p of problems)
        console.log(p);
    console.log(`${sim.size} GameSimulation system(s), ${own.size} own component type(s): ${unexplained} unexplained sync point(s), ` +
        `${allowed} allowed on the line, ${listed} in ${allow.size} allowlisted method(s)`);
    process.exit(problems.length > 0 ? 1 : 0);
}

if (require.main === module)
    main();

module.exports = { walk, ownTypes, classRanges, classesOf, stripStrings, methodOf, classAliasMap, receiversOf, structRegex, tailRegex, RE_ALLOW,
    EXEMPT_METHOD };
