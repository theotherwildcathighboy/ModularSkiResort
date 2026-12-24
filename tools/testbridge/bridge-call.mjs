#!/usr/bin/env node
// bridge-call.mjs: one bridge call from a script, over the same path the gameface MCP's game_eval uses (Chrome DevTools Protocol on the
// Gameface debug port, Runtime.evaluate). For runners such as tools/loadcheck.ps1. Node 22+ (global fetch and WebSocket), no packages.
//
// By hand or in a new script use br.mjs (short arguments, several calls in one process). The connection itself is cdp.mjs.
//
// Arguments are base64 (UTF-8) so PowerShell 5.1 cannot strip the quotes of a JSON string on the way to a native command.
//   --op <b64 json>        engine.call("skitest.cmd", json); prints the bridge's reply (a JSON string) as is.
//   --js <b64 expression>  evaluates the expression (a value or a promise); prints {"ok":true,"value":...} or {"ok":false,"error":...}.
//   --inject <file>        evaluates the file (tools/testbridge/helpers.js) unless window.__st already exists (--force: always); prints {"ok":true,"injected":bool}.
//   --timeout <s>          how long to wait for a promise (default 60).
//   --host, --port         default localhost:9444 (GAMEFACE_HOST / GAMEFACE_PORT). --retry <n>: connect again n times, 5 s apart.
// Exit: 0 ok, 1 the call failed or timed out, 2 the game's debug port does not answer (the reply then carries gameExit: the newest
// Steam exit line of the game, see game-exit.mjs; it describes the LAST process, so it is only the cause when that process is the one you used).
import fs from 'node:fs';
import { lastExit, exitLine } from './game-exit.mjs';
import { connect, pageExpression, PortError } from './cdp.mjs';

const args = process.argv.slice(2);
const opt = (name, def) => { const i = args.indexOf('--' + name); return i >= 0 ? args[i + 1] : def; };
const b64 = (s) => (s == null ? null : Buffer.from(s, 'base64').toString('utf8'));
const host = opt('host', process.env.GAMEFACE_HOST || 'localhost');
const port = opt('port', process.env.GAMEFACE_PORT || '9444');
const timeoutMs = 1000 * Number(opt('timeout', '60'));
const retries = Math.max(0, Number(opt('retry', '0')) || 0);

function out(obj, code) {
  process.stdout.write((typeof obj === 'string' ? obj : JSON.stringify(obj)) + '\n');
  process.exit(code);
}

async function open() {
  try {
    return await connect({ host, port, retries, onRetry: (n, e) =>
      process.stderr.write(`bridge-call: debug port ${host}:${port} does not answer (${e.message}); retry ${n} of ${retries} in 5 s\n`) });
  } catch (e) {
    if (!(e instanceof PortError)) throw e;
    // R15: say how the game process ended when it is gone (Steam's exit code; a native fault 0xC0000005 is shouted).
    const gx = lastExit();
    out({ ok: false, error: e.message, gameExit: exitLine(gx), gameExitKind: gx ? gx.kind : null }, 2);
  }
}

const page = await open();
try {
  if (opt('op') != null) {
    const json = b64(opt('op'));
    JSON.parse(json); // fail early on a malformed request
    const reply = await page.opText(json, timeoutMs);
    page.close();
    out(reply, 0);
  } else if (opt('js') != null) {
    const v = await page.awaitExpression(pageExpression(b64(opt('js'))), timeoutMs);
    page.close();
    let value = v;
    try { value = JSON.parse(v); } catch { /* a plain string */ }
    out({ ok: true, value }, 0);
  } else if (opt('inject') != null) {
    const has = await page.evaluate(`typeof window.__st === 'function'`);
    const force = args.includes('--force');   // re-evaluate even when the helpers are there (a changed helpers.js reaches a running page)
    if (!has || force) await page.evaluate(fs.readFileSync(opt('inject'), 'utf8') + '\n;1');
    page.close();
    out({ ok: true, injected: !has || force }, 0);
  } else {
    page.close();
    out({ ok: false, error: 'pass --op, --js or --inject' }, 1);
  }
} catch (e) {
  try { page.close(); } catch { /* closing */ }
  out({ ok: false, error: e.message }, 1);
}
