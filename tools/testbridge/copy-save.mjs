#!/usr/bin/env node
// copy-save.mjs: the byte copy of a save that a measurement loads, so the original is only ever read (rules: planCopy in soak-save.mjs).
// Usage: node copy-save.mjs --save "<name>" [--prefix bridgePerf] [--check <sha256>]. The game must be closed: it lists its saves at the start.
// Prints one JSON line {ok, name, names, hash, reused}, or with --check {ok, same}: the original against the hash taken before the run.
// The game lists only one of several byte-identical saves, so every bridge copy with the same content is reused before a new one is made,
// and `names` gives them all (newest first): load the first one the game lists.
import fs from 'node:fs';
import path from 'node:path';
import { planCopy, makeCopy } from './soak-save.mjs';

function twins(plan) {
    const dir = path.dirname(plan.source);
    return fs.readdirSync(dir).filter((f) => /^bridge[\w-]*\.cok$/.test(f) && fs.existsSync(path.join(dir, f + '.cid')))
        .map((f) => ({ name: f.slice(0, -4), stat: fs.statSync(path.join(dir, f)) })).filter((f) => f.stat.size === plan.bytes)
        .sort((a, b) => b.stat.mtimeMs - a.stat.mtimeMs).map((f) => f.name).filter((n) => n !== plan.name)
        .filter((n) => { try { return planCopy({ save: n, as: 'bridge-twin-probe' }).hash === plan.hash; } catch { return false; } });
}

const arg = (name) => { const i = process.argv.indexOf(name); return i < 0 ? '' : process.argv[i + 1] || ''; };
try {
    const save = arg('--save'), check = arg('--check');
    if (!save) throw new Error('--save is missing');
    const plan = planCopy({ save });
    if (check) {
        console.log(JSON.stringify({ ok: true, same: plan.hash === check }));
    } else {
        const named = planCopy({ save, as: `${arg('--prefix') || 'bridgePerf'}-${plan.hash.slice(0, 8)}` });
        const names = twins(named);
        if (named.exists) names.unshift(named.name);
        const reused = names.length > 0;
        if (!reused) { makeCopy(named); names.push(named.name); }
        console.log(JSON.stringify({ ok: true, name: names[0], names, hash: named.hash, reused }));
    }
} catch (e) {
    console.log(JSON.stringify({ ok: false, error: e.message }));
    process.exitCode = 1;
}
