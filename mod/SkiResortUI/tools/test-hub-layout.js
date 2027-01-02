/*
* tools/test-hub-layout.js - the "never a scrollbar" layout test. It uses no npm package. Node's own WebSocket (Node 22) talks the
* DevTools protocol to a headless Chrome (else Edge). The test starts that browser here with a throw-away profile. It deploys
* nothing and writes nothing outside --shots=<dir>.
*
* The test starts the harness (harness/serve.js on a free port). It opens the harness at 1920x1080, 2560x1440 and 3840x2160 with
* the game's rem rule. There it runs harness/layout-check.js (window.SkiLayout.run) for every view x fold x page x build tab x overlay
* at text scale 1.0 and 1.25. Both are CSS variables, as the game's applyTextScale sets them. The test FAILS (exit 1) on any case
* with one of these faults:
*   - content overflows its box (the Scrollable would show its bar)
*   - a header does not fit
*   - more than one Buildings tile row
*   - text is cut short or runs past the panel, with every build tile hovered in turn (shrink-to-fit classes and player-chosen
*     names are excepted)
*   - (round 624) a tooltip icon key row passes its box, or a number stands apart from its unit (an ASCII space before a hubRules
*     UNIT_WORDS entry) in the panel or a tooltip: harness/layout-check.js tipPass hovers every row of the Attraction view (each fold
*     open in turn) and the six tiles, at text scale 1, 1.25 and 1.5
*   - (1.0.4 price edges) the Finances view's price controls at their edges (harness/layout-check.js edgePass, text scale 1 and 1.25,
*     season plan locked and not): after each slider end, month chip and "Use the default" click, the same page and first row, the same
*     rows, the edited control in place, an end thumb still live, no overflow. --edges-only runs just that pass.
*   - (wave 4, 2026-12-04 slot) the trail map panel at every size and text scale 1 and 1.25: a scroll track (in Chrome, or in the
*     Gameface pixel-snap model of harness/layout-check.js mapPass) or a cut legend / count row. --map-only runs just that pass.
* Before the browser runs, the test checks a stylesheet rule. The note classes (NOTE_CLASSES) wrap. Every other class that cuts text with an
* ellipsis is a written decision (CUT_DECIDED). So a new one-line note with an ellipsis fails at once.
* The Runs and Lifts views are the exception. They list every row and may scroll (their list carries class listAll). For them
* the check fails on a drawn pager row instead.
*
* The test needs `npm run build` first (it mounts build/SkiResortMod.mjs). It also needs network access for the React UMD scripts
* that the harness loads from cdnjs.
*
* Speed (4 workers beside the running game: 1080 alone 108 to 269 s, the full check 350 to 674 s): the check and the tooltip pass run in units of one size x
* scenario x text scale, spread over --workers headless browsers (DEFAULT_WORKERS), and the report merges them in the serial order
* (runSharded). layout-check.js settle() waits for a quiet page instead of fixed timers, and FAST_FRAMES gives it frames without the 60 Hz wait. Only one run at a time on this machine (the
* LOCK file in %TEMP%): a second run waits for it.
* Usage:   node tools/test-hub-layout.js [--verbose]                    # the full check: 3 sizes, the gate before a release / merge
*          node tools/test-hub-layout.js --quick [--scenario=<regex>]   # 1080 only (the tightest window), for iteration in a round
*            --height=1080|1440|2160   one size     --scenario=<regex>   only the scenarios it matches (case-insensitive; a partial run)
*            --workers=<n>   browsers in parallel  --no-wait   fail (exit 3) when another run holds the lock, instead of waiting
*            --fixed-settle, --real-frames   to cross-check: fixed waits in settle(), the browser's own 60 Hz frames (20 times slower)
*            --scales=1,1.25,1.5   the check's text scales (default 1,1.25)
*            --map-fixtures   only the trail map pass's own fault fixtures (r11: each slot 5 defect rebuilt in the page must FAIL mapPass); --cards-only   only cardPass: the cards beside the game's panel
*          node tools/test-hub-layout.js --shots=<dir> [--before | --list=t142 | --list=intuitive | --list=merge | --list=merge2 | --list=tips | --list=icons | --list=icons2 | --list=tiers | --list=polish | --list=r1f | --list=r2b | --list=plantext | --list=r2hub | --list=r2fix | --list=r2views | --list=r3sliders | --list=r3price | --list=l3 | --list=t6map | --list=wave4map | --list=t328map | --list=r304 | --list=t337map | --list=hubui | --list=hubui2 | --list=hublife | --list=hubfix | --list=pano | --list=seats | --list=export | --list=s3map | --list=t353c | --list=r12s7 | --list=t355a | --list=r14 | --list=r15hz | --list=r23hub | --list=r25dock | --list=t355c | --list=t352f | --list=r15b7 | --list=r17 | --list=r29 | --list=r30 | --list=r31 | --list=r32 | --list=r33 | --list=r34 | --list=r36 | --list=r37 | --list=r47 | --list=r65 | --list=r103 | --list=r111 | --list=r114 | --list=r122 | --list=r126 | --list=r133 | --list=r141 | --list=r143 | --list=r146 | --list=r210 | --list=r214 | --list=r219 | --list=r277 | --list=r362 | --list=legend | --list=areas | --list=largest | --list=r369 | --list=morning [--only=<regex>] [--probe]]   # the harness screenshots listed in SHOTS / BEFORE / T142
* The harness is not the game's chrome (harness/README.md). The panel frame is a stand-in. So the report prints the smallest slack
* (rem of content height left) next to the verdict.
*/
"use strict";
const { spawn } = require("child_process");
const fs = require("fs");
const os = require("os");
const path = require("path");
const net = require("net");
const http = require("http");

const ROOT = path.resolve(__dirname, "..");
const SIZES = [[1920, 1080], [2560, 1440], [3840, 2160]];
// Workers: with FAST_FRAMES a page computes and no longer waits, so the threads (16 on the build machine) are the limit, then RAM: 12
// workers take about 5 GB. The default keeps 12 and fewer when free RAM is short (WORKER_GB each, FREE_GB_KEEP left over) or a game runs
// (the machine rule in CLAUDE.md: one light background job while a game runs). --workers=<n> overrides both.
const DEFAULT_WORKERS = 12, WORKER_GB = 0.45, FREE_GB_KEEP = 6, GAME_WORKERS = 2;
function gameRunning() {
  if (process.platform !== "win32") return null;
  try {
    const out = require("child_process").execFileSync("tasklist", ["/FO", "CSV", "/NH"], { encoding: "utf8", timeout: 5000 });
    const m = /^"(Cities2|bf6|battlefield)[^"]*.exe"/im.exec(out);
    return m ? m[1] : null;
  } catch { return null; }
}
function defaultWorkers() {
  const game = gameRunning();
  if (game) return { n: GAME_WORKERS, why: `${game} runs: ${GAME_WORKERS} workers (--workers=<n> overrides)` };
  const freeGb = os.freemem() / 2 ** 30;
  const n = Math.max(1, Math.min(DEFAULT_WORKERS, Math.floor((freeGb - FREE_GB_KEEP) / WORKER_GB)));
  return { n, why: n < DEFAULT_WORKERS ? `${freeGb.toFixed(1)} GB free RAM: ${n} workers (--workers=<n> overrides)` : "" };
}
const PLAYER_NAMES = new Set(["infoValueName", "areaNameText", "rowName", "overlayItemName", "areaItemName", "lodgeNameLabel", "todayName", "mapMoreDiscName", "mapAreaText", "mapViewName"]);   // todayName: 1.1 Today card, a lift name; mapMoreDiscName: r17, a trail map number key row's trail name (one fixed line, the whole name in the row's tooltip)
// Decided ellipsis classes whose line may hold a name the player chose (a lift or run name in a problem line). Its cut is allowed only
// when the cut line holds a name of the scenario: the name's length is the player's, and the tooltip has the whole text. Round 624: the
// harness used to wrap every LocText in a <span> (the game renders a bare text node, index.js@434221), and the span hid every cut of a
// placeholder sentence from this check. LocText now renders as in the game, so the check sees them, and this keeps the old meaning.
const NAME_LINES = new Set(["liftPlate", "problemText", "todayEventText"]);

// Notes wrap, never cut (2026-11-02 round 2: the Guests view's ticket note showed half its sentence and an ellipsis in game). A note
// class must not carry white-space: nowrap, text-overflow: ellipsis, or a fixed height with overflow hidden. It keeps a min-height.
const NOTE_CLASSES = ["note1", "note2", "subLine"];
// Besides the shrink-to-fit classes and PLAYER_NAMES, every other class that cuts text with an ellipsis is a decision. It is written
// here with its reason. A new ellipsis class fails until it is a note (wrap) or listed here. The cut-text check still fails any of them whose
// text is cut in a scenario.
const CUT_DECIDED = {
  statusText: "the header's status sentence beside its hint, one line by design",
  statusHint: "one status word beside the status sentence (Thawing, Powder day)",
  statusCond: "the status chip's condition word (Thawing, Powder day) in its fixed place before the snow pair, one line by design",
  problemText: "a problem band row, one line each; may hold lift or run names; its tooltip has the whole text",
  todayEventText: "a Today card event (1.1 H-C), one line each beside its time; may hold a lift or trail name the player chose",
  infoLabel: "a data row's label beside its value (fixed row height, pager math)",
  infoLabelText: "a data row's label beside its value (fixed row height, pager math)",
  flagText: "a short flag word after a row label",
  liftLine2: "a lift row's second line (names, state) in a list of fixed rows",
  liftPlate: "a lift's name on its plate, one line in a list of fixed rows; the player chose the name (as rowName had it)",
  liftLine2Main: "the left part of a lift row's second line (liftLine2's text) beside the right-aligned last ride time, fixed rows (T6)",
  mapTitle: "the trail map panel's one-line title, \"Trail map: \" and an area name the player chose (T6)",
  mapAreaLabel: "a row label of the card that changes a trail map area; over the list it is the picked lift's name, which the player chose",
  buildStatusLine: "the build footer's one status line; every tile is hovered in turn and the fullest line is reported",
  dockFact: "r25: a dock option row's value (a cost, a fact, the picked trail's name the player chose) in the fixed-height dock; the tile's tooltip has the whole fact",
  loadLinkName: "a trail link in the row for several large avalanches, a name the player chose; the click opens the trail's card with the whole name",
  pagerLabel: "the pager's next-page button shows the fixed name of the part that page starts in, one line in the pinned pager row (fixed height, pager math)",
};

/** The top-level single-class rules of hub.module.scss: class -> rule body. */
function styleRules() {
  const rules = {};
  let current = null;
  for (const line of fs.readFileSync(path.join(ROOT, "src", "hub", "hub.module.scss"), "utf8").split(/\r?\n/)) {
    const m = /^\.([A-Za-z0-9]+)\s*\{/.exec(line);
    if (m) { current = m[1]; rules[current] = (rules[current] || ""); continue; }
    if (/^\}/.test(line)) { current = null; continue; }
    if (current) rules[current] += line + "\n";
  }
  return rules;
}

/** Static half of the cut-text rule. Notes wrap. Any other ellipsis class is decided (CUT_DECIDED, shrink, player names). */
function styleFailures() {
  const rules = styleRules();
  const shrinks = shrinkClasses();
  const fails = [];
  for (const c of NOTE_CLASSES) {
    const body = rules[c];
    if (body === undefined) { fails.push(`note class .${c} is missing from hub.module.scss`); continue; }
    if (/white-space:\s*nowrap/.test(body)) fails.push(`note class .${c} has white-space: nowrap (a note wraps)`);
    if (/text-overflow:\s*ellipsis/.test(body)) fails.push(`note class .${c} cuts with an ellipsis (a note wraps)`);
    if (/(^|\n)\s*height:/.test(body) && /overflow:\s*hidden/.test(body)) fails.push(`note class .${c} has a fixed height with overflow hidden (use min-height)`);
  }
  for (const [c, body] of Object.entries(rules)) {
    if (!/text-overflow:\s*ellipsis/.test(body)) continue;
    if (NOTE_CLASSES.includes(c) || shrinks.has(c) || PLAYER_NAMES.has(c) || CUT_DECIDED[c]) continue;
    fails.push(`.${c} cuts text with an ellipsis and is undecided: make it wrap (a note) or add it to CUT_DECIDED with the reason`);
  }
  return fails;
}

/** hubRules UNIT_WORDS (the units unitNbsp glues to a number), read from the source for the page's number-unit scan. */
function unitWords() {
  const src = fs.readFileSync(path.join(ROOT, "src", "hub", "hubRules.ts"), "utf8");
  const m = /export const UNIT_WORDS: readonly string\[\] = \[([^\]]*)\]/.exec(src);
  const words = m ? [...m[1].matchAll(/"([^"]+)"/g)].map((x) => x[1]) : [];
  if (words.length < 5) throw new Error("test-hub-layout: UNIT_WORDS not found in src/hub/hubRules.ts");
  return words;
}

