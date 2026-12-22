#!/usr/bin/env node
// copy-save.mjs: the byte copy of a save that a measurement loads, so the original is only ever read (rules: planCopy in soak-save.mjs).
// Usage: node copy-save.mjs --save "<name>" [--prefix bridgePerf] [--check <sha256>]. The game must be closed: it lists its saves at the start.
// Prints one JSON line {ok, name, hash, reused}, or with --check {ok, same}: the original against the hash taken before the run.
import { planCopy, makeCopy } from './soak-save.mjs';

const arg = (name) => { const i = process.argv.indexOf(name); return i < 0 ? '' : process.argv[i + 1] || ''; };
try {
    const save = arg('--save'), check = arg('--check');
    if (!save) throw new Error('--save is missing');
    const plan = planCopy({ save });
    if (check) {
        console.log(JSON.stringify({ ok: true, same: plan.hash === check }));
    } else {
        const named = planCopy({ save, as: `${arg('--prefix') || 'bridgePerf'}-${plan.hash.slice(0, 8)}` });
        if (!named.exists) makeCopy(named);
        console.log(JSON.stringify({ ok: true, name: named.name, hash: named.hash, reused: named.exists }));
    }
} catch (e) {
    console.log(JSON.stringify({ ok: false, error: e.message }));
    process.exitCode = 1;
}
