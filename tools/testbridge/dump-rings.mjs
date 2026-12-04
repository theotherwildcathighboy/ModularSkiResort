// Dumps the run polygons of the loaded city for the trail spikes (docs/research/1.1/T0-SPIKES.md, tests/TrailSpikes): the realized
// .rings format ("run <set> <id> <kind> <graded 0/1> <n>", n lines "x y z", "line 0": no centerline), and beside it a .tsv with what
// the format cannot hold: surface prefab, run name index, paid amount, binding flags and the number of member trees (glade).
//   node tools/testbridge/dump-rings.mjs <set name> <out dir>
// Needs a running game with the test bridge. Read-only.
import { execFileSync } from 'node:child_process';
import { writeFileSync, mkdirSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const [set, outDir] = process.argv.slice(2);
if (!set || !outDir) { console.error('usage: node dump-rings.mjs <set name> <out dir>'); process.exit(2); }
const call = join(dirname(fileURLToPath(import.meta.url)), 'bridge-call.mjs');

function op(request) {
    const b64 = Buffer.from(JSON.stringify(request)).toString('base64');
    const reply = JSON.parse(execFileSync(process.execPath, [call, '--op', b64, '--timeout', '300'], { maxBuffer: 512 * 1024 * 1024 }).toString());
    if (!reply.ok) throw new Error(`${request.op}: ${reply.error}`);
    return reply;
}

const xyz = (p) => Array.isArray(p) ? p : [p.x, p.y, p.z];
const num = (v) => String(Math.round(v * 100) / 100);

const runs = op({ op: 'dump', all: ['SkiRunBinding', 'Game.Areas.Area'], show: ['Game.Areas.Node', 'SkiRunBinding', 'SkiRunName'], limit: 2000, bufferLimit: 4096 });
const trees = op({ op: 'dump', all: ['SkiRunTreeMember'], show: ['SkiRunTreeMember'], limit: 200000 });
const treesByRun = new Map();
for (const t of trees.rows) {
    const run = t.SkiRunTreeMember.m_Run;
    const key = typeof run === 'string' ? run : `${run.Index}:${run.Version}`;
    treesByRun.set(key, (treesByRun.get(key) || 0) + 1);
}

const rings = [];
const tsv = ['id\tprefab\tnodes\tnameIndex\tpaid\tflags\ttrees'];
let truncated = 0;
for (const row of runs.rows) {
    const buffer = row.Node;
    if (!buffer || !buffer.elements) continue;
    if (buffer.elements.length < buffer.length) truncated++;
    const kind = /CatTrack/.test(row.prefab) ? 'CatTrack' : /Natural/.test(row.prefab) ? 'Natural' : 'Groomed';
    const id = row.entity.split(':')[0];
    rings.push(`run ${set} ${id} ${kind} ${kind === 'CatTrack' ? 1 : 0} ${buffer.elements.length}`);
    for (const n of buffer.elements) rings.push(xyz(n.m_Position).map(num).join(' '));
    rings.push('line 0');
    const b = row.SkiRunBinding || {};
    tsv.push([id, row.prefab, buffer.elements.length, row.SkiRunName?.m_Index ?? '', b.m_PaidAmount ?? '', b.m_Flags ?? '', treesByRun.get(row.entity) || 0].join('\t'));
}
if (truncated) throw new Error(`${truncated} ring(s) came back cut: raise bufferLimit`);

mkdirSync(outDir, { recursive: true });
writeFileSync(join(outDir, `${set}.rings`), rings.join('\n') + '\n');
writeFileSync(join(outDir, `${set}.tsv`), tsv.join('\n') + '\n');
console.log(`dump-rings: ${tsv.length - 1} bound run(s) of ${runs.count}, ${trees.count} member tree(s) -> ${join(outDir, set)}.rings`);
