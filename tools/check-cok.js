/*
 * tools/check-cok.js - the packaging check of docs/RELEASE-CHECKLIST.md section 7 (release-prep). Written for this repo (all rights reserved, see LICENSE). Reads only.
 *
 * Opens a Paradox Mods .cok (a plain ZIP: the game's own container, entries "<Name>.Prefab" and "<Name>.Prefab.cid" side by side) and checks it
 * against tools/shipped-prefabs.json, the frozen list of our hand-made prefabs:
 *   MISSING   a shipped prefab with no "<name>.Prefab" entry in the .cok. This is the exact failure the checklist fears: the Editor package
 *             step left a hand-made prefab out, so players would see "Unknown prefab ID".
 *   CID       the entry is there, but its .cid content id differs from the frozen "cid"
 *   ICON      a hub icon id that no ".cid" entry of the .cok carries: every gamedata-mirror/ImportedData/SkiResortIcons/*Card.png.cid and every
 *             assetdb://global/<id> of mod/SkiResortUI/src/hub/buildItems.ts. No prefab references the Card PNGs, so the package step may leave
 *             them out (blank hub tiles; 1.0.1 shipped without them).
 *   EXTRA     a .Prefab entry in the .cok that is not in the frozen list (information only). The list does not track generated prefabs.
 *   RENDER    a .Prefab entry's m_GeometryAsset or m_SurfaceAssets id that no ".cid" entry of the .cok carries: the game would draw a mesh it
 *             does not have (MeshSystem.GetMaterialIndex NullReferenceException, then a crash on load; test slot 15 candidate 1).
 *   CONTENT   a packed prefab lacks a value of the same prefab (by cid) in gamedata-mirror/ImportedData: the Editor packed another copy, such as
 *             an old .cok in Mods/SkiResortMod (the shed nets of 2026-12-23). Values that only the .cok has are the game's own defaults.
 *             --no-content skips it, for a released .cok that is older than the mirror.
 * Exit 0 when nothing is MISSING, no CID and no CONTENT differs, no ICON and no RENDER reference is missing. Exit 1 otherwise. Exit 2 on a usage or read error.
 * Usage: node tools/check-cok.js "<path to the .cok>" [--no-content]
 *   The unlisted upload's file after you subscribe in game: %CSII_PDXMODSPATH%\pdx_mods\<ModId>_<version>\*.cok
 * Reader: minimal ZIP central-directory parser with zlib. It reads stored and deflate entries only. It has no dependencies.
 */
"use strict";
const fs = require("fs");
const path = require("path");
const zlib = require("zlib");

function readZip(file) {
  const buf = fs.readFileSync(file);
  let eocd = -1;
  for (let i = buf.length - 22; i >= Math.max(0, buf.length - 66000); i--) {
    if (buf.readUInt32LE(i) === 0x06054b50) { eocd = i; break; }
  }
  if (eocd < 0) throw new Error("not a ZIP file (no end-of-central-directory record)");
  const count = buf.readUInt16LE(eocd + 10);
  let p = buf.readUInt32LE(eocd + 16);
  const entries = new Map();
  for (let n = 0; n < count; n++) {
    if (buf.readUInt32LE(p) !== 0x02014b50) throw new Error("bad central directory entry " + n);
    const method = buf.readUInt16LE(p + 10);
    const csize = buf.readUInt32LE(p + 20);
    const nameLen = buf.readUInt16LE(p + 28);
    const extraLen = buf.readUInt16LE(p + 30);
    const commentLen = buf.readUInt16LE(p + 32);
    const local = buf.readUInt32LE(p + 42);
    const name = buf.toString("utf8", p + 46, p + 46 + nameLen);
    entries.set(name, { method, csize, local });
    p += 46 + nameLen + extraLen + commentLen;
  }
  const read = (name) => {
    const e = entries.get(name);
    if (!e) return null;
    const dataAt = e.local + 30 + buf.readUInt16LE(e.local + 26) + buf.readUInt16LE(e.local + 28);
    const raw = buf.subarray(dataAt, dataAt + e.csize);
    if (e.method === 0) return raw;
    if (e.method === 8) return zlib.inflateRawSync(raw);
    throw new Error("unsupported compression method " + e.method + " for " + name);
  };
  return { names: [...entries.keys()], read };
}

