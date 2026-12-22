#!/usr/bin/env node
// soak-save.mjs: one command for a soak of a saved city. It copies the save under a bridge name, starts the game, loads the copy, runs it at
// speed 8 to a game date, takes one sample per game hour, and stops by itself on an error of our mod, a crash, a hang or a stalled simulation.
import { execFileSync, spawn } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { connect, PortError, sleep } from './cdp.mjs';
import { lastExit, exitLine } from './game-exit.mjs';
import { focusGame } from './focus-game.mjs';
import { FRAMES_PER_MONTH, MONTHS, gamePid, pidAlive, gameData, gameDate, dateOfHours, hubEnums } from './run-lib.mjs';

const USAGE = `  node tools/testbridge/soak-save.mjs --save "<save name>" --through April [options]

Where to stop (one of):
  --through <month>     the END of the next such month (April, 4 or 2029-04)
  --until <month>       the START of it
What to run:
  --save <name>         the save to copy (its name in the Load Game list). Never written, renamed or deleted: opened for reading only, and its hash
                        is compared after the copy and again at the end
  --as <name>           the name of the copy; must start with "bridge" (default bridgeSoak-<8 characters of the save's hash>, so the same save
                        gives the same copy and a second run reuses it). An existing save with other content is refused, never replaced
  --playset <name>      default "MSR Base Test"; "" keeps the active one
  --use-running         load the copy in the game that is running now (default: refuse, it may be somebody's session). The copy must be
                        older than that game's start: the game lists its saves once, at the start
  --attach              no copy, no start, no load: sample the city that is open now. With the --out of a broken run it adds to that run
How:
  --speed 8   --every 1       one sample per this many game hours
  --skip 5-9                  jump over these months of every year (May to September) with the clock op; --skip-summer is 5-9. The city, the
                              budget and the weather get no simulated time in between, so use it only when the summer is not the subject
  --max-hours <n>             stop after this much wall time (default 6)
  --stall <s>                 no simulated frame for this long, after popups were closed and the speed set again, ends the run (default 120)
  --keep-going                an error of our mod is recorded and the run goes on
  --no-refocus                do not bring the game to the front again when it loses the focus (it then runs at about a quarter of the speed)
  --quit                      leave the game at the end through its own menu (default: it stays open and paused, to look at)
  --procdump                  write a crash dump (several GB) into the output folder when the game dies (ref/start.md "Crash dumps")
  --out <dir>                 default %TEMP%\\ski-soak\\<copy>-<time>
  --dry                       print the plan and the estimate, change nothing

Output: samples.csv (one row per sample), samples.jsonl (the same with every trail, lift and alert), summary.md, soak.log, status.json (the
latest state, for a look from outside), and the run's part of SkiResortMod.Mod.log. The city is never saved and autosave is off.
Exit: 0 reached the date, 1 could not set up, 2 no game, 3 the game ended (crash or quit), 4 stalled or hung, 5 an error of our mod,
      6 --max-hours. Tests without the game: test-bridge-scripts.mjs.`;

const here = path.dirname(fileURLToPath(import.meta.url));
const POLL_MS = Number(process.env.SRM_SOAK_POLL_MS || 4000);     // between two looks at the clock; a game hour takes about 35 s at speed 8 in a big city
const SETTLE_MS = Number(process.env.SRM_SOAK_SETTLE_MS || 1500); // the hub's rows are rebuilt after the sample asks for them
const HUNG_S = Number(process.env.SRM_SOAK_HUNG_S || 300);        // the page answers nothing for this long while the process lives
// Sim frames per second at speed 8, measured: 312 in Old Tappan at 200,000 people (perf-old-tappan WINTER.md, 14 min per month).
const FPS_FAST = 312, FPS_SLOW = 243;

// ---- arguments and dates ---------------------------------------------------------------------------------------------------------------
export function parseArgs(argv) {
    const flags = new Set(['attach', 'use-running', 'keep-going', 'no-refocus', 'quit', 'dry', 'skip-summer', 'procdump']);
    const vals = new Set(['save', 'as', 'through', 'until', 'playset', 'speed', 'every', 'skip', 'max-hours', 'stall', 'out']);
    const o = { playset: 'MSR Base Test', speed: 8, every: 1, 'max-hours': 6, stall: 120 };
    for (let i = 0; i < argv.length; i++) {
        const n = argv[i].replace(/^--/, '');
        if (argv[i].startsWith('--') && flags.has(n)) o[n] = true;
        else if (argv[i].startsWith('--') && vals.has(n) && argv[i + 1] !== undefined) o[n] = argv[++i];
        else throw new Error(`unknown argument ${argv[i]}`);
    }
    for (const n of ['speed', 'every', 'max-hours', 'stall']) { o[n] = Number(o[n]); if (!(o[n] > 0)) throw new Error(`--${n} needs a number above 0`); }
    if (!o.save && !o.attach) throw new Error('--save <name> is needed (or --attach)');
    if (!o.through === !o.until) throw new Error('give --through <month> or --until <month>');
    parseMonth(o.through || o.until);
    if (o['skip-summer']) o.skip = '5-9';
    if (o.skip) {
        const m = /^(\d+)-(\d+)$/.exec(o.skip);
        if (!m || +m[1] < 1 || +m[2] > 12 || +m[1] > +m[2]) throw new Error('--skip needs two months of one year, for example 5-9');
        o.skipFrom = +m[1]; o.skipTo = +m[2];
    }
    return o;
}
export function parseMonth(t) {
    const m = /^(\d{4})-(\d{1,2})$/.exec(t);
    const month = m ? Number(m[2]) : /^\d+$/.test(t) ? Number(t) : MONTHS.findIndex((x) => t.length >= 3 && x.toLowerCase().startsWith(t.toLowerCase())) + 1;
    if (!(month >= 1 && month <= 12)) throw new Error(`"${t}" is no month (April, 4 or 2029-04)`);
    return { year: m ? Number(m[1]) : null, month };
}
/** The game hour at which the run ends. A month without a year is the next one: the running month itself counts for --through. */
export function endHours(now, o) {
    const { year, month } = parseMonth(o.through || o.until);
    const start = (y) => (y * 12 + month - 1) * 24;
    const end = (y) => start(y) + (o.through ? 24 : 0);
    let y = year ?? now.year;
    if (year == null && end(y) <= now.hours) y++;
    if (end(y) <= now.hours) throw new Error(`the city is at ${now.text}, already past ${o.through || o.until}`);
    return end(y);
}
/** The months the simulation really runs between two game hours (--skip taken out). */
export function monthsToRun(from, to, o) {
    if (!o.skipFrom) return (to - from) / 24;
    let h = 0;
    for (let x = from; x < to; x++) { const m = dateOfHours(x).month; if (m < o.skipFrom || m > o.skipTo) h++; }
    return h / 24;
}
export function estimate(months, speed = 8) {
    const min = (fps) => months * FRAMES_PER_MONTH / (fps * speed / 8) / 60;
    return { from: Math.round(min(FPS_FAST)), to: Math.round(min(FPS_SLOW)) };
}

