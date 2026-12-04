#!/usr/bin/env node
// anim-clips.cjs - reads the game's human animation clips offline and measures the stance: foot spread, knee flex, pelvis
// height, hands (the boarder stance research, 2026-12-04).
//
// Input: a folder of extracted `.Animation` files. The clips live in Content/Game/Blob_Didimo.cok (a ZIP). Extract the human
// ones (no prop clips, whose names hold "%23") in PowerShell 5.1:
//   Add-Type -AssemblyName System.IO.Compression.FileSystem; $z = [IO.Compression.ZipFile]::OpenRead("<game>\Cities2_Data\Content\Game\Blob_Didimo.cok");
//   $z.Entries | ? { $_.FullName -match '^(Male|Female)_[^%]*\.Animation$' } | % { [IO.Compression.ZipFileExtensions]::ExtractToFile($_, "<dir>\$($_.Name)", $true) }; $z.Dispose()
//
// Usage:
//   node tools/anim-clips.cjs <dir> survey [name regex]        per clip: the widest planted lateral stance and its knees
//   node tools/anim-clips.cjs <dir> frame <clip prefix> <f>    one frame in detail
//   node tools/anim-clips.cjs <dir> blend <base> <fb> <partner> <fp> <w>   a Body0I-style blend estimate (nlerp per bone)
//
// Format (Colossal.Core 1.7.0f1, Colossal.Animations.IOExtensions.ReadAnimationClip): u16 version; int32[] bone hierarchy (parent
// per bone); string name; int32 type; int32 layer; int32[] shapeIndices; int32[] boneIndices (skeleton bone per animated slot);
// int32 frameCount; int32 frameRate; float3 positionMin; float3 positionRange; int32 element count; int32 byte size; ZSTD data.
// The data is filtered (NativeCompression.FilterDataBeforeWrite, native): measured here as a byte transposition by the 12-byte
// element (all byte 0, then all byte 1, ...) with a running byte delta over the whole stream. Elements: Animation.Element
// (AnimationEncoding: 16-bit positions in the min/range box, a smallest-three 15-bit quaternion), index
// (frame x slots + slot) x shapes + shape.
// Clips are ADDITIVE on the rest pose (Male_RestPose): local position = rest + clip, local rotation = rest x clip. Checked: the rest
// skeleton is left/right symmetric (thigh 0.414 m, shin 0.402 m), Squats keeps the ankles planted at y 0.08 while the pelvis drops
// 0.93 -> 0.65, and Skateboarding_Gliding's feet match the in-game measurement (about +-0.07 m along the board).
// Bones (Male skeleton, 147): 1 pelvis, 6 head, 7 / 8 eyes, 89-92 left arm to hand, 113-116 right arm to hand, 137-141 left leg
// (thigh, shin, ankle, toe, toe end), 142-146 right leg. Body faces +z. Female clips carry the same data; measured on the male
// skeleton.

const fs = require('fs');
const path = require('path');
const zlib = require('zlib');

function reader(buf) {
  let o = 0;
  return {
    u16() { const v = buf.readUInt16LE(o); o += 2; return v; },
    i32() { const v = buf.readInt32LE(o); o += 4; return v; },
    f32() { const v = buf.readFloatLE(o); o += 4; return v; },
    str() { let len = 0, shift = 0, b; do { b = buf[o++]; len |= (b & 0x7f) << shift; shift += 7; } while (b & 0x80); const s = buf.toString('utf8', o, o + len); o += len; return s; },
    bytes(n) { const s = buf.subarray(o, o + n); o += n; return s; },
  };
}
const i32arr = (r) => { const n = r.i32(), a = new Array(n); for (let i = 0; i < n; i++) a[i] = r.i32(); return a; };

function unfilter(b, stride) {
  const d = Buffer.from(b);
  for (let i = 1; i < d.length; i++) d[i] = (d[i] + d[i - 1]) & 0xff;
  const n = d.length / stride, out = Buffer.alloc(d.length);
  for (let i = 0; i < n; i++) for (let k = 0; k < stride; k++) out[i * stride + k] = d[k * n + i];
  return out;
}

