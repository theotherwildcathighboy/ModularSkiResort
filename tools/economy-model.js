#!/usr/bin/env node
/*
 * tools/economy-model.js - runs the offline economy model (tests/EconomyModel) on the rule files of tag v1.1.3 and of this tree and prints
 * its rows, tab separated, the 1.1.3 rows first. Reads only; it writes under tests/EconomyModel/obj (git-ignored).
 *
 * Usage: node tools/economy-model.js [out file]
 * It builds two small console hosts with dotnet, not the mod.
 */
'use strict';
const fs = require('fs');
const path = require('path');
const { execFileSync } = require('child_process');

const OLD_TAG = 'v1.1.3';
const root = path.resolve(__dirname, '..');
const host = path.join(root, 'tests', 'EconomyModel');
const project = path.join(host, 'EconomyModel.csproj');
const systems = 'mod/SkiResortMod/Systems';
const climates = path.join(root, 'tests', 'ResortBatch', 'fixtures', 'climate');
const run = (cmd, args) => execFileSync(cmd, args, { cwd: root, encoding: 'utf8', maxBuffer: 1 << 28 });

// the rule files the project links, as they were at the old tag (the files that came later are linked in the new build only)
const rows = fs.readFileSync(project, 'utf8').match(/<Rule Include="[^>]*>/g) || [];
const names = rows.filter(r => !r.includes('Condition=')).flatMap(r => r.match(/Include="([^"]*)"/)[1].split(';'));
if (names.length === 0)
    throw new Error('no <Rule Include> rows in ' + project);
const oldRules = path.join(host, 'obj', 'rules-' + OLD_TAG);
fs.mkdirSync(oldRules, { recursive: true });
for (const n of names)
    fs.writeFileSync(path.join(oldRules, n + '.cs'), run('git', ['show', `${OLD_TAG}:${systems}/${n}.cs`]));

// 1.1.3 had no DaylightRules: the old build takes today's sun, with 1.1.3's closing hour that knows no sunset
const sun = fs.readFileSync(path.join(root, systems, 'DaylightRules.cs'), 'utf8');
const call = 'SkiDayRules.CloseHourOf(nightRunOpen, close)';
if (!sun.includes(call))
    throw new Error('DaylightRules.cs has no "' + call + '" any more: adapt the copy for ' + OLD_TAG);
fs.writeFileSync(path.join(oldRules, 'DaylightRules.cs'), sun.replace(call, '(nightRunOpen ? SkiDayRules.CloseHourOf(true) : close)'));

function rowsOf(out, extra) {
    const dir = path.join(host, 'obj', out);
    run('dotnet', ['build', project, '-c', 'Release', '-v', 'q', '-o', dir, ...extra]);
    return run('dotnet', [path.join(dir, 'EconomyModel.dll'), climates]);
}

const text = rowsOf('host-old', ['-p:OldRules=1', '-p:RulesDir=' + oldRules]) + rowsOf('host-new', []);
if (process.argv[2])
    fs.writeFileSync(process.argv[2], text);
else
    process.stdout.write(text);
