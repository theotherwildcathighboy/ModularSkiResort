#!/usr/bin/env node
// Gate SHAREDQUERY (r76, field test r74 "609 regression": the merge overlay armed and scanned 0 buildings).
//
// The trap: GetEntityQuery returns the system's EXISTING query when a second description has the same component set
// (SystemState.GetEntityQueryInternal, Unity.Entities.dll: it loops the system's EntityQueries and returns the first CompareQuery match).
// Two fields holding "two queries" with identical descriptions hold ONE query. A filter set on one
// (SetChangedVersionFilter / AddChangedVersionFilter / SetSharedComponentFilter / AddSharedComponentFilter) then filters every
// CalculateEntityCount / ToEntityArray / IsEmpty on the other one too.
//
// The rule: in every .cs file under mod/SkiResortMod and tools/testbridge, a query that gets a persistent filter must not share its
// component set with another query built by the same class (partial class files of one class count as one class). A filter is not
// persistent when ResetFilter() on the same variable follows it inside the same method (the vanilla idiom, TerrainMaterialSystem.cs:1767-1769).
//
// How it reads the code (simple on purpose):
//  - a query is `name = GetEntityQuery(...)` (also `var name =` / `EntityQuery name =`); its component set is every
//    ComponentType.ReadOnly<T> / ReadWrite<T> / Exclude<T> and typeof(T) inside the call, sorted, with the All / Any / None section
//    from an EntityQueryDesc (a plain ComponentType argument list counts as All; Exclude counts as None). Namespaces and the
//    ReadOnly / ReadWrite access mode are ignored, so the gate flags a little more than the engine merges. That is the safe side.
//  - comments and string literals are blanked first.
//  - not covered: queries from SystemAPI.QueryBuilder, EntityQueryBuilder or EntityManager.CreateEntityQuery (none carry a filter in this mod).
//
// Usage: node tools/check-shared-query.js [--self-test] [--root <dir> ...]   exit 0 pass, 1 fail.
'use strict';
const fs = require('fs');
const path = require('path');

const FILTER = /(\w+)\s*\.\s*(?:SetChangedVersionFilter|AddChangedVersionFilter|SetSharedComponentFilter|AddSharedComponentFilter)\s*[(<]/g;

function blank(src) {
    // Blank comments and strings, keep the length and the newlines so offsets and line numbers stay valid.
    let out = '';
    let i = 0;
    while (i < src.length) {
        const c = src[i], d = src[i + 1];
        if (c === '/' && d === '/') {
            while (i < src.length && src[i] !== '\n') { out += ' '; i++; }
        } else if (c === '/' && d === '*') {
            while (i < src.length && !(src[i] === '*' && src[i + 1] === '/')) { out += src[i] === '\n' ? '\n' : ' '; i++; }
            out += '  '; i += 2;
        } else if (c === '"') {
            out += '"'; i++;
            while (i < src.length && src[i] !== '"' && src[i] !== '\n') { if (src[i] === '\\') { out += ' '; i++; } out += ' '; i++; }
            out += '"'; i++;
        } else { out += c; i++; }
    }
    return out;
}

function matchParen(s, open) {
    let depth = 0;
    for (let i = open; i < s.length; i++) {
        if (s[i] === '(') depth++;
        else if (s[i] === ')' && --depth === 0) return i;
    }
    return -1;
}

const lastSeg = (t) => t.trim().split('.').pop();

function componentKey(body) {
    const items = [];
    const add = (section, list) => {
        for (const m of list.matchAll(/ComponentType\s*\.\s*(ReadOnly|ReadWrite|Exclude)\s*<\s*([\w.]+)\s*>|typeof\s*\(\s*([\w.]+)\s*\)/g)) {
            const sec = m[1] === 'Exclude' ? 'None' : section;
            items.push(sec + ':' + lastSeg(m[2] || m[3]));
        }
    };
    let sectioned = false;
    for (const m of body.matchAll(/\b(All|Any|None)\s*=\s*new\s*(?:ComponentType\s*)?\[\s*\]\s*\{([^}]*)\}/g)) {
        sectioned = true;
        add(m[1], m[2]);
    }
    if (!sectioned) add('All', body);
    return [...new Set(items)].sort().join(',');
}

// Open-brace stack at an offset: [{open, head}] where head is the text before the brace.
function methodExtent(s, pos) {
    const stack = [];
    for (let i = 0; i < pos; i++) {
        if (s[i] === '{') stack.push(i);
        else if (s[i] === '}') stack.pop();
    }
    for (const open of stack) {
        const head = s.slice(Math.max(0, open - 200), open).trimEnd();
        if (!head.endsWith(')')) continue;               // a class, namespace, property or initializer
        let depth = 0, end = -1;
        for (let i = open; i < s.length; i++) {
            if (s[i] === '{') depth++;
            else if (s[i] === '}' && --depth === 0) { end = i; break; }
        }
        return { start: open, end: end < 0 ? s.length : end };
    }
    return { start: 0, end: s.length };
}

const lineOf = (s, pos) => s.slice(0, pos).split('\n').length;

