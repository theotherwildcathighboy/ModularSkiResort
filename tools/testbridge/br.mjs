#!/usr/bin/env node
// br.mjs: the short way to talk to the test bridge. One process, one connection, any number of calls; replies cut down to what you ask for.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { connect, PortError, sleep } from './cdp.mjs';
import { lastExit, exitLine } from './game-exit.mjs';
import { focusGame } from './focus-game.mjs';
import { newCity, parseNewCity, runWaitReady } from './newcity.mjs';
import { parseWatch, watch } from './watch.mjs';
import { gamePid, pidAlive, gameDate, pick } from './run-lib.mjs';

const USAGE = `  node tools/testbridge/br.mjs <call> [+ <call>] ...            " + " (its own argument) separates the calls; the first failure stops

A call is one of:
  now                          one line: game date, speed, frame, temperature, money, focus, errors
  <op> [key=value ...]         a bridge op: sim speed=8, perf action=read, look x=10 z=20 zoom=900. A value is JSON when it parses as
                               JSON (numbers, true, [1,2]), else text
  '{"op":"..."}'               the same as raw JSON (PowerShell 5.1 strips the quotes: use key=value or @file there)
  js <script | @file | ->      an expression or several statements in the page, promises awaited; prints the value of the last statement.
                               helpers.js is put into the page first when it is missing or older
  city [top=6]                 the player's overview, one line each: date and money with the largest items a month, people, jobs, homes, demand with
                               its reasons, power and water, next milestone, problem icons with one example place, land. --pick for the fields
  read <group.name>            the value of one UI binding, for example skiResort.resortLive
  wait <seconds>               a pause between calls
  popups                       closes the OK / Close / Continue popups that hold the simulation, and says what they were
  run <speed>                  popups away, game to the front, then the speed; says so when the game holds it
  errors [since=<serial>]      logged errors newer than the serial, one line each, ours marked
  line action=create type=Bus stops=[[x,z],[x,z]] [vehicles=N] [reach=40]
                               a transit line, with new stops where none stand; ids and prefab names work as stops too (stops=x,z;12:3).
                               Real clicks, so the game must be in front. line action=delete line="Bus 3" [stops=true] is a normal op
  watch [every=30] [for=24h] [out=<csv>] ["until=<column> > 5"] <what> ...
                               follows values by the game clock into a CSV. What: line=Bus 3, depot=Subway, citizen=12:3, building=12:3, or any
                               op as "name: op key='a b' > path". ref/measuring.md "Follow values over time"
  newcity                      in the main menu: the maps with climate, latitude, resources and outside connections (custom=true: the player's own)
  newcity map="River Valley" [name="Test Town"] [mode=NormalMode] [dry=true]
                               starts a city as a new player does and waits until it is ready: the mode's starting money, nothing unlocked, autosave
                               and tutorials off. Other words: money, unlockall, tiles, disasters, lefthand, tutorials, autosave (true / false), theme
  focus                        focus-game.ps1
  quit                         Exit to Desktop through the menu, waits for the process to end, prints how it ended

Options anywhere: --pick a.b,c.0.d  keep only these paths of each reply (also after a + for one call)   --out <file>  write the full replies
  there and print one line   --max <n>  cut a printed reply at n characters (default 4000, 0 = no cut)   --timeout <s>  per call (default 60)
  --with <file,...>  more helper files (planner-helpers.js)   --retry <n>  connection tries, 5 s apart (default 3)   --host, --port
Exit: 0 all calls ok, 1 a call failed, 3 a watch ended without its condition, 2 the debug port does not answer (then the game's last exit line follows). br never starts the game.`;

const here = path.dirname(fileURLToPath(import.meta.url));
const OPTS = new Set(['pick', 'out', 'max', 'timeout', 'with', 'retry', 'host', 'port']);

/** argv -> { calls: [{ words, pick }], opts }. An option after a call's words is global, except --pick: it belongs to its call. */
export function parseArgs(argv) {
    const opts = {}, calls = [];
    let cur = { words: [], pick: null };
    for (let i = 0; i < argv.length; i++) {
        const a = argv[i];
        if (a === '+') { if (cur.words.length) calls.push(cur); cur = { words: [], pick: null }; continue; }
        const o = a.startsWith('--') ? a.slice(2) : null;
        if (o && OPTS.has(o)) {
            const v = argv[++i];
            if (v === undefined) throw new Error(`--${o} needs a value`);
            if (o === 'pick') cur.pick = v.split(',').filter(Boolean); else opts[o] = v;
            continue;
        }
        cur.words.push(a);
    }
    if (cur.words.length) calls.push(cur);
    return { calls, opts };
}

