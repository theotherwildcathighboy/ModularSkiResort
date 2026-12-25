#!/usr/bin/env node
// tbar-look-meshes.mjs: the exported T-bar meshes as one small file for the look test (bridge op `tbar`, R342-TBAR-PLAN.md section 1.1).
//   node tools/testbridge/tbar-look-meshes.mjs <asset import folder> <out file>
// The import folder is `assets/import` of the checkout that holds the exported FBX files (chairs/O/SkiTBar*, towers/P/SkiTBar*). Nothing is
// imported into the game: the look test builds plain runtime meshes from the file. A dev tool, never part of a build.
// It reads LOD0, takes the vertices to the game frame (meters, y up, +Z = travel, +X = the outer side), splits each mesh by the part of the
// shared map its triangles point at (one flat color each) and the towers by their bones (Root, TrainFront, TrainBack). It stops when a
// mesh does not match the bounds or the triangle count of its export manifest.
// File: "TBLK", int32 version 1, int32 meshes; per mesh: string name, int32 groups; per group: string color key, 3 float32 sRGB, int32
// corners, then per corner 6 float32 (position, normal). Strings: BinaryReader's (length byte, latin1). Every 3 corners are one triangle.
import fs from 'node:fs';
import path from 'node:path';
import zlib from 'node:zlib';

const [importDir, outFile] = process.argv.slice(2);
if (!importDir || !outFile) {
    console.error('usage: node tools/testbridge/tbar-look-meshes.mjs <asset import folder> <out file>');
    process.exit(2);
}

/** The binary FBX tree: [{name, props, kids}]. */
function parseFbx(file) {
    const b = fs.readFileSync(file);
    if (b.toString('latin1', 0, 18) !== 'Kaydara FBX Binary') throw new Error(`${file}: not a binary FBX`);
    const big = b.readUInt32LE(23) >= 7500;
    let p = 27;
    const u = () => { const v = big ? Number(b.readBigUInt64LE(p)) : b.readUInt32LE(p); p += big ? 8 : 4; return v; };
    const READ = {
        f: [4, (d, o) => d.readFloatLE(o)], d: [8, (d, o) => d.readDoubleLE(o)], i: [4, (d, o) => d.readInt32LE(o)],
        l: [8, (d, o) => Number(d.readBigInt64LE(o))], b: [1, (d, o) => d[o]],
    };
    function prop() {
        const t = String.fromCharCode(b[p++]);
        const at = p;
        switch (t) {
            case 'Y': p += 2; return b.readInt16LE(at);
            case 'C': p += 1; return b[at];
            case 'I': p += 4; return b.readInt32LE(at);
            case 'F': p += 4; return b.readFloatLE(at);
            case 'D': p += 8; return b.readDoubleLE(at);
            case 'L': p += 8; return Number(b.readBigInt64LE(at));
            case 'S': case 'R': { const n = b.readUInt32LE(at); p = at + 4 + n; return b.toString('latin1', at + 4, p); }
            default: {
                if (!READ[t]) throw new Error(`${file}: property type ${t}`);
                const n = b.readUInt32LE(at), packed = b.readUInt32LE(at + 4), size = b.readUInt32LE(at + 8);
                p = at + 12 + size;
                const raw = b.subarray(at + 12, p), d = packed ? zlib.inflateSync(raw) : raw;
                return Array.from({ length: n }, (_, k) => READ[t][1](d, k * READ[t][0]));
            }
        }
    }
    function node() {
        const end = u(), count = u();
        u();
        const len = b[p++], name = b.toString('latin1', p, p + len);
        p += len;
        if (end === 0) return null;
        const props = [], kids = [];
        for (let i = 0; i < count; i++) props.push(prop());
        while (p < end) { const k = node(); if (!k) break; kids.push(k); }
        p = end;
        return { name, props, kids };
    }
    const out = [];
    for (let n; p < b.length - 160 && (n = node());) out.push(n);
    return out;
}

const kid = (n, name) => n.kids.find(k => k.name === name);
const arr = (n, name) => kid(n, name)?.props[0];

