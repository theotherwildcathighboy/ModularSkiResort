#!/usr/bin/env node
// test-bridge-scripts.mjs: br.mjs, bridge-call.mjs, cdp.mjs, soak-save.mjs and trip-compare.mjs against a stand-in for the game (fake-game.mjs). No game, no
// build, no network beyond 127.0.0.1; saves, logs and the game process are stand-ins in a temp folder. About 40 seconds. Runs in CI and gates.ps1.
//   node tools/testbridge/test-bridge-scripts.mjs [--only <text in the test name>] [--bench [<older bridge-call.mjs>]]
import { spawn } from 'node:child_process';
import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import vm from 'node:vm';
import { cell, holds, parseWatch, words } from './watch.mjs';
import { findMap, mapLines, parseNewCity } from './newcity.mjs';
import { BuildWorld, FakeGame, MenuWorld, LineWorld, opsOf } from './fake-game.mjs';
import { pageExpression } from './cdp.mjs';
import { parseArgs as brArgs, toRequest } from './br.mjs';
import { gameDate, dateOfHours, hubEnums, pick } from './run-lib.mjs';
import { compare, expectedHours, load, monthBefore, readLog, readMarket, shareVerdict, total } from './trip-compare.mjs';
import { csvRow, endHours, estimate, modCost, monthsToRun, parseArgs, parseMonth } from './soak-save.mjs';

const here = path.dirname(fileURLToPath(import.meta.url));
const fx = JSON.parse(fs.readFileSync(path.join(here, 'fixtures', 'soak-replies.json'), 'utf8'));
const args = process.argv.slice(2), only = args.includes('--only') ? args[args.indexOf('--only') + 1] : '';
const tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'srm-bridge-test-'));
const at = (text) => gameDate(text).hours;
const tests = [], test = (name, fn) => tests.push({ name, fn });

function run(script, argv, env = {}) {
    return new Promise((resolve) => {
        const p = spawn(process.execPath, [path.isAbsolute(script) ? script : path.join(here, script), ...argv], { env: { ...process.env, ...env } });
        let out = '';
        p.stdout.on('data', (d) => { out += d; }); p.stderr.on('data', (d) => { out += d; });
        p.on('close', (code) => resolve({ code, out }));
    });
}
const b64 = (t) => Buffer.from(t).toString('base64');

/** A game user folder with one save, a stand-in game process, the stub for the PowerShell scripts, and the environment that points at them. */
function world(name, game, { running = true, saveText = 'the city' } = {}) {
    const dir = path.join(tmp, name), data = path.join(dir, 'data'), saves = path.join(data, 'Saves', '1');
    fs.mkdirSync(saves, { recursive: true }); fs.mkdirSync(path.join(data, 'Logs'), { recursive: true });
    fs.writeFileSync(path.join(saves, 'My City.cok'), saveText); fs.writeFileSync(path.join(saves, 'My City.cok.cid'), 'f'.repeat(32));
    const modLog = path.join(data, 'Logs', 'SkiResortMod.Mod.log'), steam = path.join(dir, 'steam.log'), pidFile = path.join(dir, 'pid'), calls = path.join(dir, 'calls.txt'), stub = path.join(dir, 'stub.cjs');
    fs.writeFileSync(modLog, '[t] [ERROR]  an old line from the load\n'); fs.writeFileSync(steam, '');
    const proc = spawn(process.execPath, ['-e', 'setInterval(() => {}, 1000)']);
    if (running) fs.writeFileSync(pidFile, String(proc.pid));
    fs.writeFileSync(stub, `const fs = require('fs'); const a = process.argv.slice(2); fs.appendFileSync(${JSON.stringify(calls)}, a.join(' ') + '\\n');
if (a[0] === 'start-game.ps1') fs.writeFileSync(${JSON.stringify(pidFile)}, '${proc.pid}');\n`);
    return { dir, saves, modLog, steam, proc, calls, out: path.join(dir, 'out'),
        env: { SRM_GAME_DATA: data, SRM_GAME_PID_FILE: pidFile, SRM_STEAM_GAMEPROCESS_LOG: steam, SRM_SOAK_PS_STUB: stub, GAMEFACE_HOST: '127.0.0.1', GAMEFACE_PORT: String(game.port),
            SRM_SOAK_POLL_MS: '40', SRM_SOAK_SETTLE_MS: '20', SRM_SOAK_HUNG_S: '3' },
        crash(code) {
            const t = new Date(), p = (n) => String(n).padStart(2, '0');
            fs.appendFileSync(steam, `[${t.getFullYear()}-${p(t.getMonth() + 1)}-${p(t.getDate())} ${p(t.getHours())}:${p(t.getMinutes())}:${p(t.getSeconds())}] AppID 949230 no longer tracking PID ${proc.pid}, exit code ${code}\n`);
            proc.kill();
        },
        end() { proc.kill(); } };
}
const soak = (w, argv) => run('soak-save.mjs', ['--out', w.out, ...argv], w.env);
const rows = (w) => fs.readFileSync(path.join(w.out, 'samples.csv'), 'utf8').trim().split('\n');
const jsonl = (w) => fs.readFileSync(path.join(w.out, 'samples.jsonl'), 'utf8').trim().split('\n').map((l) => JSON.parse(l));
const text = (w) => fs.readFileSync(path.join(w.out, 'summary.md'), 'utf8');
async function withGame(o, fn) { const g = await new FakeGame(fx, o).listen(); try { return await fn(g); } finally { g.close(); } }

