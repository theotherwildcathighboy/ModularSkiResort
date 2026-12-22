// run-lib.mjs: small facts br.mjs and soak-save.mjs share: the game process, the game date, reply paths, the hub's enum words.
import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

export const FRAMES_PER_MONTH = 262144;   // one in-game day, which the game's calendar counts as one month (12 to the year)
export const MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October', 'November', 'December'];

/** The running game's process id, or null. SRM_GAME_PID_FILE overrides it (the tests' stand-in: a file with the id, none = not running). */
export function gamePid() {
    if (process.env.SRM_GAME_PID_FILE) { try { return Number(fs.readFileSync(process.env.SRM_GAME_PID_FILE, 'utf8')) || null; } catch { return null; } }
    try {
        const t = execFileSync('tasklist', ['/FI', 'IMAGENAME eq Cities2.exe', '/FO', 'CSV', '/NH'], { encoding: 'utf8', windowsHide: true });
        const m = t.match(/"Cities2\.exe","(\d+)"/i);
        return m ? Number(m[1]) : null;
    } catch { return null; }
}
export function pidAlive(pid) { try { process.kill(pid, 0); return true; } catch (e) { return e.code === 'EPERM'; } }

/** The game's user folder (saves, logs). SRM_GAME_DATA overrides it (the tests). */
export function gameData() {
    return process.env.SRM_GAME_DATA || path.join(process.env.USERPROFILE || '', 'AppData', 'LocalLow', 'Colossal Order', 'Cities Skylines II');
}

/** status.time.dateTime -> the game date. The game writes a month as ONE DAY OF JANUARY: "<year>-01-02 11:15" is 11:15 in February
 *  (TimeSystem: day of the year, 12 days to a year). hours counts game hours, so two dates subtract. */
export function gameDate(dateTime) {
    const m = /^(\d+)-(\d\d)-(\d\d) (\d\d):(\d\d)/.exec(dateTime || '');
    if (!m) return null;
    const year = Number(m[1]), month = (Number(m[2]) - 1) * 31 + Number(m[3]), hour = Number(m[4]), minute = Number(m[5]);
    return make(year, month, hour, minute);
}
function make(year, month, hour, minute) {
    const p = (n) => String(n).padStart(2, '0');
    return { year, month, hour, minute, hours: (year * 12 + month - 1) * 24 + hour, text: `${year}-${p(month)} ${p(hour)}:${p(minute)}` };
}
/** A count of game hours back to a date. */
export function dateOfHours(hours) {
    const m = Math.floor(hours / 24);
    return make(Math.floor(m / 12), (m % 12) + 1, hours - m * 24, 0);
}

/** Keeps only these dotted paths of a reply; "*" walks every element of an array (resorts.*.name). */
export function pick(value, paths) {
    const get = (v, segs) => {
        if (!segs.length || v == null) return v;
        const [s, ...rest] = segs;
        if (s === '*') return Array.isArray(v) ? v.map((x) => get(x, rest)) : Object.fromEntries(Object.entries(v).map(([k, x]) => [k, get(x, rest)]));
        return get(Array.isArray(v) && /^-?\d+$/.test(s) ? v.at(Number(s)) : v[s], rest);
    };
    if (paths.length === 1) return get(value, paths[0].split('.'));
    return Object.fromEntries(paths.map((p) => [p, get(value, p.split('.')) ?? null]));
}

const BINDINGS = path.join(path.dirname(fileURLToPath(import.meta.url)), '..', '..', 'mod', 'SkiResortUI', 'src', 'bindings.ts');
/** `export const NAME = { A: 0, B: 1 } as const;` of the hub's bindings.ts -> { 0: "A", 1: "B" }, read at run time so a new word needs no
 *  change here. A missing enum gives {} and the caller shows the number. */
export function hubEnums(names, file = BINDINGS) {
    let src = '';
    try { src = fs.readFileSync(file, 'utf8'); } catch { /* numbers only */ }
    const out = {};
    for (const n of names) {
        const m = new RegExp(`export const ${n} = \\{([\\s\\S]*?)\\} as const`).exec(src);
        out[n] = {};
        if (m) for (const e of m[1].replace(/\/\/.*$/gm, '').matchAll(/([A-Za-z_]\w*)\s*:\s*(-?\d+)/g)) out[n][e[2]] = e[1];
    }
    return out;
}