// files: [{name, text}] -> list of findings
function analyze(files) {
    const byClass = new Map();
    for (const f of files) {
        const s = blank(f.text);
        const cls = (s.match(/\bclass\s+(\w+)/) || [, f.name])[1];
        if (!byClass.has(cls)) byClass.set(cls, []);
        byClass.get(cls).push({ name: f.name, s });
    }
    const findings = [];
    for (const [cls, parts] of byClass) {
        const queries = [];   // {name, key, file, line}
        for (const p of parts) {
            for (const m of p.s.matchAll(/(\w+)\s*=\s*(?:[\w.]+\.)?GetEntityQuery\s*\(/g)) {
                const open = m.index + m[0].length - 1;
                const close = matchParen(p.s, open);
                if (close < 0) continue;
                queries.push({ name: m[1], key: componentKey(p.s.slice(open, close + 1)), file: p.name, line: lineOf(p.s, m.index) });
            }
        }
        for (const p of parts) {
            for (const m of p.s.matchAll(FILTER)) {
                const v = m[1];
                const ext = methodExtent(p.s, m.index);
                const after = p.s.slice(m.index, ext.end);
                if (new RegExp('\\b' + v + '\\s*\\.\\s*ResetFilter\\s*\\(').test(after)) continue;   // set, read, reset in one method
                const mine = queries.filter((q) => q.name === v);
                for (const q of mine) {
                    const twins = queries.filter((o) => o.name !== v && o.key === q.key && q.key !== '');
                    for (const t of twins)
                        findings.push(`${p.name}:${lineOf(p.s, m.index)}: ${cls}.${v} gets a persistent filter but ${cls}.${t.name} (${t.file}:${t.line}) has the same component set, ` +
                            'so GetEntityQuery returned ONE query for both and the filter hides entities from ' + t.name +
                            '. Use one query and Set...Filter, read, ResetFilter in one method (TerrainMaterialSystem.cs:1767-1769).');
                }
            }
        }
    }
    return findings;
}

function walk(dir) {
    if (!fs.existsSync(dir)) return [];
    return fs.readdirSync(dir, { withFileTypes: true }).flatMap((e) =>
        e.name === 'obj' || e.name === 'bin' ? [] : e.isDirectory() ? walk(path.join(dir, e.name)) : e.name.endsWith('.cs') ? [path.join(dir, e.name)] : []);
}

const SELF_BAD = `
public sealed partial class BadSystem : GameSystemBase {
    private EntityQuery m_BuildingQuery;
    private EntityQuery m_MovedQuery;
    protected override void OnCreate() {
        m_BuildingQuery = GetEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Objects.Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>() } });
        m_MovedQuery = GetEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Objects.Transform>() }, None = new[] { ComponentType.ReadOnly<Temp>() } });
        m_MovedQuery.SetChangedVersionFilter(ComponentType.ReadOnly<Game.Objects.Transform>());
    }
}`;
const SELF_GOOD = `
public sealed partial class GoodSystem : GameSystemBase {
    private EntityQuery m_BuildingQuery;
    private EntityQuery m_OtherQuery;
    protected override void OnCreate() {
        m_BuildingQuery = GetEntityQuery(new EntityQueryDesc { All = new[] { ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<Game.Objects.Transform>() } });
        m_OtherQuery = GetEntityQuery(ComponentType.ReadOnly<Building>(), ComponentType.ReadOnly<PrefabRef>());   // different set: its own query
        m_OtherQuery.SetChangedVersionFilter(ComponentType.ReadOnly<PrefabRef>());
    }
    private bool Moved() {
        m_BuildingQuery.SetChangedVersionFilter(ComponentType.ReadOnly<Game.Objects.Transform>());
        bool moved = !m_BuildingQuery.IsEmpty;
        m_BuildingQuery.ResetFilter();   // set, read, reset: not persistent
        return moved;
    }
}`;

function selfTest() {
    const bad = analyze([{ name: 'Bad.cs', text: SELF_BAD }]);
    const good = analyze([{ name: 'Good.cs', text: SELF_GOOD }]);
    let ok = true;
    if (bad.length !== 1) { console.log(`FAIL self-test: the planted shared-filter fault gave ${bad.length} finding(s), want 1`); ok = false; }
    if (good.length !== 0) { console.log(`FAIL self-test: the clean fixture gave ${good.length} finding(s), want 0: ${good.join(' | ')}`); ok = false; }
    if (ok) console.log('self-test OK: the planted shared-filter fault fails (1 finding), the set-read-reset and different-set fixtures pass');
    return ok;
}

const args = process.argv.slice(2);
if (args.includes('--self-test')) process.exit(selfTest() ? 0 : 1);

const repo = path.join(__dirname, '..');
const roots = [];
for (let i = 0; i < args.length; i++) if (args[i] === '--root' && args[i + 1]) roots.push(path.resolve(args[++i]));
if (roots.length === 0) roots.push(path.join(repo, 'mod', 'SkiResortMod'), path.join(repo, 'tools', 'testbridge'));
const files = roots.flatMap(walk).map((f) => ({ name: path.relative(repo, f).replace(/\\/g, '/'), text: fs.readFileSync(f, 'utf8') }));
const findings = analyze(files);
for (const f of findings) console.log('FAIL ' + f);
if (findings.length > 0) process.exit(1);
console.log(`${files.length} C# files, no query with a persistent filter shares its component set with another query of its class`);
