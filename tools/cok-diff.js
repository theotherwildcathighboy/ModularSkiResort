#!/usr/bin/env node
/*
 * cok-diff.js - gate COKDIFF: what changed for the player between two packed .cok files, per prefab of tools/shipped-prefabs.json.
 * Mesh letters (REPOINTED), geometry bytes, texture maps (VT header pixels, bytes), manifest remarks from the ASSETPIN rules.
 * Prints a "visible changes" markdown table, REMOVED / DOWNGRADED rows first. Reads entries on demand (ZIP and ZIP64, stored and deflate).
 * Usage: node tools/cok-diff.js <old.cok> <new.cok> [--out <file.md>] [--strict] [--old-label t] [--new-label t] | --self-test
 */
"use strict";
const fs = require("fs");
const os = require("os");
const path = require("path");
const zlib = require("zlib");
const crypto = require("crypto");

// ------------------------------------------------------------------------------------------------------------------ ZIP reader
function openZip(file) {
  const fd = fs.openSync(file, "r");
  const size = fs.fstatSync(fd).size;
  const rd = (pos, len) => { const b = Buffer.alloc(len); fs.readSync(fd, b, 0, len, pos); return b; };
  const tailLen = Math.min(size, 70000);
  const tail = rd(size - tailLen, tailLen);
  let e = -1;
  for (let i = tail.length - 22; i >= 0; i--) if (tail.readUInt32LE(i) === 0x06054b50) { e = i; break; }
  if (e < 0) throw new Error("not a ZIP file (no end-of-central-directory record)");
  let count = tail.readUInt16LE(e + 10), cdSize = tail.readUInt32LE(e + 12), cdOff = tail.readUInt32LE(e + 16);
  if (count === 0xffff || cdOff === 0xffffffff) {
    const loc = e - 20;
    if (loc >= 0 && tail.readUInt32LE(loc) === 0x07064b50) {
      const z = rd(Number(tail.readBigUInt64LE(loc + 8)), 56);
      count = Number(z.readBigUInt64LE(32)); cdSize = Number(z.readBigUInt64LE(40)); cdOff = Number(z.readBigUInt64LE(48));
    }
  }
  const cd = rd(cdOff, cdSize);
  const entries = new Map();
  let p = 0;
  for (let n = 0; n < count; n++) {
    if (cd.readUInt32LE(p) !== 0x02014b50) throw new Error("bad central directory entry " + n);
    const method = cd.readUInt16LE(p + 10), crc = cd.readUInt32LE(p + 16);
    let cs = cd.readUInt32LE(p + 20), us = cd.readUInt32LE(p + 24), local = cd.readUInt32LE(p + 42);
    const nl = cd.readUInt16LE(p + 28), el = cd.readUInt16LE(p + 30), cl = cd.readUInt16LE(p + 32);
    const name = cd.toString("utf8", p + 46, p + 46 + nl);
    if (us === 0xffffffff || cs === 0xffffffff || local === 0xffffffff) {
      let x = p + 46 + nl; const end = x + el;
      while (x + 4 <= end) {
        const id = cd.readUInt16LE(x), len = cd.readUInt16LE(x + 2);
        if (id === 1) {
          let o = x + 4;
          if (us === 0xffffffff) { us = Number(cd.readBigUInt64LE(o)); o += 8; }
          if (cs === 0xffffffff) { cs = Number(cd.readBigUInt64LE(o)); o += 8; }
          if (local === 0xffffffff) { local = Number(cd.readBigUInt64LE(o)); }
        }
        x += 4 + len;
      }
    }
    entries.set(name, { name, method, crc, cs, us, local });
    p += 46 + nl + el + cl;
  }
  const dataAt = (en) => { const lh = rd(en.local, 30); return en.local + 30 + lh.readUInt16LE(26) + lh.readUInt16LE(28); };
  /** The entry's bytes; with `max`, only the first `max` bytes (a partial inflate: the header of a large texture). */
  function read(name, max) {
    const en = entries.get(name);
    if (!en) return null;
    const at = dataAt(en);
    if (max) {
      const raw = rd(at, Math.min(en.cs, Math.max(max * 4, 4096)));
      if (en.method === 0) return raw.subarray(0, Math.min(raw.length, max, en.us));
      return zlib.inflateRawSync(raw, { finishFlush: zlib.constants.Z_SYNC_FLUSH }).subarray(0, max);
    }
    const raw = rd(at, en.cs);
    if (en.method === 0) return raw;
    if (en.method === 8) return zlib.inflateRawSync(raw);
    throw new Error("unsupported compression method " + en.method + " for " + name);
  }
  return { file, names: [...entries.keys()], entries, read, close: () => fs.closeSync(fd) };
}

