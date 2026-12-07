'use strict';
// docs-root.js: where the git-ignored docs/ folder lives, for the gates that scan it (check-ste, check-us-english).
// docs/ is git-ignored, so it exists only in the main checkout. A linked worktree has none. Order of choice:
//   1. --docs-root=<dir> on the command line (the folder that holds PIPELINE.md, GLOSSARY.md and so on),
//   2. <repo>/docs when it exists (the main checkout: behavior unchanged),
//   3. <main checkout>/docs, where the main checkout is the parent of `git rev-parse --git-common-dir`,
//   4. <repo>/docs (absent: the gate skips docs, as before).
const fs = require('fs');
const path = require('path');
const cp = require('child_process');

function resolveDocsRoot(repo, argv) {
  const flag = (argv || process.argv.slice(2)).find((a) => a.startsWith('--docs-root='));
  if (flag) return path.resolve(flag.slice('--docs-root='.length));
  const own = path.join(repo, 'docs');
  if (fs.existsSync(own)) return own;
  const r = cp.spawnSync('git', ['rev-parse', '--git-common-dir'], { cwd: repo, encoding: 'utf8' });
  if (r.status === 0 && r.stdout.trim()) {
    const common = path.resolve(repo, r.stdout.trim());
    const main = path.join(path.dirname(common), 'docs');
    if (path.basename(common) === '.git' && fs.existsSync(main)) return main;
  }
  return own;
}

module.exports = { resolveDocsRoot };

if (require.main === module && process.argv.includes('--self-test')) {
  const assert = require('assert');
  const repo = path.resolve(__dirname, '..');
  assert.strictEqual(resolveDocsRoot(repo, ['--docs-root=C:/x/docs']), path.resolve('C:/x/docs'));
  const d = resolveDocsRoot(repo, []);
  assert.ok(path.basename(d) === 'docs');
  console.log(`docs-root --self-test: PASS (${d})`);
}
