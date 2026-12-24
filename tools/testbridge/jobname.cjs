#!/usr/bin/env node
// Names the Burst job behind an address in the game's lib_burst_generated.dll. Reads files on this PC only, no contact with the game.
// Usage: node tools/testbridge/jobname.cjs <rva | 32-digit export hash>... [--rebuild]     (minidump.mjs --jobs does it for a whole stack)
// An export name of the DLL is Burst's hash of the full method name. jobname-map.ps1 lists them with the Burst package of the modding
// toolchain. The list holds names of the game: it is built here on first use into Library/ (git-ignored) and is never committed.
// An export is only a stub that jumps through a slot. burst.initialize stores the job's code in the slot, so an address inside the code is
// traced back over direct calls to the jobs that reach it. A small shared helper is reached by hundreds: try the next return address.
'use strict';
const cp = require('child_process'), fs = require('fs'), path = require('path');

const game = process.env.CSII_INSTALLATIONPATH || path.join(process.env['ProgramFiles(x86)'] || 'C:/Program Files (x86)', 'Steam/steamapps/common/Cities Skylines II');
const dll = process.env.CS2_BURST_DLL || path.join(game, 'Cities2_Data/Plugins/x86_64/lib_burst_generated.dll');
const managed = process.env.CSII_MANAGEDPATH || path.join(game, 'Cities2_Data/Managed');
const library = path.join(__dirname, 'Library', 'jobnames'), mapFile = path.join(library, 'map.tsv');
const SHARED = 8;   // more jobs than this reach the address: a helper, it names nothing
const isHash = (n) => /^[0-9a-f]{32}$/.test(n);

/** Builds the list when it is missing or older than the game's Game.dll (a patch). About 10 seconds, below normal priority. */
function buildMap(force) {
    const gameDll = path.join(managed, 'Game.dll');
    if (!force && fs.existsSync(mapFile) && fs.statSync(mapFile).mtimeMs > fs.statSync(gameDll).mtimeMs) return;
    fs.mkdirSync(library, { recursive: true });
    const r = cp.spawnSync('powershell', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', path.join(__dirname, 'jobname-map.ps1'),
        '-Out', mapFile, '-Cache', path.join(library, 'cache'), '-Managed', managed], { encoding: 'utf8' });
    if (r.status !== 0) throw new Error('jobname-map.ps1 failed: ' + ((r.stdout || '') + (r.stderr || '')).trim());
}

