#!/usr/bin/env node
// Gate MODSTRUCT (PIPELINE "first pass after a load", r244): in a system that Mod.cs registers in a Modification phase (Modification1 ..
// ModificationEnd), an EntityManager structural change in update code (Add / Remove component, Create / Destroy / Instantiate entity,
// AddBuffer, shared components, SetArchetype, through any alias; an EntityCommandBuffer played back on the main thread) completes every
// job of the city (EntityDataAccess.BeforeStructuralChange / CompleteForAdditiveStructuralChanges, the game's Unity.Entities.dll 1.7.0f1).
// In a Modification phase that is the last simulation step's jobs plus every job the phase scheduled before it. The fix is the phase's
// ModificationBarrierN buffer (it plays back at the end of the same phase, one wait shared with vanilla's commands: BARRIERPHASE) or ONE
// batched call per frame (CreateEntity(archetype, NativeArray), AddComponent(NativeArray)) when a reader needs the entity at once.
// A line that must stay carries "// perf-sync-ok: <reason>" or its method sits in tools/mod-struct-allowlist.txt with an exact count.
// Not flagged: lifecycle and dump methods (EXEMPT_METHOD of SIMSYNC: OnCreate, load hooks, Dump*, Dev*), a command buffer's own calls.
// Limits (as SIMSYNC): a call into another class is not followed unless that class is itself a Modification-phase system.
// Usage: node tools/check-mod-struct.js [--list] [--self-test] (exit 1 on a problem)
'use strict';
const fs = require('fs');
const path = require('path');
const sim = require('./check-sim-sync.js');