// ------------------------------------------------------------------------------------------------------------------ model
const MESH_RE = /^(.*) Mesh_[0-9a-f]{32}\.Prefab$/;
const stripHash = (n) => n.replace(/_[0-9a-f]{32}(\.[A-Za-z]+)$/, "$1");
const sha1 = (b) => crypto.createHash("sha1").update(b).digest("hex");

/** Role / texture-id pairs of a Surface asset: a length-prefixed "_Name" followed by 0xff and a 16-byte id. */
function surfaceRefs(b) {
  const out = [];
  for (let i = 0; i + 18 < b.length; i++) {
    const len = b[i];
    if (len < 4 || len > 40 || b[i + 1] !== 0x5f || i + 1 + len >= b.length || b[i + 1 + len] !== 0xff) continue;
    const name = b.toString("latin1", i + 1, i + 1 + len);
    if (!/^_[A-Za-z0-9]+$/.test(name)) continue;
    const id = b.subarray(i + 2 + len, i + 18 + len).toString("hex");
    if (id.length === 32 && !/^0+$/.test(id)) out.push({ role: name, id });
  }
  return out;
}

/** VT texture header (after "01 00 ff" + 16-byte id): width and height as u16 LE at +4 and +6. */
function vtDims(head) {
  if (!head || head.length < 19 + 8) return null;
  const w = head.readUInt16LE(19 + 4), h = head.readUInt16LE(19 + 6);
  const pow2 = (v) => v >= 4 && v <= 16384 && (v & (v - 1)) === 0;
  return pow2(w) && pow2(h) ? { w, h } : null;
}