/** "Namespace.System+Job" from Burst's encoded method name: the job type is the generic argument of the producer struct. */
function shortName(method) {
    const job = /\[\[([^,\]]+),/.exec(method);
    if (job) return job[1];
    const n = method.indexOf('::');
    return method.slice(0, method.search(/[`,]/)) + '::' + method.slice(n + 2).split(/[&(]/)[0];
}

/** Reads the DLL and the list. of(rva) = { jobs: [names], shared: count when a helper }, or null outside every function. */
function open(options = {}) {
    buildMap(options.rebuild);
    const names = new Map(fs.readFileSync(mapFile, 'utf8').split('\n').filter(Boolean).map((l) => l.split('\t')).map(([h, m]) => [h, shortName(m)]));
    const b = fs.readFileSync(dll), u32 = (o) => b.readUInt32LE(o), pe = u32(0x3c), opt = pe + 24;
    const sections = Array.from({ length: b.readUInt16LE(pe + 6) }, (_, i) => opt + b.readUInt16LE(pe + 20) + i * 40).map((o) => ({
        name: b.toString('latin1', o, o + 8).replace(/\0/g, ''), va: u32(o + 12), raw: u32(o + 20), size: Math.min(u32(o + 8), u32(o + 16)) }));
    const section = (n) => sections.find((s) => s.name === n);
    const off = (rva) => { const s = sections.find((x) => rva >= x.va && rva < x.va + x.size); return s ? rva - s.va + s.raw : -1; };

    const table = off(u32(opt + 112)), funcs = off(u32(table + 28)), labels = off(u32(table + 32)), ordinals = off(u32(table + 36)), exported = [];
    for (let i = 0; i < u32(table + 24); i++) {
        const p = off(u32(labels + i * 4)), name = b.toString('latin1', p, b.indexOf(0, p));
        if (isHash(name)) exported.push({ rva: u32(funcs + 4 * b.readUInt16LE(ordinals + i * 2)), name });
    }
    const pdata = section('.pdata'), ranges = [];
    for (let o = pdata.raw; o + 12 <= pdata.raw + pdata.size; o += 12) if (u32(o)) ranges.push([u32(o), u32(o + 4)]);
    ranges.sort((x, y) => x[0] - y[0]);
    const functionAt = (rva) => {
        for (let lo = 0, hi = ranges.length - 1; lo <= hi;) {
            const m = (lo + hi) >> 1;
            if (rva < ranges[m][0]) hi = m - 1; else if (rva >= ranges[m][1]) lo = m + 1; else return ranges[m][0];
        }
        return null;
    };

    // slots: "lea rax,[rip+code]; mov [rip+slot],rax" in burst.initialize. callers: every direct call or jump (e8, e9) to a function start.
    const text = section('.text'), slots = new Map(), callers = new Map();
    const put = (map, key, value) => { if (!map.has(key)) map.set(key, new Set()); map.get(key).add(value); };
    for (let o = text.raw; o < text.raw + text.size - 14; o++) {
        const rva = o - text.raw + text.va;
        if (b[o] === 0x48 && b[o + 1] === 0x8d && (b[o + 2] & 0xc7) === 5 && b[o + 7] === 0x48 && b[o + 8] === 0x89 && b[o + 9] === b[o + 2]) {
            put(slots, rva + 14 + b.readInt32LE(o + 10), rva + 7 + b.readInt32LE(o + 3));
        } else if (b[o] === 0xe8 || b[o] === 0xe9) {
            const to = rva + 5 + b.readInt32LE(o + 1);
            if (functionAt(to) !== to) continue;
            const from = functionAt(rva);
            if (from !== null && from !== to) put(callers, to, from);
        }
    }
    // a stub's first 64 bytes hold "call / jmp [slot]" (ff 15, ff 25) or "mov rax,[slot]" (48 8b 05)
    const jobsOf = new Map();
    for (const x of exported) {
        const o = off(x.rva);
        for (let k = 0; o >= 0 && k < 64; k++) {
            const direct = b[o + k] === 0xff && (b[o + k + 1] === 0x15 || b[o + k + 1] === 0x25);
            if (!direct && !(b[o + k] === 0x48 && b[o + k + 1] === 0x8b && b[o + k + 2] === 5)) continue;
            const length = direct ? 6 : 7, slot = x.rva + k + length + b.readInt32LE(o + k + length - 4);
            if (!slots.has(slot)) continue;
            for (const f of slots.get(slot)) put(jobsOf, f, x.name);
            break;
        }
    }

    const label = (hash) => names.get(hash) || 'unknown job ' + hash;
    return {
        stamp: u32(pe + 8), named: exported.filter((x) => names.has(x.name)).length, exports: exported.length, bodies: jobsOf.size, label,
        of(rva) {
            const stub = exported.find((x) => rva >= x.rva && rva < x.rva + 0x20);
            if (stub) return { jobs: [label(stub.name)], shared: 0 };
            const start = functionAt(rva);
            if (start === null) return null;
            const seen = new Set([start]), queue = [start], hashes = new Set();
            while (queue.length) {
                const f = queue.shift();
                for (const h of jobsOf.get(f) || []) hashes.add(h);
                for (const c of callers.get(f) || []) if (!seen.has(c)) { seen.add(c); queue.push(c); }
            }
            const jobs = [...new Set([...hashes].map(label))];
            return jobs.length > SHARED ? { jobs: [], shared: jobs.length } : { jobs, shared: 0 };
        },
    };
}

/** One line of text for an answer of of(). */
const describe = (r) => r === null ? 'no function' : r.shared ? `a helper that ${r.shared} jobs share` : r.jobs.length ? r.jobs.join(' | ') : 'no job reaches it by direct calls';

module.exports = { open, describe };

if (require.main === module) {
    const args = process.argv.slice(2), want = args.filter((a) => !a.startsWith('--')).map((a) => a.toLowerCase().replace(/^0x/, ''));
    if (!want.length && !args.includes('--rebuild')) { console.error('usage: node jobname.cjs <rva | export hash>... [--rebuild]'); process.exit(2); }
    const d = open({ rebuild: args.includes('--rebuild') });
    console.log(`${d.named} of ${d.exports} exports named, ${d.bodies} job bodies found`);
    for (const w of want) console.log(isHash(w) ? `${w}: ${d.label(w)}` : `0x${w}: ${describe(d.of(parseInt(w, 16)))}`);
}