// ---- the copy ---------------------------------------------------------------------------------------------------------------------------
const sha = (file) => {
    const h = crypto.createHash('sha256'), fd = fs.openSync(file, 'r'), buf = Buffer.alloc(4 << 20);
    try { for (let n; (n = fs.readSync(fd, buf, 0, buf.length, null)) > 0;) h.update(buf.subarray(0, n)); } finally { fs.closeSync(fd); }
    return h.digest('hex');
};
const fileName = (name) => name.replace(/\./g, '%2E') + '.cok';   // the game writes a dot in a save's name as %2E

/** Finds the save and decides the copy. Reads only. */
export function planCopy(o) {
    const root = path.join(gameData(), 'Saves');
    const dirs = [root, ...fs.readdirSync(root, { withFileTypes: true }).filter((d) => d.isDirectory()).map((d) => path.join(root, d.name))];
    const source = dirs.map((d) => path.join(d, fileName(o.save))).find((f) => fs.existsSync(f));
    if (!source) throw new Error(`no save "${o.save}" under ${root}`);
    const hash = sha(source);
    const name = o.as || `bridgeSoak-${hash.slice(0, 8)}`;
    if (!/^bridge[\w-]*$/.test(name)) throw new Error(`the copy's name must start with "bridge" and hold only letters, digits, - and _: "${name}"`);
    const target = path.join(path.dirname(source), fileName(name));
    if (path.resolve(target).toLowerCase() === path.resolve(source).toLowerCase()) throw new Error('the copy has the same name as the save');
    const exists = fs.existsSync(target);
    if (exists && sha(target) !== hash) throw new Error(`"${name}" exists with other content; it is not replaced: pass another --as`);
    return { source, hash, name, target, exists, bytes: fs.statSync(source).size };
}
/** Writes the copy with its own id file. The game must be closed: it lists its saves once, at the start, and only those with an id. */
export function makeCopy(p) {
    if (!p.exists) {
        fs.copyFileSync(p.source, p.target, fs.constants.COPYFILE_EXCL);
        fs.chmodSync(p.target, 0o666);
    }
    fs.writeFileSync(p.target + '.cid', crypto.randomUUID().replace(/-/g, ''));   // 32 hex characters, no BOM (loadcheck.ps1 Install-SaveCopy)
    const now = new Date();
    fs.utimesSync(p.target, now, now);   // the newest save stands first in the game's list
    if (sha(p.target) !== p.hash) throw new Error('the copy differs from the save');
}

// ---- one sample -------------------------------------------------------------------------------------------------------------------------
const VALUES = ['buildStamp', 'resorts', 'resortLive', 'runs', 'runLive', 'lifts', 'liftRiders', 'problems', 'buildings', 'city'];
const OPS = {
    status: { op: 'status' }, rider: { op: 'rider', action: 'read' }, day: { op: 'rider', action: 'day' },
    perf: { op: 'perf', action: 'read' }, mod: { op: 'perf', action: 'mod' }, restart: { op: 'perf', action: 'start', label: 'soak' },
};
/** The page side. It watches the hub's values only while it samples: a watched value makes the mod rebuild the hub's rows, which would count in
 *  the mod's cost for the whole run. The handlers stay (a push with no handler writes a warning to the game's log), each subscribe is paired. */
export const sampleExpression = (settleMs) => `(async () => {
  const names = ${JSON.stringify(VALUES)}, ops = ${JSON.stringify(OPS)};
  const S = window.__soak = window.__soak || { v: {}, n: {}, on: {} };
  for (const n of names) if (!S.on[n]) { S.on[n] = true; engine.on("skiResort." + n + ".update", (v) => { S.v[n] = v; S.n[n] = (S.n[n] || 0) + 1; }); }
  const out = { ops: {}, values: {}, pushes: {} };
  const before = { ...S.n };
  for (const n of names) engine.trigger("skiResort." + n + ".subscribe");
  try {
    for (const k of Object.keys(ops)) {
      try { out.ops[k] = JSON.parse(await engine.call("skitest.cmd", JSON.stringify(ops[k]))); } catch (e) { out.ops[k] = { ok: false, error: String(e) }; }
    }
    await new Promise((r) => setTimeout(r, ${settleMs}));
    for (const n of names) { out.values[n] = S.v[n]; out.pushes[n] = (S.n[n] || 0) - (before[n] || 0); }
    return JSON.stringify(out);
  } finally { for (const n of names) engine.trigger("skiResort." + n + ".unsubscribe"); }
})()`;