const repo = path.join(__dirname, '..');
const modDir = path.join(repo, 'mod', 'SkiResortMod');
const RE_PLAYBACK = /\.\s*Playback\s*\(/;

/** The classes Mod.cs registers in a Modification phase (Modification1, 2, 2B, 3, 4, 4B, 5, ModificationEnd). */
function modSystems(modCs) {
    const re = /updateSystem\s*\.\s*Update(?:At|After|Before)\s*<\s*([\w.]+)(?:\s*,\s*[\w.]+)?\s*>\s*\(\s*SystemUpdatePhase\.(\w+)/g;
    const out = new Set();
    let m;
    while ((m = re.exec(modCs)) !== null) {
        if (/^Modification/.test(m[2]))
            out.add(m[1].split('.').pop());
    }
    return out;
}

/** The structural EntityManager calls (and main-thread playbacks) in the update code of the listed classes. */
function scan(fileText, classes, aliasMap) {
    const lines = fileText.split(/\r?\n/);
    const receivers = sim.receiversOf(fileText, aliasMap);
    const reStruct = sim.structRegex(receivers);
    const reTail = sim.tailRegex(receivers);
    const codes = lines.map((l) => sim.stripStrings(l).replace(/\/\/.*$/, ''));
    const hits = [];
    for (const [start, end] of sim.classRanges(lines, classes)) {
        const owner = sim.methodOf(lines, start, end);
        for (let i = start; i <= end; i++) {
            let raw = lines[i];
            let code = codes[i];
            let allowRaw = raw;
            // "EntityManager" at the end of the line, ".AddComponent<T>(e)" on the next: one call
            if (i < end && reTail.test(code) && (/^\s*\./.test(codes[i + 1]) || /\.\s*$/.test(code)) && /\S/.test(codes[i + 1])) {
                code = code.replace(/\s+$/, '') + ' ' + codes[i + 1].trim();
                raw = raw.trim() + ' ' + lines[i + 1].trim();
                allowRaw = sim.RE_ALLOW.test(lines[i]) ? lines[i] : lines[i + 1];
            }
            if (!reStruct.test(code) && !RE_PLAYBACK.test(code))
                continue;
            if (owner[i] === null || sim.EXEMPT_METHOD.test(owner[i]))
                continue;
            const allow = sim.RE_ALLOW.exec(allowRaw);
            hits.push({ line: i + 1, method: owner[i], text: raw.trim(), allowed: !!allow, reason: allow ? allow[1].trim() : null });
        }
    }
    return hits;
}

function selfTest() {
    const mod = [
        'updateSystem.UpdateAt<A>(SystemUpdatePhase.Modification4B);',
        'updateSystem.UpdateBefore<B, Game.Net.LaneSystem>(SystemUpdatePhase.ModificationEnd);',
        'updateSystem.UpdateAt<C>(SystemUpdatePhase.GameSimulation);',
    ].join('\n');
    const classes = modSystems(mod);
    const src = [
        'public sealed partial class A : GameSystemBase',
        '{',
        '    protected override void OnCreate()',
        '    {',
        '        m_Arch = EntityManager.CreateArchetype(ComponentType.ReadWrite<Transform>());',
        '        EntityManager.AddComponent<Updated>(e);',
        '    }',
        '    private void Pass()',
        '    {',
        '        EntityManager.AddComponent<Updated>(e);',
        '        EntityManager.CreateEntity(m_Arch, list);',
        '        var em = EntityManager;',
        '        em.RemoveComponent<Stopped>(e);',
        '        EntityManager',
        '            .DestroyEntity(e);',
        '        EntityManager.Instantiate(prefab);   // perf-sync-ok: once per load, one entity',
        '        EntityManager.SetComponentData(e, new Transform());',
        '        bool h = EntityManager.HasComponent<Updated>(e);',
        '        m_Barrier.CreateCommandBuffer().AddComponent<Updated>(e);',
        '        ecb.CreateEntity(m_Arch);',
        '        // EntityManager.AddComponent<Updated>(e) in a comment',
        '        string s = "EntityManager.AddComponent<Updated>(e)";',
        '        m_Ecb.Playback(EntityManager);',
        '        EntityManager.AddComponentData(e, new SkiTrail());',
        '    }',
        '    protected override void OnGamePreload(Purpose p, GameMode m) { EntityManager.DestroyEntity(m_Old); }',
        '    internal void DumpAll() { EntityManager.AddComponent<Updated>(e); }',
        '    private Entity Make() => EntityManager.CreateEntity(m_Arch);',
        '}',
        'public sealed partial class C : GameSystemBase',
        '{',
        '    private void Pass() { EntityManager.AddComponent<Updated>(e); }',
        '}',
        'public sealed partial class B : GameSystemBase',
        '{',
        '    private void Tick() { EntityManager.RemoveComponent<Updated>(e); }',
        '}',
    ].join('\n');
    const aliasMap = sim.classAliasMap([src]);
    const hits = scan(src, classes, aliasMap);
    const bad = hits.filter((h) => !h.allowed).map((h) => h.line);
    // 10 Add, 11 batched Create (still a structural change: the allowlist names it), 13 alias Remove, 14 split receiver, 23 Playback,
    // 24 own-type add, 28 => member, 36 ModificationEnd system. Not: 5-6 OnCreate, 16 allowed, 17 Set, 18 Has, 19-20 command buffers,
    // 21 comment, 22 string, 26 load hook, 27 dump, 32 a GameSimulation system (SIMSYNC's).
    const want = [10, 11, 13, 14, 23, 24, 28, 36];
    const ok = JSON.stringify(bad) === JSON.stringify(want) && hits.filter((h) => h.allowed).length === 1 &&
        classes.size === 2 && hits.some((h) => h.line === 28 && h.method === 'Make');
    console.log(ok ? `self-test OK (${want.length} structural changes caught in 2 Modification-phase systems: add, batched create, alias, split ` +
        'receiver, playback, own type, => member; 1 allowed; lifecycle / load hook / dump / Set / Has / command buffers / comment / string / ' +
        'GameSimulation system skipped)'
        : `self-test FAIL: unexplained lines ${JSON.stringify(bad)}, expected ${JSON.stringify(want)}; allowed ` +
          `${hits.filter((h) => h.allowed).map((h) => h.line)}; classes ${[...classes]}; methods ${JSON.stringify(hits.map((h) => [h.line, h.method]))}`);
    return ok;
}

/** tools/mod-struct-allowlist.txt: "<file> <method> <count> | <reason>" -> Map("file method" -> {count, reason, line}). */
function readAllowlist(file, problems) {
    const out = new Map();
    if (!fs.existsSync(file))
        return out;
    fs.readFileSync(file, 'utf8').split(/\r?\n/).forEach((line, i) => {
        if (/^\s*(#|$)/.test(line))
            return;
        const m = /^(\S+)\s+(\w+)\s+(\d+)\s*\|\s*(\S+\s+\S+\s+\S+.*)$/.exec(line);
        if (!m) {
            problems.push(`FAIL  tools/mod-struct-allowlist.txt:${i + 1}: not "<file> <method> <count> | <reason of 3 words or more>": ${line.trim()}`);
            return;
        }
        out.set(m[1] + ' ' + m[2], { count: +m[3], reason: m[4], line: i + 1 });
    });
    return out;
}

function main() {
    if (process.argv.includes('--self-test'))
        process.exit(selfTest() ? 0 : 1);
    const files = sim.walk(modDir);
    const classes = modSystems(fs.readFileSync(path.join(modDir, 'Mod.cs'), 'utf8'));
    const list = process.argv.includes('--list');
    const problems = [];
    const allow = readAllowlist(path.join(__dirname, 'mod-struct-allowlist.txt'), problems);
    const texts = new Map(files.map((f) => [f, fs.readFileSync(f, 'utf8')]));
    const aliasMap = sim.classAliasMap(texts.values());
    const byMethod = new Map();
    let allowed = 0, listed = 0, unexplained = 0;
    for (const f of files) {
        const text = texts.get(f);
        if (!/\bclass\s+\w+/.test(text))
            continue;
        for (const h of scan(text, classes, aliasMap)) {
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
            problems.push(`FAIL  tools/mod-struct-allowlist.txt:${entry.line}: ${key} lists ${entry.count}, the code has ${hits.length}: lower the count`);
            listed += hits.length;
            continue;
        }
        for (const hit of hits) {
            unexplained++;
            problems.push(`FAIL  ${hit.where}: ${hit.text}  -> the phase's ModificationBarrierN buffer, or one batched call per frame, or ` +
                `"perf-sync-ok: <reason>"` + (entry ? ` (the allowlist holds ${entry.count} for this method, the code has ${hits.length})` : ''));
        }
    }
    for (const [key, entry] of allow)
        if (!byMethod.has(key))
            problems.push(`FAIL  tools/mod-struct-allowlist.txt:${entry.line}: ${key} has no structural change left: drop the line`);
    for (const p of problems)
        console.log(p);
    console.log(`${classes.size} Modification-phase system(s): ${unexplained} unexplained structural change(s), ${allowed} allowed on the line, ` +
        `${listed} in ${allow.size} allowlisted method(s)`);
    process.exit(problems.length > 0 ? 1 : 0);
}

if (require.main === module)
    main();

module.exports = { modSystems, scan };