/** The hub classes whose rule carries coh-font-fit-mode: shrink. The function reads them from the stylesheet, so a new one needs no list here. */
function shrinkClasses() {
  const set = new Set();
  let current = "";
  for (const line of fs.readFileSync(path.join(ROOT, "src", "hub", "hub.module.scss"), "utf8").split("\n")) {
    const m = /^\.([A-Za-z0-9]+)\b.*\{/.exec(line);
    if (m) current = m[1];
    if (line.includes("coh-font-fit-mode: shrink") && current) set.add(current);
  }
  return set;
}
const BROWSERS = [
  "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe",
  "C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe",
  "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe",
  "C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe",
];

function browserPath() {
  for (const b of BROWSERS) if (fs.existsSync(b)) return b;
  throw new Error("test-hub-layout: no Chrome / Edge found (" + BROWSERS.join(", ") + ")");
}
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
function freePort() {
  return new Promise((res, rej) => {
    const s = net.createServer();
    s.listen(0, "127.0.0.1", () => { const p = s.address().port; s.close(() => res(p)); });
    s.on("error", rej);
  });
}
function getJson(url) {
  return new Promise((res, rej) => {
    http.get(url, (r) => { let d = ""; r.on("data", (c) => (d += c)); r.on("end", () => { try { res(JSON.parse(d)); } catch (e) { rej(e); } }); }).on("error", rej);
  });
}

async function startServer() {
  const port = await freePort();
  const child = spawn(process.execPath, [path.join(ROOT, "harness", "serve.js"), String(port)], { stdio: ["ignore", "pipe", "pipe"] });
  await new Promise((res) => { child.stdout.once("data", res); setTimeout(res, 2000); });
  return { port, child };
}

// One run at a time on this machine (2026-11-09): two runs halve each other's speed. The lock is a file in %TEMP% that holds the
// owner's pid. A run waits for it (--no-wait: fail at once, exit 3). A lock whose pid is gone is stale and taken over.
const LOCK = path.join(os.tmpdir(), "skiresort-test-hub-layout.lock");
const LOCK_WAIT_MS = 45 * 60 * 1000;
function pidAlive(pid) { try { process.kill(pid, 0); return true; } catch (e) { return e.code === "EPERM"; } }
async function takeLock(noWait) {
  const me = JSON.stringify({ pid: process.pid, since: new Date().toISOString(), cwd: ROOT });
  const t0 = Date.now();
  let told = false;
  for (;;) {
    try { fs.writeFileSync(LOCK, me, { flag: "wx" }); break; } catch (e) { if (e.code !== "EEXIST") throw e; }
    let held = null;
    try { held = JSON.parse(fs.readFileSync(LOCK, "utf8")); } catch { /* being written or removed: look again */ }
    if (held && !pidAlive(held.pid)) { try { fs.unlinkSync(LOCK); } catch { /* another waiter took it over first */ } continue; }
    const who = held ? `pid ${held.pid} since ${held.since} in ${held.cwd}` : "another run";
    if (noWait) throw Object.assign(new Error(`test-hub-layout: another run holds the lock (${who}); ${LOCK}. Run again when it ends, or drop --no-wait to wait.`), { exitCode: 3 });
    if (Date.now() - t0 > LOCK_WAIT_MS) throw Object.assign(new Error(`test-hub-layout: waited ${LOCK_WAIT_MS / 60000} min for the lock (${who}); ${LOCK}`), { exitCode: 3 });
    if (!told) { console.log(`test-hub-layout: waiting for another run to end (${who}). --no-wait fails at once instead.`); told = true; }
    await sleep(1000);
  }
  const release = () => { try { if (JSON.parse(fs.readFileSync(LOCK, "utf8")).pid === process.pid) fs.unlinkSync(LOCK); } catch { /* gone */ } };
  process.on("exit", release);
  return release;
}

/** A headless browser with one page, driven over CDP. */
async function startBrowser() {
  const port = await freePort();
  const profile = fs.mkdtempSync(path.join(os.tmpdir(), "hub-layout-"));
  const child = spawn(browserPath(), ["--headless=new", "--disable-gpu", "--hide-scrollbars", "--no-first-run", "--no-default-browser-check",
    "--force-device-scale-factor=1", `--remote-debugging-port=${port}`, `--user-data-dir=${profile}`, "about:blank"], { stdio: "ignore" });
  let page = null;
  for (let i = 0; i < 100 && !page; i++) {
    await sleep(100);
    try { page = (await getJson(`http://127.0.0.1:${port}/json/list`)).find((t) => t.type === "page"); } catch { /* not up yet */ }
  }
  if (!page) { child.kill(); throw new Error("test-hub-layout: the headless browser did not open its DevTools port"); }
  const ws = new WebSocket(page.webSocketDebuggerUrl);
  await new Promise((res, rej) => { ws.onopen = res; ws.onerror = rej; });
  let id = 0;
  const pending = new Map();
  const events = [];
  ws.onmessage = (m) => {
    const msg = JSON.parse(typeof m.data === "string" ? m.data : m.data.toString());
    if (msg.id && pending.has(msg.id)) { const p = pending.get(msg.id); pending.delete(msg.id); msg.error ? p.rej(new Error(JSON.stringify(msg.error))) : p.res(msg.result); }
    else if (msg.method) events.push(msg);
  };
  const send = (method, params) => new Promise((res, rej) => { const i = ++id; pending.set(i, { res, rej }); ws.send(JSON.stringify({ id: i, method, params: params || {} })); });
  const close = () => { try { ws.close(); } catch { /* ignore */ } child.kill(); setTimeout(() => { try { fs.rmSync(profile, { recursive: true, force: true }); } catch { /* locked */ } }, 500); };
  await send("Page.enable");
  await send("Runtime.enable");
  return { send, close, events };
}

// Frames for the check: a page waits for the next drawn frame 1300 to 1900 times per unit, and 25 of a unit's 27 s were that wait (the headless
// browser draws at 60 Hz whatever its flags say). So the check's pages get their frame callbacks as the next task, after a layout. The order of
// callbacks, tasks and layouts is the same, and so is the report. Screenshots and --pager-trace keep the browser's own frames, and so does
// --real-frames, to cross-check a doubt.
const FAST_FRAMES = `(() => {
  let queue = [], id = 0, asked = false;
  const next = new MessageChannel();
  next.port1.onmessage = () => {
    asked = false;
    const batch = queue; queue = [];
    if (document.body) void document.body.offsetHeight;
    const now = performance.now();
    for (const x of batch) if (!x.off) { try { x.f(now); } catch (e) { setTimeout(() => { throw e; }); } }
  };
  window.requestAnimationFrame = (f) => { queue.push({ id: ++id, f }); if (!asked) { asked = true; next.port2.postMessage(0); } return id; };
  window.cancelAnimationFrame = (i) => { for (const x of queue) if (x.id === i) x.off = true; };
})()`;

async function open(b, url, w, h) {
  await b.send("Emulation.setDeviceMetricsOverride", { width: w, height: h, deviceScaleFactor: 1, mobile: false });
  await b.send("Page.navigate", { url });
  // Wait for the harness to mount the bundle (its status line names the bundle stamp)
  for (let i = 0; i < 300; i++) {
    await sleep(100);
    const r = await b.send("Runtime.evaluate", { expression: "(document.getElementById('status')||{}).textContent||''", returnByValue: true });
    const s = r.result.value || "";
    if (/^bundle /.test(s)) return;
    if (/^failed/.test(s)) throw new Error("harness: " + s);
  }
  throw new Error("harness did not mount the bundle in 30 s (network for cdnjs? build/ present?)");
}

async function evalAsync(b, expr, timeoutMs) {
  const r = await Promise.race([
    b.send("Runtime.evaluate", { expression: expr, awaitPromise: true, returnByValue: true }),
    sleep(timeoutMs).then(() => { throw new Error("timeout: " + expr.slice(0, 60)); }),
  ]);
  if (r.exceptionDetails) throw new Error("page exception: " + JSON.stringify(r.exceptionDetails).slice(0, 400));
  return r.result.value;
}

const BIG = "Big resort (long name, 30 runs, 12 lifts, 5 unfinished)";
const FIELD = "Field case: 1 complete lift, 4 unfinished";
const ASH = "Ash Flat (runs, lifts, problems)";
const SHOTS = [
  // [file, height, params]
  ["quick-runs-open-1080", 1080, { scenario: "Quick runs open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],
  ["resort-planner-plan-1080", 1080, { scenario: "Resort Planner plan, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],
  ["resort-planner-plan-eu-1080", 1080, { scenario: "Resort Planner plan, European grading, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],   // T162 rev. 2
  ["resort-planner-plan-1440-fs125", 1440, { scenario: "Resort Planner plan, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", fs: 1.25 }],
  ["resort-planner-lifts-building-1080", 1080, { scenario: "Resort Planner lifts, queue building (every row state), Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],   // R1-d
  ["resort-planner-lifts-stopping-1080", 1080, { scenario: "Resort Planner lifts, queue stopping (planner open), Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],
  ["resort-planner-lifts-idle-1080", 1080, { scenario: "Resort Planner lifts, idle with a refusal and a notice, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],
  ["quick-runs-building-1080", 1080, { scenario: "Quick runs building, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],
  ["quick-runs-planting-1080", 1080, { scenario: "Quick runs planting, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],
  ["start-card-1080", 1080, { scenario: "connected, empty city" }],
  ["header-long-name-1080", 1080, { scenario: BIG, view: 8 }],
  ["attraction-field-case-1080", 1080, { scenario: FIELD, view: 8 }],
  ["attraction-fold-terrain-1080", 1080, { scenario: ASH, view: 8, fold: 0 }],
  ["attraction-field-case-1440-fs125", 1440, { scenario: FIELD, view: 8, fs: 1.25 }],
  ["area-list-open-1080", 1080, { scenario: ASH, view: 8, areas: 1 }],
  ["problems-popover-1440", 1440, { scenario: BIG, view: 8, problems: 1 }],
  ["runs-all-1440", 1440, { scenario: BIG, view: 1 }],
  ["lifts-all-1080", 1080, { scenario: BIG, view: 2 }],
  ["guests-fold-tickets-2160", 2160, { scenario: ASH, view: 4, fold: 2 }],
  ["finances-fold-costs-2160-fs125", 2160, { scenario: ASH, view: 5, foldText: "^Income", fs: 1.25 }],
  ["history-1440-fs125", 1440, { scenario: ASH, view: 6, fs: 1.25 }],
  ["buildings-tab-1080", 1080, { scenario: ASH, view: 8, tab: "buildings" }],
  ["lifts-tab-generator-1080", 1080, { scenario: ASH, view: 8, tab: "lifts" }],
  ["lifts-tab-generator-1440-fs125", 1440, { scenario: ASH, view: 8, tab: "lifts", fs: 1.25 }],
  ["buildings-tab-2160-fs125", 2160, { scenario: ASH, view: 8, tab: "buildings", fs: 1.25 }],
  ["runs-tab-1080", 1080, { scenario: ASH, view: 8, tab: "runs" }],                       // 2026-10-24: no grading chip (the Cat track tile opens the tool)
  ["runs-tab-1440-fs125", 1440, { scenario: ASH, view: 8, tab: "runs", fs: 1.25 }],
  ["problem-lift-bend-1080", 1080, { scenario: "Ash Flat (runs, lifts, problems), a lift bend", view: 8 }],   // code 30 LiftBend
  ["problem-low-span-1080", 1080, { scenario: "Ash Flat (runs, lifts, problems), a low span", view: 8 }],   // code 32 LiftLowSpan
  ["problem-fold-low-span-1080", 1080, { scenario: "Ash Flat (runs, lifts, problems), four lifts without power and a low span", view: 8 }],   // 588 f
];
const BEFORE = [
  ["before-attraction-field-case-1080", 1080, { scenario: FIELD, view: 8 }],
  ["before-attraction-field-case-1080-uncut", 1080, { scenario: FIELD, view: 8, free: 1 }],
  ["before-attraction-field-case-1440-fs125-uncut", 1440, { scenario: FIELD, view: 8, fs: 1.25, free: 1 }],
  ["before-header-long-name-1080", 1080, { scenario: BIG, view: 8 }],
  ["before-buildings-tab-1080", 1080, { scenario: ASH, view: 8, tab: "buildings" }],
  ["before-guests-2160-uncut", 2160, { scenario: ASH, view: 4, free: 1 }],
];

// T142 whole-hub text round (2026-10-24): every view top-down, its folds, and the tooltips the round reworded. `hover` = the
// start of an element's visible text inside the panel. The smallest such element gets a real mouse move (CDP), so the stand-in
// Tooltip opens and the crop grows to hold it. `--list=t142` picks this list.
const T142 = [
  ["attraction-1080", 1080, { scenario: ASH, view: 8 }],
  ["attraction-fold0-1080", 1080, { scenario: ASH, view: 8, fold: 0 }],
  ["attraction-fold1-1080", 1080, { scenario: ASH, view: 8, fold: 1 }],
  ["attraction-fold2-1080", 1080, { scenario: ASH, view: 8, fold: 2 }],
  ["attraction-field-1080", 1080, { scenario: FIELD, view: 8 }],
  ["attraction-big-problems-1440", 1440, { scenario: BIG, view: 8, problems: 1 }],
  ["runs-1080", 1080, { scenario: ASH, view: 1 }],
  ["lifts-1080", 1080, { scenario: ASH, view: 2 }],
  ["guests-1080", 1080, { scenario: ASH, view: 4 }],
  ["guests-fold0-1080", 1080, { scenario: ASH, view: 4, fold: 0 }],
  ["guests-fold1-1080", 1080, { scenario: ASH, view: 4, fold: 1 }],
  ["guests-fold2-1080", 1080, { scenario: ASH, view: 4, fold: 2 }],
  ["finances-1080", 1080, { scenario: ASH, view: 5 }],
  ["finances-fold0-1080", 1080, { scenario: ASH, view: 5, foldText: "^Income" }],
  ["finances-fold1-1080", 1080, { scenario: ASH, view: 5, fold: 1 }],
  ["history-1080", 1080, { scenario: ASH, view: 6 }],
  ["history-1440-fs125", 1440, { scenario: ASH, view: 6, fs: 1.25 }],
  ["tab-buildings-1080", 1080, { scenario: ASH, view: 8, tab: "buildings" }],
  ["tab-lifts-1080", 1080, { scenario: ASH, view: 8, tab: "lifts" }],
  ["tab-runs-1080", 1080, { scenario: ASH, view: 8, tab: "runs" }],
  ["tip-status-1080", 1080, { scenario: ASH, view: 8, hover: "Open" }],
  ["tip-attraction-tile-1080", 1080, { scenario: ASH, view: 0, hover: "Overview" }],
  ["tip-history-attraction-1080", 1080, { scenario: ASH, view: 6, hover: "Attraction" }],
  // B7b: the Attraction strip switched on, the pointer on a winter month (strip plot = the last plot of the view, x = share of width)
  ["tip-history-strip-snow-1080", 1080, { scenario: ASH, view: 6, click: "Attraction", hoverPlot: 0.72 }],
  ["tip-history-strip-snow-byseason-1080", 1080, { scenario: ASH, view: 6, click: "Attraction", clickRange: "By season", hoverPlot: 0.5 }],
];

// 2026-11-02 intuitiveness pass: every view top-down at 1080 (the tightest window), the build tabs, the band popover, the start card and the
// field screen that ran off the panel. `--list=intuitive` picks this list. Two builds render the before / after sets.
const F1102 = "Field 2026-11-02: closed, no lift";
const INTUITIVE = [
  ["01-field-guests", 1080, { scenario: F1102, view: 4 }],
  ["01b-field-guests-car-spaces", 1080, { scenario: F1102, view: 3, allFolds: 1 }],
  ["02-field-attraction", 1080, { scenario: F1102, view: 8 }],
  ["03-field-tab-lifts", 1080, { scenario: F1102, view: 8, tab: "lifts" }],
  ["04-attraction", 1080, { scenario: ASH, view: 8 }],
  ["05-attraction-terrain", 1080, { scenario: ASH, view: 8, fold: 0 }],
  ["06-runs", 1080, { scenario: ASH, view: 1 }],
  ["07-lifts", 1080, { scenario: ASH, view: 2 }],
  ["08-guests", 1080, { scenario: ASH, view: 4 }],
  ["09-guests-tickets", 1080, { scenario: ASH, view: 4, fold: 2 }],
  ["10-finances", 1080, { scenario: ASH, view: 5 }],
  ["11-history", 1080, { scenario: ASH, view: 6 }],
  ["12-band-popover", 1080, { scenario: BIG, view: 8, problems: 1 }],
  ["13-tab-buildings", 1080, { scenario: ASH, view: 8, tab: "buildings" }],
  ["14-tab-runs", 1080, { scenario: ASH, view: 8, tab: "runs" }],
  ["15-start-card", 1080, { scenario: "connected, empty city" }],
];

// 2026-11-06 merge discoverability round: the Overview, its Merged buildings fold, the overlay armed, the Buildings tab and the merge card
// Wave 4 trail map (terrain relief, spot heights, the one-box stack): 1080, 4K (2160) and text scale 1.25, North American and European.
// `--list=wave4map` picks this list.
const WAVE4MAP = [
  ["w4map-01-na-1080", 1080, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["w4map-02-eu-1080", 1080, { scenario: "Trail map open, European grading, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["w4map-03-na-2160", 2160, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["w4map-04-eu-2160", 2160, { scenario: "Trail map open, European grading, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["w4map-05-na-1080-fs125", 1080, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: 1.25 }],
  ["w4map-06-eu-2160-fs125", 2160, { scenario: "Trail map open, European grading, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: 1.25 }],
  ["w4map-07-empty-1080", 1080, { scenario: "Trail map empty, Resort 2", view: 1, tab: "runs", whole: 1 }],
];
// T328 trail map relief (contract 74): the smooth terrain image (the harness shows TrailBatch's PNG of the same rule), North American and
// European at 1080 and 2160, text scale 1.25, and the fallback when the image fails (the cells). `--list=t328map` picks this list.
const T328MAP = [
  ["t328-01-na-1080", 1080, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["t328-02-eu-1080", 1080, { scenario: "Trail map open, European grading, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["t328-03-na-2160", 2160, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["t328-04-eu-2160", 2160, { scenario: "Trail map open, European grading, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["t328-05-na-1080-fs125", 1080, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: 1.25 }],
  ["t328-06-eu-2160-fs125", 2160, { scenario: "Trail map open, European grading, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: 1.25 }],
  ["t328-07-fallback-1080", 1080, { scenario: "Trail map open, relief failed, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
];
// T337 trail map polish (contract 75): soft forest stands, the shadow floor, the scale plate, the forest and water legend row, names with
// leader lines, the pending box (plain paper, no old cells) and the fallback. `--list=t337map` picks this list.
const T337MAP = [
  ["t337-01-na-1080", 1080, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["t337-02-eu-1080", 1080, { scenario: "Trail map open, European grading, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["t337-03-na-2160", 2160, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["t337-04-na-1080-fs125", 1080, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: 1.25 }],
  ["t337-05-eu-2160-fs125", 2160, { scenario: "Trail map open, European grading, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: 1.25 }],
  ["t337-06-pending-1080", 1080, { scenario: "Trail map open, relief pending, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["t337-07-fallback-1080", 1080, { scenario: "Trail map open, relief failed, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["t337-08-crowd-1080", 1080, { scenario: "Trail map open, crowded summit, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["t337-09-crowd-2160-fs125", 2160, { scenario: "Trail map open, crowded summit, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: 1.25 }],
];
// T6 trail map (wave-2 slot, 2026-12-04): the map panel beside the hub, whole viewport, at 1080 and 2160. `--list=t6map` picks this list.
const T6MAP = [
  ["t6map-01-open-1080", 1080, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["t6map-02-open-eu-1080", 1080, { scenario: "Trail map open, European grading, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["t6map-03-loading-1080", 1080, { scenario: "Trail map loading, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["t6map-04-empty-1080", 1080, { scenario: "Trail map empty, Resort 2", view: 1, tab: "runs", whole: 1 }],
  ["t6map-05-open-2160", 2160, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["t6map-06-open-1080-fs125", 1080, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: 1.25 }],
  ["t6map-07-open-eu-2160", 2160, { scenario: "Trail map open, European grading, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["t6map-08-open-eu-1080-fs125", 1080, { scenario: "Trail map open, European grading, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: 1.25 }],
];
// beside the info panel (`whole: 1` = the whole game viewport, not the panel crop). `--list=merge` picks this list.
const MERGE = [
  ["merge-01-overview-1080", 1080, { scenario: ASH, view: 8 }],
  ["merge-02-overview-fold-1080", 1080, { scenario: ASH, view: 8, fold: 2 }],
  ["merge-03-overlay-armed-fold-1080", 1080, { scenario: "Ash Flat, merge overlay armed", view: 8, fold: 2 }],
  ["merge-04-tab-buildings-1080", 1080, { scenario: ASH, view: 8, tab: "buildings" }],
  ["merge-05-tab-buildings-armed-1080", 1080, { scenario: "Ash Flat, merge overlay armed", view: 8, tab: "buildings" }],
  ["merge-06-card-viewport-1080", 1080, { scenario: ASH, view: 8, tab: "buildings", whole: 1 }],
  ["merge-07-tile-hover-1080", 1080, { scenario: ASH, view: 8, tab: "buildings", hover: "As lodge" }],
  ["merge-08-card-too-far-1080", 1080, { scenario: "Ash Flat, building card, too far", view: 8, tab: "buildings", whole: 1 }],
  ["merge-09-card-no-geometry-1080", 1080, { scenario: "Ash Flat, building card, no trails yet", view: 8, tab: "buildings", whole: 1 }],
  ["merge-10-tab-buildings-armed-no-geometry-1080", 1080, { scenario: "Ash Flat, merge overlay armed no geometry", view: 8, tab: "buildings" }],
  ["merge-12-tab-buildings-armed-no-geometry-1080-fs125", 1080, { scenario: "Ash Flat, merge overlay armed no geometry", view: 8, tab: "buildings", fs: 1.25 }],
  ["merge-11-chip-hover-no-geometry-1080", 1080, { scenario: "Ash Flat, merge overlay armed no geometry", view: 8, tab: "buildings", hover: "As lodge" }],
];
// 2026-11-06 follow-up: the Buildings tab in two rows with the Mergeable buildings toggle (`--list=merge2`).
const MERGE2 = [
  ["buildings-idle-1080", 1080, { scenario: ASH, view: 8, tab: "buildings" }],
  ["buildings-hover-lodge-1080", 1080, { scenario: ASH, view: 8, tab: "buildings", hover: "Chalet" }],
  ["buildings-merge-armed-1080", 1080, { scenario: "Ash Flat, merge overlay armed", view: 8, tab: "buildings" }],
  ["buildings-merge-hover-1080", 1080, { scenario: ASH, view: 8, tab: "buildings", hover: "As lodge" }],
  ["buildings-idle-1080-fs125", 1080, { scenario: ASH, view: 8, tab: "buildings", fs: 1.25 }],
  ["runs-tab-merge-armed-1080", 1080, { scenario: "Ash Flat, merge overlay armed", view: 8, tab: "runs" }],
];
// 2026-11-08 round 616: the Attraction receipt's row tooltips, reworded (no "counts", no bare "×"). The Runs, lifts and school fold
// is open (fold 0), so its rows can be hovered. `--list=tips` picks this list.
const TIPS616 = [
  ["tips-01-attraction-tile-1080", 1080, { scenario: ASH, view: 0, hover: "Overview" }],
  ["tips-02-lodge-base-1080", 1080, { scenario: ASH, view: 8, fold: 0, hover: "Lodges", hoverIn: '[class*="sr-infoLabel"]' }],
  ["tips-03-terrain-1080", 1080, { scenario: ASH, view: 8, fold: 0, hover: "Runs, lifts and school" }],
  ["tips-04-school-1080", 1080, { scenario: ASH, view: 8, fold: 0, hover: "Ski school" }],
  ["tips-05-variety-1080", 1080, { scenario: ASH, view: 8, fold: 0, hover: "Variety" }],
  ["tips-06-vertical-1080", 1080, { scenario: ASH, view: 8, fold: 0, hover: "Vertical" }],
  ["tips-07-efficiency-1080", 1080, { scenario: ASH, view: 8, fold: 0, hover: "Efficiency" }],
  ["tips-08-share-1080", 1080, { scenario: ASH, view: 8, fold: 0, hover: "Share of city tourism" }],
  ["tips-09-variety-1440-fs125", 1440, { scenario: ASH, view: 8, fold: 0, hover: "Variety", fs: 1.25 }],
];
// 2026-11-08 icon scheme (hub contract 40, DECISIONS 620): the receipt with the Variety flag (no black run open or patchy), its
// tooltip with the missing line, the symbol legend (the header's Info glyph, `hoverSel` = a CSS selector to point at; `hoverIn` limits
// the `hover` text search to a selector, so "Runs" finds the receipt row and not the footer tab), and the
// Runs / Lifts rows with the half-filled Patchy and No-power dots. Every shot at text scale 1 and 1.25. `--list=icons` picks this list.
const NOBLACK = "Ash Flat, no black run open";
const ICONS = [];
for (const [scale, tag] of [[1, ""], [1.25, "-fs125"]]) {
  ICONS.push(
    [`icons-01-receipt-variety-flag-1080${tag}`, 1080, { scenario: NOBLACK, view: 8, fold: 0, fs: scale }],
    [`icons-02-tip-variety-missing-1080${tag}`, 1080, { scenario: NOBLACK, view: 8, fold: 0, hover: "Variety", fs: scale }],
    [`icons-03-tip-runs-missing-1080${tag}`, 1080, { scenario: NOBLACK, view: 8, fold: 0, hover: "Runs", hoverIn: '[class*="sr-infoLabel"]', fs: scale }],
    [`icons-04-tip-status-marks-1080${tag}`, 1080, { scenario: ASH, view: 8, hover: "Open", fs: scale }],
    [`icons-06-runs-patchy-dot-1080${tag}`, 1080, { scenario: ASH, view: 1, fs: scale }],
    [`icons-07-lifts-half-dot-1080${tag}`, 1080, { scenario: ASH, view: 2, fs: scale }],
    [`icons-08-tip-school-1080${tag}`, 1080, { scenario: NOBLACK, view: 8, fold: 0, hover: "Ski school", fs: scale }],
    [`icons-09-tip-lifts-missing-1080${tag}`, 1080, { scenario: NOBLACK, view: 8, fold: 0, hover: "Lifts", hoverIn: '[class*="sr-infoLabel"]', fs: scale }],
    [`icons-10-tip-lodge-base-1080${tag}`, 1080, { scenario: NOBLACK, view: 8, fold: 0, hover: "Lodges", hoverIn: '[class*="sr-infoLabel"]', fs: scale }],
    [`icons-11-tip-efficiency-1080${tag}`, 1080, { scenario: NOBLACK, view: 8, fold: 0, hover: "Efficiency", fs: scale }],
  );
}
// Icons v2 + the NBSP rescue (round 622): the ski school and lift icons in their missing lines,
// and the inline (cohinline) path with its U+00A0 spaces. `iconMode` sets window.skiResortIconMode before the shot. Chrome ignores
// cohinline, so an "inline" shot shows the content and the spacing, not the Gameface wrap (that is the in-game pass).
// `--list=icons2` picks this list.
const NOSCHOOL = "Ash Flat, no ski school";
const ICONS2 = [];
for (const [scale, tag] of [[1, ""], [1.25, "-fs125"]]) {
  ICONS2.push(
    [`icons2-01-tip-school-missing-1080${tag}`, 1080, { scenario: NOSCHOOL, view: 8, fold: 0, hover: "Ski school", fs: scale }],
    [`icons2-02-tip-runs-no-lift-1080${tag}`, 1080, { scenario: NOBLACK, view: 8, fold: 0, hover: "Runs", hoverIn: '[class*="sr-infoLabel"]', fs: scale }],
    [`icons2-04-tip-variety-inline-1080${tag}`, 1080, { scenario: NOBLACK, view: 8, fold: 0, hover: "Variety", iconMode: "inline", fs: scale }],
    [`icons2-05-tip-school-inline-1080${tag}`, 1080, { scenario: NOSCHOOL, view: 8, fold: 0, hover: "Ski school", iconMode: "inline", fs: scale }],
  );
}
// 2026-11-08 DECISIONS 621: lodge tier names (role names) apart from building names. The merge card's tier picker with all five
// tiers, the Merged buildings fold, the lodge-base tooltip's best tier, and the own-lodge rows that keep building names (Buildings
// tab tiles, car spaces). Every shot at text scale 1 and 1.25. `--list=tiers` picks this list.
// Round 624 polish: the Vertical and Variety tooltips (inline icons) at text scale 1, 1.25 and 1.5 (number and unit on one line, the key
// rows inside the box), and the low-span problem line in the band with the +N popover open. `--list=polish` picks this list.
// T202 audit (round 2, 2026-11-16): every hub state at 1080 and the 4K rem scale (2160). `--list=uiaudit --measure` also writes
// <file>.json beside each shot (tools/ui-audit-measure.js: control boxes, font sizes, text colors in rem).
const UIAUDIT = [];
for (const h of [1080, 2160]) {
  UIAUDIT.push(
    [`a01-start-card-${h}`, h, { scenario: "connected, empty city" }],
    [`a02-not-connected-${h}`, h, { scenario: "not connected (no C#)", whole: 1 }],   // no hub panel: the launcher only
    [`a03-attraction-${h}`, h, { scenario: ASH, view: 8 }],
    [`a04-attraction-fold0-${h}`, h, { scenario: ASH, view: 8, fold: 0 }],
    [`a05-attraction-fold1-${h}`, h, { scenario: ASH, view: 8, fold: 1 }],
    [`a06-attraction-fold2-${h}`, h, { scenario: ASH, view: 8, fold: 2 }],
    [`a07-runs-${h}`, h, { scenario: ASH, view: 1 }],
    [`a08-lifts-${h}`, h, { scenario: ASH, view: 2 }],
    [`a08b-buildings-${h}`, h, { scenario: ASH, view: 3 }],
    [`a08c-buildings-folds-${h}`, h, { scenario: ASH, view: 3, allFolds: 1 }],
    [`a09-guests-${h}`, h, { scenario: ASH, view: 4 }],
    [`a10-finances-${h}`, h, { scenario: ASH, view: 5 }],
    [`a11-history-${h}`, h, { scenario: ASH, view: 6 }],
    [`a12-tab-lifts-${h}`, h, { scenario: ASH, view: 8, tab: "lifts" }],
    [`a13-tab-runs-${h}`, h, { scenario: ASH, view: 8, tab: "runs" }],
    [`a14-tab-buildings-${h}`, h, { scenario: ASH, view: 8, tab: "buildings" }],
    [`a15-problems-${h}`, h, { scenario: BIG, view: 8, problems: 1 }],
    [`a16-areas-${h}`, h, { scenario: ASH, view: 8, areas: 1 }],
    [`a17-merge-card-${h}`, h, { scenario: "Ash Flat, building card, cannot pay", view: 8, tab: "buildings", whole: 1 }],
    [`a18-planner-${h}`, h, { scenario: "Resort Planner plan, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],
    [`a19-runs-big-${h}`, h, { scenario: BIG, view: 1, allFolds: 1 }],
    [`a20-tip-status-${h}`, h, { scenario: ASH, view: 8, hover: "Open" }],
    // 1.1 panorama P1 (contract 78): the trail map in both views (the Plan / Panorama toggle, the panorama lettering)
    [`a21-trail-map-${h}`, h, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
    [`a22-trail-map-panorama-${h}`, h, { scenario: "Trail map open, panorama, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
    [`a23-skier-card-${h}`, h, { scenario: "Ash Flat, skier card on a lift", whole: 1 }],
    [`a24-skier-card-fs150-${h}`, h, { scenario: "Ash Flat, skier card on a lift", whole: 1, fs: 1.5 }],
  );
}
// Round 2 hub UI (r2/hub-ui, 2026-11-16): T200 snow report board, T201 Start card, T202 planner features and control heights. At 1080 and 2160.
// `--list=r2hub` picks this list. Before = main, after = this branch (the file names stay the same).
const R2HUB = [];
for (const h of [1080, 2160]) {
  R2HUB.push(
    [`h01-snow-card-${h}`, h, { scenario: "Ash Flat, snow report card", whole: 1 }],
    [`h02-snow-card-imperial-${h}`, h, { scenario: "Ash Flat, snow report card, imperial, °F", whole: 1 }],
    [`h03-snow-card-fs150-${h}`, h, { scenario: "Ash Flat, snow report card", whole: 1, fs: 1.5 }],
    [`h04-tip-status-${h}`, h, { scenario: ASH, view: 8, hover: "Open" }],
    [`h05-start-card-${h}`, h, { scenario: "connected, empty city" }],
    [`h06-planner-${h}`, h, { scenario: "Resort Planner plan, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],
    [`h07-tab-lifts-${h}`, h, { scenario: ASH, view: 8, tab: "lifts" }],
    [`h08-merge-card-${h}`, h, { scenario: "Ash Flat, building card, cannot pay", view: 8, tab: "buildings", whole: 1 }],
  );
}
// r2/hub-views (1.0.2): T240 the Money view's price stepper and Full demand row, T245 History's "This season so far", T246 the build
// strip on each tab (Big resort: no mode engaged, so the chevron is live). At 1080 and 2160. `--list=r2views` picks this list.
// r3/sliders: the hub's value controls (ticket price, season pass, a run's snow guns and lights, the tree density), before and after the
// sliders. "clickRun" picks a run row by its name (the row is a button whose text starts with it). `--list=r3sliders` picks this list.
const PICK = "Ash Flat, no tool on (runs, lifts, problems)";
const DRAW = "Drawing a run, Ash Flat (runs, lifts, problems)";
const R3SLIDERS_BEFORE = [
  ["s01-money-price-1080", 1080, { scenario: ASH, view: 5, foldText: "^Prices" }],
  ["s02-money-price-tip-1080", 1080, { scenario: ASH, view: 5, foldText: "^Prices", hover: "Ticket" }],
  ["s05-draw-run-1080", 1080, { scenario: DRAW, view: 1 }],
  ["s05b-draw-guns-tip-1080", 1080, { scenario: DRAW, view: 1, hover: "60 m" }],
  ["s06-tree-tool-1080", 1080, { scenario: ASH, view: 1 }],
  ["s06b-tree-tip-1080", 1080, { scenario: ASH, view: 1, hover: "4 · Open glade" }],
  ["s07-planner-trees-1080", 1080, { scenario: "Quick runs open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],
];
const R3SLIDERS = R3SLIDERS_BEFORE.concat([
  ["s03-run-picked-1080", 1080, { scenario: PICK, view: 1, clickRun: "Trail 4" }],
  ["s04-run-guns-tip-1080", 1080, { scenario: PICK, view: 1, clickRun: "Trail 4", hover: "90 m" }],
  ["s04b-cattrack-lights-tip-1080", 1080, { scenario: PICK, view: 1, clickRun: "Cat Track", hover: "Off" }],
  ["s02b-money-price-tip-1080", 1080, { scenario: ASH, view: 5, foldText: "^Prices", hoverSel: '.h-panel [class*="sr-priceRowText_"]' }],
  ["s08-money-pass-tip-1080", 1080, { scenario: ASH, view: 5, foldText: "^Season pass", hoverSel: '.h-panel [class*="sr-priceRowText_"]', hoverIdx: 2 }],
  ["s09-money-price-2160", 2160, { scenario: ASH, view: 5, foldText: "^Prices" }],
  ["s10-run-picked-2160", 2160, { scenario: PICK, view: 1, clickRun: "Trail 4" }],
  ["s11-price-dragging-1080", 1080, { scenario: ASH, view: 5, foldText: "^Prices", drag: [0, 0.325, 0.6, false] }],
  ["s12-price-released-1080", 1080, { scenario: ASH, view: 5, foldText: "^Prices", drag: [0, 0.325, 0.6, true] }],
  ["s13-guns-released-1080", 1080, { scenario: PICK, view: 1, clickRun: "Trail 4", drag: [0, 0.45, 0.9, true] }],
  ["s14-tree-click-1080", 1080, { scenario: ASH, view: 1, drag: [0, 1, 1, true] }],
]);
// r3/sliders (DECISIONS 677): the price and pass rows as one word of demand on a green-to-red track, their tooltips, and the pass as a
// money price (the harness ticket is 65, so the pass limit is 260). `--list=r3price`.
const PRICE_TEXT = '.h-panel [class*="sr-priceRowText_"]';
const PASS_AT = (p) => (p - 20) / 1980;
// 1.1 L3 (contract 64): the Lifts view with a lift picked (Close lift, Riding / In line / Wait, the rider names, "{N} more riders"),
// Follow a skier and the tooltips, at 1080 / 1440 / 2160 and text scale 1.25. "clickLift" picks a lift row by its name. `--list=l3`.
const L3 = [];
for (const [h, scale] of [[1080, 1], [1080, 1.25], [1440, 1.25], [2160, 1]]) {
  const tag = `${h}${scale === 1 ? "" : "-fs125"}`;
  L3.push(
    [`l3-01-lifts-${tag}`, h, { scenario: PICK, view: 2, fs: scale }],
    [`l3-02-lift-picked-${tag}`, h, { scenario: PICK, view: 2, fs: scale, clickLift: "Meadow Quad" }],
    [`l3-03-closing-${tag}`, h, { scenario: PICK, view: 2, fs: scale, clickLift: "Meadow Quad", clickInLift: "Close lift" }]);
}
L3.push(
  ["l3-05-line-tip-1080", 1080, { scenario: PICK, view: 2, clickLift: "Meadow Quad", hover: "In line" }],
  ["l3-06-close-tip-1080", 1080, { scenario: PICK, view: 2, clickLift: "Meadow Quad", hover: "Close lift" }],
  ["l3-07-follow-tip-1080", 1080, { scenario: PICK, view: 2, clickLift: "Meadow Quad", hover: "Follow a skier" }]);
const R3PRICE = [
  ["p01-money-price-pass-1080", 1080, { scenario: ASH, view: 5, foldText: "^Season pass" }],
  ["p02-price-120-tip-1080", 1080, { scenario: ASH, view: 5, foldText: "^Prices", drag: [0, 0.5, 0.6, true], hoverSel: PRICE_TEXT }],
  ["p03-price-65-tip-1080", 1080, { scenario: ASH, view: 5, foldText: "^Prices", hoverSel: PRICE_TEXT }],
  ["p04-price-drag-held-40-1080", 1080, { scenario: ASH, view: 5, foldText: "^Prices", drag: [0, 0.5, 0.2, false] }],
  ["p05-price-drag-held-160-1080", 1080, { scenario: ASH, view: 5, foldText: "^Prices", drag: [0, 0.5, 0.8, false] }],
  ["p06-price-200-tip-1080", 1080, { scenario: ASH, view: 5, foldText: "^Prices", drag: [0, 0.5, 1, true], hoverSel: PRICE_TEXT }],
  ["p07-pass-520-tip-1080", 1080, { scenario: ASH, view: 5, foldText: "^Season pass", drag: [2, PASS_AT(260), PASS_AT(520), true], hoverSel: PRICE_TEXT, hoverIdx: 2 }],
  ["p08-pass-160-tip-1080", 1080, { scenario: ASH, view: 5, foldText: "^Season pass", drag: [2, PASS_AT(260), PASS_AT(160), true], hoverSel: PRICE_TEXT, hoverIdx: 2 }],
  ["p09-pass-260-tip-1080", 1080, { scenario: ASH, view: 5, foldText: "^Season pass", hoverSel: PRICE_TEXT, hoverIdx: 2 }],
  ["p11-price-120-tip-maxed-1080", 1080, { scenario: "Ash Flat, luxury lodge (price tolerance at its maximum)", view: 5, fold: 0, drag: [0, 0.5, 0.6, true], hoverSel: PRICE_TEXT }],
  ["p12-pass-drag-held-1200-1080", 1080, { scenario: ASH, view: 5, foldText: "^Season pass", drag: [2, PASS_AT(260), PASS_AT(1200), false] }],
  ["p13-lesson-tip-1080", 1080, { scenario: ASH, view: 5, foldText: "^Prices", hoverSel: PRICE_TEXT, hoverIdx: 1 }],
  ["p14-lesson-130-tip-1080", 1080, { scenario: ASH, view: 5, foldText: "^Prices", drag: [1, 0.5, 0.66, true], hoverSel: PRICE_TEXT, hoverIdx: 1 }],
  ["p10-money-price-pass-2160", 2160, { scenario: ASH, view: 5, foldText: "^Season pass" }],
];
const R2VIEWS = [];
for (const h of [1080, 2160]) {
  R2VIEWS.push(
    [`v01-money-income-${h}`, h, { scenario: ASH, view: 5, foldText: "^Income" }],
    [`v02-money-price-tip-${h}`, h, { scenario: ASH, view: 5, foldText: "^Prices", hover: "Ticket" }],
    [`v03-money-full-demand-tip-${h}`, h, { scenario: ASH, view: 5, foldText: "^Income", hover: "Full demand" }],
    [`v04-history-${h}`, h, { scenario: ASH, view: 6 }],
    [`v05-history-page2-${h}`, h, { scenario: ASH, view: 6, page: 2 }],
    [`v06-history-season-tip-${h}`, h, { scenario: ASH, view: 6, page: 2, hover: "Income mix" }],
    [`v07-tab-lifts-${h}`, h, { scenario: BIG, view: 8, tab: "lifts" }],
    [`v08-tab-runs-${h}`, h, { scenario: BIG, view: 8, tab: "runs" }],
    [`v09-tab-buildings-${h}`, h, { scenario: BIG, view: 8, tab: "buildings" }],
  );
}
// r3/ui (1.0.2): the stop reason without a dangling colon, History's season block on one page, the expanded problem list in the flow (the
// view tiles move down, never covered). Before = main, after = this branch (the file names stay the same). `--list=r3ui` picks this list.
const R3_STOPPED = "Ash Flat, sign stopped with no named factor";
const R3UI = [];
for (const [scale, tag] of [[1, ""], [1.25, "-fs125"]]) {
  R3UI.push(
    [`r3-01-stopped-band-1080${tag}`, 1080, { scenario: R3_STOPPED, view: 5, fold: 0, fs: scale }],
    [`r3-02-problem-list-money-1080${tag}`, 1080, { scenario: R3_STOPPED, view: 5, fold: 0, problems: 1, fs: scale }],
    [`r3-03-problem-list-overview-1080${tag}`, 1080, { scenario: BIG, view: 8, problems: 1, fs: scale }],
    ...(scale > 1 ? [[`r3-07-problem-list-field-case-1080${tag}`, 1080, { scenario: "Field case: 1 complete lift, 4 unfinished", view: 8, problems: 1, fs: scale }]] : []),
    [`r3-04-history-p1-1080${tag}`, 1080, { scenario: ASH, view: 6, fs: scale }],
    [`r3-05-history-p2-1080${tag}`, 1080, { scenario: ASH, view: 6, page: 2, fs: scale }],
    ...(scale > 1 ? [[`r3-06-history-p3-1080${tag}`, 1080, { scenario: ASH, view: 6, page: 3, fs: scale }]] : []),
  );
}
const POLISH = [];
for (const [scale, tag] of [[1, "-fs100"], [1.25, "-fs125"], [1.5, "-fs150"]]) {
  POLISH.push(
    [`polish-01-tip-vertical-1080${tag}`, 1080, { scenario: NOBLACK, view: 8, fold: 0, hover: "Vertical", iconMode: "inline", fs: scale }],
    [`polish-02-tip-variety-1080${tag}`, 1080, { scenario: NOBLACK, view: 8, fold: 0, hover: "Variety", iconMode: "inline", fs: scale }],
  );
}
POLISH.push(["polish-03-low-span-popover-1080-fs125", 1080, { scenario: "Ash Flat (runs, lifts, problems), a low span", view: 8, problems: 1, fs: 1.25 }]);
const TIERS = [];
for (const [scale, tag] of [[1, ""], [1.25, "-fs125"]]) {
  TIERS.push(
    [`tiers-01-card-every-tier-1080${tag}`, 1080, { scenario: "Ash Flat, building card, cannot pay", view: 8, tab: "buildings", whole: 1, fs: scale }],
    [`tiers-02-card-four-tiers-1080${tag}`, 1080, { scenario: ASH, view: 8, tab: "buildings", whole: 1, fs: scale }],
    [`tiers-03-merged-fold-1080${tag}`, 1080, { scenario: ASH, view: 8, fold: 2, fs: scale }],
    // Text scale 1 only: at 1.25 the harness puts the merge card over the Lodge base label, so the hover cannot reach it.
    ...(scale === 1 ? [[`tiers-04-tip-best-tier-1080`, 1080, { scenario: ASH, view: 8, fold: 0, hover: "Lodges", hoverIn: '[class*="sr-infoLabel"]', fs: 1 }]] : []),
    [`tiers-05-tab-buildings-1080${tag}`, 1080, { scenario: ASH, view: 8, tab: "buildings", fs: scale }],
    [`tiers-06-guests-car-spaces-1080${tag}`, 1080, { scenario: ASH, view: 3, allFolds: 1, fs: scale }],
  );
}

// R1-f: the sheet rows with a refusal (warning color) and a wait in the lift tool (its own reason). `--list=r1f` picks this list.
const R1F = [
  ["r1f-lifts-refused-and-waiting-1080", 1080, { scenario: "Resort Planner lifts, idle with a refusal and a notice, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],
];

// R2-b: the runs-first plan at its largest (15 lifts, groups, flagged and waiting lines, cat tracks in the totals), its sheet with the planner closed, and the knob
// rows without the hidden knobs. `--list=r2b` picks this list.
// Small fixes of round 2 (T207, T209, T218): the status line while the stats settle, the Mountain section, a run tooltip with one acre.
const R2SF = [
  ["r2sf-settling-1080", 1080, { scenario: "Ash Flat, stats settling after a load", view: 8 }],
  ["r2sf-mountain-1080", 1080, { scenario: "Ash Flat, imperial: one acre run, a run that cannot be rated", view: 8, fold: 1 }],
  ["r2sf-run-tooltip-1080", 1080, { scenario: "Ash Flat, imperial: one acre run, a run that cannot be rated", view: 1, hover: "Run 2", hoverIn: "div" }],
];
const R2B = [
  ["r2b-plan-15-lifts-top-1080", 1080, { scenario: "Resort Planner plan, 15 lifts (flagged, waiting, other runs), Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],
  ["r2b-sheet-15-rows-flagged-1080", 1080, { scenario: "Resort Planner lifts, 15 rows (flagged tower, waiting), Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],
  ["r2b-plan-15-lifts-rows-1080", 1080, { scenario: "Resort Planner plan, 15 lifts (flagged, waiting, other runs), Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", scrollY: 1400 }],
  ["r2b-sheet-15-rows-flagged-lower-1080", 1080, { scenario: "Resort Planner lifts, 15 rows (flagged tower, waiting), Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", scrollY: 1000 }],
  ["r2b-sheet-flagged-tooltip-1080", 1080, { scenario: "Resort Planner lifts, 15 rows (flagged tower, waiting), Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", hover: "Built. Tower 7", hoverIn: "div" }],
  ["r2b-knob-row-1080", 1080, { scenario: "Resort Planner plan, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],
];

// Planner text (DECISIONS 648): the plan with every warning, the plan at its largest, and the preview with trees on. `--list=plantext` picks this list.
// Round 2 tourism (T226 / T225, DECISIONS 666, 668): the Overview tourism group closed and open, each new row's tooltip, the Guests view
// without the "Tourists drawn" estimate, and the bonus off. `--list=r2tourism` picks this list.
const TO_SCN = "Big resort, notes (runs being checked, Tourism Overhaul, trip planner mod blocks ski days)";
const R2TOURISM = [
  ["r2t-01-overview-group-closed-1080", 1080, { scenario: ASH, view: 8 }],
  ["r2t-02-overview-group-open-1080", 1080, { scenario: ASH, view: 8, fold: 1 }],
  ["r2t-03-tip-spending-1080", 1080, { scenario: ASH, view: 8, fold: 1, hover: "Tourist spending" }],
  ["r2t-04-tip-bonus-1080", 1080, { scenario: ASH, view: 8, fold: 1, hover: "Tourism bonus" }],
  ["r2t-05-tip-tourists-1080", 1080, { scenario: ASH, view: 8, fold: 1, hover: "Tourists in the city" }],
  ["r2t-06-tip-hotel-1080", 1080, { scenario: ASH, view: 8, fold: 1, hover: "Staying at nearby hotels" }],
  ["r2t-07-guests-no-estimate-1080", 1080, { scenario: ASH, view: 4 }],
  ["r2t-08-overview-tourism-overhaul-1080", 1080, { scenario: TO_SCN, view: 8, fold: 1 }],
  ["r2t-09-tip-tourists-to-1080", 1080, { scenario: TO_SCN, view: 8, fold: 1, hover: "Tourists in the city" }],
  ["r2t-10-bonus-off-1080", 1080, { scenario: "Ash Flat, resort tourism bonus off", view: 8, fold: 1, hover: "Tourism bonus" }],
  // the city tourist income row under Tourism Overhaul (shown since the in-game check: the statistic counts under TO)
  ["r2t-11-money-also-to-1080", 1080, { scenario: TO_SCN, view: 5, fold: 2 }],
  ["r2t-12-tip-spending-to-1080", 1080, { scenario: TO_SCN, view: 8, fold: 1, hover: "Tourist spending" }],
  ["r2t-13-tip-money-spending-to-1080", 1080, { scenario: TO_SCN, view: 5, fold: 2, hover: "Tourist spending" }],
];

// r2/hub-fixes (contract 53): the merge card that cannot pay, the closed-for-the-summer Overview (status word, lodge fact line, school flag),
// and the status tooltip.
const R2FIX = [];
for (const h of [1080, 2160]) {
  R2FIX.push(
    [`f01-merge-card-cannot-pay-${h}`, h, { scenario: "Ash Flat, building card, cannot pay", view: 8, tab: "buildings", whole: 1 }],
    [`f02-closed-for-summer-${h}`, h, { scenario: "Ash Flat, closed for the summer", view: 8, whole: 1 }],
    [`f03-closed-for-summer-tip-${h}`, h, { scenario: "Ash Flat, closed for the summer", view: 8, hover: "Closed for the summer" }],
    [`f04-closed-for-summer-money-${h}`, h, { scenario: "Ash Flat, closed for the summer", view: 2, whole: 1 }],
  );
}

const PLANTEXT = [
  ["plantext-plan-1080", 1080, { scenario: "Resort Planner plan, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],
  ["plantext-plan-15-lifts-1080", 1080, { scenario: "Resort Planner plan, 15 lifts (flagged, waiting, other runs), Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],
  ["plantext-preview-trees-1080", 1080, { scenario: "Quick runs open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],
];

// Hub UI polish (r8/hubui, 2026-12-04): the whole hub on each build tab and close-ups of the bottom area (the build strip), idle, with a tool on,
// at text scale 1.25, closed, and a tool button's tooltip. At 1080 and 2160. `--list=hubui` picks this list. Before = main, after = the branch.
// crop: a class name part; the shot is that box (and an open tooltip). chevron: click the strip's chevron (closes it).
const HUBUI = [];
for (const h of [1080, 2160]) {
  const IDLE = "Ash Flat, no tool on (runs, lifts, problems)";
  const TOOLS = '.h-panel [class*="sr-pickerRow_"] button';
  HUBUI.push(
    [`u01-hub-trails-${h}`, h, { scenario: ASH, view: 8, tab: "trails" }],
    [`u02-hub-lifts-${h}`, h, { scenario: ASH, view: 8, tab: "lifts" }],
    [`u03-hub-buildings-${h}`, h, { scenario: ASH, view: 8, tab: "buildings" }],
    [`u04-hub-runs-view-${h}`, h, { scenario: ASH, view: 1, tab: "trails" }],
    [`u05-hub-closed-${h}`, h, { scenario: IDLE, view: 8, tab: "trails", chevron: 1 }],
    [`u06-bottom-trails-${h}`, h, { scenario: ASH, view: 8, tab: "trails", crop: "buildFooter" }],
    [`u07-bottom-trails-idle-${h}`, h, { scenario: IDLE, view: 8, tab: "trails", crop: "buildFooter" }],
    [`u08-bottom-lifts-${h}`, h, { scenario: ASH, view: 8, tab: "lifts", crop: "buildFooter" }],
    [`u09-bottom-buildings-${h}`, h, { scenario: ASH, view: 8, tab: "buildings", crop: "buildFooter" }],
    [`u10-bottom-trails-fs125-${h}`, h, { scenario: IDLE, view: 8, tab: "trails", fs: 1.25, crop: "buildFooter" }],
    [`u11-bottom-tip-${h}`, h, { scenario: IDLE, view: 8, tab: "trails", crop: "buildFooter", hoverSel: TOOLS, hoverIdx: 1 }],
    [`u12-bottom-closed-${h}`, h, { scenario: IDLE, view: 8, tab: "trails", chevron: 1, crop: "buildFooter" }],
  );
}

// Hub UI polish round 2 (r8/hubui, 2026-12-04): the harness draws the game's panel frame over a game view (bg: snow by default, night).
// All six views, an open fold, the problems popover, locked tiles, unavailable tools, a tool hover (its name in the dock line), and
// whole-viewport shots over bright snow and at night. `--list=hubui2` picks this list.
const HUBUI2 = [];
{
  const IDLE = "Ash Flat, no tool on (runs, lifts, problems)";
  const LOCKED = "Ash Flat, locked tiles, tools unavailable";
  const TOOLS = '.h-panel [class*="sr-toolButton_"]';
  const VIEWS = ["attraction", "trails", "lifts", "guests", "finance", "history"];
  VIEWS.forEach((v, i) => HUBUI2.push([`r0${i + 1}-view-${v}-2160`, 2160, { scenario: ASH, view: i, tab: "trails" }]));
  HUBUI2.push(
    ["r07-fold-finance-open-2160", 2160, { scenario: ASH, view: 5, tab: "trails", foldText: "^Income" }],
    ["r08-problems-popover-2160", 2160, { scenario: ASH, view: 8, tab: "trails", problems: 1 }],
    ["r09-locked-tiles-buildings-2160", 2160, { scenario: LOCKED, view: 8, tab: "buildings", crop: "buildFooter" }],
    ["r10-tools-unavailable-2160", 2160, { scenario: LOCKED, view: 8, tab: "trails", crop: "buildFooter" }],
    ["r11-tool-hover-2160", 2160, { scenario: IDLE, view: 8, tab: "trails", crop: "buildFooter", hoverSel: TOOLS, hoverIdx: 1 }],
    ["r12-dock-trails-1080", 1080, { scenario: ASH, view: 8, tab: "trails", crop: "buildFooter" }],
    ["r13-dock-lifts-2160", 2160, { scenario: ASH, view: 8, tab: "lifts", crop: "buildFooter" }],
    ["r14-dock-buildings-2160", 2160, { scenario: ASH, view: 8, tab: "buildings", crop: "buildFooter" }],
    ["r15-hub-closed-2160", 2160, { scenario: IDLE, view: 8, tab: "trails", chevron: 1 }],
    ["r16-whole-snow-1080", 1080, { scenario: ASH, view: 8, tab: "trails", whole: 1 }],
    ["r17-whole-night-1080", 1080, { scenario: ASH, view: 8, tab: "trails", whole: 1, bg: "night" }],
    ["r18-hub-fs125-1080", 1080, { scenario: ASH, view: 8, tab: "trails", fs: 1.25 }],
  );
}

// 1.1 hub life (r8/hublife): the Guests view's skier folds, the Today card (status line button), the Welcome Sign fold and the
// diminishing-returns line, the rider level marks; 1080, 720 and text scale 1.25 / 1.5. Before = main (the same states without the new
// rows), after = this branch. `--list=hublife` picks this list.
// 1.1 panorama P1 (contract 78): the trail map's Plan / Panorama toggle and the painted view with its lettering, at 1080 and 2160 and text scale
// 1.25; the first build being painted; the panorama off for the session. `--list=pano` picks this list.
const PANO = [
  ["p01-plan-1080", 1080, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["p02-pano-1080", 1080, { scenario: "Trail map open, panorama, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["p03-pano-eu-2160", 2160, { scenario: "Trail map open, panorama, European grading, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["p04-pano-1080-fs125", 1080, { scenario: "Trail map open, panorama, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: 1.25 }],
  ["p05-painting-1080", 1080, { scenario: "Trail map open, panorama painting, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["p06-off-1080", 1080, { scenario: "Trail map open, panorama off, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
];
// 1.1 T346 (contract 81): Save as picture under the trail map: idle (Poster picked), saving (the button busy), saved (the longest file name),
// failed (the folder line), and the saved note at text scale 1.25. `--list=export` picks this list.
const EXPORT = [
  ["e01-idle-1080", 1080, { scenario: "Trail map open, panorama, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["e02-saving-1080", 1080, { scenario: "Trail map open, panorama, picture saving, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["e03-saved-1080", 1080, { scenario: "Trail map open, picture saved, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["e04-failed-1080", 1080, { scenario: "Trail map open, picture failed, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["e05-saved-1440-fs125", 1440, { scenario: "Trail map open, picture saved, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: 1.25 }],
];
// 1.1 r9/slot3-map (test slot 3 G): the trail map at text scale 1.0 and 1.5 (the game's top scale: the textScale slider runs 100 to 150
// percent, InterfaceSettings.cs), Plan and Panorama, at 1080 and 2160, whole viewport. `--list=s3map` picks this list.
const S3MAP = [];
for (const h of [1080, 2160]) for (const fsv of [1, 1.5]) {
  const tag = `${h}${fsv === 1 ? "" : "-fs15"}`;
  S3MAP.push(
    [`m-plan-${tag}`, h, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: fsv }],
    [`m-pano-${tag}`, h, { scenario: "Trail map open, panorama, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: fsv }],
  );
}
// 1.1 T353c: the place badges (Plan and Panorama, 1080 and 2160) and the slot 6 note plate (Plan, picture saved, 2160 at text scale 1.5 and
// 1080 at 1.0). `--list=t353c` picks this list.
const T353C = [];
for (const h of [1080, 2160]) T353C.push(
  [`p-plan-${h}`, h, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  [`p-pano-${h}`, h, { scenario: "Trail map open, panorama, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
);
T353C.push(
  ["p-note-plan-2160-fs15", 2160, { scenario: "Trail map open, picture saved, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: 1.5 }],
  ["p-note-plan-1080", 1080, { scenario: "Trail map open, picture saved, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
);
// r12/slot7-fixes: the panel top at Plan 1.5 (1080 and 2160, no note), the European legend (grades present only), the Guests car spaces
// total (the deduped area figure). `--list=r12s7` picks this list (with the t353c shots).
const R12S7 = T353C.slice();
R12S7.push(
  ["r-plan-2160-fs15", 2160, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: 1.5 }],
  ["r-plan-1080-fs15", 1080, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: 1.5 }],
  ["r-eu-plan-1080-fs15", 1080, { scenario: "Trail map open, European grading, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: 1.5 }],
  ["r-eu-pano-2160", 2160, { scenario: "Trail map open, panorama, European grading, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  ["r-guests-car-spaces-1080", 1080, { scenario: ASH, view: 3, tab: "trails", allFolds: 1 }],
);
// 1.1 T355a (contract 87 after the r13 batch 4 renumber): the trail numbers in the hub's trail rows and the Plan labels, whole viewport at 1080 and 2160; Plan and Panorama. `--list=t355a` picks this list.
const T355A = [];
for (const h of [1080, 2160]) T355A.push(
  [`n-plan-${h}`, h, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  [`n-pano-${h}`, h, { scenario: "Trail map open, panorama, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
);
// r14/map-fixes3 (test slot 8: "8 names not shown" at text scale 1.5, numbers on): the Plan at text scale 1.0 and 1.5, 1080 and 2160, numbers on and
// off, on the Ash Flat map and the crowded summit (nine numbered trails), and the Panorama. `--list=r14` picks this list.
const R14 = [];
for (const h of [1080, 2160]) for (const fsv of [1, 1.5]) {
  const tag = `${h}-fs${fsv === 1 ? "10" : "15"}`;
  R14.push(
    [`r14-plan-on-${tag}`, h, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: fsv }],
    [`r14-plan-off-${tag}`, h, { scenario: "Trail map open, numbers off, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: fsv }],
    [`r14-crowd-on-${tag}`, h, { scenario: "Trail map open, crowded summit, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: fsv }],
    [`r14-crowd-off-${tag}`, h, { scenario: "Trail map open, crowded summit, numbers off, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: fsv }],
    [`r14-pano-${tag}`, h, { scenario: "Trail map open, panorama, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: fsv }],
  );
}
// r17/artfix (test slot 11): the Plan with seven parallel trails (ringed discs apart, painted over the names) and a 41-character key row name
// (an ellipsis, the whole name in the tooltip), at text scale 1, 1.25 and 1.5, 1080 and 2160. `--list=r17` picks this list.
const R17 = [];
for (const h of [1080, 2160]) for (const fsv of [1, 1.25, 1.5]) {
  R17.push([`r17-parallel-${h}-fs${String(fsv).replace(".", "")}`, h, { scenario: "Trail map open, parallel trails, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: fsv }]);
}
// 1.1 T355c (contract 90): terrain parks. A picked park trail's rows (Terrain park, the facts line, Features), the same with Edit features on
// (the palette under the rows), the park mode opened without the row (the palette alone), the Attraction receipt with the Terrain parks row
// and the formula tooltip, and the trail map with the orange badges and the legend item. At 1080, 2160 and 720. `--list=t355c` picks this list.
const T355C = [];
for (const h of [1080, 2160, 720]) T355C.push(
  [`pk-rows-${h}`, h, { scenario: "Ash Flat, no tool on (runs, lifts, problems), terrain parks", view: 1, clickRun: "1 Ash Flat Meadow", thenFold: ["^Settings"] }],
  [`pk-edit-${h}`, h, { scenario: "Ash Flat, no tool on (runs, lifts, problems), terrain parks", view: 1, clickRun: "1 Ash Flat Meadow", thenFold: ["^Settings"], clickIn: "Edit" }],
  [`pk-mode-${h}`, h, { scenario: "Ash Flat (runs, lifts, problems), park mode", view: 1 }],
  [`pk-receipt-${h}`, h, { scenario: "Ash Flat (runs, lifts, problems), terrain parks", view: 8, fold: 0, hover: "Trails, lifts, school and parks" }],
  [`pk-map-${h}`, h, { scenario: "Trail map open, Ash Flat (runs, lifts, problems), terrain parks", view: 1, tab: "runs", whole: 1 }],
  [`pk-why-${h}`, h, { scenario: "Ash Flat, no tool on (runs, lifts, problems), terrain park unserved", view: 1, clickRun: "Trail 2", thenFold: ["^Settings"] }],
  [`pk-kept-${h}`, h, { scenario: "Ash Flat, no tool on (runs, lifts, problems), terrain park off, kept", view: 1, clickRun: "Trail 2", thenFold: ["^Settings"] }],
  // fix check: the legend's paired text rows and the first name disc on its own row, at text scale 1.0 and 1.5
  [`pk-map-fs15-${h}`, h, { scenario: "Trail map open, Ash Flat (runs, lifts, problems), terrain parks", view: 1, tab: "runs", whole: 1, fs: 1.5 }],
  [`pk-discs-${h}`, h, { scenario: "Trail map open, crowded summit, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
  [`pk-discs-fs15-${h}`, h, { scenario: "Trail map open, crowded summit, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: 1.5 }],
);
// r15 batch 7: the merged head's hub shots. The Trails list with the hazard rows (control, danger, debris), the Lifts list with a storm
// row and a debris row, and the Plan with the terrain park badges and the "Back side" chip, at 1080 and 2160, text scale 1.0 and 1.5.
// `--list=r15b7` picks this list.
const R15B7 = [];
for (const h of [1080, 2160]) for (const fsv of [1, 1.5]) {
  const tag = `${h}-fs${fsv === 1 ? "10" : "15"}`;
  R15B7.push(
    [`b7-trails-hazards-${tag}`, h, { scenario: `${ASH}, hazards`, view: 1, fs: fsv }],
    [`b7-lifts-storm-debris-${tag}`, h, { scenario: `${ASH}, hazards lifts closed`, view: 2, fs: fsv }],
    [`b7-plan-park-back-${tag}`, h, { scenario: "Trail map open, Ash Flat (runs, lifts, problems), terrain parks, back side", view: 1, tab: "runs", whole: 1, fs: fsv }],
  );
}
// 1.1 T352f: the panel renders: the Plan legend's number swatches, the Ash Flat and Corwen roads panoramas (Lafayette Street named), the
// "Back side" chip, at text scale 1.0 and 1.5, 1080 and 2160. `--list=t352f` picks this list.
const T352F = [];
for (const h of [1080, 2160]) for (const fsv of [1, 1.5]) {
  const tag = `${h}-fs${fsv === 1 ? "10" : "15"}`;
  T352F.push(
    [`t352f-plan-ash-${tag}`, h, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: fsv }],
    [`t352f-plan-crowd-${tag}`, h, { scenario: "Trail map open, crowded summit, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: fsv }],
    [`t352f-pano-ash-${tag}`, h, { scenario: "Trail map open, panorama, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: fsv }],
    [`t352f-pano-corwen-roads-${tag}`, h, { scenario: "Trail map open, panorama, Corwen roads (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: fsv }],
    [`t352f-back-chip-${tag}`, h, { scenario: "Trail map open, panorama with a back side, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs: fsv }],
  );
}
// r9/slot3-map item 5: the Today card with the day ledger on and off (ledger rows dash, Lifts and Last ride keep their values).
S3MAP.push(
  ["t-today-on-1080", 1080, { scenario: ASH, view: 8, tab: "trails", today: 1 }],
  ["t-today-ledger-off-1080", 1080, { scenario: `${ASH}, skiers missing data`, view: 8, tab: "trails", today: 1 }],
);
// 1.1 T345b (contract 80): the Guests view's Lodge seats fold: full (Ash Flat: a Chalet, an over-full A-frame, a roadless Hut), the roadless row's
// tooltip, the summer state, the empty state (no lodge row: no fold), and the big resort (six rows and the 64 character name, at text scale 1.5).
// `--list=seats` picks this list.
const SEATS = [
  ["s01-fold-full-1080", 1080, { scenario: ASH, view: 3, tab: "trails", allFolds: 1 }],
  ["s02-roadless-line-1080", 1080, { scenario: ASH, view: 3, tab: "trails", allFolds: 1, hover: "Hut" }],
  ["s03-over-full-tip-1080", 1080, { scenario: ASH, view: 3, tab: "trails", allFolds: 1, hover: "Eagle" }],
  ["s04-summer-1080", 1080, { scenario: `${ASH}, summer`, view: 3, tab: "trails", allFolds: 1 }],
  ["s05-empty-1080", 1080, { scenario: `${ASH}, lodge seats empty`, view: 3, tab: "trails", allFolds: 1 }],
  ["s06-unknown-1080", 1080, { scenario: `${ASH}, lodge seats unknown`, view: 3, tab: "trails", allFolds: 1 }],
  ["s07-big-resort-fs15-1080", 1080, { scenario: "Big resort (long name, 30 runs, 12 lifts, 5 unfinished)", view: 3, tab: "trails", allFolds: 1, fs: 1.5 }],
  // 1.1 T351b (contract 82): the lunch break. Roadless row with a station in reach (s02 is the main scenario: linked), without one, the break off (the header
  // tip and the row tip), the fold at 2160, and the Today card with the Lunches row (tip on the row) at 1080 and 2160, and with the long lodge name.
  ["s08-roadless-unlinked-1080", 1080, { scenario: `${ASH}, lodge seats roadless unlinked`, view: 3, tab: "trails", allFolds: 1, hover: "Hut" }],
  ["s09-lunch-off-header-1080", 1080, { scenario: `${ASH}, lodge seats lunch off`, view: 4, tab: "trails", page: 2, hover: "Lodge seats" }],
  ["s10-lunch-off-roadless-1080", 1080, { scenario: `${ASH}, lodge seats lunch off`, view: 3, tab: "trails", allFolds: 1, hover: "Hut" }],
  ["s11-fold-full-2160", 2160, { scenario: ASH, view: 3, tab: "trails", allFolds: 1 }],
  ["s12-roadless-linked-2160", 2160, { scenario: ASH, view: 3, tab: "trails", allFolds: 1, hover: "Hut" }],
  ["s13-today-lunches-1080", 1080, { scenario: ASH, view: 8, tab: "trails", today: 1 }],
  ["s14-today-lunches-tip-1080", 1080, { scenario: ASH, view: 8, tab: "trails", today: 1, hover: "Lunches" }],
  ["s15-today-lunches-2160", 2160, { scenario: ASH, view: 8, tab: "trails", today: 1, hover: "Lunches" }],
  ["s16-today-lunches-long-name-fs15-1080", 1080, { scenario: `${ASH}, today lunches long name`, view: 8, tab: "trails", today: 1, fs: 1.5, hover: "Lunches" }],
];
const HUBLIFE = [];
{
  const SK = "Residents who ski, whole city";
  const S = (tag) => `${ASH}, ${tag}`;
  HUBLIFE.push(
    ["h01-guests-skiers-1080", 1080, { scenario: ASH, view: 4, tab: "trails", foldText: SK }],
    ["h02-guests-skiers-empty-1080", 1080, { scenario: S("skiers empty"), view: 4, tab: "trails", foldText: SK }],
    ["h03-guests-skiers-missing-1080", 1080, { scenario: S("skiers missing"), view: 4, tab: "trails", foldText: SK }],
    ["h04-guests-skiers-no-data-1080", 1080, { scenario: S("skiers missing data"), view: 4, tab: "trails", foldText: SK }],
    ["h05-skiers-missing-tip-1080", 1080, { scenario: S("skiers missing"), view: 4, tab: "trails", foldText: SK, hover: "Missing:" }],
    ["h06-today-1080", 1080, { scenario: ASH, view: 8, tab: "trails", today: 1 }],
    ["h07-today-night-1080", 1080, { scenario: S("today night"), view: 8, tab: "trails", today: 1 }],
    ["h08-today-many-events-1080", 1080, { scenario: S("today many events"), view: 8, tab: "trails", today: 1 }],
    ["h09-today-summer-1080", 1080, { scenario: S("summer"), view: 8, tab: "trails", today: 1 }],
    ["h10-today-720", 720, { scenario: ASH, view: 8, tab: "trails", today: 1 }],
    ["h11-today-fs150-1080", 1080, { scenario: S("today many events"), view: 8, tab: "trails", today: 1, fs: 1.5 }],
    ["h12-welcome-fold-1080", 1080, { scenario: ASH, view: 8, tab: "trails", foldText: "Welcome Sign" }],
    ["h13-welcome-staff-tip-1080", 1080, { scenario: ASH, view: 8, tab: "trails", foldText: "Welcome Sign", hover: "Staff" }],
    ["h14-welcome-efficiency-tip-1080", 1080, { scenario: ASH, view: 8, tab: "trails", foldText: "Welcome Sign", hoverSel: '.h-panel [class*="sr-infoSub_"]', hoverIdx: 5 }],
    ["h15-diminishing-1080", 1080, { scenario: ASH, view: 8, tab: "trails", hover: "Diminishing" }],
    ["h16-riders-levels-1080", 1080, { scenario: PICK, view: 2, clickLift: "Meadow Quad" }],
    ["h17-guests-skiers-fs125-1080", 1080, { scenario: ASH, view: 4, tab: "trails", foldText: SK, fs: 1.25 }],
    ["h18-guests-skiers-720", 720, { scenario: ASH, view: 4, tab: "trails", foldText: SK }],
    ["h19-status-line-2160", 2160, { scenario: ASH, view: 8, tab: "trails", crop: "statusRow" }],
    ["h20-today-2160", 2160, { scenario: ASH, view: 8, tab: "trails", today: 1 }],
  );
}

// 1.1 T354c (contract 88): mountain hazards in the hub. The Mountain fold with the coverage row (and its tip), the Today card with the danger row
// and the hazard events, the Trails list with a held, a closed and a buried trail (and a tip), the problem band, the lift Close row with its reasons.
// 1080, 2160 and 720. `--list=t354c` picks this list.
const T354C = [];
{
  const H = (tag) => `${ASH}, ${tag}`;
  const P = (tag) => `${PICK}, ${tag}`;
  for (const [h, tag] of [[1080, "1080"], [2160, "2160"], [720, "720"]]) {
    T354C.push(
      [`c01-mountain-patrol-${tag}`, h, { scenario: H("hazards"), view: 8, tab: "trails", page: 2, foldText: "Mountain" }],
      [`c02-mountain-patrol-tip-${tag}`, h, { scenario: H("hazards"), view: 8, tab: "trails", page: 2, foldText: "Mountain", hover: "Patrol coverage" }],
      [`c03-mountain-maxed-tip-${tag}`, h, { scenario: H("hazards maxed"), view: 8, tab: "trails", page: 2, foldText: "Mountain", hover: "Patrol coverage" }],
      [`c04-today-hazards-${tag}`, h, { scenario: H("hazards"), view: 8, tab: "trails", today: 1 }],
      [`c05-today-debris-${tag}`, h, { scenario: H("hazards debris"), view: 8, tab: "trails", today: 1 }],
      [`c06-today-storm-${tag}`, h, { scenario: H("hazards storm"), view: 8, tab: "trails", today: 1 }],
      [`c07-trails-hazard-${tag}`, h, { scenario: H("hazards"), view: 1 }],
      [`c08-trails-danger-tip-${tag}`, h, { scenario: H("hazards"), view: 1, hover: "Trail 2" }],
      [`c09-lift-no-trail-${tag}`, h, { scenario: P("lift closed no trail"), view: 2, clickLift: "Meadow Quad" }],
      [`c10-lift-closing-control-${tag}`, h, { scenario: P("lift closing control"), view: 2, clickLift: "Meadow Quad" }],
      [`c11-lift-storm-${tag}`, h, { scenario: P("lift closed storm"), view: 2, clickLift: "Meadow Quad" }],
    );
  }
}

// r15 hazfix (contract 89, slot 9 note): closures count. The tile row (Trails 3 / 5 and Lifts 0 / 3, each tip with "Closed now"), the Lifts
// list with a Storm and a Debris row, the Today card ("1 closed": a count, TODAY_FMT[ClosedSome] "{N} closed"), the tip of a trail a hazard keeps shut ("Snow:", not "Open:").
// 1080, 2160 and 720. `--list=r15hz` picks this list.
const R15HZ = [];
{
  const H = (tag) => `${ASH}, ${tag}`;
  const TILES = '.h-panel [class*="sr-tile_"]';
  for (const [h, tag] of [[1080, "1080"], [2160, "2160"], [720, "720"]]) {
    R15HZ.push(
      [`z01-tiles-closed-${tag}`, h, { scenario: H("hazards lifts closed"), view: 8, tab: "trails", crop: "tileRow" }],
      [`z02-tile-lifts-tip-${tag}`, h, { scenario: H("hazards lifts closed"), view: 8, tab: "trails", crop: "tileRow", hoverSel: TILES, hoverIdx: 2 }],
      [`z03-tile-trails-tip-${tag}`, h, { scenario: H("hazards"), view: 8, tab: "trails", crop: "tileRow", hoverSel: TILES, hoverIdx: 1 }],
      [`z04-lifts-list-closed-${tag}`, h, { scenario: H("hazards lifts closed"), view: 2 }],
      [`z05-today-lifts-closed-${tag}`, h, { scenario: H("hazards lifts closed"), view: 8, tab: "trails", today: 1 }],
      [`z06-trail-shut-tip-${tag}`, h, { scenario: H("hazards"), view: 1, hover: "Trail 2" }],
    );
  }
}

// r23/hub (contract 92): the avalanche and patrol lines. The Guests state line "Cut off" with the street and without one (and its tip),
// the Today card with the road debris and the injury line (and the fact tips), the cleared road and the evening sweep (and its tip).
// 1080, 2160 and 720. `--list=r23hub` picks this list.
const R23HUB = [];
{
  const H = (tag) => `${ASH}, ${tag}`;
  for (const [h, tag] of [[1080, "1080"], [2160, "2160"], [720, "720"]]) {
    R23HUB.push(
      [`r23-01-cutoff-line-${tag}`, h, { scenario: H("cut off"), view: 4, fold: 1 }],
      [`r23-02-cutoff-tip-${tag}`, h, { scenario: H("cut off"), view: 4, fold: 1, hover: "Cut off" }],
      [`r23-03-cutoff-no-road-${tag}`, h, { scenario: H("cut off no road"), view: 4, fold: 1 }],
      [`r23-04-today-road-debris-${tag}`, h, { scenario: H("cut off"), view: 8, tab: "trails", today: 1 }],
      [`r23-05-road-debris-tip-${tag}`, h, { scenario: H("cut off"), view: 8, tab: "trails", today: 1, hover: "Debris on" }],
      [`r23-06-injury-tip-${tag}`, h, { scenario: H("cut off"), view: 8, tab: "trails", today: 1, hover: "Avalanche on North Face" }],
      [`r23-07-today-cleared-sweep-${tag}`, h, { scenario: H("road cleared"), view: 8, tab: "trails", today: 1 }],
      [`r23-08-sweep-tip-${tag}`, h, { scenario: H("road cleared"), view: 8, tab: "trails", today: 1, hover: "Evening sweep" }],
    );
  }
}

// r25/hubbuild (contract 93): the build half's families and every dock state (the "r25 dock" scenarios: a tool on in the mock). Families:
// Chairlift, Trails, Lodges, Services and Hazards open, nothing engaged. Docks: trail, bowl, park (picking and on a trail), cat track (delete, ski
// way), trees, planner, lift tool (towers, base station), the vanilla lodge and school, the fence, unbound keys. 1080 and 2160.
// `--list=r25dock` picks this list.
const R25DOCK = [];
{
  const DOCKS = [["trail", "trail"], ["bowl", "bowl"], ["bowl-edited", "bowl edited"], ["picked", "trail picked"], ["park-on", "park on a trail"],
    ["cat-track", "cat track"], ["cat-skiway", "cat track, ski way"], ["cat-pending", "cat track, pending"], ["trees", "trees"], ["planner", "planner"],
    ["lift-towers", "lift tool, towers"], ["lift-base", "lift tool, base station"], ["lodge", "vanilla lodge"], ["school", "vanilla school"],
    ["fence", "fence"], ["trail-unbound", "trail, keys unbound"], ["shed", "snow shed 24 m"],
    // the pending trail's Create / Cancel (ready, too short, no money)
    ["trail-pending", "trail, pending"], ["trail-pending-short", "trail, pending, too short"], ["trail-pending-money", "trail, pending, no money"]];
  for (const [h, tag] of [[1080, "1080"], [2160, "2160"]]) {
    for (const [i, fam] of ["lifts", "trails", "lodges", "services", "safety"].entries()) {   // r28: the five families
      R25DOCK.push([`r25-0${i + 1}-family-${fam}-${tag}`, h, { scenario: ASH, view: 8, tab: fam }]);
    }
    DOCKS.forEach(([name, sc], i) => {
      R25DOCK.push([`r25-${String(i + 10)}-dock-${name}-${tag}`, h, { scenario: `r25 dock: ${sc}`, view: 8 }]);
    });
  }
}

// r28/families (DECISIONS 820, 821): the five families in one row, the Lifts family's Type row (a station: free; the lift tool before its
// base: free; a line drawn: locked; the key-opened tool: no chip lit), the Safety family, Lodges with the Merge tile and the overlay armed (the
// dock and the status line's legend), the Merge tile's tooltip, the bowl mode (no Bowl tile), the area list with New ski area (and its lock).
// 1080, 2160 and 1080 at text scale 1.25. `--list=r28families` picks this list.
// r27 tooltip sweep: before / after shots of the three views whose text shrank most (Attraction, Trails, Finances), each plain and with a
// shortened tooltip. 1080 only (the dock's Slope colors tip sits off the harness viewport, so it has no shot). `--list=r27tips` picks this list.
const R27TIPS = [
  ["r27-01-attraction-1080", 1080, { scenario: ASH, view: 8 }],
  ["r27-02-attraction-terrain-tip-1080", 1080, { scenario: ASH, view: 8, hover: "Trails, lifts and school", whole: true }],
  ["r27-03-attraction-lifts-tile-tip-1080", 1080, { scenario: ASH, view: 8, hoverSel: '.h-panel [class*="sr-tile_"]', hoverIdx: 2, whole: true }],
  ["r27-04-trails-planner-1080", 1080, { scenario: "Resort Planner plan, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],
  ["r27-05-trails-planner-build-tip-1080", 1080, { scenario: "Resort Planner plan, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", hover: "Build", whole: true }],
  ["r27-06-finances-1080", 1080, { scenario: ASH, view: 5 }],
  ["r27-07-finances-net-tip-1080", 1080, { scenario: ASH, view: 5, hover: "Net", whole: true }],
];

const R28FAMILIES = [];
for (const [h, tag, fs] of [[1080, "1080", 1], [2160, "2160", 1], [1080, "1080-fs125", 1.25]]) {
  ["lifts", "trails", "lodges", "services", "safety"].forEach((fam, i) =>
    R28FAMILIES.push([`r28-0${i + 1}-family-${fam}-${tag}`, h, { scenario: ASH, view: 8, tab: fam, fs }]));
  R28FAMILIES.push(
    [`r28-10-lifts-type-line-base-${tag}`, h, { scenario: "r25 dock: lift tool, base station", view: 8, fs }],
    [`r28-11-lifts-type-line-locked-${tag}`, h, { scenario: "r25 dock: lift tool, towers", view: 8, fs }],
    [`r28-12-lifts-type-top-station-${tag}`, h, { scenario: "r28 dock: gondola top station", view: 8, fs }],
    [`r28-13-lifts-type-key-no-type-${tag}`, h, { scenario: "r28 dock: lift tool by its key, no type yet", view: 8, fs }],
    [`r28-14-lifts-type-key-line-drawn-${tag}`, h, { scenario: "r28 dock: lift tool by its key, line drawn", view: 8, fs }],
    [`r28-20-safety-shed-${tag}`, h, { scenario: "r25 dock: snow shed 24 m", view: 8, fs }],
    [`r28-30-lodges-merge-armed-${tag}`, h, { scenario: "Ash Flat, merge overlay armed", view: 8, fs }],
    [`r28-31-lodges-merge-no-geometry-${tag}`, h, { scenario: "Ash Flat, merge overlay armed no geometry", view: 8, fs }],
    [`r28-32-lodges-merge-tip-${tag}`, h, { scenario: ASH, view: 8, tab: "lodges", hover: "As lodge", fs }],
    [`r28-40-trails-bowl-mode-${tag}`, h, { scenario: "r25 dock: bowl", view: 8, fs }],
    [`r28-41-trails-pending-${tag}`, h, { scenario: "r25 dock: trail, pending", view: 8, fs }],   // Create / Cancel at 1.25 too
    [`r28-42-trails-pending-create-tip-${tag}`, h, { scenario: "r25 dock: trail, pending, no money", view: 8, hover: "Create", fs }],
    [`r28-50-area-list-new-${tag}`, h, { scenario: ASH, view: 8, areas: 1, fs }],
    [`r28-51-area-list-new-tip-${tag}`, h, { scenario: ASH, view: 8, areas: 1, hover: "New ski area", fs }],
    [`r28-52-area-list-sign-locked-${tag}`, h, { scenario: "r28: sign locked", view: 8, areas: 1, fs }],
  );
}

// r26/hubtext: the fence tile's dock and tooltip, free (as shipped) and with a sample price per km. `--list=r26hubtext` picks this list.
const R26HUBTEXT = [];
for (const [h, tag] of [[1080, "1080"], [2160, "2160"]]) {
  R26HUBTEXT.push(
    [`r26-01-fence-dock-free-${tag}`, h, { scenario: "r25 dock: fence", view: 8 }],
    [`r26-02-fence-dock-priced-${tag}`, h, { scenario: "r26 dock: fence, priced", view: 8 }],
    [`r26-03-fence-tip-free-${tag}`, h, { scenario: "r25 dock: fence", view: 8, hover: "Fence" }],
    [`r26-04-fence-tip-priced-${tag}`, h, { scenario: "r26 dock: fence, priced", view: 8, hover: "Fence" }],
  );
}

// r29 objectactions (contract 94, DECISIONS 821): the picked lift's Edit (then the tool on from it, lit), an unfinished lift's block, the
// trail's Closed check (off, then on), a closed trail's row tooltip and map line, both tooltips, and the lift block at text scale 1.25.
// `--list=r29` picks this list.
const R29 = [];
for (const [h, tag] of [[1080, "1080"], [2160, "2160"]]) {
  R29.push(
    [`r29-01-lift-picked-${tag}`, h, { scenario: PICK, view: 2, clickLift: "Meadow Quad" }],
    [`r29-02-lift-edit-on-${tag}`, h, { scenario: PICK, view: 2, clickLift: "Meadow Quad", clickInLift: "Edit" }],
    [`r29-03-lift-unfinished-${tag}`, h, { scenario: PICK, view: 2, clickLift: "Lift 3" }],
    [`r29-04-trail-picked-${tag}`, h, { scenario: PICK, view: 1, clickRun: "Trail 2" }],
    [`r29-05-trail-closed-${tag}`, h, { scenario: PICK, view: 1, clickRun: "Trail 2", clickIn: "Close trail" }],
    [`r29-06-closed-row-tip-${tag}`, h, { scenario: "Ash Flat, no tool on, a closed trail", view: 1, hover: "Trail 2" }],
    [`r29-07-map-closed-${tag}`, h, { scenario: "Trail map open, Ash Flat, a closed trail", view: 1, tab: "runs", whole: 1 }],
  );
}
R29.push(
  // r29-08 (the Edit tooltip) left with LIFT_EDIT_TIP (r31 sweep: the button has no tooltip)
  ["r29-09-closed-tip-1080", 1080, { scenario: PICK, view: 1, clickRun: "Trail 2", thenFold: ["^Settings"], hover: "Close trail" }],
  ["r29-10-lift-edit-fs125-1080", 1080, { scenario: PICK, view: 2, fs: 1.25, clickLift: "Meadow Quad", clickInLift: "Edit" }],
);

// r30 buildings (contract 95, DECISIONS 821): the Buildings view (the 4th of seven tiles) at 1080, 1440 and 2160 and at text scale 1.25:
// closed, a lodge fold open (Eagle's Nest: Full, seats and car spaces), a merged fold open (Landhaus Dresden), every fold open, page 2, the
// row tooltips (a closed hut, a merged building), the tile tooltip; the big resort (the 64 character name); an empty area; the Not linked
// view; and the Guests view's totals. `--list=r30` picks this list.
const R30_B = "Big resort (long name, 30 runs, 12 lifts, 5 unfinished)";
const R30 = [];
for (const [h, tag] of [[1080, "1080"], [1440, "1440"], [2160, "2160"]]) {
  for (const fs of [1, 1.25]) {
    const ft = fs > 1 ? `-fs125` : "";
    R30.push(
      [`r30-01-buildings-${tag}${ft}`, h, { scenario: ASH, view: 3, fs }],
      [`r30-02-lodge-fold-${tag}${ft}`, h, { scenario: ASH, view: 3, foldText: "Eagle", fs }],
      [`r30-03-merged-fold-${tag}${ft}`, h, { scenario: ASH, view: 3, foldText: "Landhaus", fs }],
      [`r30-04-all-folds-${tag}${ft}`, h, { scenario: ASH, view: 3, allFolds: 1, fs }],
      [`r30-05-tiles-${tag}${ft}`, h, { scenario: ASH, view: 3, tab: "trails", whole: 1, fs }],
    );
  }
}
R30.push(
  ["r30-06-all-folds-page2-1080", 1080, { scenario: ASH, view: 3, allFolds: 1, page: 2 }],
  ["r30-07-closed-hut-tip-1080", 1080, { scenario: ASH, view: 3, hover: "Patrol hut 2" }],
  ["r30-08-merged-tip-1080", 1080, { scenario: ASH, view: 3, hover: "City Park" }],
  ["r30-09-tile-tip-1080", 1080, { scenario: ASH, view: 3, hover: "Buildings" }],
  ["r30-10-big-resort-1080", 1080, { scenario: R30_B, view: 3 }],
  ["r30-11-big-resort-folds-fs125-1080", 1080, { scenario: R30_B, view: 3, allFolds: 1, fs: 1.25 }],
  ["r30-12-empty-area-1080", 1080, { scenario: "Ash Flat (runs, lifts, problems), Resort 2 picked (no building)", view: 3 }],
  ["r30-13-not-linked-1080", 1080, { scenario: "Ash Flat (runs, lifts, problems), Not linked picked", view: 3, allFolds: 1 }],
  ["r30-16-no-building-1080", 1080, { scenario: `${ASH}, buildings none`, view: 3 }],
  ["r30-14-guests-totals-1080", 1080, { scenario: ASH, view: 4, allFolds: 1 }],
  ["r30-15-attraction-1080", 1080, { scenario: ASH, view: 8, allFolds: 1 }],
);

// r33 testfixes: the area list in the Not linked view with one free lodge (1 lodge, not 2), its Buildings view, a trail's Snowmaking
// tooltip (sentences end), the Buildings row tooltip of a Not counted merged building (City Park, too far) in metric and imperial, and the
// lodge status line in imperial. `--list=r33` picks this list (main() dispatches it before the others).
const R33 = [];
for (const [h, tag, fs] of [[1080, "1080", 1], [1080, "1080-fs125", 1.25], [2160, "2160", 1]]) {
  R33.push(
    [`r33-01-area-list-not-linked-free-lodge-${tag}`, h, { scenario: ASH + ", Not linked with a free lodge", view: 8, areas: 1, fs }],
    [`r33-02-buildings-not-linked-free-lodge-${tag}`, h, { scenario: ASH + ", Not linked with a free lodge", view: 3, fs }],
    [`r33-05-status-lodge-imperial-${tag}`, h, { scenario: ASH + ", Resort 2 picked, imperial", view: 8, fs }],
  );
}
R33.push(
  ["r33-03-snowmaking-tip-1080", 1080, { scenario: "r25 dock: trail", view: 8, hoverSel: '[class*="sr-checkBox_"]', hoverIdx: 1 }],
  ["r33-04-buildings-not-counted-tip-1080", 1080, { scenario: ASH, view: 3, hover: "City Park" }],
  ["r33-04b-buildings-not-counted-tip-imperial-1080", 1080, { scenario: ASH + ", imperial", view: 3, hover: "City Park" }],
);

// r34 feesunits: rule distances in the player's length unit (imperial: the patrol and lodge tile tips, the Guests car spaces tip, the status
// problem tips), and the spacing slider tip whose lines all end in a period (FeeFirst). `--list=r34` picks this list.
// r36 polish: the header's Not linked entry in its short form (text scale 1 and 1.25), its tooltip with the long entry, and the planner's
// TooLarge line with the scan cap in the player's unit. `--list=r36` picks this list.
const R36 = [
  ["r36-01-header-not-linked-1080", 1080, { scenario: ASH + ", Not linked shown", view: 8 }],
  ["r36-02-header-not-linked-1080-fs125", 1080, { scenario: ASH + ", Not linked shown", view: 8, fs: 1.25 }],
  ["r36-03-header-not-linked-tip-1080", 1080, { scenario: ASH + ", Not linked shown", view: 8, hoverSel: '.h-panel [class*="sr-areaNameText_"]' }],
  ["r36-04-planner-too-large-imperial-1080", 1080, { scenario: ASH + ", planner region too large, imperial", view: 1, tab: "runs" }],
];
// r37 shootfixes: the planner's plan rows and sheet rows in imperial with the field's rises (214.3 m, 194.2 m): 703 ft and 637 ft, as the
// planner's map labels write them (it read 702 / 636 ft). `--list=r37` picks this list.
const R37 = [
  ["r37-01-planner-plan-rows-imperial-1080", 1080, { scenario: "Resort Planner plan, imperial field rises, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],
  ["r37-02-planner-sheet-built-imperial-1080", 1080, { scenario: "Resort Planner lifts, all built, imperial field rises, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs" }],
];
const R34_IMP = ASH + ", imperial";
const R34 = [
  ["r34-01-tile-patrol-tip-imperial-1080", 1080, { scenario: R34_IMP, view: 8, tab: "safety", hover: "Patrol hut" }],
  ["r34-02-tile-lodge-tip-imperial-1080", 1080, { scenario: R34_IMP, view: 8, tab: "buildings", hover: "Chalet" }],
  ["r34-03-guests-car-spaces-tip-imperial-1080", 1080, { scenario: R34_IMP, view: 4, allFolds: 1, hover: "Car spaces" }],
  ["r34-04-problem-trails-no-lift-tip-imperial-1080", 1080, { scenario: R34_IMP, view: 8, problems: 1, hover: "Trails without a lift" }],
  ["r34-04b-problem-no-parking-tip-imperial-1080", 1080, { scenario: R34_IMP, view: 8, problems: 1, hover: "No parking" }],
  ["r34-05-spacing-tip-1080", 1080, { scenario: "Ash Flat, no tool on (runs, lifts, problems)", view: 1, clickRun: "Trail 4", hover: "90 m" }],
];

// r31 batch13 (DECISIONS 821): the header with the History button (normal, lit on the History view, its tooltip), the six-tile row at 1080
// and text scale 1.25 (the tightest fit), the Buildings view, the Lifts Type chip lit for the key-opened lift tool with a line drawn
// (liftLine.type), and the build status line with Resort 2 (no lodge) and Not linked picked. `--list=r31` picks this list.
const R31 = [];
for (const [h, tag, fs] of [[1080, "1080", 1], [1080, "1080-fs125", 1.25], [2160, "2160", 1]]) {
  R31.push(
    [`r31-01-header-history-${tag}`, h, { scenario: ASH, view: 8, fs }],
    [`r31-02-header-history-lit-${tag}`, h, { scenario: ASH, view: 6, fs }],
    [`r31-03-tiles-six-${tag}`, h, { scenario: ASH, view: 5, fs }],
    [`r31-04-buildings-${tag}`, h, { scenario: ASH, view: 3, fs }],
    [`r31-05-lifts-type-key-line-drawn-${tag}`, h, { scenario: "r28 dock: lift tool by its key, line drawn", view: 8, fs }],
    [`r31-06-lifts-type-key-no-type-${tag}`, h, { scenario: "r28 dock: lift tool by its key, no type yet", view: 8, fs }],
    [`r31-07-status-resort2-${tag}`, h, { scenario: "Ash Flat (runs, lifts, problems), Resort 2 picked (no building)", view: 8, fs }],
    [`r31-08-status-not-linked-${tag}`, h, { scenario: "Ash Flat (runs, lifts, problems), Not linked picked", view: 8, fs }],
    [`r31-09-history-revenue-gap-${tag}`, h, { scenario: "Ash Flat (runs, lifts, problems), Resort 2 picked (no building)", view: 6, page: 3, fs }],
  );
}
R31.push(["r31-10-header-history-tip-1080", 1080, { scenario: ASH, view: 8, hoverSel: '.h-panel [class*="sr-headerButton_"]', hoverIdx: 5 }]);

// r32 mapbutton: the header's map button normal and lit (trail map open), at the three sizes. `--list=r32` picks this list.
const R32 = [];
for (const [h, tag, fs] of [[1080, "1080", 1], [1080, "1080-fs125", 1.25], [2160, "2160", 1]]) {
  R32.push(
    [`r32-01-header-map-closed-${tag}`, h, { scenario: ASH, view: 8, fs }],
    [`r32-02-header-map-lit-${tag}`, h, { scenario: ASH + ", trail map open", view: 8, fs }],
  );
}

// r8/hubfix: the Finances income fold at text scale 1.5 (pages 1 to 3), the Finances tile at six, seven and nine digits, the Trails list
// (the patchy North Face row), the Mountain header (the dim "Vertical drop:" label) and the Today card (Vertical skied). 1080 and text scale
// 1.5 are the tightest. `--list=hubfix` picks this list. Before = main 55c19bc3, after = the branch (the file names stay the same).
const HUBFIX = [];
{
  const M = (tag) => `${ASH}, ${tag}`;
  const TILES = '.h-panel [class*="sr-tile_"]';
  HUBFIX.push(
    ["f01-income-p1-fs15-1080", 1080, { scenario: ASH, view: 5, tab: "trails", foldText: "^Income", fs: 1.5 }],
    ["f02-income-p2-fs15-1080", 1080, { scenario: ASH, view: 5, tab: "trails", foldText: "^Income", fs: 1.5, page: 2 }],
    ["f03-income-p3-fs15-1080", 1080, { scenario: ASH, view: 5, tab: "trails", foldText: "^Income", fs: 1.5, page: 3 }],
    ["f04-income-p2-fs125-1080", 1080, { scenario: ASH, view: 5, tab: "trails", foldText: "^Income", fs: 1.25, page: 2 }],
    ["f05-tile-six-fs15-1080", 1080, { scenario: M("money six digits"), view: 8, tab: "trails", fs: 1.5, crop: "tileRow" }],
    ["f06-tile-seven-fs15-1080", 1080, { scenario: M("money seven digits"), view: 8, tab: "trails", fs: 1.5, crop: "tileRow" }],
    ["f07-tile-seven-fs1-1080", 1080, { scenario: M("money seven digits"), view: 8, tab: "trails", crop: "tileRow" }],
    ["f08-tile-nine-fs125-1080", 1080, { scenario: M("money nine digits"), view: 8, tab: "trails", fs: 1.25, crop: "tileRow" }],
    ["f09-tile-six-fs1-1080", 1080, { scenario: M("money six digits"), view: 8, tab: "trails", crop: "tileRow" }],
    ["f10-tile-seven-tip-fs15-1080", 1080, { scenario: M("money seven digits"), view: 8, tab: "trails", fs: 1.5, crop: "tileRow", hoverSel: TILES, hoverIdx: 4 }],
    ["f11-trails-list-1080", 1080, { scenario: ASH, view: 1, tab: "trails" }],
    ["f12-mountain-vertical-1080", 1080, { scenario: ASH, view: 8, tab: "trails" }],
    ["f13-today-1080", 1080, { scenario: ASH, view: 8, tab: "trails", today: 1 }],
  );
}

// r47 (r45 check: an unfolded lift row would not collapse): a pick, a second click on the same row (folds), a pick then a view switch and
// back (folded), a pick of another row (it moves). "clickLifts" prints the open block after each step. `--list=r47`.
const LEGEND = [];
// The legend of the avalanche areas beside the game's Disaster Control panel, the hub closed, at every height and at the largest text.
// `--list=legend`. The run also measures that the legend covers neither the panel nor the toolbar (LEGEND_BOXES).
for (const h of [720, 1080, 2160]) for (const fs of [1, 1.5]) {
  const ft = `${h}${fs > 1 ? "-largest" : ""}`, at = (n) => ({ scenario: "Avalanche legend" + n, hub: 0, whole: 1, fs });
  LEGEND.push([`legend-01-panel-${ft}`, h, at("")], [`legend-02-folded-${ft}`, h, at(", panel folded")], [`legend-03-computing-${ft}`, h, at(", computing")], [`legend-04-menu-${ft}`, h, at(", menu open")]);
}
LEGEND.push(["legend-05-object-selected-1080", 1080, { scenario: "Avalanche legend, object selected", hub: 0, whole: 1 }]);
/** The boxes in rem: the game's panel and the legend (null = not drawn), and the toolbar's top edge (the game's bottom 100 rem). */
const LEGEND_BOXES = `(() => { const r = parseFloat(getComputedStyle(document.documentElement).fontSize), box = (e) => { if (!e) return null; const b = e.getBoundingClientRect();
  return [b.left, b.top, b.right, b.bottom].map((v) => Math.round(v / r * 10) / 10); };
  const head = document.querySelector('[class*="sr-avaHead"]');
  return { panel: box(document.querySelector("#h-infoview .active-infoview-panel_aTq")), legend: box(head && head.parentElement), toolbar: Math.round(innerHeight / r) - 100 }; })()`;
// The graded road's fold page: Smooth rolls or Even slope, Snapping, Lights and Build on release, off and on, with pieces waiting, and a check's tooltip. `--list=r304`.
const R304 = [];
for (const [h, fs] of [[1080, 1], [720, 1], [1080, 1.5], [720, 1.5]]) {
  const at = (name, o) => Object.assign({ scenario: `r25 dock: cat track${name}`, view: 1, tab: "trails", fs, clickRange: "More options (4)" }, o), ft = `${h}${fs > 1 ? "-largest" : ""}`;
  R304.push([`r304-01-page1-${ft}`, h, at("", { clickRange: undefined })], [`r304-02-fold-${ft}`, h, at("", {})], [`r304-03-fold-on-${ft}`, h, at(", ski way", {})],
    [`r304-04-fold-pending-${ft}`, h, at(", pending", {})], [`r304-05-tip-${ft}`, h, at("", { hoverSel: '.h-panel [data-cell="slope"] button' })]);
}
// The picked trail's regrade: the offer, its plan (also one the city cannot pay) and an offer that is off, with their tooltips. `--list=regrade`.
const REGRADE_SHOTS = [];
for (const [h, fs] of [[1080, 1], [720, 1], [1080, 1.5], [720, 1.5]]) {
  const at = (name, o) => Object.assign({ scenario: `r410 dock: regrade ${name}`, view: 1, tab: "trails", fs }, o), ft = `${h}${fs > 1 ? "-largest" : ""}`;
  const chip = { hoverSel: '.h-panel [data-cell="name"] [class*="dockChipKeep"]' };
  REGRADE_SHOTS.push([`regrade-01-offer-${ft}`, h, at("offer", chip)], [`regrade-02-plan-${ft}`, h, at("plan", {})], [`regrade-03-no-money-${ft}`, h, at("plan, no money", {})],
    [`regrade-04-too-deep-${ft}`, h, at("too deep", chip)], [`regrade-05-too-steep-${ft}`, h, at("too steep", chip)]);
}
// Every view, dock, overlay and card at the largest text, and at 1.3 (the legacy interface's own step). `--list=largest [--only=<regex>]
// [--probe]` (the probe prints the faults).
const LARGEST = [], LARGEST_SIZES = [[1080, 1.5], [720, 1.5], [2160, 1.5], [1080, 1.3], [1080, 1]];
for (const [h, fs] of LARGEST_SIZES) {
  const at = (o) => Object.assign({ scenario: ASH, view: 8, fs }, o), ft = `${h}-${Math.round(fs * 100)}`;
  LARGEST.push([`01-attraction-${ft}`, h, at({ allFolds: 1 })], [`02-trails-${ft}`, h, at({ view: 1 })], [`03-lifts-${ft}`, h, at({ view: 2 })],
    [`04-buildings-${ft}`, h, at({ view: 3, allFolds: 1 })], [`05-guests-${ft}`, h, at({ view: 4, allFolds: 1 })], [`06-finances-${ft}`, h, at({ view: 5 })],
    [`07-history-${ft}`, h, at({ view: 6 })], [`08-history-2-${ft}`, h, at({ view: 6, page: 2 })], [`09-history-3-${ft}`, h, at({ view: 6, page: 3 })],
    [`10-today-${ft}`, h, at({ today: 1 })], [`11-problems-${ft}`, h, at({ scenario: BIG, problems: 1 })], [`12-areas-${ft}`, h, at({ areas: 1 })],
    [`13-big-trails-${ft}`, h, at({ scenario: BIG, view: 1 })], [`14-big-lifts-${ft}`, h, at({ scenario: BIG, view: 2 })], [`15-big-finances-${ft}`, h, at({ scenario: BIG, view: 5 })],
    [`16-tab-lodges-${ft}`, h, at({ tab: "lodges" })], [`17-tab-services-${ft}`, h, at({ tab: "services" })], [`18-tab-safety-${ft}`, h, at({ tab: "safety" })],
    [`19-tab-trails-${ft}`, h, at({ tab: "trails" })], [`20-start-${ft}`, h, { scenario: "connected, empty city", fs }],
    [`21-merge-${ft}`, h, at({ scenario: "Ash Flat, building card, cannot pay", tab: "lodges", whole: 1 })],
    [`22-planner-${ft}`, h, at({ scenario: "Resort Planner plan, Ash Flat (runs, lifts, problems)", view: 1, tab: "trails" })],
    [`23-legend-${ft}`, h, { scenario: "Avalanche legend", hub: 0, whole: 1, fs }], [`24-map-${ft}`, h, at({ scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, whole: 1 })]);
}
// The season page and the row that opens it: a season that is over with three findings, a running one, the last one with its findings, the
// Finances and the summer History page. `--list=r359`.
const R359 = [];
for (const [fs, h] of [[1, 1080], [1.25, 1080], [1, 1440]]) {
  const tag = `${h}${fs === 1 ? "" : "-fs125"}`, over = "Ash Flat, closed for the summer, season report";
  R359.push([`r359-1-over-${tag}`, h, { scenario: over, view: 7, fs }], [`r359-2-over-page2-${tag}`, h, { scenario: over, view: 7, page: 2, fs }],
    [`r359-3-runs-${tag}`, h, { scenario: ASH, view: 7, fs }], [`r359-4-finances-${tag}`, h, { scenario: ASH, view: 5, fs }],
    [`r359-5-summer-history-${tag}`, h, { scenario: over, view: 6, fs }],
    [`r359-6-one-area-${tag}`, h, { scenario: "Ash Flat, one ski area in April, season report", view: 7, chevron: 1, fs }]);
}

// The Ski Bus Stop: the bill of its bus in the running costs with the tooltip, its problem row, its tile. `--list=r421`.
const R421 = [];
for (const [fs, h] of [[1, 1080], [1.25, 1080], [1.5, 1080], [1, 2160]]) {
  const tag = `${h}${fs === 1 ? "" : `-fs${fs * 100}`}`;
  R421.push([`r421-1-costs-${tag}`, h, { scenario: ASH, view: 5, foldText: "^Running costs", fs }], [`r421-1b-costs-tip-${tag}`, h, { scenario: ASH, view: 5, foldText: "^Running costs", fs, hover: "Ski bus" }],
    [`r421-2-no-road-${tag}`, h, { scenario: "Ash Flat (runs, lifts, problems), a bus stop without a road", view: 0, problems: 1, fs, hover: "Ski Bus Stop: no road" }],
    [`r421-3-tile-${tag}`, h, { scenario: ASH, view: 3, tab: "services", fs, hover: "Bus stop" }],
    [`r421-4-stops-${tag}`, h, { scenario: "Ash Flat (runs, lifts, problems), ski bus stops", view: 3, foldText: "^Services;;^(Bus stop|Schlossplatz)", fs, ...(fs === 1 ? { hover: "No seat today" } : {}) }],
    [`r421-4b-stops-imperial-${tag}`, h, { scenario: "Ash Flat (runs, lifts, problems), ski bus stops, imperial, no money", view: 3, foldText: "^Services;;^Bus stop", fs, hover: "Buses" }],
    [`r421-5-no-bus-${tag}`, h, { scenario: "Ash Flat (runs, lifts, problems), ski bus stops without a bus", view: 3, foldText: "^Services;;^Bus stop 7", fs }],
    [`r421-6-problems-${tag}`, h, { scenario: "Ash Flat (runs, lifts, problems), ski bus problems", view: 0, problems: 1, fs, hover: "Ski Bus Stop: ride too long" }]);
  for (const [n, name] of [["8-skier-stop", "skier card, waiting for the ski bus"], ["8b-skier-up", "skier card, ski bus up"], ["8c-skier-home", "skier card, ski bus home"]])
    R421.push([`r421-${n}-${tag}`, h, { scenario: `Ash Flat, ${name}`, whole: 1, fs, selPanel: "household" }]);
}

// What a building or a lift does for the next star, and the goals for the bus, the grooming and the avalanches. `--list=r485`.
const R485 = [];
for (const [fs, h] of [[1, 1080], [1.25, 1080]]) {
  const tag = `${h}${fs === 1 ? "" : `-fs${fs * 100}`}`;
  R485.push([`r485-1-goals-${tag}`, h, { scenario: "Overview, goals of the bus, grooming and avalanches", view: 0, foldText: "^Season goals", fs }], [`r485-2-avalanche-goal-${tag}`, h, { scenario: "Overview, goal of the avalanches", view: 0, foldText: "^Season goals", fs, hover: "Few avalanche closures" }],
    [`r485-3-lifts-${tag}`, h, { scenario: "Overview, goal of the avalanches", view: 2, fs }], [`r485-4-services-${tag}`, h, { scenario: "Overview, goals of the bus, grooming and avalanches", view: 3, tab: "services", fs }],
    [`r485-5-lodges-${tag}`, h, { scenario: "Overview, goals of the bus, grooming and avalanches", view: 3, tab: "lodges", fs, hover: "Chalet" }],
    [`r485-6-card-${tag}`, h, { scenario: "Ash Flat, building card, lodge for the next star", whole: 1, fs, selPanel: "household" }], [`r485-7-card-use-${tag}`, h, { scenario: "Ash Flat, building card, use as lodge for the next star", whole: 1, fs, selPanel: "household" }]);
}

// The short cards. The ski bus: every state on the building card and in the hub. `--list=r487`, `--only=<regex>` picks some.
const R487 = [];
const BUS_CARDS = ["one bus", "on the road", "at the hill", "away for today", "four buses", "full, people left", "tomorrow", "powder day", "leaves with guests", "traffic jam", "jam, no ride today", "slow way home", "shares a bus", "parking, cars", "cannot pay", "buses not known",
  ...[1, 2, 3, 4, 5, 6, 7, 8].map((n) => "no bus " + n), "hill, a bus home", "hill, after midnight", "hill, tomorrow", "hill, two close together", "hill, no ride home", "hill, no stop", "hill, closed ski area"];
const LIFT_CARDS = ["normal day", "long line", "no trail at the top", "closed, no trail", "nobody gets there", "closed by the player", "storm", "night", "no power", "thousands"];
for (const [fs, h] of [[1, 1080], [1.5, 1080]]) {
  const tag = `${h}${fs === 1 ? "" : `-fs${fs * 100}`}`;
  for (const what of LIFT_CARDS) {
    const n = what.replace(/[^a-z0-9]+/g, "-"), scenario = "Ash Flat (runs, lifts, problems), lift card, " + what;
    R487.push([`r487-lift-${n}-${tag}`, h, { scenario, view: 2, clickLift: "Meadow Quad", fs }], [`r487-lift-all-${n}-${tag}`, h, { scenario, view: 2, clickLift: "Meadow Quad", thenFold: ["^All figures", "^Riders"], fs }]);
  }
  for (const what of ["a black trail missing", "every level open", "two levels missing", "no lodge", "no green trail for the school", "terrain parks", "every star", "lodges closed for the off-season", "after a load", "no tourist spending"]) {
    const n = what.replace(/[^a-z0-9]+/g, "-"), scenario = "Ash Flat (runs, lifts, problems), attraction, " + what;
    R487.push([`r487-attraction-${n}-${tag}`, h, { scenario, view: 8, fs }], [`r487-attraction-all-${n}-${tag}`, h, { scenario, view: 8, foldText: "^All figures", fs }]);
  }
  for (const what of ["normal", "too full", "was too full", "just built, no parking", "no lift station near", "guests not known", "closed"]) {
    const n = what.replace(/[^a-z0-9]+/g, "-"), card = "Ash Flat, building card, lodge, " + what, hub = "Ash Flat (runs, lifts, problems), lodge, " + what;
    R487.push([`r487-lodge-card-${n}-${tag}`, h, { scenario: card, whole: 1, fs, selPanel: "household" }], [`r487-lodge-hub-${n}-${tag}`, h, { scenario: hub, view: 3, foldText: "^(Chalet|A-Frame|Hut|Base)", fs }],
      [`r487-lodge-all-${n}-${tag}`, h, { scenario: hub, view: 3, foldText: "^(Chalet|A-Frame|Hut|Base);;^All figures", fs }]);
  }
  for (const what of ["normal day", "only a later star needs more guests", "guests enough for every star", "the star's month is there", "no need for the star", "first month", "no trail open", "full, the price is too high"]) {
    const n = what.replace(/[^a-z0-9]+/g, "-"), scenario = "Ash Flat (runs, lifts, problems), guests, " + what;
    R487.push([`r487-guests-${n}-${tag}`, h, { scenario, view: 4, fs }], [`r487-guests-all-${n}-${tag}`, h, { scenario, view: 4, allFolds: 1, fs }]);
  }
  for (const what of ["open", "patchy, three things wrong", "closed, too little snow", "closed, a gap in the snow", "opens in the morning", "avalanche danger", "closed by the player", "natural, no lift", "cat track", "estimated", "off-season", "night"]) {
    const n = what.replace(/[^a-z0-9]+/g, "-"), scenario = "Ash Flat (runs, lifts, problems), trail card, " + what;
    R487.push([`r487-trail-${n}-${tag}`, h, { scenario, view: 1, clickRun: "12 Falcon", fs }], [`r487-trail-all-${n}-${tag}`, h, { scenario, view: 1, clickRun: "12 Falcon", thenFold: ["^All figures", "^Settings"], fs }]);
  }
  for (const k of [2, 4, 5, 6, 7, 8, 10]) R487.push([`r487-many-stops-${k}-${tag}`, h, { scenario: "Ash Flat (runs, lifts, problems), many ski bus stops", view: 3, foldText: `^Services;;^Bus stop ${k}(?![0-9])`, fs }]);
  for (const what of BUS_CARDS) {
    const n = what.replace(/[^a-z0-9]+/g, "-");
    R487.push([`r487-bus-card-${n}-${tag}`, h, { scenario: "Ash Flat, building card, ski bus, " + what, whole: 1, fs, selPanel: "household" }],
      [`r487-bus-hub-${n}-${tag}`, h, { scenario: "Ash Flat (runs, lifts, problems), ski bus, " + what, view: 3, foldText: "^Services;;^Bus st", fs }],
      [`r487-bus-all-${n}-${tag}`, h, { scenario: "Ash Flat (runs, lifts, problems), ski bus, " + what, view: 3, foldText: "^Services;;^Bus st;;^All figures", fs }]);
  }
}

// One way to open a card: a trail, a lift and a building under their own rows, the buttons of each, the Attraction row of the Overview. `--list=r494`.
const R494 = [];
for (const [fs, h] of [[1, 1080], [1.5, 1080]]) {
  const tag = `${h}${fs === 1 ? "" : `-fs${fs * 100}`}`, MANY = "Big resort, thirty trails with long names", ASH = "Ash Flat (runs, lifts, problems)";
  R494.push([`r494-1-trail-${tag}`, h, { scenario: ASH + ", trail card, open", view: 1, clickRun: "12 Falcon", fs }], [`r494-1-trail-wrong-${tag}`, h, { scenario: ASH + ", trail card, patchy, three things wrong", view: 1, clickRun: "12 Falcon", thenFold: ["^Settings"], fs }],
    [`r494-1-lift-${tag}`, h, { scenario: ASH + ", lift card, normal day", view: 2, clickLift: "Meadow Quad", fs }], [`r494-1-lodge-${tag}`, h, { scenario: ASH + ", lodge, normal", view: 3, foldText: "^(Chalet|A-Frame|Hut|Base)", fs }],
    [`r494-1-trails-${tag}`, h, { scenario: ASH, view: 1, fs }], [`r494-1-lifts-${tag}`, h, { scenario: ASH, view: 2, fs }], [`r494-1-buildings-${tag}`, h, { scenario: ASH, view: 3, fs }],
    [`r494-2-first-${tag}`, h, { scenario: MANY, view: 1, foldText: "^Green", clickRun: "1 Obere", fs }], [`r494-2-last-${tag}`, h, { scenario: MANY, view: 1, foldText: "^Cat", clickRun: "Lower Meadow Traverse to the Valley Lift 30", fs }],
    [`r494-2-season-${tag}`, h, { scenario: MANY + ", season over", view: 1, foldText: "^Green", clickRun: "1 Obere", fs }],
    [`r494-3-overview-${tag}`, h, { scenario: "Overview, winter day", view: 0, foldText: "^Attraction", fs }], [`r494-3-overview-fault-${tag}`, h, { scenario: ASH, view: 0, foldText: "^Attraction", fs }],
    [`r494-3-overview-stars-${tag}`, h, { scenario: ASH + ", attraction, every star", view: 0, foldText: "^Attraction", fs }], [`r494-3-new-area-${tag}`, h, { scenario: "Overview, new ski area", view: 0, foldText: "^Attraction", fs }],
    ...["normal day", "first month", "the star's month is there", "no need for the star"].map((w) => [`r494-4-guests-${w.replace(/[^a-z]+/g, "-")}-${tag}`, h, { scenario: ASH + ", guests, " + w, view: 4, fs }]),
    [`r494-5-merged-${tag}`, h, { scenario: ASH, view: 3, foldText: "^Landhaus", fs }], [`r494-5-shed-${tag}`, h, { scenario: ASH + ", shed and pump house", view: 3, foldText: "^Services;;^Grooming", fs }],
    [`r494-6-card-stop-${tag}`, h, { scenario: "Ash Flat, building card, used as a lodge", whole: 1, fs, selPanel: "household" }], [`r494-6-card-use-${tag}`, h, { scenario: "Ash Flat, building card, use as lodge for the next star", whole: 1, fs, selPanel: "household" }],
    [`r494-6-edit-${tag}`, h, { scenario: ASH + ", trail card, open", view: 1, clickRun: "12 Falcon", clickIn: "Edit", fs }]);
}

// The season goals: the line of the Overview, its bars, and the result on the season card. The stars in the title bar and the area list. `--list=r391`.
const R391 = [];
for (const [fs, h] of [[1, 1080], [1.25, 1080], [1.5, 1080]]) {
  const tag = `${h}${fs === 1 ? "" : `-fs${fs * 100}`}`;
  R391.push([`r391-1-line-${tag}`, h, { scenario: "Overview, new season goals", view: 0, fs }], [`r391-2-open-${tag}`, h, { scenario: "Overview, new season goals", view: 0, fold: 0, fs }],
    [`r391-9-loss-${tag}`, h, { scenario: "Overview, goals, a full month at a loss", view: 0, fold: 0, fs, hover: "No full ski month at a loss" }],
    [`r391-3-near-${tag}`, h, { scenario: "Overview, season goals nearly there", view: 0, fold: 0, fs }],
    [`r391-4-card-${tag}`, h, { scenario: "Season card, goals so far", view: 7, fs }], [`r391-5-final-${tag}`, h, { scenario: "Season card, goals final", view: 7, fs }],
    [`r391-8-card-more-${tag}`, h, { scenario: "Season card, goals so far", view: 7, page: 2, fs }],
    [`r391-6-areas-${tag}`, h, { scenario: "Overview, three areas with stars", view: 0, areas: 1, fs, hover: "Garmisch-Partenkirchener Zugspitzgebiet" }], [`r391-7-name-${tag}`, h, { scenario: "Overview, long name with stars", view: 0, fs }]);
}

// Hints that are put aside: avalanche rows for today, a counted one until there are more, one without a count. The News page and its number. `--list=r393`.
const R393 = [];
for (const [fs, h] of [[1, 1080], [1.25, 1080], [1.5, 1080]]) {
  const tag = `${h}${fs === 1 ? "" : `-fs${fs * 100}`}`;
  R393.push([`r393-1-danger-${tag}`, h, { scenario: "Overview, trails closed for danger", view: 0, fs }], [`r393-2-aside-${tag}`, h, { scenario: "Overview, trails closed for danger", view: 0, fs, hideHint: 2 }],
    [`r393-3-winter-${tag}`, h, { scenario: "Overview, winter day", view: 0, fs, hideHint: 3 }], [`r393-4-list-${tag}`, h, { scenario: "Overview, hidden hints", view: 9, fs }],
    [`r393-5-news-link-${tag}`, h, { scenario: "Overview, news", view: 0, fs }], [`r393-6-news-${tag}`, h, { scenario: "Overview, news", view: 9, fs }], [`r393-7-older-${tag}`, h, { scenario: "Overview, news, all read", view: 9, fold: 1, fs }],
    [`r393-8-badge-${tag}`, h, { scenario: "Overview, news", view: 1, fs }], [`r393-9-areas-${tag}`, h, { scenario: "Overview, news of three areas", view: 9, fs }], [`r393-a-first-${tag}`, h, { scenario: "Overview, first news", view: 9, fs }],
    [`r393-b-no-list-${tag}`, h, { scenario: "Overview, news without a list", view: 0, fs }]);
}

// The records at the end of the History page, for one ski area and for three, and their lines in the news. `steps`: buttons in turn, by how their
// text begins. `--list=r401`.
const R401 = [];
for (const [fs, h] of [[1, 1080], [1.25, 1080], [1.5, 1080], [1, 2160], [1.5, 2160]]) {
  const tag = `${h}${fs === 1 ? "" : `-fs${fs * 100}`}`, end = fs === 1.5 ? 4 : 3, at = (name, scenario, steps) => [`r401-${name}-${tag}`, h, { scenario, view: 6, page: end, fs, steps }];
  R401.push(at("1-closed", "Overview, records", []), at("2-open", "Overview, records", ["Records"]), at("3-more", "Overview, records", ["Records", "More records"]),
    [`r401-3-more-last-${tag}`, h, { scenario: "Overview, records", view: 6, page: end, fs, steps: ["Records", "More records", "Next page"] }], at("3-more-imperial", "Overview, records, imperial", ["Records", "More records"]), at("4-outside", "Overview, records", ["Records", "Avalanches outside"]), at("5-city", "Overview, records of three areas", ["Whole city", "Records"]), at("5-city-more", "Overview, records of three areas", ["Whole city", "Records", "More records", "Next page"]), at("6-first", "Overview, first records", ["Records"]),
    [`r401-7-news-${tag}`, h, { scenario: "Overview, records", view: 9, fs }], [`r401-8-from-news-${tag}`, h, { scenario: "Overview, records", view: 9, fs, steps: ["New record: Most skiers"] }]);
}

// The trail dock with Keep to, both rating schemes and both pages. `--list=r410`.
const R410 = [];
for (const [fs, h] of [[1, 1080], [1.25, 1080], [1.5, 1080]]) {
  const tag = `${h}${fs === 1 ? "" : `-fs${fs * 100}`}`;
  for (const [name, scenario] of [["1-na", "r410 dock: trail kept to blue"], ["2-eu", "r410 dock: trail kept to blue, European"], ["3-natural", "r410 dock: natural trail"]])
    R410.push([`r410-${name}-${tag}`, h, { scenario, view: 1, tab: "runs", fs }], [`r410-${name}-more-${tag}`, h, { scenario, view: 1, tab: "runs", fs, steps: ["More options"] }]);
}

// Trails counted without the cat tracks (tiles, list, area card), and the plan sheet after the build. `--list=r396`.
const R396 = [];
for (const [fs, h] of [[1, 1080], [1.5, 1080]]) {
  const tag = `${h}${fs === 1 ? "" : `-fs${fs * 100}`}`;
  R396.push([`r396-1-trails-list-${tag}`, h, { scenario: "Ash Flat, no tool on (runs, lifts, problems)", view: 1, fs }], [`r396-1-overview-${tag}`, h, { scenario: "Ash Flat, no tool on (runs, lifts, problems)", view: 0, fs }],
    [`r396-1-area-${tag}`, h, { scenario: "Ash Flat, no tool on (runs, lifts, problems)", view: 8, fs }],
    [`r396-4-next-3-${tag}`, h, { scenario: "Resort Planner lifts, all built, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", fs }],
    [`r396-4-next-8-${tag}`, h, { scenario: "Resort Planner lifts, all built, 8 bases without power", view: 1, tab: "runs", fs }],
    [`r396-4-done-${tag}`, h, { scenario: "Resort Planner lifts, all built with power", view: 1, tab: "runs", fs }]);
}

// What the next star needs: the nearest three, the fold, the good months with their tip, old runs that wait, the goals of a coming season. `--list=r392`.
const R392 = [];
for (const [fs, h] of [[1, 1080], [1.25, 1080], [1.5, 1080]]) {
  const tag = `${h}${fs === 1 ? "" : `-fs${fs * 100}`}`;
  R392.push([`r392-1-near-${tag}`, h, { scenario: "Overview, stars, much is missing", view: 0, fs }], [`r392-2-all-${tag}`, h, { scenario: "Overview, stars, much is missing", view: 0, fold: 0, fs }],
    [`r392-3-months-${tag}`, h, { scenario: "Overview, four stars, a loss", view: 0, fold: 0, fs, hover: "Good months" }], [`r392-4-green-${tag}`, h, { scenario: "Overview, stars, no green trail", view: 0, fs, hover: "Resort stars" }],
    [`r392-5-wait-${tag}`, h, { scenario: "Overview, stars wait for old runs", view: 0, fs }], [`r392-6-next-${tag}`, h, { scenario: "Overview, goals for next season", view: 0, fold: 0, fs }],
    [`r392-7-first-${tag}`, h, { scenario: "Overview, no star, a short trail", view: 0, fs }], [`r392-8-four-${tag}`, h, { scenario: "Overview, stars, two good months left", view: 0, fs, hover: "Good months" }]);
}

// The resort stars on the Overview, the row of the season card and the card. `--list=r381`.
const R381 = [];
for (const [fs, h] of [[1, 1080], [1.25, 1080], [1.5, 1080]]) {
  const tag = `${h}${fs === 1 ? "" : `-fs${fs * 100}`}`;
  R381.push([`r381-1-three-${tag}`, h, { scenario: "Overview, three stars", view: 0, fs }], [`r381-2-four-${tag}`, h, { scenario: "Overview, four stars, a loss", view: 0, fs }],
    [`r381-3-five-${tag}`, h, { scenario: "Overview, five stars", view: 0, fs }], [`r381-4-waits-${tag}`, h, { scenario: "Overview, season card waits", view: 0, fs }],
    [`r381-5-card-${tag}`, h, { scenario: "Overview, season card waits", view: 7, fs }], [`r381-6-record-${tag}`, h, { scenario: "Season card, a record", view: 7, fs }],
    [`r381-7-long-${tag}`, h, { scenario: "Season card, long name, season report", view: 7, fs }], [`r381-8-score-${tag}`, h, { scenario: ASH, view: 8, fs }],
    [`r381-11-waits-${tag}`, h, { scenario: "Finances, automatic ticket waits", view: 5, fs }], [`r381-12-passes-${tag}`, h, { scenario: "Finances, two pass prices", view: 5, fold: 1, page: fs === 1 ? 1 : 2, fs }],
    [`r381-13-allyear-${tag}`, h, { scenario: "Overview, season card of a resort open all year", view: 0, fs }],
    [`r381-9-auto-${tag}`, h, { scenario: "Finances, automatic ticket", view: 5, fs, hover: "Automatic ticket" }], [`r381-10-own-${tag}`, h, { scenario: "Finances, own ticket", view: 5, fs }]);
}

// Fold headings with their result: Finances with every fold closed, as it opens, with the season pass open, and Guests. `--list=r362`.
const R386 = [];
// A gondola with a mid station in the Lifts view, winter and summer, and the lower lift's card with its summer switch. `--list=r386`.
for (const [fs, h] of [[1, 1080], [1.25, 1080], [1, 2160]]) for (const [s, tag] of [["", "winter"], [", summer", "summer"]])
  R386.push([`r386-${tag}-${h}-fs${fs * 100}`, h, { scenario: "Ash Flat (runs, lifts, problems), a gondola with a mid station" + s, view: 2, fs }],
    [`r386-${tag}-card-${h}-fs${fs * 100}`, h, { scenario: "Ash Flat (runs, lifts, problems), a gondola with a mid station" + s, view: 2, clickLift: "Valley Gondola", fs }]);

const R362 = [];
for (const [fs, h] of [[1, 1440], [1.5, 1080]]) {
  const tag = `${h}${fs === 1 ? "" : "-fs150"}`;
  R362.push([`r362-1-finances-closed-${tag}`, h, { scenario: ASH, view: 5, fold: 0, fs }], [`r362-2-finances-${tag}`, h, { scenario: ASH, view: 5, fs }],
    [`r362-5-pass-locked-${tag}`, h, { scenario: `${ASH}, passes sold out`, view: 5, fold: 1, page: fs === 1 ? 1 : 3, fs }],
    [`r362-3-finances-pass-${tag}`, h, { scenario: ASH, view: 5, fold: 1, page: fs === 1 ? 1 : 3, fs }], [`r362-4-guests-${tag}`, h, { scenario: ASH, view: 4, fs }]);
}

const R330 = [];
// The season line above the trail list: the map's months, own months, all year, a winter closed by them, snow not needed. `--list=r330`.
for (const fs of [1, 1.5]) {
  const ft = fs > 1 ? "-largest" : "";
  R330.push(
    [`r330-01-map${ft}`, 1080, { scenario: ASH, view: 1, hover: "May", fs }],
    [`r330-02-own${ft}`, 1080, { scenario: `${ASH}, own season months`, view: 1, hover: "March", fs }],
    [`r330-03-year${ft}`, 1080, { scenario: `${ASH}, season all year`, view: 1, hover: "May", fs }],
    [`r330-04-own-over${ft}`, 1080, { scenario: `${ASH}, own season over`, view: 1, hover: "Closed for the season", fs }],
    [`r335-01-sold-out${ft}`, 1080, { scenario: `${ASH}, passes sold out`, view: 5, fold: 0, page: fs > 1 ? 3 : 1, fs }],
    [`r335-02-sold-out-tip${ft}`, 1080, { scenario: `${ASH}, passes sold out`, view: 5, fold: 0, page: fs > 1 ? 3 : 1, hover: "Sold out", fs }],
    [`r334-01-pass-own${ft}`, 1080, { scenario: `${ASH}, own season months`, view: 5, fold: 0, hoverSel: '.h-panel [class*="sr-priceRowText_"]', hoverIdx: 1, fs }],
    [`r334-02-pass-year${ft}`, 1080, { scenario: `${ASH}, season all year`, view: 5, fold: 0, hoverSel: '.h-panel [class*="sr-priceRowText_"]', hoverIdx: 1, fs }],
  );
}
const R375 = [];   // the painted mountain at the top of the Overview, at 1080 and 4K and at large text. `--list=r375`.
for (const [tag, h, fs] of [["1080", 1080, 1], ["4k", 2160, 1], ["1080-t125", 1080, 1.25], ["1080-t150", 1080, 1.5]])
  for (const [k, name] of ["Overview, winter day", ASH, "Overview, mountain at sunset", "Overview, mountain at dusk", "Overview, mountain at night", "Overview, mountain in a storm", "Overview, mountain being painted",
    "Overview, no mountain picture", "Overview, long texts", "Overview, spring without an open trail", "Overview, summer", "Overview, half built"].entries())
    R375.push([`r375-${String(k + 1).padStart(2, "0")}-${tag}`, h, { scenario: name, view: 0, fs }]);
// The opening guide: before the sign, each step as the next one, all built, the first ride; at two text sizes. `--list=guide`.
const GUIDE = [];
for (const [tag, h, fs] of [["1080", 1080, 1], ["1080-fs15", 1080, 1.5]])
  for (const [i, name] of ["no Welcome Sign", "no Welcome Sign, had skiers", "the sign stands", "a station alone", "a lift without power", "all built in August",
    "all built, no snow and no pump house", "all built and open", "the first skier rides"].entries())
    GUIDE.push([`guide-${i + 1}-${tag}`, h, i < 2 ? { scenario: "Guide, " + name, fs } : { scenario: "Guide, " + name, view: 0, fs }]);

// The Overview as a new player meets it: a winter day, faults, a spring without an open trail, the summer, a new area, a half built one, two
// areas, the largest text, 4K; then its rows open, the hidden hints and the way to the attraction's page. `--list=r369`.
const R369 = [];
for (const [fs, h] of [[1, 1080], [1.5, 1080], [1, 2160]]) {
  const tag = `${h}${fs === 1 ? "" : "-fs150"}`, at = (o) => Object.assign({ view: 0, fs }, o);
  R369.push([`r369-01-winter-${tag}`, h, at({ scenario: "Overview, winter day" })], [`r369-02-fault-${tag}`, h, at({ scenario: ASH })],
    [`r369-03-spring-${tag}`, h, at({ scenario: "Overview, spring without an open trail" })], [`r369-04-summer-${tag}`, h, at({ scenario: "Overview, summer" })],
    [`r369-05-empty-${tag}`, h, at({ scenario: "Overview, new ski area" })], [`r369-06-half-${tag}`, h, at({ scenario: "Overview, half built" })],
    [`r369-06b-station-${tag}`, h, at({ scenario: "Overview, a station alone" })], [`r369-06c-dark-${tag}`, h, at({ scenario: "Overview, a first lift without power" })],
    [`r369-03b-warm-${tag}`, h, at({ scenario: "Overview, warm week in January" })], [`r369-02b-off-${tag}`, h, at({ scenario: "Overview, skiing stopped by an error" })],
    [`r369-07-two-areas-${tag}`, h, at({ scenario: "Overview, two areas" })], [`r369-08-open-${tag}`, h, at({ scenario: "Overview, winter day", allFolds: 1 })],
    [`r369-09-hidden-${tag}`, h, at({ scenario: "Overview, hidden hints", view: 9 })], [`r369-10-attraction-${tag}`, h, at({ scenario: "Overview, winter day", view: 8 })],
    [`r369-11-long-${tag}`, h, at({ scenario: "Overview, long texts" })], [`r369-12-first-winter-${tag}`, h, at({ scenario: "Overview, first winter" })],
    [`r369-13-page2-${tag}`, h, at({ scenario: "Overview, winter day", page: 2 })]);
  R369.push([`r369-20-card-trail-${tag}`, h, { scenario: "Card, trail drawn", fs }], [`r369-21-card-refused-${tag}`, h, { scenario: "Card, trail refused", fs }],
    [`r369-30-areas-${tag}`, h, at({ scenario: "Overview, two areas", areas: 1 })], [`r369-31-areas-three-${tag}`, h, at({ scenario: "Overview, three areas and a loose lift", areas: 1 })],
    [`r369-32-season-${tag}`, h, at({ scenario: "Overview, winter day", view: 7 })], [`r369-33-areas-one-${tag}`, h, at({ scenario: "Overview, winter day", areas: 1 })],
    [`r369-22-card-lift-${tag}`, h, { scenario: "Card, lift line too steep", fs }], [`r369-23-card-planner-${tag}`, h, { scenario: "Card, planner", fs }]);
}

// The avalanche morning: the choice, its answers, no patrol, another area, the launchers' mark. `--list=morning`.
const MORNING = [];
for (const [fs, h] of [[1, 1080], [1.5, 1080], [1, 2160]]) {
  const tag = `${h}${fs === 1 ? "" : "-fs150"}`, at = (n, o) => Object.assign({ scenario: `Overview, avalanche morning${n}`, view: 0, fs }, o);
  MORNING.push([`morn-01-ask-${tag}`, h, at("")], [`morn-02-blasted-${tag}`, h, at(", blasted")], [`morn-03-closed-${tag}`, h, at(", stay closed")], [`morn-04-late-${tag}`, h, at(", closed past the time")],
    [`morn-05-no-patrol-${tag}`, h, at(", no patrol")], [`morn-06-other-${tag}`, h, at(" in another area")], [`morn-07-whole-${tag}`, h, at("", { whole: 1 })], [`morn-09-quiet-${tag}`, h, at(", quiet")], [`morn-10-quiet-tip-${tag}`, h, at(", quiet", { hover: "Send the patrol to blast" })], [`morn-11-not-today-${tag}`, h, at(", not today", { hover: "Send the patrol to blast" })],
    [`morn-08-tip-${tag}`, h, at("", { hover: "Send the patrol to blast" })]);
}

// The snow load: the question before a large blast, the order, a kept trail's card. `--list=load`.
const LOAD = [];
for (const [fs, h] of [[1, 1080], [1.5, 1080], [1, 2160]]) {
  const tag = `${h}${fs === 1 ? "" : "-fs150"}`, at = (n, o) => Object.assign({ scenario: `Overview, snow load${n}`, view: 0, fs }, o);
  LOAD.push([`load-01-ask-${tag}`, h, at("")], [`load-02-ordered-${tag}`, h, at(", ordered")], [`load-03-whole-${tag}`, h, at("", { whole: 1 })],
    [`load-04-card-${tag}`, h, { scenario: "Edit, trail with a snow load", clickRun: "Trail 2", fs }], [`load-05-many-${tag}`, h, at(" on three trails")],
    [`load-06-bare-${tag}`, h, at(", no patrol")], [`load-07-bare-many-${tag}`, h, at(", no patrol, three trails")], [`load-08-names-${tag}`, h, at("", { hover: "Buildings: 5" })],
    [`load-09-card-bare-${tag}`, h, { scenario: "Edit, trail with a snow load, no patrol", clickRun: "Trail 2", hover: "Snow load", fs }],
    [`load-10-card-asks-${tag}`, h, { scenario: "Edit, trail with a snow load, asks", clickRun: "Trail 2", fs }], [`load-11-card-names-${tag}`, h, { scenario: "Edit, trail with a snow load, asks", clickRun: "Trail 2", hover: "Buildings: 5", fs }],
    [`load-12-card-ordered-${tag}`, h, { scenario: "Edit, trail with a snow load, ordered", clickRun: "Trail 2", fs }], [`load-13-card-lift-${tag}`, h, { scenario: "Edit, trail with a snow load, asks, one lift", clickRun: "Trail 2", fs }],
    [`load-14-five-${tag}`, h, at(" on five trails")]);
}

// The avalanche cannon: its tile, its dock, its rows, its card. `--list=cannon`.
const CANNON = [];
for (const [fs, h] of [[1, 1080], [1.5, 1080], [1, 2160]]) {
  const tag = `${h}${fs === 1 ? "" : "-fs150"}`, rows = `${ASH}, avalanche cannons`;
  CANNON.push([`can-01-safety-${tag}`, h, { scenario: ASH, view: 8, tab: "safety", fs }], [`can-02-dock-${tag}`, h, { scenario: "r25 dock: avalanche cannon", view: 8, fs }],
    [`can-03-rows-${tag}`, h, { scenario: rows, view: 3, foldText: "Avalanche cannon 1", fs }], [`can-04-no-patrol-${tag}`, h, { scenario: `${rows} without a patrol`, view: 3, fs }],
    [`can-05-card-${tag}`, h, { scenario: "Ash Flat, building card, avalanche cannon", whole: 1, fs, selPanel: "household" }],
    [`can-06-card-none-${tag}`, h, { scenario: "Ash Flat, building card, avalanche cannon, no start zone", whole: 1, fs, selPanel: "household" }],
    [`can-07-tip-${tag}`, h, { scenario: ASH, view: 8, tab: "safety", hover: "Cannon", whole: 1, fs }],
    [`can-08-card-low-${tag}`, h, { scenario: "Ash Flat, building card, avalanche cannon too low", whole: 1, fs, selPanel: "household" }]);
}

// What moves and answers: the numbers after a while away. `--list=joy`.
const JOY = [];
for (const [fs, h] of [[1, 1080], [1.5, 1080], [1, 2160]]) {
  const tag = `${h}${fs === 1 ? "" : "-fs150"}`;
  JOY.push([`joy-01-back-${tag}`, h, { scenario: "Overview, winter day", view: 0, back: 1, fs }], [`joy-02-back-summer-${tag}`, h, { scenario: "Overview, summer", view: 0, back: 1, fs }],
    [`joy-10-lifts-${tag}`, h, { scenario: ASH, view: 2, fs }], [`joy-11-trails-${tag}`, h, { scenario: ASH, view: 1, fs }], [`joy-12-lift-picked-${tag}`, h, { scenario: ASH, view: 2, clickLift: "Lift 2", fs }],
    [`joy-13-trails-eu-${tag}`, h, { scenario: `${ASH}, European grading, imperial, °F, percent slopes`, view: 1, fs }],
    ...[["trail not started", "empty"], ["trail drawn", "drawn"], ["trail refused", "refused"], ["trail green and long", "green"], ["trail for experts", "expert"], ["trail in European grading", "eu"], ["cat track", "cat"],
      ["three trails drawn", "three"], ["two cat tracks drawn", "two-cat"], ["bowl", "bowl"], ["park", "park"], ["long name", "long"]]
      .map(([s, n]) => [`joy-20-card-${n}-${tag}`, h, { scenario: `Card, ${s}`, fs }]));
}

const R277 = [];
// The grooming shed and the pump house: their folds, the snowmaking order, the guests lost to missed grooming, the reasons in the Trails view, the notice of
// the season without them, the one capacity line of the Overview and the Lifts view; at the normal and the largest text. `--list=r277`.
for (const fs of [1, 1.5]) {
  const O = `${ASH}, shed and pump house`, ft = fs > 1 ? "-largest" : "";
  R277.push(
    [`r277-01-rows${ft}`, 1080, { scenario: O, view: 3, fs }],
    [`r277-02-shed-fold${ft}`, 1080, { scenario: O, view: 3, foldText: "^Services;;^Grooming shed 1", fs }],
    [`r277-03-pump-fold${ft}`, 1080, { scenario: O, view: 3, foldText: "^Services;;^Pump house", fs }],
    [`r277-04-order-fold${ft}`, 1080, { scenario: O, view: 3, foldText: "^Services;;^Snowmaking order", fs }],
    [`r277-05-order-tip${ft}`, 1080, { scenario: O, view: 3, foldText: "Snowmaking order", hover: "Trail 2", fs }],
    [`r277-06-off${ft}`, 1080, { scenario: `${O}, off`, view: 3, foldText: "^Services;;^Pump house", fs }],
    [`r277-07-season-notice${ft}`, 1080, { scenario: `${O}, season without them`, view: 3, foldText: "^Services;;^Grooming shed 1", fs }],
    [`r277-08-summer${ft}`, 1080, { scenario: `${O}, summer`, view: 3, foldText: "^Services;;^Pump house", fs }],
    [`r277-15-guest-loss${ft}`, 1080, { scenario: O, view: 3, hover: "Guests lost to missed grooming", fs }],
    [`r277-16-guest-loss-no-shed${ft}`, 1080, { scenario: `${ASH}, no shed, no pump house`, view: 3, hover: "Guests lost to missed grooming", fs }],
    [`r277-09-trail-no-groomer${ft}`, 1080, { scenario: O, view: 1, hover: "Trail 2", fs }],
    [`r277-10-trail-part${ft}`, 1080, { scenario: O, view: 1, hover: "1 Ash Flat Meadow", fs }],
    [`r277-11-trail-no-buildings${ft}`, 1080, { scenario: `${ASH}, no shed, no pump house`, view: 1, hover: "Trail 2", fs }],
    [`r277-12-lifts-capacity${ft}`, 1080, { scenario: ASH, view: 2, hover: "Capacity, running lifts", fs }],
    [`r277-13-overview-capacity${ft}`, 1080, { scenario: ASH, view: 8, foldText: "Mountain", page: fs > 1 ? 3 : 2, hover: "Capacity, running lifts", fs }],
    [`r277-14-imperial${ft}`, 1080, { scenario: `${O}, European grading, imperial, °F`, view: 3, foldText: "Pump house", fs }],
  );
}
const R65 = [
  ["r65-01-lifts-no-riders-1080", 1080, { scenario: "Ash Flat, no tool on (runs, lifts, problems), lift no riders", view: 2 }],
  ["r65-02-lifts-no-riders-fs125-1080", 1080, { scenario: "Ash Flat, no tool on (runs, lifts, problems), lift no riders", view: 2, fs: 1.25 }],
  ["r65-03-lifts-no-riders-2160", 2160, { scenario: "Ash Flat, no tool on (runs, lifts, problems), lift no riders", view: 2 }],
  ["r65-04-money-page1-1080", 1080, { scenario: ASH, view: 5, foldText: "^Income" }],
  ["r65-05-money-page1-fs125-1080", 1080, { scenario: ASH, view: 5, foldText: "^Income", fs: 1.25 }],
  ["r65-06-money-page1-2160", 2160, { scenario: ASH, view: 5, foldText: "^Income" }],
];
// r103 B5b: the problem tooltips with the new gain lines (LiftNoPower on the band, SummitLodgeNotLiftServed in the popover).
const R103_CLOSED = "Field 2026-11-02: closed, no lift";
const R103 = [
  ["r103-01-tip-no-power-gain-1080", 1080, { scenario: ASH, view: 8, hover: "Lift 2: no power" }],
  ["r103-02-tip-no-power-gain-fs125-1080", 1080, { scenario: ASH, view: 8, hover: "Lift 2: no power", fs: 1.25 }],
  ["r103-03-tip-summit-gain-1080", 1080, { scenario: R103_CLOSED, view: 8, problems: 1, hover: "Summit lodges unreached" }],
  ["r103-04-tip-summit-gain-fs125-1080", 1080, { scenario: R103_CLOSED, view: 8, problems: 1, hover: "Summit lodges unreached", fs: 1.25 }],
  ["r103-05-tip-no-power-gain-2160", 2160, { scenario: ASH, view: 8, hover: "Lift 2: no power" }],
  // r103 review: two or more no-power lifts fold; the folded row carries the area's "all powered" number
  ["r103-06-tip-folded-no-power-gain-1080", 1080, { scenario: BIG, view: 8, problems: 1, hover: "No power: Lift 8, 9" }],
  ["r103-07-tip-folded-no-power-gain-fs125-1080", 1080, { scenario: BIG, view: 8, problems: 1, hover: "No power: Lift 8, 9", fs: 1.25 }],
];
const R47 = [
  ["r47-01-lift-picked-1080", 1080, { scenario: PICK, view: 2, clickLifts: ["Meadow Quad"] }],
  ["r47-02-lift-second-click-1080", 1080, { scenario: PICK, view: 2, clickLifts: ["Meadow Quad", "Meadow Quad"] }],
  ["r47-03-lift-view-switch-1080", 1080, { scenario: PICK, view: 2, clickLifts: ["Meadow Quad", "tile:1", "tile:2"] }],
  ["r47-04-lift-other-row-1080", 1080, { scenario: PICK, view: 2, clickLifts: ["Meadow Quad", "Lift 3"] }],
];

// r111 (playtest 2026-12-11 P10, P16-P18, P21): the trail rows' toggles beside long names, the picked trail's stats, the shorter row
// tooltip, a toggle's tooltip, the tram station's dock (no fold) and History opening on Today. `--list=r111` picks this list.
const R111_LONG = "Ash Flat (runs, lifts, problems), long trail names";
const R111 = [];
for (const [h, fs0, tag] of [[1080, 1, "1080"], [1080, 1.25, "fs125-1080"], [2160, 1, "2160"]]) {
  R111.push([`r111-01-trail-rows-${tag}`, h, { scenario: R111_LONG, view: 1, fs: fs0 }]);
  R111.push([`r111-02-trail-picked-stats-${tag}`, h, { scenario: PICK, view: 1, clickRun: "Trail 2", thenFold: ["^All figures"], fs: fs0 }]);
  R111.push([`r111-03-tram-station-dock-${tag}`, h, { scenario: "r25 dock: tram base station", view: 8, fs: fs0 }]);
  R111.push([`r111-04-history-today-${tag}`, h, { scenario: ASH, view: 6, fs: fs0 }]);
}
R111.push(["r111-05-row-tip-1080", 1080, { scenario: PICK, view: 1, hover: "Trail 2" }]);
R111.push(["r111-06-toggle-tip-1080", 1080, { scenario: PICK, view: 1, hoverSel: '[class*="sr-rowToggle_"]', hoverIdx: 1 }]);
R111.push(["r111-07-cat-track-toggle-tip-1080", 1080, { scenario: PICK, view: 1, hoverSel: '[class*="sr-rowToggle_"]', hoverIdx: 12 }]);
R111.push(["r111-08-trail-picked-cat-track-1080", 1080, { scenario: PICK, view: 1, clickRun: "Cat Track" }]);
R111.push(["r111-09-history-page2-1080", 1080, { scenario: ASH, view: 6, page: 2 }]);
R111.push(["r111-10-lodge-dock-1080", 1080, { scenario: "r25 dock: vanilla lodge", view: 8 }]);

// r114 (contract 100): the Safety family with the Signs tile, its tooltip, the Signs dock (North American, European, the rope line), Safety
// without the tile (no kind offered). 1080, 2160 and 1080 at text scale 1.25. `--list=r114` picks this list.
const R114 = [];
for (const [h, tag, fs] of [[1080, "1080", 1], [2160, "2160", 1], [1080, "1080-fs125", 1.25]]) {
  R114.push(
    [`r114-01-safety-signs-tile-${tag}`, h, { scenario: ASH, view: 8, tab: "safety", fs }],
    [`r114-02-signs-tile-tip-${tag}`, h, { scenario: ASH, view: 8, tab: "safety", hover: "Signs", fs }],
    [`r114-03-dock-north-american-${tag}`, h, { scenario: "r114 dock: signs, North American", view: 8, fs }],
    [`r114-04-dock-european-${tag}`, h, { scenario: "r114 dock: signs, European", view: 8, fs }],
    [`r114-05-dock-rope-${tag}`, h, { scenario: "r25 dock: rope line", view: 8, fs }],
    [`r114-06-safety-no-signs-${tag}`, h, { scenario: "r114: signs not offered", view: 8, tab: "safety", fs }],
  );
}

// the night with every lift closed and one without power (status line, Today, Lifts), the morning before the first
// chair, a running lift without riders (the band row, its capacity line, the low span in its row tooltip), the Today card by day, the
// Finances tile in its gain color, the trail map frame (summit - base = vertical). `--list=r122` picks this list.
const R122 = [];
{
  const NOTOOL = "Ash Flat, no tool on (runs, lifts, problems)";
  const NIGHT = NOTOOL + ", r122 night closed, a lift without power";
  const DAWN = NOTOOL + ", r122 night before the first chair";
  const NORIDE = NOTOOL + ", r122 no riders problem";
  R122.push(
    ["r122-01-night-status-1080", 1080, { scenario: NIGHT, view: 8 }],
    ["r122-02-night-today-1080", 1080, { scenario: NIGHT, view: 8, today: 1 }],
    ["r122-03-night-lifts-1080", 1080, { scenario: NIGHT, view: 2 }],
    ["r122-04-dawn-lifts-1080", 1080, { scenario: DAWN, view: 2 }],
    ["r122-05-dawn-today-1080", 1080, { scenario: DAWN, view: 8, today: 1 }],
    ["r122-06-no-riders-band-1080", 1080, { scenario: NORIDE, view: 8 }],
    ["r122-07-no-riders-lifts-1080", 1080, { scenario: NORIDE, view: 2 }],
    ["r122-08-low-span-tip-1080", 1080, { scenario: NORIDE, view: 2, hover: "Meadow Quad" }],
    ["r122-09-day-today-1080", 1080, { scenario: ASH, view: 8, today: 1 }],
    ["r122-10-day-lifts-1080", 1080, { scenario: ASH, view: 2 }],
    ["r122-11-trail-map-1080", 1080, { scenario: "Trail map open, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1 }],
    ["r122-12-night-today-fs125-1080", 1080, { scenario: NIGHT, view: 8, today: 1, fs: 1.25 }],
  );
}

// The receipt (raw sum, the diminishing step, lodge base + gain), the score bar's centered tick labels and value marker, the trail
// list's toggle legend and status dots, the build footer closed / with tiles / with a tool's dock (the family row must not move), the
// summer status line and Today card, percent signs. `--list=r126` picks this list.
const R126 = [];
{
  const SUMMER = "Ash Flat (runs, lifts, problems), summer";
  for (const [h, tag, fs] of [[1080, "1080", 1], [1080, "fs125-1080", 1.25], [2160, "2160", 1]]) {
    R126.push(
      [`r126-01-attraction-fold-${tag}`, h, { scenario: PICK, view: 8, fs }],
      [`r126-02-trails-${tag}`, h, { scenario: ASH, view: 1, fs }],
      [`r126-03-footer-tiles-${tag}`, h, { scenario: PICK, view: 2, tab: "lodges", fs }],
      [`r126-04-footer-dock-${tag}`, h, { scenario: "r25 dock: trail", view: 2, fs }],
      [`r126-05-summer-today-${tag}`, h, { scenario: SUMMER, view: 8, today: 1, fs }],
    );
  }
  R126.push(
    ["r126-06-summer-status-1080", 1080, { scenario: "Ash Flat, closed for the summer", view: 8 }],
    ["r126-07-efficiency-tip-1080", 1080, { scenario: PICK, view: 8, hover: "Efficiency" }],
    ["r126-08-diminishing-tip-1080", 1080, { scenario: PICK, view: 8, hover: "After diminishing returns" }],
    ["r126-09-status-tip-1080", 1080, { scenario: ASH, view: 8, hover: "Open" }],
    ["r126-10-trails-eu-imperial-1080", 1080, { scenario: "Ash Flat (runs, lifts, problems), European grading, imperial, °F, percent slopes", view: 1 }],
  );
}

// r133 hub truth: the tiles and status line closed at night and in summer, the labeled snow pair, the warning word on the open (blue)
// status button, the grooming row, the lift rows (closed, tram, no riders), the trail lengths in one unit. `--list=r133` picks this list.
const R133 = [];
{
  const NOTOOL = "Ash Flat, no tool on (runs, lifts, problems)";
  const NIGHT = NOTOOL + ", r122 night closed, a lift without power";
  const NORIDE = NOTOOL + ", r122 no riders problem";
  const SUMMER = "Ash Flat, closed for the summer";
  R133.push(
    ["r133-01-day-status-1080", 1080, { scenario: ASH, view: 8 }],
    ["r133-02-day-today-1080", 1080, { scenario: ASH, view: 8, today: 1 }],
    ["r133-03-night-status-1080", 1080, { scenario: NIGHT, view: 8 }],
    ["r133-04-night-today-1080", 1080, { scenario: NIGHT, view: 8, today: 1 }],
    ["r133-05-night-lifts-1080", 1080, { scenario: NIGHT, view: 2 }],
    ["r133-06-thawing-today-1080", 1080, { scenario: "Ash Flat, thawing", view: 8, today: 1 }],
    ["r133-07-summer-status-1080", 1080, { scenario: SUMMER, view: 8 }],
    ["r133-08-summer-lifts-1080", 1080, { scenario: SUMMER, view: 2 }],
    ["r133-09-day-lifts-1080", 1080, { scenario: ASH, view: 2 }],
    ["r133-10-no-riders-lifts-1080", 1080, { scenario: NORIDE, view: 2 }],
    ["r133-11-trails-1080", 1080, { scenario: ASH, view: 1 }],
    ["r133-12-trails-imperial-1080", 1080, { scenario: "Ash Flat (runs, lifts, problems), European grading, imperial, °F, percent slopes", view: 1 }],
    ["r133-13-status-tip-1080", 1080, { scenario: ASH, view: 8, hover: "Open" }],
    ["r133-14-day-today-fs125-1080", 1080, { scenario: ASH, view: 8, today: 1, fs: 1.25 }],
    ["r133-15-summer-tram-lifts-1080", 1080, { scenario: SUMMER + ", a tram open", view: 2 }],
    ["r133-16-hazards-today-1080", 1080, { scenario: "Ash Flat (runs, lifts, problems), hazards", view: 8, today: 1 }],
    ["r133-17-thawing-status-fs125-1080", 1080, { scenario: "Ash Flat, thawing", view: 8, fs: 1.25 }],
  );
}

// r141 hub wave 4: the summer Lifts tile and total, and the long-line wait. `--list=r141` picks this list (the "before" shots use the
// same names against the scenarios that exist on the parent: r141b-*).
const R141 = [];
{
  const NOTOOL = "Ash Flat, no tool on (runs, lifts, problems)";
  const SUMMER = "Ash Flat, closed for the summer";
  R141.push(
    ["r141-01-summer-tram-status-1080", 1080, { scenario: SUMMER + ", a tram open", view: 8 }],
    ["r141-02-summer-tram-lifts-1080", 1080, { scenario: SUMMER + ", a tram open", view: 2 }],
    ["r141-03-summer-tram-tile-tip-1080", 1080, { scenario: SUMMER + ", a tram open", view: 8, hover: "Lifts" }],
    ["r141-04-day-lifts-wait-1080", 1080, { scenario: NOTOOL, view: 2 }],
    ["r141-05-long-line-status-1080", 1080, { scenario: "Ash Flat (runs, lifts, problems), a long line", view: 8 }],
    ["r141-06-long-line-lifts-1080", 1080, { scenario: "Ash Flat (runs, lifts, problems), a long line", view: 2 }],
    ["r141-07-long-line-band-tip-1080", 1080, { scenario: "Ash Flat (runs, lifts, problems), a long line", view: 8, hover: "in line" }],
    ["r141-08-long-line-lifts-fs125-1080", 1080, { scenario: "Ash Flat (runs, lifts, problems), a long line", view: 2, fs: 1.25 }],
  );
}

// r143 hub: people in line instead of wait minutes. A long line in the band and on the lift's row, the picked lift's In line row with its
// Long flag, the Today card's Longest line and its tip, at 1080 and text scale 1.25. `--list=r143` picks this list (the "before" set is the same
// list against the parent build; its Today and rider rows read "Longest wait" / "Wait").
const R143 = [];
{
  const LONG = "Ash Flat (runs, lifts, problems), a long line";
  R143.push(
    ["r143-01-long-line-status-1080", 1080, { scenario: LONG, view: 8 }],
    ["r143-02-long-line-lifts-1080", 1080, { scenario: LONG, view: 2 }],
    ["r143-03-long-line-band-tip-1080", 1080, { scenario: LONG, view: 8, hover: "Meadow Quad:" }],
    ["r143-04-lift-riders-1080", 1080, { scenario: PICK, view: 2, clickLift: "Meadow Quad" }],
    ["r143-05-line-tip-1080", 1080, { scenario: PICK, view: 2, clickLift: "Meadow Quad", hover: "In line" }],
    ["r143-06-day-today-1080", 1080, { scenario: ASH, view: 8, tab: "trails", today: 1 }],
    ["r143-07-day-today-line-tip-1080", 1080, { scenario: ASH, view: 8, tab: "trails", today: 1, hover: "Longest" }],
    ["r143-08-long-line-lifts-fs125-1080", 1080, { scenario: LONG, view: 2, fs: 1.25 }],
  );
}

// r146 hub wave 5 (truth and polish from the r140 check): the capacity totals (base Lift 2 without power, the long line with it running),
// "No power" in Today, the island lift's short warning with its map marker, October's off-season line, the summer price line (tram / off),
// the receipt's diminishing factor, the Finances spending row, History's "last month" heads and 3-letter months, a closed lift's
// riders, the footer without an empty BUILD lead, the family tab's own highlight. `--list=r146` picks this list (the "before" set is the
// same list against the parent build).
const R146 = [];
{
  const LONG = "Ash Flat (runs, lifts, problems), a long line";
  const SUMMER = "Ash Flat, closed for the summer";
  const ISLAND = "Ash Flat, no tool on (runs, lifts, problems), r122 no riders problem";
  R146.push(
    ["r146-01-lifts-capacity-1080", 1080, { scenario: ASH, view: 2 }],
    ["r146-02-long-line-lifts-1080", 1080, { scenario: LONG, view: 2 }],
    ["r146-03-overview-capacity-1080", 1080, { scenario: ASH, view: 8, fold: 0 }],
    ["r146-04-today-no-power-1080", 1080, { scenario: ASH, view: 8, tab: "trails", today: 1 }],
    ["r146-05-island-band-1080", 1080, { scenario: ISLAND, view: 8 }],
    ["r146-06-island-band-fs125-1080", 1080, { scenario: ISLAND, view: 8, fs: 1.25 }],
    ["r146-07-off-season-status-1080", 1080, { scenario: "Ash Flat, closed for the season, a month before it opens", view: 8 }],
    ["r146-08-summer-finances-off-1080", 1080, { scenario: SUMMER, view: 5, fold: 0 }],
    ["r146-09-summer-finances-tram-1080", 1080, { scenario: SUMMER + ", a tram open", view: 5, fold: 0 }],
    ["r146-10-finances-income-1080", 1080, { scenario: ASH, view: 5, foldText: "^Income" }],
    ["r146-11-history-heads-1080", 1080, { scenario: ASH, view: 6, page: 2 }],
    ["r146-11b-history-heads-summer-1080", 1080, { scenario: "Ash Flat, closed for the season, a month before it opens", view: 6, page: 2 }],
    ["r146-12-lift-still-riding-1080", 1080, { scenario: PICK, view: 2, clickLift: "Lift 2" }],
    ["r146-13-dock-family-on-1080", 1080, { scenario: "r28 dock: gondola top station", view: 2 }],
    ["r146-14-skiers-tip-1080", 1080, { scenario: ASH, view: 8, tab: "trails", today: 1, hover: "Skiers" }],
    ["r146-15-today-fs125-2160", 2160, { scenario: ASH, view: 8, tab: "trails", today: 1, fs: 1.25 }],
  );
}

// Today's snow report heading stays with its board, the stake labels on their marks. `--list=r210` picks this list.
const R210 = [];
{
  const SUMMER = "Ash Flat, closed for the summer";
  for (const [h, tag] of [[1080, "1080"], [2160, "2160"]]) for (const fs of [1, 1.25, 1.5]) {
    const t = `${tag}-fs${String(fs).replace(".", "")}`;
    R210.push(
      [`r210-01-today-p1-${t}`, h, { scenario: ASH, view: 8, tab: "trails", today: 1, fs }],
      [`r210-02-today-p2-${t}`, h, { scenario: ASH, view: 8, tab: "trails", today: 1, page: 2, fs }],
      [`r210-02b-today-p3-${t}`, h, { scenario: ASH, view: 8, tab: "trails", today: 1, page: 3, fs }],
      [`r210-03-today-many-events-p2-${t}`, h, { scenario: "Ash Flat (runs, lifts, problems), today many events", view: 8, tab: "trails", today: 1, page: 2, fs }],
      [`r210-04-today-summer-${t}`, h, { scenario: SUMMER, view: 8, tab: "trails", today: 1, fs }],
    );
  }
}

// The skier card at 1080 and 2160 and text scale 1 / 1.25 / 1.5, and the views its two name buttons open. `--list=r370` picks this list.
// The planner's plans to pick from (QuickRunsControls.tsx PlanCards): three cards, European grading, a changed plan of 15 lifts under them.
const R390 = [];
for (const [h, tag] of [[1080, "1080"], [2160, "2160"]]) for (const fs of [1, 1.25]) {
  const t = `${tag}-fs${String(fs).replace(".", "")}`;
  R390.push(
    [`r390-01-plans-${t}`, h, { scenario: "Resort Planner plan, Ash Flat (runs, lifts, problems)", whole: 1, fs }],
    [`r390-02-plans-eu-${t}`, h, { scenario: "Resort Planner plan, European grading, Ash Flat (runs, lifts, problems)", whole: 1, fs }],
    [`r390-03-plans-15-${t}`, h, { scenario: "Resort Planner plan, 15 lifts (flagged, waiting, other runs), Ash Flat (runs, lifts, problems)", whole: 1, fs }],
  );
}
const R370 = [];
for (const [h, tag] of [[1080, "1080"], [2160, "2160"]]) for (const fs of [1, 1.25, 1.5]) {
  const t = `${tag}-fs${String(fs).replace(".", "")}`;
  R370.push(
    [`r370-01-trail-${t}`, h, { scenario: "Ash Flat, skier card on a trail", whole: 1, fs }],
    [`r370-02-lift-${t}`, h, { scenario: "Ash Flat, skier card on a lift", whole: 1, fs }],
    [`r370-03-load-long-${t}`, h, { scenario: "Ash Flat, skier card after a load, long names", whole: 1, fs }],
    [`r370-04-home-${t}`, h, { scenario: "Ash Flat, skier card on the way home", whole: 1, fs }],
    [`r370-05-little-${t}`, h, { scenario: "Ash Flat, skier card, little known", whole: 1, fs }],
    [`r370-06-family-${t}`, h, { scenario: "Ash Flat, skier card, waiting for the family", whole: 1, fs }],
    [`r370-07-panel-${t}`, h, { scenario: "Ash Flat, skier card on a lift", whole: 1, fs, selPanel: "alone" }],
    [`r370-08-list-${t}`, h, { scenario: "Ash Flat, skier card on a lift", whole: 1, fs, selPanel: "household" }],
    [`r370-09-bus-stop-${t}`, h, { scenario: "Ash Flat, building card, ski bus, one bus", whole: 1, fs, selPanel: "alone" }],
    [`r370-10-merge-list-${t}`, h, { scenario: "Ash Flat, building card, cannot pay", whole: 1, fs, selPanel: "household" }],
    [`r370-11-list-tall-${t}`, h, { scenario: "Ash Flat, skier card after a load, long names", whole: 1, fs, selPanel: "tall" }],
    [`r370-12-lodge-${t}`, h, { scenario: "Ash Flat, building card, lodge", whole: 1, fs, selPanel: "household" }],
    [`r370-13-shed-${t}`, h, { scenario: "Ash Flat, building card, grooming shed", whole: 1, fs, selPanel: "alone" }],
    [`r370-14-patrol-${t}`, h, { scenario: "Ash Flat, building card, patrol", whole: 1, fs, selPanel: "alone" }],
    [`r370-15-used-${t}`, h, { scenario: "Ash Flat, building card, used as a lodge", whole: 1, fs, selPanel: "alone" }],
    [`r370-16-hotel-${t}`, h, { scenario: "Ash Flat, building card, hotel", whole: 1, fs, selPanel: "alone" }],
  );
}

// The Trails list marks trails with a loose end, the status tooltip without the snow report, the stake labels and a long lift name at text
// scale 1 / 1.25 / 1.5. `--list=r214` picks this list.
const R214 = [];
{
  const TEN = "Ash Flat, no tool on (runs, lifts, problems), ten loose trail ends";
  const LONG = "Ash Flat, no tool on (runs, lifts, problems), long lift name";
  const STAKE = "Ash Flat (runs, lifts, problems), today stake 150 in";
  const card = "Ash Flat, snow report card, stake 150 in";
  for (const fs of [1, 1.25, 1.5]) {
    const t = `fs${String(fs).replace(".", "")}`;
    R214.push(
      [`r214-01-trails-loose-marks-1080-${t}`, 1080, { scenario: TEN, view: 1, fs }],
      [`r214-07-overview-loose-ends-1080-${t}`, 1080, { scenario: TEN, view: 0, hover: "10 trail ends not connected", fs }],
      [`r214-02-trail-row-tip-1080-${t}`, 1080, { scenario: TEN, view: 1, hover: "Trail 2", fs }],
      [`r214-03-status-tip-1080-${t}`, 1080, { scenario: ASH, view: 8, hover: "Partly open", fs }],
      [`r214-04-stake-labels-1080-${t}`, 1080, { scenario: card, whole: 1, fs }],
      [`r214-05-today-board-1080-${t}`, 1080, { scenario: STAKE, view: 8, tab: "trails", today: 1, page: 3, fs }],
      [`r214-06-trail-detail-long-lift-1080-${t}`, 1080, { scenario: LONG, view: 1, clickRun: "1 Ash Flat Meadow", thenFold: ["^All figures"], fs }],
    );
  }
}

// The trail map of a resort painted in areas: the buttons, one area, an area being painted, the card that changes the areas (2: the areas of
// a lift), the longest names, the saved note with the trail list. `--list=areas` picks this list.
const AREAS = [];
{
  const S = (what) => `Trail map open, panorama${what} (runs, lifts, problems)`;
  for (const fs of [1, 1.25, 1.5]) {
    const t = `fs${String(fs).replace(".", "")}`, at = (what, more) => Object.assign({ scenario: S(what), view: 1, tab: "runs", whole: 1, fs }, more);
    AREAS.push(
      [`areas-01-whole-${t}`, 1080, at(", whole mountain, areas")],
      [`areas-02-one-${t}`, 1080, at(", one area, areas")],
      [`areas-03-painting-${t}`, 1080, at(", one area painting, areas")],
      [`areas-04-card-${t}`, 1080, at(", one area, areas", { mapEdit: 1 })],
      [`areas-05-card-pick-${t}`, 1080, at(", one area, areas", { mapEdit: 2 })],
      [`areas-06-card-whole-${t}`, 1080, at(", whole mountain, areas", { mapEdit: 1 })],
      [`areas-07-long-names-${t}`, 1080, at(", long names, areas", { mapEdit: 1 })],
      [`areas-08-one-mountain-${t}`, 1080, at(", Ash Flat")],
      [`areas-09-roads-${t}`, 1080, at(", Corwen roads")],
      [`areas-11-eu-${t}`, 1080, at(", European grading, Ash Flat")],
      [`areas-10-saved-${t}`, 1080, { scenario: "Trail map open, picture saved, Ash Flat (runs, lifts, problems)", view: 1, tab: "runs", whole: 1, fs }],
    );
  }
}

// The Trails list with the Build panel open and Today's snow block at text scale 1 / 1.5. `--list=r219` picks this list.
const R219 = [];
{
  const STAKE = "Ash Flat (runs, lifts, problems), today stake 150 in";
  for (const fs of [1, 1.5]) {
    const t = `fs${String(fs).replace(".", "")}`;
    R219.push(
      [`r219-01-trails-list-big-1080-${t}`, 1080, { scenario: BIG, view: 1, fs }],
      [`r219-02-today-snow-1080-${t}`, 1080, { scenario: STAKE, view: 8, tab: "trails", today: 1, page: 1, fs }],
      [`r219-03-today-snow-p2-1080-${t}`, 1080, { scenario: STAKE, view: 8, tab: "trails", today: 1, page: 2, fs }],
    );
  }
}

// Hub shots: the picked trail's title, the night line and Close trail, the status line at 1.25, the Events page. `--list=r201` picks this
// list; `--base=<harness url>` runs it against another build (the "before" set: a server on the parent build).
const R201 = [];
{
  const NIGHT = "Ash Flat, no tool on (runs, lifts, problems), r122 night before the first chair";
  R201.push(
    ["r201-01-trail-night-1080", 1080, { scenario: NIGHT, view: 1, clickRun: "Trail 2" }],
    ["r201-01b-area-night-1080", 1080, { scenario: NIGHT, view: 1, clickRun: "Trail 4" }],
    ["r201-02-trail-day-1080", 1080, { scenario: PICK, view: 1, clickRun: "Trail 2" }],
    ["r201-03-trail-night-fs125-1080", 1080, { scenario: NIGHT, view: 1, clickRun: "Trail 2", fs: 1.25 }],
    ["r201-04-status-night-fs125-1080", 1080, { scenario: NIGHT, view: 1, fs: 1.25 }],
    ["r201-05-status-day-fs125-1080", 1080, { scenario: PICK, view: 1, fs: 1.25 }],
    ["r201-06-trail-day-fs125-2160", 2160, { scenario: PICK, view: 1, clickRun: "Trail 2", fs: 1.25 }],
    ["r201-07-events-many-1080", 1080, { scenario: "Ash Flat (runs, lifts, problems), today many events", view: 8, tab: "trails", today: 1 }],
    ["r201-08-events-many-page2-1080", 1080, { scenario: "Ash Flat (runs, lifts, problems), today many events", view: 8, tab: "trails", today: 1, page: 2 }],
    ["r201-09-lifts-scroll-fs125-1080", 1080, { scenario: PICK, view: 2, fs: 1.25 }],
  );
}

// The snow stake on the Welcome Sign card (0, 30 in, 150 in, 315 in, metric, text scale 1.5), the snow report on the Today page, and a
// loose trail end: the picked trail's Join loose end and its tip. `--list=joins` picks this list.
const JOINS = [];
{
  const LOOSE = "Ash Flat, no tool on (runs, lifts, problems), loose trail end";
  const card = (n) => "Ash Flat, snow report card, " + n;
  JOINS.push(
    ["stake-01-0-1080", 1080, { scenario: card("stake 0"), whole: 1 }],
    ["stake-02-30in-1080", 1080, { scenario: card("stake 30 in"), whole: 1 }],
    ["stake-03-150in-1080", 1080, { scenario: card("stake 150 in"), whole: 1 }],
    ["stake-04-315in-1080", 1080, { scenario: card("stake 315 in"), whole: 1 }],
    ["stake-05-metric-1080", 1080, { scenario: card("stake metric"), whole: 1 }],
    ["stake-06-150in-fs150-2160", 2160, { scenario: card("stake 150 in"), whole: 1, fs: 1.5 }],
    ["stake-07-today-1080", 1080, { scenario: ASH, view: 8, tab: "trails", today: 1 }],
    ["stake-08-today-fs125-1440", 1440, { scenario: ASH, view: 8, tab: "trails", today: 1, fs: 1.25 }],
    ["join-01-picked-trail-1080", 1080, { scenario: LOOSE, view: 1, clickRun: "Trail 2" }],
    ["join-02-button-tip-1080", 1080, { scenario: LOOSE, view: 1, clickRun: "Trail 2", hover: "Join loose end" }],
    ["join-05-picked-trail-fs125-1080", 1080, { scenario: LOOSE, view: 1, clickRun: "Trail 2", fs: 1.25 }],
    ["join-06-refused-1080", 1080, { scenario: LOOSE + " refused", view: 1, clickRun: "Trail 2" }],
    ["join-07-too-steep-1080", 1080, { scenario: LOOSE + " too steep", view: 1, clickRun: "Trail 2" }],
    ["join-08-refused-fs150-2160", 2160, { scenario: LOOSE + " refused", view: 1, clickRun: "Trail 2", fs: 1.5 }],
  );
}

// r160: the closed winter's receipts and notice button (O1), a summer tram's rider rows and a closed tram's walkers (O2).
// `--list=r160` picks this list.
const R160 = [];
{
  const WAIT = "Ash Flat (runs, lifts, problems), a closed winter, old runs wait";
  const NOTRAIL = "Ash Flat (runs, lifts, problems), a winter with no open trail";
  R160.push(
    ["r160-01-convert-status-1080", 1080, { scenario: WAIT, view: 8 }],
    ["r160-02-convert-receipt-1080", 1080, { scenario: WAIT, view: 8, fold: 0 }],
    ["r160-03-no-trail-receipt-1080", 1080, { scenario: NOTRAIL, view: 8, fold: 0 }],
    ["r160-04-convert-lessons-1080", 1080, { scenario: WAIT, view: 5, fold: 0 }],
    // an old run's card: the button to the conversion and what deletes the run
    ["r160-07-convert-run-card-1080", 1080, { scenario: WAIT, view: 1, clickRun: "Trail 4" }],
    ["r160-05-summer-tram-riders-1080", 1080, { scenario: "Ash Flat, closed for the summer, a tram open", view: 2, clickLift: "Summit Tram" }],
    ["r160-06-tram-closed-walkers-1080", 1080, { scenario: "Ash Flat, closed for the summer, the tram closed with walkers", view: 2, clickLift: "Summit Tram" }],
  );
}

// r163 F2: a closed winter whose receipt reads "Lifts 30" beside a Lifts tile at 0 open: the Lifts row's tip names the sightseeing tram.
// `--list=r163` picks this list.
const R163 = [];
{
  const TRAM = "Ash Flat (runs, lifts, problems), a closed winter, old runs wait, the tram scores";
  R163.push(
    ["r163-01-closed-winter-tram-receipt-1080", 1080, { scenario: TRAM, view: 8 }],
    ["r163-02-closed-winter-tram-lifts-tip-1080", 1080, { scenario: TRAM, view: 8, hover: "Lifts", hoverIn: '[class*="sr-infoLabel"]' }],
    ["r163-03-summer-tram-lifts-tip-1080", 1080, { scenario: "Ash Flat, closed for the summer, a tram open", view: 8, hover: "Lifts", hoverIn: '[class*="sr-infoLabel"]' }],
    // W1: the closing tram: one state word (row and Close row), no In line row
    ["r163-04-tram-closing-riders-1080", 1080, { scenario: "Ash Flat, closed for the summer, the tram closing with riders", view: 2, clickLift: "Summit Tram" }],
  );
}

// r151 (E2): the band's +N popover rows carry the Show me marker like the band rows. `--list=r151` picks this list.
const R151 = [["r151-01-popover-marker-1440", 1440, { scenario: BIG, view: 8, problems: 1 }], ["r151-02-popover-marker-fs125-1080", 1080, { scenario: BIG, view: 8, problems: 1, fs: 1.25 }]];
/** A double click on Regrade pays nothing: once the plan is open, Build touches no part of the old chip. There stand Back and, left of it, the
 *  trail's name, which takes no click. */
async function regradeClicks(b, base) {
  let bad = 0;
  for (const [h, fs_] of [[720, 1], [1080, 1], [1080, 1.25], [2160, 1]]) {
    const at = {};
    for (const what of ["offer", "plan"]) {
      await open(b, base, Math.round(h * 16 / 9), h);
      at[what] = await evalAsync(b, `(async () => { const p = new URLSearchParams(${JSON.stringify(new URLSearchParams({ clean: 1, scenario: "r410 dock: regrade " + what, view: 1, tab: "trails", fs: fs_ }).toString())});
        await window.SkiLayout.shot(p);
        return Array.from(document.querySelectorAll('.h-panel [data-cell="name"] [class*="dockChipKeep"]')).map((e) => { const r = e.getBoundingClientRect(); return { text: e.textContent.trim(), l: r.left, r: r.right }; }); })()`, 60000);
    }
    const chip = at.offer.find((e) => e.text === "Regrade"), back = at.plan.find((e) => e.text === "Back"), build = at.plan.find((e) => e.text === "Build");
    const ok = chip && back && build && build.l >= chip.r && back.l < chip.r && back.r > chip.l;
    if (!ok) bad++;
    console.log(`${ok ? "ok  " : "FAIL"} regrade double click ${h} x${fs_}: ${JSON.stringify({ chip, back, build })}`);
  }
  return bad;
}

async function shots(b, base, dir, list) {
  fs.mkdirSync(dir, { recursive: true });
  for (const [file, h, p0] of list) {
    const w = Math.round(h * 16 / 9);
    const p = Object.assign({}, p0);
    const { hideHint, drag, hover, hoverIn, hoverSel, hoverIdx, click, clickRange, clickRun, clickIn, clickLift, thenFold, clickLifts, clickInLift, hoverPlot, whole, iconMode, scrollY, scrollIn, scrollInY, crop, chevron, bg } = p;
    delete p.steps; delete p.hideHint; delete p.clickRun; delete p.clickIn; delete p.clickLift; delete p.clickLifts; delete p.clickInLift; delete p.drag; delete p.hoverIdx; delete p.hover; delete p.hoverIn; delete p.hoverSel; delete p.click; delete p.clickRange; delete p.hoverPlot; delete p.whole; delete p.iconMode; delete p.scrollY; delete p.scrollIn; delete p.scrollInY; delete p.crop; delete p.chevron; delete p.bg;
    await open(b, base, w, h);
    if (bg) await evalAsync(b, `(() => { document.body.classList.add(${JSON.stringify("h-bg-" + bg)}); return true; })()`, 10000);
    if (iconMode) await evalAsync(b, `(() => { window.skiResortIconMode = ${JSON.stringify(iconMode)}; return true; })()`, 10000);
    const m = await evalAsync(b, `(async () => { const p = new URLSearchParams(${JSON.stringify(new URLSearchParams(Object.assign({ clean: 1 }, p)).toString())});
      await window.SkiLayout.shot(p); return document.body.getAttribute("data-shot-ready"); })()`, 60000);
    for (const want of p0.steps || []) {
      const ok = await evalAsync(b, `(async () => { const want = ${JSON.stringify(want)};
        const el = Array.from(document.querySelectorAll('.h-panel button')).find((e) => (e.textContent || '').trim().startsWith(want));
        if (!el) return false; el.click(); await new Promise((r) => setTimeout(r, 400)); return true; })()`, 10000);
      if (!ok) console.log(`shot ${file}: button "${want}" not found`);
    }
    for (const want of [clickRange, click]) {
      if (!want) continue;
      const ok = await evalAsync(b, `(async () => { const want = ${JSON.stringify(want)};
        const el = Array.from(document.querySelectorAll('.h-panel button')).find((e) => (e.textContent || '').trim() === want);
        if (!el) return false; el.click(); await new Promise((r) => setTimeout(r, 300)); return true; })()`, 10000);
      if (!ok) console.log(`shot ${file}: button "${want}" not found`);
    }
    if (hideHint) {   // the x of the first rows of "Notices". Prints each row: its text, its height before and after
      const rows = await evalAsync(b, `(async () => { const xs = Array.from(document.querySelectorAll('.h-panel button[class*="sr-lookClose_"]')).slice(0, ${hideHint});
        const cards = xs.map((x) => x.parentElement), high = cards.map((c) => c.offsetHeight);
        for (const x of xs) { x.click(); await new Promise((r) => setTimeout(r, 200)); }
        return cards.map((c, i) => c.textContent + " | " + high[i] + " -> " + c.offsetHeight); })()`, 10000);
      console.log(`shot ${file}: ${JSON.stringify(rows)}`);
    }
    if (p.dockMore) await evalAsync(b, `(async () => { const el = document.querySelector('.h-panel button[class*="sr-dockMore_"]'); if (el) { el.click(); await new Promise((r) => setTimeout(r, 300)); } return !!el; })()`, 10000);   // the dock's second page
    if (chevron) {   // hubui: close the build strip with its chevron
      const ok = await evalAsync(b, `(async () => { const el = document.querySelector('.h-panel button[class*="sr-tabChevron_"]');
        if (!el) return false; el.click(); await new Promise((r) => setTimeout(r, 400)); return true; })()`, 10000);
      if (!ok) console.log(`shot ${file}: no strip chevron`);
    }
    if (clickRun) {   // pick a run row: its button's text starts with the run's name
      const ok = await evalAsync(b, `(async () => { const want = ${JSON.stringify(clickRun)};
        const el = Array.from(document.querySelectorAll('.h-panel button[class*="runFly"]')).find((e) => (e.textContent || '').trim().startsWith(want));
        if (!el) return false; el.click(); await new Promise((r) => setTimeout(r, 400)); return true; })()`, 10000);
      if (!ok) console.log(`shot ${file}: run row "${clickRun}" not found`);
    }
    const openFolds = async () => {   // folds of the picked trail or lift, by a regex on their text
      if (thenFold) await evalAsync(b, `(async () => { for (const re of ${JSON.stringify(thenFold)}) for (const f of Array.from(document.querySelectorAll('.h-panel button[class*="foldRow"]')).filter((x) => new RegExp(re, "i").test(x.textContent) && !/foldRowOpen/.test(x.className))) {
        f.click(); await new Promise((r) => setTimeout(r, 300)); } return true; })()`, 10000);
    };
    if (clickRun) await openFolds();
    if (clickIn) {   // after the trail pick, the first button of its card with this text (the park's Edit in Settings stands above the trail's own)
      const ok = await evalAsync(b, `(async () => { const want = ${JSON.stringify(clickIn)};
        const el = Array.from(document.querySelectorAll('.h-panel [data-open] button')).find((e) => (e.textContent || '').trim() === want);
        if (!el) return false; el.click(); await new Promise((r) => setTimeout(r, 400)); return true; })()`, 10000);
      if (!ok) console.log(`shot ${file}: button "${clickIn}" not found`);
    }
    if (clickLift) {   // 1.1 L3: pick a lift row by its name (the lift table's first liftFly buttons; rider names come after a pick)
      const ok = await evalAsync(b, `(async () => { const want = ${JSON.stringify(clickLift)};
        const el = Array.from(document.querySelectorAll('.h-panel button[class*="liftFly"]')).find((e) => (e.textContent || '').trim().startsWith(want));
        if (!el) return false; el.click(); await new Promise((r) => setTimeout(r, 400)); return true; })()`, 10000);
      if (!ok) console.log(`shot ${file}: lift row "${clickLift}" not found`);
    }
    if (clickLift) await openFolds();
    if (clickLifts) {   // r47: steps in turn, a lift row by its name or "tile:N" (the Nth view tile); after each, the open lift block (or none)
      for (const step of clickLifts) {
        const open = await evalAsync(b, `(async () => { const want = ${JSON.stringify(step)};
          const tile = want.startsWith("tile:") ? Number(want.slice(5)) : -1;
          const el = tile >= 0 ? document.querySelectorAll('.h-panel [class*="sr-tileRow_"] button')[tile]
            : Array.from(document.querySelectorAll('.h-panel button[class*="liftFly"]')).find((e) => (e.textContent || '').trim().startsWith(want));
          if (!el) return null; el.click(); await new Promise((r) => setTimeout(r, 400));
          const o = document.querySelector('.h-panel [data-open] button[class*="liftFly"]');
          return o ? (o.textContent || '').trim().slice(0, 24) : "none"; })()`, 10000);
        console.log(`shot ${file}: ${step} -> open lift block: ${open === null ? "STEP NOT FOUND" : open}`);
      }
    }
    if (clickInLift) {   // then a button of the picked lift's block by its exact text (e.g. "Close lift": the mock answers like C#)
      const ok = await evalAsync(b, `(async () => { const want = ${JSON.stringify(clickInLift)};
        const el = Array.from(document.querySelectorAll('.h-panel [data-open] button')).find((e) => (e.textContent || '').trim() === want);
        if (!el) return false; el.click(); await new Promise((r) => setTimeout(r, 400)); return true; })()`, 10000);
      if (!ok) console.log(`shot ${file}: button "${clickInLift}" not found in the lift block`);
    }
    if (drag) {   // r3/sliders: [slider index, from 0..1, to 0..1, release]. Real mouse input on the slider track; prints the triggers it sent
      const [k, from, to, release] = drag;
      const r = await evalAsync(b, `(() => { window.__dragLog0 = window.SkiHarness.log.length;
        const e = document.querySelectorAll('.h-panel [class*="sr-sliderTrack_"]')[${Number(k)}]; if (!e) return null;
        const q = e.getBoundingClientRect(); return { l: q.left, w: q.width, y: q.top + q.height / 2 }; })()`, 10000);
      if (r) {
        const x = (f) => r.l + r.w * f;
        await b.send("Input.dispatchMouseEvent", { type: "mouseMoved", x: x(from), y: r.y });
        await b.send("Input.dispatchMouseEvent", { type: "mousePressed", x: x(from), y: r.y, button: "left", buttons: 1, clickCount: 1 });
        for (let i = 1; i <= 8; i++) {
          await b.send("Input.dispatchMouseEvent", { type: "mouseMoved", x: x(from + (to - from) * i / 8), y: r.y, button: "left", buttons: 1 });
          await sleep(30);
        }
        if (release) await b.send("Input.dispatchMouseEvent", { type: "mouseReleased", x: x(to), y: r.y, button: "left", buttons: 0, clickCount: 1 });
        await sleep(300);
        const sent = await evalAsync(b, `JSON.stringify(window.SkiHarness.log.slice(window.__dragLog0))`, 10000);
        console.log(`shot ${file}: drag ${from} -> ${to}${release ? " (released)" : " (held)"} sent ${sent}`);
      } else console.log(`shot ${file}: slider ${k} not found`);
    }
    if (scrollY) {   // scroll the panel's content (a long Runs view: the lower rows) by this many px
      const n = await evalAsync(b, `(() => { const e = document.querySelector('.h-panel .h-pscroll-content'); if (!e) return 0; e.scrollTop = ${Number(scrollY)}; return 1; })()`, 10000);
      if (!n) console.log(`shot ${file}: no panel content to scroll`);
      await sleep(300);
    }
    if (scrollIn) {   // then one named box inside the panel (a class name part, as the plan list's)
      const n = await evalAsync(b, `(() => { const e = document.querySelector('.h-panel [class*="${scrollIn}"]'); if (!e) return 0; e.scrollTop = ${Number(scrollInY || 0)}; return 1; })()`, 10000);
      if (!n) console.log(`shot ${file}: no box named ${scrollIn}`);
      await sleep(300);
    }
    if (hoverPlot !== undefined) {
      const at = await evalAsync(b, `(() => { const ps = Array.from(document.querySelectorAll('.h-panel [class*="sr-histPlot_"]'));
        const e = ps[ps.length - 1]; if (!e) return null; const r = e.getBoundingClientRect();
        return { x: r.left + r.width * ${Number(hoverPlot)}, y: r.top + r.height / 2 }; })()`, 10000);
      if (at) {   // two moves. The first enters the plot (the tooltip opens). The second is the mousemove that picks the bucket
        await b.send("Input.dispatchMouseEvent", { type: "mouseMoved", x: at.x - 2, y: at.y });
        await sleep(200);
        await b.send("Input.dispatchMouseEvent", { type: "mouseMoved", x: at.x, y: at.y });
        await sleep(400);
      } else console.log(`shot ${file}: no chart plot to point at`);
    }
    if (hoverSel) {
      const at = await evalAsync(b, `(() => { const e = document.querySelectorAll(${JSON.stringify(hoverSel)})[${Number(hoverIdx || 0)}]; if (!e) return null;
        const r = e.getBoundingClientRect(); return { x: r.left + r.width / 2, y: r.top + r.height / 2 }; })()`, 10000);
      if (at) {
        await b.send("Input.dispatchMouseEvent", { type: "mouseMoved", x: at.x, y: at.y });
        await sleep(400);
      } else console.log(`shot ${file}: hover selector "${hoverSel}" not found`);
    }
    if (hover) {
      const at = await evalAsync(b, `(() => { const want = ${JSON.stringify(hover)};
        const els = Array.from(document.querySelectorAll('.h-panel ' + ${JSON.stringify(hoverIn || "*")})).filter((e) => (e.textContent || '').trim().startsWith(want) && e.getBoundingClientRect().width > 0);
        els.sort((a, c) => a.textContent.length - c.textContent.length || c.querySelectorAll('*').length - a.querySelectorAll('*').length);
        const e = els[0]; if (!e) return null; const r = e.getBoundingClientRect(); return { x: r.left + Math.min(r.width / 2, 20), y: r.top + r.height / 2 }; })()`, 10000);
      if (at) {
        await b.send("Input.dispatchMouseEvent", { type: "mouseMoved", x: at.x, y: at.y });
        await sleep(400);
      } else console.log(`shot ${file}: hover target "${hover}" not found`);
    }
    if (process.argv.includes("--probe")) {   // before the shrink: what lies on each other, which tile texts are too wide, how far the page runs over
      const found = await evalAsync(b, "({ hits: window.SkiLayout.collisions(), cuts: window.SkiLayout.tileCuts(), over: (window.SkiLayout.measure() || {}).overPx })", 20000);
      for (const x of found.hits) console.log(`  on each other: "${x.a}" and "${x.b}", ${x.px} px`);
      for (const x of found.cuts) console.log(`  tile ${x}`);
      if (found.over > 1) console.log(`  the page runs over by ${found.over} px`);
    }
    await evalAsync(b, "window.SkiLayout.shrinkTexts().then(() => true)", 20000);
    // Crop to the panel (+ margin), grown to hold an open tooltip
    const rect = whole ? { x: 0, y: 0, width: w, height: h } : await evalAsync(b, `(() => { const r = document.querySelector(${JSON.stringify(crop ? `.h-panel [class*="sr-${crop}_"]` : ".h-panel")}).getBoundingClientRect();
      const t = document.querySelector('.h-tip'); const tr = t ? t.getBoundingClientRect() : null;
      const left = Math.min(r.left, tr ? tr.left : r.left), right = Math.max(r.right, tr ? tr.right : r.right);
      const top = Math.min(r.top, tr ? tr.top : r.top), bottom = Math.max(r.bottom, tr ? tr.bottom : r.bottom);
      return { x: Math.max(0, left - 20), y: Math.max(0, top - 20), width: Math.min(innerWidth, right + 20) - Math.max(0, left - 20), height: Math.min(innerHeight, bottom + 20) - Math.max(0, top - 20) }; })()`, 10000);
    // a capture beyond the viewport makes the panel higher for a moment, which takes a list back to its top
    const scrolled = await evalAsync(b, `((document.querySelector('.h-panel .h-pscroll-content') || {}).scrollTop || 0) > 0`, 10000);
    const shot = await b.send("Page.captureScreenshot", { format: "png", clip: Object.assign({ scale: 1 }, rect), captureBeyondViewport: !hover && !hoverSel && hoverPlot === undefined && !scrolled && !scrollIn });   // a pointer shot stays in the viewport. Growing it re-lays the page under the pointer, and the bucket hover drops
    const out = path.join(dir, file + ".png");
    fs.writeFileSync(out, Buffer.from(shot.data, "base64"));
    if (list === LEGEND) {
      const { panel, legend, toolbar } = await evalAsync(b, LEGEND_BOXES, 10000);
      const ok = p0.scenario.endsWith("object selected") ? panel === null && legend === null
        : !!panel && !!legend && legend[0] >= panel[2] && legend[1] === panel[1] && legend[3] <= toolbar && Math.abs((legend[2] - legend[0]) - (panel[2] - panel[0])) <= 0.5;
      console.log(`legend ${ok ? "ok" : "FAIL"} ${file}: panel ${JSON.stringify(panel)} legend ${JSON.stringify(legend)} toolbar ${toolbar} (rem)`);
      if (!ok) process.exitCode = 1;
    }
    if (process.argv.includes("--measure")) {
      const probe = fs.readFileSync(path.join(__dirname, "ui-audit-measure.js"), "utf8").replace(/^\/\*[\s\S]*?\*\/\s*/, "");
      fs.writeFileSync(path.join(dir, file + ".json"), JSON.stringify(await evalAsync(b, probe, 20000), null, 1));
    }
    console.log(`shot ${out} (${w}x${h}) ${m}`);
  }
}

/** One unit's result appended to the size's merged result. Units arrive in report order (scenario, then text scale), as one run() makes them. */
function mergeInto(r, u) {
  r.remPx = u.remPx;
  for (const k of ["cases", "fails", "pagers", "buildings", "liftsTile", "band", "liftTool", "tabShape", "edges", "maps", "discs", "areaNames"]) r[k].push(...(u[k] || []));
  for (const [k, v] of Object.entries(u.clipped)) if (!r.clipped[k]) r.clipped[k] = v;   // first sighting wins, as in one page
  for (const [fs, x] of Object.entries(u.fullest)) if (!r.fullest[fs] || x.full > r.fullest[fs].full) r.fullest[fs] = x;
  r.maxOverRem = r.cases.reduce((m, c) => Math.max(m, c.overRem || 0), 0);
  r.minSlackRem = r.cases.reduce((m, c) => Math.min(m, c.slackRem == null ? m : c.slackRem), 1e9);
  for (const k of ["ms", "settles", "frames", "capped"]) r.timing[k] += u.timing[k];
  if (u.timing.capped) r.timing.cappedWhere.push(`${u.timing.where}: ${u.timing.capped} settle(s), last change ${u.timing.lastCapped}`);
  r.seasonPages += u.seasonPages || 0;
  r.tips.n += u.tips.n; r.tips.keys += u.tips.keys; r.tips.keyRows = Math.max(r.tips.keyRows, u.tips.keyRows);
  for (const n of u.tips.scenarios) if (!r.tips.scenarios.includes(n)) r.tips.scenarios.push(n);
}
const emptyResult = () => ({ remPx: 0, seasonPages: 0, cases: [], fails: [], pagers: [], edges: [], maps: [], discs: [], buildings: [], liftsTile: [], band: [], liftTool: [], tabShape: [], areaNames: [], clipped: {}, fullest: {},
  maxOverRem: 0, minSlackRem: 1e9, timing: { ms: 0, settles: 0, frames: 0, capped: 0, cappedWhere: [] }, tips: { n: 0, keys: 0, keyRows: 0, scenarios: [] } });

/**
 * The check, sharded (2026-11-09). A unit is one size x scenario x text scale, of the check (checkOne) or of the tooltip pass (tipPass);
 * `units` lists them in the serial run's order: every check unit, then every tooltip unit. Each worker is its own headless browser (its
 * own renderer process, so the pages run in parallel). A worker keeps its page between units of one size, so most units start from the
 * state the unit before left, as in the serial run. A page that starts mid-list gets that state from SkiLayout.prime first. The first
 * unit of each size runs on a fresh page, as it did. The results merge in that order, so the report reads as the serial run's.
 */
async function runSharded(browsers, base, sizes, units, opts) {
  const results = new Map(sizes.map(([, h]) => [h, emptyResult()]));
  const unitsBySize = new Map(sizes.map(([w, h]) => [h, units.map((x, idx) => Object.assign({ w, h, idx }, x))]));
  const done = new Map(sizes.map(([, h]) => [h, []]));
  const queue = new Map(sizes.map(([, h]) => [h, unitsBySize.get(h).slice()]));
  const prev = (u) => { const all = unitsBySize.get(u.h); return u.idx > 0 ? all[u.idx - 1] : null; };
  async function worker(b, k) {
    let size = null, last = null;
    // Spread the workers over the sizes first, then let each one stay on its size and help where the most work is left.
    let pick = sizes[k % sizes.length][1];
    for (;;) {
      if (!queue.get(pick) || queue.get(pick).length === 0) {
        pick = null;
        for (const [, h] of sizes) if (queue.get(h).length > 0 && (pick === null || queue.get(h).length > queue.get(pick).length)) pick = h;
        if (pick === null) return;
      }
      const u = queue.get(pick).shift();
      if (size !== u.h) { await open(b, base, u.w, u.h); size = u.h; last = null; }
      try {
        const p = prev(u);
        if (p && last !== p) await evalAsync(b, `window.SkiLayout.prime(${JSON.stringify(p.name)}, ${p.fs})`, 120000);
        else if (!p && last !== null) { await open(b, base, u.w, u.h); }   // the size's first unit: a fresh page, as in the serial run
        const o = u.kind === "tip"
          ? { scenarios: [], units: opts.units, tipScenarios: [u.name], tipScales: [u.fs] }
          : u.kind === "edge" ? { scenarios: [], edges: [u.name], scales: [u.fs] }
            : u.kind === "map" ? { scenarios: [], maps: [u.name], scales: [u.fs] }
              : { scenarios: [u.name], scales: [u.fs] };
        const r = await evalAsync(b, `window.SkiLayout.run(${JSON.stringify(Object.assign(o, { keepScale: true, fixedSettle: opts.fixedSettle }))})`, 600000);
        r.timing.where = `${u.kind === "tip" ? "tooltip pass" : u.kind === "edge" ? "price edges" : u.kind === "map" ? "trail map" : "check"} [${u.name}] fs ${u.fs}`;
        done.get(u.h)[u.idx] = r;
        last = u;
      } catch (e) {
        const r = emptyResult();
        r.fails.push({ scenario: u.name, fs: u.fs, what: (u.kind === "tip" ? "tooltip pass exception: " : u.kind === "edge" ? "price edges exception: " : "exception: ") + (e && e.message || e) });
        done.get(u.h)[u.idx] = r;
        await open(b, base, u.w, u.h); last = null;
      }
      if (opts.progress) opts.progress();
    }
  }
  await Promise.all(browsers.map((b, k) => worker(b, k)));
  for (const [, h] of sizes) for (const u of done.get(h)) mergeInto(results.get(h), u);
  return results;
}

/**
 * r11 map-fit (lessons become gates): the trail map pass's own fault fixtures. Each one rebuilds a slot 5 defect in the page (harness/layout-check.js
 * MAP_FAULTS) and mapPass must FAIL with the named message at 1080. A pass that lets a fault through is blind (it passed G2 and G3 in slot 5).
 * Runs at the end of every full run and alone with --map-fixtures. Returns the number of fixtures that did not fail as expected.
 */
const MAP_FIXTURES = [
  { fault: "stackEm", scenario: "Trail map open, panorama, Ash Flat (runs, lifts, problems)", fs: 1, re: /inline height ".*" has an em unit/, why: "G2: the stack's height in em" },
  { fault: "stackTall", scenario: "Trail map open, panorama, Ash Flat (runs, lifts, problems)", fs: 1, re: /the stack ends \d+ px under its lowest content/, why: "G2: the panel ends rows under Save as picture" },
  { fault: "picCentered", scenario: "Trail map open, Ash Flat (runs, lifts, problems)", fs: 1.5, re: /the view chips start \d+ px under the stack's top/, why: "G3: the picture column centers (strip above the chips)" },
  { fault: "picBand", scenario: "Trail map open, Ash Flat (runs, lifts, problems)", fs: 1.5, re: /an empty band of \d+ px under the picture|the stack ends \d+ px under its lowest content/, why: "G3: an empty band under the picture" },
  { fault: "labelPast", scenario: "Trail map open, Ash Flat (runs, lifts, problems)", fs: 1, re: /is cut at the picture's edge/, why: "a Plan label cut at the picture's right edge" },
  { fault: "labelOnPark", scenario: "Trail map open, Ash Flat (runs, lifts, problems), terrain parks", fs: 1, re: /covers a terrain park badge/, why: "critique v1 M5: a trail's name over the park badge (the 2026-12-06 crop)" },
  { fault: "topOverButtons", scenario: "Trail map open, Ash Flat (runs, lifts, problems)", fs: 1.5, re: /top-left buttons: the panel's top is/, why: "slot 7: the panel's top over the game's top-left buttons" },
  { fault: "discOval", scenario: "Trail map open, crowded summit, Ash Flat (runs, lifts, problems)", fs: 1.5, re: /disc mapDiscSwatch ".*" is not round/, why: "slot 9 FAIL 3 / slot 10 FAIL 2: a key row disc whose width follows its digit (an oval)" },
  { fault: "discOnDisc", scenario: "Trail map open, parallel trails, Ash Flat (runs, lifts, problems)", fs: 1.5, re: /disc ".*" covers disc ".*"/, why: "r17 / slot 11: Plan discs 2 and 4 drawn over each other at text scale 1.5" },
  { fault: "nameOverDisc", scenario: "Trail map open, parallel trails, Ash Flat (runs, lifts, problems)", fs: 1.5, re: /the name ".*" covers disc ".*" \(painted after it\)/, why: "r17 / slot 11: disc 6 drawn under a later name" },
  { fault: "noteInFlow", scenario: "Trail map open, picture saved, Ash Flat (runs, lifts, problems)", fs: 1.5, re: /the Save as picture note (changes the panel|.*is not a plate inside the picture)/, why: "slot 6: the note in the stack's flow moves the panel" },
];
async function runMapFixtures(b, base, w, h) {
  let bad = 0;
  for (const x of MAP_FIXTURES) {
    await open(b, base, w, h);
    const r = await evalAsync(b, `window.SkiLayout.run(${JSON.stringify({ scenarios: [], maps: [x.scenario], scales: [x.fs], mapFault: x.fault })})`, 120000);
    const hit = r.fails.find((f) => x.re.test(f.what));
    console.log(`  map fixture [${x.fault}] fs ${x.fs} (${x.why}): ${hit ? "FAILS as it must: " + hit.what.slice(0, 110) : "PASSED the fault: the gate is blind"}`);
    if (!hit) { bad++; console.log("    fails seen: " + JSON.stringify(r.fails.map((f) => f.what.slice(0, 400)))); }
  }
  await open(b, base, w, h);
  return bad;
}

/**
 * The cards beside the game's selected-info panel (harness/layout-check.js cardPass), at text scale 1, 1.25 and 1.5. Then the fault: the
 * card at the stylesheet's place must fail behind the family list. Runs at the end of every full run and alone with --cards-only. Returns the
 * number of failures.
 */
async function runCardPass(b, base, sizes) {
  let bad = 0;
  const pass = (o) => evalAsync(b, `window.SkiLayout.cardPass(${JSON.stringify(Object.assign({ playerNames: [...PLAYER_NAMES] }, o))})`, 300000);
  for (const [w, h] of sizes) {
    await open(b, base, w, h);
    const r = await pass({ scales: [1, 1.25, 1.5] });
    console.log(`  side cards ${w}x${h}: ${r.cases} case(s), ${r.fails.length} failure(s)`);
    for (const f of r.fails) console.log(`  FAIL ${f.scenario} fs ${f.fs}: ${f.what}`);
    if (process.argv.includes("--verbose")) for (const x of r.places) console.log(`    ${x}`);
    if (r.cases === 0) { bad++; console.log("  FAIL side cards: nothing checked"); }
    bad += r.fails.length;
  }
  await open(b, base, sizes[0][0], sizes[0][1]);
  const blind = !(await pass({ scales: [1], fault: true })).fails.some((f) => /covers the game's/.test(f.what));
  console.log(`  side card fixture (the card at a fixed place): ${blind ? "PASSED the fault: the gate is blind" : "FAILS as it must"}`);
  await open(b, base, sizes[0][0], sizes[0][1]);
  return bad + (blind ? 1 : 0);
}

/** r16: the disc classes the map pass must measure at text scale 1 and 1.5 on every size (harness/layout-check.js DISC_CLASSES). */
const DISC_CLASSES_SEEN = ["mapDiscSwatch", "mapLabelDisc", "bandShape"];

/** --name=value */
const arg = (name) => { const a = process.argv.find((x) => x.startsWith(`--${name}=`)); return a ? a.slice(name.length + 3) : undefined; };

// The check runs these at the game's top text scale too: every view, and the two docks with a long name beside a check box.
const LARGE_CHECK = ["Ash Flat (runs, lifts, problems)", "Ash Flat (runs, lifts, problems), passes sold out", "r25 dock: trail", "r25 dock: cat track"];

async function main() {
  const shotsArg = arg("shots");
  if (!fs.existsSync(path.join(ROOT, "build", "SkiResortMod.mjs"))) throw new Error("build/SkiResortMod.mjs missing: run npm run build first");
  await takeLock(process.argv.includes("--no-wait"));
  const t0 = Date.now();   // after the lock wait
  const quick = process.argv.includes("--quick");
  const height = arg("height") || (quick ? "1080" : undefined);
  const sizes = SIZES.filter(([, hh]) => !height || String(hh) === height);
  if (sizes.length === 0) throw new Error(`test-hub-layout: no size with height ${height} (${SIZES.map(([, hh]) => hh).join(", ")})`);
  const filter = arg("scenario");
  const auto = shotsArg || arg("workers") ? { n: Math.max(1, Number(arg("workers") || 1)), why: "" } : defaultWorkers();
  const nWorkers = auto.n;
  if (auto.why) console.log(`test-hub-layout: ${auto.why}`);
  const server = await startServer();
  const browsers = [];
  const cleanup = () => { for (const b of browsers) b.close(); server.child.kill(); };
  process.on("SIGINT", () => { cleanup(); process.exit(130); });
  const base = `http://127.0.0.1:${server.port}/harness/`;
  try {
    browsers.push(await startBrowser());
    const b = browsers[0];
    // r33: its own line, so the long list chain below stays as it was (a sibling round adds its list there)
    if (shotsArg && process.argv.includes("--list=largest")) {
      await open(b, base, 1920, 1080);
      const docks = await evalAsync(b, "Object.keys(window.SkiScenarios).filter((n) => /^r25 dock/.test(n))", 10000);
      const list = LARGEST.concat(...LARGEST_SIZES.map(([h, fs]) => docks.flatMap((n, i) => ["", "-more"].map((more) =>
        [`${30 + i}-${n.replace(/^r25 /, "").replace(/[^a-z0-9]+/gi, "-")}${more}-${h}-${Math.round(fs * 100)}`, h, { scenario: n, view: 8, fs, dockMore: more ? 1 : "" }]))));
      await shots(b, base, path.resolve(shotsArg), arg("only") ? list.filter(([f]) => new RegExp(arg("only")).test(f)) : list);
      return 0;
    }
    if (shotsArg && process.argv.includes("--list=r214")) { await shots(b, base, path.resolve(shotsArg), R214); return 0; }
    if (shotsArg && process.argv.includes("--list=areas")) { await shots(b, base, path.resolve(shotsArg), AREAS); return 0; }
    if (shotsArg && process.argv.includes("--list=r219")) { await shots(b, base, path.resolve(shotsArg), R219); return 0; }
    if (shotsArg && process.argv.includes("--list=joins")) { await shots(b, base, path.resolve(shotsArg), JOINS); return 0; }
    if (shotsArg && process.argv.includes("--list=r201")) { await shots(b, arg("base") || base, path.resolve(shotsArg), R201); return 0; }
    if (shotsArg && process.argv.includes("--list=r34")) { await shots(b, base, path.resolve(shotsArg), R34); return 0; }
    if (shotsArg && process.argv.includes("--list=r36")) { await shots(b, base, path.resolve(shotsArg), R36); return 0; }
    if (shotsArg && process.argv.includes("--list=r37")) { await shots(b, base, path.resolve(shotsArg), R37); return 0; }
    if (shotsArg && process.argv.includes("--list=legend")) { await shots(b, base, path.resolve(shotsArg), LEGEND); return process.exitCode || 0; }
    if (shotsArg && process.argv.includes("--list=regrade")) { await shots(b, base, path.resolve(shotsArg), REGRADE_SHOTS); return await regradeClicks(b, base); }
    if (shotsArg && process.argv.includes("--list=r304")) { await shots(b, base, path.resolve(shotsArg), R304); return 0; }
    if (shotsArg && process.argv.includes("--list=joy")) { await shots(b, base, path.resolve(shotsArg), JOY); return 0; }
    if (shotsArg && process.argv.includes("--list=r375")) { await shots(b, base, path.resolve(shotsArg), R375); return 0; }
    if (shotsArg && process.argv.includes("--list=guide")) { await shots(b, base, path.resolve(shotsArg), GUIDE); return 0; }
    if (shotsArg && process.argv.includes("--list=cannon")) { await shots(b, base, path.resolve(shotsArg), CANNON); return 0; }
    if (shotsArg && process.argv.includes("--list=morning")) { await shots(b, base, path.resolve(shotsArg), MORNING); return 0; }
    if (shotsArg && process.argv.includes("--list=load")) { await shots(b, base, path.resolve(shotsArg), LOAD); return 0; }
    if (shotsArg && process.argv.includes("--list=r369")) { await shots(b, base, path.resolve(shotsArg), R369); return 0; }
    if (shotsArg && process.argv.includes("--list=r362")) { await shots(b, base, path.resolve(shotsArg), R362); return 0; }
    if (shotsArg && process.argv.includes("--list=r396")) { await shots(b, base, path.resolve(shotsArg), R396); return 0; }
    if (shotsArg && process.argv.includes("--list=r410")) { await shots(b, base, path.resolve(shotsArg), R410); return 0; }
    if (shotsArg && process.argv.includes("--list=r401")) { await shots(b, base, path.resolve(shotsArg), R401); return 0; }
    if (shotsArg && process.argv.includes("--list=r393")) { await shots(b, base, path.resolve(shotsArg), R393); return 0; }
    if (shotsArg && process.argv.includes("--list=r392")) { await shots(b, base, path.resolve(shotsArg), R392); return 0; }
    if (shotsArg && process.argv.includes("--list=r391")) { await shots(b, base, path.resolve(shotsArg), R391); return 0; }
    if (shotsArg && process.argv.includes("--list=r381")) { await shots(b, base, path.resolve(shotsArg), R381); return 0; }
    if (shotsArg && process.argv.includes("--list=r494")) { await shots(b, base, path.resolve(shotsArg), R494.filter(([n]) => !arg("only") || new RegExp(arg("only")).test(n))); return 0; }
    if (shotsArg && process.argv.includes("--list=r487")) { await shots(b, base, path.resolve(shotsArg), R487.filter(([n]) => !arg("only") || new RegExp(arg("only")).test(n))); return 0; }
    if (shotsArg && process.argv.includes("--list=r485")) { await shots(b, base, path.resolve(shotsArg), R485); return 0; }
    if (shotsArg && process.argv.includes("--list=r421")) { await shots(b, base, path.resolve(shotsArg), R421); return 0; }
    if (shotsArg && process.argv.includes("--list=r359")) { await shots(b, base, path.resolve(shotsArg), R359); return 0; }
    if (shotsArg && process.argv.includes("--list=r330")) { await shots(b, base, path.resolve(shotsArg), R330); return 0; }
    if (shotsArg && process.argv.includes("--list=r277")) { await shots(b, base, path.resolve(shotsArg), R277); return 0; }
    if (shotsArg && process.argv.includes("--list=r65")) { await shots(b, base, path.resolve(shotsArg), R65); return 0; }
    if (shotsArg && process.argv.includes("--list=r103")) { await shots(b, base, path.resolve(shotsArg), R103); return 0; }
    if (shotsArg && process.argv.includes("--list=r114")) { await shots(b, base, path.resolve(shotsArg), R114); return 0; }
    if (shotsArg && process.argv.includes("--list=r111")) { await shots(b, base, path.resolve(shotsArg), R111); return 0; }
    if (shotsArg && process.argv.includes("--list=r47")) { await shots(b, base, path.resolve(shotsArg), R47); return 0; }
    if (shotsArg && process.argv.includes("--list=r33")) { await shots(b, base, path.resolve(shotsArg), R33); return 0; }
    if (shotsArg) {
      await shots(b, base, path.resolve(shotsArg),
        process.argv.includes("--list=r390") ? R390 : process.argv.includes("--list=r386") ? R386 : process.argv.includes("--list=r370") ? R370 : process.argv.includes("--list=r210") ? R210 : process.argv.includes("--list=r163") ? R163 : process.argv.includes("--list=r160") ? R160 : process.argv.includes("--list=r151") ? R151 : process.argv.includes("--list=r146") ? R146 : process.argv.includes("--list=r143") ? R143 : process.argv.includes("--list=r141") ? R141 : process.argv.includes("--list=r133") ? R133 : process.argv.includes("--list=r126") ? R126 : process.argv.includes("--list=r122") ? R122 : process.argv.includes("--list=r32") ? R32 : process.argv.includes("--list=r31") ? R31 : process.argv.includes("--list=r30") ? R30 : process.argv.includes("--list=r29") ? R29 : process.argv.includes("--list=r27tips") ? R27TIPS : process.argv.includes("--list=r28families") ? R28FAMILIES : process.argv.includes("--list=r26hubtext") ? R26HUBTEXT : process.argv.includes("--list=r25dock") ? R25DOCK : process.argv.includes("--list=r23hub") ? R23HUB : process.argv.includes("--list=r15hz") ? R15HZ : process.argv.includes("--list=t354c") ? T354C : process.argv.includes("--list=t355c") ? T355C : process.argv.includes("--list=t352f") ? T352F : process.argv.includes("--list=r15b7") ? R15B7 : process.argv.includes("--list=r14") ? R14 : process.argv.includes("--list=r17") ? R17 : process.argv.includes("--list=r12s7") ? R12S7 : process.argv.includes("--list=t355a") ? T355A : process.argv.includes("--list=t353c") ? T353C : process.argv.includes("--list=s3map") ? S3MAP : process.argv.includes("--list=export") ? EXPORT : process.argv.includes("--list=seats") ? SEATS : process.argv.includes("--list=pano") ? PANO : process.argv.includes("--list=hubfix") ? HUBFIX : process.argv.includes("--list=hublife") ? HUBLIFE : process.argv.includes("--list=hubui2") ? HUBUI2 : process.argv.includes("--list=hubui") ? HUBUI : process.argv.includes("--list=t337map") ? T337MAP : process.argv.includes("--list=t328map") ? T328MAP : process.argv.includes("--list=wave4map") ? WAVE4MAP : process.argv.includes("--list=t6map") ? T6MAP : process.argv.includes("--list=l3") ? L3 : process.argv.includes("--list=r3price") ? R3PRICE : process.argv.includes("--list=r3sliders-before") ? R3SLIDERS_BEFORE : process.argv.includes("--list=r3sliders") ? R3SLIDERS : process.argv.includes("--list=r3ui") ? R3UI : process.argv.includes("--list=r2fix") ? R2FIX : process.argv.includes("--list=r2tourism") ? R2TOURISM : process.argv.includes("--list=r2hub") ? R2HUB : process.argv.includes("--list=r2views") ? R2VIEWS : process.argv.includes("--list=r2sf") ? R2SF : process.argv.includes("--list=uiaudit") ? UIAUDIT : process.argv.includes("--list=plantext") ? PLANTEXT : process.argv.includes("--list=r2b") ? R2B : process.argv.includes("--list=r1f") ? R1F : process.argv.includes("--list=polish") ? POLISH : process.argv.includes("--list=icons2") ? ICONS2 : process.argv.includes("--list=tiers") ? TIERS : process.argv.includes("--list=icons") ? ICONS : process.argv.includes("--list=tips") ? TIPS616 : process.argv.includes("--list=t142") ? T142 : process.argv.includes("--list=intuitive") ? INTUITIVE : process.argv.includes("--list=merge2") ? MERGE2 : process.argv.includes("--list=merge") ? MERGE : process.argv.includes("--before") ? BEFORE : SHOTS);
      return 0;
    }
    // --pager-trace traces the pager through the top row path (the top row opens the Today card) and its neighbors
    // (harness/layout-check.js pagerTrace): per action the pager row over time, the footer top, how long the view hid, the pager's own
    // counters, and whether the settled state stays still. Default sizes 1080 and 2160, text scale 1 and 1.25; --trace-out=<file> writes JSON.
    if (process.argv.includes("--pager-trace")) {
      const traceSizes = height ? sizes : SIZES.filter(([, hh]) => hh === 1080 || hh === 2160);
      const scales = arg("scales") ? String(arg("scales")).split(",").map(Number).filter((x) => x > 0) : [1, 1.25];
      const scen = arg("scenario") || "Ash Flat \\(runs, lifts, problems\\)$";
      const all = [];
      let bad = 0;
      for (const [w, h] of traceSizes) {
        await open(b, base, w, h);
        const names = await evalAsync(b, `Object.keys(window.SkiScenarios).filter((n) => new RegExp(${JSON.stringify(scen)}, "i").test(n))`, 10000);
        if (!names.length) throw new Error(`--pager-trace: --scenario=${scen} matches no scenario`);
        for (const fsv of scales) {
          await open(b, base, w, h);
          const r = await evalAsync(b, `window.SkiLayout.pagerTrace(${JSON.stringify({ scenario: names[0], fs: fsv })})`, 600000);
          all.push(r);
          console.log(`pager trace ${w}x${h} fs ${fsv} [${names[0]}]`);
          for (const x of r.trace) {
            const moves = x.steady !== "ok" || x.flips > 0;
            if (moves) bad++;
            console.log(`  ${moves ? "FAIL" : "    "} ${x.action.padEnd(32)} pager ${x.pager.padEnd(14)} footer ${String(x.footer).padEnd(9)} hid ${String(x.hiddenMs).padStart(4)} ms` +
              ` | passes ${x.passes} fresh ${x.fresh} repages ${x.repages} pages ${x.pagesSet} page ${x.pageSet} row +${x.rowShown}/-${x.rowHidden} flips ${x.flips}` +
              ` over ${x.maxOver} px | settled: ${x.steady}`);
          }
        }
      }
      if (arg("trace-out")) fs.writeFileSync(path.resolve(arg("trace-out")), JSON.stringify(all, null, 1));
      // the steady gate's fault fixture (layout-check.js pagerFixture): a view row that grows and shrinks on every poll must be caught
      await open(b, base, SIZES[0][0], SIZES[0][1]);
      const fx = await evalAsync(b, `window.SkiLayout.pagerFixture(${JSON.stringify({ scenario: "Ash Flat (runs, lifts, problems)", fs: 1 })})`, 120000);
      console.log(`  steady gate fixture (a row that grows on every poll): ${fx.blind ? "PASSED the fault: the gate is blind" : "FAILS as it must: " + JSON.stringify(fx.moved)}`);
      if (fx.blind) bad++;
      console.log(`test-hub-layout: pager trace ${bad === 0 ? "PASS" : "FAIL"} (${bad} action(s) that flip or move after they settle)`);
      return bad === 0 ? 0 : 1;
    }
    if (process.argv.includes("--map-fixtures")) {
      const bad = await runMapFixtures(b, base, SIZES[0][0], SIZES[0][1]);
      console.log(`test-hub-layout: map fixtures ${bad === 0 ? "PASS" : "FAIL"} (${MAP_FIXTURES.length - bad} of ${MAP_FIXTURES.length} fail as they must)`);
      return bad === 0 ? 0 : 1;
    }
    const fast = async (w) => { if (!process.argv.includes("--real-frames")) await w.send("Page.addScriptToEvaluateOnNewDocument", { source: FAST_FRAMES }); return w; };
    await fast(b);
    if (process.argv.includes("--cards-only")) {
      const bad = await runCardPass(b, base, sizes);
      console.log(`test-hub-layout: side cards ${bad === 0 ? "PASS" : "FAIL"} (${bad} failure(s))`);
      return bad === 0 ? 0 : 1;
    }
    const styleFails = styleFailures();
    console.log(`test-hub-layout: stylesheet: ${NOTE_CLASSES.length} note class(es) wrap, ${Object.keys(CUT_DECIDED).length} decided ellipsis class(es), ` +
      `${styleFails.length} failure(s)`);
    for (const f of styleFails) console.log(`  FAIL stylesheet: ${f}`);
    let failures = styleFails.length;
    // The scenario lists come from the page (harness/scenarios.js)
    await open(b, base, sizes[0][0], sizes[0][1]);
    const lists = await evalAsync(b, "({ check: window.SkiLayout.checkScenarios(), tip: window.SkiLayout.tipScenarios(), edge: window.SkiLayout.edgeScenarios(), map: window.SkiLayout.mapScenarios(), tipScales: window.SkiLayout.TIP_SCALES })", 10000);
    let names = lists.check, tipNames = lists.tip, edgeNames = lists.edge, mapNames = lists.map;
    // the small card while a tool runs (toolCardPass). --card-only: only this
    if (!filter && !process.argv.includes("--edges-only") && !process.argv.includes("--map-only")) {
      for (const [w, h] of sizes) {
        await open(b, base, w, h);
        const r = await evalAsync(b, "window.SkiLayout.toolCardPass({})", 300000);
        for (const f of r.fails) console.log(`  FAIL card ${w}x${h}: ${f}`);
        console.log(`test-hub-layout: card ${w}x${h}: ${r.done.length} state(s), ${r.fails.length} failure(s)`);
        failures += r.fails.length + (r.done.length ? 0 : 1);
        const o = await evalAsync(b, "window.SkiLayout.openCardPass({})", 120000);
        for (const f of o.fails) console.log(`  FAIL card ${w}x${h}: ${f}`);
        console.log(`test-hub-layout: open ${w}x${h}: ${o.done.join(", ")}: ${o.fails.length} failure(s)`);
        failures += o.fails.length + (o.done.length ? 0 : 1);
        const e = await evalAsync(b, "window.SkiLayout.editPass({})", 120000);
        for (const f of e.fails) console.log(`  FAIL card ${w}x${h}: ${f}`);
        console.log(`test-hub-layout: edit ${w}x${h}: ${e.done.join(", ")}: ${e.fails.length} failure(s)`);
        failures += e.fails.length + (e.done.length ? 0 : 1);
      }
      // the motion (the option "Animations in the hub"), in one size: it takes real time, 0.9 s per count
      await open(b, base, sizes[0][0], sizes[0][1]);
      const m = await evalAsync(b, "window.SkiLayout.motionPass()", 120000);
      for (const f of m.fails) console.log(`  FAIL motion: ${f}`);
      console.log(`test-hub-layout: motion: ${m.done.join("; ")}: ${m.fails.length} failure(s)`);
      failures += m.fails.length;
      if (process.argv.includes("--card-only")) return failures ? 1 : 0;
    }
    // --edges-only: only the T284 price edge pass (edgePass), for iteration on the Finances controls
    if (process.argv.includes("--edges-only")) { names = []; tipNames = []; mapNames = []; }
    // --map-only: only the wave-4 trail map case (mapPass)
    if (process.argv.includes("--map-only")) { names = []; tipNames = []; edgeNames = []; }
    if (filter) {
      const re = new RegExp(filter, "i");
      names = names.filter((n) => re.test(n));
      tipNames = tipNames.filter((n) => re.test(n));
      edgeNames = edgeNames.filter((n) => re.test(n));
      mapNames = mapNames.filter((n) => re.test(n));
      if (names.length + tipNames.length + edgeNames.length + mapNames.length === 0) throw new Error(`test-hub-layout: --scenario=${filter} matches no scenario`);
    }
    // --scales=1,1.25,1.5: the check's text scales (default 1 and 1.25). The tooltip pass keeps TIP_SCALES.
    const scales = arg("scales") ? String(arg("scales")).split(",").map(Number).filter((x) => x > 0) : [1, 1.25];
    const units = [...names.flatMap((name) => [...new Set([...scales, ...(LARGE_CHECK.includes(name) ? [1.5] : [])])].map((fs) => ({ kind: "check", name, fs }))),
      ...tipNames.flatMap((name) => lists.tipScales.map((fs) => ({ kind: "tip", name, fs }))),
      ...edgeNames.flatMap((name) => scales.map((fs) => ({ kind: "edge", name, fs }))),
      // r9/slot3-map: the trail map always runs at the game's top text scale 1.5 too (the 2026-12-05 slot: the panel ran off the screen there)
      ...mapNames.flatMap((name) => [...new Set([...scales, 1.5])].map((fs) => ({ kind: "map", name, fs })))];
    const nUnits = sizes.length * units.length;
    const workers = Math.min(nWorkers, nUnits);
    browsers.push(...await Promise.all(Array.from({ length: workers - 1 }, async () => fast(await startBrowser()))));
    console.log(`test-hub-layout: ${sizes.length} size(s) x (${names.length} scenario(s) x ${scales.length} text scale(s) + tooltip pass ${tipNames.length} x ` +
      `${lists.tipScales.length}) = ${nUnits} unit(s) on ${workers} worker(s)` + (filter ? ` (scenario filter /${filter}/i: a partial run)` : ""));
    let finished = 0, lastTick = Date.now();
    const progress = () => { finished++; if (process.stdout.isTTY && Date.now() - lastTick > 5000) { lastTick = Date.now(); process.stdout.write(`  ... ${finished} / ${nUnits} unit(s), ${Math.round((Date.now() - t0) / 1000)} s\r`); } };
    const results = await runSharded(browsers, base, sizes, units, { units: unitWords(), fixedSettle: process.argv.includes("--fixed-settle"), progress });
    let settles = 0, capped = 0;
    for (const [w, h] of sizes) {
      const r = results.get(h);
      settles += r.timing.settles; capped += r.timing.capped;
      const pagers = r.pagers.filter((p) => p.fs === 1).map((p) => `${p.scenario.split(" ")[0]} view ${p.view}: ${p.pager}`).join("; ");
      console.log(`test-hub-layout: ${w}x${h} (rem ${r.remPx} px): ${r.cases.length} case(s), ${r.fails.length} failure(s); max over ${r.maxOverRem} rem, ` +
        `min slack ${r.minSlackRem} rem`);
      console.log(`  pagers (text scale 1): ${pagers}`);
      for (const x of r.buildings.filter((x) => x.fs === 1)) console.log(`  buildings tab [${x.scenario}]: ${x.tiles} tiles in ${x.rows} row(s), chips "${x.caption.trim()}", cut labels: ${x.cut || "none"}`);
      for (const lt of r.liftsTile.filter((x) => x.fs === 1)) console.log(`  lifts tile [${lt.scenario}]: ${lt.text}`);
      for (const x of r.liftTool) console.log(`  lift generator [${x.scenario.split(" ")[0]} fs ${x.fs}]: ${x.present ? "present" : "MISSING"}, family row ${x.rowRem} rem`);
      // r36: the header's area name (layout-check.js checkOne): our own text (the Not linked entry) fits at text scale 1, else FAIL there
      const ownNames = r.areaNames.filter((x) => x.own);
      const ownText = [...new Set(ownNames.map((x) => `"${x.text}" fs ${x.fs} ${x.need} of ${x.budget} px${x.over > 1 ? " cut +" + x.over + " px" : ""}`))].join("; ");
      console.log(`  header area name: ${r.areaNames.length} measured, of ours: ${ownText || "none"}`);
      if (!filter && names.length > 0 && !ownNames.some((x) => x.fs === 1)) r.fails.push({ scenario: "header area name", fs: 1, what: "no area name of ours measured at text scale 1: the fit check is blind (the Not linked scenario is gone?)" });
      for (const x of r.tabShape) console.log(`  strip shape [${x.scenario.split(" ")[0]} fs ${x.fs}]: ${x.tabs.map((t) => `${t.tab} ${t.tiles}/${t.slots} tiles ${t.tileW} px (spread ${t.tileSpread}), strip ${t.stripH} px`).join("; ")}`);
      for (const bd of r.band.filter((x) => x.fs === 1)) console.log(`  band [${bd.scenario}]: ${bd.text.join(" | ")}`);
      const sc = r.cases.filter((c) => c.scrolls && c.fs === 1 && c.overPx > 1).map((c) => `${c.scenario.split(" ")[0]} view ${c.view} +${c.overRem} rem`);
      console.log(`  full lists that scroll (text scale 1, allowed: T131): ${sc.length ? Array.from(new Set(sc)).join("; ") : "none"}`);
      // Cut text fails unless the game shrinks that class to fit (the harness browser cannot) or it is a name the player chose (ellipsis + tooltip).
      const shrinks = shrinkClasses();
      const clipped = Object.values(r.clipped).filter((c) => !shrinks.has(c.cls) && !PLAYER_NAMES.has(c.cls) && !(NAME_LINES.has(c.cls) && c.playerName));
      for (const c of Object.values(r.clipped).filter((x) => NAME_LINES.has(x.cls) && x.playerName)) {
        console.log(`  cut name line (allowed, the name "${c.playerName}" is the player's): [${c.cls}] +${c.over}px "${c.text}" (${c.where})`);
      }
      console.log(`  cut text: ${clipped.length} real, ${Object.keys(r.clipped).length - clipped.length} allowed (shrink-to-fit classes, player names)`);
      for (const [fs, x] of Object.entries(r.fullest)) console.log(`  fullest footer line at text scale ${fs}: ${x.full} % "${x.text}"`);
      for (const c of clipped) r.fails.push({ scenario: c.where, what: `text cut [${c.cls}] ${c.kind} +${c.over}px: "${c.text}"` });
      console.log(`  tooltips (text scale ${[1, 1.25, 1.5].join(" / ")}, ${r.tips.scenarios.length} scenario(s)): ${r.tips.n} hovered, ${r.tips.keys} with an icon key ` +
        `(at most ${r.tips.keyRows} key row(s)); key rows inside the box and every number with its unit, else FAIL below`);
      const edgeStates = r.edges.filter((x) => x.fs === 1).map((x) => `${x.state}: ${x.sliders} slider(s), ${x.chips} chip(s), ${x.defaults} default button(s)`);
      console.log(`  price edges (T284, Finances / Income, text scale 1 and 1.25): ${r.edges.length} page state(s)${edgeStates.length ? " [fs 1: " + edgeStates.join("; ") + "]" : ""}`);
      if (r.edges.length === 0 && edgeNames.length > 0) r.fails.push({ scenario: "price edges", what: "no page with a price control: the pass checked nothing" });
      const mapLine = (x) => `${/European/.test(x.scenario) ? "EU" : "NA"} fs ${x.fs}: ${x.kids.length} box(es) ${x.kids.join(" + ")} = ${x.sum} px, Gameface snap ${x.snapped} in ${x.client} (over ${x.gfOver}), Chrome over ${x.chromeOver}, XS ${x.xsPx} px, M ${x.mPx} px, panel ${x.panelPx} px ${x.dbg}${x.slack != null ? `, slack ${x.slack} px` : ""}`;
      console.log(`  trail map (wave 4, a scroll track or a cut legend row fails): ${r.maps.length ? r.maps.map(mapLine).join("; ") : "not run"}`);
      if (r.maps.length === 0 && mapNames.length > 0) r.fails.push({ scenario: "trail map", what: "no map panel measured: the pass checked nothing" });
      // r16 (test slot 10 FAIL 2): the disc check (harness/layout-check.js DISC_CLASSES, Gameface model: min-width off) at every text scale
      const discLine = (c) => { const xs = r.discs.filter((x) => x.cls === c); if (!xs.length) return `${c} none`; const as = xs.filter((x) => x.txt.length <= 1).map((x) => x.w / x.h); return `${c} ${xs.length} (one-char aspect ${as.length ? Math.min(...as).toFixed(3) + "-" + Math.max(...as).toFixed(3) : "n/a"}, fs ${[...new Set(xs.map((x) => x.fs))].join("/")})`; };
      if (mapNames.length > 0) {
        console.log(`  discs (r16, aspect 0.95-1.05, Gameface model): ${DISC_CLASSES_SEEN.map(discLine).join("; ")}`);
        for (const c of DISC_CLASSES_SEEN) for (const fsv of [1, 1.5]) if (!filter && !r.discs.some((x) => x.cls === c && x.fs === fsv)) r.fails.push({ scenario: "discs", fs: fsv, what: `no ${c} measured at text scale ${fsv}: the disc check is blind there` });
      }
      // the season page has no tile: checkOne fails a scenario with a report whose page did not open; no page at all = the check is blind
      console.log(`  season page: opened and checked ${r.seasonPages} time(s)`);
      if (!filter && names.length > 0 && r.seasonPages === 0) r.fails.push({ scenario: "season page", what: "no scenario opened the season page: the check is blind" });
      if (r.tips.n === 0 && tipNames.length > 0) r.fails.push({ scenario: "tooltip pass", what: "no tooltip opened: the pass checked nothing" });
      for (const f of r.fails) console.log(`  FAIL ${f.scenario || ""} fs ${f.fs || ""}: ${f.what}` + (f.overRem !== undefined ? ` (over ${f.overRem} rem, slack ${f.slackRem} rem)` : ""));
      if (process.argv.includes("--verbose")) for (const c of r.cases) console.log(`    ${c.scenario.slice(0, 22)} fs ${c.fs} view ${c.view} ${c.state}: over ${c.overRem} slack ${c.slackRem} header ${c.headerRem}`);
      failures += r.fails.length;
    }
    console.log(`test-hub-layout: ${nUnits} unit(s) on ${workers} worker(s) in ${Math.round((Date.now() - t0) / 1000)} s; ${settles} settle(s)` +
      (capped ? `, ${capped} never went quiet (capped at 60 frames: the hub pager kept changing the page)` : ""));
    // A settle that never went quiet is the hub's pager changing the page on and on (seen 2026-11-09: a divider row toggling every two
    // frames in the tooltip pass, mostly at text scale 1.5). It is measured as the old fixed waits measured it (at whatever state the page
    // was in), so it is reported, not failed. --verbose names the units.
    const where = sizes.flatMap(([, h]) => results.get(h).timing.cappedWhere.map((x) => `${h}: ${x}`));
    if (where.length) console.log(`  never quiet in ${where.length} unit(s)` + (process.argv.includes("--verbose") ? ":" : " (--verbose names them)"));
    if (process.argv.includes("--verbose")) for (const x of where) console.log(`    ${x}`);
    if (!filter && !process.argv.includes("--edges-only") && mapNames.length > 0 && !process.argv.includes("--no-fixtures")) {
      const bad = await runMapFixtures(b, base, SIZES[0][0], SIZES[0][1]);
      console.log(`test-hub-layout: map fixtures ${bad === 0 ? "PASS" : "FAIL"} (${MAP_FIXTURES.length - bad} of ${MAP_FIXTURES.length} fail as they must)`);
      failures += bad;
    }
    if (!filter && !process.argv.includes("--edges-only") && !process.argv.includes("--map-only")) failures += await runCardPass(b, base, sizes);
    console.log(`test-hub-layout: ${failures === 0 ? "PASS" : "FAIL"} (${failures} failure(s))`);
    return failures === 0 ? 0 : 1;
  } finally {
    cleanup();
  }
}

main().then((code) => setTimeout(() => process.exit(code), 600), (e) => { console.error(e && e.exitCode ? e.message : String(e && e.stack || e)); setTimeout(() => process.exit(e && e.exitCode || 2), 600); });