// The parts of the shared maps (assets/blender/lift_tbar_finish.py TOWER_PLACES, CARRIER_PLACES), pixels from the top left, and flat colors.
const TOWER = { size: 1024, rest: 'galv', places: [
    ['paint', 25, 575, 115, 870], ['pad', 190, 802, 282, 1012], ['pad', 464, 802, 558, 1012], ['hazard', 187, 779, 561, 796],
    ['plate', 472, 392, 492, 448], ['concrete', 518, 700, 554, 766], ['black', 367, 876, 379, 930]] };
const HANGER = { size: 512, rest: 'galv', places: [['alu', 224, 370, 288, 505], ['galv', 224, 292, 288, 362], ['black', 376, 290, 444, 380]] };
const STICK = { size: 512, rest: 'black', places: [['pad', 80, 292, 150, 380], ['black', 164, 310, 214, 360]] };
const COLORS = {
    paint: [0.25, 0.26, 0.275], pad: [0.85, 0.25, 0.10], hazard: [0.85, 0.65, 0.08], plate: [0.85, 0.85, 0.85], concrete: [0.55, 0.54, 0.52],
    galv: [0.55, 0.55, 0.56], alu: [0.70, 0.71, 0.72], black: [0.06, 0.06, 0.065],
};
const MESHES = [
    ['chairs/O', 'SkiTBarHangerA', HANGER], ['chairs/O', 'SkiTBarStickA', STICK],
    ['towers/P', 'SkiTBarTower41A', TOWER], ['towers/P', 'SkiTBarTower44A', TOWER], ['towers/P', 'SkiTBarTower48A', TOWER],
];

function colorOf(map, u, v) {
    const x = u * map.size, y = (1 - v) * map.size, slack = 1.5;
    for (const [key, x0, y0, x1, y1] of map.places)
        if (x >= x0 - slack && x <= x1 + slack && y >= y0 - slack && y <= y1 + slack) return key;
    return map.rest;
}

