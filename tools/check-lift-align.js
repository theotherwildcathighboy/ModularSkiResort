#!/usr/bin/env node
// check-lift-align.js - the lift alignment gates a file can show (docs: lift-alignment-2026-11-02 and PIPELINE section 6 "Lift alignment").
//
//   PINDROP   (G2) every carrier pose drops by LiftMoverMath.CarrierDrop (grip top minus the jaw's rope point).
//             No system subtracts a grip top from a rope point by hand. The catalog's CarrierDrops view and the tram call the helper.
//             ChairPinSystem reads CarrierDrops.
//             Bug class: the grip TOP rode the rope (round-2 contract D8), and the rope ran over the jaw.
//   ROPELANE  (G3) per loop lift type, these conditions hold:
//             1. The line piece, every line tower and both stations reference ONE haul-rope lane prefab.
//                FindAnchor matches anchors by lane prefab (LaneSystem.cs:4049, :2466-2505).
//                A tower or station on another lane leaves the rope end unanchored.
//             2. That lane is ours (never the vanilla HV lane 5d88ac45..., m_Hanging 0.03).
//             3. That lane draws the still LOW-voltage rope mesh SkiRopeStillLVA
//                (the vanilla LV cable bbb9724d..., 0.12 m across, DECISIONS 573 h, with swaying off).
//             4. That lane sags exactly its type's value (sag below, equal to the catalog Envelope.LaneHanging, LiftBatch CT-12).
//             The tram's track rope draws SkiRopeStillHVA. Its haul rope draws SkiRopeStillLVA. Both ropes are at 0.04.
//             Bug classes:
//             - The FG rope sagged like a power line on the vanilla HV lane (0.03, 12.6 deg break-over per tower).
//             - A swaying cable mesh (vanilla m_HangingSwaying) moves the rope away from the carriers that ride it in wind, by about the sag.
//   BONEROOT  every owned skinned mesh's root bone is identity (rotation 0,0,0,1, scale 1).
//             The import gives it the FBX scene conversion, and the game composes it into every skin matrix.
//             Bug class: the rig probe drew turned and 100x.
//   CLOCKBONES every ClockHour<k> / ClockMinute<k> bone is TimeRotation (m_Type 26) at 2 / 24 turns a day, a child of the
//             root, and its bindPose is the inverse of its rest pose.
//             Bug class: the Editor import wrote a mirrored bindPose for the hands on the dials that face +-x (off by 2|x| m).
//   OURBONES every bone our code writes (TrainFront* / TrainBack* / Head* / NoseTrain* / Bullwheel*) is type 0 (None) with an
//             identity rest rotation, and every LOD mesh of the asset carries the same bones of ours.
//             Bug classes: a bone left on a vanilla rotating type spins on its own against our pose; a LOD without the bones draws
//             frozen at rest while LOD0 moves.
//   CARRIERPASS the lift-line tool keeps the carriers and their grips passable for its whole session
//             (LiftLineToolSystem start / stop / station hooks, the grip list), and LiftLineHotkeySystem opens the same window while
//             the vanilla Rebuild is on (the upgrade tool with no prefab).
//             Bug classes:
//             - Re-drawing a bulldozed middle section was refused, with OverlapExisting on the neighbor section's chairs.
//             - A section delete next to riding chairs was refused, with OverlapExisting on their grips.
//             - The Rebuild of a slide-destroyed lift station was refused, with OverlapExisting on the chairs parked in it (slot 9 FAIL 5).
//   LADDER    the tower placeholders' members follow these rules:
//             - Tops are unique by >= 0.1 m.
//             - A twin head's E is within the line's m_ElevationRange.max.
//             - A twin's rope anchors = its support member's.
//             - A twin's comm wire anchor = the member's raised by the twin's head when its mesh has a Head bone (else the member's).
//             - Each twin is a member of the placeholder.
//             - The twins are imported together (none = pending).
//             - No top-level "version".
//             Bug classes:
//             - Two members 0.05 m apart read back as each other (MemberOf), and the engine spawns either.
//             - A twin whose lanes moved lifts the rope.
//             - A twin copied with "version": 1 is invisible to LoadTwins (no hashless PrefabID alias).
//
//   MANIFESTSHA a station manifest that was RE-FROZEN (prefab_contract.refrozen, written by assets/blender/refreeze_m_manifests.py)
//             pins the deployed building prefab it was frozen from.
//             prefab_contract.source_sha256 must equal the sha256 of that prefab under --root.
//             test_fg_family_seams M1 checks the same thing but needs Blender. This gate finds the drift at preflight.
//             Bug class: lift alignment phase 1 repointed the FG stations' two HV sub-lanes.
//             The M manifests stayed frozen on the old prefab until the Blender suite failed (DECISIONS 592 q).
//             Manifests without a "refrozen" note are import-time snapshots (the prefab as it was BEFORE that import's repoint, e.g. fixedgrip/N).
//             They legitimately differ from the deployed file.
//
// Usage: node tools/check-lift-align.js [--root <ImportedData dir>] [--self-test]
//        Default root: gamedata-mirror/ImportedData. Preflight passes the game's.
//        --self-test plants faults in the LADDER model (duplicate top, E past range, offset anchor,
//        missing membership, partial import, versioned twin, unknown member).
//        It also runs the MANIFESTSHA fixtures (stale sha, missing prefab, snapshot, archive/).
//        It fails unless it catches each one.
// Exit code = number of failures. Last line: "check-lift-align: OK ..." on success.

'use strict';
const fs = require('fs');
const os = require('os');
const path = require('path');
const crypto = require('crypto');

const repo = path.resolve(__dirname, '..');
const argRoot = process.argv.indexOf('--root');
const root = argRoot > 0 ? path.resolve(process.argv[argRoot + 1]) : path.join(repo, 'gamedata-mirror', 'ImportedData');
const systems = path.join(repo, 'mod', 'SkiResortMod', 'Systems');

const failures = [];
const fail = (code, msg) => failures.push(`${code} ${msg}`);

// ---- MANIFESTSHA (declared first: --self-test runs it on fixtures, with no tree) ---------------------------------------------------
const REFREEZE_CMD = '"C:\\Program Files (x86)\\Steam\\steamapps\\common\\Blender\\blender.exe" --background --factory-startup ' +
    '--python-exit-code 1 --python assets\\blender\\refreeze_m_manifests.py -- --why "<what changed in the prefab>" --write';