// ---- no process at all ------------------------------------------------------------------------------------------------------------------
test('dates: the game writes the month as a day of January', () => {
    assert.deepEqual([gameDate('2029-01-02 11:15').month, gameDate('2029-01-02 11:15').text], [2, '2029-02 11:15']);
    assert.equal(dateOfHours(at('2028-01-12 23:00') + 1).text, '2029-01 00:00');
});
test('dates: --through, --until, a month without a year, a past date', () => {
    const nov = gameDate('2028-01-11 17:00'), end = (o) => dateOfHours(endHours(nov, o)).text;
    assert.equal(end({ through: 'April' }), '2029-05 00:00'); assert.equal(end({ until: '4' }), '2029-04 00:00');
    assert.equal(end({ through: 'nov' }), '2028-12 00:00'); assert.equal(end({ until: 'November' }), '2029-11 00:00');
    assert.equal(end({ through: '2030-01' }), '2030-02 00:00'); assert.throws(() => endHours(nov, { until: '2028-05' }), /already past/);
    assert.throws(() => parseMonth('Smarch'), /no month/); assert.throws(() => parseMonth('13'), /no month/);
});
test('estimate: a skipped summer takes no time', () => {
    const a = at('2028-01-11 00:00'), b = at('2029-01-11 00:00');
    assert.equal(monthsToRun(a, b, {}), 12); assert.equal(monthsToRun(a, b, { skipFrom: 5, skipTo: 9 }), 7);
    assert.deepEqual(estimate(5), { from: 70, to: 90 });
});
test('arguments: a typing error stops the run', () => {
    for (const bad of [['--save', 'x'], ['--through', '4'], ['--save', 'x', '--through', '4', '--spede', '8'], ['--save', 'x', '--through', '4', '--skip', '10-3'], ['--save', 'x', '--through', '4', '--every', '0'], ['--save', 'x', '--through', '4', '--until', '5']]) assert.throws(() => parseArgs(bad));
    assert.equal(parseArgs(['--save', 'x', '--through', '4', '--skip-summer']).skipTo, 9);
});
test('the mod meter: a difference, and a new window after 300 s', () => {
    assert.equal(modCost({ frames: 300, modSumMs: 300, frameSumMs: 6000 }, { frames: 100, modSumMs: 100, frameSumMs: 2000 }).ms, 1);
    assert.equal(modCost({ frames: 50, modSumMs: 100, frameSumMs: 1000 }, { frames: 9000, modSumMs: 9000, frameSumMs: 1 }).ms, 2);
    assert.equal(modCost({ ok: false }, null), null);
});
test('br arguments: key=value, raw JSON, + and --pick per call', () => {
    assert.deepEqual(toRequest(['look', 'x=10', 'on=true', 'name=Lift 4', 'at=[1,2]']), { op: 'look', x: 10, on: true, name: 'Lift 4', at: [1, 2] });
    assert.deepEqual(toRequest(['{"op":"status"}']), { op: 'status' }); assert.throws(() => toRequest(['look', 'x']), /key=value/);
    const p = brArgs(['a', '--pick', 'x.y,z', '+', 'b', 'k=1', '--max', '5']);
    assert.deepEqual([p.calls.length, p.calls[0].pick, p.calls[1].pick, p.opts.max], [2, ['x.y', 'z'], null, '5']);
});
test('br arguments: a line name with a space, a point with a radius', () => {
    assert.deepEqual(toRequest(['why', 'citizen=123456:7']), { op: 'why', citizen: '123456:7' }, 'an entity id stays text');
    assert.deepEqual(toRequest(['why', 'near=-100,250.5,400']), { op: 'why', near: '-100,250.5,400' });
    assert.deepEqual(toRequest(['why', 'near=346188:3,300']), { op: 'why', near: '346188:3,300' }); assert.equal(toRequest(['parking', 'near=SkiLodgeGrand']).near, 'SkiLodgeGrand');
    assert.deepEqual(toRequest(['trip', 'from=-120,340.5', 'to=98765:3']), { op: 'trip', from: '-120,340.5', to: '98765:3' }, 'a point and an id stay text');
    assert.deepEqual(toRequest(['trip', 'citizen=1940332:1']), { op: 'trip', citizen: '1940332:1' });
    assert.deepEqual(toRequest(['parking', 'near=10,-20,600']), { op: 'parking', near: '10,-20,600' });
    assert.deepEqual(toRequest(['transit', 'action=set', 'line=Tram 1', 'vehicles=17', 'near=10,-20.5,300']), { op: 'transit', action: 'set', line: 'Tram 1', vehicles: 17, near: '10,-20.5,300' });
});
test('br js: a semicolon, a comment, statements, await and return; a typing error names its line', async () => {
    const value = async (s) => JSON.stringify(await vm.runInNewContext(`Promise.resolve().then(() => (${pageExpression(s)}))`));
    for (const [script, want] of [['1+1', 2], ['1+1;', 2], ['1+1; // x; y', 2], ['3 // end', 3], ['/* a; b */ 4;', 4], ['(()=>{return 4})();', 4], ['{a:1}', { a: 1 }], ['const a=2;\na*3;\n\n', 6], ['var a = 1\n + 4;\na', 5],
        ['let s="a;b"; s;', 'a;b'], ['if (true) { 1 }\n9', 9], ['let q=5;\nq;\n/* done; */ // ok;', 5], ['const r=f(); function f(){return 3}\nr', 3], ['const r=f(); function f(){return 3}', undefined],
        ['await Promise.resolve(8);', 8], ['const x=await Promise.resolve(8); x+1', 9], ['if(1) return 5; 6', 5], ['for (let i=0;i<3;i++) {}', undefined], ['// h\nconst f=(a)=>a+1;\nf(1);\n// tail', 2]]) {
        assert.equal(await value(script), JSON.stringify(want), script);
    }
    assert.throws(() => pageExpression('let a=1;\nlet b=;'), /does not compile: .*line 2/); assert.throws(() => pageExpression('a)+(b'), /does not compile/); assert.throws(() => pageExpression(' \n'), /empty/);
});
test('--pick paths and CSV cells', () => {
    assert.deepEqual(pick({ a: [{ n: 1 }, { n: 2 }] }, ['a.*.n']), [1, 2]); assert.deepEqual(pick({ a: { b: 3 } }, ['a.b', 'c']), { 'a.b': 3, c: null });
    assert.equal(csvRow({ a: 'x, "y"', b: 0, c: '' }), '"x, ""y""",0,');
});
test('the hub words come from bindings.ts', () => {
    const e = hubEnums(['LIFT_CLOSED_WHY', 'SEASON_HINT', 'OPEN_STATE', 'PROBLEM', 'NoSuch']);
    assert.equal(e.LIFT_CLOSED_WHY[2], 'NoTrail'); assert.equal(e.OPEN_STATE['-1'] !== undefined, true); assert.equal(e.PROBLEM[37], 'TrailLooseEnd'); assert.deepEqual(e.NoSuch, {});
});