function readClip(file) {
  const r = reader(fs.readFileSync(file));
  r.u16();
  const a = { hierarchy: i32arr(r), name: r.str(), type: r.i32(), layer: r.i32(), shapeIndices: i32arr(r), boneIndices: i32arr(r) };
  a.frameCount = r.i32();
  a.frameRate = r.i32();
  a.posMin = [r.f32(), r.f32(), r.f32()];
  a.posRange = [r.f32(), r.f32(), r.f32()];
  a.count = r.i32();
  a.data = unfilter(zlib.zstdDecompressSync(r.bytes(r.i32())), 12);
  a.shapes = a.shapeIndices.length || 1;
  a.frames = Math.round(a.count / (a.boneIndices.length * a.shapes));
  a.inv = new Array(a.hierarchy.length).fill(-1);
  a.boneIndices.forEach((b, j) => { if (b < a.inv.length) a.inv[b] = j; });
  return a;
}

function sample(a, slot, frame, shape = 0) {
  const o = ((frame * a.boneIndices.length + slot) * a.shapes + shape) * 12;
  const pxy = a.data.readUInt32LE(o), pzr = a.data.readUInt32LE(o + 4), rot = a.data.readUInt32LE(o + 8);
  const pos = [pxy & 0xffff, pxy >>> 16, pzr & 0xffff].map((v, i) => a.posMin[i] + (v / 65535) * a.posRange[i]);
  const f = [pzr >>> 16, rot & 0x7fff, (rot >>> 15) & 0x7fff].map((p) => (((p & 16383) - (p & 16384)) / 16383) * 0.70710677);
  const w = Math.sqrt(Math.max(0, 1 - (f[0] * f[0] + f[1] * f[1] + f[2] * f[2])));
  const i = rot >>> 30;
  const q = i === 0 ? [w, f[0], f[1], f[2]] : i === 1 ? [f[0], w, f[1], f[2]] : i === 2 ? [f[0], f[1], w, f[2]] : [f[0], f[1], f[2], w];
  return { pos, q };
}

const qmul = (a, b) => [a[3] * b[0] + a[0] * b[3] + a[1] * b[2] - a[2] * b[1], a[3] * b[1] - a[0] * b[2] + a[1] * b[3] + a[2] * b[0],
  a[3] * b[2] + a[0] * b[1] - a[1] * b[0] + a[2] * b[3], a[3] * b[3] - a[0] * b[0] - a[1] * b[1] - a[2] * b[2]];
const qrot = (q, v) => { const p = qmul(qmul(q, [v[0], v[1], v[2], 0]), [-q[0], -q[1], -q[2], q[3]]); return [p[0], p[1], p[2]]; };
const nlerp = (a, b, w) => { const s = a[0] * b[0] + a[1] * b[1] + a[2] * b[2] + a[3] * b[3] < 0 ? -1 : 1; const q = a.map((v, i) => v * (1 - w) + s * b[i] * w); const n = Math.hypot(...q); return q.map((v) => v / n); };
const sub = (a, b) => [a[0] - b[0], a[1] - b[1], a[2] - b[2]];
const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
const len = (a) => Math.sqrt(dot(a, a));
const deg = (r) => (r * 180) / Math.PI;

/** Model-space bones of a clip frame, optionally blended toward a partner frame at weight w. */
function pose(rest, a, fa, b = null, fb = 0, w = 0) {
  const H = a.hierarchy, out = [];
  const delta = (c, f, bone) => (c && c.inv[bone] >= 0 ? sample(c, c.inv[bone], f) : { pos: [0, 0, 0], q: [0, 0, 0, 1] });
  for (let bone = 0; bone < H.length; bone++) {
    const r = sample(rest, bone, 0);
    let d = delta(a, fa, bone);
    if (b && w > 0) { const e = delta(b, fb, bone); d = { pos: d.pos.map((v, i) => v * (1 - w) + e.pos[i] * w), q: nlerp(d.q, e.q, w) }; }
    const pos = r.pos.map((v, i) => v + d.pos[i]), q = qmul(r.q, d.q);
    if (H[bone] < 0) { out.push({ pos, q }); continue; }
    const p = out[H[bone]], rr = qrot(p.q, pos);
    out.push({ pos: p.pos.map((v, i) => v + rr[i]), q: qmul(p.q, q) });
  }
  return out;
}