function* manifestFiles(dir) {
    if (!fs.existsSync(dir)) return;
    for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
        const p = path.join(dir, e.name);
        if (e.isDirectory()) { if (e.name !== 'archive') yield* manifestFiles(p); }
        else if (e.name.endsWith('.manifest.json')) yield p;
    }
}
// The function looks at every manifest under importDir that carries prefab_contract.source_sha256. It checks a re-frozen one against the prefab under rootDir.
function manifestShaCheck(importDir, rootDir) {
    const out = { problems: [], checked: 0, snapshots: 0 };
    for (const f of manifestFiles(importDir)) {
        let pc;
        try { pc = JSON.parse(fs.readFileSync(f, 'utf8')).prefab_contract; } catch (e) { continue; }
        if (!pc || !pc.source_sha256) continue;
        if (!pc.refrozen) { out.snapshots++; continue; }
        const parts = String(pc.source).split(/[\\/]/);
        const tail = parts.slice(-2).join('/');
        const prefab = path.join(rootDir, parts[parts.length - 2], parts[parts.length - 1]);
        const rel = path.relative(importDir, f).replace(/\\/g, '/');
        if (!fs.existsSync(prefab)) { out.problems.push(`${rel}: its frozen prefab ${tail} is not under ${rootDir}`); continue; }
        out.checked++;
        const sha = crypto.createHash('sha256').update(fs.readFileSync(prefab)).digest('hex');
        if (sha !== pc.source_sha256)
            out.problems.push(`${rel}: frozen on ${pc.source_sha256.slice(0, 12)} but ${tail} is now ${sha.slice(0, 12)}: the prefab ` +
                              `changed after the baseline was frozen. Re-freeze in the same round: ${REFREEZE_CMD}`);
    }
    return out;
}
// MANIFESTSHA self-test: returns the number of failed cases (a merged --self-test handler adds it to its own count).
function manifestShaSelfTest() {
    // Fixtures: a re-frozen manifest whose pinned sha is current / stale, an import-time snapshot (never pinned), a missing prefab.
    const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'lift-align-selftest-'));
    const imp = path.join(tmp, 'import'), rt = path.join(tmp, 'ImportedData');
    const dir = path.join(imp, 'stations', 'M', 'StM');
    fs.mkdirSync(dir, { recursive: true });
    fs.mkdirSync(path.join(imp, 'archive', 'old'), { recursive: true });
    fs.mkdirSync(path.join(rt, 'SkiFoo'), { recursive: true });
    const prefabBytes = Buffer.from('{ "name": "SkiFoo" }');
    fs.writeFileSync(path.join(rt, 'SkiFoo', 'SkiFoo.Prefab'), prefabBytes);
    const good = crypto.createHash('sha256').update(prefabBytes).digest('hex');
    const stale = '0'.repeat(64);
    const write = (d, name, pc) => fs.writeFileSync(path.join(d, name + '.manifest.json'), JSON.stringify({ name, prefab_contract: pc }));
    const src = 'gamedata-mirror/ImportedData/SkiFoo/SkiFoo.Prefab';
    const cases = [   // label, prefab_contract, expected problems, checked, snapshots
        ['current sha passes', { source: src, source_sha256: good, refrozen: {} }, 0, 1, 0],
        ['STALE sha fails', { source: src, source_sha256: stale, refrozen: {} }, 1, 1, 0],
        ['import-time snapshot (no refrozen) is not pinned', { source: src, source_sha256: stale }, 0, 0, 1],
        ['pinned prefab missing fails', { source: 'gamedata-mirror/ImportedData/SkiGone/SkiGone.Prefab', source_sha256: good, refrozen: {} }, 1, 0, 0],
    ];
    let bad = 0;
    for (const [label, pc, wantProblems, wantChecked, wantSnap] of cases) {
        write(dir, 'StM', pc);
        const r = manifestShaCheck(imp, rt);
        const ok = r.problems.length === wantProblems && r.checked === wantChecked && r.snapshots === wantSnap &&
                   (label !== 'STALE sha fails' || (r.problems[0].includes(stale.slice(0, 12)) && r.problems[0].includes(good.slice(0, 12)) &&
                                                   r.problems[0].includes('refreeze_m_manifests.py')));
        if (!ok) { console.log(`self-test FAIL: ${label}: ${JSON.stringify(r)}`); bad++; }
    }
    // a stale manifest under archive/ is history and is never checked
    write(dir, 'StM', { source: src, source_sha256: good, refrozen: {} });
    write(path.join(imp, 'archive', 'old'), 'old', { source: src, source_sha256: stale, refrozen: {} });
    if (manifestShaCheck(imp, rt).problems.length !== 0) { console.log('self-test FAIL: archive/ must be skipped'); bad++; }
    fs.rmSync(tmp, { recursive: true, force: true });
    console.log(`${bad ? 'FAIL' : 'PASS'}  MANIFESTSHA self-test: ${cases.length + 1} cases (a planted stale sha, a missing prefab, a snapshot, archive/)`);
    return bad;
}

