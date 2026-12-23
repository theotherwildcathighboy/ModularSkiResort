#!/usr/bin/env node
// Gate XFREE (r9 export hitch, docs research 1.1 R9-EXPORT-HITCH-REPORT). Every painted picture (the panel's, the export's)
// holds its native buffers in one class (PanoramaSystem.Paint.cs XWork). Test slot 3 found the canvas (42 MB at poster size) never freed after a saved picture:
// +40 MB of process memory per export. This gate reads XWork and fails when a native field (NativeArray, NativeList, the painting's
// LWork, the names' ListSet) is not freed by XWork.FreeAll (directly or through FreePainting / FreeLettering) or not counted in
// XWork.Held (the [cost] line's "native buffers left").
// Second part (r9 peak memory): PanoramaSystem.Visit walks every list of the painting's buffer set. FreeWork frees through it and the
// [cost] line's "peak native" counts through it, so every buffer field of PanoramaWork (PanoramaPasses.cs) must appear there.
// --self-test runs the gate on fixtures (a good class, one with a field that is never freed; a Visit that misses a buffer).
const fs = require('fs');
const path = require('path');

const FILE = path.join(__dirname, '..', 'mod', 'SkiResortMod', 'Systems', 'PanoramaSystem.Paint.cs');
const PASSES = path.join(__dirname, '..', 'mod', 'SkiResortMod', 'Systems', 'PanoramaPasses.cs');
const SYSTEM = path.join(__dirname, '..', 'mod', 'SkiResortMod', 'Systems', 'PanoramaSystem.cs');
const WORK_FIELD = /^\s*public\s+(T\w+|PanoField<TF>)\s+([^;=(]+);/;
const NATIVE = /^\s*public\s+(NativeArray<[^>]+>|NativeList<[^>]+>|LWork|ListSet)\s+([^;=]+);/;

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
        return ['class XWork not found in PanoramaSystem.Paint.cs'];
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
            : f.type === 'ListSet' ? new RegExp(`\\b${f.name}\\??\\.Free\\(\\)`).test(frees)
            : new RegExp(`\\b${f.name}\\.Dispose\\(\\)`).test(frees);
        if (!freed)
            problems.push(`XWork.${f.name} (${f.type}) is never freed by FreeAll / FreePainting / FreeLettering`);
        const counted = f.type === 'LWork' ? new RegExp(`\\b${f.name}Allocated\\b`).test(held)
            : f.type === 'ListSet' ? new RegExp(`\\b${f.name} != null`).test(held)
            : new RegExp(`\\b${f.name}\\.IsCreated\\b`).test(held);
        if (!counted)
            problems.push(`XWork.${f.name} (${f.type}) is not counted in XWork.Held ("native buffers left" on the [cost] line)`);
    }
    check.fields = fields.length;
    return problems;
}

/** The buffer fields of PanoField (its `public TF A, B;` lines; T352c added the water grids). M and B when the struct is not given. */
function fieldNames(field) {
    const names = [];
    for (const line of (field || '').split(/\r?\n/)) {
        const m = /^\s*public\s+TF\s+([^;=(]+);/.exec(line);
        if (m)
            names.push(...m[1].split(',').map(n => n.trim()));
    }
    return names.length > 0 ? names : ['M', 'B'];
}

/** The problems of Visit against PanoramaWork's buffer fields (empty: every field is walked). `field`: PanoField's text. */
function checkVisit(work, visit, field) {
    if (work == null)
        return ['struct PanoramaWork not found in PanoramaPasses.cs'];
    if (!visit)
        return ['PanoramaSystem.Visit not found (FreeWork and the peak count walk the buffers through it)'];
    const names = [];
    for (const line of work.split(/\r?\n/)) {
        const m = WORK_FIELD.exec(line);
        if (m)
            for (const n of m[2].split(','))
                names.push(...(m[1].startsWith('PanoField') ? fieldNames(field).map(f => n.trim() + '.' + f) : [n.trim()]));
    }
    const problems = [];
    for (const n of names)
        if (!new RegExp(`\\bl\\.${n.replace('.', '\\.')}\\.L\\b`).test(visit))
            problems.push(`PanoramaWork.${n} is not walked by PanoramaSystem.Visit (never freed, never counted in "peak native")`);
    checkVisit.fields = names.length;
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
    const work = `
        public struct PanoramaWork<TF, TC> {
            public PanoField<TF> F;
            public TF Depth, Wx;
            public TC Img;
            public void Frame(ref PanoramaState st) { }
        }`;
    const visit = 'private static void Visit<V>(ref LWork l, ref V v) { v.On(l.F.M.L); v.On(l.F.B.L); v.On(l.Depth.L); v.On(l.Wx.L); v.On(l.Img.L); }';
    const vg = checkVisit(block(work, /struct\s+PanoramaWork\b/), method(visit, 'Visit'));
    const vb = checkVisit(block(work, /struct\s+PanoramaWork\b/), method(visit.replace(' v.On(l.Wx.L);', ''), 'Visit'));
    // A grid PanoField declares (the water grids) must be walked too
    const field = 'public struct PanoField<TF> {\n    public TF M, B;\n    public PanoGrid MG;\n    public TF WM;\n}';
    const vf = checkVisit(block(work, /struct\s+PanoramaWork\b/), method(visit, 'Visit'), block(field, /struct\s+PanoField\b/));
    const ok = g.length === 0 && b.length === 1 && /Canvas/.test(b[0]) && vg.length === 0 && vb.length === 1 && /Wx/.test(vb[0]) &&
        vf.length === 1 && /F\.WM/.test(vf[0]);
    console.log(ok ? 'self-test PASS (a good XWork passes; a canvas that is never freed fails; a Visit that misses a buffer fails; a missed PanoField grid fails)'
        : `self-test FAIL: good ${JSON.stringify(g)}, bad ${JSON.stringify(b)}, visit good ${JSON.stringify(vg)}, visit bad ${JSON.stringify(vb)}, field ${JSON.stringify(vf)}`);
    process.exit(ok ? 0 : 1);
}

if (process.argv.includes('--self-test'))
    selfTest();
const problems = check(block(fs.readFileSync(FILE, 'utf8'), /class\s+XWork\b/))
    .concat(checkVisit(block(fs.readFileSync(PASSES, 'utf8'), /struct\s+PanoramaWork\b/), method(fs.readFileSync(SYSTEM, 'utf8'), 'Visit'),
        block(fs.readFileSync(PASSES, 'utf8'), /struct\s+PanoField\b/)));
for (const p of problems)
    console.log(p);
if (problems.length > 0)
    process.exit(1);
console.log(`XWork: all ${check.fields} native fields of a painted picture are freed by FreeAll and counted in Held; Visit walks all ${checkVisit.fields} buffers of PanoramaWork`);
