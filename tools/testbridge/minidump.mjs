// Reads a Windows minidump (Crashpad or ProcDump) without a debugger: the exception, the faulting module and offset, the registers and the
// module addresses found on the crashing thread's stack (a scan: old return addresses show up too, so read it as a hint, top first).
// Usage: node tools/testbridge/minidump.mjs [file.dmp] [--stack 40] [--jobs]   without a file: the newest Crashpad dump of the game.
// --jobs names the Burst job of each address in the game's own Burst library (jobname.cjs; the first use builds its list, about 10 s).
// Which module: SkiResortMod_win_x86_64 = our Burst jobs, SkiTestBridge_win_x86_64 = the bridge, lib_burst_generated = the game's jobs,
// cohtml = the UI, UnityPlayer = the engine. Exception code 0x0517a7ed is Crashpad's own report at start-up, not a crash.
import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import { createRequire } from 'node:module';

const args = process.argv.slice(2);
const jobsAt = args.indexOf('--jobs');
const withJobs = jobsAt >= 0 && args.splice(jobsAt, 1).length > 0;
const at = args.indexOf('--stack');
const most = at >= 0 ? +args.splice(at, 2)[1] : 40;
const dir = path.join(os.homedir(), 'AppData/LocalLow/Colossal Order/Cities Skylines II/.cache/backtrace/crashpad/reports');
const file = args[0] ?? fs.readdirSync(dir).filter(f => f.endsWith('.dmp')).map(f => path.join(dir, f))
    .sort((a, b) => fs.statSync(b).mtimeMs - fs.statSync(a).mtimeMs)[0];
const fd = fs.openSync(file, 'r');
const read = (pos, len) => { const b = Buffer.alloc(len); fs.readSync(fd, b, 0, len, Number(pos)); return b; };
const hex = v => '0x' + v.toString(16);

const head = read(0, 32);
if (head.toString('latin1', 0, 4) !== 'MDMP') { console.error('not a minidump: ' + path.basename(file)); process.exit(1); }
const streams = {};
const table = read(head.readUInt32LE(12), head.readUInt32LE(8) * 12);
for (let i = 0; i < table.length; i += 12) streams[table.readUInt32LE(i)] = { size: table.readUInt32LE(i + 4), rva: table.readUInt32LE(i + 8) };
console.log(path.basename(file) + ', written ' + new Date(head.readUInt32LE(20) * 1000).toISOString());

const modules = [];
if (streams[4]) {
    const n = read(streams[4].rva, 4).readUInt32LE(0), list = read(streams[4].rva + 4, n * 108);
    for (let i = 0; i < n; i++) {
        const o = i * 108, rva = list.readUInt32LE(o + 20);
        modules.push({ base: list.readBigUInt64LE(o), size: BigInt(list.readUInt32LE(o + 8)), stamp: list.readUInt32LE(o + 16), name: path.win32.basename(read(rva + 4, read(rva, 4).readUInt32LE(0)).toString('utf16le')) });
    }
}
const where = a => { const m = modules.find(x => a >= x.base && a < x.base + x.size); return m ? m.name + '+' + hex(a - m.base) : null; };

let jobs = null, crashed = null;
const burst = modules.find(m => m.name.toLowerCase() === 'lib_burst_generated.dll');
if (withJobs && burst) {
    const names = createRequire(import.meta.url)('./jobname.cjs');
    const d = names.open();
    if (d.stamp !== burst.stamp) console.log('NOTE: the game was updated after this dump. The job names below come from the installed version and are wrong.');
    jobs = a => {
        if (a < burst.base || a >= burst.base + burst.size) return '';
        const r = d.of(Number(a - burst.base));
        if (!crashed && r?.jobs.length === 1) crashed = r.jobs[0];
        return '   ' + names.describe(r);
    };
} else if (withJobs) console.log('no lib_burst_generated.dll in this dump');
const job = a => jobs ? jobs(a) : '';

if (!streams[6]) { console.log('no exception in this dump'); process.exit(0); }
const ex = read(streams[6].rva, 168);
const thread = ex.readUInt32LE(0), code = ex.readUInt32LE(8), address = ex.readBigUInt64LE(24), count = ex.readUInt32LE(32);
const info = Array.from({ length: Math.min(count, 15) }, (_, i) => ex.readBigUInt64LE(40 + i * 8));
console.log('exception ' + hex(code) + ' at ' + (where(address) ?? hex(address)) + job(address) + ', thread ' + thread
    + (code === 0xC0000005 ? ', ' + ({ 0: 'read of', 1: 'write to', 8: 'execution of' }[Number(info[0])] ?? 'access to') + ' ' + hex(info[1]) : ''));
const ctx = read(ex.readUInt32LE(164), 256);
const names = ['rax', 'rcx', 'rdx', 'rbx', 'rsp', 'rbp', 'rsi', 'rdi', 'r8', 'r9', 'r10', 'r11', 'r12', 'r13', 'r14', 'r15', 'rip'];
const regs = Object.fromEntries(names.map((n, i) => [n, ctx.readBigUInt64LE(0x78 + i * 8)]));
console.log(names.map(n => n + '=' + hex(regs[n])).join(' '));

const threads = read(streams[3].rva, 4).readUInt32LE(0), rows = read(streams[3].rva + 4, threads * 48);
for (let i = 0; i < threads; i++) {
    const o = i * 48;
    if (rows.readUInt32LE(o) !== thread) continue;
    const start = rows.readBigUInt64LE(o + 24), stack = read(rows.readUInt32LE(o + 36), rows.readUInt32LE(o + 32));
    let shown = 0;
    for (let p = Math.max(0, Number(regs.rsp - start)); p + 8 <= stack.length && shown < most; p += 8) {
        const to = stack.readBigUInt64LE(p), hit = where(to);
        if (hit) { console.log('  rsp+' + hex(BigInt(p) - (regs.rsp - start)) + '  ' + hit + job(to)); shown++; }
    }
}
if (crashed) console.log('job: ' + crashed + ' (the first address that only one job reaches)');
const ours = modules.filter(m => /ski/i.test(m.name)).map(m => m.name);
console.log('threads ' + threads + ', modules ' + modules.length + (ours.length ? ', ours: ' + ours.join(', ') : ''));
