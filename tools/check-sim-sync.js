#!/usr/bin/env node
// Gate SIMSYNC (r238, PIPELINE "Sync points in the simulation"). A system of ours that runs in the GameSimulation phase must not make
// the main thread wait for the city's jobs. In such a system's update code, each of these is a sync point:
//   - JobHandle.Complete() / x.Complete()
//   - CompleteDependency(), CompleteDependencyBeforeRO<T>() / ...RW<T>()
//   - an EntityManager read, write or structural change: GetComponentData, GetBuffer, TryGetComponent, TryGetBuffer, SetComponentData,
//     SetBuffer, AddComponent*, RemoveComponent, DestroyEntity, CreateEntity, Instantiate, Get/SetSharedComponent*, GetComponentObject
//     (HasComponent, HasBuffer and Exists do not wait and are not flagged)
// Each completes the jobs that touch that type (a structural change completes every job). On a 4-core huge city one such read cost
// 30-150 ms (docs/research/field/2026-12-18/perf-r238/R238-FIXES.md). Use a Burst job on Dependency, a read-only lookup for our own
// static objects, an EndFrameBarrier command buffer, or data our own systems own.
// Not flagged:
//   - calls on our own components (a struct of the mod's own IComponentData / IBufferElementData: only our jobs write them)
//   - lifecycle and developer methods (OnCreate, OnDestroy, OnGameLoadingComplete, OnGamePreload, Dump*/Dev* and *Dump / *DevRead)
// A remaining line is allowed in one of two ways:
//   - "perf-sync-ok: <reason>" (or the JOBREAD gate's "main-thread ok: <reason>"; 3 words or more) on the same line;
//   - its method in tools/sim-sync-allowlist.txt with an exact count and a reason (the sync points r238 found and left, seeded there).
//     More sync points in a listed method than its count fail (a new one), and so do fewer (lower the count: the list only shrinks).
// Usage: node tools/check-sim-sync.js [--list] [--self-test]   (exit 1 + one line per unexplained sync point or stale entry)
'use strict';
const fs = require('fs');
const path = require('path');

const repo = path.join(__dirname, '..');
const modDir = path.join(repo, 'mod', 'SkiResortMod');

const EM_CALLS = 'GetComponentData|GetComponentDataRW|GetBuffer|TryGetComponent|TryGetBuffer|SetComponentData|SetBuffer|AddComponent\\w*|AddBuffer|' +
    'RemoveComponent|DestroyEntity|CreateEntity|Instantiate|GetSharedComponent\\w*|SetSharedComponent\\w*|GetComponentObject|SetComponentEnabled';
const RE_EM = new RegExp(`\\b(?:EntityManager|em|entityManager|m_EntityManager)\\s*\\.\\s*(?:${EM_CALLS})\\b`);
const RE_COMPLETE = /\.\s*Complete\s*\(\s*\)/;
const RE_COMPLETE_DEP = /\bCompleteDependency\w*\s*[<(]/;
const RE_ALLOW = /(?:perf-sync-ok|main-thread ok):\s*(\S+\s+\S+\s+\S+.*)$/;
// Prefab-side types: vanilla writes them when prefabs initialize, not in the simulation, so a read waits for nothing. By the name
// convention (*Data, the prefab buffers); a vanilla job that writes one of them in the simulation would be a gap of this rule.
const QUIET = /^(?:\w+Data|Effect|SubMesh|SubObject|ServiceUpgradeBuilding|BuildingUpgradeElement|UpdateFrame|PrefabData)$/;
const EXEMPT_METHOD = /^(OnCreate|OnDestroy|OnGameLoadingComplete|OnGamePreload|OnGameLoaded|OnStartRunning|OnStopRunning|OnCreateForCompiler|Dump\w*|Dev\w*|\w*Dump|\w*DevRead)$/;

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

/** The name of the member method that holds each line (null outside a method), by brace depth inside the class. */
function methodOf(lines, start, end) {
    const owner = new Array(lines.length).fill(null);
    let depth = 0, current = null, currentDepth = -1, pending = null;
    for (let i = start; i <= end; i++) {
        const code = stripStrings(lines[i]).replace(/\/\/.*$/, '');
        if (current === null) {
            const h = /^\s*(?:\[[^\]]*\]\s*)*(?:(?:public|private|protected|internal|static|override|virtual|sealed|unsafe|new|async|extern|partial)\s+)+[\w<>\[\],.?\s]+?\b(\w+)\s*(?:<[^>]*>)?\s*\(/.exec(code);
            if (h && depth === 1)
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
        if (pending !== null && /;\s*$/.test(code) && current === null)
            pending = null;   // an abstract / expression-free declaration, or a field initializer
        if (pending !== null && /=>/.test(code) && current === null) {
            owner[i] = pending;   // an expression-bodied member on one line
            pending = null;
        }
    }
    return owner;
}

/** The component type a call names: its generic argument, else its out variable's type, else a new value's type (null when none). */
function typeOf(code) {
    const at = code.search(RE_EM);
    const rest = at >= 0 ? code.slice(at) : code;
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
function quietCall(code, own) {
    const type = typeOf(code);
    if (type !== null)
        return own.has(type) || QUIET.test(type);
    // no type on the line (SetComponentData(e, value)): one of ours named on it counts
    for (const w of code.match(/\b[A-Z]\w+/g) || [])
        if (own.has(w))
            return true;
    return false;
}

function scan(fileText, simClasses, own) {
    const lines = fileText.split(/\r?\n/);
    const hits = [];
    for (const [start, end] of classRanges(lines, simClasses)) {
        const owner = methodOf(lines, start, end);
        for (let i = start; i <= end; i++) {
            const raw = lines[i];
            const code = stripStrings(raw).replace(/\/\/.*$/, '');
            if (!(RE_EM.test(code) || RE_COMPLETE.test(code) || RE_COMPLETE_DEP.test(code)))
                continue;
            if (owner[i] === null || EXEMPT_METHOD.test(owner[i]))
                continue;
            if (RE_EM.test(code) && !RE_COMPLETE.test(code) && !RE_COMPLETE_DEP.test(code) && quietCall(code, own))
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
        '}',
        'public sealed partial class B : GameSystemBase',
        '{',
        '    private void Pass() { EntityManager.GetComponentData<Transform>(e); }',
        '}',
    ].join('\n');
    const hits = scan(src, sim, own);
    const bad = hits.filter((h) => !h.allowed).map((h) => h.line);
    const want = [9, 12, 13, 15];
    const ok = JSON.stringify(bad) === JSON.stringify(want) && hits.filter((h) => h.allowed).length === 1;
    console.log(ok ? 'self-test OK (4 unexplained, 1 allowed, lifecycle / own type / Has / comments / strings / dump / other class skipped)'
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