function cokModel(zip, shipped) {
  const cidEntry = new Map();
  for (const n of zip.names) {
    if (!n.endsWith(".cid")) continue;
    const b = zip.read(n);
    if (b) cidEntry.set(b.toString("utf8").trim().toLowerCase(), n.slice(0, -4));
  }
  const cache = new Map();
  const memo = (k, f) => { if (!cache.has(k)) cache.set(k, f()); return cache.get(k); };
  const text = (n) => memo("t:" + n, () => zip.read(n).toString("utf8"));
  const refs = (t) => [...t.matchAll(/CID:([0-9a-f]{32})/gi)].map((m) => m[1].toLowerCase());

  // texture id -> VTTexture entry (the id sits in the VT header)
  const vtById = new Map();
  for (const n of zip.names) {
    if (!n.endsWith(".VTTexture")) continue;
    const head = zip.read(n, 40);
    if (head && head.length >= 19) vtById.set(head.subarray(3, 19).toString("hex"), n);
  }
  const texInfo = (n) => memo("v:" + n, () => {
    const en = zip.entries.get(n);
    const head = zip.read(n, 40);
    return { entry: n, key: stripHash(path.posix.basename(n)), size: en.us, crc: en.crc, dims: vtDims(head), head };
  });
  const pixelHash = (n) => memo("p:" + n, () => sha1(zip.read(n).subarray(n.endsWith(".VTSurface") ? 18 : 19)));

  function meshInfo(prefabEntry, lod) {
    const t = text(prefabEntry);
    const geoRef = /"m_GeometryAsset":\s*\$fstrref:"CID:([0-9a-f]{32})"/i.exec(t);
    const geoName = geoRef ? cidEntry.get(geoRef[1].toLowerCase()) : null;
    const geoEn = geoName ? zip.entries.get(geoName) : null;
    const surfs = [];
    const sm = /"m_SurfaceAssets":\s*\{[\s\S]*?"\$rcontent":\s*\[([\s\S]*?)\]/i.exec(t);
    if (sm) {
      for (const m of sm[1].matchAll(/CID:([0-9a-f]{32})/gi)) {
        const sn = cidEntry.get(m[1].toLowerCase());
        if (!sn || !zip.entries.has(sn)) { surfs.push({ name: null, roles: new Map(), vt: null }); continue; }
        const roles = new Map();
        for (const r of surfaceRefs(zip.read(sn))) {
          const vt = vtById.get(r.id);
          if (!roles.has(r.role)) roles.set(r.role, vt ? texInfo(vt) : null);
        }
        const vsName = "StreamingData~/VT/" + path.posix.basename(sn).replace(/\.Surface$/, ".VTSurface");
        const vs = zip.entries.get(vsName);
        surfs.push({ name: stripHash(sn), roles, vt: vs ? { entry: vsName, size: vs.us, crc: vs.crc } : null });
      }
    }
    return {
      name: (MESH_RE.exec(prefabEntry) || [null, prefabEntry])[1], lod,
      geo: geoEn ? { name: geoName, size: geoEn.us, crc: geoEn.crc } : null, surfaces: surfs,
    };
  }

  function prefabModel(s) {
    const entry = [s.name + ".Prefab", s.file ? path.posix.basename(s.file) : null].filter(Boolean).map((x) => x.toLowerCase())
      .map((x) => zip.names.find((n) => n.toLowerCase() === x)).find(Boolean);
    if (!entry) return null;
    const t = text(entry);
    const meshes = [];
    const seen = new Set();
    const visit = (prefabEntry, lod) => {
      if (seen.has(prefabEntry)) return;
      seen.add(prefabEntry);
      meshes.push(meshInfo(prefabEntry, lod));
      const lm = /"m_LodMeshes":\s*\{[\s\S]*?"\$rcontent":\s*\[([\s\S]*?)\]/i.exec(text(prefabEntry));
      if (lm) {
        let k = 1;
        for (const id of refs(lm[1])) { const n = cidEntry.get(id); if (n && MESH_RE.test(n)) visit(n, lod + k++); }
      }
    };
    if (/"m_GeometryAsset":\s*\$fstrref:"CID:/i.test(t)) visit(entry, 0);
    for (const id of refs(t)) { const n = cidEntry.get(id); if (n && MESH_RE.test(n)) visit(n, 0); }
    return { name: s.name, entry, crc: zip.entries.get(entry).crc, size: zip.entries.get(entry).us, meshes };
  }

  const prefabs = new Map();
  for (const s of shipped) { const m = prefabModel(s); if (m) prefabs.set(s.name, m); }
  return { prefabs, pixelHash, zip };
}

// ------------------------------------------------------------------------------------------------------------------ diff
const MAP_NAME = { _BaseColorMap: "BaseColor", _NormalMap: "Normal", _MaskMap: "MaskMap", _ControlMask: "ControlMask", _EmissiveMap: "Emissive" };
const mapName = (r) => MAP_NAME[r] || r.replace(/^_/, "");
const dimText = (d) => (d ? d.w + "x" + d.h : "?");
const kb = (n) => (n >= 1048576 ? (n / 1048576).toFixed(1) + " MB" : n >= 10240 ? Math.round(n / 1024) + " KB" : n + " B");

/**
 * Differences of one prefab. Returns { flags: Set, notes: [text], repointed: [{from, to}] }.
 * flags: REMOVED, DOWNGRADED, REPOINTED, CHANGED, NEW. A note that repeats on several LODs prints once with its LOD list.
 */
function diffPrefab(oldP, newP, oldM, newM) {
  const flags = new Set(), repointed = [];
  if (!oldP && !newP) return { flags, notes: [], repointed };
  if (oldP && !newP) { flags.add("REMOVED"); return { flags, notes: ["prefab no longer in the .cok"], repointed }; }
  if (!oldP) { flags.add("NEW"); return { flags, notes: ["new prefab, " + newP.meshes.length + " mesh(es)"], repointed }; }
  const grouped = new Map(); // note text -> labels
  const add = (label, text, flag) => { if (flag) flags.add(flag); if (!grouped.has(text)) grouped.set(text, []); if (!grouped.get(text).includes(label)) grouped.get(text).push(label); };
  const geo = [];
  const keyOf = (m, i, all) => m.lod + "#" + all.slice(0, i).filter((x) => x.lod === m.lod).length;
  const oldBy = new Map(oldP.meshes.map((m, i, a) => [keyOf(m, i, a), m]));
  const newBy = new Map(newP.meshes.map((m, i, a) => [keyOf(m, i, a), m]));
  const lodLabel = (m) => "LOD" + m.lod;
  for (const [k, om] of oldBy) {
    const nm = newBy.get(k);
    if (!nm) { add(lodLabel(om), "mesh " + om.name + " removed", "REMOVED"); continue; }
    if (om.lod === 0 && om.name !== nm.name) { flags.add("REPOINTED"); repointed.push({ from: om.name, to: nm.name }); add("LOD0", "mesh " + om.name + " -> " + nm.name); }
    if (om.geo && !nm.geo) add(lodLabel(om), "geometry missing", "REMOVED");
    else if (om.geo && nm.geo && (om.geo.crc !== nm.geo.crc || om.geo.size !== nm.geo.size)) {
      const pct = Math.round(((nm.geo.size - om.geo.size) / om.geo.size) * 100);
      flags.add(nm.geo.size < om.geo.size * 0.9 ? "DOWNGRADED" : "CHANGED");
      geo.push(lodLabel(om) + " " + kb(om.geo.size) + " -> " + kb(nm.geo.size) + " (" + (pct >= 0 ? "+" : "") + pct + "%)");
    }
    om.surfaces.forEach((os_, si) => {
      const ns = nm.surfaces[si];
      const lab = lodLabel(om);
      const sfx = om.surfaces.length > 1 ? " [surface " + (si + 1) + "]" : "";
      if (!ns) { add(lab, "surface " + (si + 1) + " removed", "REMOVED"); return; }
      if (os_.vt || ns.vt) {
        const sum = (s) => (s.vt ? s.vt.size : [...s.roles.values()].filter(Boolean).reduce((a, x) => a + x.size, 0));
        const oSum = sum(os_), nSum = sum(ns);
        const what = (s) => (s.vt ? "one VT surface " + kb(s.vt.size) : [...s.roles.values()].filter(Boolean).length + " map files " + kb(oSum));
        if (os_.vt && ns.vt && os_.vt.size === ns.vt.size && (os_.vt.crc === ns.vt.crc || oldM.pixelHash(os_.vt.entry) === newM.pixelHash(ns.vt.entry))) return;
        const text = os_.vt && ns.vt ? "textures (VT surface) changed " + kb(oSum) + " -> " + kb(nSum) + sfx
          : "textures repackaged, maps not comparable (size only, check by eye): " + (os_.vt ? "one VT surface " + kb(oSum) : [...os_.roles.values()].filter(Boolean).length + " map files " + kb(oSum)) + " -> " + (ns.vt ? "one VT surface " + kb(nSum) : [...ns.roles.values()].filter(Boolean).length + " map files " + kb(nSum)) + sfx;
        add(lab, text, nSum < oSum * 0.9 ? "DOWNGRADED" : "CHANGED");
        return;
      }
      for (const [role, ot] of os_.roles) {
        if (!ot) continue;
        const mp = mapName(role);
        if (!ns.roles.has(role)) { add(lab, mp + " map removed" + sfx, "REMOVED"); continue; }
        const nt = ns.roles.get(role);
        if (!nt) { add(lab, mp + " texture missing from the .cok" + sfx, "REMOVED"); continue; }
        const od = ot.dims, nd = nt.dims;
        if (od && nd && nd.w * nd.h < od.w * od.h) { add(lab, mp + " " + dimText(od) + " -> " + dimText(nd) + sfx, "DOWNGRADED"); continue; }
        if (ot.size === nt.size && (ot.crc === nt.crc || oldM.pixelHash(ot.entry) === newM.pixelHash(nt.entry))) continue;
        add(lab, mp + " pixels changed (" + (od && nd && (od.w !== nd.w || od.h !== nd.h) ? dimText(od) + " -> " + dimText(nd) + ", " : dimText(nd) + ", ") + kb(ot.size) + " -> " + kb(nt.size) + ")" + sfx, "CHANGED");
      }
      for (const [role, nt] of ns.roles) if (nt && !os_.roles.has(role)) add(lab, mapName(role) + " map added" + sfx, "CHANGED");
    });
  }
  for (const [k, nm] of newBy) if (!oldBy.has(k)) add(lodLabel(nm), "mesh " + nm.name + " added", "CHANGED");
  const notes = [];
  for (const [text, labels] of grouped) notes.push((labels.length === 1 && /^mesh /.test(text) ? "" : labels.join(" + ") + ": ") + text);
  if (geo.length) notes.splice(Math.min(notes.length, 1), 0, "geometry bytes: " + geo.join(", "));
  return { flags, notes, repointed };
}

const ORDER = { "REMOVED / DOWNGRADED": 0, REPOINTED: 1, CHANGED: 2, NEW: 3 };
function statusOf(flags) {
  if (flags.has("REMOVED") || flags.has("DOWNGRADED")) return "REMOVED / DOWNGRADED";
  if (flags.has("REPOINTED")) return "REPOINTED";
  if (flags.has("CHANGED")) return "CHANGED";
  return flags.has("NEW") ? "NEW" : "";
}

/** Repo-manifest remarks for repointed meshes: what the ASSETPIN rules say about the new letter against the old one (Normal map changes show in the textures). */
function manifestRemarks(repointed, manifests) {
  if (!manifests) return [];
  const pins = require("./check-asset-pins.js");
  const out = [];
  for (const r of repointed) {
    const a = manifests.get(r.from), b = manifests.get(r.to), s = pins.splitName(r.from);
    if (!a || !b || !s) continue;
    const pin = pins.makePin(pins.extractMetrics(a.manifest, r.from), s, []);
    if (!pin) continue;
    const vs = pins.compare(pin, pins.extractMetrics(b.manifest, r.to)).filter((v) => v.metric !== "normal_sha1");
    const shown = vs.slice(0, 5).map((v) => v.metric + " (" + v.detail + ")");
    if (vs.length > 5) shown.push("... " + (vs.length - 5) + " more");
    for (const x of shown) out.push(r.to + " below " + r.from + ": " + x);
  }
  return out;
}

function diffModels(oldM, newM, shipped, manifests) {
  const rows = [], dataOnly = [], added = [];
  for (const s of shipped) {
    const op = oldM.prefabs.get(s.name), np = newM.prefabs.get(s.name);
    const d = diffPrefab(op, np, oldM, newM);
    const remarks = manifestRemarks(d.repointed, manifests);
    if (remarks.length) d.flags.add("DOWNGRADED");
    const status = statusOf(d.flags);
    if (status === "NEW") added.push(s.name);
    else if (status) rows.push({ prefab: s.name, status, notes: d.notes, remarks });
    else if (op && np && op.crc !== np.crc) dataOnly.push(s.name);
  }
  rows.sort((a, b) => ORDER[a.status] - ORDER[b.status] || a.prefab.localeCompare(b.prefab));
  return { rows, dataOnly, added };
}

const esc = (t) => String(t).replace(/\|/g, "\\|");
function renderMarkdown(res, o) {
  const L = [];
  L.push("# .cok diff: " + o.oldLabel + " -> " + o.newLabel);
  L.push("");
  L.push("Generated by `node tools/cok-diff.js` (gate COKDIFF). One row per changed prefab of tools/shipped-prefabs.json. A REMOVED / DOWNGRADED or REPOINTED row needs its own owner yes line on the review page, never a bulk approval.");
  L.push("");
  L.push("How to read it: REMOVED / DOWNGRADED = something the player had is gone or smaller (a map removed, a texture below its old pixel size, geometry more than 10% smaller, a VT surface more than 10% smaller on disk, or a manifest below the ASSETPIN pins of the old letter). REPOINTED = the prefab draws another mesh letter. Texture sizes are the VT header pixels and the bytes on disk. A re-import of identical pixels is not listed. Maps packed into one VT surface cannot be compared per map: the row shows bytes only, so look at them in game.");
  L.push("");
  const count = (s) => res.rows.filter((r) => r.status === s).length;
  L.push("Rows: " + count("REMOVED / DOWNGRADED") + " REMOVED / DOWNGRADED, " + count("REPOINTED") + " REPOINTED, " + count("CHANGED") + " CHANGED. New prefabs (not in the old .cok): " + res.added.length + ". Prefab data changed with the same meshes and textures: " + res.dataOnly.length + ".");
  L.push("");
  L.push("| Prefab | Status | What changed (old -> new) | Owner yes |");
  L.push("|---|---|---|---|");
  for (const r of res.rows) {
    const mark = r.status === "REMOVED / DOWNGRADED" ? "**REMOVED / DOWNGRADED**" : r.status;
    const detail = r.notes.concat(r.remarks.map((x) => "manifest " + x)).map(esc).join("<br>");
    const needs = r.status === "REMOVED / DOWNGRADED" || r.status === "REPOINTED" ? "[ ] needs its own yes" : "";
    L.push("| " + r.prefab + " | " + mark + " | " + detail + " | " + needs + " |");
  }
  if (!res.rows.length) L.push("| (none) | | no visible change | |");
  if (res.added.length) {
    L.push("");
    L.push("New prefabs, not in the old .cok (" + res.added.length + "): " + res.added.join(", ") + ".");
  }
  if (res.dataOnly.length) {
    L.push("");
    L.push("Prefab data changed, same meshes and textures (not visible by itself): " + res.dataOnly.join(", ") + ".");
  }
  L.push("");
  return L.join("\n");
}

// ------------------------------------------------------------------------------------------------------------------ CLI
function main(argv) {
  if (argv.includes("--self-test")) return selfTest();
  const opt = (k, d) => { const i = argv.indexOf(k); return i >= 0 ? argv[i + 1] : d; };
  const files = argv.filter((a, i) => !a.startsWith("--") && !(i > 0 && /^--(out|old-label|new-label)$/.test(argv[i - 1])));
  if (files.length !== 2 || !files.every((f) => fs.existsSync(f))) {
    console.error('usage: node tools/cok-diff.js "<old.cok>" "<new.cok>" [--out <file.md>] [--strict]');
    return 2;
  }
  let oz, nz;
  try {
    const root = path.join(__dirname, "..");
    const shipped = JSON.parse(fs.readFileSync(path.join(__dirname, "shipped-prefabs.json"), "utf8")).prefabs;
    oz = openZip(files[0]); nz = openZip(files[1]);
    const oldM = cokModel(oz, shipped), newM = cokModel(nz, shipped);
    let manifests = null;
    try { manifests = require("./check-asset-pins.js").loadManifests(path.join(root, "assets", "import")); } catch (e) { /* the remarks are optional */ }
    const res = diffModels(oldM, newM, shipped, manifests);
    const md = renderMarkdown(res, { oldLabel: opt("--old-label", path.basename(path.dirname(files[0])) + "/" + path.basename(files[0])), newLabel: opt("--new-label", path.basename(path.dirname(files[1])) + "/" + path.basename(files[1])) });
    if (opt("--out")) fs.writeFileSync(opt("--out"), md);
    console.log(md);
    const bad = res.rows.filter((r) => r.status === "REMOVED / DOWNGRADED").length;
    console.log("cok-diff: " + res.rows.length + " changed prefab row(s), " + bad + " REMOVED / DOWNGRADED" + (argv.includes("--strict") ? " - " + (bad ? "FAIL" : "PASS") : ""));
    return argv.includes("--strict") && bad ? 1 : 0;
  } catch (e) {
    console.error("cok-diff: " + e.message);
    return 2;
  } finally { if (oz) oz.close(); if (nz) nz.close(); }
}

// ------------------------------------------------------------------------------------------------------------------ self-test
const CRC_TABLE = (() => { const t = new Uint32Array(256); for (let n = 0; n < 256; n++) { let c = n; for (let k = 0; k < 8; k++) c = c & 1 ? 0xedb88320 ^ (c >>> 1) : c >>> 1; t[n] = c >>> 0; } return t; })();
const crc32 = (b) => { let c = 0xffffffff; for (const x of b) c = CRC_TABLE[(c ^ x) & 0xff] ^ (c >>> 8); return (c ^ 0xffffffff) >>> 0; };

/** A ZIP of stored (method 0) or deflated (method 8) entries: [{ name, data, deflate }]. */
function makeZip(entries) {
  const parts = [], cds = [];
  let off = 0;
  for (const e of entries) {
    const name = Buffer.from(e.name), data = Buffer.isBuffer(e.data) ? e.data : Buffer.from(e.data);
    const body = e.deflate ? zlib.deflateRawSync(data) : data;
    const lh = Buffer.alloc(30);
    lh.writeUInt32LE(0x04034b50, 0); lh.writeUInt16LE(20, 4); lh.writeUInt16LE(e.deflate ? 8 : 0, 8);
    lh.writeUInt32LE(crc32(data), 14); lh.writeUInt32LE(body.length, 18); lh.writeUInt32LE(data.length, 22); lh.writeUInt16LE(name.length, 26);
    parts.push(lh, name, body);
    const cd = Buffer.alloc(46);
    cd.writeUInt32LE(0x02014b50, 0); cd.writeUInt16LE(20, 4); cd.writeUInt16LE(20, 6); cd.writeUInt16LE(e.deflate ? 8 : 0, 10);
    cd.writeUInt32LE(crc32(data), 16); cd.writeUInt32LE(body.length, 20); cd.writeUInt32LE(data.length, 24); cd.writeUInt16LE(name.length, 28); cd.writeUInt32LE(off, 42);
    cds.push(cd, name);
    off += 30 + name.length + body.length;
  }
  const cdBuf = Buffer.concat(cds);
  const eocd = Buffer.alloc(22);
  eocd.writeUInt32LE(0x06054b50, 0); eocd.writeUInt16LE(entries.length, 8); eocd.writeUInt16LE(entries.length, 10);
  eocd.writeUInt32LE(cdBuf.length, 12); eocd.writeUInt32LE(off, 16);
  return Buffer.concat([...parts, cdBuf, eocd]);
}

function selfTest() {
  const assert = require("assert");
  const hex = (c, n = 32) => String(c).repeat(n).slice(0, n);
  const cidOf = (seed) => crypto.createHash("md5").update(seed).digest("hex");
  /** A fixture .cok with one shipped prefab "SkiFooChair" drawing mesh "SkiFooChair<letter>". */
  function fixture(o) {
    const L = o.letter, E = [];
    const mesh = "SkiFooChair" + L;
    const ids = { prefab: cidOf("p" + L), mesh: cidOf("m" + L), geo: cidOf("g" + L), surf: cidOf("s" + L), tex: cidOf("t" + L + o.dim) };
    const put = (name, data, cid, deflate) => { E.push({ name, data, deflate }); E.push({ name: name + ".cid", data: cid }); };
    const guid = (seed) => crypto.createHash("md5").update("guid" + seed).digest();
    put("SkiFooChair.Prefab", '{ "m_Mesh": $fstrref:"CID:' + ids.mesh + '" }' + (o.dataTag || ""), ids.prefab);
    put(mesh + " Mesh_" + hex(L.toLowerCase().charCodeAt(0).toString(16)) + ".Prefab",
      '{ "m_GeometryAsset": $fstrref:"CID:' + ids.geo + '", "m_SurfaceAssets": { "$rcontent": [ $fstrref:"CID:' + ids.surf + '" ] } }', ids.mesh);
    put(mesh + "_" + hex("a") + ".Geometry", Buffer.alloc(o.geoBytes || 1000, o.geoFill || 7), ids.geo, true);
    const tg = o.normalGuid || guid("normal" + L), bg = guid("base" + L);
    const surf = Buffer.concat([Buffer.from([1, 0, 0, 0]),
      Buffer.from([13]), Buffer.from("_BaseColorMap"), Buffer.from([0xff]), bg,
      ...(o.noNormal ? [] : [Buffer.from([10]), Buffer.from("_NormalMap"), Buffer.from([0xff]), tg]), Buffer.from([0, 0, 0, 0])]);
    put(mesh + "_" + hex("b") + ".Surface", surf, ids.surf);
    const vt = (g, dim, fill, extra) => { const h = Buffer.alloc(40); h[0] = 1; h[2] = 0xff; g.copy(h, 3); h.writeUInt16LE(dim, 19 + 4); h.writeUInt16LE(dim, 19 + 6); h[19 + 8] = 3; return Buffer.concat([h, Buffer.alloc(extra || 2000, fill)]); };
    if (o.vtSurface) put("StreamingData~/VT/" + mesh + "_" + hex("b") + ".VTSurface", Buffer.concat([Buffer.from([1, 0]), Buffer.alloc(16, 5), Buffer.alloc(o.vtSurface, 4)]), cidOf("vs" + L));
    if (!o.vtSurface) put("StreamingData~/VT/" + mesh + "_BaseColor_" + hex("c") + ".VTTexture", vt(bg, 1024, 1), cidOf("tb" + L), true);
    if (!o.noNormal && !o.vtSurface) put("StreamingData~/VT/" + mesh + "_Normal_" + hex("d") + ".VTTexture", vt(tg, o.dim, o.normalFill || 2), ids.tex, true);
    return makeZip(E);
  }
  const tmp = fs.mkdtempSync(path.join(os.tmpdir(), "cokdiff-"));
  try {
    const w = (n, b) => { const f = path.join(tmp, n); fs.writeFileSync(f, b); return f; };
    const shipped = [{ name: "SkiFooChair", file: "SkiFooChair/SkiFooChair.Prefab" }];
    const models = (a, b) => { const za = openZip(a), zb = openZip(b); return { za, zb, a: cokModel(za, shipped), b: cokModel(zb, shipped) }; };
    const A = w("old.cok", fixture({ letter: "N", dim: 2048 }));
    // identical content under another letter and another texture id: only the repoint shows
    const B = w("same.cok", fixture({ letter: "R", dim: 2048 }));
    let m = models(A, B);
    let res = diffModels(m.a, m.b, shipped, null);
    assert.strictEqual(res.rows.length, 1, "one row for the repointed chair");
    assert.strictEqual(res.rows[0].status, "REPOINTED", "the diff marks a repointed chair mesh: " + JSON.stringify(res.rows[0]));
    assert.ok(res.rows[0].notes.some((n) => n.includes("SkiFooChairN") && n.includes("SkiFooChairR")));
    assert.ok(!res.rows[0].notes.some((n) => /pixels changed/.test(n)), "a re-import of identical pixels is not a change");
    m.za.close(); m.zb.close();
    // a smaller Normal map is a downgrade, a removed one is a removal, new pixels are a change
    m = models(A, w("small.cok", fixture({ letter: "R", dim: 1024 })));
    res = diffModels(m.a, m.b, shipped, null);
    assert.strictEqual(res.rows[0].status, "REMOVED / DOWNGRADED"); assert.ok(res.rows[0].notes.some((n) => /Normal 2048x2048 -> 1024x1024/.test(n)));
    m.za.close(); m.zb.close();
    m = models(A, w("gone.cok", fixture({ letter: "R", dim: 2048, noNormal: true })));
    res = diffModels(m.a, m.b, shipped, null);
    assert.strictEqual(res.rows[0].status, "REMOVED / DOWNGRADED"); assert.ok(res.rows[0].notes.some((n) => /Normal map removed/.test(n)));
    m.za.close(); m.zb.close();
    m = models(A, w("pix.cok", fixture({ letter: "N", dim: 2048, normalFill: 9 })));
    res = diffModels(m.a, m.b, shipped, null);
    assert.strictEqual(res.rows[0].status, "CHANGED"); assert.ok(res.rows[0].notes.some((n) => /Normal pixels changed/.test(n)));
    m.za.close(); m.zb.close();
    m = models(A, w("geo.cok", fixture({ letter: "N", dim: 2048, geoBytes: 400 })));
    res = diffModels(m.a, m.b, shipped, null);
    assert.strictEqual(res.rows[0].status, "REMOVED / DOWNGRADED"); assert.ok(res.rows[0].notes.some((n) => /geometry/.test(n)));
    m.za.close(); m.zb.close();
    m = models(A, w("data.cok", fixture({ letter: "N", dim: 2048, dataTag: " " })));
    res = diffModels(m.a, m.b, shipped, null);
    assert.strictEqual(res.rows.length, 0); assert.deepStrictEqual(res.dataOnly, ["SkiFooChair"], "prefab-data-only change is listed, not a row");
    m.za.close(); m.zb.close();
    // maps repackaged into one VT surface: a much smaller stack is a downgrade, a larger one a change
    m = models(A, w("vsmall.cok", fixture({ letter: "N", dim: 2048, vtSurface: 800 })));
    res = diffModels(m.a, m.b, shipped, null);
    assert.strictEqual(res.rows[0].status, "REMOVED / DOWNGRADED"); assert.ok(res.rows[0].notes.some((n) => /repackaged/.test(n)));
    m.za.close(); m.zb.close();
    m = models(A, w("vbig.cok", fixture({ letter: "N", dim: 2048, vtSurface: 90000 })));
    res = diffModels(m.a, m.b, shipped, null);
    assert.strictEqual(res.rows[0].status, "CHANGED");
    m.za.close(); m.zb.close();
    // prefab gone
    const z = w("empty.cok", makeZip([{ name: "x.txt", data: "x" }]));
    m = models(A, z);
    res = diffModels(m.a, m.b, shipped, null);
    assert.strictEqual(res.rows[0].status, "REMOVED / DOWNGRADED");
    m.za.close(); m.zb.close();
    // markdown + manifest remarks (a blank plate on the new letter)
    const manifests = new Map([["SkiFooChairN", { manifest: { args: { plate_number: "27" }, density: { median: 120 } } }], ["SkiFooChairR", { manifest: { args: { plate_number: "" }, density: { median: 120 } } }]]);
    m = models(A, B);
    res = diffModels(m.a, m.b, shipped, manifests);
    assert.strictEqual(res.rows[0].status, "REMOVED / DOWNGRADED", "a repoint to a blank plate is a downgrade");
    assert.ok(res.rows[0].remarks.some((x) => /plate_number/.test(x)));
    const md = renderMarkdown(res, { oldLabel: "old", newLabel: "new" });
    assert.ok(/\*\*REMOVED \/ DOWNGRADED\*\*/.test(md) && /needs its own yes/.test(md));
    m.za.close(); m.zb.close();
    // the reader: a real stored entry and a partial read of a deflated one
    const zr = openZip(A);
    assert.strictEqual(zr.read("SkiFooChair.Prefab.cid").toString(), cidOf("pN"));
    assert.strictEqual(zr.read("StreamingData~/VT/SkiFooChairN_Normal_" + hex("d") + ".VTTexture", 40).length, 40);
    zr.close();
  } finally { fs.rmSync(tmp, { recursive: true, force: true }); }
  console.log("cok-diff --self-test: PASS");
  return 0;
}

if (require.main === module) process.exit(main(process.argv.slice(2)));
module.exports = { openZip, cokModel, diffModels, renderMarkdown, vtDims, surfaceRefs };