/** ["sim", "speed=8"] -> { op: "sim", speed: 8 } */
export function toRequest(words) {
    if (words[0].startsWith('{')) return JSON.parse(words.join(' '));
    if (words[0].startsWith('@')) return JSON.parse(fs.readFileSync(words[0].slice(1), 'utf8'));
    const req = { op: words[0] };
    for (const w of words.slice(1)) {
        const i = w.indexOf('=');
        if (i < 1) throw new Error(`"${w}" is not key=value (op ${words[0]})`);
        const v = w.slice(i + 1);
        try { req[w.slice(0, i)] = JSON.parse(v); } catch { req[w.slice(0, i)] = v; }
    }
    return req;
}

const nowLine = (s) => {
    const d = s.time ? gameDate(s.time.dateTime) : null;
    return `${s.gameMode}${s.ready?.ready ? '' : ' NOT READY'}` + (d ? ` | ${d.text} | speed ${s.sim.speed} | frame ${s.sim.frameIndex} | ` +
        `${s.climate?.temperature?.value} C | money ${s.money}` : '') + ` | focused ${s.focused} | errors ${s.errorSerial} | bridge ${s.bridgeBuild}`;
};

async function main() {
    if (process.argv[2] === '--help') { console.log(USAGE); return 0; }
    const { calls, opts } = parseArgs(process.argv.slice(2));
    if (!calls.length) { console.log(USAGE); return 1; }
    const timeoutMs = 1000 * Number(opts.timeout ?? 60), max = Number(opts.max ?? 4000);
    const link = { retries: Number(opts.retry ?? 3), onRetry: (n, e) => console.error(`br: no answer (${e.message}); try ${n}`) };
    if (opts.host) link.host = opts.host;
    if (opts.port) link.port = opts.port;
    let page;
    const kept = [];
    const helpers = async () => { for (const f of ['helpers.js', ...(opts.with ? opts.with.split(',') : [])]) await page.ensure(path.join(here, f)); };
    const show = (label, reply, want) => {
        if (opts.out) kept.push({ call: label, reply });
        const v = want ? pick(reply, want) : reply;
        let t = typeof v === 'string' ? v : JSON.stringify(v);
        if (t === undefined) t = 'undefined';
        if (opts.out && !want) t = `${label}: ${t.length} characters -> ${opts.out}`;
        if (max > 0 && t.length > max) t = t.slice(0, max) + ` ... (${t.length} characters: --pick, --out <file> or --max 0)`;
        console.log(t);
    };
    try {
        page = await connect(link);
        for (const c of calls) {
            const [head, ...rest] = c.words;
            const label = c.words.join(' ').slice(0, 60);
            if (head === 'wait') { await sleep(1000 * Number(rest[0])); continue; }
            if (head === 'focus') { console.log(focusGame()); continue; }
            if (head === 'now') { const s = await page.op({ op: 'status' }, timeoutMs); if (s.ok === false) throw new Error(s.error); show(label, c.pick ? s : nowLine(s), c.pick); continue; }
            if (head === 'js') {
                await helpers();
                let expr = rest.join(' ');
                if (expr === '-') expr = fs.readFileSync(0, 'utf8'); else if (expr.startsWith('@')) expr = fs.readFileSync(expr.slice(1), 'utf8');
                show(label, await page.js(expr, timeoutMs), c.pick);
                continue;
            }
            if (head === 'read') {
                await helpers();
                const i = rest[0].indexOf('.');
                const v = await page.js(`__dbinding(${JSON.stringify(rest[0].slice(0, i))}, ${JSON.stringify(rest[0].slice(i + 1))})`, timeoutMs);
                if (v === undefined || v === 'undefined') throw new Error(`no binding ${rest[0]}`);
                show(label, v, c.pick);
                continue;
            }
            if (head === 'popups' || head === 'run') {
                await helpers();
                const done = await page.js('(async () => ({ r: await __dclearPopups(), p: __lastPopups }))()', 120000);
                console.log(done.r + done.p.map((p) => ` | [${p.button}] ${p.text}`).join(''));
                if (head === 'popups') continue;
                console.log(focusGame());
                const r = await page.op({ op: 'sim', speed: Number(rest[0]) }, timeoutMs);
                if (r.ok === false) throw new Error(r.error);
                console.log(`speed ${r.speed}${r.held ? ' HELD: a dialog is open or the window is not in front; it applies when that ends' : ''}, frame ${r.frameIndex}`);
                continue;
            }
            if (head === 'errors') {
                const e = await page.op({ op: 'errors' }, timeoutMs);
                if (e.ok === false) throw new Error(e.error);
                const since = Number((rest.find((w) => w.startsWith('since=')) ?? 'since=0').slice(6));
                const rows = e.errors.filter((x) => x.serial > since);
                console.log(`errors: serial ${e.serial}, ${rows.length} newer than ${since}${rows.length && rows[0].serial > since + 1 ? ' (older ones are out of the list)' : ''}`);
                for (const x of rows) console.log(`  ${/SkiResortMod/.test(JSON.stringify(x)) ? 'OURS ' : ''}${x.serial} ${x.time} ${x.log ?? ''} ${String(x.message).split('\n')[0].slice(0, 200)}`);
                continue;
            }
            if (head === 'quit') {
                await helpers();
                const pid = gamePid();
                console.log(await page.js('__dexit()', timeoutMs));
                const t0 = Date.now();
                while (pid && pidAlive(pid) && Date.now() - t0 < 180000) await sleep(1000);
                if (pid && pidAlive(pid)) throw new Error(`the game (pid ${pid}) still runs after 180 s: look at the screen, do not stop the process`);
                let e = null;
                for (let i = 0; i < 20 && !e; i++) { e = lastExit({ pid }); if (!e) await sleep(1000); }
                console.log(exitLine(e));
                return e && e.kind !== 'quit' ? 1 : 0;
            }
            if (head === 'newcity') {
                await helpers();
                await newCity(parseNewCity(rest, toRequest), {
                    js: (x) => page.js(x, timeoutMs), op: (req) => page.op(req, timeoutMs), log: (l) => console.log(l), waitReady: runWaitReady,
                    again: async () => { page.close(); page = await connect(link); await helpers(); },
                });
                continue;
            }
            if (head === 'watch') {
                // A load or a stall can drop the socket: each question connects again instead of ending a run of hours
                const again = async (f) => {
                    for (let n = 0; ; n++) {
                        try { return await f(); } catch (e) {
                            if (n >= 5 || (!(e instanceof PortError) && !/timed out|no result within/.test(e.message))) throw e;
                            console.error(`br: ${e.message}; asking again`);
                            page.close();
                            page = await connect(link);
                        }
                    }
                };
                const code = await watch(parseWatch(rest, toRequest), {
                    ask: (req) => again(() => page.op(req, timeoutMs)),
                    clearPopups: () => again(async () => { await helpers(); return page.js('__dclearPopups()', 120000); }),
                    ...(process.env.SRM_WATCH_POLL_MS ? { pollMs: Number(process.env.SRM_WATCH_POLL_MS), stuckMs: 40 * Number(process.env.SRM_WATCH_POLL_MS) } : {}),
                });
                if (code) return code;
                continue;
            }
            const request = toRequest(c.words);
            if (request.op === 'line' && request.action === 'create') {
                const { op, action, type, stops, ...rest } = request;
                await helpers();
                await page.ensure(path.join(here, 'build-helpers.js'));
                const made = await page.js(`__line(${JSON.stringify(type)}, ${JSON.stringify(stops)}, ${JSON.stringify(rest)})`, opts.timeout ? timeoutMs : 600000);
                show(label, made, made.ok ? c.pick : null);
                if (!made.ok) return 1;
                continue;
            }
            const reply = await page.op(request, timeoutMs);
            if (request.op === 'city' && reply.ok !== false && !c.pick && !opts.out) { console.log(reply.text.join('\n')); continue; }
            show(label, reply, reply.ok === false ? null : c.pick);
            if (reply.ok === false) return 1;
        }
        return 0;
    } catch (e) {
        console.error(`br: ${e.message}`);
        if (!(e instanceof PortError)) return 1;
        console.error(exitLine(lastExit()));
        return 2;
    } finally {
        if (opts.out && kept.length) fs.writeFileSync(opts.out, JSON.stringify(kept.length === 1 ? kept[0].reply : kept, null, 1));
        page?.close();
    }
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) process.exitCode = await main();
