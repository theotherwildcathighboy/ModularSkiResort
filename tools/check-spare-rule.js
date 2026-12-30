#!/usr/bin/env node
// Gate SPARERULE (layout review P3, R1 1.0.6; docs/PIPELINE.md "Code mod: persisted data", spare rule). A persisted type with reserved
// fields (spare flag bits, spare ints, a reserved entity) is written by later builds that give those fields a meaning without a version
// bump. A writer that builds a fresh value with `new T(...)` or the static factory `T.New(...)` over an existing one wipes them. So every `new T(` / `T.New(` of a spare-rule type in
// the mod is either:
//   - a site that makes a NEW value (the entity has no T yet), marked on the same or the line above with `// SPARE-OK: <reason>`, or
//   - gone: change one field through the type's With<Field> helpers on the value as read.
// The type's own file is exempt (its constructor and helpers). A self-test plants both cases.
// Usage: node tools/check-spare-rule.js [--self-test]. Exit: number of findings.
'use strict';

const fs = require('fs');
const path = require('path');

// Spare-rule types and their own files. A new persisted type with reserved fields adds itself here.
const TYPES = { SkiCustodyVehicle: 'SkiCustodyVehicle.cs', SkiLiftService: 'SkiLiftService.cs', SkiTrail: 'SkiTrail.cs', SkiTrailPoint: 'SkiTrailPoint.cs', SkiTrailSnow: 'SkiTrailSnow.cs', SkiConverted: 'SkiConverted.cs', SkiAbility: 'SkiAbility.cs', SkiTrailHazard: 'SkiTrailHazard.cs', SkiTrailNumber: 'SkiTrailNumber.cs', SkiTrailFeature: 'SkiTrailFeature.cs', SkiLiftNumber: 'SkiLiftNumber.cs', SkiMapArea: 'SkiMapArea.cs', SkiMapLift: 'SkiMapArea.cs', SkiGroomingShed: 'SkiGroomingShed.cs', SkiPumpHouse: 'SkiPumpHouse.cs', SkiTrailSlide: 'SkiTrailSlide.cs', SkiSnowOrder: 'SkiSnowOrder.cs', SkiMapSlide: 'SkiMapSlide.cs', SkiSeasonMonth: 'SkiSeasonMonth.cs', SkiNews: 'SkiNews.cs', SkiAvalancheCannon: 'SkiAvalancheCannon.cs', SkiRecord: 'SkiRecord.cs', SkiTrailLoad: 'SkiTrailLoad.cs', SkiBusRoute: 'SkiBusRoute.cs' };
const MARK = /\/\/\s*SPARE-OK:\s*\S/;

function findings(file, text) {
    const out = [];
    const lines = text.split(/\r?\n/);
    for (const [type, own] of Object.entries(TYPES)) {
        if (path.basename(file) === own)
            continue;
        // `new T(` and the static factory `T.New(` both build a fresh value (`SkiTrailPoint.New(` is not `SkiTrail.New(`: word boundary + dot)
        const re = new RegExp('\\bnew\\s+' + type + '\\s*\\(|\\b' + type + '\\.New\\s*\\(');
        lines.forEach((l, i) => {
            const code = l.replace(/\/\/.*$/, '');
            if (!re.test(code))
                return;
            if (MARK.test(l) || (i > 0 && MARK.test(lines[i - 1])))
                return;
            out.push(`${file}:${i + 1}: ${new RegExp('\\b' + type + '\\.New\\s*\\(').test(code) ? type + '.New' : 'new ' + type}(...) without '// SPARE-OK: <reason>' (spare rule: over an existing value use the With<Field> helpers)`);
        });
    }
    return out;
}

function walk(dir) {
    return fs.readdirSync(dir, { withFileTypes: true }).flatMap((e) =>
        e.isDirectory() ? (['bin', 'obj'].includes(e.name) ? [] : walk(path.join(dir, e.name))) : e.name.endsWith('.cs') ? [path.join(dir, e.name)] : []);
}

if (process.argv.includes('--self-test')) {
    const bad = findings('X.cs', 'em.SetComponentData(v, new SkiCustodyVehicle(SkiCustodyVehicle.KindChair, Entity.Null));');
    const ok1 = findings('X.cs', '// SPARE-OK: the chair has no marker yet\nem.AddComponentData(v, new SkiCustodyVehicle(1, host));');
    const ok2 = findings('X.cs', 'em.AddComponentData(v, new SkiCustodyVehicle(1, host)); // SPARE-OK: new carrier');
    const own = findings('SkiCustodyVehicle.cs', 'var v = new SkiCustodyVehicle(1, host);');
    const comment = findings('X.cs', '// never new SkiCustodyVehicle(...) over an existing value');
    // F2 (1.1 layout freeze review): the two newest types and the static factory form
    const badNum = findings('X.cs', 'em.SetComponentData(t, new SkiTrailNumber(sign, 3));');
    const badFeat = findings('X.cs', 'em.SetComponentData(t, new SkiTrailFeature(1, 2));');
    const badNew = findings('X.cs', 'buf[i] = SkiTrailPoint.New(x, z, w, f);');
    const badNew2 = findings('X.cs', 'em.SetComponentData(e, SkiTrail.New(kind, flags, step, fee, day));');
    const okNew = findings('X.cs', 'em.AddComponentData(e, SkiTrail.New(kind, flags, step, fee, day)); // SPARE-OK: a new trail entity');
    const okNewAbove = findings('X.cs', '// SPARE-OK: a new trail entity\nem.AddComponentData(e, SkiTrailNumber.New(1));');
    const ownNew = findings('SkiTrailFeature.cs', 'return SkiTrailFeature.New(1, 2, 3);');
    const commentNew = findings('X.cs', '// never SkiTrail.New( over an existing value');
    const prefixOnly = findings('X.cs', 'var p = MySkiTrail.New(1);');   // another type's factory, not ours
    const pass = bad.length === 1 && ok1.length === 0 && ok2.length === 0 && own.length === 0 && comment.length === 0 &&
        badNum.length === 1 && badFeat.length === 1 && badNew.length === 1 && badNew2.length === 1 && okNew.length === 0 &&
        okNewAbove.length === 0 && ownNew.length === 0 && commentNew.length === 0 && prefixOnly.length === 0;
    console.log(`check-spare-rule --self-test: ${pass ? 'OK' : 'FAIL'} (14 planted cases)`);
    process.exit(pass ? 0 : 1);
}

const root = path.join(__dirname, '..', 'mod', 'SkiResortMod');
const all = [];
let files = 0;
for (const f of walk(root)) {
    files++;
    all.push(...findings(path.relative(path.join(__dirname, '..'), f), fs.readFileSync(f, 'utf8')));
}
for (const l of all)
    console.log(l);
console.log(`check-spare-rule: ${files} file(s), ${Object.keys(TYPES).length} spare-rule type(s), ${all.length} finding(s) - ${all.length ? 'FAIL' : 'PASS'}`);
process.exit(Math.min(all.length, 99));