/** The scalar values and asset ids of a prefab file, with their counts. Numbers as floats, so a resave does not count as a change. */
function valuesOf(text) {
  const out = new Map();
  const add = (k) => out.set(k, (out.get(k) || 0) + 1);
  for (const m of text.matchAll(/"(?!\$)(\w+)":\s*(-?[\d.][\d.eE+-]*|true|false|"[^"\r\n]*")/g)) {
    add(m[1] + " = " + (/^-?[\d.]/.test(m[2]) ? String(Math.fround(Number(m[2]))) : m[2]));
  }
  for (const m of text.matchAll(/CID:([0-9a-f]{32})/gi)) if (!/^0+$/.test(m[1])) add("asset " + m[1].toLowerCase());
  return out;
}

/** Packed prefabs that lack a value of our own file with the same cid. */
function contentDiffs(zip, prefabEntries, mirror) {
  const ours = new Map();
  const walk = (dir) => {
    for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
      const f = path.join(dir, e.name);
      if (e.isDirectory()) walk(f);
      else if (/\.Prefab$/i.test(e.name) && fs.existsSync(f + ".cid")) ours.set(fs.readFileSync(f + ".cid", "utf8").trim().toLowerCase(), f);
    }
  };
  walk(mirror);
  let compared = 0;
  const bad = [];
  for (const n of prefabEntries) {
    const cid = zip.read(n + ".cid");
    const file = cid && ours.get(cid.toString("utf8").trim().toLowerCase());
    if (!file) continue;
    compared++;
    const packed = valuesOf(zip.read(n).toString("utf8"));
    const lost = [...valuesOf(fs.readFileSync(file, "utf8"))].filter(([k, c]) => (packed.get(k) || 0) < c).map(([k]) => k);
    if (lost.length) bad.push(n + ": " + lost.slice(0, 3).join(", ") + (lost.length > 3 ? ", ..." : ""));
  }
  return { compared, bad };
}

