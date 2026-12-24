#!/usr/bin/env node
// trip-compare.mjs: the trips of the mod's guests in two builds of the same city. Do more of them arrive, and do they cost the city traffic?
//   node tools/testbridge/trip-compare.mjs --a <file ...> --b <file ...> [--pick-a 1,3] [--pick-b 2] [--list] [--json]
// A file is a reading of op "market" (sheets/price-days.json writes them) or a SkiResortMod.Mod.log, in any mix. `ref:tappan` and `ref:corwen`
// are the days before the trip changes (fixtures/trip-days.json). A log fills in the days of the readings given with it. Without a reading,
// every whole day in the log counts: --list shows them, --pick takes some. Several days of one build are added up. No game, writes nothing.
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
export const CLASSES = ['walk', 'car', 'noCar'], CLASS_WORDS = { walk: 'on foot', car: 'has a car', noCar: 'no car' };
export const BANDS = ['0-1', '1-3', '3-5', '5-7', '7+'];
const KM = { walk: [0.5, 0.9], car: [1, 2, 4], noCar: [1, 2, 4] };   // the distances of the expected trip hours (nobody walks past 0.9 km)
const LOG_CLASS = { walkers: 'walk', 'car class': 'car', 'no car': 'noCar' }, TEXT_CLASS = { walk: 'walk', car: 'car', 'no car': 'noCar' };
const sum = (list) => list.reduce((s, v) => s + (v || 0), 0);
const known = (v) => typeof v === 'number' && Number.isFinite(v);
const add = (a, b) => (known(a) || known(b) ? (a || 0) + (b || 0) : null);
const byClass = (of) => Object.fromEntries(CLASSES.map((c) => [c, of(c)]));

/** One whole day (a month of the save) of one city. A number that a file does not have is null. hours = sums, so that days add up. */
const emptyDay = (source, month) => ({
    source, month, sent: null, arrived: null, sentBy: byClass(() => null), arrivedBy: byClass(() => null), hoursBy: byClass(() => null),
    sentKm: null, arrivedKm: null, gone: null, retargeted: null, expired: null, parkingFull: null, leftCar: null, drove: null, byTransit: null,
    stopWaitHours: null, expected: null, traffic: null, population: null,
});

// ---- op market ----