// ---- CLOCKBONES (declared first: --self-test runs it on fixtures) -----------------------------------------------------------------
// The clock hands (assets/blender/clock_hands.py, ClockHandRules.cs): every ClockHour<k> / ClockMinute<k> bone is TimeRotation
// (m_Type 26) at m_Speed 2 / 24 turns a day, a child of the root, and its bindPose is the inverse of its rest (T(position) R(rotation)),
// so the skin matrix is the identity at rest (the root is identity, BONEROOT; the vertices are stored in the game frame).
// Bug class (r149 import): the Editor keeps a hand bone's rest rotation (+Y along the dial normal) but writes a bindPose built in the
// unmirrored FBX frame for the dials that face +-x (its x row negated): those hands would draw about 2|x| m off their dials.
function clockBoneProblems(text) {
    const out = [];
    const N = '(-?[0-9.]+(?:[eE][-+]?[0-9]+)?)';
    const T = '"\\$type":\\s*(?:"[^"]*"|\\d+),\\s*';
    const re = new RegExp('"name":\\s*"(Clock(?:Hour|Minute)\\d+)",([\\s\\S]*?)"m_SourceID"', 'g');
    for (const m of text.matchAll(re)) {
        const [name, b] = [m[1], m[2]];
        const num = (r) => { const x = b.match(r); return x ? x.slice(1).map(Number) : null; };
        const p = num(new RegExp(`"position":\\s*\\{\\s*${T}${N},\\s*${N},\\s*${N}`));
        const q = num(new RegExp(`"rotation":\\s*\\{\\s*${T}${N},\\s*${N},\\s*${N},\\s*${N}`));
        const type = num(/"m_Type":\s*(\d+)/), speed = num(new RegExp(`"m_Speed":\\s*${N}`)), par = num(/"parentId":\s*(-?\d+)/);
        if (!p || !q || !type || !speed || !par) { out.push(`${name}: a field is missing`); continue; }
        const want = name.startsWith('ClockHour') ? 2 : 24;
        if (type[0] !== 26) out.push(`${name}: m_Type ${type[0]}, want 26 (TimeRotation)`);
        if (Math.abs(speed[0] - want) > 1e-6) out.push(`${name}: m_Speed ${speed[0]}, want ${want} turns a day`);
        if (par[0] !== 0) out.push(`${name}: parentId ${par[0]}, want 0 (the root)`);
        const [x, y, z, w] = q;
        const R = [[1 - 2 * (y * y + z * z), 2 * (x * y - z * w), 2 * (x * z + y * w)],
                   [2 * (x * y + z * w), 1 - 2 * (x * x + z * z), 2 * (y * z - x * w)],
                   [2 * (x * z - y * w), 2 * (y * z + x * w), 1 - 2 * (x * x + y * y)]];
        let worst = 0;
        for (let r = 0; r < 4; r++) for (let c = 0; c < 4; c++) {
            const want3 = r < 3 ? (c < 3 ? R[c][r] : -(R[0][r] * p[0] + R[1][r] * p[1] + R[2][r] * p[2])) : (c < 3 ? 0 : 1);
            const got = num(new RegExp(`"m${r}${c}":\\s*${N}`));
            if (!got) { worst = Infinity; break; }
            worst = Math.max(worst, Math.abs(got[0] - want3));
        }
        if (!(worst <= 1e-3)) out.push(`${name}: bindPose is not the inverse of its rest (worst entry off by ${worst.toFixed(3)})`);
    }
    return out;
}
function clockSelfTest() {
    const bone = (name, q, bind, type = 26, speed = name.startsWith('ClockHour') ? 2 : 24) => {
        const keys = Object.entries(bind).map(([k, v]) => `"${k}": ${v}`).join(', ');
        return `{"name": "${name}", "position": {"$type": 9, -14.026, 20.5, 9.4}, "rotation": {"$type": 10, ${q.join(', ')}}, ` +
               `"scale": {"$type": 9, 1, 1, 1}, "bindPose": {"$type": 11, ${keys}}, "parentId": 0, "m_Type": ${type}, "m_Speed": ${speed}, ` +
               `"m_Acceleration": 0, "m_ConnectionID": 0, "m_SourceID": 0}`;
    };
    // rest +Y -> -x (q (0.5, -0.5, -0.5, -0.5)); the good bind = [R^T | -R^T p]
    const q = [0.5, -0.5, -0.5, -0.5];
    const good = { m00: 0, m01: 0, m02: -1, m03: 9.4, m10: -1, m11: 0, m12: 0, m13: -14.026, m20: 0, m21: 1, m22: 0, m23: -20.5,
                   m30: 0, m31: 0, m32: 0, m33: 1 };
    const cases = [
        ['consistent', bone('ClockHour0', q, good), 0],
        ['the import\'s mirrored x row', bone('ClockHour0', q, { ...good, m10: 1 }), 1],
        ['type left at None', bone('ClockMinute0', q, good, 0), 1],
        ['minute hand at the hour speed', bone('ClockMinute0', q, good, 26, 2), 1],
    ];
    let bad = 0;
    for (const [label, text, want] of cases) {
        const n = clockBoneProblems(text).length;
        if (n !== want) { console.log(`self-test FAIL: CLOCKBONES ${label}: ${n} problem(s), want ${want}`); bad++; }
    }
    console.log(`${bad ? 'FAIL' : 'PASS'}  CLOCKBONES self-test: ${cases.length} cases (a consistent bone, a mirrored bindPose row, a None type, a wrong speed)`);
    return bad;
}

