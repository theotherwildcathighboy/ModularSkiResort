#!/usr/bin/env node
// Gate XFREE (r9 export hitch, docs research 1.1 R9-EXPORT-HITCH-REPORT). The picture export holds every native buffer of one export in
// one class (PanoramaSystem.Export.cs XWork). Test slot 3 found the canvas (42 MB at poster size) never freed after a saved picture:
// +40 MB of process memory per export. This gate reads XWork and fails when a native field (NativeArray, NativeList, the painting's
// LWork, the lettering's LetterWork) is not freed by XWork.FreeAll (directly or through FreePainting / FreeLettering) or not counted in
// XWork.Held (the [cost] line's "native buffers left").
// --self-test runs the gate on two fixtures (a good class, one with a field that is never freed).
const fs = require('fs');
const path = require('path');

const FILE = path.join(__dirname, '..', 'mod', 'SkiResortMod', 'Systems', 'PanoramaSystem.Export.cs');
const NATIVE = /^\s*public\s+(NativeArray<[^>]+>|NativeList<[^>]+>|LWork|LetterWork)\s+([^;=]+);/;

/** The text of the class block that starts at the line matching `head` (brace counting). */
function block(text, head) {
    const at = text.search(head);
    if (at < 0)
        return null;
    const open = text.indexOf('{', at);
    let depth = 0;
    for (let i = open; i < text.length; i++) {
        if (text[i] === '{')
            depth++;
        else if (text[i] === '}' && --depth === 0)
            return text.slice(open + 1, i);
    }
    return null;
}

/** The body of method `name` inside a class text (brace counting from its signature). */
function method(text, name) {
    const m = new RegExp(`\\b(?:void|int)\\s+${name}\\b[^{;]*\\{`).exec(text);
    if (!m)
        return '';
    let depth = 0;
    for (let i = m.index + m[0].length - 1; i < text.length; i++) {
        if (text[i] === '{')
            depth++;
        else if (text[i] === '}' && --depth === 0)
            return text.slice(m.index, i + 1);
    }
    return '';
}

/** The problems of one XWork class text (empty: the gate passes). */
function check(cls) {
    if (cls == null)
        return ['class XWork not found in PanoramaSystem.Export.cs'];
    const fields = [];
    for (const line of cls.split(/\r?\n/)) {
        const m = NATIVE.exec(line);
        if (m)
            for (const n of m[2].split(','))
                fields.push({ type: m[1], name: n.trim() });
    }
    if (fields.length === 0)
        return ['XWork declares no native field (the gate reads `public NativeArray<...> Name;` lines)'];
    const frees = method(cls, 'FreeAll') + method(cls, 'FreePainting') + method(cls, 'FreeLettering');
    const held = (/public\s+int\s+Held\s*=>([^;]+);/.exec(cls) || [])[1] || '';
    const problems = [];
    for (const f of fields) {
        const freed = f.type === 'LWork' ? new RegExp(`FreeWork\\(ref ${f.name}\\)`).test(frees)
            : f.type === 'LetterWork' ? new RegExp(`Free\\(${f.name}\\.`).test(frees)
            : new RegExp(`\\b${f.name}\\.Dispose\\(\\)`).test(frees);
        if (!freed)
            problems.push(`XWork.${f.name} (${f.type}) is never freed by FreeAll / FreePainting / FreeLettering`);
        const counted = f.type === 'LWork' || f.type === 'LetterWork' ? /Allocated/.test(held) && new RegExp(`\\b${f.name}Allocated\\b`).test(held)
            : new RegExp(`\\b${f.name}\\.IsCreated\\b`).test(held);
        if (!counted)
            problems.push(`XWork.${f.name} (${f.type}) is not counted in XWork.Held ("native buffers left" on the [cost] line)`);
    }
    check.fields = fields.length;
    return problems;
}

function selfTest() {
    const good = `
        private sealed class XWork {
            public LWork L;
            public bool LAllocated;
            public NativeArray<uint> Canvas;
            public NativeArray<byte> Raw, Z;
            public int Held => (LAllocated ? 1 : 0) + (Canvas.IsCreated ? 1 : 0) + (Raw.IsCreated ? 1 : 0) + (Z.IsCreated ? 1 : 0);
            public void FreePainting() { if (LAllocated) { FreeWork(ref L); } }
            public void FreeAll() { FreePainting(); if (Canvas.IsCreated) Canvas.Dispose(); if (Raw.IsCreated) Raw.Dispose(); if (Z.IsCreated) Z.Dispose(); }
        }`;
    const bad = good.replace(' if (Canvas.IsCreated) Canvas.Dispose();', '');
    const g = check(block(good, /class\s+XWork\b/));
    const b = check(block(bad, /class\s+XWork\b/));
    const ok = g.length === 0 && b.length === 1 && /Canvas/.test(b[0]);
    console.log(ok ? 'self-test PASS (a good XWork passes; a canvas that is never freed fails)' : `self-test FAIL: good ${JSON.stringify(g)}, bad ${JSON.stringify(b)}`);
    process.exit(ok ? 0 : 1);
}

if (process.argv.includes('--self-test'))
    selfTest();
const problems = check(block(fs.readFileSync(FILE, 'utf8'), /class\s+XWork\b/));
for (const p of problems)
    console.log(p);
if (problems.length > 0)
    process.exit(1);
console.log(`XWork: all ${check.fields} native fields of the picture export are freed by FreeAll and counted in Held`);