const E = hubEnums(['RESORT_STATUS', 'OPEN_STATE', 'SEASON_HINT', 'LODGE_SEASON', 'LIFT_STATUS', 'LIFT_CLOSED_WHY', 'LIFT_SERVICE', 'RUN_HAZARD', 'PROBLEM',
    'BUILDING_KIND', 'BUILDING_STATE', 'SKI_DAY_STATE']);
const word = (e, v) => (v == null ? '' : E[e][v] ?? String(v));
const id = (e) => (e ? `${e.index}:${e.version}` : '');
const num = (v, digits = 1) => (typeof v === 'number' && Number.isFinite(v) ? Number(v.toFixed(digits)) : '');
const known = (v) => (typeof v === 'number' && v >= 0 ? v : '');

/** Why a lift takes nobody, or "open". The page knows the closing reason for the area the hub shows; for another area the rider op's word stays. */
function liftState(l, rider, day) {
    const why = rider?.closedWhy ? word('LIFT_CLOSED_WHY', rider.closedWhy) : '';
    const st = word('LIFT_STATUS', l.status);
    if (st !== 'Running') return why || st;
    if (rider?.service) return why || word('LIFT_SERVICE', rider.service);
    if (day && day.service !== 'Open') return why || String(day.service);
    if (day?.areaClosed) return why || 'AreaClosed';
    return why || 'open';
}

/** The page's reply -> one sample: { row: the CSV columns, detail }. prev is the previous sample's mod meter, log a fallback reader. */
export function toSample(raw, { prevMod = null, selfReport = null } = {}) {
    const s = raw.ops.status, v = raw.values;
    if (!s || s.ok === false || !s.time) throw new Error(`no city state in the sample: ${s?.error ?? 'status without a time'}`);
    const d = gameDate(s.time.dateTime);
    const areas = (v.resorts || []).map((r, i) => ({ ...r, live: (v.resortLive || []).find((x) => id(x.sign) === id(r.sign)) ?? (v.resortLive || [])[i] }))
        .filter((r) => r.kind === 0);
    const main = areas.slice().sort((a, b) => b.runs - a.runs)[0];
    const L = main?.live ?? {}, mine = (x) => !main || id(x.sign) === id(main.sign);
    const riderOf = new Map((v.liftRiders?.lifts || []).map((x) => [id(x.entity), x]));
    const dayOf = new Map((raw.ops.day?.lifts || []).map((x) => [x.base, x]));
    const lifts = (v.lifts || []).filter((l) => l.hasBase !== false || l.hasTop !== false).map((l) => {
        const r = riderOf.get(id(l.entity)), y = dayOf.get(id(l.entity));
        return { name: l.name, area: id(l.sign), state: liftState(l, r, y), line: r?.line ?? y?.line ?? null, chair: r?.chair ?? y?.carriers ?? null };
    });
    const own = lifts.filter((l) => !main || l.area === id(main.sign));
    const liveOf = new Map((v.runLive || []).map((x) => [id(x.entity), x]));
    const trails = (v.runs || []).filter((r) => r.trailKind !== undefined || r.name).map((r) => {
        const x = liveOf.get(id(r.entity)) || {};
        return { name: r.name, kind: r.trailKind, area: id(r.sign), state: word('OPEN_STATE', x.openState), cm: num(x.snowDepthCm, 0), hazard: x.hazard ? word('RUN_HAZARD', x.hazard) : undefined };
    });
    const alerts = (v.problems || []).filter(mine).map((p) => ({ what: word('PROBLEM', p.code), severity: p.severity, count: p.count, name: p.name }));
    const buildings = (v.buildings || []).filter(mine).map((b) => ({ what: b.item || b.name, kind: word('BUILDING_KIND', b.kind), state: word('BUILDING_STATE', b.state) }));
    const openTotal = known(L.runsOpen), closedNow = Math.max(0, L.runsClosed ?? 0), partly = known(L.runsPartly);
    const open = openTotal === '' ? '' : openTotal - closedNow;
    const perf = raw.ops.perf?.ok === false || !raw.ops.perf?.frames ? {} : raw.ops.perf;
    const mod = modCost(raw.ops.mod, prevMod) ?? selfReport?.() ?? {};
    const rider = raw.ops.rider?.ok === false ? {} : raw.ops.rider ?? {};
    const row = {
        date: d.text, year: d.year, month: d.month, hour: d.hour,
        temp_c: num(s.climate?.temperature?.value), summit_c: L.snowReport?.tempKnown ? num(L.snowReport.summitTempC) : '', base_c: L.snowReport?.tempKnown ? num(L.snowReport.baseTempC) : '',
        precipitation: num(s.climate?.precipitation?.value, 2),
        snow_cm: known(num(L.snowDepthCm, 0)), snow_base_cm: known(num(L.snowReport?.baseDepthCm, 0)), snow_summit_cm: known(num(L.snowReport?.summitDepthCm, 0)), snow_pct: known(num(L.snowPct, 0)),
        trails_open: open, trails_patchy: partly, trails_closed: main && open !== '' ? Math.max(0, main.runs - open - (partly || 0)) : '',
        lifts_open: own.filter((l) => l.state === 'open').length, lifts_closed: own.filter((l) => l.state !== 'open').length,
        lifts: own.map((l) => `${l.name}: ${l.state}`).join('; '),
        lodges_open: known(L.lodgesActive), lodges_off_season: known(L.lodgesOffSeason), staff: known(L.jobsFilled), jobs: known(L.jobs),
        area: word('RESORT_STATUS', L.status), season: L.openSeason === undefined ? '' : Number(L.openSeason), season_hint: word('SEASON_HINT', L.seasonHint), lodge_season: word('LODGE_SEASON', L.lodgeSeason),
        summer: L.summer === undefined ? '' : Number(L.summer), night: L.outOfHours === undefined ? '' : Number(L.outOfHours), ski_days: word('SKI_DAY_STATE', L.skiDaysState),
        in_line: rider.line ?? '', on_lifts: rider.chair ?? '', skiing: rider.skiing ?? '', guests_month: known(L.guestsThisMonth),
        income_month: L.incomeMonth ?? '', costs_month: L.costsMonth ?? '', net_month: L.netMonth ?? '',
        lift_upkeep: known(L.liftCostMonth), building_upkeep: known(L.buildingsMonth), wages: known(L.wagesMonth), run_upkeep: known(L.runCostMonth), money: s.money ?? '',
        alerts: [...new Set(alerts.map((a) => a.what))].map((w) => { const n = alerts.filter((a) => a.what === w).length; return w + (n > 1 ? ` x${n}` : ''); }).join('; '),   // rows, not each row's own count
        frame_ms: num(perf.meanMs, 2), frame_p99_ms: num(perf.p99Ms, 1), frame_max_ms: num(perf.maxMs, 0), sim_fps: num(perf.simFramesPerSecond, 0),
        mod_ms: num(mod.ms, 3), mod_pct: num(mod.pct, 1), mod_from: mod.from ?? '', speed: s.sim?.speed ?? '', error_serial: s.errorSerial ?? '',
    };
    const detail = { frame: s.sim?.frameIndex, live: L, trails, lifts, alerts, buildings, rider, perf, modMeter: raw.ops.mod, areas: areas.length, build: v.buildStamp, pushes: raw.pushes,
        opErrors: Object.entries(raw.ops).filter(([, r]) => r?.ok === false).map(([k, r]) => `${k}: ${r.error}`) };
    if (areas.length > 1) detail.otherAreas = areas.filter((a) => a !== main).map((a) => ({ name: a.name, live: a.live }));
    return { row, detail, hours: d.hours, areaName: main?.name ?? '' };
}
/** The mod's ms per frame between two reads of its meter (it starts again every 300 s: then the frames since that restart count). */
export function modCost(now, prev) {
    if (!now || now.ok === false || !now.frames) return null;
    const base = prev && prev.ok !== false && prev.frames <= now.frames && prev.modSumMs <= now.modSumMs ? prev : { frames: 0, modSumMs: 0, frameSumMs: 0 };
    const n = now.frames - base.frames;
    if (n <= 0) return null;
    const sum = now.modSumMs - base.modSumMs, all = now.frameSumMs - base.frameSumMs;
    return { ms: sum / n, pct: all > 0 ? 100 * sum / all : NaN, from: 'meter' };
}

