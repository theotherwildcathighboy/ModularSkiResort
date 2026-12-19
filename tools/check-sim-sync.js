#!/usr/bin/env node
// Gate SIMSYNC (PIPELINE "No new main-thread wait in a simulation system"): in the methods, accessors and => members of a GameSimulation
// system, .Complete(), CompleteDependency*, an EntityManager call (RE_EM, also through a local alias; not Has* / Exists) and a non-Async
// query read (RE_QUERY: ToComponentDataArray, ToEntityArray, CalculateEntityCount, GetSingleton*) is a sync point. Not flagged: our own
// components, prefab *Data types (QUIET), lifecycle and dump methods (EXEMPT_METHOD). A remaining line carries "perf-sync-ok: <reason>"
// (or "main-thread ok: <reason>", 3 words or more), or its method sits in tools/sim-sync-allowlist.txt with an exact count. Known limit:
// a call into another class (SkiRunOwnershipSystem.CopyGates from a charge system) is not followed; the callee is scanned only when it is
// itself a GameSimulation system. Usage: node tools/check-sim-sync.js [--list] [--self-test] (exit 1 + one line per problem)
'use strict';
const fs = require('fs');
const path = require('path');

const repo = path.join(__dirname, '..');
const modDir = path.join(repo, 'mod', 'SkiResortMod');

const EM_CALLS = 'GetComponentData|GetComponentDataRW|GetBuffer|TryGetComponent|TryGetBuffer|SetComponentData|SetBuffer|AddComponent\\w*|AddBuffer|' +
    'RemoveComponent|DestroyEntity|CreateEntity|Instantiate|GetSharedComponent\\w*|SetSharedComponent\\w*|GetComponentObject|SetComponentEnabled';
