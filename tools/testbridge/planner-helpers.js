// T327: the Resort Planner's Build / fee / Undo steps by data (T7 sheet steps 6-8, WAVE5-MERGE finding 8). Load after helpers.js
// (load-save.ps1 injects it after every load). Needs a loaded city, the code mod 1.1 T7 (spine trails) and, for __plScan, Options >
// Diagnostics > Measurement diagnostics ON (the dev trigger skiResortDev.quickRuns refuses otherwise; build and undo use the hub's own
// quickRunsSet trigger and need no diagnostics).
//
// What each helper proves, all from the city's money (PlayerMoney, the bridge `money` op) and the tool's own binding (skiResort.quickRuns),
// never from a screenshot:
//   __plState()                  the tool's binding, reduced to what a sheet reads.
//   __plScan(region, timeoutS)   opens the tool (hub toggle) and scans `region` (ft5-r1..ft5-r4 or "x,z x,z x,z ..." corners), waits for
//                                phase "Preview". Replies the state (fee = what the build will charge, runs, tracks).
//   __plBuild(timeoutS)          Build from the preview: pauses the sim (money moves only by the build), reads money, sends build, waits
//                                until the build ends (buildTotal 0, batchRuns > 0), reads money again, counts SkiTrail entities before and
//                                after. Replies {fee, charged, feeMatches, trailsBefore, trailsAfter, trailsMade, batchRuns, notice}.
//   __plUndo(timeoutS)           the hub's Undo: money before, send undo, wait for batchRuns 0, money after, trail count. Replies {refund,
//                                expectedRefund (the last build's charge), refundMatches, trailsBefore, trailsAfter}.
//   __plProve(region)            scan, build, undo in one call; `ok` is true when the charge equals the preview fee, the refund equals
//                                the charge, the new trails exist after the build and are gone after the undo.
// All helpers restore the sim speed they found. The city must not have unlimited money (the helpers refuse: money would read as constant).
// Felled trees do not come back on Undo (T7 report, call 4): not part of the proof.
window.__plSleep = (ms) => new Promise(r => setTimeout(r, ms));
window.__plRaw = async () => { const v = await __dbinding("skiResort", "quickRuns"); if (v === undefined) throw new Error("quickRuns binding did not answer in 2 s (no city, or the mod is not loaded)"); return typeof v === "string" ? JSON.parse(v) : v; };
window.__plState = async () => {
  const s = await __plRaw();
  return { available: s.available, active: s.active, reason: s.reason, phase: s.phase, regionState: s.regionState, corners: s.corners,
    runs: s.runs, enabled: s.enabled, tracks: s.tracks, fee: s.fee, status: s.status, warnings: s.warnings, notice: s.notice,
    buildDone: s.buildDone, buildTotal: s.buildTotal, batchRuns: s.batchRuns };
};
window.__plMoney = async () => { const m = JSON.parse(await __cmd({ op: "money" })); if (m.unlimited) throw new Error("the city has unlimited money: turn it off (money op, unlimited false) before the fee proof"); return m.money; };
window.__plTrails = async () => JSON.parse(await __cmd({ op: "dump", all: ["SkiResortMod.Systems.SkiTrail"], none: ["Game.Common.Deleted", "Game.Tools.Temp"], limit: 1 })).count;
window.__plWait = async (pred, timeoutS, what) => {
  const t0 = Date.now(); let s;
  while (Date.now() - t0 < timeoutS * 1000) { s = await __plState(); if (pred(s)) return s; await __plSleep(250); }
  throw new Error("timeout (" + timeoutS + " s) waiting for " + what + ": " + JSON.stringify(s));
};
window.__plOpen = async () => {
  let s = await __plState();
  if (!s.available) throw new Error("the Resort Planner cannot open: " + s.reason);
  if (!s.active) { engine.trigger("skiResort.quickRunsToggle"); s = await __plWait(x => x.active, 10, "the tool to open"); }
  return s;
};
window.__plScan = async (region, timeoutS = 180) => {
  await __plOpen();
  engine.trigger("skiResortDev.quickRuns", "scan " + region);
  const s = await __plWait(x => x.phase === "Preview" && x.runs + x.tracks > 0, timeoutS, "the scan preview (is Measurement diagnostics on?)");
  return s;
};
window.__plKeepSpeed = async (fn) => {
  const before = JSON.parse(await __cmd({ op: "sim" })).speed;
  await __cmd({ op: "sim", speed: 0 });
  try { return await fn(); } finally { if (before > 0) await __cmd({ op: "sim", speed: before }); }
};
window.__plBuild = async (timeoutS = 180) => __plKeepSpeed(async () => {
  const pre = await __plWait(x => x.phase === "Preview" && x.fee > 0, 10, "a preview with a fee (call __plScan first)");
  const money0 = await __plMoney(), trails0 = await __plTrails();
  engine.trigger("skiResort.quickRunsSet", "build", 1);
  const t0 = Date.now(); let s, started = false;
  while (Date.now() - t0 < timeoutS * 1000) {
    s = await __plState();
    if (s.buildTotal > 0 || s.phase !== "Preview") started = true;
    if (started && s.buildTotal === 0 && s.phase !== "Emitted" && s.phase !== "Retry" && s.phase !== "Applying") break;
    await __plSleep(250);
  }
  await __plSleep(500);   // the frame after the last chunk: PlayerMoney and the entities settle
  s = await __plState();
  const money1 = await __plMoney(), trails1 = await __plTrails();
  const r = { fee: pre.fee, charged: money0 - money1, feeMatches: money0 - money1 === pre.fee, trailsBefore: trails0, trailsAfter: trails1,
    trailsMade: trails1 - trails0, batchRuns: s.batchRuns, phase: s.phase, notice: s.notice, money0, money1, started };
  window.__plLast = r; return r;
});
window.__plUndo = async (timeoutS = 120) => __plKeepSpeed(async () => {
  const last = window.__plLast || {};
  const money0 = await __plMoney(), trails0 = await __plTrails();
  engine.trigger("skiResort.quickRunsSet", "undo", 0);
  const s = await __plWait(x => x.batchRuns === 0, timeoutS, "the batch to be undone (batchRuns 0)");
  await __plSleep(500);
  const money1 = await __plMoney(), trails1 = await __plTrails();
  const r = { refund: money1 - money0, expectedRefund: last.charged, refundMatches: last.charged !== undefined && money1 - money0 === last.charged,
    trailsBefore: trails0, trailsAfter: trails1, trailsGone: trails0 - trails1, batchRuns: s.batchRuns, notice: s.notice, money0, money1 };
  window.__plLastUndo = r; return r;
});
window.__plProve = async (region, timeoutS = 180) => {
  const scan = await __plScan(region, timeoutS);
  const b = await __plBuild(timeoutS);
  const u = await __plUndo(timeoutS);
  const ok = b.started && b.feeMatches && b.trailsMade > 0 && u.refundMatches && u.trailsAfter === b.trailsBefore;
  return { ok, scan: { fee: scan.fee, runs: scan.runs, tracks: scan.tracks }, build: b, undo: u };
};