test('the docs: short start page, every link and every cited section exists', () => {
    const start = fs.readFileSync(path.join(here, 'README.md'), 'utf8'), ref = path.join(here, 'ref');
    assert.ok(start.length < 9000, `README.md has ${start.length} characters: it is the page every run reads, move detail into ref/`);
    for (const m of start.matchAll(/\]\((ref\/[\w-]+\.md)\)/g)) assert.ok(fs.existsSync(path.join(here, m[1])), m[1]);
    for (const f of fs.readdirSync(ref)) assert.ok(start.includes(`(ref/${f})`), `ref/${f} is not in the list of README.md`);
    const walk = (d) => fs.readdirSync(d, { withFileTypes: true }).flatMap((e) => (/^(obj|bin|Library|node_modules)$/.test(e.name) ? [] : e.isDirectory() ? walk(path.join(d, e.name)) : [path.join(d, e.name)]));
    let cited = 0;
    for (const f of [...walk(here), ...['start-game.ps1', 'perf-budget.ps1', 'dev-mode.ps1'].map((n) => path.join(here, '..', n))].filter((x) => /\.(cs|js|mjs|ps1|md)$/.test(x))) {
        for (const m of fs.readFileSync(f, 'utf8').matchAll(/ref\/([\w-]+\.md)`?,? "([^"\n]+)"/g)) {
            cited++;
            const heads = fs.readFileSync(path.join(ref, m[1]), 'utf8').split('\n').filter((l) => /^#{2,3} /.test(l)).map((l) => l.replace(/^#+ /, ''));
            assert.ok(heads.some((h) => h.startsWith(m[2])), `${path.basename(f)} cites ${m[1]} "${m[2]}", which is no section there`);
        }
    }
    assert.ok(cited >= 10, `${cited} citations found`);
});

test('the general bridge knows no mod: no name of ours outside Ski/, no use of a Ski/ helper, no op twice', () => {
    const files = (d) => fs.readdirSync(d).filter((f) => f.endsWith('.cs')).map((f) => ({ f, text: fs.readFileSync(path.join(d, f), 'utf8') }));
    const general = files(here), ski = files(path.join(here, 'Ski'));
    assert.ok(general.length > 20 && ski.length > 20);
    for (const { f, text } of general) assert.doesNotMatch(text.replaceAll('SkiTestBridge', ''), /SkiResort|\bSki[A-Z]\w+|ski mod/, f);
    // A member declared only in Ski/ and used outside would compile here and break the bridge of another mod
    const code = (t) => t.replace(/\/\/.*$/gm, '').replace(/"(?:[^"\\\n]|\\.)*"/g, '""');
    // (an override is no own name: the base class of the game declares it)
    const members = (list) => new Set(list.flatMap(({ text }) => [...code(text).matchAll(/^ {8}(?!.*\boverride\b)(?:(?:private|internal|public|static|readonly|const|sealed|unsafe) )+[^\n=;({]*?(\w+)(?:<[^(\n]*>)?\s*(?:\(|=|;|\{|$)/gm)].map((m) => m[1])));
    const ours = members(general), theirs = [...members(ski)].filter((n) => !ours.has(n) && n.length > 5 && n !== 'readonly');
    assert.ok(theirs.length > 300, `${theirs.length} members of Ski/ found`);
    for (const { f, text } of general) { const words = new Set(code(text).match(/\w+/g)); assert.deepEqual(theirs.filter((n) => words.has(n)), [], f); }
    // The two "how to play" pages and the general op table: for a reader who knows neither our mod nor our cities
    for (const f of ['playing.md', 'building.md', 'ops.md']) assert.doesNotMatch(fs.readFileSync(path.join(here, 'ref', f), 'utf8').replaceAll('SkiTestBridge', '').replaceAll('ops-ski.md', ''), /\b[Ss]ki\b|\bSki[A-Z]\w+|\b[Ll]odge|\b[Rr]esort|Lakeland|Ash Flat/, f);
    const a = opsOf('./TestBridgeSystem.cs'), b = opsOf('./Ski/TestBridgeSystem.Ski.cs');
    assert.deepEqual(a.filter((op) => b.includes(op)), []); assert.equal(new Set([...a, ...b]).size, a.length + b.length);
});

test('watch: short words, own columns, a condition, and what it refuses', () => {
    const w = parseWatch(['every=2h', 'for=1d', 'line=Bus 3', "park: parking near='10,-20,600' > all.free", 'until=park < 5'], toRequest);
    assert.deepEqual([w.every, w.total, w.cols], [120, 1440, ['Bus3.riders', 'Bus3.waiting', 'Bus3.active', 'Bus3.target', 'park']]);
    assert.deepEqual(w.items.map((i) => i.req), [{ op: 'transit', line: 'Bus 3' }, { op: 'parking', near: '10,-20,600' }]);
    assert.deepEqual(words(`transit line='Bus 3' near="1,2"`), ['transit', 'line=Bus 3', 'near=1,2']);
    for (const [bad, why] of [[[], /nothing to follow/], [['line=Bus 3', 'until=riders > 1'], /the columns are/], [['every=x', 'line=1'], /minutes on the game clock/], [['line=Bus 3', 'line=Bus 3'], /two columns/], [['foo=1'], /unknown word/]]) assert.throws(() => parseWatch(bad, toRequest), why);
    assert.deepEqual([cell([1, 2, [3]]), cell(['a', null, 'b']), cell({ x: 1 }), cell(null)], [6, 'a; b', '{"x":1}', null]);
    assert.deepEqual([['>', '5', 6], ['>', '5', null], ['=', 'None', 'None'], ['~', 'road', 'no road'], ['!=', '3', 3], ['<=', '0', 0], ['=', '', '']].map(([op, value, v]) => holds({ op, value }, v)), [true, false, true, true, false, true, true]);
});
test('watch: rows by the game clock, popups away, an error is a cell, the condition ends it', async () => {
    const game = await new FakeGame(fx, { hoursPerSecond: 5, startHours: at('2029-01-02 05:00') }).listen(), w = world('watch', game), file = path.join(w.dir, 'w.csv');
    const go = (...a) => run('br.mjs', ['watch', `out=${file}`, ...a], { ...w.env, SRM_WATCH_POLL_MS: '10' });
    game.speed = 8; game.hooks.push({ at: game.hours + 4, run: (g) => { g.popup = 'Close'; } });
    let r = await go('every=60', 'for=10h', 'fps: perf action=read > fps', 'gone: nosuchop > x');
    assert.equal(r.code, 0, r.out); assert.match(r.out, /stands still at 2029-02 .*\n/); assert.equal(game.closed, 1); assert.match(r.out, /the time is over at 2029-02 1[56]/);
    const rows = fs.readFileSync(file, 'utf8').trim().split('\n');
    assert.equal(rows[0], 'time,minute,fps,gone'); assert.ok(rows.length >= 8 && rows.length <= 12, rows.join('|')); assert.match(rows[1], /^2029-02 \d\d:\d\d,0,[\d.]+,ERROR unknown op 'nosuchop'$/);
    r = await go('every=30', 'speed: status > sim.speed', 'until=speed = 8'); assert.equal(r.code, 0, r.out); assert.match(r.out, /speed = 8 holds .* 1 row/);
    r = await go('every=60', 'for=2h', 'speed: status > sim.speed', 'until=speed = 0'); assert.equal(r.code, 3, r.out);
    game.popup = 'Nothing closes this'; r = await go('popups=false', 'speed: status > sim.speed'); assert.equal(r.code, 1, r.out); assert.match(r.out, /stands still \(speed 0\)/);
    r = await go('x: nosuchop > y'); assert.equal(r.code, 1, r.out); assert.match(r.out, /no value to follow: ERROR unknown op/);
    w.end(); game.close();
});

test('newcity: the list, the trigger it would send, refusals, a start as a new player', async () => {
    const game = await new FakeGame(fx, { startHours: at('2029-01-02 05:00') }).listen(), w = world('newcity', game);
    game.menu = new MenuWorld();
    const go = (...a) => run('br.mjs', ['newcity', ...a], w.env), sent = (n) => game.triggers.filter((t) => t[0] === n).map((t) => t.slice(1));
    let r = await go(); assert.equal(r.code, 0, r.out);
    assert.match(r.out, /River Valley \| European \| latitude 38\.8 \| -5\.4 to 35\.4 C \| cloud 16 %, rain 4 % \| buildable 53 %\n.*ore 19, fish 8 \| outside: road, train, air, ship, electricity; not: water/); assert.match(r.out, /Shut .*LOCKED \| needs SomeSet/);
    r = await go('map=river valley', 'name=Test Town', 'dry=true'); assert.equal(r.code, 0, r.out);
    const args = { mapId: 'a1', cityName: 'Test Town', theme: 'European', options: { unlimitedMoney: false, unlockAll: false, unlockMapTiles: false, naturalDisasters: true, leftHandTraffic: false }, gameMode: 'NormalMode' };
    assert.ok(r.out.includes('dry: menu.newGame ' + JSON.stringify(args)), r.out); assert.match(r.out, /next New Game screen: unlimitedMoney true -> false\n/); assert.match(r.out, /"tutorials" true -> false/); assert.deepEqual(sent('menu.newGame'), []);
    for (const [bad, why] of [[['map=River'], /fits several maps: River Valley, River Bend/], [['map=Shut'], /is locked/], [['map=Nowhere'], /There are: River Valley/], [['map=a1', 'mode=Hard'], /no game mode/], [['map=a1', 'money=1'], /true or false/], [['map=a1', 'seasons=true'], /unknown word/], [['dry=true'], /is missing/]]) {
        const x = await go(...bad); assert.equal(x.code, 1, x.out); assert.match(x.out, why);
    }
    assert.deepEqual(sent('menu.newGame'), []);
    r = await go('map=a1', 'name=Test Town'); assert.equal(r.code, 0, r.out); assert.match(r.out, /started: Test Town on River Valley, money 1000000, mods the city knows: Some Mod/); assert.match(r.out, /autosave off/); assert.match(r.out, /money 5, -3 a month\n {2}in 1: TaxResidential 1/);
    const look = async (...a) => (await run('br.mjs', ['city', ...a], w.env)).out.trim(); assert.equal(await look(), '2029-01 05:00: money 5, -3 a month\n  in 1: TaxResidential 1'); assert.equal(await look('--pick', 'money.balance'), '5');
    assert.equal(JSON.stringify(sent('menu.newGame')), JSON.stringify([[args, false]])); assert.equal(JSON.stringify(sent('menu.applyTutorialSettings')), '[[false,false]]'); assert.match(fs.readFileSync(w.calls, 'utf8'), /^wait-ready\.ps1 -Load -Since \d{4}-\d\d-\d\dT[\d:.]+$/m);
    r = await go(); assert.equal(r.code, 1); assert.match(r.out, /mode Game, not in the main menu/);
    assert.equal(findMap([{ id: '1', name: 'Bay' }, { id: '2', name: 'Bay West' }], 'bay').id, '1'); assert.equal(mapLines({ name: 'X', theme: 'Y' }).length, 2); assert.deepEqual(parseNewCity([], toRequest), {});
    w.end(); game.close();
});

/** A serialized file as Unity writes it (format 22, no type trees). types: [[class, script index]], objects: [[id, type, bytes]]. */
function unityFile({ types, objects, scripts = [], files = [] }) {
    const int = (v) => { const b = Buffer.alloc(4); b.writeInt32LE(v); return b; }, long = (v) => { const b = Buffer.alloc(8); b.writeBigInt64LE(BigInt(v)); return b; }, z = (s) => Buffer.from(s + '\0');
    let meta = Buffer.alloc(48), data = Buffer.alloc(0);
    const put = (...b) => { meta = Buffer.concat([meta, ...b]); }, align = () => put(Buffer.alloc((4 - (meta.length & 3)) & 3));
    put(z('2022.3.0f1'), int(19), Buffer.from([0]), int(types.length));
    for (const [cls, script] of types) { const s = Buffer.alloc(2); s.writeInt16LE(script); put(int(cls), Buffer.from([0]), s, Buffer.alloc(cls === 114 ? 32 : 16)); }
    put(int(objects.length));
    for (const [id, type, bytes] of objects) { align(); put(long(id), long(data.length), int(bytes.length), int(type)); data = Buffer.concat([data, bytes, Buffer.alloc((4 - (bytes.length & 3)) & 3)]); }
    put(int(scripts.length)); for (const [file, id] of scripts) { put(int(file)); align(); put(long(id)); }
    put(int(files.length)); for (const f of files) put(z(''), Buffer.alloc(20), z(f));
    align(); meta.writeUInt32BE(22, 8); meta.writeBigUInt64BE(BigInt(meta.length), 32);
    return Buffer.concat([meta, data]);
}
test('asset-values: the layout from the class, values, class defaults, parts, and a class that does not fit gives no numbers', async () => {
    const dir = path.join(tmp, 'asset-values'), data = path.join(dir, 'game', 'Cities2_Data'), cs = path.join(dir, 'cs');
    fs.mkdirSync(data, { recursive: true });
    for (const [f, s] of Object.entries({
        'Game.Prefabs/ComponentBase.cs': 'public abstract class ComponentBase : ScriptableObject, IComparable\n{\n\tpublic bool active = true;\n\n\tpublic PrefabBase prefab { get; set; }\n}',
        'Game.Prefabs/PrefabBase.cs': 'public class PrefabBase : ComponentBase\n{\n\tpublic ushort version;\n\n\t[SerializeField]\n\tprivate ushort m_prefabFormat;\n\n\tpublic List<ComponentBase> components = new List<ComponentBase>();\n\n\t[NonSerialized]\n\tpublic bool isDirty = true;\n}',
        'Game.Prefabs/TownPrefab.cs': `using Game.City;\n\n[ComponentMenu("a; {", new Type[] { })]\npublic class TownPrefab : PrefabBase\n{\n\tpublic enum Size { Small, Big = 4 }\n\n\t[Serializable]\n\tpublic struct Cost\n\t{\n\t\tpublic float m_Time;\n\n\t\tpublic float m_Money;\n\t}\n\n\tpublic static readonly int kNot = 3;\n\n\t[Tooltip("one; two")]\n\tpublic int m_Start = 800;\n\n\tpublic float m_Same = 0.1f;\n\n\tpublic Size m_Size;\n\n\tpublic Kind[] m_Kinds;\n\n\tpublic Cost m_Cost = new Cost(1f, 2f);\n\n\tpublic string m_Text = "x";\n\n\tpublic AnimationCurve m_Curve;\n\n\tpublic PrefabBase m_Other;\n\n\tpublic Dictionary<int, int> m_Gone;\n\n\tprivate int m_Own;\n\n\tpublic int start => m_Start;\n\n\tpublic void Run() { int a = 1; }\n}`,
        'Game.City/Kind.cs': 'public enum Kind : byte\n{\n\tNone,\n\tShop,\n\tFarm\n}',
        'Game.Prefabs/Tax.cs': 'public class Tax : ComponentBase\n{\n\tpublic int2 m_Range = new int2(-5, 5);\n}',
    })) { const p = path.join(cs, f); fs.mkdirSync(path.dirname(p), { recursive: true }); fs.writeFileSync(p, s); }
    const i = (v) => { const b = Buffer.alloc(4); b.writeInt32LE(v); return b; }, f = (v) => { const b = Buffer.alloc(4); b.writeFloatLE(v); return b; }, ref = (id) => { const b = Buffer.alloc(12); b.writeBigInt64LE(BigInt(id), 4); return b; };
    const s = (v) => Buffer.concat([i(v.length), Buffer.from(v), Buffer.alloc((4 - (v.length & 3)) & 3)]), head = (name) => Buffer.concat([ref(0), i(1), ref(0), s(name)]);
    const town = (name, parts, ...more) => Buffer.concat([head(name), i(1), i(7), i(1), i(parts.length), ...parts.map(ref), i(1000), f(0.1), i(4), i(3), Buffer.from([1, 2, 9, 0]), f(1), f(5), s('hello'), i(1), f(0), f(2), Buffer.alloc(20), Buffer.alloc(12), ref(2), ...more]);
    const script = (name, ns) => Buffer.concat([s(name), i(0), Buffer.alloc(16), s(name), s(ns), s('Game')]);
    fs.writeFileSync(path.join(data, 'globalgamemanagers'), 'x2022.3.0f1 1.7.0f1 x');
    fs.writeFileSync(path.join(data, 'globalgamemanagers.assets'), unityFile({ types: [[115, -1]], objects: [[10, 0, script('TownPrefab', 'Game.Prefabs')], [11, 0, script('Tax', 'Game.Prefabs')], [12, 0, script('Elsewhere', 'Unity')]] }));
    fs.writeFileSync(path.join(data, 'resources.assets'), unityFile({ types: [[114, 0], [114, 1], [114, 2], [28, -1]], scripts: [[1, 10], [1, 11], [1, 12]], files: ['globalgamemanagers.assets'],
        objects: [[1, 0, town('Small Town', [3])], [2, 0, town('Broken Town', [], i(5))], [3, 1, Buffer.concat([head(''), i(0), i(-10), i(30)])], [4, 2, head('E')], [5, 3, i(1)]] }));
    const go = (...a) => run('asset-values.mjs', [...a, '--game', path.join(dir, 'game'), '--decompile', cs], {});
    let r = await go('Town', 'small', '--json'); assert.equal(r.code, 0, r.out);
    assert.deepEqual(Object.fromEntries(JSON.parse(r.out)[0].values.map((v) => [v.field, v.value])), { m_Start: 1000, m_Same: 0.1, m_Size: 'Big', m_Kinds: ['Shop', 'Farm', 9], m_Cost: { m_Time: 1, m_Money: 5 }, m_Text: 'hello', m_Curve: [[0, 2]], m_Other: 'Broken Town' });
    r = await go('Small Town', '--differs'); assert.equal(r.code, 0, r.out);
    assert.match(r.out, /^ {2}m_Start 1000 {3}\(class 800, TownPrefab\.cs:19\)$/m); assert.match(r.out, /m_Cost .*\(class new Cost\(1f, 2f\), TownPrefab\.cs:\d+\)/); assert.match(r.out, /m_Text "hello" {3}\(class "x"/); assert.doesNotMatch(r.out, /m_Same|m_Size/);
    assert.match(r.out, /^Small Town \[Tax\] SWITCHED OFF\n {2}m_Range \[-10,30\] {3}\(class new int2\(-5, 5\), Tax\.cs:3\)$/m);
    r = await go('Town', 'broken'); assert.equal(r.code, 1); assert.match(r.out, /NOT READ: 4 bytes are left/); assert.doesNotMatch(r.out, /m_Start/);
    r = await go('check'); assert.match(r.out, /^2 of 4 assets read to the last byte/); assert.match(r.out, /not read: Elsewhere 1: class Unity\.Elsewhere is not in the decompile/);
    r = await go('classes', 'tax'); assert.equal(r.out.trim(), 'Tax 1');
    r = await go('own'); assert.equal(r.code, 1); assert.match(r.out, /Classes: TownPrefab\. Assets with it in their name: Small Town, Broken Town/);
});

test('copy-save: one copy per content, reused, the original only read', async () => {
    const data = path.join(tmp, 'copy-save'), dir = path.join(data, 'Saves', '1'), e = { SRM_GAME_DATA: data };
    fs.mkdirSync(dir, { recursive: true });
    fs.writeFileSync(path.join(dir, 'My City.cok'), 'one');
    const call = async (...a) => JSON.parse((await run('copy-save.mjs', ['--save', 'My City', ...a], e)).out);
    const first = await call(), second = await call();
    assert.match(first.name, /^bridgePerf-[0-9a-f]{8}$/); assert.equal(first.reused, false);
    assert.deepEqual([second.name, second.reused], [first.name, true]);
    assert.equal(fs.readFileSync(path.join(dir, `${first.name}.cok`), 'utf8'), 'one');
    assert.equal((await call('--check', first.hash)).same, true);
    fs.writeFileSync(path.join(dir, 'My City.cok'), 'two');
    assert.equal((await call('--check', first.hash)).same, false);
    assert.equal((await run('copy-save.mjs', ['--save', 'No Such City'], e)).code, 1);
    // another bridge copy with the same content is used and no second one is made; a copy without its id file does not count
    fs.writeFileSync(path.join(dir, 'bridgeOld.cok'), 'two'); fs.writeFileSync(path.join(dir, 'bridgeOther.cok'), 'six'); fs.writeFileSync(path.join(dir, 'bridgeOther.cok.cid'), 'x');
    fs.writeFileSync(path.join(dir, 'bridgeOld.cok.cid'), 'x');
    const twin = await call();
    assert.deepEqual([twin.name, twin.names, twin.reused], ['bridgeOld', ['bridgeOld'], true]);
    fs.rmSync(path.join(dir, 'bridgeOld.cok.cid'));
    assert.match((await call()).name, /^bridgePerf-/);
});

// ---- the command line tools -------------------------------------------------------------------------------------------------------------
test('bridge-call: an op, a promise, an inject and a dead port', () => withGame({ startHours: at('2028-01-11 10:00') }, async (g) => {
    const e = { GAMEFACE_HOST: '127.0.0.1', GAMEFACE_PORT: String(g.port), SRM_STEAM_GAMEPROCESS_LOG: path.join(tmp, 'none.log') };
    assert.equal(JSON.parse((await run('bridge-call.mjs', ['--op', b64('{"op":"status"}')], e)).out).time.dateTime, '2028-01-11 10:00');
    assert.deepEqual(JSON.parse((await run('bridge-call.mjs', ['--js', b64('Promise.resolve({a:1})')], e)).out), { ok: true, value: { a: 1 } });
    const bad = await run('bridge-call.mjs', ['--js', b64('Promise.reject(new Error("no"))')], e);
    assert.equal(bad.code, 1); assert.match(JSON.parse(bad.out).error, /no/);
    assert.equal(JSON.parse((await run('bridge-call.mjs', ['--inject', path.join(here, 'helpers.js')], e)).out).injected, true);
    const dead = await run('bridge-call.mjs', ['--op', b64('{"op":"status"}')], { ...e, GAMEFACE_PORT: '1' });
    assert.equal(dead.code, 2); assert.match(JSON.parse(dead.out).gameExit, /GAME-EXIT/);
}));
test('br: several calls on one connection, --pick, helpers put in once, a failed op stops', () => withGame({ startHours: at('2028-01-11 10:00') }, async (g) => {
    const e = { GAMEFACE_HOST: '127.0.0.1', GAMEFACE_PORT: String(g.port), SRM_STEAM_GAMEPROCESS_LOG: path.join(tmp, 'none.log') };
    const a = await run('br.mjs', ['now', '+', 'sim', 'speed=8', '--pick', 'speed', '+', 'read', 'skiResort.city', '--pick', 'daysPerYear', '+', 'js', 'typeof __dload', '+', 'errors', 'since=2'], e);
    const l = a.out.trim().split('\n');
    assert.equal(a.code, 0, a.out); assert.match(l[0], /^Game \| 2028-11 10:00 \| speed 0/); assert.deepEqual(l.slice(1, 4), ['8', '12', 'function']); assert.match(l[4], /serial 3, 1 newer than 2/);
    const bad = await run('br.mjs', ['nope', '+', 'status'], e);
    assert.equal(bad.code, 1); assert.match(bad.out, /unknown op/); assert.equal(g.ops.at(-1).op, 'nope');
    assert.equal((await run('br.mjs', ['now', '--retry', '0'], { ...e, GAMEFACE_PORT: '1' })).code, 2);
}));
test('br js @file: several statements and a semicolon at the end', () => withGame({ startHours: at('2028-01-11 10:00') }, async (g) => {
    const e = { GAMEFACE_HOST: '127.0.0.1', GAMEFACE_PORT: String(g.port), SRM_STEAM_GAMEPROCESS_LOG: path.join(tmp, 'none.log') }, f = path.join(tmp, 'probe.js');
    fs.writeFileSync(f, 'const s = JSON.parse(await __cmd({ op: "status" }));\n({ date: s.time.dateTime });\n');
    const a = await run('br.mjs', ['js', '@' + f], e); assert.equal(a.code, 0, a.out); assert.deepEqual(JSON.parse(a.out), { date: '2028-01-11 10:00' });
    fs.writeFileSync(f, 'let x = 1;\nx +;\n');
    const b = await run('br.mjs', ['js', '@' + f], e); assert.equal(b.code, 1); assert.match(b.out, /does not compile: .*line 2/);
}));

/** Runs one build helper in the page against a BuildWorld. */
const build = (world, call) => withGame({ startHours: at('2028-01-11 10:00'), opMs: 0 }, async (g) => {
    g.world = world;
    for (const f of ['helpers.js', 'build-helpers.js']) vm.runInContext(fs.readFileSync(path.join(here, f), 'utf8'), g.ctx);
    return JSON.parse(JSON.stringify(await vm.runInContext(call, g.ctx)));
});
test('__place: clicks only when the game allows it, and reports what stands there', async () => {
    let w = new BuildWorld(); let r = await build(w, "__place('Depot', 500, -300, { yaw: 90 })");
    assert.deepEqual([r.ok, r.entity, r.x, r.z, r.yaw, w.clicks.length, w.tool], [true, '100:1', 500, -300, 90, 1, null], JSON.stringify(r));
    w = new BuildWorld(() => 'Overlapping items'); r = await build(w, "__place('Depot', 0, 0, { tries: 3 })");
    assert.deepEqual([r.ok, r.tried, w.clicks.length, w.tool], [false, 3, 0, null]); assert.match(r.refused, /Overlapping items/);
    w = new BuildWorld((x) => (x > 9 ? null : 'Road required')); r = await build(w, "__place('Depot', 0, 0, { tries: 9, step: 10 })");
    assert.deepEqual([r.ok, r.x, r.z, r.tried, w.clicks.length], [true, 10, 0, 4, 1], JSON.stringify(r));
    w = new BuildWorld((x, z, yaw) => (Math.round(yaw) === 180 ? null : 'Overlapping items')); r = await build(w, "__place('Depot', 0, 0, { turn: true })");
    assert.deepEqual([r.ok, r.yaw, r.tried], [true, 180, 3], JSON.stringify(r));
});
test('__place: an old bridge, a click that builds nothing, a wrong name, a held pointer, a panel in the way', async () => {
    let w = new BuildWorld((x) => (x ? null : 'Road required')); w.noCanApply = true;
    assert.deepEqual([(await build(w, "__place('Depot', 0, 0)")).ok, (await build(w, "__place('Depot', 5, 0)")).ok], [false, true]);
    w = new BuildWorld(); w.blind = true; assert.match((await build(w, "__place('Depot', 0, 0)")).refused, /no new Depot/);
    assert.match((await build(new BuildWorld(), "__place('Nope', 0, 0)")).refused, /no prefab 'Nope'/);
    w = new BuildWorld(); w.held = true; assert.match((await build(w, "__place('Depot', 0, 0)")).refused, /pointer hold is on/); assert.equal(w.clicks.length, 0);
    w = new BuildWorld(); w.panel = 1000; const r = await build(w, "__place('Depot', 0, 0, { tries: 9 })");
    assert.match(r.refused, /UI is under the cursor/); assert.equal(r.tried, 1);
});
test('__line: finds or places the stops, closes the round, sets the vehicles', async () => {
    let w = new LineWorld(); const old = w.stand(20, 10); let r = await build(w, "__line('Bus', [[0, 0], [3000, -900], [2000, 500]], { vehicles: 12 })");
    assert.deepEqual([r.ok, r.line, r.stops.length, r.stops[0].entity, r.placed.length, r.target, w.lines.length, w.tool], [true, 'Bus 1', 3, old, 2, 9, 1, null], JSON.stringify(r));
    assert.deepEqual(w.lines[0].stops, r.stops.map((s) => s.entity)); assert.match(r.warnings.join(), /allows 1 to 9/);
    w = new LineWorld(); w.drop = 1; r = await build(w, "__line('Bus', [[0, 0], [400, 0]])");   // the tool lets one click fall
    assert.deepEqual([r.ok, w.lines[0].stops.length, w.clicks.length], [true, 2, 6], JSON.stringify(r));
});
test('__line: no line and a reason when a stop is refused, a road is missing or the tool finds no stop', async () => {
    let w = new LineWorld((x) => (x > 300 ? 'Road required' : null)); let r = await build(w, "__line('Bus', [[0, 0], [400, 0]], { tries: 3 })");
    assert.deepEqual([r.ok, r.stoppedAt, r.placed.length, w.lines.length], [false, 1, 1, 0], JSON.stringify(r)); assert.match(r.refused, /Road required/);
    w = new LineWorld((x) => (w.tool === 'Bus Line' && x > 300 ? 'No path' : null)); w.stand(0, 0); w.stand(400, 0); r = await build(w, "__line('Bus', [[0, 0], [400, 0]])");
    assert.deepEqual([r.ok, r.stoppedAt, w.lines.length, w.tool], [false, 1, 0, null], JSON.stringify(r)); assert.match(r.refused, /No path/);
    w = new LineWorld(); w.pole = -1; w.stand(0, 0); w.stand(400, 0); r = await build(w, "__line('Bus', [[0, 0], [400, 0]])"); assert.equal(r.ok, false);
    w = new LineWorld(); w.noStops = true; assert.match((await build(w, "__line('Bus', [[0, 0], [400, 0]])")).refused, /none that stands alone/);
});
test('br line action=create runs __line; the other actions are plain ops', () => withGame({ startHours: at('2028-01-11 10:00'), opMs: 0 }, async (g) => {
    const e = { GAMEFACE_HOST: '127.0.0.1', GAMEFACE_PORT: String(g.port), SRM_STEAM_GAMEPROCESS_LOG: path.join(tmp, 'none.log') };
    g.world = new LineWorld();
    const a = await run('br.mjs', ['line', 'action=create', 'type=Bus', 'stops=[[0,0],[400,0]]', 'vehicles=4', '--pick', 'line,target'], e);
    assert.equal(a.code, 0, a.out); assert.deepEqual(JSON.parse(a.out), { line: 'Bus 1', target: 4 });
    g.world = new LineWorld(() => 'Road required');
    const b = await run('br.mjs', ['line', 'action=create', 'type=Bus', 'stops=[[0,0],[400,0]]', 'tries=1', '--pick', 'line'], e);
    assert.equal(b.code, 1, b.out); assert.match(b.out, /Road required/);
}));
test('__net: every point in the middle of the view, heights, and the point the game refused', async () => {
    let w = new BuildWorld(); let r = await build(w, "__net('Road', [[0, 0], [900, 0], [900, 700]])");
    assert.deepEqual([r.ok, r.built, w.clicks.length], [true, 2, 3], JSON.stringify(r));
    for (const p of [[0, 0], [900, 0], [900, 700]]) { const [x, y] = w.client(...p); assert.ok(x >= 960 && x <= 2880 && y >= 259 && y <= 1556, `${p} at ${x},${y}`); }
    w = new BuildWorld(); r = await build(w, "__net('Road', [[0, 0, 0], [50, 0, 10], [90, 0, 60]])");
    assert.deepEqual([r.ok, r.heights], [true, [0, 10, 20]]); assert.deepEqual(w.clicks.map((c) => c[2]), [0, 10, 20]);
    w = new BuildWorld((x) => (x > 80 ? 'Too steep' : null)); r = await build(w, "__net('Road', [[0, 0], [50, 0], [90, 0]])");
    assert.deepEqual([r.ok, r.stoppedAt, r.built, w.clicks.length], [false, 2, 1, 2]); assert.match(r.refused, /Too steep/);
    assert.match((await build(new BuildWorld(), "__net('Road', [[0, 0], [9000, 0]])")).refused, /does not fit/);
});
test('popups: OK, Close and Continue are pressed, Exit is not', () => withGame({ startHours: at('2028-01-11 10:00') }, async (g) => {
    const e = { GAMEFACE_HOST: '127.0.0.1', GAMEFACE_PORT: String(g.port) };
    for (const [b, n] of [['OK', 1], ['Close', 1], ['CONTINUE', 1], ['Exit', 0]]) { g.popup = b; assert.match((await run('br.mjs', ['popups'], e)).out, new RegExp(`popups cleared: ${n}`), b); }
}));

// ---- the soak ---------------------------------------------------------------------------------------------------------------------------
test('soak: copy, start, load, November to December, CSV and summary; the save is untouched', () => withGame({ startHours: at('2028-01-11 17:00'), holdHours: at('2029-01-01 00:30'), hoursPerSecond: 2.5, opMs: 3 }, async (g) => {
    const w = world('full', g, { running: false }), src = path.join(w.saves, 'My City.cok'), before = fs.statSync(src);
    const r = await soak(w, ['--save', 'My City', '--through', 'December']);
    w.end();
    assert.equal(r.code, 0, r.out);
    assert.equal(fs.readFileSync(src, 'utf8'), 'the city'); assert.equal(fs.statSync(src).mtimeMs, before.mtimeMs); assert.equal(fs.readFileSync(src + '.cid', 'utf8'), 'f'.repeat(32));
    const copy = fs.readdirSync(w.saves).filter((f) => f.startsWith('bridgeSoak-'));
    assert.equal(copy.length, 2); assert.match(fs.readFileSync(path.join(w.saves, copy.find((f) => f.endsWith('.cid'))), 'utf8'), /^[0-9a-f]{32}$/);
    const calls = fs.readFileSync(w.calls, 'utf8').trim().split('\n');
    assert.match(calls[0], /^start-game\.ps1 -Label soak -Playset MSR Base Test$/); assert.match(calls[1], /^load-save\.ps1 -Name bridgeSoak-/);
    const s = jsonl(w), c = rows(w);
    assert.equal(s.length, c.length - 1); assert.ok(s.length >= 24 && s.length <= 33, `${s.length} samples for 31 game hours`);
    assert.equal(s[0].row.date.slice(0, 10), '2028-11 17'); assert.equal(s.at(-1).row.date.slice(0, 10), '2029-01 00');
    const a = s[0].row, z = s.at(-3).row;
    assert.deepEqual([a.trails_open, a.trails_patchy, a.trails_closed, a.lifts_open, a.lifts_closed, a.season_hint, a.staff], [0, 0, 11, 0, 3, 'WaitingForSnow', 17]);
    assert.match(a.lifts, /Village Gondola: NoTrail/); assert.deepEqual([z.trails_open, z.trails_patchy, z.trails_closed, z.lifts_open, z.staff], [8, 2, 1, 3, 40]);
    assert.ok(z.frame_ms > 0 && z.mod_ms > 0.8 && z.mod_ms < 1 && z.mod_from === 'meter', JSON.stringify([z.frame_ms, z.mod_ms])); assert.match(z.alerts, /LiftLowSpan.*TrailLooseEnd x/);
    assert.ok(Object.values(g.subs).every((n) => n === 0), 'every watched value is let go: ' + JSON.stringify(g.subs));
    const t = text(w); assert.match(t, /Reached 2029-01 00/); assert.match(t, /is unchanged/); assert.match(t, /area Closed -> Open/); assert.match(t, /\| 2028-12 \|/); assert.match(t, /None logged/);
    assert.equal(g.speed, 0, 'paused at the end'); assert.ok(!g.ops.some((q) => /save/i.test(q.op) && q.op !== 'autosave'), 'never saves');
}));
test('soak: a popup that holds the simulation is closed and the run goes on', () => withGame({ startHours: at('2028-01-11 01:00') }, async (g) => {
    const w = world('popup', g); g.hooks.push({ at: at('2028-01-11 08:00'), run: () => { g.popup = 'Close'; } });
    const r = await soak(w, ['--attach', '--through', 'November']); w.end();
    assert.equal(r.code, 0, r.out); assert.equal(g.closed, 1); assert.match(r.out, /popup closed: \[close\]/); assert.match(text(w), /Speed set again [1-9]/);
}));
test('soak: an error of our mod stops it, one of another mod does not', () => withGame({ startHours: at('2028-01-11 01:00'), hoursPerSecond: 4, opMs: 3 }, async (g) => {
    const w = world('error', g);
    g.hooks.push({ at: at('2028-01-11 05:00'), run: () => g.raise('FindIt', 'not ours') }, { at: at('2028-01-11 12:00'), run: () => g.raise('SkiResortMod', 'SkiDaySystem broke', 'at SkiResortMod.Systems.X') });
    const r = await soak(w, ['--attach', '--through', 'November']); w.end();
    assert.equal(r.code, 5, r.out); const n = jsonl(w).length; assert.ok(n >= 6 && n <= 13, `${n} samples`);
    assert.match(text(w), /STOPPED: an error of our mod at 2028-11 1[23]:/); assert.match(text(w), /FindIt: not ours/);
}));
test('soak: an error line in the mod log stops it; what the load wrote does not', () => withGame({ startHours: at('2028-01-11 01:00') }, async (g) => {
    const w = world('log', g); g.hooks.push({ at: at('2028-01-11 06:00'), run: () => fs.appendFileSync(w.modLog, '[t] [INFO]  fine\n[t] [WARN]  !!! TrailSystem turned off\n') });
    const r = await soak(w, ['--attach', '--through', 'November']); w.end();
    assert.equal(r.code, 5, r.out); assert.match(text(w), /TrailSystem turned off/); assert.doesNotMatch(fs.readFileSync(path.join(w.out, 'SkiResortMod.Mod.log'), 'utf8'), /an old line/);
}));
test('soak: a crash is named with its exit code', () => withGame({ startHours: at('2028-01-11 01:00'), hoursPerSecond: 4, opMs: 3 }, async (g) => {
    const w = world('crash', g); g.hooks.push({ at: at('2028-01-11 09:00'), run: () => { g.mute = true; for (const s of g.sockets) s.destroy(); w.crash(-1073741819); } });
    const r = await soak(w, ['--attach', '--through', 'November']);
    assert.equal(r.code, 3, r.out); assert.match(text(w), /ACCESS VIOLATION/); assert.ok(jsonl(w).length >= 4);
}));
test('soak: a simulation that stands still ends it', () => withGame({ startHours: at('2028-01-11 01:00') }, async (g) => {
    const w = world('stall', g); g.hooks.push({ at: at('2028-01-11 04:00'), run: () => { g.frozen = true; } });
    const r = await soak(w, ['--attach', '--through', 'November', '--stall', '2']); w.end();
    assert.equal(r.code, 4, r.out); assert.match(text(w), /stands still at 2028-11 04:/);
}));
test('soak: a game that stops answering is a hang, not a crash', () => withGame({ startHours: at('2028-01-11 01:00') }, async (g) => {
    const w = world('hang', g); g.hooks.push({ at: at('2028-01-11 04:00'), run: () => { g.mute = true; for (const s of g.sockets) s.destroy(); } });
    const r = await soak(w, ['--attach', '--through', 'November']); w.end();
    assert.equal(r.code, 4, r.out); assert.match(text(w), /a hang/);
}));
test('soak: one lost connection does not end it; without the meter the cost comes from the log line', () => withGame({ startHours: at('2028-01-11 01:00') }, async (g) => {
    const w = world('drop', g); g.hasMeter = false;
    g.hooks.push({ at: at('2028-01-11 05:00'), run: () => { fs.appendFileSync(w.modLog, "[t] [INFO]  Perf [self-report] 300 s, 1 frames, mean frame 27.44 ms (36.4 fps). The mod's main thread: 0.91 ms per frame = 3.3 % of the frame\n"); for (const s of g.sockets) s.destroy(); } });
    const r = await soak(w, ['--attach', '--through', 'November', '--every', '2']); w.end();
    assert.equal(r.code, 0, r.out); const z = jsonl(w).at(-1).row; assert.deepEqual([z.mod_ms, z.mod_pct, z.mod_from], [0.91, 3.3, 'log line']); assert.ok(jsonl(w).length <= 13);
}));
test('soak: --skip-summer jumps from May to October', () => withGame({ startHours: at('2029-01-04 20:00') }, async (g) => {
    const w = world('skip', g); const r = await soak(w, ['--attach', '--until', '2029-11', '--skip-summer']); w.end();
    assert.equal(r.code, 0, r.out); const m = jsonl(w).map((s) => s.row.month); assert.ok(m.includes(10));
    // The fake game runs 20 hours a second: a busy PC may look first when it is June or later. One look there, then the jump.
    assert.ok(m.filter((x) => x >= 5 && x < 10).length <= 1, m.join());
    assert.ok(g.ops.filter((q) => q.op === 'time').every((q) => q.minutes <= 8000)); assert.match(text(w), /Jumped from 2029-0[5-9]/);
}));
test('soak: refuses a running game, a foreign copy name, a changed copy and a missing save', () => withGame({ startHours: at('2028-01-11 01:00') }, async (g) => {
    const w = world('refuse', g), go = (...a) => soak(w, ['--through', 'April', ...a]);
    let r = await go('--save', 'My City'); assert.equal(r.code, 1); assert.match(r.out, /Cities2 is running/); assert.equal(fs.readdirSync(w.saves).length, 2, 'nothing was written');
    r = await go('--save', 'My City', '--use-running'); assert.equal(r.code, 1); assert.match(r.out, /would not list it/);
    r = await go('--save', 'My City', '--as', 'Winter'); assert.equal(r.code, 1); assert.match(r.out, /must start with "bridge"/);
    fs.writeFileSync(path.join(w.saves, 'bridgeX.cok'), 'somebody else'); r = await go('--save', 'My City', '--as', 'bridgeX'); assert.equal(r.code, 1); assert.match(r.out, /not replaced/);
    assert.equal(fs.readFileSync(path.join(w.saves, 'bridgeX.cok'), 'utf8'), 'somebody else');
    r = await go('--save', 'No City'); assert.equal(r.code, 1); assert.match(r.out, /no save "No City"/);
    r = await go('--save', 'My City', '--dry'); assert.equal(r.code, 0); assert.match(r.out, /Cities2 IS RUNNING/); assert.equal(fs.readdirSync(w.saves).length, 3);
    w.end();
}));

// ---- trip-compare.mjs -------------------------------------------------------------------------------------------------------------------
const dayLine = (month, note = '', draw = '') => `[t] [INFO]  SkiDays [day] ${month}${note} ski area 7:1 'Hill': ${draw}pool 90 (locals 80, tourists 10); sent 100 (walk 20, car 50, no car 30; tourists 4); arrived 60 (tourists 3); failed 40 (gone 9, retargeted 1, expired 30); parking: car guests sent past a full lot 0, sent without their car 7, car decisions refused (lots in reach full) 5`;
const tripLine = (month) => `[t] [INFO]  SkiDays [trips] ${month}, all ski areas, morning tilt on: sent 100; trips (arrivals): walkers by foot 15: 1.00 / 0.50 / 0.00 / 0.00 h, waits 0.50 h, walk 9 m (15); car class by car 10 (held a car 10): 0.50 / 0.00 / 3.00 / 0.50 h, waits 0.00 h; car class by transit 20 (held a car 4): 1.00 / 2.00 / 2.00 / 1.00 h, waits 2.50 h; no car by transit 15: 1.00 / 1.00 / 2.00 / 0.00 h, waits 1.00 h; by hour`;
const reading = (over = {}) => ({
    time: { dateTime: '2029-01-01 00:28', normalizedDate: 0.0016 }, city: { population: 1000, traffic: { city: { speedPct: 60, jammedPct: 10, volume: 500, viewPct: 90 }, nearLodges: { speedPct: 50, jammedPct: 20, volume: 50, viewPct: 80 } } },
    areas: [{ hub: { SkiDaysLastMonth: 60 }, skiDays: { trips: { walk: { fixedHours: 1, rideKmPerHour: 1.3 }, car: { kmPerHour: 1.3 }, noCar: {} }, lastMonth: { sent: { all: 100, byClass: { walk: 20, car: 50, noCar: 30 } }, arrived: { all: 60, byClass: { walk: 15, car: 30, noCar: 15 } }, byKm: { sent: [40, 60, 0, 0, 0], arrived: [30, 30, 0, 0, 0] }, notArrived: { gone: { all: 9 }, retargeted: { all: 1 }, expired: { all: 30 } }, decisions: { parkingFull: 5, sentWithoutTheirCar: 7 }, text: ['trip h (mean): walk claim to leaving home 0.5, leaving to arrival 1.0 (15; of it): x | car claim to leaving home 0.0, leaving to arrival 4.0 (30; x) | no car claim to leaving home 0.0, leaving to arrival 4.0 (15; x); all walk', 'modes seen at arrival: walk no car/transit/taxi/bike seen 15 | car by car 10, public transport 20 | no car public transport 15; public transport legs bus 99'] } } }], ...over,
});
test('trips: a log gives its whole days only, with the hours and the way the guests came', () => {
    const days = readLog([dayLine('2028-11', ' (since load)'), tripLine('2028-11'), dayLine('2028-12', '', 'draw x3.50 (free room 9, 9 places left for it); '), tripLine('2028-12'), dayLine('2029-01', ' (until the load)')].join('\r\n'), 'log');
    assert.equal(days.length, 1); const d = days[0];
    assert.deepEqual([d.month, d.sent, d.arrived, d.gone, d.expired, d.leftCar, d.parkingFull], ['2028-12', 100, 60, 9, 30, 7, 5]);
    assert.deepEqual([d.sentBy, d.arrivedBy], [{ walk: 20, car: 50, noCar: 30 }, { walk: 15, car: 30, noCar: 15 }]);
    assert.deepEqual([d.hoursBy.walk, d.hoursBy.car, d.hoursBy.noCar, d.drove, d.byTransit, d.stopWaitHours], [22.5, 160, 60, 10, 35, 65]);
});
test('trips: a market reading gives the same day; an old one keeps the unknown numbers unknown', () => {
    assert.equal(monthBefore({ dateTime: '2029-01-03 00:58', normalizedDate: 0.1701 }), '2029-02'); assert.equal(monthBefore(reading().time), '2028-12');
    const { day } = readMarket(reading(), 'm');
    assert.deepEqual([day.hoursBy, day.drove, day.byTransit, day.sentKm[1], day.arrivedKm[1], day.traffic.city.speedPct], [{ walk: 22.5, car: 120, noCar: 60 }, 10, 35, 60, 30, 60]);
    assert.equal(expectedHours({ fixedHours: 2, rideKmPerHour: 1.3 }, 3), 5); assert.equal(expectedHours({ fixedHours: null, rideKmPerHour: null, kmPerHour: 1.3 }, 3), 3); assert.equal(expectedHours({}, 1), null);
    const old = readMarket(reading({ city: undefined, areas: [{ hub: { SkiDaysLastMonth: 60 } }], watch: { residents: { sent: 96, byDistance: { '0-1': 40, '1-3': 56 } }, tourists: { sent: 4, byDistance: { '1-3': 4 } } } }), 'old').day;
    assert.deepEqual([old.sent, old.arrived, old.sentKm.slice(0, 2), old.arrivedKm, old.sentBy.car, old.traffic], [100, 60, [40, 60], null, null, null]);
    assert.equal(readMarket(reading({ areas: [] }), 'start').day, null);
});
test('trips: a log fills in the day of a reading, and the reference days load', () => {
    const j = path.join(tmp, 'old.json'), l = path.join(tmp, 'mod.log'), st = path.join(tmp, 'start.json');
    fs.writeFileSync(j, JSON.stringify(reading({ areas: [{ hub: { SkiDaysLastMonth: 60 } }], watch: { residents: { sent: 100, byDistance: {} } } })));
    fs.writeFileSync(l, [dayLine('2028-12'), tripLine('2028-12'), dayLine('2029-02'), tripLine('2029-02')].join('\n')); fs.writeFileSync(st, JSON.stringify(reading({ areas: [] })));
    const one = load([j, l, st]); assert.equal(one.days.length, 1); assert.equal(one.days[0].hoursBy.car, 160); assert.equal(one.start.city.speedPct, 60);
    assert.equal(load([l]).days.length, 2); assert.equal(load([l], [2]).days[0].month, '2029-02'); assert.equal(total(load([l])).sent, 200);
    const [t, c] = ['ref:tappan', 'ref:corwen'].map((f) => load([f]).days[0]);
    assert.deepEqual([t.sent, t.arrived, c.sent, c.arrived], [371, 193, 459, 386]); assert.throws(() => load(['ref:nowhere']), /no such reference day/);
});
test('trips: worse, better and chance', () => {
    assert.equal(shareVerdict(520, 1000, 400, 1000), 'WORSE'); assert.equal(shareVerdict(400, 1000, 520, 1000), 'better'); assert.equal(shareVerdict(10, 20, 9, 20), 'within chance'); assert.equal(shareVerdict(1, 2, null, 2), '');
    const a = total({ days: [readMarket(reading(), 'a').day], start: null }), b = structuredClone(a), of = (rows, name) => rows.find((r) => r[0].trim() === name);
    assert.ok(compare(a, b).every((r) => !/WORSE|MORE|better/.test(r[3])));
    b.sent = 1000; b.arrived = 480; b.sentBy = { walk: 20, car: 50, noCar: 930 }; b.arrivedBy = { walk: 15, car: 30, noCar: 435 }; b.hoursBy.noCar = 435 * 6; b.sentBy.car = 90; b.arrivedBy.car = 54; b.traffic.city = { speedPct: 55, jammedPct: 14, volume: 600 };
    const rows = compare(a, b);
    assert.equal(of(rows, 'all guests')[3], 'WORSE'); assert.notEqual(of(rows, "with A's mix of guests")[3], 'WORSE');   // only the mix of guests changed
    assert.equal(of(rows, 'guests sent who have a car')[3], 'MORE'); assert.equal(of(rows, 'whole city: speed %')[3], 'WORSE'); assert.equal(of(rows, 'whole city: driven in jams %')[3], 'WORSE');
});

// ---- how long a call takes --------------------------------------------------------------------------------------------------------------
async function bench(old) {
    await withGame({ startHours: at('2028-01-11 10:00') }, async (g) => {
        const e = { GAMEFACE_HOST: '127.0.0.1', GAMEFACE_PORT: String(g.port) }, N = 20;
        const time = async (label, fn) => { const t0 = performance.now(); await fn(); console.log(`  ${label}: ${((performance.now() - t0) / N).toFixed(0)} ms per op`); };
        const each = (s) => async () => { for (let i = 0; i < N; i++) await run(s, ['--op', b64('{"op":"status"}')], e); };
        if (old) await time('one process per op, before', each(path.resolve(old)));
        await time('one process per op, now', each('bridge-call.mjs'));
        await time('br.mjs, 20 ops in one call', () => run('br.mjs', Array.from({ length: N }, () => ['status', '--pick', 'sim.speed', '+']).flat().slice(0, -1), e));
    });
}

if (args.includes('--bench')) { await bench(args[args.indexOf('--bench') + 1]); fs.rmSync(tmp, { recursive: true, force: true }); process.exit(0); }
let failed = 0;
for (const t of tests.filter((x) => x.name.includes(only))) {
    const t0 = Date.now();
    try { await t.fn(); console.log(`PASS  ${t.name} (${Date.now() - t0} ms)`); } catch (e) { failed++; console.log(`FAIL  ${t.name}\n${String(e.stack).split('\n').slice(0, 40).join('\n')}`); }
}
try { fs.rmSync(tmp, { recursive: true, force: true }); } catch { /* a stand-in process may still hold it */ }
console.log(failed ? `${failed} FAILED` : 'test-bridge-scripts: all passed');
process.exit(failed ? 1 : 0);
