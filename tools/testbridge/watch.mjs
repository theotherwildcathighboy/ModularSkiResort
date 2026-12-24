// watch.mjs: `br.mjs watch` follows values of any ops by the game clock, one CSV row per look, and stops on a condition (ref/measuring.md,
// "Follow values over time"). The file is written row by row, so what was seen survives a crash of the game or of this process.
import fs from 'node:fs';
import { sleep } from './cdp.mjs';
import { gameDate, pick } from './run-lib.mjs';

/** Splits "transit line='Bus 3' x=1" at the spaces outside quotes; the quotes go. */
export const words = (text) => [...text.matchAll(/(?:[^\s'"]|'[^']*'|"[^"]*")+/g)].map((m) => m[0].replace(/'([^']*)'|"([^"]*)"/g, '$1$2'));

/** What a short word stands for: columns [name, path] of one op. */
const SHORT = {
    line: (v) => ({ req: { op: 'transit', line: v }, cols: ['riders', 'waiting', 'active', 'target'].map((c) => [c, `lines.0.${c}`]) }),
    depot: (v) => ({ req: { op: 'transit', type: v }, cols: ['out', 'free', 'inMaintenance', 'short'].map((c) => [c, `depots.0.${c}`]) }),
    citizen: (v) => ({ req: { op: 'why', citizen: v }, cols: [['purpose', 'purpose'], ['stage', 'stage'], ['now', 'now'], ['target', 'target.name']] }),
    building: (v) => ({ req: { op: 'why', building: v }, cols: [['problems', 'problems'], ['efficiency', 'efficiency']] }),
};

const minutes = (v, what) => {
    const m = /^(\d+(?:\.\d+)?)(m|h|d)?$/.exec(v);
    if (!m || !(Number(m[1]) > 0)) throw new Error(`watch: ${what}=${v}: minutes on the game clock, or 6h, or 2d`);
    return Number(m[1]) * { m: 1, h: 60, d: 1440 }[m[2] ?? 'm'];
};

/** The words behind `watch` -> { items: [{ req, cols: [[column, path]] }], every, total, out, until, popups }. toRequest is br.mjs's. */
export function parseWatch(argv, toRequest) {
    const w = { items: [], every: 30, total: 1440, out: null, until: [], popups: true };
    for (const a of argv) {
        const own = /^([\w.-]+): (.+?) > (\S+)$/.exec(a), kv = /^(\w+)=(.*)$/.exec(a);
        if (own) { w.items.push({ req: toRequest(words(own[2])), cols: [[own[1], own[3]]] }); continue; }
        if (!kv) throw new Error(`watch: "${a}" is neither key=value nor "name: op key=value > path"`);
        const [, key, value] = kv;
        if (SHORT[key]) { const s = SHORT[key](value), name = value.replace(/[\s,]+/g, ''); w.items.push({ req: s.req, cols: s.cols.map(([c, p]) => [`${name}.${c}`, p]) }); }
        else if (key === 'every') w.every = minutes(value, key);
        else if (key === 'for') w.total = minutes(value, key);
        else if (key === 'out') w.out = value;
        else if (key === 'popups') w.popups = value !== 'false';
        else if (key === 'until') {
            const c = /^(.+?)\s*(>=|<=|!=|=|>|<|~)\s*(.*)$/.exec(value);
            if (!c) throw new Error(`watch: until=${value}: a column, one of > >= < <= = != ~ (contains), a value`);
            w.until.push({ col: c[1], op: c[2], value: c[3], text: value });
        } else throw new Error(`watch: unknown word ${key}= (line, depot, citizen, building, every, for, out, until, popups)`);
    }
    const cols = w.items.flatMap((i) => i.cols.map((c) => c[0]));
    if (!cols.length) throw new Error('watch: nothing to follow (line=, depot=, citizen=, building= or "name: op key=value > path")');
    const twice = cols.find((c, i) => cols.indexOf(c) !== i);
    if (twice) throw new Error(`watch: two columns are called ${twice}`);
    for (const u of w.until) if (!cols.includes(u.col)) throw new Error(`watch: until names ${u.col}; the columns are ${cols.join(', ')}`);
    w.cols = cols;
    return w;
}

/** A value as one cell: numbers of a "*" path add up, words join, an object stays JSON. */
export function cell(v) {
    if (v == null) return null;
    if (Array.isArray(v)) { const l = v.flat(Infinity).filter((x) => x != null); return l.length && l.every((x) => typeof x === 'number') ? l.reduce((a, b) => a + b, 0) : l.map(cell).join('; '); }
    return typeof v === 'object' ? JSON.stringify(v) : v;
}

export function holds({ op, value }, v) {
    if (op === '~') return String(v ?? '').includes(value);
    const a = Number(v), b = Number(value), num = v != null && v !== '' && value !== '' && Number.isFinite(a) && Number.isFinite(b);
    if (op === '=') return num ? a === b : String(v ?? '') === value;
    if (op === '!=') return num ? a !== b : String(v ?? '') !== value;
    return num && (op === '>' ? a > b : op === '>=' ? a >= b : op === '<' ? a < b : a <= b);
}

const csv = (v) => (v == null ? '' : /[",\n]/.test(String(v)) ? `"${String(v).replace(/"/g, '""')}"` : String(v));

/** Runs until a condition holds (0), or the time is over (0 without a condition, 3 with one), or the game stands still (1).
 *  ask(req) -> reply, clearPopups() -> text; both reach the game again after a stall. */
export async function watch(w, { ask, clearPopups, say = console.log, pollMs = 500, stuckMs = 60000 }) {
    const out = w.out ?? `watch-${new Date().toISOString().replace(/[-:]/g, '').slice(0, 15)}.csv`;
    fs.writeFileSync(out, ['time', 'minute', ...w.cols].map(csv).join(',') + '\n');
    say(`watch: every ${w.every} min on the clock for ${w.total / 60} h, ${w.cols.length} values -> ${out}`);
    const seen = Object.fromEntries(w.cols.map((c) => [c, { rows: 0 }]));
    let from = null, due = 0, frame = null, movedAt = Date.now(), cleared = false, rows = 0, last = null;
    const end = (why, code) => {
        for (const c of w.cols) { const s = seen[c]; if (s.rows) say(`  ${c}: first ${s.first}, last ${s.last}` + (s.min !== undefined ? `, least ${s.min}, most ${s.max}, mean ${Math.round(100 * s.sum / s.numbers) / 100}` : '')); else say(`  ${c}: never a value`); }
        say(`watch: ${why} at ${last?.text ?? 'the start'}, ${rows} row(s) in ${out}`);
        return code;
    };
    for (;;) {
        const s = await ask({ op: 'status' });
        const d = s.time && gameDate(s.time.dateTime);
        if (!d) return end('no city loaded', 1);
        const minute = d.hours * 60 + d.minute;
        last = d;
        if (from === null) from = minute;
        const over = minute - from >= w.total;
        if (minute - from >= due || over) {
            const replies = new Map(), row = {};
            for (const { req, cols } of w.items) {
                const key = JSON.stringify(req);
                if (!replies.has(key)) replies.set(key, await ask(req));
                const r = replies.get(key);
                for (const [c, p] of cols) row[c] = r.ok === false ? `ERROR ${r.error}` : cell(pick(r, [p]));
            }
            if (!rows && w.cols.every((c) => String(row[c]).startsWith('ERROR'))) return end(`no value to follow: ${row[w.cols[0]]}`, 1);
            for (const c of w.cols) {
                const v = row[c], t = seen[c];
                if (v == null) continue;
                if (!t.rows++) t.first = v;
                t.last = v;
                if (typeof v === 'number') { t.min = Math.min(t.min ?? v, v); t.max = Math.max(t.max ?? v, v); t.sum = (t.sum ?? 0) + v; t.numbers = (t.numbers ?? 0) + 1; }
            }
            fs.appendFileSync(out, [d.text, minute - from, ...w.cols.map((c) => row[c])].map(csv).join(',') + '\n');
            rows++;
            const met = w.until.find((u) => holds(u, row[u.col]));
            if (met) return end(`${met.text} holds (${met.col} is ${row[met.col]})`, 0);
            // The next look on the grid of `every`, so a slow answer does not shift all that follow
            while (due <= minute - from) due += w.every;
        }
        if (over) return end(w.until.length ? 'the time is over, no condition held' : 'the time is over', w.until.length ? 3 : 0);
        if (s.sim.frameIndex !== frame) { frame = s.sim.frameIndex; movedAt = Date.now(); cleared = false; }
        else if (Date.now() - movedAt > stuckMs) {
            if (cleared || !w.popups) return end(`the simulation stands still (speed ${s.sim.speed})`, 1);
            say(`watch: the simulation stands still at ${d.text}: ${await clearPopups()}`);
            cleared = true; movedAt = Date.now();
        }
        await sleep(pollMs);
    }
}