/** One exported mesh: Map part -> Map color -> [corner floats]. */
function load(dir, name, map) {
    const folder = path.join(importDir, dir, name);
    const manifest = JSON.parse(fs.readFileSync(path.join(folder, `${name}.manifest.json`), 'utf8'));
    const objects = parseFbx(path.join(folder, `${name}.fbx`)).find(n => n.name === 'Objects').kids;
    const geo = objects.filter(n => n.name === 'Geometry');
    if (geo.length !== 1) throw new Error(`${name}: ${geo.length} geometries`);
    const g = geo[0], verts = arr(g, 'Vertices'), poly = arr(g, 'PolygonVertexIndex');
    const nl = kid(g, 'LayerElementNormal'), nrm = arr(nl, 'Normals'), nIdx = arr(nl, 'NormalsIndex');
    const ul = kid(g, 'LayerElementUV'), uv = arr(ul, 'UV'), uIdx = arr(ul, 'UVIndex');
    if (arr(nl, 'MappingInformationType') !== 'ByPolygonVertex' || arr(ul, 'MappingInformationType') !== 'ByPolygonVertex')
        throw new Error(`${name}: normals or UVs are not per corner`);
    const boneOf = new Map();
    for (const d of objects.filter(n => n.name === 'Deformer' && n.props[2] === 'Cluster')) {
        const bone = d.props[1].split('\0')[0], idx = arr(d, 'Indexes') ?? [], w = arr(d, 'Weights') ?? [];
        idx.forEach((v, k) => { if (w[k] > 0.5) boneOf.set(v, bone); });
    }
    // The file is in centimeters, y up. FBX is right-handed and the game left-handed: one axis turns over. Which one is what the
    // manifest's bounds say (checked below).
    const want = manifest.bounds_game;
    let best = null;
    for (const sx of [1, -1]) for (const sz of [1, -1]) {
        const min = [1e9, 1e9, 1e9], max = [-1e9, -1e9, -1e9];
        for (let i = 0; i < verts.length; i += 3)
            [sx * verts[i] / 100, verts[i + 1] / 100, sz * verts[i + 2] / 100].forEach((c, k) => { min[k] = Math.min(min[k], c); max[k] = Math.max(max[k], c); });
        const err = Math.max(...min.map((c, k) => Math.abs(c - want.min[k])), ...max.map((c, k) => Math.abs(c - want.max[k])));
        // a mesh that is symmetric across an axis fits both ways: the mirror case (one axis turned) comes first, X before Z
        const rank = err + (sx * sz === -1 ? 0 : 1e-3) + (sx === -1 ? 0 : 1e-4);
        if (!best || rank < best.rank) best = { sx, sz, err, rank };
    }
    if (best.err > 0.002) throw new Error(`${name}: the bounds differ from the manifest by ${best.err.toFixed(4)} m`);
    const at = i => [best.sx * verts[3 * i] / 100, verts[3 * i + 1] / 100, best.sz * verts[3 * i + 2] / 100];
    const normal = c => { const k = 3 * (nIdx ? nIdx[c] : c); return [best.sx * nrm[k], nrm[k + 1], best.sz * nrm[k + 2]]; };
    const parts = new Map();
    let tris = 0, face = [];
    const emit = corners => {
        const [a, b, c] = corners.map(q => at(q.v)), n = corners.map(q => normal(q.c));
        const e = b.map((x, k) => x - a[k]), f = c.map((x, k) => x - a[k]);
        const cross = [e[1] * f[2] - e[2] * f[1], e[2] * f[0] - e[0] * f[2], e[0] * f[1] - e[1] * f[0]];
        const facing = cross.reduce((s, x, k) => s + x * (n[0][k] + n[1][k] + n[2][k]), 0);
        const order = facing >= 0 ? [0, 1, 2] : [0, 2, 1];   // the front side is where the normals point
        const mu = corners.reduce((s, q) => s + uv[2 * uIdx[q.c]], 0) / 3, mv = corners.reduce((s, q) => s + uv[2 * uIdx[q.c] + 1], 0) / 3;
        const part = boneOf.size ? boneOf.get(corners[0].v) ?? 'Root' : '';
        const key = colorOf(map, mu, mv);
        if (!parts.has(part)) parts.set(part, new Map());
        const colors = parts.get(part);
        if (!colors.has(key)) colors.set(key, []);
        for (const k of order) colors.get(key).push(...[a, b, c][k], ...n[k]);
        tris++;
    };
    poly.forEach((raw, c) => {
        face.push({ v: raw < 0 ? ~raw : raw, c });
        if (raw >= 0) return;
        for (let k = 1; k + 1 < face.length; k++) emit([face[0], face[k], face[k + 1]]);
        face = [];
    });
    if (tris !== manifest.tris.LOD0) throw new Error(`${name}: ${tris} triangles, the manifest says ${manifest.tris.LOD0}`);
    return { parts, tris, best };
}

const chunks = [];
const int = v => { const b = Buffer.alloc(4); b.writeInt32LE(v); chunks.push(b); };
const floats = a => { const b = Buffer.alloc(4 * a.length); a.forEach((v, i) => b.writeFloatLE(v, 4 * i)); chunks.push(b); };
const str = s => { if (s.length > 127) throw new Error(s); chunks.push(Buffer.from([s.length]), Buffer.from(s, 'latin1')); };

const rows = [];
for (const [dir, name, map] of MESHES) {
    const { parts, tris, best } = load(dir, name, map);
    for (const [part, colors] of parts) rows.push([part ? `${name}/${part}` : name, colors]);
    const list = [...parts].map(([part, c]) => `${part || 'all'}: ${[...c].map(([k, v]) => `${k} ${v.length / 18}`).join(', ')}`).join(' | ');
    console.log(`${name}: ${tris} triangles, bounds within ${(best.err * 1000).toFixed(1)} mm (x ${best.sx}, z ${best.sz}); ${list}`);
}
chunks.push(Buffer.from('TBLK', 'latin1'));
int(1);
int(rows.length);
for (const [name, colors] of rows) {
    str(name);
    int(colors.size);
    for (const [key, data] of colors) {
        str(key);
        floats(COLORS[key]);
        int(data.length / 6);
        floats(data);
    }
}
fs.mkdirSync(path.dirname(path.resolve(outFile)), { recursive: true });
fs.writeFileSync(outFile, Buffer.concat(chunks));
console.log(`${path.resolve(outFile)}: ${rows.length} meshes, ${fs.statSync(outFile).size} bytes`);
