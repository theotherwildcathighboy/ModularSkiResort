#!/usr/bin/env node
// Gate CODEMADE: prefabs the code builds (CreateInstance + AddPrefab) have a (type, name) identity with no hash, and saves store it;
// a rename after a release turns saved ones into missing-prefab placeholders. The pinned names live in tools/shipped-prefabs.json
// ("codeMade" saved and pinned, "codeMadeUnsaved" listed only). This gate derives every code-made (type, name) from the source
// (SkiSkierCarrier, LiftLineIconAsset, SkiChirpRules chirps and accounts, AvalancheCloudAsset) and compares with the JSON:
// a pinned name the source no longer makes = FAIL exit 1; a derived saved name not pinned yet = NEW exit 2 (run tools\freeze-shipped.ps1);
// a file with AddPrefab( that no entry names as maker = FAIL exit 1.
// Usage: node tools/check-code-made.js [--self-test] [--emit] [--json <path>]   (--emit prints the derived list as JSON)
'use strict';
const fs = require('fs');
const path = require('path');

const ROOT = path.join(__dirname, '..');
const SYS = path.join(ROOT, 'mod', 'SkiResortMod', 'Systems');
const NOT_SAVED_WHY = 'effect carrier of never-saved short-lived owner entities (AvalancheCloudAsset header: nothing of ours is saved)';

function constString(text, name) {
    const m = new RegExp('\\bconst\\s+string\\s+' + name + '\\s*=\\s*"([^"]+)"').exec(text);
    if (!m) throw new Error(`no const string ${name}`);
    return m[1];
}