// ---- PINDROP ------------------------------------------------------------------------------------------------------------------
function stripComments(src) {
    return src.replace(/\/\*[\s\S]*?\*\//g, '').replace(/\/\/[^\n]*/g, '');
}
const csFiles = fs.readdirSync(systems).filter(f => f.endsWith('.cs'));
let pinScanned = 0;
for (const f of csFiles) {
    const code = stripComments(fs.readFileSync(path.join(systems, f), 'utf8'));
    pinScanned++;
    // a grip top subtracted from a y by hand (the old pin: position.y -= gripTop)
    const bad = code.match(/\.y\s*-=\s*[\w.\[\]]*grip(Top)?\b[^;]*;/gi);
    if (bad) fail('PINDROP', `${f}: subtracts a grip top from a position by hand (${bad[0].trim()}); pose with LiftMoverMath.CarrierDrop`);
    // LiftLoopSampler.Pose takes the drop, never a grip top
    for (const m of code.matchAll(/LiftLoopSampler\.Pose\(([^;]*)\)/g))
        if (/grip/i.test(m[1])) fail('PINDROP', `${f}: LiftLoopSampler.Pose is passed a grip top (${m[1].trim()}), not the drop`);
}
const need = [
    ['SkiPrefabCatalogSystem.cs', /LiftMoverMath\.CarrierDrop\(/, 'the CarrierDrops view must be built with LiftMoverMath.CarrierDrop'],
    ['TramShuttleSystem.cs', /LiftMoverMath\.CarrierDrop\(/, 'the tram must drop its cabins with LiftMoverMath.CarrierDrop'],
    ['ChairPinSystem.cs', /CarrierDrops\b/, 'the pin and the mover must read the catalog CarrierDrops view'],
    ['LiftMoverMath.cs', /public static float CarrierDrop\(float gripTop, float gripTopAboveRopeM\)\s*\{\s*return gripTop - gripTopAboveRopeM;/,
        'CarrierDrop must stay grip top minus the rope point'],
];
for (const [f, re, why] of need) {
    const p = path.join(systems, f);
    if (!fs.existsSync(p)) { fail('PINDROP', `${f} missing`); continue; }
    if (!re.test(stripComments(fs.readFileSync(p, 'utf8')).replace(/\s+/g, ' ').replace(/\{ /g, '{').replace(/ \}/g, '}')) &&
        !re.test(stripComments(fs.readFileSync(p, 'utf8')))) fail('PINDROP', `${f}: ${why}`);
}

// ---- ROPELANE -------------------------------------------------------------------------------------------------------------------
const VANILLA_HV_LANE = '5d88ac45a40b30341a79535930e3b735';
const LV_WIRE = '37c8abdb015384f4e8b7ce9b5b2b6c9b';
// Still rope meshes (rope sag round): copies of the vanilla HV / LV cable lane meshes (463c051d... / bbb9724d..., same geometry and
// surface CIDs) with CurveProperties.m_HangingSwaying false, so the rope never sways away from its carriers. Every lift rope lane draws one.
const STILL = {
    hv: { name: 'SkiRopeStillHVA', geometry: 'fca90cab9a5b6a1f8aa088fe38f1dcb3' },   // the tram track rope
    lv: { name: 'SkiRopeStillLVA', geometry: '5d53b43c3c4f017f458bd94a1ab1275d' },   // the FG / DQ / GD haul ropes, the tram haul rope
};
const LIB = 'c030ee3ff256df91';
const groups = [
    { type: 'fixedGrip', lane: 'SkiFixedGripHaulRope', sag: 0.02,
      prefabs: ['SkiChairliftPiece', 'SkiLiftTowerFG12', 'SkiLiftTowerFG16', 'SkiLiftTowerFG20', `${LIB}/SkiLiftTowerFG2`,
                'SkiBaseStationBuilding', 'SkiTopStationBuilding'] },
    { type: 'detachable', lane: 'SkiDetachableHaulRope', sag: 0.025,
      prefabs: ['SkiDetachablePiece', 'SkiLiftTowerDQ10', 'SkiLiftTowerDQ12', 'SkiLiftTowerDQ14', 'SkiLiftTowerDQ16', 'SkiLiftTowerDQ18',
                'SkiLiftTowerDQ20', 'SkiDQBaseStationBuilding', 'SkiDQTopStationBuilding'] },
    { type: 'gondola', lane: 'SkiGondolaHaulRope', sag: 0.025,
      prefabs: ['SkiGondolaPiece', 'SkiLiftTowerGD12', 'SkiLiftTowerGD16', 'SkiLiftTowerGD20', 'SkiGondolaLattice25', 'SkiGondolaLattice32',
                'SkiGondolaLattice40', 'SkiGondolaBaseStationBuilding', 'SkiGondolaTopStationBuilding'] },
    { type: 'tbar', lane: 'SkiTBarHaulRope', sag: 0.01,
      prefabs: ['SkiTBarPiece', 'SkiTBarTower41A', 'SkiTBarTower44A', 'SkiTBarTower48A', 'SkiTBarTower41HoldA', 'SkiTBarTower44HoldA',
                'SkiTBarBaseStationBuilding', 'SkiTBarTopStationBuilding'] },
];
function prefabFile(rel) {
    const dir = path.join(root, rel);
    if (!fs.existsSync(dir)) return null;
    const base = path.basename(rel);
    const exact = path.join(dir, base + '.Prefab');
    if (fs.existsSync(exact)) return exact;
    // library layout: <Name>/<Name>_<hash>.Prefab
    const hit = fs.readdirSync(dir).find(f => f.startsWith(base + '_') && f.endsWith('.Prefab'));
    return hit ? path.join(dir, hit) : null;
}
let ropeFiles = 0;
// The still meshes: CurveProperties with m_HangingSwaying false (a swaying rope leaves its carriers in wind), the vanilla geometry.
const stillCid = {};
for (const [k, s] of Object.entries(STILL)) {
    const f = path.join(root, s.name, `${s.name} Mesh.Prefab`);
    if (!fs.existsSync(f)) { fail('ROPELANE', `still rope mesh ${s.name} Mesh not found under ${root}`); continue; }
    const t = fs.readFileSync(f, 'utf8');
    stillCid[k] = fs.readFileSync(f + '.cid', 'utf8').trim().toLowerCase();
    if (!/Game\.Prefabs\.CurveProperties/.test(t)) fail('ROPELANE', `${s.name} Mesh: no CurveProperties (ROPE-LANE INVARIANT: the rope draws as a rigid rod)`);
    if (!/"m_HangingSwaying":\s*false/.test(t)) fail('ROPELANE', `${s.name} Mesh: m_HangingSwaying is not false (the rope sways away from its carriers in wind)`);
    if (!t.includes(`CID:${s.geometry}`)) fail('ROPELANE', `${s.name} Mesh: geometry is not the vanilla cable ${s.geometry}`);
}
const laneMeshOk = (laneText, k, lane) => {
    if (!stillCid[k] || !laneText.includes(`CID:${stillCid[k]}`))
        fail('ROPELANE', `${lane}: mesh is not the still ${STILL[k].name} Mesh (${stillCid[k] || '?'}): every lift rope lane draws a still rope mesh`);
};
// The tram's two ropes: own lanes, the type's sag, the still meshes (track = HV, haul = LV).
for (const [lane, k] of [['SkiTramTrackRope', 'hv'], ['SkiTramHaulRope', 'lv']]) {
    const f = prefabFile(lane);
    if (!f) { fail('ROPELANE', `tram: lane prefab ${lane} not found under ${root}`); continue; }
    const t = fs.readFileSync(f, 'utf8');
    const hang = t.match(/"m_Hanging":\s*([0-9.]+)/);
    if (!hang || Math.abs(Number(hang[1]) - 0.04) > 1e-9) fail('ROPELANE', `${lane}: m_Hanging ${hang ? hang[1] : '?'} != the tram's 0.04 (rope sag round)`);
    laneMeshOk(t, k, lane);
}
for (const g of groups) {
    const laneFile = prefabFile(g.lane);
    if (!laneFile) { fail('ROPELANE', `${g.type}: lane prefab ${g.lane} not found under ${root}`); continue; }
    const laneText = fs.readFileSync(laneFile, 'utf8');
    const cid = fs.readFileSync(laneFile + '.cid', 'utf8').trim().toLowerCase();
    const hang = laneText.match(/"m_Hanging":\s*([0-9.]+)/);
    if (!hang || Math.abs(Number(hang[1]) - g.sag) > 1e-9) fail('ROPELANE', `${g.lane}: m_Hanging ${hang ? hang[1] : '?'} != the type's ${g.sag} (rope sag round, docs research rope-sag-2026-11-03)`);
    laneMeshOk(laneText, 'lv', g.lane);
    for (const rel of g.prefabs) {
        const f = prefabFile(rel);
        if (!f) { fail('ROPELANE', `${g.type}: ${rel} not found`); continue; }
        ropeFiles++;
        const text = fs.readFileSync(f, 'utf8');
        const refs = [...text.matchAll(/"m_Lane(?:Prefab)?":\s*\$fstrref:"(CID|UnityGUID):([0-9a-fA-F]{32})"/g)].map(m => m[2].toLowerCase());
        const rope = refs.filter(r => r !== LV_WIRE);
        if (rope.length < 2) fail('ROPELANE', `${rel}: ${rope.length} haul-rope lane reference(s), expected the pair`);
        for (const r of rope)
            if (r !== cid) fail('ROPELANE', `${rel}: rope lane ${r}${r === VANILLA_HV_LANE ? ' (the vanilla HV lane, sag 0.03)' : ''} is not ${g.lane} (${cid}): FindAnchor matches by lane prefab`);
    }
}

// ---- BONEROOT -----------------------------------------------------------------------------------------------------------------
// Every owned skinned mesh (a RenderPrefab with ProceduralAnimationProperties) has an identity ROOT bone: rotation (0, 0, 0, 1),
// scale (1, 1, 1), as every vanilla one (IndustrialACMachineRoof01 Mesh). The Editor import of our Blender FBX gives the root the
// armature's scene conversion (-90 deg about X, scale 100) while the bind poses assume identity, and the game composes the root into
// every skin matrix (ProceduralSkeletonSystem.GetSkinMatrices, ProceduralSkeletonSystem.cs:259-273): the mesh draws turned and 100x.
// The surgery sets the root to identity after each import (a re-import writes it back). Bug class: rig probe AlignRigProbeA, 2026-11-02.
const NUM = '(-?[0-9.]+(?:E[-+]?[0-9]+)?)';
// "$type": "6|UnityEngine.Quaternion, UnityEngine.CoreModule" (a comma inside the string) or a back-reference number
const TYPE = '"\\$type":\\s*(?:"[^"]*"|\\d+),\\s*';
const boneRe = new RegExp('"name":\\s*"([^"]+)",\\s*"position":\\s*\\{[^}]*\\},\\s*"rotation":\\s*\\{\\s*' + TYPE +
    `${NUM},\\s*${NUM},\\s*${NUM},\\s*${NUM}\\s*\\},\\s*"scale":\\s*\\{\\s*${TYPE}${NUM},\\s*${NUM},\\s*${NUM}\\s*\\}` +
    '[\\s\\S]*?"parentId":\\s*(-?\\d+)(?:,\\s*"m_Type":\\s*(\\d+))?', 'gi');
// OURBONES: a bone that our code writes (TrainPitchSystem: TrainFront* / TrainBack* / Head* / NoseTrain*, BullwheelSpinSystem:
// Bullwheel*) has bone type 0 (None) and an identity rest rotation. Vanilla animates every other type each frame
// (ObjectInterpolateSystem.cs:796-1056) and would fight our pose; the code turns a bone about its own axis on top of the rest rotation,
// and the art contract is an identity rest. Every LOD mesh of the asset carries the same bones of ours (a LOD without them draws
// frozen at rest while LOD0 moves). Bug class: a re-import keeps m_Type by bone name only when the prefab already had the component
// (AssetImportPipeline.cs:2407-2418); a renamed bone comes back as a new one, and a probe left on PoweredRotation spins on its own.
const OUR_BONE = /^(TrainFront|TrainBack|Head|NoseTrain|Bullwheel)/;
const ourBonesByMesh = new Map();   // "<dir>|<asset base name>" -> { lod0: Set | null, lods: [[file, Set]] }
function* ownedPrefabs(dir, top) {
    for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
        if (top && !(e.isDirectory() && (e.name.startsWith('Ski') || e.name === LIB))) continue;
        const p = path.join(dir, e.name);
        if (e.isDirectory()) yield* ownedPrefabs(p, false);
        else if (e.name.endsWith('.Prefab')) yield p;
    }
}
let skinned = 0, clockMeshes = 0;
for (const f of ownedPrefabs(root, true)) {
    const text = fs.readFileSync(f, 'utf8');
    if (!text.includes('Game.Prefabs.ProceduralAnimationProperties')) continue;
    skinned++;
    const clock = clockBoneProblems(text);
    if (/"name":\s*"Clock(?:Hour|Minute)\d+"/.test(text)) clockMeshes++;
    for (const p of clock) fail('CLOCKBONES', `${path.relative(root, f)}: ${p}`);
    const ours = new Set();
    for (const m of text.matchAll(boneRe)) {
        const [qx, qy, qz, qw, sx, sy, sz] = m.slice(2, 9).map(Number);
        if (OUR_BONE.test(m[1])) {
            ours.add(m[1]);
            if (m[10] === undefined || Number(m[10]) !== 0)
                fail('OURBONES', `${path.relative(root, f)}: bone ${m[1]} has m_Type ${m[10] === undefined ? '(not found)' : m[10]}; a bone our code ` +
                     'writes is type 0 (None)');
            if (Math.abs(qx) > 1e-4 || Math.abs(qy) > 1e-4 || Math.abs(qz) > 1e-4 || Math.abs(qw - 1) > 1e-4)
                fail('OURBONES', `${path.relative(root, f)}: bone ${m[1]} rest rotation (${qx}, ${qy}, ${qz}, ${qw}); the art contract is identity`);
        }
        if (Number(m[9]) !== -1) continue;
        if (Math.abs(qx) > 1e-4 || Math.abs(qy) > 1e-4 || Math.abs(qz) > 1e-4 || Math.abs(qw - 1) > 1e-4 ||
            Math.abs(sx - 1) > 1e-4 || Math.abs(sy - 1) > 1e-4 || Math.abs(sz - 1) > 1e-4)
            fail('BONEROOT', `${path.relative(root, f)}: root bone ${m[1]} rotation (${qx}, ${qy}, ${qz}, ${qw}) scale (${sx}, ${sy}, ${sz}); ` +
                 'set it to (0, 0, 0, 1) and (1, 1, 1) after the import (the bind poses assume identity)');
    }
    // group the meshes of one asset: "<Name> Mesh_<hash>.Prefab" is LOD0, "<Name>_LOD<n> Mesh_<hash>.Prefab" its LODs
    const fm = path.basename(f).match(/^(.*?)(_LOD\d+)? Mesh(?:_[0-9a-f]+)?\.Prefab$/i);
    if (fm) {
        const key = path.dirname(f) + '|' + fm[1];
        if (!ourBonesByMesh.has(key)) ourBonesByMesh.set(key, { lod0: null, lods: [], dir: path.dirname(f), name: fm[1] });
        if (fm[2]) ourBonesByMesh.get(key).lods.push([f, ours]);
        else ourBonesByMesh.get(key).lod0 = ours;
    }
}
let ourBoneMeshes = 0, wheelMeshes = 0, noseMeshes = 0;
for (const g of ourBonesByMesh.values()) {
    if (!g.lod0 || g.lod0.size === 0) continue;
    ourBoneMeshes++;
    if ([...g.lod0].some(n => n.startsWith('Bullwheel'))) wheelMeshes++;
    if ([...g.lod0].some(n => n.startsWith('NoseTrain'))) noseMeshes++;
    // a LOD mesh prefab of the asset with no ProceduralAnimationProperties at all never reached g.lods: find it on disk
    const lodFiles = fs.readdirSync(g.dir).filter(n => n.startsWith(g.name + '_LOD') && /_LOD\d+ Mesh(?:_[0-9a-f]+)?\.Prefab$/i.test(n));
    for (const n of lodFiles)
        if (!g.lods.some(([f]) => path.basename(f) === n))
            fail('OURBONES', `${path.relative(root, path.join(g.dir, n))}: no ProceduralAnimationProperties, but LOD0 has bones of ours ` +
                 `(${[...g.lod0].join(', ')}): this LOD draws frozen at rest`);
    for (const [f, set] of g.lods) {
        const missing = [...g.lod0].filter(n => !set.has(n)), extra = [...set].filter(n => !g.lod0.has(n));
        if (missing.length || extra.length)
            fail('OURBONES', `${path.relative(root, f)}: its bones differ from LOD0's (missing ${missing.join(', ') || 'none'}; extra ` +
                 `${extra.join(', ') || 'none'}): every LOD carries the same bones of ours`);
    }
}

// ---- CARRIERPASS ---------------------------------------------------------------------------------------------------------------
// The carriers are passable (GeometryFlags.Marker on their prefabs, an empty collision mask) for the whole lift-line tool session, not
// only while a station is placed: a section drawn to an existing tower gives that tower a Temp copy, validated against the permanent
// chairs of the neighbor section, and OverlapExisting refused the redo of a bulldozed middle section (field/2026-11-02/lifticon,
// DECISIONS 582). LiftLineToolSystem: OnStartRunning sets them passable, OnStopRunning hands back to the station window, and
// SetStationPlacing leaves them alone while the tool runs.
function methodBody(code, name) {
    const at = code.search(new RegExp(`\\b${name}\\s*\\([^)]*\\)\\s*\\{`));
    if (at < 0) return null;
    let i = code.indexOf('{', at), depth = 0;
    for (let j = i; j < code.length; j++) {
        if (code[j] === '{') depth++;
        else if (code[j] === '}' && --depth === 0) return code.slice(i, j + 1);
    }
    return null;
}
const toolFile = path.join(systems, 'LiftLineToolSystem.cs');
const toolCode = fs.existsSync(toolFile) ? stripComments(fs.readFileSync(toolFile, 'utf8')) : '';
const passRules = [
    ['OnStartRunning', /SetCarriersPassable\(\s*true\s*\)/, 'sets the carriers passable for the tool session'],
    ['OnStopRunning', /SetCarriersPassable\(\s*m_StationPlacing\s*\)/, 'hands the carriers back to the station window (SetCarriersPassable(m_StationPlacing))'],
    ['SetStationPlacing', /if\s*\(\s*!IsActive\s*\)\s*\{[^}]*SetCarriersPassable\(\s*placing\s*\)/, 'changes the carriers only while the tool is not running'],
    // The grips of a split carrier are separate objects, not carriers. They need the flag too (bridge 2026-11-03, F1: a section
    // delete next to riding chairs was refused, with OverlapExisting on SkiLiftChair4Grip / SkiTramCarriage).
    ['SetCarriersPassable', /GripTypes\.Keys/, 'marks the grips of split carriers (m_Catalog.GripTypes) as well as the carriers'],
];
for (const [name, re, why] of passRules) {
    const body = methodBody(toolCode, name);
    if (!body) fail('CARRIERPASS', `LiftLineToolSystem.${name} not found`);
    else if (!re.test(body)) fail('CARRIERPASS', `LiftLineToolSystem.${name} no longer ${why}: a section redo at an existing tower is refused (OverlapExisting on the neighbor's chairs)`);
}
// The vanilla Rebuild of a destroyed building (DestroyedBuildingSection.OnToggleRebuild: the upgrade tool with no prefab) copies a
// destroyed station with the line's end spans, their chairs and the next tower as Temps, validated against the chairs parked in the
// station (slot 9 FAIL 5). LiftLineHotkeySystem.OnUpdate opens the carrier window for it.
const hotkeyFile = path.join(systems, 'LiftLineHotkeySystem.cs');
// The update's body is OnUpdateBody (OnUpdate is the perf self-report's timing wrapper).
const hotkeyText = fs.existsSync(hotkeyFile) ? stripComments(fs.readFileSync(hotkeyFile, 'utf8')) : null;
const hotkeyBody = hotkeyText ? (methodBody(hotkeyText, 'OnUpdateBody') || methodBody(hotkeyText, 'OnUpdate')) : null;
if (!hotkeyBody) fail('CARRIERPASS', 'LiftLineHotkeySystem.OnUpdate not found');
else if (!/activeTool\s*==\s*m_UpgradeTool\s*&&\s*m_UpgradeTool\.prefab\s*==\s*null/.test(hotkeyBody) ||
         !/SetStationPlacing\([^;]*\brebuilding\b[^;]*\)/.test(hotkeyBody))
    fail('CARRIERPASS', 'LiftLineHotkeySystem.OnUpdate no longer opens the carrier window for the vanilla Rebuild (upgrade tool, no prefab): ' +
                        'a destroyed lift station cannot be rebuilt (OverlapExisting on its parked chairs)');
const passHooks = passRules.length + 1;

// ---- LADDER --------------------------------------------------------------------------------------------------------------------
// The tower placeholders' members (breakover-holddown-plan-2026-11-03 section 3.4; PIPELINE idiom "A tower head variant is a twin
// MEMBER"). The engine picks a placeholder member by its top alone (SubObjectSystem.cs:2189-2200: spare = top - (E + spec y)), and
// LiftTowerEdit.MemberOf reads a node's (member, head) back from its elevation at 0.05 m, so:
//   - every member top in a placeholder is unique by >= 0.1 m (the ladder, the twins, the GD lattice towers);
//   - a twin's E = its top - ladder[0] top stays within the line prefab's m_ElevationRange.max (beyond it a later vanilla edit is
//     unverified);
//   - a twin's rope anchors (ObjectSubLanes: lane prefab and curve) equal its support member's within 1 mm (the rope must not move
//     when the head changes; FindAnchor matches by lane prefab, LaneSystem.cs:4049);
//   - a twin is a member of its type's placeholder; the twins arrive together (none = pending import, OK; some = FAIL).
// Tops and twins come from LiftTowerPlanner.cs (the ladder and twin tables the planner uses); members and anchors from the root.
const LADDER_TYPES = [
    { ladder: 'FixedGripLadder', twins: 'FixedGripTwins', placeholder: 'SkiLiftTowerPlaceholder', line: 'SkiChairliftHV' },
    { ladder: 'DetachableLadder', twins: 'DetachableTwins', placeholder: 'SkiLiftTowerDQPlaceholder', line: 'SkiDetachableHV' },
    // The gondola placeholder also holds the lattice towers (not planner members): tops from lift_tower.py GD_LATTICE (25 / 32 / 40).
    { ladder: 'GondolaLadder', twins: 'GondolaTwins', placeholder: 'SkiGondolaTowerPlaceholder', line: 'SkiGondolaHV',
      extra: { SkiGondolaLattice25: 25, SkiGondolaLattice32: 32, SkiGondolaLattice40: 40 } },
    { ladder: 'TBarLadder', twins: 'TBarTwins', placeholder: 'SkiTBarTowerPlaceholder', line: 'SkiTBarHV' },
];
const LADDER_MIN_GAP_M = 0.1, ANCHOR_TOL_M = 0.001;

function csTable(src, field, re) {
    const at = src.indexOf(` ${field} =`);
    if (at < 0) return null;
    const end = src.indexOf('};', at);
    return [...src.slice(at, end).matchAll(re)];
}
// The comm wire's lane (the vanilla LV wire): not a rope, judged apart (a headed twin raises it with its head, DECISIONS 594 b).
const COMM_LANE = '37c8abdb015384f4e8b7ce9b5b2b6c9b';
/** Sub-lane anchors of a prefab text: [{lane, pts: [12 numbers]}], sorted. */
function anchorsOf(text) {
    const out = [];
    for (const m of text.matchAll(/"m_LanePrefab":\s*\$fstrref:"(?:CID|UnityGUID):([0-9a-fA-F]{32})"[\s\S]*?"m_BezierCurve":\s*\{([\s\S]*?)"m_NodeIndex"/g)) {
        const pts = [...m[2].matchAll(/"[xyz]":\s*(-?[0-9.]+(?:E[-+]?[0-9]+)?)/gi)].map(x => Number(x[1]));
        out.push({ lane: m[1].toLowerCase(), pts });
    }
    return out.sort((a, b) => (a.lane + a.pts.join()).localeCompare(b.lane + b.pts.join()));
}
/** The mesh prefab CID of an object prefab's m_Meshes[0]. */
const meshCidOf = text => { const m = text.match(/"m_Mesh":\s*\$fstrref:"CID:([0-9a-fA-F]{32})"/); return m ? m[1].toLowerCase() : null; };
/** True when a mesh prefab text carries a bone named Head (the DQ / GD head bone). */
const hasHeadBone = text => /"name":\s*"Head",\s*"position"/.test(text);
const sameAnchor = (a, b, dy = 0) => a.lane === b.lane && a.pts.length === b.pts.length &&
    a.pts.every((v, k) => Math.abs(v - b.pts[k] - (k % 3 === 1 ? dy : 0)) <= ANCHOR_TOL_M);
function placeholdersOf(text) {
    const m = text.match(/"m_Placeholders":\s*\{[\s\S]*?"\$rcontent":\s*\[([\s\S]*?)\]/);
    return m ? [...m[1].matchAll(/CID:([0-9a-fA-F]{32})/g)].map(x => x[1].toLowerCase()) : [];
}

/** The model the LADDER rules run on (loaded from the root and the C# tables). --self-test plants faults in a copy. */
function loadLadderModel() {
    const src = fs.readFileSync(path.join(systems, 'LiftTowerPlanner.cs'), 'utf8');
    const prefabs = {};   // name -> { placeholders: [cid], anchors, versioned, mesh, top }
    const headedMesh = new Set();   // CIDs of mesh prefabs with a Head bone
    for (const f of ownedPrefabs(root, true)) {
        const text = fs.readFileSync(f, 'utf8');
        if (hasHeadBone(text) && fs.existsSync(f + '.cid')) headedMesh.add(fs.readFileSync(f + '.cid', 'utf8').trim().toLowerCase());
        if (!/"m_Placeholders"/.test(text)) continue;
        const name = path.basename(f, '.Prefab').replace(/_[0-9a-f]{32}$/, '');
        prefabs[name] = { placeholders: placeholdersOf(text), anchors: anchorsOf(text), versioned: /^ {4}"version":\s*[1-9]/m.test(text),
                          mesh: meshCidOf(text) };
    }
    for (const p of Object.values(prefabs)) p.headed = !!p.mesh && headedMesh.has(p.mesh);
    const types = [];
    for (const t of LADDER_TYPES) {
        const ladder = (csTable(src, t.ladder, /new LiftTowerMember\("([^"]+)",\s*([0-9.]+)f\)/g) || []).map(m => ({ name: m[1], top: Number(m[2]) }));
        const twins = (csTable(src, t.twins, /new LiftTowerTwin\((\d+),\s*LiftTowerHead\.(\w+),\s*"([^"]+)",\s*([0-9.]+)f\)/g) || [])
            .map(m => ({ member: Number(m[1]), head: m[2], name: m[3], top: Number(m[4]) }));
        const phFile = prefabFile(t.placeholder);
        const lineFile = prefabFile(t.line);
        const range = lineFile && fs.readFileSync(lineFile, 'utf8').match(/"m_ElevationRange":\s*\{[^}]*"max":\s*(-?[0-9.]+)/);
        types.push({ placeholder: t.placeholder, ladderField: t.ladder, ladder, twins, extra: t.extra || {},
                     cid: phFile ? fs.readFileSync(phFile + '.cid', 'utf8').trim().toLowerCase() : null,
                     elevMax: range ? Number(range[1]) : NaN });
    }
    return { types, prefabs };
}

/** The LADDER rules on a model: returns the failure messages and a summary. */
function ladderRules(model) {
    const out = [];
    let pending = 0, present = 0, compared = 0;
    for (const t of model.types) {
        const P = t.placeholder;
        if (!t.cid) { out.push(`${P}: placeholder prefab not found under the root`); continue; }
        if (!t.ladder.length) { out.push(`${P}: no ${t.ladderField} table in LiftTowerPlanner.cs`); continue; }
        if (!Number.isFinite(t.elevMax)) out.push(`${P}: the line prefab's m_ElevationRange.max not found`);
        const tops = new Map();   // name -> top
        for (const m of t.ladder) tops.set(m.name, m.top);
        for (const tw of t.twins) tops.set(tw.name, tw.top);
        for (const [n, top] of Object.entries(t.extra)) tops.set(n, top);
        const members = Object.keys(model.prefabs).filter(n => model.prefabs[n].placeholders.includes(t.cid));
        for (const m of t.ladder)
            if (!members.includes(m.name)) out.push(`${P}: ladder member ${m.name} is not a member of the placeholder`);
        for (const n of members)
            if (!tops.has(n)) out.push(`${P}: member ${n} has no known top (not in ${t.ladderField} / the twin table / the lattice list): ` +
                                      'the engine picks members by top, so every member top must be known and unique');
        // unique tops >= 0.1 m over every member the engine can see (the mirror's) and every twin the planner may write
        const all = [...new Set([...members.filter(n => tops.has(n)), ...t.twins.map(x => x.name)])].map(n => [n, tops.get(n)])
            .sort((a, b) => a[1] - b[1]);
        for (let i = 1; i < all.length; i++)
            if (all[i][1] - all[i - 1][1] < LADDER_MIN_GAP_M - 1e-6)
                out.push(`${P}: tops of ${all[i - 1][0]} (${all[i - 1][1]}) and ${all[i][0]} (${all[i][1]}) are ${(all[i][1] - all[i - 1][1]).toFixed(3)} m apart ` +
                         `(< ${LADDER_MIN_GAP_M}): MemberOf (0.05 m) and the engine's score cannot tell them apart`);
        const top0 = t.ladder[0].top;
        const here = t.twins.filter(tw => model.prefabs[tw.name]);
        for (const tw of t.twins) {
            const support = t.ladder[tw.member];
            if (!support) { out.push(`${P}: twin ${tw.name} names ladder member ${tw.member}, which does not exist`); continue; }
            const e = tw.top - top0;
            if (Number.isFinite(t.elevMax) && e > t.elevMax + 1e-6)
                out.push(`${P}: twin ${tw.name} E ${e.toFixed(4)} is past the line's m_ElevationRange.max ${t.elevMax}`);
            if (!(tw.top > support.top)) out.push(`${P}: twin ${tw.name} top ${tw.top} is not above its member ${support.name} (${support.top})`);
            const p = model.prefabs[tw.name];
            if (!p) continue;
            if (!p.placeholders.includes(t.cid)) out.push(`${P}: twin ${tw.name} is not a member of the placeholder (SpawnableObject m_Placeholders)`);
            // LoadTwins finds a twin by PrefabID(type, name). Only a version-0 prefab gets that hashless alias (PrefabBase.OnDeserialized ->
            // MarkCurrentPrefabObsolete, PrefabBase.cs:80-111). A prefab with "version": 1 (copied from an Editor-saved member) hides the twin from the planner.
            if (p.versioned) out.push(`${P}: twin ${tw.name} has a top-level "version" >= 1: drop "version" / "m_prefabFormat" or LoadTwins misses it`);
            const ms = model.prefabs[support.name];
            if (!ms) { out.push(`${P}: twin ${tw.name}: its member ${support.name} not found`); continue; }
            compared++;
            const a = p.anchors.filter(x => x.lane !== COMM_LANE), b = ms.anchors.filter(x => x.lane !== COMM_LANE);
            let same = a.length === b.length && a.length > 0;
            for (let i = 0; same && i < a.length; i++) same = sameAnchor(a[i], b[i]);
            if (!same) out.push(`${P}: twin ${tw.name} anchors (ObjectSubLanes lane + curve) differ from ${support.name}'s: the rope moves when the head changes`);
            // The comm wire: a twin with a Head bone (DQ / GD letter T) carries it on a Root post raised with its head.
            // Its anchor is then the member's raised by the twin's top over the member's (lift_head.comm_anchor, manifest comm_anchor_new_y).
            // A twin without a Head bone keeps the member's. Both must also stay on the member's x / z.
            const ca = p.anchors.filter(x => x.lane === COMM_LANE), cb = ms.anchors.filter(x => x.lane === COMM_LANE);
            const raise = p.headed ? tw.top - support.top : 0;
            if (ca.length !== cb.length || !ca.every((x, i) => sameAnchor(x, cb[i], raise)))
                out.push(`${P}: twin ${tw.name} comm wire anchor is not ${support.name}'s ${p.headed ? `raised by its head (+${raise.toFixed(4)} m)` : 'unchanged (no Head bone)'}` +
                         `: the wire leaves the comm post`);
        }
        if (here.length === 0) pending += t.twins.length;
        else if (here.length < t.twins.length)
            out.push(`${P}: ${here.length} of ${t.twins.length} twins imported (missing ${t.twins.filter(tw => !model.prefabs[tw.name]).map(x => x.name).join(', ')}): ` +
                     'the twins arrive together');
        present += here.length;
    }
    return { out, summary: `LADDER ${model.types.length} placeholders, ${present} twins present (${compared} anchor sets compared), ${pending} pending import` };
}

function ladderSelfTest() {
    const base = loadLadderModel();
    const clone = () => JSON.parse(JSON.stringify(base));
    // a model with no twin imported (the root may hold them all since B2)
    const pending = () => {
        const m = clone();
        for (const t of m.types)
            for (const tw of t.twins) delete m.prefabs[tw.name];
        return m;
    };
    // a model with every twin imported as a faithful copy of its member (the surgery's target)
    const imported = () => {
        const m = clone();
        for (const t of m.types)
            for (const tw of t.twins) {
                const support = m.prefabs[t.ladder[tw.member].name];
                m.prefabs[tw.name] = { placeholders: [t.cid], anchors: JSON.parse(JSON.stringify(support ? support.anchors : [])) };
            }
        return m;
    };
    const cases = [
        ['clean, pending import', pending, 0],
        ['clean, the root as it is', clone, 0],
        ['clean, every twin imported', imported, 0],
        ['duplicate top (a twin 0.05 m over another member)', () => { const m = clone(); const t = m.types[1]; t.twins[0].top = t.twins[1].top + 0.05; return m; }, 1],
        ['E past m_ElevationRange.max', () => { const m = clone(); const t = m.types[1]; t.twins[2].top = t.ladder[0].top + t.elevMax + 0.5; return m; }, 1],
        ['offset anchor (5 mm)', () => { const m = imported(); const p = m.prefabs[m.types[0].twins[0].name]; p.anchors[0].pts[1] += 0.005; return m; }, 1],
        ['missing placeholder membership', () => { const m = imported(); m.prefabs[m.types[2].twins[1].name].placeholders = []; return m; }, 1],
        ['a partial import', () => { const m = pending(); const t = m.types[0]; const s = m.prefabs[t.ladder[0].name];
            m.prefabs[t.twins[0].name] = { placeholders: [t.cid], anchors: s.anchors }; return m; }, 1],
        ['a versioned twin (no hashless PrefabID alias)', () => { const m = imported(); m.prefabs[m.types[0].twins[0].name].versioned = true; return m; }, 1],
        ['a headed twin whose comm wire stayed at the member\'s', () => { const m = imported(); const t = m.types[1];
            m.prefabs[t.twins[0].name].headed = true; return m; }, 1],
        ['an unheaded twin whose comm wire moved (5 mm)', () => { const m = imported(); const p = m.prefabs[m.types[0].twins[0].name];
            const c = p.anchors.find(x => x.lane === COMM_LANE); c.pts[1] += 0.005; return m; }, 1],
        ['an unknown member',() => { const m = clone(); m.prefabs.SkiLiftTowerDQ10Stray = { placeholders: [m.types[1].cid], anchors: [] }; return m; }, 1],
    ];
    let bad = 0;
    for (const [label, make, wantFail] of cases) {
        const r = ladderRules(make());
        const ok = wantFail ? r.out.length >= 1 : r.out.length === 0;
        console.log(`${ok ? 'PASS' : 'FAIL'}  LADDER self-test: ${label}: ${r.out.length} failure(s)${r.out.length ? ' (' + r.out[0] + ')' : ''}`);
        if (!ok) bad++;
    }
    bad += manifestShaSelfTest();
    bad += clockSelfTest();
    console.log(bad ? `check-lift-align --self-test: ${bad} case(s) FAILED` : `check-lift-align --self-test: OK (${cases.length} LADDER cases + the MANIFESTSHA fixtures, every planted fault caught)`);
    process.exit(bad);
}

if (process.argv.includes('--self-test'))
    ladderSelfTest();
const ladder = ladderRules(loadLadderModel());
for (const m of ladder.out) fail('LADDER', m);

// ---- MANIFESTSHA ----------------------------------------------------------------------------------------------------------------
const shaRes = manifestShaCheck(path.join(repo, 'assets', 'import'), root);
for (const m of shaRes.problems) fail('MANIFESTSHA', m);
if (shaRes.checked === 0 && fs.existsSync(path.join(repo, 'assets', 'import', 'stations')))
    fail('MANIFESTSHA', 'no re-frozen station manifest under assets/import: the FG M manifests (prefab_contract.refrozen) are the pinned baselines');

if (failures.length) {
    for (const l of failures) console.log(l);
    process.exit(failures.length);
}
console.log(`check-lift-align: OK (PINDROP ${pinScanned} systems, ROPELANE ${ropeFiles} prefabs in ${groups.length} lift types, ` +
            `BONEROOT ${skinned} skinned meshes under ${path.relative(repo, root) || root}, CLOCKBONES ${clockMeshes} clock meshes, OURBONES ${ourBoneMeshes} assets with bones of ` +
            `ours (${wheelMeshes} with a bullwheel, ${noseMeshes} with a nose train), CARRIERPASS ${passHooks} tool hooks, ` +
            `${ladder.summary}, MANIFESTSHA ${shaRes.checked} re-frozen manifests pinned, ${shaRes.snapshots} import-time snapshots skipped)`);
