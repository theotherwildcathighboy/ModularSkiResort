#!/usr/bin/env node
// Gate STATIONLANES (DECISIONS 742, docs/research/1.1/PEDLANES-RESEARCH.md option A; docs/PIPELINE.md "No pedestrian lanes on
// stations"). Our lift stations carry no walk lanes:
//   - no pedestrian lane in a station's ObjectSubLanes (owner-scoped path nodes make it an island: no vanilla object has one), and
//   - no walk-path sub-net (vanilla "Invisible Pedestrian Path", 934ebd9c..., or any own PathwayPrefab) in its ObjectSubNets until a
//     connectivity gate exists. Why: a door linked to an island lane switches the road-front fallback off (PathfindTargetSeeker.cs:762,
//     1.7.0f1) and makes the station unreachable, and PickReleaseSpot prefers the nearest lane, so riders released onto an island vanish.
// A station = an owned prefab directory named Ski*StationBuilding. Every m_LanePrefab / m_NetPrefab reference must be either
//   - an owned CID whose prefab is no pedestrian lane (no Game.Prefabs.PedestrianLane component) and no PathwayPrefab, or
//   - a vanilla GUID on ALLOW (reviewed: not a walk lane). Any other vanilla GUID fails until it is reviewed and added here.
// Usage: node tools/check-station-lanes.js [--imported <ImportedData>] [--self-test]. Default: the repo's gamedata-mirror\ImportedData.
// Exit: number of findings (at most 99).
'use strict';

const fs = require('fs');
const path = require('path');

// Reviewed vanilla lane / net GUIDs on stations: what each is and why it is no walk lane.
const ALLOW = {
    '37c8abdb015384f4e8b7ce9b5b2b6c9b': 'Low-voltage wire lane (power, the LV drop and wire anchors)',
};
// Named walk paths (vanilla), for a clearer message.
const WALK = {
    '934ebd9c': 'Invisible Pedestrian Path (vanilla walk-path sub-net)',
};
const REF = /"m_(Lane|Net)Prefab"\s*:\s*\$fstrref:"(CID|UnityGUID):([0-9a-fA-F]+)"/g;
const PEDESTRIAN_OWN = /Game\.Prefabs\.PedestrianLane\s*,|Game\.Prefabs\.PathwayPrefab\s*,/;

/** Findings for one station's prefab text. cidText(cid) returns the owned prefab text of a CID, or null when not owned / not found. */
function findings(name, text, cidText) {
    const out = [];
    let m;
    REF.lastIndex = 0;
    while ((m = REF.exec(text)) !== null) {
        const kind = m[1] === 'Lane' ? 'ObjectSubLanes' : 'ObjectSubNets';
        const id = m[3].toLowerCase();
        if (m[2] === 'UnityGUID') {
            if (ALLOW[id])
                continue;
            const walk = Object.keys(WALK).find((p) => id.startsWith(p));
            out.push(walk
                ? `${name}: ${kind} references ${WALK[walk]} ${id}: no walk lanes on stations (PEDLANES-RESEARCH option A; a walk-path sub-net needs the connectivity gate first)`
                : `${name}: ${kind} references vanilla ${id}, not reviewed: if it is no walk lane, add it to ALLOW in tools/check-station-lanes.js with its reason`);
            continue;
        }
        const own = cidText(id);
        if (own === null)
            continue;   // not an owned prefab here: RESOLVE reports a missing CID
        if (PEDESTRIAN_OWN.test(own))
            out.push(`${name}: ${kind} references own prefab CID ${id}, a pedestrian lane or walk path: no walk lanes on stations (PEDLANES-RESEARCH option A)`);
    }
    return out;
}

function walkFiles(dir, suffix) {
    let out = [];
    for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
        const p = path.join(dir, e.name);
        if (e.isDirectory())
            out = out.concat(walkFiles(p, suffix));
        else if (e.name.endsWith(suffix))
            out.push(p);
    }
    return out;
}

if (process.argv.includes('--self-test')) {
    const own = {
        aaaa: '{"$type": "0|Game.Prefabs.NetLaneGeometryPrefab, Game", "components": [{"$type": "3|Game.Prefabs.UtilityLane, Game"}]}',
        bbbb: '{"$type": "0|Game.Prefabs.NetLanePrefab, Game", "components": [{"$type": "3|Game.Prefabs.PedestrianLane, Game"}]}',
        cccc: '{"$type": "0|Game.Prefabs.PathwayPrefab, Game"}',
    };
    const cid = (c) => (c in own ? own[c] : null);
    const lane = (ref) => `"m_LanePrefab": $fstrref:"${ref}",`;
    const net = (ref) => `"m_NetPrefab": $fstrref:"${ref}",`;
    const clean = findings('Clean', lane('CID:aaaa') + lane('UnityGUID:37c8abdb015384f4e8b7ce9b5b2b6c9b') + net('CID:dddd'), cid);
    const walkNet = findings('WalkNet', net('UnityGUID:934ebd9c00000000000000000000d0d0'), cid);
    const ownPed = findings('OwnPed', lane('CID:bbbb'), cid);
    const ownPath = findings('OwnPath', net('CID:cccc'), cid);
    const unknown = findings('Unknown', lane('UnityGUID:0123456789abcdef0123456789abcdef'), cid);
    const pass = clean.length === 0 && walkNet.length === 1 && /Invisible Pedestrian Path/.test(walkNet[0]) && ownPed.length === 1 &&
        ownPath.length === 1 && unknown.length === 1 && /not reviewed/.test(unknown[0]);
    console.log(`check-station-lanes --self-test: ${pass ? 'OK' : 'FAIL'} (5 planted cases)`);
    if (!pass)
        console.log(JSON.stringify({ clean, walkNet, ownPed, ownPath, unknown }, null, 1));
    process.exit(pass ? 0 : 1);
}

const ai = process.argv.indexOf('--imported');
const root = ai > 0 && process.argv[ai + 1] ? process.argv[ai + 1] : path.join(__dirname, '..', 'gamedata-mirror', 'ImportedData');
if (!fs.existsSync(root)) {
    console.log(`check-station-lanes: ImportedData not found: ${root} - FAIL`);
    process.exit(1);
}
// CID -> owned prefab path (X.Prefab.cid holds the CID of X.Prefab)
const byCid = new Map();
for (const f of walkFiles(root, '.Prefab.cid')) {
    const id = fs.readFileSync(f, 'utf8').trim().toLowerCase();
    byCid.set(id, f.slice(0, -4));
}
const cidText = (id) => {
    const p = byCid.get(id);
    return p && fs.existsSync(p) ? fs.readFileSync(p, 'utf8') : null;
};
const all = [];
let stations = 0;
for (const e of fs.readdirSync(root, { withFileTypes: true })) {
    if (!e.isDirectory() || !/^Ski\w*StationBuilding$/.test(e.name))
        continue;
    const f = path.join(root, e.name, e.name + '.Prefab');
    if (!fs.existsSync(f))
        continue;
    stations++;
    all.push(...findings(e.name, fs.readFileSync(f, 'utf8'), cidText));
}
for (const l of all)
    console.log(l);
const ok = all.length === 0 && stations > 0;
console.log(`check-station-lanes: ${stations} station prefab(s), ${all.length} finding(s) - ${ok ? 'PASS' : 'FAIL'}`);
process.exit(stations === 0 ? 1 : Math.min(all.length, 99));
