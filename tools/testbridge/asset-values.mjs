#!/usr/bin/env node
// asset-values.mjs: the values of the game's shipped assets, read from its files. No game, no bridge. A number in the decompile is only the default of the
// class: the asset can hold another one. The files name no fields, so the layout comes from the decompiled class (Unity writes public and [SerializeField]
// fields in their order, the base class first). An object counts as read only when the fields fill it to the last byte. Usage: ref/ops.md.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const USAGE = `  node tools/testbridge/asset-values.mjs classes [text]      the classes with assets, and how many
  node tools/testbridge/asset-values.mjs <class> [text]      each asset of a class (EconomyPrefab, or a part like ServiceObject); text = in the asset's name
  node tools/testbridge/asset-values.mjs <asset name>        one asset with all its parts
  node tools/testbridge/asset-values.mjs check               reads every asset and counts the classes whose layout does not fit
Options: --fields a,b (part of the name)   --differs (only fields whose class has another default)   --limit <n> (20)   --json
  --game <folder with Cities2_Data> (default CSII_INSTALLATIONPATH)   --decompile <folder> (default tools/decompile/<version of the game> beside the repo)
A line is "field value"; "(class x, File.cs:12)" follows when the class has another default. A field without a default in the class has none here either.`;

// ---- Unity's serialized files (format 22, no type trees) ----

class Reader {
    constructor(b, p = 0, end = b.length) { this.b = b; this.p = p; this.end = end; }
    take(n) { const p = this.p; if (n < 0 || p + n > this.end) throw new Error('past the end'); this.p += n; return p; }
    align() { this.p = (this.p + 3) & ~3; }
    int() { return this.b.readInt32LE(this.take(4)); }
    long() { return this.b.readBigInt64LE(this.take(8)); }
    float() { return Number(Math.fround(this.b.readFloatLE(this.take(4))).toPrecision(7)); }
    bytes(n) { const p = this.take(n); return this.b.subarray(p, p + n); }
    zero() { const e = this.b.indexOf(0, this.p), s = this.b.toString('utf8', this.p, e); this.p = e + 1; return s; }
    string() { const s = this.bytes(this.int()).toString('utf8'); this.align(); return s; }
    pointer() { return { file: this.int(), id: this.long() }; }
}

/** The object table of one file: [{ id, off, size, cls (Unity's class number), script }]. */
function openFile(file) {
    const b = fs.readFileSync(file), version = b.readUInt32BE(8);
    if (version < 22 || b[16] !== 0) throw new Error(`${path.basename(file)}: serialized format ${version}, this tool knows 22 (little endian)`);
    const data = Number(b.readBigUInt64BE(32)), r = new Reader(b, 48);
    r.zero(); r.int();
    if (r.bytes(1)[0]) throw new Error(`${path.basename(file)}: has type trees, this tool reads files without`);
    const types = Array.from({ length: r.int() }, () => {
        const cls = r.int(); r.bytes(1);
        const script = b.readInt16LE(r.take(2));
        r.bytes(cls === 114 ? 32 : 16);
        return { cls, script };
    });
    const objects = Array.from({ length: r.int() }, () => { r.align(); const id = r.long(), off = data + Number(r.long()), size = r.int(); return { id, off, size, ...types[r.int()] }; });
    const scripts = Array.from({ length: r.int() }, () => { const f = r.int(); r.align(); return { file: f, id: r.long() }; });
    const files = Array.from({ length: r.int() }, () => { r.zero(); r.bytes(20); return r.zero(); });
    return { b, objects, scripts, files };
}

// ---- The classes of the decompile ----

const UNITY_OBJECT = new Set(['Object', 'ScriptableObject', 'MonoBehaviour', 'GameObject', 'Transform', 'Texture', 'Texture2D', 'Texture3D', 'Texture2DArray', 'Cubemap', 'RenderTexture', 'Mesh', 'Material', 'Shader', 'ComputeShader',
    'AudioClip', 'AudioMixerGroup', 'AudioMixer', 'AudioMixerSnapshot', 'AnimationClip', 'Avatar', 'Sprite', 'Font', 'TextAsset', 'VisualEffectAsset', 'VolumeProfile', 'DiffusionProfileSettings', 'VideoClip', 'Light', 'Camera', 'TMP_FontAsset', 'InputActionReference', 'InputActionAsset']);
const list = (n, one) => (r) => Array.from({ length: n }, () => one(r));
const F = (r) => r.float(), I = (r) => r.int(), small = (read) => (r) => { const v = read(r); r.align(); return v; };
const byte = (r) => r.bytes(1)[0], half = (r) => r.b.readUInt16LE(r.take(2));
const PACKED = { bool: (r) => byte(r) !== 0, byte, sbyte: (r) => (byte(r) << 24) >> 24, ushort: half, short: (r) => (half(r) << 16) >> 16 };   // arrays of these have no gaps
const curve = (r) => {
    const keys = Array.from({ length: r.int() }, () => { const k = [F(r), F(r)]; r.bytes(20); return k; });
    r.bytes(12);
    return { curve: keys };
};
const PLAIN = {
    ...Object.fromEntries(Object.entries(PACKED).map(([k, v]) => [k, small(v)])), int: I, uint: (r) => r.int() >>> 0, long: (r) => Number(r.long()), ulong: (r) => Number(BigInt.asUintN(64, r.long())), float: F,
    double: (r) => r.b.readDoubleLE(r.take(8)), string: (r) => r.string(), Vector2: list(2, F), Vector3: list(3, F), Vector4: list(4, F), Quaternion: list(4, F), Color: list(4, F), Color32: (r) => [...r.bytes(4)],
    Vector2Int: list(2, I), Vector3Int: list(3, I), float2: list(2, F), float3: list(3, F), float4: list(4, F), quaternion: list(4, F), int2: list(2, I), int3: list(3, I), int4: list(4, I), uint2: list(2, I),
    Bounds1: list(2, F), Bounds2: list(2, list(2, F)), Bounds3: list(2, list(3, F)), Bezier4x3: list(4, list(3, F)), LayerMask: I, Rect: list(4, F), AnimationCurve: curve, Matrix4x4: list(16, F),
    AudioRolloffMode: I, KeyCode: I, TextureWrapMode: I, FilterMode: I,   // Unity's enums
};

/** Comments and strings blanked, the length kept, so a position still gives the line. */
const blank = (s) => s.replace(/\/\/[^\n]*|\/\*[\s\S]*?\*\/|@"(?:[^"]|"")*"|"(?:[^"\\\n]|\\.)*"|'(?:[^'\\\n]|\\.)+'/g, (m) => (/^[@"]/.test(m) ? '"' + '_'.repeat(m.length - 2) + '"' : m.replace(/[^\n]/g, ' ')));

/** The members of a type's body as { from, to, block }: block = it ends with a body of its own, not with ";". */
function* members(code, from, to) {
    let start = from, depth = 0, value = false;
    for (let i = from; i < to; i++) {
        const c = code[i];
        if (c === '{' || c === '(' || c === '[') depth++;
        else if (c === '=' && depth === 0) value = true;
        else if (c === '}' || c === ')' || c === ']') {
            depth--;
            if (c === '}' && depth === 0 && !value) { yield { from: start, to: i + 1, block: true }; start = i + 1; }
        } else if (c === ';' && depth === 0) { yield { from: start, to: i, block: false }; start = i + 1; value = false; }
    }
}

const closing = (code, open) => { let d = 0; for (let i = open; i < code.length; i++) { if (code[i] === '{') d++; else if (code[i] === '}' && --d === 0) return i; } throw new Error('no closing brace'); };

export class Classes {
    constructor(root) {
        this.root = root; this.known = new Map(); this.where = new Map();
        for (const dir of fs.readdirSync(root, { withFileTypes: true })) {
            if (!dir.isDirectory()) { if (dir.name.endsWith('.cs')) this.add(dir.name, ''); continue; }
            for (const f of fs.readdirSync(path.join(root, dir.name))) if (f.endsWith('.cs')) this.add(f, dir.name);
        }
    }
    add(file, ns) { const n = file.slice(0, -3); if (!this.where.has(n)) this.where.set(n, []); this.where.get(n).push(ns); }

    /** A type by name as seen from another one: nested in it, in its namespace, in a namespace it imports. */
    find(name, from, inherited = true) {
        for (let t = from; t; t = t.outer) if (t.nested.has(name)) return t.nested.get(name);
        const short = name.split('.').pop(), dirs = this.where.get(short) ?? [], full = name.includes('.') ? name.slice(0, -short.length - 1) : null;
        const dir = full !== null ? dirs.find((d) => d === full) : dirs.find((d) => d === from?.ns) ?? dirs.find((d) => from?.uses.includes(d)) ?? dirs.find((d) => from?.ns.startsWith(d + '.')) ?? (dirs.includes('') || !from ? dirs[0] : undefined);
        if (dir !== undefined) return this.load(dir, short);
        if (full) { const outer = this.find(full, from, inherited); return outer?.nested.get(short) ?? null; }
        for (let t = inherited ? this.baseOf(from) : null; t; t = this.baseOf(t)) if (t.nested.has(name)) return t.nested.get(name);
        return null;
    }
    baseOf(t) { return t?.base ? this.find(t.base, t, false) : null; }
    load(ns, name) {
        const key = `${ns}/${name}`;
        if (!this.known.has(key)) {
            const file = path.join(this.root, ns, `${name}.cs`), text = fs.readFileSync(file, 'utf8'), code = blank(text);
            const uses = [...code.matchAll(/^using ([\w.]+);/gm)].map((m) => m[1]);
            const m = new RegExp(`(?:^|\\n)((?:\\[[^\\n]*\\n)*)[^\\n{;]*\\b(class|struct|enum|interface|delegate)\\b[^\\n{;]*\\b${name}\\b[^{;]*`).exec(code);
            this.known.set(key, m ? this.type(text, code, m.index, m.index + m[0].length, { ns, uses, file: `${name}.cs`, outer: null }) : null);
        }
        return this.known.get(key);
    }
    type(text, code, from, open, o) {
        const head = code.slice(from, open), m = /\b(class|struct|enum|interface|delegate)\s+(\w+)(<[^>]*>)?\s*(?::\s*([\w.]+))?/.exec(head);
        const t = { ...o, name: m[2], kind: m[1], generic: !!m[3], base: m[4] ?? null, serializable: /\[Serializable\b/.test(head), nested: new Map(), fields: [], names: null };
        if (code[open] !== '{') return t;
        const end = closing(code, open);
        if (t.kind === 'enum') {
            let next = 0; t.names = new Map();
            for (const part of code.slice(open + 1, end).split(',')) {
                const e = /^\s*(?:\[[^\]]*\]\s*)*(\w+)\s*(?:=\s*([\s\S]+))?$/.exec(part);
                if (!e) continue;
                const v = e[2]?.trim(), n = v === undefined ? next : v === 'byte.MaxValue' ? 255 : Number(v.replace(/[uUlL]+$/, ''));
                if (Number.isFinite(n)) { t.names.set(n, e[1]); next = n + 1; }
            }
            return t;
        }
        for (const x of members(code, open + 1, end)) {
            const s = code.slice(x.from, x.to), lead = s.length - s.trimStart().length, start = x.from + lead;
            if (x.block) {
                const n = /^(?:\[[^\n]*\n\s*)*[^(={]*\b(class|struct|enum)\s+(\w+)[^{=(]*\{/.exec(s.trimStart());
                if (n) t.nested.set(n[2], this.type(text, code, start, start + n[0].length - 1, { ...o, outer: t }));
                continue;
            }
            const f = /^((?:\[[\s\S]*?\]\s*\n\s*)*)((?:(?:public|private|protected|internal|static|const|readonly|new|volatile|unsafe|abstract|virtual|override|extern|event|fixed)\s+)*)([\w.]+(?:<[\w.<>, ]+>)?(?:\[[,\]]*)?)\s+(\w+)\s*(?:=(?!>)\s*([\s\S]*))?$/.exec(s.trimStart());
            if (!f || /\b(static|const|readonly|event|fixed|abstract)\b/.test(f[2]) || /\bNonSerialized\b/.test(f[1]) || !(/\bpublic\b/.test(f[2]) || /\bSerializeField\b|\bSerializeReference\b/.test(f[1]))) continue;
            const init = f[5] === undefined ? null : text.slice(x.to - f[5].length, x.to).trim();
            t.fields.push({ name: f[4], type: f[3], init, line: code.slice(0, x.to - (f[5]?.length ?? 0)).split('\n').length, reference: /\bSerializeReference\b/.test(f[1]) });
        }
        return t;
    }
    chain(t) { const out = []; for (let c = t; c; c = this.baseOf(c)) out.unshift(c); return out; }
    /** Is it a Unity object of its own (kept as a pointer), and does it come from the named class? */
    isObject(t) { const c = this.chain(t); return c.some((x) => UNITY_OBJECT.has(x.base?.split('.').pop())); }
    from(t, name) { return this.chain(t).some((c) => c.name === name); }
    /** The fields with a reader each. read = null: Unity cannot save the type, so the file has nothing for it. */
    layout(t) { return (t.layout ??= this.chain(t).flatMap((c) => c.fields.map((f) => ({ ...f, file: c.file, read: this.reader(f, c) }))).filter((f) => f.read)); }

    reader(f, at) {
        const unknown = (why) => () => { throw new Error(`field ${f.name}: ${why}`); };
        if (f.reference) return unknown('kept by reference, not known here');
        const array = /^(.+)\[\]$/.exec(f.type)?.[1] ?? /^(?:System\.Collections\.Generic\.)?List<(.+)>$/.exec(f.type)?.[1];
        if (array) {
            if (/\[\]$|^List</.test(array)) return null;
            const e = PACKED[array] ? null : this.find(array, at), names = e?.kind === 'enum' ? e.names : null, packed = PACKED[array] ?? (names && PACKED[e.base]);
            if (packed) return (r) => { const v = Array.from({ length: r.int() }, () => { const x = packed(r); return names?.get(x) ?? x; }); r.align(); return v; };
            const one = this.reader({ ...f, type: array }, at);
            return one && ((r, w) => { const n = r.int(); if (n < 0 || n > r.end - r.p) throw new Error(`field ${f.name}: ${n} entries`); return Array.from({ length: n }, () => one(r, w)); });
        }
        if (/[<\[,]/.test(f.type)) return /^(Dictionary|HashSet|Action|Func|Nullable|NativeArray|NativeList|IEnumerable|IList|Queue|Stack)</.test(f.type) || /\[,/.test(f.type) ? null : unknown(`type ${f.type}`);
        const short = f.type.split('.').pop(), t = this.find(f.type, at);
        if (!t) return PLAIN[f.type] ?? PLAIN[short] ?? (UNITY_OBJECT.has(short) ? (r, w) => w(r.pointer()) : unknown(`type ${f.type} is not in the decompile`));
        if (t.kind === 'enum') {
            const raw = PLAIN[t.base ?? 'int'] ?? PLAIN.int;
            return (r) => { const v = raw(r); return t.names.get(v) ?? v; };
        }
        if (t.kind === 'interface' || t.kind === 'delegate') return null;
        if (this.isObject(t)) return (r, w) => w(r.pointer());
        if (!t.serializable) return null;
        return (r, w) => Object.fromEntries(this.layout(t).map((x) => [x.name, x.read(r, w)]));
    }
}

// ---- The assets ----

export class Assets {
    constructor(dataDir, classes, name = 'resources.assets') {
        this.classes = classes;
        this.file = openFile(path.join(dataDir, name));
        const scripts = new Map();   // file number -> id -> { ns, name }
        const scriptOf = (s) => {
            if (!scripts.has(s.file)) {
                const map = new Map(), from = s.file === 0 ? this.file : openFile(path.join(dataDir, this.file.files[s.file - 1]));
                for (const o of from.objects.filter((x) => x.cls === 115)) {
                    const r = new Reader(from.b, o.off, o.off + o.size);
                    r.string(); r.int(); r.bytes(16);
                    map.set(o.id, { name: r.string(), ns: r.string() });
                }
                scripts.set(s.file, map);
            }
            return scripts.get(s.file).get(s.id);
        };
        this.all = []; this.byId = new Map();
        for (const o of this.file.objects) {
            const script = o.cls === 114 && this.file.scripts[o.script] ? scriptOf(this.file.scripts[o.script]) : null;
            if (!script) continue;
            const r = new Reader(this.file.b, o.off, o.off + o.size);
            r.pointer(); r.int(); r.pointer();
            const a = { ...o, script, name: r.string(), body: 0, owner: null };
            a.body = r.p;
            this.all.push(a); this.byId.set(o.id, a);
        }
    }
    typeOf(a) { return (a.type ??= this.classes.where.get(a.script.name)?.includes(a.script.ns) ? this.classes.load(a.script.ns, a.script.name) : null); }

    /** { fields: [{ name, value, init, file, line }], error }. An error keeps no values: a wrong layout gives numbers that look right. */
    read(a) {
        if (a.done) return a.done;
        const r = new Reader(this.file.b, a.body, a.off + a.size), fields = [];
        let error = null;
        try {
            const t = this.typeOf(a);
            if (!t) throw new Error(`class ${a.script.ns}.${a.script.name} is not in the decompile`);
            for (const f of this.classes.layout(t)) fields.push({ name: f.name, value: f.read(r, (p) => this.pointed(p)), init: f.init, file: f.file, line: f.line });
            if (r.p !== r.end) throw new Error(`${r.end - r.p} bytes are left, so the class is another version than the file`);
        } catch (e) { error = e.message; }
        return (a.done = { fields: error ? [] : fields, error });
    }
    pointed(p) {
        if (p.id === 0n) return null;
        const a = p.file === 0 ? this.byId.get(p.id) : null;
        return a ? { ref: a.name || a.script.name, id: a.id } : { ref: `object ${p.id} of ${p.file === 0 ? 'this file' : this.file.files[p.file - 1]}` };
    }
    parts(a) { return (this.read(a).fields.find((f) => f.name === 'components')?.value ?? []).map((p) => this.byId.get(p?.id)).filter(Boolean); }
    /** Each part of a prefab learns whose it is. */
    link() {
        if (this.linked) return;
        this.linked = true;
        for (const a of this.all) { const t = this.typeOf(a); if (t && this.classes.from(t, 'PrefabBase')) for (const p of this.parts(a)) p.owner = a; }
    }
}

// ---- Output ----

const num = (s) => { const m = /^\(?(-?[\d.]+(?:[eE]-?\d+)?)\)?[fFdDuUlL]*$/.exec(s.replace(/\s/g, '')); return m ? Number(Math.fround(Number(m[1])).toPrecision(7)) : null; };
/** Does the class's default say another value? null when the two cannot be compared (a call, a list). */
export function differs(value, init) {
    if (init === null) return null;
    const v = /^new \w+\(([^()]*)\)$/.exec(init), many = v?.[1].split(',').map(num);
    if (value && typeof value === 'object' && !Array.isArray(value)) {   // new Cost(0f, 5f): the arguments in the order of the fields
        const own = Object.values(value);
        return many?.length === own.length && many.every((x) => x !== null) && own.every((x) => typeof x === 'number') ? own.some((x, i) => x !== many[i]) : null;
    }
    if (many?.every((x) => x !== null) && Array.isArray(value) && !Array.isArray(value[0]) && value.length >= many.length) return value.some((x, i) => x !== many[many.length === 1 ? 0 : i]);
    if (typeof value === 'number') return num(init) === null ? null : num(init) !== value;
    if (typeof value === 'boolean') return init !== String(value);
    if (typeof value === 'string') return init.startsWith('"') ? init !== JSON.stringify(value) : /^[\w.]+$/.test(init) ? init.split('.').pop() !== value : null;
    return null;
}
const plain = (v) => (v?.ref !== undefined ? v.ref : v?.curve ? v.curve : Array.isArray(v) ? v.map(plain) : v && typeof v === 'object' ? Object.fromEntries(Object.entries(v).map(([k, x]) => [k, plain(x)])) : v);
const HIDDEN = new Set(['active', 'version', 'm_prefabFormat', 'components']);

function rows(assets, a, opts) {
    const got = assets.read(a), want = opts.fields?.split(',').map((x) => x.toLowerCase());
    const fields = got.fields.filter((f) => !HIDDEN.has(f.name) && (!want || want.some((w) => f.name.toLowerCase().includes(w))) && (!opts.differs || differs(f.value, f.init)));
    return { class: a.script.name, asset: a.owner?.name ?? a.name, off: got.fields.some((f) => f.name === 'active' && f.value === false) || undefined, error: got.error ?? undefined,
        values: fields.map((f) => ({ field: f.name, value: plain(f.value), ...(differs(f.value, f.init) ? { classDefault: f.init, at: `${f.file}:${f.line}` } : {}) })) };
}
const lines = (x) => [`${x.asset} [${x.class}]${x.off ? ' SWITCHED OFF' : ''}${x.error ? ` NOT READ: ${x.error}` : ''}`,
    ...x.values.map((v) => `  ${v.field} ${JSON.stringify(v.value)}${v.classDefault ? `   (class ${v.classDefault.replace(/\s+/g, ' ')}, ${v.at})` : ''}`)];

/** The game's own version, for example 1.7.0f1 (not Unity's). */
const gameVersion = (data) => fs.readFileSync(path.join(data, 'globalgamemanagers')).toString('latin1').match(/(?<![\d.])1\.\d+\.\d+f\d+(?!\d)/)?.[0] ?? null;

function decompileOf(version) {
    const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..', '..'), roots = [root];
    try { roots.push(path.resolve(root, /^gitdir:\s*(.+?)[\\/]\.git[\\/]/m.exec(fs.readFileSync(path.join(root, '.git'), 'utf8'))[1])); } catch { /* the main checkout */ }
    const found = roots.map((r) => path.join(r, '..', 'tools', 'decompile', version ?? '?')).find((d) => fs.existsSync(d));
    if (!found) throw new Error(`no decompile of the game's version ${version ?? '(unknown)'}: name one with --decompile`);
    return found;
}

function main(argv) {
    const words = [], opts = {};
    for (let i = 0; i < argv.length; i++) {
        const o = /^--(fields|differs|limit|json|game|decompile)$/.exec(argv[i])?.[1];
        if (!o && argv[i].startsWith('--')) { console.log(USAGE); return argv[i] === '--help' ? 0 : 1; }
        if (!o) words.push(argv[i]); else opts[o] = o === 'differs' || o === 'json' ? true : argv[++i];
    }
    if (!words.length) { console.log(USAGE); return 1; }
    const game = opts.game ?? process.env.CSII_INSTALLATIONPATH;
    if (!game) throw new Error('where is the game? Set CSII_INSTALLATIONPATH or give --game');
    const data = path.join(game, 'Cities2_Data'), assets = new Assets(data, new Classes(opts.decompile ?? decompileOf(gameVersion(data))));
    const count = (all) => [...all.reduce((m, a) => m.set(a.script.name, (m.get(a.script.name) ?? 0) + 1), new Map())].sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0]));
    const [what, text = ''] = words, has = (s) => s.toLowerCase().includes(text.toLowerCase());
    if (what === 'classes') { for (const [n, k] of count(assets.all).filter(([n]) => has(n))) console.log(`${n} ${k}`); return 0; }
    if (what === 'check') {
        const bad = assets.all.filter((a) => assets.read(a).error);
        console.log(`${assets.all.length - bad.length} of ${assets.all.length} assets read to the last byte`);
        for (const [n, k] of count(bad)) console.log(`  not read: ${n} ${k}: ${assets.read(bad.find((a) => a.script.name === n)).error}`);
        return 0;
    }
    assets.link();
    const same = (a, b) => a.toLowerCase() === b.toLowerCase();
    let found = assets.all.filter((a) => same(a.script.name, what) || same(a.script.name, `${what}Prefab`)).filter((a) => has(a.owner?.name ?? a.name));
    if (!found.length) found = assets.all.filter((a) => !a.owner && same(a.name, what)).flatMap((a) => [a, ...assets.parts(a)]);
    if (!found.length) {
        const like = (s) => s.toLowerCase().includes(what.toLowerCase()), kinds = count(assets.all).map(([n]) => n).filter(like), near = [...new Set(assets.all.filter((a) => !a.owner && like(a.name)).map((a) => a.name))];
        throw new Error(`no class and no asset '${what}'${text ? ` with '${text}'` : ''}${kinds.length ? `. Classes: ${kinds.slice(0, 20).join(', ')}` : ''}${near.length ? `. Assets with it in their name: ${near.slice(0, 20).join(', ')}${near.length > 20 ? `, ${near.length - 20} more` : ''}` : ''}`);
    }
    const limit = Number(opts.limit ?? 20), out = found.slice(0, limit).map((a) => rows(assets, a, opts));
    if (opts.json) console.log(JSON.stringify(out, null, 1)); else for (const x of out) if (x.error || x.values.length || !(opts.differs || opts.fields)) console.log(lines(x).join('\n'));
    if (found.length > limit) console.error(`${limit} of ${found.length}: more text, or --limit ${found.length}`);
    return out.some((x) => x.error) ? 1 : 0;
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
    try { process.exitCode = main(process.argv.slice(2)); } catch (e) { console.error(`asset-values: ${e.message}`); process.exitCode = 1; }
}
