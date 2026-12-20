#!/usr/bin/env node
// game-exit.mjs: the exit code of the last Cities2 process, read from Steam's own log (R15). A silent game exit leaves no WER event, no dump
// and no log line, but Steam writes `AppID 949230 no longer tracking PID <pid>, exit code <code>` into gameprocess_log.txt a few seconds
// after the process is gone. The code names the class at once: 0 = quit, -1 = killed, 0xC0000005 = a native fault (access violation)
// inside the game process. The 2026-12-06 slot 9 exit (docs/research/1.1/R15-EXIT-REPORT.md) was found this way, by hand.
//
//   node tools/testbridge/game-exit.mjs [--pid <n>] [--wait <s>] [--since <ISO time>] [--json]
//     --pid    the process to report (default: the newest line). With --wait, polls until that PID has a line. Only a line after
//              Steam's last "adding PID <pid>" line counts: Windows reuses PIDs, and an older process with the same PID has its own line.
//     --wait   how long to poll for the line (default 0: read once). Steam writes it 2-10 s after the exit.
//     --since  ignore lines older than this time (default: no limit).
// Exit: 0 the process quit clean (code 0), 1 no line found, 3 NATIVE FAULT (0xC...), 4 killed (-1), 5 another non-zero code.
// Other scripts import { lastExit, describeExit }. Override the log path with SRM_STEAM_GAMEPROCESS_LOG.
import fs from 'node:fs';
import path from 'node:path';
import { pathToFileURL } from 'node:url';

const APP_ID = '949230';

export function logPath() {
  if (process.env.SRM_STEAM_GAMEPROCESS_LOG) return process.env.SRM_STEAM_GAMEPROCESS_LOG;
  const pf = process.env['ProgramFiles(x86)'] || 'C:\\Program Files (x86)';
  return path.join(pf, 'Steam', 'logs', 'gameprocess_log.txt');
}

const FAULTS = {
  0xC0000005: 'ACCESS VIOLATION (a native fault: bad memory read or write inside the game process)',
  0xC0000409: 'FAST FAIL / stack buffer overrun (a native fault)',
  0xC00000FD: 'STACK OVERFLOW (a native fault)',
  0xC0000374: 'HEAP CORRUPTION (a native fault)',
  0xC000001D: 'ILLEGAL INSTRUCTION (a native fault)',
  0xC0000094: 'INTEGER DIVIDE BY ZERO (a native fault)',
  0xC0000096: 'PRIVILEGED INSTRUCTION (a native fault)',
};

/** Classifies an exit code (signed int as Steam prints it). */
export function describeExit(code) {
  const u = code >>> 0;
  const hex = '0x' + u.toString(16).toUpperCase().padStart(8, '0');
  if (code === 0) return { kind: 'quit', hex, text: 'exit code 0: the game quit clean', exit: 0 };
  if (code === -1) return { kind: 'killed', hex, text: 'exit code -1: the process was killed (Stop-Process, Task Manager, a crash helper), not a native fault', exit: 4 };
  if (u >= 0xC0000000 && u <= 0xCFFFFFFF) {
    return { kind: 'fault', hex, text: `exit code ${hex} (${code}): ${FAULTS[u] || 'a native fault (NTSTATUS error code)'}`, exit: 3 };
  }
  if (u === 0xE0434352) return { kind: 'fault', hex, text: `exit code ${hex}: an unhandled .NET exception ended the process`, exit: 3 };
  return { kind: 'other', hex, text: `exit code ${code} (${hex}): not a known class, read it by hand`, exit: 5 };
}

/** The newest `no longer tracking` line of the game (optionally one PID, optionally not older than `since`), or null. With a PID, a
 *  line before Steam's last `adding PID <pid>` line belongs to an older process with the same PID and does not count. */
export function lastExit({ pid = null, since = null } = {}) {
  let text;
  try {
    text = fs.readFileSync(logPath(), 'utf8');
  } catch {
    return null;
  }
  const re = new RegExp(`^\\[(\\d{4}-\\d\\d-\\d\\d \\d\\d:\\d\\d:\\d\\d)\\] AppID ${APP_ID} no longer tracking PID (\\d+), exit code (-?\\d+)\\s*$`);
  const started = new RegExp(`^\\[[^\\]]+\\] AppID ${APP_ID} adding PID (\\d+) as a tracked process`);
  let found = null;
  for (const line of text.split(/\r?\n/)) {
    const a = pid != null ? started.exec(line) : null;
    if (a && Number(a[1]) === Number(pid)) {
      found = null;   // a new process with this PID: every earlier exit line of the PID is another process
      continue;
    }
    const m = re.exec(line);
    if (!m) continue;
    const time = new Date(m[1].replace(' ', 'T'));
    if (since && time < since) continue;
    if (pid != null && Number(m[2]) !== Number(pid)) continue;
    found = { time: m[1], pid: Number(m[2]), code: Number(m[3]), ...describeExit(Number(m[3])) };
  }
  return found;
}

/** One line for logs and summaries. A fault is shouted so it cannot be missed. */
export function exitLine(e) {
  if (!e) return 'GAME-EXIT: no "no longer tracking" line found in ' + logPath();
  const head = `GAME-EXIT pid ${e.pid} at ${e.time}: ${e.text}`;
  return e.kind === 'fault' ? `!!! ${head} !!! NATIVE FAULT: archive Player-prev.log, Mod.log and UI.log before the next launch` : head;
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function main() {
  const args = process.argv.slice(2);
  const opt = (n, d) => { const i = args.indexOf('--' + n); return i >= 0 ? args[i + 1] : d; };
  const pid = opt('pid', null);
  const since = opt('since', null) ? new Date(opt('since')) : null;
  const waitMs = 1000 * Number(opt('wait', '0'));
  const t0 = Date.now();
  let e = lastExit({ pid, since });
  while (!e && Date.now() - t0 < waitMs) {
    await sleep(1000);
    e = lastExit({ pid, since });
  }
  if (args.includes('--json')) console.log(JSON.stringify(e));
  else console.log(exitLine(e));
  process.exit(e ? e.exit : 1);
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) await main();