function main() {
  const file = process.argv[2];
  if (!file || !fs.existsSync(file)) {
    console.error('usage: node tools/check-cok.js "<path to the .cok>"');
    process.exit(2);
  }
  const shipped = JSON.parse(fs.readFileSync(path.join(__dirname, "shipped-prefabs.json"), "utf8")).prefabs;
  let zip;
  try { zip = readZip(file); } catch (e) { console.error("cannot read " + file + ": " + e.message); process.exit(2); }
  const prefabEntries = zip.names.filter((n) => /\.Prefab$/i.test(n));
  const have = new Set(prefabEntries.map((n) => n.toLowerCase()));
  let missing = 0, cidDiff = 0;
  // The package step names each entry after its source file (decompile 1.6.4f1 Game.UI.Editor/PackageHelper.cs:97-98), so a prefab
  // whose library file carries a hash suffix (SkiLiftChair4_<hash>.Prefab) is found by the frozen "file" basename, not by its name.
  const entriesOf = (s) => [s.name + ".Prefab", s.file ? path.posix.basename(s.file) : null].filter(Boolean).map((n) => n.toLowerCase());
  for (const s of shipped) {
    const entry = entriesOf(s).find((n) => have.has(n));
    if (!entry) { console.log("MISSING " + s.name + " (" + s.type + ")"); missing++; continue; }
    const real = prefabEntries.find((n) => n.toLowerCase() === entry);
    const cidBytes = zip.read(real + ".cid");
    const cid = cidBytes ? cidBytes.toString("utf8").trim().toLowerCase() : null;
    if (cid && s.cid && cid !== String(s.cid).toLowerCase()) { console.log("CID     " + s.name + " cok " + cid + " frozen " + s.cid); cidDiff++; }
  }
  const frozen = new Set(shipped.flatMap(entriesOf));
  const extra = prefabEntries.filter((n) => !frozen.has(n.toLowerCase()));
  for (const n of extra.slice(0, 20)) console.log("EXTRA   " + n);
  if (extra.length > 20) console.log("EXTRA   ... " + (extra.length - 20) + " more");

  // Assets that no prefab references are not packed: the package step walks references from the prefabs (DependencyCollector.cs
  // CollectPrefabReferences: AssetReference fields + UIIconField strings). The hub's Card icons are loaded by id from buildItems.ts only,
  // so they must be checked here. Every id below must be the content of some "<asset>.cid" entry of the .cok.
  const cokIds = new Set();
  for (const n of zip.names) {
    if (!/\.cid$/i.test(n)) continue;
    const b = zip.read(n);
    if (b) cokIds.add(b.toString("utf8").trim().toLowerCase());
  }
  const root = path.join(__dirname, "..");
  const wanted = new Map(); // id -> label
  const iconDir = path.join(root, "gamedata-mirror", "ImportedData", "SkiResortIcons");
  if (fs.existsSync(iconDir)) {
    for (const f of fs.readdirSync(iconDir).filter((x) => /Card\.png\.cid$/i.test(x)).sort()) {
      wanted.set(fs.readFileSync(path.join(iconDir, f), "utf8").trim().toLowerCase(), f.replace(/\.cid$/i, ""));
    }
  }
  const cardCount = wanted.size;
  const buildItems = path.join(root, "mod", "SkiResortUI", "src", "hub", "buildItems.ts");
  let hubIds = 0;
  if (fs.existsSync(buildItems)) {
    for (const line of fs.readFileSync(buildItems, "utf8").split(/\r?\n/)) {
      for (const m of line.matchAll(/assetdb:\/\/global\/([0-9a-f]{32})/gi)) {
        const id = m[1].toLowerCase();
        if (!wanted.has(id)) { wanted.set(id, (line.match(/\/\/\s*(\S+\.png)/) || [])[1] || id); }
        hubIds++;
      }
    }
  }
  let iconMissing = 0;
  for (const [id, label] of wanted) {
    if (!cokIds.has(id)) { console.log("ICON    missing " + label + " (" + id + ")"); iconMissing++; }
  }
  console.log("hub icon ids " + wanted.size + " (" + cardCount + " Card files in the mirror, " + hubIds + " assetdb ids in buildItems.ts), missing " + iconMissing);
  if (cardCount === 0 && fs.existsSync(iconDir) === false) console.log("WARN    no SkiResortIcons folder: icon check skipped");

  // RENDER: every mesh a packed prefab draws must be in the .cok (test slot 15). The game's collector skips the Geometry and
  // Surfaces of RenderPrefab SUBCLASSES (NetPiecePrefab): it reads fields with GetFields(... NonPublic | FlattenHierarchy), which returns no
  // private field of a base class, and m_GeometryAsset / m_SurfaceAssets are private on RenderPrefab. Candidate 1 of slot 15 passed every
  // check above, then MeshSystem.GetMaterialIndex threw at the menu and the 1.0.5 load ended in 0xC0000005 (three SkiSnowShed PieceB meshes).
  // The bridge package op now adds those assets as roots; this check proves it on the file. Every non-zero m_GeometryAsset and
  // m_SurfaceAssets id of every .Prefab entry must be the content of some ".cid" entry of the .cok.
  // The package resave writes a surface it could not find as null, so a null slot is as missing as an absent id. Vanilla asset ids
  // (the still rope meshes draw the vanilla cable geometry and surface) live in the game's own databases: the one list is preflight's
  // $VanillaAssetCids (read from tools/preflight.ps1, so the two gates never drift).
  const vanillaIds = new Set();
  const pre = fs.readFileSync(path.join(__dirname, "preflight.ps1"), "utf8").match(/\$VanillaAssetCids\s*=\s*@\{([\s\S]*?)\n\}/);
  if (pre) for (const m of pre[1].matchAll(/"([0-9a-f]{32})"\s*=/gi)) vanillaIds.add(m[1].toLowerCase());
  else console.log("WARN    no $VanillaAssetCids block in tools/preflight.ps1: vanilla render ids count as missing");
  let renderPrefabs = 0, renderRefs = 0, renderMissing = 0, renderVanilla = 0;
  for (const n of prefabEntries) {
    const b = zip.read(n);
    if (!b) continue;
    const text = b.toString("utf8");
    const geo = text.match(/"m_GeometryAsset":\s*\$fstrref:"CID:([0-9a-f]{32})"/i);
    if (!geo) continue;
    renderPrefabs++;
    const ids = [["geometry", geo[1]]];
    const surf = text.match(/"m_SurfaceAssets":\s*\{[\s\S]*?"\$rcontent":\s*\[([\s\S]*?)\]/i);
    if (surf) {
      for (const m of surf[1].matchAll(/CID:([0-9a-f]{32})/gi)) ids.push(["surface", m[1]]);
      const nulls = (surf[1].match(/\bnull\b/g) || []).length;
      for (let i = 0; i < nulls; i++) { console.log("RENDER  " + n + " surface slot is null (the package step did not find it)"); renderMissing++; renderRefs++; }
    }
    for (const [what, id] of ids) {
      if (/^0+$/.test(id)) continue;
      renderRefs++;
      if (cokIds.has(id.toLowerCase())) continue;
      if (vanillaIds.has(id.toLowerCase())) { renderVanilla++; continue; }
      console.log("RENDER  " + n + " " + what + " " + id + " not in the .cok"); renderMissing++;
    }
  }
  console.log("render prefabs " + renderPrefabs + ", mesh / surface refs " + renderRefs + " (" + renderVanilla + " vanilla), missing " + renderMissing);

  console.log("shipped " + shipped.length + ", .Prefab entries in the .cok " + prefabEntries.length + ", missing " + missing + ", cid differs " + cidDiff + ", extra " + extra.length);
  const mirror = path.join(root, "gamedata-mirror", "ImportedData");
  let contentBad = 0;
  if (process.argv.includes("--no-content")) console.log("content not compared (--no-content)");
  else {
    const c = contentDiffs(zip, prefabEntries, mirror);
    contentBad = c.bad.length;
    for (const line of c.bad.slice(0, 20)) console.log("CONTENT " + line);
    console.log("content " + c.compared + " prefab(s) compared with the mirror, " + contentBad + " with other values");
  }
  const ok = missing === 0 && cidDiff === 0 && iconMissing === 0 && renderMissing === 0 && contentBad === 0;
  console.log(ok ? "PASS" : "FAIL");
  process.exit(ok ? 0 : 1);
}

main();