const flex = (P, t, k, an) => { const a = sub(P[t].pos, P[k].pos), b = sub(P[an].pos, P[k].pos); return 180 - deg(Math.acos(Math.max(-1, Math.min(1, dot(a, b) / (len(a) * len(b)))))); };

/** The stance of a pose in the body frame (lateral = the hip axis): foot half spread along it and fore-aft, knees, pelvis. */
function stance(P) {
  const la = P[139].pos, ra = P[144].pos, d = sub(ra, la), hip = sub(P[142].pos, P[137].pos);
  const n = Math.hypot(hip[0], hip[2]), lat = [hip[0] / n, 0, hip[2] / n];
  const lateral = Math.abs(dot(d, lat)) / 2, foreAft = Math.sqrt(Math.max(0, d[0] * d[0] + d[2] * d[2] - (2 * lateral) ** 2)) / 2;
  const low = Math.min(la[1], ra[1]);
  return { lateral, foreAft, dy: Math.abs(la[1] - ra[1]), ankleY: low, knees: [flex(P, 137, 138, 139), flex(P, 142, 143, 144)], pelvis: P[1].pos[1] - low };
}

const fmt = (s) => `feet lateral +-${s.lateral.toFixed(3)} fore-aft +-${s.foreAft.toFixed(3)} | ankles y ${s.ankleY.toFixed(2)} dy ${s.dy.toFixed(2)} | knees ${s.knees.map((k) => k.toFixed(0)).join('/')} deg | pelvis ${s.pelvis.toFixed(2)} m`;

function main() {
  const [dir, cmd, ...args] = process.argv.slice(2);
  if (!dir || !cmd) { console.log('usage: node tools/anim-clips.cjs <dir> survey [regex] | frame <clip> <f> | blend <base> <fb> <partner> <fp> <w>'); process.exit(2); }
  const files = fs.readdirSync(dir).filter((n) => n.endsWith('.Animation'));
  const open = (prefix) => { const f = files.find((n) => n.startsWith(prefix)); if (!f) throw new Error('no clip ' + prefix); return readClip(path.join(dir, f)); };
  const rest = open('Male_RestPose');
  if (cmd === 'survey') {
    const re = new RegExp(args[0] || '^Male_');
    const rows = [];
    for (const f of files) {
      if (!re.test(f) || f.includes('RestPose')) continue;
      const a = readClip(path.join(dir, f));
      if (a.inv[139] < 0) continue;
      let best = null, inWindow = 0;
      for (let fr = 0; fr < a.frames; fr++) {
        const s = stance(pose(rest, a, fr));
        if (s.dy > 0.05 || s.ankleY > 0.13 || s.foreAft > 0.08) continue;   // both feet on the ground, side by side
        if (s.lateral >= 0.18 && s.lateral <= 0.30 && Math.min(...s.knees) >= 20) inWindow++;
        if (!best || s.lateral > best.lateral) best = { ...s, f: fr };
      }
      rows.push({ name: a.name.replace(/_[0-9a-f]{32}$/, ''), frames: a.frames, best, inWindow });
    }
    rows.sort((x, y) => (y.best ? y.best.lateral : 0) - (x.best ? x.best.lateral : 0));
    for (const r of rows) console.log(r.name.padEnd(50), String(r.frames).padStart(5), 'frames |', r.best ? `widest f${r.best.f}: ${fmt(r.best)} | ${r.inWindow} frames at +-0.18..0.30 with knees >= 20` : 'no planted side-by-side frame');
  } else if (cmd === 'frame') {
    const a = open(args[0]);
    console.log(a.name, `${a.frames} frames at ${a.frameRate} fps |`, fmt(stance(pose(rest, a, +args[1] || 0))));
  } else if (cmd === 'blend') {
    const a = open(args[0]), b = open(args[2]);
    console.log(`${args[0]} f${args[1]} + ${args[2]} f${args[3]} w ${args[4]} |`, fmt(stance(pose(rest, a, +args[1], b, +args[3], +args[4]))));
  }
}

if (require.main === module) main();
module.exports = { readClip, pose, stance };
