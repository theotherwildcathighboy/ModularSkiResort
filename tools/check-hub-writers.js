#!/usr/bin/env node
// Gate WRITERGUARD (R15, docs/PIPELINE.md "A raw hub writer fills a buffer, never Gameface"). Gameface exits silently when one TypeBegin
// name arrives with two property sets, and a writer that throws after its TypeBegin leaves a cut object, which is exactly that.
// HubWriterGuard.cs (the buffer, replayed only when whole) is the one defense, so:
//   rule UNGUARDED: every `new RawValueBinding(` in the mod passes `GuardWriter("name", rows)` as its writer, never a bare method.
//   rule OLDCATCH:  no `WriterFailed(writer, ...)` call (the old catch-and-write-an-empty-array form that left a cut object behind).
// Escape for a binding that has no writer body: "// WRITERGUARD-OK: <reason>" on the line. --self-test runs the rules on fixed text.
"use strict";
const fs = require("fs");
const path = require("path");

const root = path.join(__dirname, "..", "mod", "SkiResortMod");

function walk(dir) {
    return fs.readdirSync(dir, { withFileTypes: true }).flatMap((e) =>
        e.isDirectory() ? walk(path.join(dir, e.name)) : e.name.endsWith(".cs") ? [path.join(dir, e.name)] : []);
}

function scan(text, file) {
    const findings = [];
    const lines = text.split(/\r?\n/);
    lines.forEach((line, i) => {
        const code = line.replace(/\/\/.*$/, "");
        if (/\bWriterFailed\s*\(\s*writer\b/.test(code) && !line.includes("WRITERGUARD-OK"))
            findings.push(`OLDCATCH ${file}:${i + 1}: ${line.trim()}`);
        if (/\bnew\s+RawValueBinding\s*\(/.test(code) && !line.includes("WRITERGUARD-OK")) {
            // the statement can wrap: read up to the line that ends it
            let stmt = code;
            for (let j = i + 1; j < lines.length && !/;\s*(\/\/.*)?$/.test(stmt); j++) stmt += " " + lines[j].replace(/\/\/.*$/, "");
            if (!/,\s*GuardWriter\s*\(/.test(stmt)) findings.push(`UNGUARDED ${file}:${i + 1}: ${line.trim()}`);
        }
    });
    return findings;
}

if (process.argv.includes("--self-test")) {
    let bad = 0;
    const cases = [
        ['m_A = new RawValueBinding(Group, "a", WriteA);', 1],
        ['m_A = new RawValueBinding(Group, "a", GuardWriter("a", WriteARows));', 0],
        ['AddBinding(m_B = new RawValueBinding(Group, "b",\n    GuardWriter("b", WriteBRows)));', 0],
        ['AddBinding(m_B = new RawValueBinding(Group, "b",\n    WriteB));', 1],
        ['m_C = new RawValueBinding(Group, "c", WriteC);   // WRITERGUARD-OK: fixed text', 0],
        ['WriterFailed(writer, "a", e);', 1],
        ['WriterFailed(binding, problem, error, slot.HasGood);', 0],
    ];
    for (const [text, want] of cases) {
        const got = scan(text, "fixture.cs").length;
        if (got !== want) { console.error(`check-hub-writers self-test: ${JSON.stringify(text)}: ${got} findings, want ${want}`); bad++; }
    }
    console.log(bad ? `FAIL check-hub-writers self-test: ${bad} case(s)` : `check-hub-writers self-test: ${cases.length} cases OK`);
    process.exit(bad ? 1 : 0);
}

const files = walk(root);
const hits = [];
let bindings = 0;
for (const file of files) {
    const text = fs.readFileSync(file, "utf8");
    bindings += (text.match(/\bnew\s+RawValueBinding\s*\(/g) || []).length;
    hits.push(...scan(text, path.relative(root, file)));
}
if (hits.length) {
    for (const h of hits) console.log("FAIL " + h);
    console.log(`check-hub-writers: ${hits.length} finding(s)`);
    process.exit(1);
}
console.log(`check-hub-writers: ${bindings} RawValueBinding(s), all guarded`);
