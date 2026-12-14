// In-game winter soak (docs/research/1.1/PLAN-1.1.md, gate G-B): one climate, one month, from a freshly loaded save. Records the
// snowmaking bill, the open run-hours and the persisted census, and appends one row to <out dir>/gb-soak.md.
//   node tools/testbridge/soak.mjs <label> <out dir> --climate <climate prefab> [--months 1] [--speed 8] [--every 5] [--hour 12]
// The date override freezes ONE instant of the climate curve for the whole leg (date x daysPerYear: the fraction of a month is the time
// of day). --hour picks that time of day; the default 12 keeps the dates comparable with earlier runs. Every run also records a night
// probe per season (NIGHT_HOUR), so a leg that never freezes while its nights do is visible.
// Needs a running game with the test bridge and the mod, a loaded city, autosave off. The city's climate and money change: it is a
// throwaway run and this never saves. Load the save again before the next climate (snow carries over otherwise).
import { execFileSync } from 'node:child_process';
import { writeFileSync, appendFileSync, existsSync, mkdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { lastExit, exitLine } from './game-exit.mjs';
import { focusGame } from './focus-game.mjs';

// R15: if the game process ends during the run (a throw below, a dead port), the last line says how: Steam's exit code.
const exitBefore = lastExit();
process.on('exit', () => {
    const after = lastExit();
    if (after && (!exitBefore || after.pid !== exitBefore.pid || after.time !== exitBefore.time)) console.error(exitLine(after));
});

const [label, outDir, ...rest] = process.argv.slice(2);
const opt = {};
for (let i = 0; i < rest.length; i += 2) opt[rest[i].replace(/^--/, '')] = rest[i + 1];
if (!label || !outDir || !opt.climate) {
    console.error('usage: node soak.mjs <label> <out dir> --climate <prefab> [--months 1] [--speed 8] [--every 5] [--hour 12]');
    process.exit(2);
}
const months = Number(opt.months || 1);
const speed = Number(opt.speed || 8);
const everyMs = Number(opt.every || 5) * 1000;
const hour = Number(opt.hour ?? 12);
const NIGHT_HOUR = 3;                        // night probe, one per season (mid-month of months 1, 4, 7, 10)
const dateAt = (month, h) => Math.round((month + h / 24) / 12 * 10000) / 10000;
const call = join(dirname(fileURLToPath(import.meta.url)), 'bridge-call.mjs');
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

function op(request) {
    const b64 = Buffer.from(JSON.stringify(request)).toString('base64');
    const reply = JSON.parse(execFileSync(process.execPath, [call, '--op', b64, '--timeout', '300'], { maxBuffer: 256 * 1024 * 1024 }).toString());
    if (!reply.ok) throw new Error(`${request.op}: ${reply.error}`);
    return reply;
}

// Page script (helpers.js must be in the page: load-save.ps1 injects it).
const page = (code) => execFileSync(process.execPath, [call, '--js', Buffer.from(code).toString('base64'), '--timeout', '120']).toString();

console.log(focusGame());   // the game in front: unfocused, 8x runs at about a quarter of the speed

// The runSnow rows refresh only while the hub panel is open.
page('(engine.trigger("skiResort.setHubOpen", true), 1)');   // --js takes one expression

// The coldest of twelve mid-month dates, read with the sim running so the climate updates.
op({ op: 'sim', speed: 0 });
op({ op: 'climate', prefab: opt.climate });
op({ op: 'sim', speed: 1 });
const probe = async (date) => {
    op({ op: 'climate', date });
    await sleep(1500);
    return { date, temperature: op({ op: 'climate' }).temperature.value };
};
const probes = [];
for (let k = 0; k < 12; k++) probes.push(await probe(dateAt(k, hour)));
const nightProbes = [];
for (const k of [0, 3, 6, 9]) nightProbes.push(await probe(dateAt(k, NIGHT_HOUR)));
const coldest = probes.reduce((a, b) => (b.temperature < a.temperature ? b : a));
op({ op: 'climate', date: coldest.date });
op({ op: 'sim', speed });

const read = () => ({
    upkeep: op({ op: 'upkeep' }),
    runs: op({ op: 'runSnow', step: 16, limit: 500 }).runs,
    temperature: op({ op: 'climate' }).temperature.value,
});

let prev = read();
const startFrame = prev.upkeep.frame;
const startDebited = prev.upkeep.debited;
const startRuns = prev.runs;
const monthFrames = prev.upkeep.monthFrames;
const hourFrames = monthFrames / 24;          // one in-game day is one month
const bill = { snowmaking: 0, grooming: 0, lights: 0 };
const open = new Map();                       // run entity -> { name, kind, hours, patchyHours }
const samples = [];
let stalledSince = null;
const wallStart = Date.now();

while (prev.upkeep.frame - startFrame < monthFrames * months) {
    await sleep(everyMs);
    const now = read();
    const frames = now.upkeep.frame - prev.upkeep.frame;
    if (frames <= 0) {
        stalledSince ??= Date.now();
        if (Date.now() - stalledSince > 90000) throw new Error('the sim has not advanced for 90 s (a dialog or milestone panel?)');
        page('__dclearPopups()');          // an unlock or milestone panel forces a pause
        op({ op: 'sim', speed });
        continue;
    }
    stalledSince = null;
    // Trapezoid between two samples: the monthly rates for the bill, the open state for the hours.
    for (const [key, field] of [['snowmaking', 'Snowmaking'], ['grooming', 'Grooming'], ['lights', 'Lights']]) {
        const a = prev.upkeep.runs[field] + prev.upkeep.tracks[field];
        const b = now.upkeep.runs[field] + now.upkeep.tracks[field];
        bill[key] += (a + b) / 2 * frames / monthFrames;
    }
    const before = new Map(prev.runs.map((r) => [r.entity, r]));
    for (const r of now.runs) {
        const p = before.get(r.entity) || r;
        const row = open.get(r.entity) || { name: r.name, kind: r.kind, hours: 0, patchyHours: 0 };
        row.hours += ((r.openState >= 1) + (p.openState >= 1)) / 2 * frames / hourFrames;
        row.patchyHours += ((r.openState === 1) + (p.openState === 1)) / 2 * frames / hourFrames;
        open.set(r.entity, row);
    }
    samples.push({ frame: now.upkeep.frame - startFrame, temperature: now.temperature, rate: now.upkeep.monthlyRate,
        snowmakingRate: now.upkeep.runs.Snowmaking + now.upkeep.tracks.Snowmaking,
        openRuns: now.runs.filter((r) => r.openState >= 1).length, idle: now.upkeep.idle });
    prev = now;
}
op({ op: 'sim', speed: 0 });

const end = read();
const census = op({ op: 'loadcheck', action: 'census' }).census;
const frames = end.upkeep.frame - startFrame;
const openRunHours = [...open.values()].reduce((s, r) => s + r.hours, 0);
const round = (v) => Math.round(v * 10) / 10;
const result = {
    label, climate: opt.climate, date: coldest.date, hour, probes, nightProbes, speed,
    frames, monthFrames, inGameHours: round(frames / hourFrames),
    simFramesPerSecond: round(frames / ((Date.now() - wallStart) / 1000)),
    bill, debited: end.upkeep.debited - startDebited,
    runs: end.runs.length, openRunHours: round(openRunHours),
    openByRun: [...open.entries()].map(([entity, r]) => ({ entity, ...r, hours: round(r.hours), patchyHours: round(r.patchyHours) })),
    startRuns, endRuns: end.runs, census, errors: op({ op: 'errors' }), samples,
};

mkdirSync(outDir, { recursive: true });
const name = `${label}-${opt.climate.replace(/[^A-Za-z0-9]+/g, '-')}`;
writeFileSync(join(outDir, `gb-soak-${name}.json`), JSON.stringify(result, null, 1));

const table = join(outDir, 'gb-soak.md');
if (!existsSync(table)) {
    writeFileSync(table, '# G-B soak: one winter month per climate, from a fresh load\n\n'
        + 'Bills are in city money over the measured stretch. Open run-hours = in-game hours each run was open or patchy, summed.\n\n'
        + '| save | climate | date | temp min/max C | hours | snowmaking | grooming | lights | debited | runs | open run-hours | end depth cm (median) |\n'
        + '|---|---|---|---|---|---|---|---|---|---|---|---|\n');
}
const temps = samples.map((s) => s.temperature);
const depths = end.runs.map((r) => r.depthCm).sort((a, b) => a - b);
appendFileSync(table, `| ${label} | ${opt.climate} | ${coldest.date} | ${round(Math.min(...temps))} / ${round(Math.max(...temps))} | ${result.inGameHours} `
    + `| ${Math.round(bill.snowmaking)} | ${Math.round(bill.grooming)} | ${Math.round(bill.lights)} | ${result.debited} | ${result.runs} `
    + `| ${result.openRunHours} | ${depths[Math.floor(depths.length / 2)] ?? ''} |\n`);
console.log(`soak ${name}: ${result.inGameHours} h at ${result.simFramesPerSecond} sim fps, snowmaking ${Math.round(bill.snowmaking)}, `
    + `debited ${result.debited}, open run-hours ${result.openRunHours}`);