/** The month before a reading's time. In a save with one day per month, that is the day before. */
export function monthBefore(time) {
    const year = Number(String(time.dateTime).slice(0, 4)), month = Math.min(11, Math.floor(time.normalizedDate * 12));
    return month === 0 ? `${year - 1}-12` : `${year}-${String(month).padStart(2, '0')}`;
}
/** The mod's own text of a day: mean trip hours and the way the guests came. */
function readText(day, lines) {
    const text = lines.join('\n');
    for (const m of text.matchAll(/(walk|no car|car) claim to leaving home ([\d.]+), leaving to arrival ([\d.]+) \((\d+);/g))
        day.hoursBy[TEXT_CLASS[m[1]]] = add(day.hoursBy[TEXT_CLASS[m[1]]], (Number(m[2]) + Number(m[3])) * Number(m[4]));
    const modes = /modes seen at arrival: ([^;]*)/.exec(text);
    if (modes) {
        const count = (word) => sum([...modes[1].matchAll(new RegExp(`${word} (\\d+)`, 'g'))].map((m) => Number(m[1])));
        day.drove = add(day.drove, count('by car'));
        day.byTransit = add(day.byTransit, count('public transport'));
    }
}
/** The day that a reading closes, null when nobody was sent in it (a reading at the start of a run), and the traffic at that time. */
export function readMarket(j, source) {
    const day = emptyDay(source, monthBefore(j.time)), traffic = j.city?.traffic ?? null;
    for (const area of j.areas ?? []) {
        const last = area.skiDays?.lastMonth;
        if (!last) {   // a build or a bridge without the ski-day part: the hub's number
            day.arrived = add(day.arrived, area.hub?.SkiDaysLastMonth);
            continue;
        }
        day.sent = add(day.sent, last.sent.all);
        day.arrived = add(day.arrived, last.arrived.all);
        for (const c of CLASSES) {
            day.sentBy[c] = add(day.sentBy[c], last.sent.byClass[c]);
            day.arrivedBy[c] = add(day.arrivedBy[c], last.arrived.byClass[c]);
        }
        for (const [key, value] of [['sentKm', last.byKm?.sent], ['arrivedKm', last.byKm?.arrived]])
            if (value) day[key] = value.map((n, i) => n + (day[key]?.[i] ?? 0));
        for (const key of ['gone', 'retargeted', 'expired']) day[key] = add(day[key], last.notArrived?.[key]?.all);
        day.parkingFull = add(day.parkingFull, last.decisions?.parkingFull);
        day.leftCar = add(day.leftCar, last.decisions?.sentWithoutTheirCar);
        readText(day, last.text ?? []);
        // What the mod expects a trip to take. The area that sent most stands for the city.
        const trips = area.skiDays.trips;
        if (trips && (!day.expected || last.sent.all > day.expected.sent))
            day.expected = { sent: last.sent.all, ...byClass((c) => KM[c].map((km) => expectedHours(trips[c], km))) };
    }
    if (day.sent === null && j.watch?.residents) {
        const parts = [j.watch.residents, j.watch.tourists].filter(Boolean), of = (k) => sum(parts.map((p) => p.byDistance?.[k]));
        day.sent = sum(parts.map((p) => p.sent));
        day.sentKm = [of('0-1'), of('1-3'), of('3-7'), null, of('>7')];   // 3 to 7 km in one number
    }
    day.traffic = traffic;
    day.population = j.city?.population ?? null;
    return { day: day.sent ? day : null, traffic, time: j.time.dateTime };
}
export function expectedHours(trip, km) {
    if (!trip) return null;
    const hours = known(trip.rideKmPerHour) ? trip.fixedHours + (km * 1.3) / trip.rideKmPerHour : (km * 1.3) / trip.kmPerHour;
    return known(hours) ? hours : null;
}

// ---- Mod.log ----

const DAY = /SkiDays \[day\] (\d{4}-\d\d) ski area \S+ '.*?': (?:.*?; )?pool .*?; sent (\d+) \(walk (\d+), car (\d+), no car (\d+);.*?\); arrived (\d+) .*?\(gone (\d+), retargeted (\d+), expired (\d+)\)/;
const TRIPS = /SkiDays \[trips\] (\d{4}-\d\d), all ski areas/;
const CELL = /(walkers|car class|no car) by (foot|car|transit|bike|taxi|[a-z/ ]+?) (\d+)(?: \(held a car \d+\))?: ([\d.]+) \/ ([\d.]+) \/ ([\d.]+) \/ ([\d.]+) h, waits ([\d.]+) h/g;
/** Every whole day with guests in a log. A month cut by a load ("since load", "until the load") does not match. */
export function readLog(text, source) {
    const days = [];
    let open = null;
    for (const line of text.split(/\r?\n/)) {
        const d = DAY.exec(line);
        if (d && Number(d[2]) > 0) {
            if (!open || open.month !== d[1]) open = emptyDay(source, d[1]);
            const n = d.slice(2).map(Number), left = /sent without their car (\d+)/.exec(line), full = /car decisions refused \(lots in reach full\) (\d+)/.exec(line);
            open.sent = add(open.sent, n[0]);
            CLASSES.forEach((c, i) => { open.sentBy[c] = add(open.sentBy[c], n[1 + i]); });
            open.arrived = add(open.arrived, n[4]);
            ['gone', 'retargeted', 'expired'].forEach((k, i) => { open[k] = add(open[k], n[5 + i]); });
            open.parkingFull = add(open.parkingFull, full ? Number(full[1]) : null);
            open.leftCar = add(open.leftCar, left ? Number(left[1]) : null);
            if (!days.includes(open)) days.push(open);
        } else if (open && TRIPS.exec(line)?.[1] === open.month) {
            for (const c of CLASSES) { open.arrivedBy[c] = 0; open.hoursBy[c] = 0; }
            open.drove = 0; open.byTransit = 0; open.stopWaitHours = 0;
            for (const m of line.matchAll(CELL)) {
                const c = LOG_CLASS[m[1]], n = Number(m[3]), h = m.slice(4, 8).map(Number);
                open.arrivedBy[c] += n;
                open.hoursBy[c] += n * sum(h);
                if (m[2] === 'car') open.drove += n;
                if (m[2] === 'transit') { open.byTransit += n; open.stopWaitHours += n * Number(m[8]); }
            }
            open = null;
        }
    }
    return days;
}

// ---- One build ----

/** Fills the unknown numbers of a reading's day from the same day of a log. */
export function fill(day, from) {
    for (const [k, v] of Object.entries(from)) {
        if (k === 'source') continue;
        if (day[k] === null) day[k] = v;
        else if (k.endsWith('By')) for (const c of CLASSES) day[k][c] ??= v[c];
    }
    day.source += ' + ' + from.source;
}
export function load(files, pick) {
    const read = [], logged = [], starts = [];
    for (const file of files) {
        if (file.startsWith('ref:')) {
            const refs = JSON.parse(fs.readFileSync(path.join(here, 'fixtures', 'trip-days.json'), 'utf8')), day = refs[file.slice(4)];
            if (!day) throw new Error(`no such reference day: ${file} (there are ${Object.keys(refs).map((k) => 'ref:' + k).join(', ')})`);
            read.push({ ...emptyDay(file, day.month), ...day, source: file });
            continue;
        }
        const text = fs.readFileSync(file, 'utf8'), name = path.basename(file);
        if (/^\s*\{/.test(text)) {
            const m = readMarket(JSON.parse(text), name);
            if (m.day) read.push(m.day);
            else if (m.traffic) starts.push(m.traffic);
        } else {
            logged.push(...readLog(text, name));
        }
    }
    for (const day of read) {
        const same = logged.find((l) => l.month === day.month && l.sent === day.sent && l.arrived === day.arrived);
        if (same) fill(day, same);
    }
    const all = read.length ? read : logged;
    return { all, days: pick ? pick.map((n) => all[n - 1]).filter(Boolean) : all, start: starts[0] ?? null };
}
const meanTraffic = (list) => {
    const t = list.filter(Boolean);
    const part = (key) => Object.fromEntries(['speedPct', 'jammedPct', 'volume', 'viewPct'].map((k) => [k, t.length && t.every((x) => known(x[key]?.[k])) ? sum(t.map((x) => x[key][k])) / t.length : null]));
    return t.length ? { city: part('city'), nearLodges: part('nearLodges') } : null;
};
/** All days of a build in one. A number that one of the days does not have is unknown for the sum. */
export function total({ days, start }) {
    const all = (of) => (days.length && days.every((d) => known(of(d))) ? sum(days.map(of)) : null);
    const km = (key) => (days.length && days.every((d) => d[key]) ? BANDS.map((_, i) => all((d) => d[key][i])) : null);
    const out = { days: days.length, sentKm: km('sentKm'), arrivedKm: km('arrivedKm') };
    for (const key of ['sentBy', 'arrivedBy', 'hoursBy']) out[key] = byClass((c) => all((d) => d[key][c]));
    for (const key of ['sent', 'arrived', 'gone', 'retargeted', 'expired', 'parkingFull', 'leftCar', 'drove', 'byTransit', 'stopWaitHours']) out[key] = all((d) => d[key]);
    out.population = all((d) => d.population);
    out.expected = days.at(-1)?.expected ?? null;   // learned day by day: the last day knows most
    out.traffic = meanTraffic(days.map((d) => d.traffic));
    out.start = meanTraffic([start]);
    return out;
}

// ---- The comparison ----

const WORSE = 'WORSE', BETTER = 'better', NOISE = 'within chance';
/** Two shares: a verdict only past two standard errors and 3 points. */
export function shareVerdict(okA, allA, okB, allB) {
    if (![okA, allA, okB, allB].every(known) || !allA || !allB) return '';
    const a = okA / allA, b = okB / allB, pool = (okA + okB) / (allA + allB), error = Math.sqrt(pool * (1 - pool) * (1 / allA + 1 / allB));
    return Math.abs(b - a) < Math.max(0.03, 2 * error) ? NOISE : b < a ? WORSE : BETTER;
}
/** Two mean numbers: a verdict only past `rel` of A and `abs`, and with at least 30 guests on each side. */
const meanVerdict = (a, b, rel, abs, nA = 30, nB = 30, high = WORSE) =>
    !known(a) || !known(b) ? '' : nA < 30 || nB < 30 ? 'few guests' : Math.abs(b - a) < Math.max(abs, rel * Math.abs(a)) ? NOISE : b > a ? high : high === WORSE ? BETTER : WORSE;

export function compare(a, b) {
    const rows = [], num = (v, digits = 0) => (known(v) ? v.toFixed(digits) : '-');
    const row = (name, va, vb, verdict = '') => rows.push([name, va, vb, verdict]);
    const share = (name, okA, allA, okB, allB, judge = true) => {
        const said = (ok, all) => (known(ok) && all ? `${ok} of ${all} = ${((100 * ok) / all).toFixed(0)} %` : known(all) ? `- of ${all}` : '-');
        row(name, said(okA, allA), said(okB, allB), judge ? shareVerdict(okA, allA, okB, allB) : '');
    };
    const per = (v, n) => (known(v) && known(n) && n > 0 ? v / n : null);
    row('days added up', num(a.days), num(b.days));
    row('ARRIVED');
    share('all guests', a.arrived, a.sent, b.arrived, b.sent);
    for (const c of CLASSES) share('  ' + CLASS_WORDS[c], a.arrivedBy[c], a.sentBy[c], b.arrivedBy[c], b.sentBy[c]);
    // More guests without a car lower the share of all, although nobody travels worse: the same mix of guests on both sides
    const inMix = (x) => (CLASSES.every((c) => known(a.sentBy[c]) && (a.sentBy[c] === 0 || (x.sentBy[c] > 0 && known(x.arrivedBy[c]))))
        ? sum(CLASSES.map((c) => (a.sentBy[c] ? (a.sentBy[c] / a.sent) * (x.arrivedBy[c] / x.sentBy[c]) : 0))) : null);
    const mixA = inMix(a), mixB = inMix(b), pct = (v) => (known(v) ? `${(100 * v).toFixed(0)} %` : '-');
    row("  with A's mix of guests", pct(mixA), pct(mixB), known(mixA) && known(mixB) ? shareVerdict(mixA * a.sent, a.sent, mixB * b.sent, b.sent) : '');
    BANDS.forEach((band, i) => {
        if (a.sentKm?.[i] || b.sentKm?.[i]) share(`  ${band} km`, a.arrivedKm?.[i], a.sentKm?.[i], b.arrivedKm?.[i], b.sentKm?.[i]);
    });
    row('  gave up or changed plans', num(add(a.gone, a.retargeted)), num(add(b.gone, b.retargeted)));
    row('  still under way at closing', num(a.expired), num(b.expired));
    row('TRIP HOURS (guests who arrived)');
    for (const c of CLASSES) {
        const ha = per(a.hoursBy[c], a.arrivedBy[c]), hb = per(b.hoursBy[c], b.arrivedBy[c]);
        row('  ' + CLASS_WORDS[c], num(ha, 1), num(hb, 1), meanVerdict(ha, hb, 0.1, 0.5, a.arrivedBy[c], b.arrivedBy[c]));
    }
    const wa = per(a.stopWaitHours, a.byTransit), wb = per(b.stopWaitHours, b.byTransit);
    row('  of it waiting at stops (transit)', num(wa, 1), num(wb, 1), meanVerdict(wa, wb, 0.15, 0.3, a.byTransit, b.byTransit));
    if (a.expected || b.expected)
        for (const c of CLASSES) {
            const said = (x) => (x ? x[c].map((h) => num(h, 1)).join(' / ') : '-');
            row(`  expected ${CLASS_WORDS[c]}, ${KM[c].join(' / ')} km`, said(a.expected), said(b.expected));
        }
    row('LOAD ON THE CITY (per day)');
    const day = (x, v, digits = 0) => num(per(v, x.days), digits), one = (x, v) => (known(v) ? v / x.days : null);
    row('  guests sent', day(a, a.sent), day(b, b.sent));
    row('  guests sent who have a car', day(a, a.sentBy.car), day(b, b.sentBy.car), meanVerdict(one(a, a.sentBy.car), one(b, b.sentBy.car), 0.15, 20, 30, 30, 'MORE'));
    row('  arrived in a car', day(a, a.drove), day(b, b.drove), meanVerdict(one(a, a.drove), one(b, b.drove), 0.15, 10, 30, 30, 'MORE'));
    row('  left the car at home (lots full)', day(a, a.leftCar), day(b, b.leftCar));
    row('  turned down (lots full)', day(a, a.parkingFull), day(b, b.parkingFull));
    row('  arrived by transit', day(a, a.byTransit), day(b, b.byTransit));
    row('CITY TRAFFIC (100 % = no car ever slows down)');
    for (const [key, words] of [['city', 'whole city'], ['nearLodges', 'near the lodges']]) {
        const of = (x, k) => x?.[key]?.[k] ?? null;
        row(`  ${words}: speed %`, num(of(a.traffic, 'speedPct'), 1), num(of(b.traffic, 'speedPct'), 1), meanVerdict(of(a.traffic, 'speedPct'), of(b.traffic, 'speedPct'), 0, 1.5, 30, 30, BETTER));
        row(`  ${words}: driven in jams %`, num(of(a.traffic, 'jammedPct'), 1), num(of(b.traffic, 'jammedPct'), 1), meanVerdict(of(a.traffic, 'jammedPct'), of(b.traffic, 'jammedPct'), 0, 1.5));
        const vol = (x) => num(of(x.traffic, 'volume'));
        row(`  ${words}: volume`, vol(a), vol(b));
        const since = (x) => { const d = of(x.traffic, 'speedPct') - of(x.start, 'speedPct'); return known(of(x.traffic, 'speedPct')) && known(of(x.start, 'speedPct')) ? (d > 0 ? '+' : '') + d.toFixed(1) : '-'; };
        if (a.start || b.start) row(`  ${words}: speed since the start of the run`, since(a), since(b));
    }
    return rows;
}

// ---- Command line ----

export function parse(argv) {
    const o = { a: [], b: [] };
    let to = null;
    for (const arg of argv) {
        if (arg === '--a' || arg === '--b' || arg === '--pick-a' || arg === '--pick-b') to = arg.slice(2);
        else if (arg === '--list' || arg === '--json') o[arg.slice(2)] = true;
        else if (arg.startsWith('--') || !to) throw new Error(`unknown argument ${arg}`);
        else if (to.startsWith('pick')) o[to] = arg.split(',').map(Number);
        else o[to].push(arg);
    }
    if (!o.a.length || !(o.b.length || o.list || o.json)) throw new Error('use: trip-compare.mjs --a <file ...> --b <file ...> [--pick-a 1,3] [--pick-b 2] [--list] [--json]');
    return o;
}
function main() {
    const o = parse(process.argv.slice(2)), A = load(o.a, o['pick-a']), B = load(o.b, o['pick-b']);
    if (o.json) return console.log(JSON.stringify({ a: A.days, b: B.days }, null, 1));
    for (const [name, x] of [['A', A], ['B', B]])
        x.all.forEach((d, i) => { if (o.list || x.days.includes(d)) console.log(`${name} ${i + 1}: ${d.month}, sent ${d.sent}, arrived ${d.arrived ?? '-'} (${d.source})`); });
    if (o.list) return;
    if (!A.days.length || !B.days.length) throw new Error('no whole day with guests on one side');
    const rows = compare(total(A), total(B)), wide = [0, 1, 2].map((i) => Math.max(...rows.map((r) => (r[i] ?? '').length), 1));
    console.log(['', 'A', 'B'].map((h, i) => h.padEnd(wide[i])).join('  '));
    for (const r of rows) console.log(r.map((c, i) => (c ?? '').padEnd(wide[i] ?? 0)).join('  ').trimEnd());
    console.log('Hours of guests who arrived only. "expected" = what the mod has learned for a distance: it keeps no measured hours per distance.');
}
if (process.argv[1] && import.meta.url === pathToFileURL(path.resolve(process.argv[1])).href) {
    try { main(); } catch (e) { console.error('trip-compare: ' + e.message); process.exitCode = 1; }
}