const EM_NAMES = ['EntityManager', 'em', 'entityManager', 'm_EntityManager'];
const emRegex = (names) => new RegExp(`\\b(?:${names.join('|')})\\s*\\.\\s*(?:${EM_CALLS})\\b`);
const RE_EM = emRegex(EM_NAMES);
// Query reads that are not Async (EntityQueryImpl, the game's Unity.Entities.dll). ToComponentDataArray<T> and GetSingletonBuffer<T>
// complete the jobs that write T. The entity list, the count and GetSingleton / GetSingletonEntity complete the jobs on the query's
// change-filter and enableable types only (SyncFilterTypes; enableable: PrefabData, Locked, CurrentVisit and a few citizen tags).
const RE_QUERY = /\.\s*(?:ToComponentDataArray|ToComponentDataList|ToEntityArray|ToEntityList|CalculateEntityCount|CalculateChunkCount|GetSingleton\w*|TryGetSingleton\w*|SetSingleton\w*)\b/;
// A local or a parameter that holds the EntityManager: "var mgr = EntityManager;", "EntityManager mgr = World.EntityManager;", "(EntityManager mgr)".
const RE_ALIAS = /\b(?:var|EntityManager)\s+(\w+)\s*=\s*(?:[\w.]+\.)?EntityManager\s*;|\bEntityManager\s+(\w+)\s*[,)]/g;
const RE_COMPLETE = /\.\s*Complete\s*\(\s*\)/;
const RE_COMPLETE_DEP = /\bCompleteDependency\w*\s*[<(]/;
const RE_ALLOW = /(?:perf-sync-ok|main-thread ok):\s*(\S+\s+\S+\s+\S+.*)$/;
// Prefab-side types: vanilla writes them when prefabs initialize, not in the simulation, so a read waits for nothing. By the name
// convention (*Data, the prefab buffers); a vanilla job that writes one of them in the simulation would be a gap of this rule.
const QUIET = /^(?:\w+Data|Effect|SubMesh|SubObject|ServiceUpgradeBuilding|BuildingUpgradeElement|UpdateFrame|PrefabData)$/;
const EXEMPT_METHOD = /^(OnCreate|OnDestroy|OnGameLoadingComplete|OnGamePreload|OnGameLoaded|OnStartRunning|OnStopRunning|OnCreateForCompiler|Dump\w*|Dev\w*|\w*Dump|\w*DevRead)$/;
const RE_MEMBER_MODS = '^\\s*(?:\\[[^\\]]*\\]\\s*)*(?:(?:public|private|protected|internal|static|override|virtual|sealed|unsafe|new|async|extern|partial|abstract|readonly)\\s+)+';
const RE_METHOD_HEAD = new RegExp(RE_MEMBER_MODS + '[\\w<>\\[\\],.?\\s]+?\\b(\\w+)\\s*(?:<[^>]*>)?\\s*\\(');
// A property or indexer head: a type and a name, then "{", "=>" or the end of the line. Never a type declaration or a field.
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

/** The name of the member (method, property accessor, => member) that holds each line, null outside one, by brace depth in the class. */
function methodOf(lines, start, end) {
    const owner = new Array(lines.length).fill(null);
    let depth = 0, current = null, currentDepth = -1, pending = null, arrow = null;
    for (let i = start; i <= end; i++) {
        const code = stripStrings(lines[i]).replace(/\/\/.*$/, '');
        if (arrow !== null) {
            owner[i] = arrow;   // the body of a multi-line => member runs to its ";"
            if (/;\s*$/.test(code))
                arrow = null;
            continue;
        }
        if (current === null && depth === 1) {
            const h = RE_METHOD_HEAD.exec(code) || RE_PROPERTY_HEAD.exec(code);
            if (h)
                pending = h[1];
        }
        for (const ch of code) {
            if (ch === '{') {
                depth++;
                if (pending !== null && current === null) {
                    current = pending;
                    currentDepth = depth;
                    pending = null;
                }
            } else if (ch === '}') {
                if (current !== null && depth === currentDepth) {
                    owner[i] = current;
                    current = null;
                }
                depth--;
            }
        }
        if (current !== null)
            owner[i] = current;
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
function quietCall(code, own, reEm) {
    const type = typeOf(code, reEm);
    if (type !== null)
        return own.has(type) || QUIET.test(type);
    // no type on the line (SetComponentData(e, value)): one of ours named on it counts
    for (const w of code.match(/\b[A-Z]\w+/g) || [])
        if (own.has(w))
            return true;
    return false;
}

/** The EntityManager receivers of a file: the usual names plus its local aliases and EntityManager parameters. */
function emOf(fileText) {
    const names = new Set(EM_NAMES);
    const code = fileText.split(/\r?\n/).map((l) => stripStrings(l).replace(/\/\/.*$/, '')).join('\n');
    for (const a of code.matchAll(RE_ALIAS))
        names.add(a[1] || a[2]);
    return emRegex([...names]);
}

function scan(fileText, simClasses, own) {
    const lines = fileText.split(/\r?\n/);
    const reEm = emOf(fileText);
    const hits = [];
    for (const [start, end] of classRanges(lines, simClasses)) {
        const owner = methodOf(lines, start, end);
        for (let i = start; i <= end; i++) {
            const raw = lines[i];
            const code = stripStrings(raw).replace(/\/\/.*$/, '');
            const call = reEm.test(code) || RE_QUERY.test(code);
            const complete = RE_COMPLETE.test(code) || RE_COMPLETE_DEP.test(code);
            if (!call && !complete)
                continue;
            if (owner[i] === null || EXEMPT_METHOD.test(owner[i]))
                continue;
            if (call && !complete && quietCall(code, own, reEm))
                continue;
            const allow = RE_ALLOW.exec(raw);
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
        '}',
        'public sealed partial class B : GameSystemBase',
        '{',
        '    private void Pass() { EntityManager.GetComponentData<Transform>(e); }',
        '}',
    ].join('\n');
    const hits = scan(src, sim, own);
    const bad = hits.filter((h) => !h.allowed).map((h) => h.line);
    // 9 Get, 12 Complete, 13 CompleteDependency, 15 short reason, 22 getter, 25 => body, 28 ToComponentDataArray, 31 GetSingleton of a
    // city type, 32 CalculateEntityCount, 34 alias read, 39 one-line => member. Not: 29 Async, 30 and 40 a *Data singleton, 35 an own type.
    const want = [9, 12, 13, 15, 22, 25, 28, 31, 32, 34, 39];
    const ok = JSON.stringify(bad) === JSON.stringify(want) && hits.filter((h) => h.allowed).length === 1;
    console.log(ok ? `self-test OK (${want.length} unexplained, 1 allowed: lifecycle / own type / Has / comments / strings / dump / Async / ` +
        '*Data singleton / other class skipped; getter, => body, query reads and the alias caught)'
        : `self-test FAIL: unexplained lines ${JSON.stringify(bad)}, expected ${JSON.stringify(want)}`);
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
    for (const f of files) {
        const text = fs.readFileSync(f, 'utf8');
        if (!/\bclass\s+\w+/.test(text))
            continue;
        for (const h of scan(text, sim, own)) {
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

main();