function stripComments(t) {
    return t.replace(/\/\*[\s\S]*?\*\//g, '').replace(/\/\/[^\n]*/g, '');
}

function enumMembers(text, name) {
    const m = new RegExp('\\benum\\s+' + name + '\\s*(?::\\s*\\w+\\s*)?\\{([^}]*)\\}').exec(stripComments(text));
    if (!m) throw new Error(`no enum ${name}`);
    return m[1].split(',').map((s) => s.trim().split(/\s*=/)[0]).filter(Boolean);
}

/** The members listed in `public static readonly <Type>[] <Field> = { ... };` as `<Type>.Member`. */
function arrayMembers(text, type, field) {
    const m = new RegExp(type + '\\[\\]\\s+' + field + '\\s*=\\s*\\{([^}]*)\\}').exec(stripComments(text));
    if (!m) throw new Error(`no array ${field}`);
    return [...m[1].matchAll(new RegExp('\\b' + type + '\\.(\\w+)', 'g'))].map((x) => x[1]);
}

/** SkiChirpRules.AccountOf: kind -> account member. case labels pile up until a `return SkiChirpAccount.X;`; default gets the rest. */
function accountOf(text, kinds) {
    const t = stripComments(text);
    const at = t.indexOf('SkiChirpAccount AccountOf(');
    if (at < 0) throw new Error('no AccountOf');
    const body = t.slice(at, t.indexOf('\n        }\n', at));
    const map = {};
    let pending = [];
    let dflt = null;
    for (const line of body.split('\n')) {
        const c = /case\s+SkiChirpKind\.(\w+)\s*:/.exec(line);
        if (c) pending.push(c[1]);
        if (/\bdefault\s*:/.test(line)) pending.push('*');
        const r = /return\s+SkiChirpAccount\.(\w+)\s*;/.exec(line);
        if (r) {
            for (const k of pending) {
                if (k === '*') dflt = r[1];
                else map[k] = r[1];
            }
            pending = [];
        }
    }
    if (dflt === null) throw new Error('AccountOf has no default');
    const out = {};
    for (const k of kinds) out[k] = map[k] || dflt;
    return out;
}

/** The derived list from the sources: [{ name, type, maker, saved }]. root = the mod's Systems folder. */
function derive(sys) {
    const rd = (f) => fs.readFileSync(path.join(sys, f), 'utf8');
    const out = [];
    const need = (cond, what) => { if (!cond) throw new Error(`source no longer shows: ${what}`); };

    const carrier = rd('SkiSkierCarrier.cs');
    need(/grip\.Clone\(PrefabName\)/.test(carrier) && /AddPrefab\(/.test(carrier), 'SkiSkierCarrier clones the grip as PrefabName and adds it');
    need(/new PrefabID\(nameof\(StaticObjectPrefab\), PrefabName\)/.test(carrier), 'SkiSkierCarrier PrefabID is StaticObjectPrefab + PrefabName');
    out.push({ name: constString(carrier, 'PrefabName'), type: 'StaticObjectPrefab', maker: 'SkiSkierCarrier.cs', saved: true });

    const icon = rd('LiftLineIconAsset.cs');
    need(/CreateInstance<NotificationIconPrefab>\(\)/.test(icon) && /\.name = spec\.Name/.test(icon) && /AddPrefab\(/.test(icon), 'LiftLineIconAsset makes a NotificationIconPrefab named by its Spec');
    need(/new Spec\(PrefabName, /.test(icon) && /new Spec\(LodgePrefabName, /.test(icon) && (icon.match(/= new Spec\(/g) || []).length === 2, 'LiftLineIconAsset has the two Specs PrefabName and LodgePrefabName');
    out.push({ name: constString(icon, 'PrefabName'), type: 'NotificationIconPrefab', maker: 'LiftLineIconAsset.cs', saved: true, since: '1.0.0' /* 1600a8dc, an ancestor of v1.0.0 */ });
    out.push({ name: constString(icon, 'LodgePrefabName'), type: 'NotificationIconPrefab', maker: 'LiftLineIconAsset.cs', saved: true, since: '1.2.0' });

    const rules = rd('SkiChirpRules.cs');
    const cat = rd('SkiChirpCatalog.cs');
    need(/CreateInstance<ChirpPrefab>\(\)/.test(cat) && /CreateInstance<ServiceChirpPrefab>\(\)/.test(cat) && /CreateInstance<ChirperAccount>\(\)/.test(cat), 'SkiChirpCatalog creates ChirpPrefab, ServiceChirpPrefab and ChirperAccount');
    need(/chirp\.name = SkiChirpRules\.PrefabName\(k\)/.test(cat) && /account\.name = SkiChirpRules\.AccountPrefabName\(a\)/.test(cat), 'SkiChirpCatalog names prefabs from SkiChirpRules');
    need(/public static string PrefabName\(SkiChirpKind k\) => ChirpPrefix \+ k;/.test(rules) && /public static string AccountPrefabName\(SkiChirpAccount a\) => AccountPrefix \+ a;/.test(rules), 'SkiChirpRules names are prefix + member');
    need(/AccountOf\(k\) == SkiChirpAccount\.None \? nameof\(ChirpPrefab\) : nameof\(ServiceChirpPrefab\)/.test(cat), 'SkiChirpCatalog type rule: None = ChirpPrefab, else ServiceChirpPrefab');
    const chirpPrefix = constString(rules, 'ChirpPrefix');
    const accountPrefix = constString(rules, 'AccountPrefix');
    const kinds = arrayMembers(rules, 'SkiChirpKind', 'Kinds');
    const accounts = arrayMembers(rules, 'SkiChirpAccount', 'Accounts');
    const accOf = accountOf(rules, kinds);
    for (const k of kinds)
        out.push({ name: chirpPrefix + k, type: accOf[k] === 'None' ? 'ChirpPrefab' : 'ServiceChirpPrefab', maker: 'SkiChirpCatalog.cs', saved: true });
    for (const a of accounts)
        out.push({ name: accountPrefix + a, type: 'ChirperAccount', maker: 'SkiChirpCatalog.cs', saved: true });

    const av = rd('AvalancheCloudAsset.cs');
    need(/CreateInstance<EffectPrefab>\(\)/.test(av) && /CreateInstance<TransformPrefab>\(\)/.test(av) && /AddPrefab\(/.test(av), 'AvalancheCloudAsset makes EffectPrefab and TransformPrefab');
    out.push({ name: constString(av, 'EffectName'), type: 'EffectPrefab', maker: 'AvalancheCloudAsset.cs', saved: false });
    out.push({ name: constString(av, 'CarrierName'), type: 'TransformPrefab', maker: 'AvalancheCloudAsset.cs', saved: false });
    out.push({ name: constString(av, 'RumbleEffectName'), type: 'EffectPrefab', maker: 'AvalancheCloudAsset.cs', saved: false });
    out.push({ name: constString(av, 'RumbleCarrierName'), type: 'TransformPrefab', maker: 'AvalancheCloudAsset.cs', saved: false });

    // the lift sounds: one EffectPrefab per row of LiftSoundRules.Table, named prefix + kind
    const ls = rd('LiftSoundAsset.cs');
    need(/CreateInstance<EffectPrefab>\(\)/.test(ls) && /prefab\.name = PrefabName\(def\.Kind\)/.test(ls) && /PrefabName\(LiftSoundKind kind\) => PrefabPrefix \+ kind;/.test(ls) && /AddPrefab\(/.test(ls), 'LiftSoundAsset makes one EffectPrefab per kind, named prefix + kind');
    const soundKinds = [...rd('LiftSoundRules.cs').matchAll(/new LiftSoundDef \{ Kind = LiftSoundKind\.(\w+)/g)].map((m) => m[1]);
    need(soundKinds.length > 0, 'LiftSoundRules.Table lists its kinds');
    for (const k of soundKinds)
        out.push({ name: constString(ls, 'PrefabPrefix') + k, type: 'EffectPrefab', maker: 'LiftSoundAsset.cs', saved: false });
    return out;
}

/** Files of the mod that call PrefabSystem.AddPrefab( (comments stripped). */
function addPrefabFiles(sys) {
    const out = [];
    const walk = (d) => {
        for (const e of fs.readdirSync(d, { withFileTypes: true })) {
            if (e.isDirectory()) { if (!['bin', 'obj'].includes(e.name)) walk(path.join(d, e.name)); }
            else if (e.name.endsWith('.cs') && /\.AddPrefab\(/.test(stripComments(fs.readFileSync(path.join(d, e.name), 'utf8')))) out.push(e.name);
        }
    };
    walk(path.join(sys, '..'));
    return out.sort();
}

const key = (e) => e.type + ':' + e.name;

/** Compare. pinned = the JSON's codeMade + codeMadeUnsaved lists. Returns { lines, code }. */
function compare(derived, pinnedSaved, pinnedUnsaved, makerFiles) {
    const lines = [];
    let code = 0;
    const dk = new Map(derived.map((e) => [key(e), e]));
    const all = [...pinnedSaved.map((e) => ({ ...e, saved: true })), ...pinnedUnsaved.map((e) => ({ ...e, saved: false }))];
    const pk = new Set(all.map(key));
    for (const e of all)
        if (!dk.has(key(e))) {
            lines.push(`FAIL  ${key(e)} is pinned in tools/shipped-prefabs.json (${e.saved ? 'codeMade, saved' : 'codeMadeUnsaved'}, since ${e.since}) but ${e.maker} no longer makes it: a rename or removal breaks saved ${e.saved ? 'prefab references' : 'nothing, but the list is stale'}`);
            code = 1;
        } else if (dk.get(key(e)).saved !== e.saved) {
            lines.push(`FAIL  ${key(e)} moved between codeMade and codeMadeUnsaved`);
            code = 1;
        }
    for (const e of derived)
        if (!pk.has(key(e))) {
            lines.push(`${e.saved ? 'NEW ' : 'WARN'}  ${key(e)} (${e.maker}) is made in code but not in tools/shipped-prefabs.json ${e.saved ? 'codeMade: run tools\\freeze-shipped.ps1 (append-only)' : 'codeMadeUnsaved'}`);
            if (code === 0) code = 2;
        }
    const listedMakers = new Set(all.map((e) => e.maker).concat(derived.map((e) => e.maker)));
    for (const f of makerFiles)
        if (!listedMakers.has(f)) {
            lines.push(`FAIL  ${f} calls AddPrefab( but no codeMade / codeMadeUnsaved entry names it as maker: a new code-made prefab is unlisted (add a derivation to tools/check-code-made.js)`);
            code = 1;
        }
    return { lines, code };
}

function selfTest() {
    const results = [];
    const t = (name, ok) => results.push([name, ok]);
    // synthetic mini-source
    const tmp = fs.mkdtempSync(path.join(require('os').tmpdir(), 'cm-'));
    const sys = path.join(tmp, 'mod', 'Systems');
    fs.mkdirSync(sys, { recursive: true });
    const put = (f, s) => fs.writeFileSync(path.join(sys, f), s);
    const real = (f) => fs.readFileSync(path.join(SYS, f), 'utf8');
    for (const f of ['SkiSkierCarrier.cs', 'LiftLineIconAsset.cs', 'SkiChirpRules.cs', 'SkiChirpCatalog.cs', 'AvalancheCloudAsset.cs', 'LiftSoundAsset.cs', 'LiftSoundRules.cs']) put(f, real(f));
    const base = derive(sys);
    t('derives the real source', base.length >= 24 && base.some((e) => e.name === 'SkiSkierCarrierA') && base.some((e) => e.name === 'SkiLiftLineNeeded'));
    t('21 chirp-family names (19 kinds + 2 accounts)', base.filter((e) => e.maker === 'SkiChirpCatalog.cs').length === 21);
    t('chirp types follow AccountOf', base.find((e) => e.name === 'SkiChirpLocalUp').type === 'ChirpPrefab' && base.find((e) => e.name === 'SkiChirpSeasonOpen').type === 'ServiceChirpPrefab');
    const saved = base.filter((e) => e.saved).map((e) => ({ name: e.name, type: e.type, maker: e.maker, since: '1.1.0' }));
    const unsaved = base.filter((e) => !e.saved).map((e) => ({ name: e.name, type: e.type, maker: e.maker, since: '1.1.0' }));
    const files = ['AvalancheCloudAsset.cs', 'LiftLineIconAsset.cs', 'LiftSoundAsset.cs', 'SkiChirpCatalog.cs', 'SkiSkierCarrier.cs'];
    t('a matching list passes', compare(base, saved, unsaved, files).code === 0);
    // rename a chirp prefix: every pinned chirp is gone, and new names appear
    put('SkiChirpRules.cs', real('SkiChirpRules.cs').replace('ChirpPrefix = "SkiChirp"', 'ChirpPrefix = "SkiTweet"'));
    const renamed = compare(derive(sys), saved, unsaved, files);
    t('a renamed chirp prefix FAILS (exit 1)', renamed.code === 1 && renamed.lines.some((l) => l.startsWith('FAIL') && l.includes('ChirpPrefab:SkiChirpLocalUp')));
    put('SkiChirpRules.cs', real('SkiChirpRules.cs'));
    // rename the carrier
    put('SkiSkierCarrier.cs', real('SkiSkierCarrier.cs').replace('PrefabName = "SkiSkierCarrierA"', 'PrefabName = "SkiSkierCarrierB"'));
    const rc = compare(derive(sys), saved, unsaved, files);
    t('a renamed carrier FAILS (exit 1)', rc.code === 1 && rc.lines.some((l) => l.includes('StaticObjectPrefab:SkiSkierCarrierA')));
    put('SkiSkierCarrier.cs', real('SkiSkierCarrier.cs'));
    // an appended chirp kind is NEW, not a FAIL
    put('SkiChirpRules.cs', real('SkiChirpRules.cs').replace('AvalancheStreet = 18,', 'AvalancheStreet = 18, BrandNew = 19,').replace(/SkiChirpKind\.AvalancheStreet,(\r?\n)/, 'SkiChirpKind.AvalancheStreet, SkiChirpKind.BrandNew,$1'));
    const nw = compare(derive(sys), saved, unsaved, files);
    t('an appended kind is NEW (exit 2)', nw.code === 2 && nw.lines.some((l) => l.startsWith('NEW ') && l.includes('SkiChirpBrandNew')));
    put('SkiChirpRules.cs', real('SkiChirpRules.cs'));
    // an unlisted maker file
    t('an unlisted AddPrefab file FAILS', compare(base, saved, unsaved, files.concat(['SomeNewMaker.cs'])).code === 1);
    // a source that no longer shows the creation call throws (a refactor must update this gate)
    put('SkiSkierCarrier.cs', real('SkiSkierCarrier.cs').replace('grip.Clone(PrefabName)', 'grip.Clone("X")'));
    let threw = false;
    try { derive(sys); } catch (e) { threw = /no longer shows/.test(e.message); }
    t('a changed creation call throws', threw);
    put('SkiSkierCarrier.cs', real('SkiSkierCarrier.cs'));
    // comments do not count as an AddPrefab call
    put('Comment.cs', '// prefabs.AddPrefab(x);\n/* y.AddPrefab(z) */');
    t('AddPrefab in a comment is ignored', !addPrefabFiles(sys).includes('Comment.cs'));
    put('Real.cs', 'void F(){ prefabs.AddPrefab(x); }');
    t('AddPrefab in code is found', addPrefabFiles(sys).includes('Real.cs'));
    fs.rmSync(tmp, { recursive: true, force: true });
    const bad = results.filter((r) => !r[1]);
    for (const [n, ok] of results) if (!ok) console.log(`self-test FAIL: ${n}`);
    console.log(`check-code-made --self-test: ${bad.length ? 'FAIL' : 'OK'} (${results.length} planted cases)`);
    process.exit(bad.length ? 1 : 0);
}

const args = process.argv.slice(2);
if (args.includes('--self-test')) selfTest();
const derived = derive(SYS);
if (args.includes('--emit')) {
    console.log(JSON.stringify(derived.map((e) => ({ ...e, why: e.saved ? undefined : NOT_SAVED_WHY }))));
    process.exit(0);
}
const jsonPath = args.includes('--json') ? args[args.indexOf('--json') + 1] : path.join(__dirname, 'shipped-prefabs.json');
const json = JSON.parse(fs.readFileSync(jsonPath, 'utf8'));
if (!Array.isArray(json.codeMade) || !Array.isArray(json.codeMadeUnsaved)) {
    console.log(`FAIL  ${path.basename(jsonPath)} has no codeMade / codeMadeUnsaved list (run tools\\freeze-shipped.ps1)`);
    process.exit(1);
}
const r = compare(derived, json.codeMade, json.codeMadeUnsaved, addPrefabFiles(SYS));
for (const l of r.lines) console.log(l);
console.log(`check-code-made: ${derived.filter((e) => e.saved).length} saved + ${derived.filter((e) => !e.saved).length} unsaved code-made prefab(s) in the source, ` +
    `${json.codeMade.length} + ${json.codeMadeUnsaved.length} listed - ${r.code === 0 ? 'PASS' : r.code === 2 ? 'NEW (unlisted additions)' : 'FAIL'}`);
process.exit(r.code);