// ---- output -----------------------------------------------------------------------------------------------------------------------------
const cell = (v) => { const t = v == null ? '' : String(v); return /[",\r\n]/.test(t) ? `"${t.replace(/"/g, '""')}"` : t; };
export const csvHead = (row) => Object.keys(row).join(',');
export const csvRow = (row) => Object.values(row).map(cell).join(',');

const nums = (rows, k) => rows.map((r) => r[k]).filter((v) => typeof v === 'number');
const mean = (a) => (a.length ? a.reduce((x, y) => x + y, 0) / a.length : NaN);
const span = (a, digits = 0) => (a.length ? (Math.min(...a) === Math.max(...a) ? String(num(a[0], digits)) : `${num(Math.min(...a), digits)} to ${num(Math.max(...a), digits)}`) : '-');
const show = (v, digits = 1) => (Number.isFinite(v) ? v.toFixed(digits) : '-');

export function summary(samples, info) {
    const rows = samples.map((s) => s.row), out = [];
    out.push(`# Soak: ${info.save}`, '', `**${info.outcome}**`, '');
    if (rows.length) out.push(`- Game time ${rows[0].date} to ${rows.at(-1).date}, ${rows.length} samples, area "${info.area}", mod build ${info.build || 'unknown'}, bridge ${info.bridge || 'unknown'}.`);
    out.push(`- Wall time ${show(info.wallMin, 0)} min` + (info.minPerMonth ? `, ${show(info.minPerMonth)} min per game month` : '') + `. Speed set again ${info.speedFixes}x, focus lost ${info.focusLost}x.`);
    for (const n of info.notes || []) out.push(`- ${n}`);
    if (!rows.length) return out.join('\n') + '\n';
    out.push('', '## By month', '', '| Month | City temp C | Snow cm | Trails open | Hours with a trail open | Lifts open | Lodges open | Staff | Guests | Income | Costs | Frame ms | Mod ms |', '|---|---|---|---|---|---|---|---|---|---|---|---|---|');
    const months = [...new Set(rows.map((r) => r.date.slice(0, 7)))];
    for (const m of months) {
        const g = rows.filter((r) => r.date.startsWith(m)), z = g.at(-1);
        out.push(`| ${m} | ${span(nums(g, 'temp_c'))} | ${span(nums(g, 'snow_cm'))} | ${span(nums(g, 'trails_open'))} | ${g.filter((r) => r.trails_open > 0).length} of ${g.length} | ${span(nums(g, 'lifts_open'))} | ` +
            `${span(nums(g, 'lodges_open'))} | ${span(nums(g, 'staff'))} | ${z.guests_month} | ${z.income_month} | ${z.costs_month} | ${show(mean(nums(g, 'frame_ms')))} | ${show(mean(nums(g, 'mod_ms')), 2)} |`);
    }
    const watch = ['area', 'season', 'season_hint', 'lodge_season', 'lodges_open', 'staff', 'alerts'];
    out.push('', '## Changes', '', 'Each line: the game date, then what is different from the sample before. Staff counts only from a change of 5.', '');
    let last = null, shown = 0;
    for (const r of rows) {
        const c = !last ? watch : watch.filter((k) => (k === 'staff' ? Math.abs((r[k] || 0) - (last[k] || 0)) >= 5 : r[k] !== last[k]));
        if (c.length) {
            if (shown++ < 120) out.push(`- ${r.date}: ${c.map((k) => `${k} ${last ? `${last[k] === '' ? 'none' : last[k]} -> ` : ''}${r[k] === '' ? 'none' : r[k]}`).join(', ')}`);
            last = { ...r };
        }
    }
    if (shown > 120) out.push(`- ... and ${shown - 120} more (samples.csv)`);
    out.push('', '## Lifts', '', '| Lift | Samples open | Closed, by reason |', '|---|---|---|');
    const lifts = new Map();
    for (const s of samples) for (const l of s.detail.lifts) {
        const k = lifts.get(l.name) ?? lifts.set(l.name, {}).get(l.name);
        k[l.state] = (k[l.state] || 0) + 1;
    }
    for (const [n, k] of lifts) out.push(`| ${n} | ${k.open || 0} of ${Object.values(k).reduce((a, b) => a + b, 0)} | ${Object.entries(k).filter(([w]) => w !== 'open').map(([w, c]) => `${w} ${c}`).join(', ') || '-'} |`);
    const odd = rows.filter((r) => r.trails_open === 0 && r.lifts_open > 0 && !r.night), idle = rows.filter((r) => r.trails_open > 0 && r.lifts_open === 0 && !r.night);
    out.push('', '## To look at', '', `- Lifts open with no trail open, by day: ${odd.length} sample(s)${odd.length ? `, first ${odd[0].date}` : ''}.`,
        `- Trails open with every lift closed, by day: ${idle.length} sample(s)${idle.length ? `, first ${idle[0].date}` : ''}.`);
    const worst = rows.filter((r) => typeof r.frame_max_ms === 'number').sort((a, b) => b.frame_max_ms - a.frame_max_ms).slice(0, 3);
    out.push(`- Slowest frames: ${worst.map((r) => `${r.frame_max_ms} ms (${r.date})`).join(', ') || '-'}.`);
    const mods = nums(rows, 'mod_ms');
    if (mods.length) out.push(`- The mod's main thread: mean ${show(mean(mods), 2)} ms per frame, highest hour ${show(Math.max(...mods), 2)} ms; from ${[...new Set(rows.map((r) => r.mod_from).filter(Boolean))].join(' and ')}.`);
    out.push('', '## Errors', '');
    if (!info.errors.length) out.push('None logged during the run.');
    for (const e of info.errors.slice(0, 40)) out.push(`- ${e.ours ? '**our mod** ' : ''}${e.game || ''} ${e.count > 1 ? `(${e.count}x) ` : ''}${e.text}`);
    return out.join('\n') + '\n';
}

// ---- the mod's log ----------------------------------------------------------------------------------------------------------------------
class ModLog {
    constructor(file) { this.file = file; this.start = this.at = this.size(); this.rest = ''; this.report = null; }
    size() { try { return fs.statSync(this.file).size; } catch { return 0; } }
    /** New lines since the last call. A shorter file is a new start of the game. */
    lines() {
        const size = this.size();
        if (size < this.at) { this.at = 0; this.start = 0; this.rest = ''; }
        if (size === this.at) return [];
        const buf = Buffer.alloc(size - this.at), fd = fs.openSync(this.file, 'r');
        try { fs.readSync(fd, buf, 0, buf.length, this.at); } finally { fs.closeSync(fd); }
        this.at = size;
        const parts = (this.rest + buf.toString('utf8')).split(/\r?\n/);
        this.rest = parts.pop();
        for (const l of parts) {
            const m = /Perf \[self-report\].*?main thread: ([\d.]+) ms per frame = ([\d.]+) %/.exec(l);
            if (m) this.report = { ms: Number(m[1]), pct: Number(m[2]), from: 'log line' };
        }
        return parts;
    }
    static bad(line) { return /\[(ERROR|CRITICAL|FATAL)\]|!!!/.test(line); }
    copyTo(file) { try { fs.writeFileSync(file, fs.readFileSync(this.file).subarray(this.start)); } catch { /* no log */ } }
}

// ---- the run ----------------------------------------------------------------------------------------------------------------------------
class Stop extends Error { constructor(code, text) { super(text); this.code = code; } }

const runPs = (file, args, log) => {
    const ps = process.env.SRM_SOAK_PS_STUB ? [process.execPath, [process.env.SRM_SOAK_PS_STUB, path.basename(file), ...args]]
        : ['powershell.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', file, ...args]];
    let text, code = 0;
    try { text = execFileSync(...ps, { encoding: 'utf8', maxBuffer: 1 << 26, windowsHide: true }); }
    catch (e) { text = String(e.stdout || '') + String(e.stderr || ''); code = e.status ?? 1; }
    for (const l of text.split(/\r?\n/).filter(Boolean)) log('  ' + l.slice(0, 220));
    return code;
};

export async function main(argv) {
    if (!argv.length || argv[0] === '--help') { console.log(USAGE); return argv.length ? 0 : 1; }
    let o;
    try { o = parseArgs(argv); } catch (e) { console.error(`soak: ${e.message}`); return 1; }
    const wall0 = Date.now();
    let plan = null;
    if (!o.attach) {
        try { plan = planCopy(o); } catch (e) { console.error(`soak: ${e.message}`); return 1; }
        console.log(`soak: "${o.save}" (${(plan.bytes / 1048576).toFixed(0)} MB) -> "${plan.name}"${plan.exists ? ' (that copy is there already)' : ''}`);
    }
    if (o.dry) {
        const m = parseMonth(o.through || o.until);
        console.log(`soak: runs ${o.through ? 'through' : 'until'} ${m.year ?? 'the next'} ${MONTHS[m.month - 1]}${o.skip ? `, jumps over months ${o.skip}` : ''}, speed ${o.speed}, one sample per ${o.every} game hour(s)`);
        for (const n of [1, 5, 6, 12]) { const e = estimate(n, o.speed); console.log(`  ${n} game month(s): ${e.from} to ${e.to} min`); }
        console.log('  for a city of 200,000 to 250,000 people, the game in front (about four times as long when it is not); the start and the load add about 3 min');
        console.log(`  Cities2 ${gamePid() ? 'IS RUNNING' : 'is closed'}`);
        return 0;
    }
    const stamp = new Date().toISOString().replace(/[-:]/g, '').replace('T', '-').slice(0, 13);
    const out = path.resolve(o.out || path.join(os.tmpdir(), 'ski-soak', `${plan?.name ?? 'attach'}-${stamp}`));
    fs.mkdirSync(out, { recursive: true });
    const f = (n) => path.join(out, n);
    const log = (t) => { console.log(t); fs.appendFileSync(f('soak.log'), `${new Date().toISOString()} ${t}\n`); };
    log(`soak: output in ${out}`);

    const samples = [], errors = new Map(), notes = [];
    if (o.attach && fs.existsSync(f('samples.jsonl'))) {
        for (const l of fs.readFileSync(f('samples.jsonl'), 'utf8').split('\n').filter(Boolean)) samples.push(JSON.parse(l));
        notes.push(`Continues an earlier run with ${samples.length} samples.`);
    }
    const info = { save: o.save ?? '(attached)', outcome: '', area: '', speedFixes: 0, focusLost: 0, notes, errors: [] };
    const started = new Date();
    let page = null, pid = null, code = 1, first = null, wallRun = null, game = '';
    const modLog = new ModLog(path.join(gameData(), 'Logs', 'SkiResortMod.Mod.log'));

    const addError = (ours, text) => {
        const k = text.replace(/^\[[^\]]*\]\s*/, '').replace(/\d+/g, '#').slice(0, 200), e = errors.get(k);
        if (e) { e.count++; return false; }
        errors.set(k, { ours, text: text.slice(0, 400), game, count: 1 });
        log(`  ${ours ? '!!! OUR MOD' : 'error (not ours)'}: ${text.slice(0, 300)}`);
        return true;
    };
    const gone = async () => {
        let e = null;
        for (let i = 0; i < 15 && !e; i++) { e = lastExit({ pid, since: new Date(started.getTime() - 1000) }); if (!e) await sleep(1000); }
        return new Stop(3, `the game ended at ${game || 'the start'}: ${exitLine(e)}`);
    };
    /** Runs a page call, reconnecting through a stall. Only a dead process or a long silence ends it. */
    const call = async (what) => {
        const t0 = Date.now();
        for (let thrown = 0; ;) {
            try {
                if (!page || page.closed) { page?.close(); page = await connect({ retries: 0 }); await page.ensure(path.join(here, 'helpers.js')); }
                return await what(page);
            } catch (e) {
                if (pid && !pidAlive(pid)) throw await gone();
                if (Date.now() - t0 > HUNG_S * 1000) throw new Stop(4, `the game answers nothing for ${HUNG_S} s but its process (pid ${pid}) lives: a hang. Last: ${e.message}`);
                // The page answered with an error of its own: no stall, so a few tries are enough.
                if (!(e instanceof PortError) && !/timed out|no result within|page reloaded/.test(e.message) && ++thrown >= 3) throw new Stop(1, `the page call failed: ${e.message}`);
                page?.close(); page = null;
                await sleep(1000);
            }
        }
    };
    const op = async (r) => {
        const a = await call((p) => p.op(r, 30000));
        if (a?.ok === false && /unknown op/.test(a.error)) throw new Stop(1, `the bridge does not know the op '${r.op}'`);
        return a;
    };
    /** Popups away, the window in front, the speed set. */
    const push = async () => {
        const c = await call((p) => p.js('(async () => ({ r: await __dclearPopups(), p: __lastPopups }))()', 120000));
        for (const x of c.p || []) log(`  popup closed: [${x.button}] ${x.text.slice(0, 120)}`);
        const s = await op({ op: 'status' });
        if (!s.focused && !o['no-refocus']) log('  ' + focusGame());
        return op({ op: 'sim', speed: o.speed });
    };
    const checkErrors = async (serial, last) => {
        let ours = null;
        if (serial > last) {
            const e = await op({ op: 'errors' });
            for (const x of (e.errors || []).filter((r) => r.serial > last)) {
                const mine = x.log === 'SkiResortMod' || x.log === 'SkiResortMod.Mod' || /SkiResortMod\./.test(`${x.stack} ${x.message}`);
                const text = `${x.log ?? 'Unity'}: ${String(x.message).split('\n')[0]}${x.stack ? ` | ${x.stack}` : ''}`;
                addError(mine, text);
                if (mine) ours ??= text;
            }
        }
        for (const l of modLog.lines()) if (ModLog.bad(l)) { addError(true, l); ours ??= l; }
        if (ours && !o['keep-going']) throw new Stop(5, `an error of our mod at ${game}: ${ours.slice(0, 300)}`);
    };
    const writeStatus = (s) => fs.writeFileSync(f('status.json'), JSON.stringify(s, null, 1));

    try {
        pid = gamePid();
        if (!o.attach) {
            if (pid && !o['use-running']) throw new Stop(1, `Cities2 is running (pid ${pid}). Close it first (br.mjs quit), or pass --use-running when that game is yours`);
            if (pid && !plan.exists) throw new Stop(1, 'the copy is not made yet and the running game would not list it: close the game first');
            if (!pid) {
                makeCopy(plan);
                log(`soak: copy ready, sha256 ${plan.hash.slice(0, 16)}`);
                const a = ['-Label', 'soak'];
                if (o.playset) a.push('-Playset', o.playset);
                const r = runPs(path.join(here, '..', 'start-game.ps1'), a, log);
                if (r !== 0) throw new Stop(1, `start-game.ps1 ended with ${r}`);
                if (!o.playset) { const w = runPs(path.join(here, 'wait-ready.ps1'), [], log); if (w !== 0) throw new Stop(1, `wait-ready.ps1 ended with ${w}`); }
                pid = gamePid();
            }
            const r = runPs(path.join(here, 'load-save.ps1'), ['-Name', plan.name], log);
            if (r !== 0) throw new Stop(1, `load-save.ps1 ended with ${r}. "no save" means the game does not list the copy: a byte-identical twin of a listed save was hidden once (ref/saves.md)`);
        }
        if (!pid) throw new Stop(2, 'the game is not running');
        if (o.procdump) {
            const exe = path.resolve(here, '..', '..', '..', 'tools', 'procdump', 'procdump64.exe');   // beside the main checkout, not tracked
            if (fs.existsSync(exe)) { spawn(exe, ['-accepteula', '-mp', '-e', String(pid), out], { detached: true, stdio: 'ignore', windowsHide: true }).unref(); log('  procdump watches the game'); }
            else log(`  no ${exe}: no crash dump`);
        }
        const s0 = await op({ op: 'status' });
        if (s0.gameMode !== 'Game' || !s0.time) throw new Stop(1, `no city is open (mode ${s0.gameMode})`);
        info.bridge = s0.bridgeBuild;
        const auto = await op({ op: 'autosave', on: false });
        if (auto.ok === false || auto.enabled !== false) throw new Stop(1, `autosave could not be turned off: ${auto.error ?? 'it still reads on'}`);
        first = gameDate(s0.time.dateTime);
        let end;
        try { end = endHours(first, o); } catch (e) { throw new Stop(1, e.message); }
        const est = estimate(monthsToRun(first.hours, end, o), o.speed);
        log(`soak: ${first.text} to ${dateOfHours(end).text}, estimate ${est.from} to ${est.to} min`);
        modLog.lines();   // what the load wrote is not the run's
        const load = await op({ op: 'errors' });
        let serial = load.serial ?? s0.errorSerial ?? 0;
        // The page lists the riders and the closing reasons of the lifts for the SHOWN area only, and no area is shown before the hub was open once.
        const look = await call((p) => p.js(sampleExpression(SETTLE_MS), 60000));
        const big = (look.values.resorts || []).filter((x) => x.kind === 0).sort((a, b) => b.runs - a.runs)[0];
        if (!big) throw new Stop(1, 'the hub lists no ski area: is the mod loaded? (deploy-check.ps1)');
        if (id(look.values.liftRiders?.sign) !== id(big.sign)) {
            await call((p) => p.js(`(__trig("skiResort.selectResort", { index: ${big.sign.index}, version: ${big.sign.version} }), "ok")`));
            log(`  area shown: ${big.name}`);
        }
        await op({ op: 'perf', action: 'start', label: 'soak' });
        let prevMod = await op({ op: 'perf', action: 'mod' });
        if (prevMod.ok === false) { log(`  the mod's meter: ${prevMod.error}; its cost comes from its log line every 5 min`); prevMod = null; }

        let nextHour = first.hours, frame = s0.sim.frameIndex, moved = Date.now(), fixedAt = 0, focusAt = 0, wasFocused = true, unfocused = false;
        let runMonths = 0;
        wallRun = Date.now();
        await push();
        for (;;) {
            const s = await op({ op: 'status' });
            if (!s.time) throw new Stop(4, `the city is gone (mode ${s.gameMode})`);
            const d = gameDate(s.time.dateTime);
            game = d.text;
            await checkErrors(s.errorSerial, serial);
            serial = Math.max(serial, s.errorSerial);

            if (s.sim.frameIndex !== frame) { runMonths += (s.sim.frameIndex - frame) / FRAMES_PER_MONTH; frame = s.sim.frameIndex; moved = Date.now(); }
            const still = (Date.now() - moved) / 1000;
            if (still > o.stall) throw new Stop(4, `the simulation stands still at ${game} for ${Math.round(still)} s (speed ${s.sim.speed}); popups were closed and the speed set again`);
            if (s.sim.speed !== o.speed || still > 3 * POLL_MS / 1000) {
                if (Date.now() - fixedAt > 2 * POLL_MS) {
                    fixedAt = Date.now(); info.speedFixes++;
                    log(`  ${game}: speed ${s.sim.speed}, standing for ${Math.round(still)} s: closing popups, speed ${o.speed}`);
                    await push();
                }
            }
            if (!s.focused && wasFocused) { info.focusLost++; unfocused = true; }
            wasFocused = s.focused;
            if (!s.focused && !o['no-refocus'] && Date.now() - focusAt > 300000) { focusAt = Date.now(); log('  ' + focusGame()); }

            if (d.hours >= nextHour || d.hours >= end) {
                const raw = await call((p) => p.js(sampleExpression(SETTLE_MS), 60000));
                const x = toSample(raw, { prevMod, selfReport: () => modLog.report });
                if (raw.ops.mod?.ok !== false) prevMod = raw.ops.mod;
                const wallS = Math.round((Date.now() - wall0) / 1000);
                const rec = { row: { n: samples.length + 1, wall_s: wallS, ...x.row }, detail: x.detail };
                if (!fs.existsSync(f('samples.csv'))) fs.writeFileSync(f('samples.csv'), csvHead(rec.row) + '\n');
                fs.appendFileSync(f('samples.csv'), csvRow(rec.row) + '\n');
                fs.appendFileSync(f('samples.jsonl'), JSON.stringify(rec) + '\n');
                samples.push(rec);
                info.area = x.areaName; info.build = x.detail.build ?? info.build;
                nextHour = d.hours + o.every;
                const perMonth = runMonths > 0.02 ? (Date.now() - wallRun) / 60000 / runMonths : null;
                const left = perMonth ? Math.round(perMonth * monthsToRun(d.hours, end, o)) : null;
                writeStatus({ game, n: samples.length, end: dateOfHours(end).text, minutesLeft: left, row: rec.row });
                const r = rec.row;
                if (samples.length === 1 || samples.length % 6 === 0) {
                    log(`${r.date} | ${r.temp_c} C, snow ${r.snow_cm} cm | trails ${r.trails_open}/${r.trails_patchy}/${r.trails_closed} | lifts ${r.lifts_open} of ${r.lifts_open + r.lifts_closed} | lodges ${r.lodges_open} | ` +
                        `staff ${r.staff} | ${r.area} ${r.season_hint} | ${r.frame_ms} ms, mod ${r.mod_ms} ms | ${left == null ? '' : `${left} min left`}`);
                }
                for (const e of x.detail.opErrors) if (samples.length === 1) log(`  op without an answer: ${e}`);
            }
            if (d.hours >= end) { code = 0; info.outcome = `Reached ${d.text}.`; break; }
            if (o.skipFrom && d.month >= o.skipFrom && d.month <= o.skipTo) {
                const to = Math.min(end, (d.year * 12 + o.skipTo) * 24);
                await op({ op: 'sim', speed: 0 });
                for (let left = (to - d.hours) * 60 - d.minute + 1; left > 0; left -= 8000) await op({ op: 'time', minutes: Math.min(left, 8000) });   // 8,000: the game's own sum overflows past 8,191
                const t = await op({ op: 'status' });
                log(`  jumped from ${game} to ${gameDate(t.time.dateTime).text}`);
                notes.push(`Jumped from ${game} to ${gameDate(t.time.dateTime).text}: no simulated time in between.`);
                frame = t.sim.frameIndex; nextHour = 0;
                await push();
                continue;
            }
            if (Date.now() - wall0 > o['max-hours'] * 3600000) throw new Stop(6, `--max-hours ${o['max-hours']} is over at ${game}`);
            await sleep(POLL_MS);
        }
        if (unfocused) notes.push('The game was not in front for part of the run: it then simulates at about a quarter of the speed.');
        if (runMonths > 0) info.minPerMonth = (Date.now() - wallRun) / 60000 / runMonths;
    } catch (e) {
        code = e instanceof Stop ? e.code : 1;
        info.outcome = `STOPPED: ${e.message}`;
        if (!(e instanceof Stop)) log(String(e.stack));
    }
    log(`soak: ${info.outcome}`);
    if (code !== 3 && code !== 2 && pid && pidAlive(pid) && page) {
        try { await page.op({ op: 'sim', speed: 0 }, 10000); } catch { log('  could not pause the game'); }
        if (o.quit && code !== 4) {
            try {
                log('  ' + await page.js('__dexit()', 60000));
                for (let i = 0; i < 180 && pidAlive(pid); i++) await sleep(1000);
                log('  ' + (pidAlive(pid) ? 'the game still runs after 180 s' : exitLine(lastExit({ pid, since: started }))));
            } catch (e) { log(`  quit: ${e.message}`); }
        }
    }
    page?.close();
    if (plan) {
        const same = sha(plan.source) === plan.hash;
        notes.push(`The save "${o.save}" ${same ? 'is unchanged (same sha256 before and after)' : '**CHANGED during the run**'}. The run used the copy "${plan.name}".`);
        if (!same) log('!!! the source save changed during the run');
    }
    modLog.copyTo(f('SkiResortMod.Mod.log'));
    info.wallMin = (Date.now() - wall0) / 60000;
    info.errors = [...errors.values()];
    fs.writeFileSync(f('summary.md'), summary(samples, info));
    log(`soak: ${samples.length} samples, ${info.errors.length} kind(s) of error, summary in ${f('summary.md')}`);
    return code;
}

if (process.argv[1] && path.resolve(process.argv[1]) === fileURLToPath(import.meta.url)) process.exitCode = await main(process.argv.slice(2));
