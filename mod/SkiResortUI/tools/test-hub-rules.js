/*
 * tools/test-hub-rules.js - literal oracles for src/hub/hubRules.ts (pure display rules). tools/check-bundle.js runs it as
 * rule R18 (full gate and --contract-only, against --src= when given). Standalone: `node tools/test-hub-rules.js [srcDir]`
 * prints `test-hub-rules: N check(s), failures=0`.
 * The test compiles src/bindings.ts and src/hub/hubRules.ts with the installed typescript (transpileModule, CommonJS). It runs them
 * in a vm context. cs2/api is stubbed (bindValue returns { value: fallback }, trigger is a no-op), __BUILD_STAMP__ = "test".
 * It needs no new npm package. It exports run(srcDir) -> { checks, failures: string[] }.
 * T11 reads bindings.ts too (FALLBACK.city, TRIP_PLANNER_UNKNOWN), the same compiled module hubRules.ts imports. priceFactor /
 * priceFactorPct take a tolerance, so the T10 table rows call them through an arrow (Array.map would pass the INDEX as the
 * tolerance). T12 runs the pickers over the real buildItems.ts BUILD_ITEMS, which load() compiles too. T20 checks the History
 * view and runs tools/test-history-rules.js.
 * A new rule in hubRules.ts adds its literal rows here. Oracles are literals, never recomputed.
 */
"use strict";
const fs = require("fs");
const path = require("path");
const vm = require("vm");

function load(srcDir, ts) {
  const cache = new Map();
  const stubs = {
    "cs2/api": { bindValue: (_g, _n, fb) => ({ value: fb, subscribe() { return { dispose() {} }; } }), trigger() {}, bindLocalValue: (v) => ({ value: v, update() {} }) },
    "cs2/utils": {},
  };
  const rulesFile = path.resolve(path.join(srcDir, "hub", "hubRules.ts"));
  const pureFiles = new Set([rulesFile, path.resolve(path.join(srcDir, "hub", "buildingRules.ts")), path.resolve(path.join(srcDir, "hub", "cardRules.ts"))]);   // both are pure too
  const compile = (file) => {
    const abs = path.resolve(file);
    if (cache.has(abs)) return cache.get(abs).exports;
    const src = fs.readFileSync(abs, "utf8");
    const out = ts.transpileModule(src, { compilerOptions: { module: ts.ModuleKind.CommonJS, target: ts.ScriptTarget.ES2020, esModuleInterop: true } }).outputText;
    const mod = { exports: {} };
    cache.set(abs, mod);
    const req = (spec) => {
      // hubRules.ts itself may load no value but ../bindings. A cs2/* value import would otherwise pass against the stubs
      // below (type-only imports are erased by transpileModule and never reach here).
      if (pureFiles.has(abs) && spec !== "../bindings") {
        throw new Error(`test-hub-rules: ${path.basename(abs)} imports the value(s) of "${spec}" - it must stay pure (values only from ../bindings)`);
      }
      if (stubs[spec]) return stubs[spec];
      if (spec.startsWith(".")) {
        const base = path.resolve(path.dirname(abs), spec);
        for (const ext of [".ts", ".tsx"]) if (fs.existsSync(base + ext)) return compile(base + ext);
      }
      throw new Error(`test-hub-rules: unexpected import "${spec}" from ${file} (hubRules.ts must stay pure)`);
    };
    vm.runInNewContext(out, { require: req, module: mod, exports: mod.exports, __BUILD_STAMP__: "test", console, Map, Set, Math, Number, Date: CLOCK, window: CLOCK }, { filename: abs });
    return mod.exports;
  };
  const rules = compile(path.join(srcDir, "hub", "hubRules.ts"));
  // This returns the bindings module that hubRules.ts loaded (same cache entry, so the same values) for T11. It also returns
  // buildItems.ts (BUILD_ITEMS, the table the strip passes to the pickers) for T12. That file imports values only from ../bindings
  // (the purity check above applies to hubRules.ts only). The last is historyRules.ts for T20, pure like hubRules.ts (its own
  // purity check is in tools/test-history-rules.js).
  return { rules, bindings: compile(path.join(srcDir, "bindings.ts")), items: compile(path.join(srcDir, "hub", "buildItems.ts")),
    history: compile(path.join(srcDir, "hub", "historyRules.ts")), units: compile(path.join(srcDir, "hub", "units.ts")),
    map: compile(path.join(srcDir, "hub", "trailMapRules.ts")), bld: compile(path.join(srcDir, "hub", "buildingRules.ts")), card: compile(path.join(srcDir, "hub", "cardRules.ts")),
    ov: compile(path.join(srcDir, "hub", "overviewRules.ts")), star: compile(path.join(srcDir, "hub", "starRules.ts")), goal: compile(path.join(srcDir, "hub", "goalRules.ts")), news: compile(path.join(srcDir, "hub", "newsRules.ts")), record: compile(path.join(srcDir, "hub", "recordRules.ts")), seen: compile(path.join(srcDir, "hub", "seenRules.ts")), side: compile(path.join(srcDir, "hub", "sideRules.ts")),
    mt: compile(path.join(srcDir, "hub", "mountainRules.ts")), mm: compile(path.join(srcDir, "hub", "mountainMotion.ts")) };
}

/** The time and the timers the modules see (T-mountain.11 turns it by hand). */
const CLOCK = { at: 1000, tick: null, ended: 0, now: () => CLOCK.at, setInterval: (fn) => { CLOCK.tick = fn; return 7; }, clearInterval: () => { CLOCK.ended++; } };

function run(srcDir) {
  const ts = require("typescript");
  const { rules: R, bindings: BIND, items: ITEMS, history: HR, units: U, map: TM, bld: BR, card: CR, ov: OV, star: ST, goal: GO, news: NW, record: RC, seen: SR, side: SV, mt: MT, mm: MM } = load(srcDir, ts);
  const failures = [];
  let checks = 0;
  const eq = (name, got, want) => {
    checks++;
    const g = JSON.stringify(got), w = JSON.stringify(want);
    if (g !== w) failures.push(`${name}: got ${g}, want ${w}`);
  };
  const E = (i, v = 1) => ({ index: i, version: v });
  const NUL = { index: 0, version: 0 };
  const P = (sign, code, severity, extra = {}) => Object.assign({ sign, code, severity, subject: NUL, subjectTop: NUL, name: "",
    count: -1, pct: -1, factor: "", more: 0, detail: 0, ifFixed: -1, buildItem: "" }, extra);
  const A = E(7), B = E(9);

  // T1 joins
  const live = [{ sign: A, nextStep: 0 }, { sign: B, nextStep: 2 }, { sign: NUL, nextStep: 0 }];
  eq("T1.1 liveOf by index", R.liveOf(live, B, 1).nextStep, 2);
  eq("T1.2 liveOf by scan", R.liveOf(live, B, 0).nextStep, 2);
  eq("T1.3 liveOf Not linked", R.liveOf(live, NUL).sign, NUL);
  eq("T1.4 liveOf missing", R.liveOf(live, E(99)), null);
  eq("T1.5 runLiveMap", R.runLiveMap([{ entity: E(3, 2), openState: 2 }]).get("3:2").openState, 2);

  // T2 band rows, factor rows, slots, dot (Copper Bowl)
  const probs = [
    P(A, 4, 2, { pct: 50, factor: "ElectricitySupply", ifFixed: 69 }),
    P(A, 5, 2, { name: "Lift 2" }),
    P(A, 10, 1, { name: "Lift 3", detail: 1, buildItem: "topStation" }),
    P(A, 12, 1, { count: 2, pct: 40 }),
    P(A, 16, 0, { pct: -50, factor: "ElectricitySupply" }),
    P(B, 1, 3, { buildItem: "lodge" }),
  ];
  eq("T2.1 bandRowsOf codes", R.bandRowsOf(probs, A).map((p) => p.code), [4, 5, 10, 12]);
  eq("T2.2 factorRowsOf", R.factorRowsOf(probs, A).map((p) => p.pct), [-50]);
  eq("T2.3 bandSlots more (one slot since the 2026-11-07 redesign)", R.bandSlots(R.bandRowsOf(probs, A)).more, 3);
  eq("T2.4 bandSlots empty", R.bandSlots([]).slots, [null]);
  eq("T2.5 dot Copper Bowl", R.dotItem(probs, A, true), "topStation");
  eq("T2.6 dot other area", R.dotItem(probs, B, true), "lodge");
  eq("T2.7 dot no sign: none (r28: the sign has no tile; the Start card and the area list launch it)", R.dotItem([], NUL, false), null);
  eq("T2.8 dot healthy area", R.dotItem([P(A, 13, 1, { count: 1 })], A, true), null);
  eq("T2.9 dot unknown id ignored", R.dotItem([P(A, 7, 2, { buildItem: "runPowder" }), P(A, 8, 1, { buildItem: "baseStation" })], A, true), "baseStation");
  eq("T2.10 factor never in band", R.bandRowsOf([P(A, 16, 0)], A).length, 0);
  eq("T2.11 unknown code dropped", R.bandRowsOf([P(A, 99, 2)], A).length, 0);
  eq("T2.12 RunsFlat (17) kept in the band", R.bandRowsOf([P(A, 17, 1, { count: 2 })], A).map((p) => p.code), [17]);
  // SignNoRoad 18, LodgeNoRoad 19.
  eq("T2.13 road rows kept in the band, C# order", R.bandRowsOf([P(A, 18, 3), P(A, 4, 2, { pct: 12 }), P(A, 19, 1, { count: 1 })], A).map((p) => p.code), [18, 4, 19]);
  eq("T2.14 road rows name no build item", R.dotItem([P(A, 18, 3), P(A, 19, 3, { count: 1 })], A, true), null);
  // SkiDaysCannotReach 20, NoParkingNearLodge 21, LodgeNotSlopeside 22.
  eq("T2.15 ski-day rows kept in the band, C# order", R.bandRowsOf([P(A, 4, 2, { pct: 50 }), P(A, 20, 2), P(A, 21, 1, { count: 1 }), P(A, 22, 1, { count: 1 })], A).map((p) => p.code), [4, 20, 21, 22]);
  eq("T2.16 ski-day rows name no build item", R.dotItem([P(A, 20, 2), P(A, 21, 1, { count: 1 }), P(A, 22, 1, { count: 1 })], A, true), null);

  // T3 problem variants, icons, clicks
  eq("T3.1 efficiency", R.problemVariant(P(A, 4, 2, { pct: 50 })), "efficiency");
  eq("T3.2 efficiencyMore", R.problemVariant(P(A, 4, 2, { pct: 4, more: 3 })), "efficiencyMore");
  eq("T3.3 notRunning", R.problemVariant(P(A, 4, 3, { pct: 0 })), "notRunning");
  eq("T3.4 notRunningMore", R.problemVariant(P(A, 4, 3, { pct: 0, more: 1 })), "notRunningMore");
  eq("T3.5 stations detail 0/1/2", [0, 1, 2].map((d) => R.problemVariant(P(A, 10, 1, { detail: d }))), ["stationsPair", "stationsBaseOnly", "stationsTopOnly"]);
  eq("T3.6 factor row", R.problemVariant(P(A, 16, 0)), null);
  eq("T3.7 icon efficiency power", R.problemIcon(P(A, 4, 2, { factor: "ElectricitySupply" })), { kind: "img", src: "Media/Game/Notifications/NotEnoughElectricity.svg" });
  eq("T3.8 icon efficiency budget", R.problemIcon(P(A, 4, 2, { factor: "ServiceBudget" })), { kind: "glyph", src: "Media/Glyphs/Warning.svg", tone: "warn" });
  eq("T3.9 icon lodges off", R.problemIcon(P(A, 3, 1, { count: 1 })).src, "Media/Game/Notifications/TurnedOff.svg");
  eq("T3.10 icon notice", R.problemIcon(P(A, 13, 1)), { kind: "glyph", src: "Media/Glyphs/Info.svg", tone: "info" });
  eq("T3.11 icon none", R.problemIcon(null), { kind: "glyph", src: "Media/Glyphs/Checkmark.svg", tone: "ok" });
  eq("T3.13 runsFlat variant and click", [R.problemVariant(P(A, 17, 1)), R.problemClick(P(A, 17, 1))], ["runsFlat", "runsView"]);
  eq("T3.12 clicks", [1, 4, 5, 10, 8, 9, 12, 0, 15].map((c) => R.problemClick(P(A, c, 1))), ["sign", "sign", "lift", "lift", "liftsView", "runsView", "runsView", null, null]);
  eq("T3.14 signNoRoad / lodgeNoRoad variants", [R.problemVariant(P(A, 18, 3)), R.problemVariant(P(A, 19, 2, { count: 1 }))], ["signNoRoad", "lodgeNoRoad"]);
  eq("T3.15 road rows fly to their subject", [R.problemClick(P(A, 18, 3)), R.problemClick(P(A, 19, 1))], ["sign", "sign"]);
  eq("T3.16 road row icons: vanilla's Road required icon", [R.problemIcon(P(A, 18, 3)), R.problemIcon(P(A, 19, 1)), R.problemIcon(P(A, 29, 2))],
    [{ kind: "img", src: "Media/Game/Notifications/RoadNotConnected.svg" }, { kind: "img", src: "Media/Game/Notifications/RoadNotConnected.svg" },
      { kind: "img", src: "Media/Game/Notifications/RoadNotConnected.svg" }]);
  eq("T3.17 ski-day variants", [R.problemVariant(P(A, 20, 2)), R.problemVariant(P(A, 21, 1)), R.problemVariant(P(A, 22, 1))], ["skiDaysCannotReach", "noParkingNearLodge", "lodgeNotSlopeside"]);
  eq("T3.18 ski-day rows fly to their subject", [20, 21, 22].map((c) => R.problemClick(P(A, c, 1))), ["sign", "sign", "sign"]);
  eq("T3.19 ski-day row icons", [R.problemIcon(P(A, 20, 2)), R.problemIcon(P(A, 21, 1)), R.problemIcon(P(A, 22, 1))],
    [{ kind: "img", src: "Media/Game/Notifications/PathfindFailed.svg" }, { kind: "img", src: "Media/Game/Icons/Parking.svg" }, { kind: "glyph", src: "Media/Glyphs/Info.svg", tone: "info" }]);

  // T319 many guests ran out of time on the way, by any way to travel (code 38). It stands for the car row with the same cause
  {
    const cs = fs.readFileSync(path.join(srcDir, "..", "..", "SkiResortMod", "Systems", "HubRules.cs"), "utf8");
    eq("T319.1 code 38 SkiDaysOutOfTime: the C# enum value, its variant, a click to the sign, the warning glyph, kept in the band",
      [BIND.PROBLEM.SkiDaysOutOfTime, /SkiDaysOutOfTime = (\d+),/.exec(cs)?.[1], R.problemVariant(P(A, 38, 2)), R.problemClick(P(A, 38, 2)), R.problemIcon(P(A, 38, 2)).tone,
        R.bandRowsOf([P(A, 38, 2)], A).length], [38, "38", "skiDaysOutOfTime", "sign", "warn", 1]);
    const st = fs.readFileSync(path.join(srcDir, "hub", "StatusBlock.tsx"), "utf8");
    eq("T319.2 the row and its tip are drawn", [st.includes('case "skiDaysOutOfTime": return <>{t(HUB_LOC.problemSkiDaysOutOfTime)}</>;'), st.includes('case "skiDaysOutOfTime": body = t(HUB_LOC.problemTipSkiDaysOutOfTime); break;')], [true, true]);
  }

  // A Ski Bus Stop without a road (code 29). Nothing makes the codes 28 and 39, the card facts 31 and 32 and the season finding 4 any more.
  {
    const cs = (f) => fs.readFileSync(path.join(srcDir, "..", "..", "SkiResortMod", "Systems", f), "utf8"), st = fs.readFileSync(path.join(srcDir, "hub", "StatusBlock.tsx"), "utf8");
    eq("T337.1 the numbers 28 and 39 (problems), 31 and 32 (card facts) and 4 (season finding) stay taken on both sides, and the hub draws nothing for them",
      [[28, 39].map((c) => [R.problemVariant(P(A, c, 1)), R.problemClick(P(A, c, 1))]), [BIND.PROBLEM.DepotNoHillLodge, BIND.PROBLEM.DepotNoLine, BIND.CARD_FACT.BusLodges, BIND.CARD_FACT.NeedsBusLine, BIND.SEASON_FINDING.DepotNoLine],
        [["HubRules.cs", "DepotNoHillLodge"], ["HubRules.cs", "DepotNoLine"], ["ResortCardRules.cs", "BusLodges"], ["ResortCardRules.cs", "NeedsBusLine"], ["SeasonReportRules.cs", "DepotNoLine"]].map(([f, n]) => Number(new RegExp(n + " = (\\d+)").exec(cs(f))?.[1]))],
      [[[null, null], [null, null]], [28, 39, 31, 32, 4], [28, 39, 31, 32, 4]]);
    eq("T337.2 code 29 DepotNoRoad has its row, its tip and a click to the stop",
      [R.problemVariant(P(A, 29, 2)), R.problemClick(P(A, 29, 2)), st.includes("HUB_LOC.problemDepotNoRoad)"), st.includes("HUB_LOC.problemTipDepotNoRoad)")], ["depotNoRoad", "sign", true, true]);
  }

  // T4 status line
  const row = (runs, kind = 0) => ({ kind, runs, liftRows: 3 });
  const lv = (status, est = false, extra = {}) => Object.assign({ status, snowEstimated: est, runsOpen: 4, runsPartly: 1, liftsComplete: 2, nextStep: 0, ticketGate: 0, ticketIncomeMonth: 8000, ticketIncomeEstimated: false, buildingsMonth: 6000, wagesMonth: 15000 }, extra);
  eq("T4.1 unlinked", R.statusVariant(row(2, 1), null), "unlinked");
  eq("T4.2 unknown", R.statusVariant(row(7), null), "unknown");
  eq("T4.2b not known yet (T209)", R.statusVariant(row(7), lv(0, false, { runsOpen: -1 })), "settling");
  eq("T4.2c not known yet: no hint", R.statusHint(row(7), lv(0, false, { runsOpen: -1 })), "none");
  eq("T4.3 noRuns", R.statusVariant(row(0), lv(0)), "noRuns");
  eq("T4.4 line", R.statusVariant(row(7), lv(2)), "line");
  eq("T4.5 lineEst", R.statusVariant(row(7), lv(2, true)), "lineEst");
  eq("T4.6 one", R.statusVariant(row(1), lv(3)), "one");
  eq("T4.7 oneEst", R.statusVariant(row(1), lv(1, true)), "oneEst");
  eq("T4.8 words", [1, 2, 3].map(R.statusWord), ["closed", "partly", "open"]);
  eq("T4.9 closedRuns", R.closedRuns(row(7), lv(2)), 2);
  eq("T4.10 closedRuns floor", R.closedRuns(row(3), lv(2, false, { runsOpen: 4, runsPartly: 1 })), 0);
  eq("T4.11 partly only (0 open, 2 partly)", R.statusVariant(row(7), lv(2, false, { runsOpen: 0, runsPartly: 2 })), "partly");
  eq("T4.12 partly only, one run, estimated", R.statusVariant(row(1), lv(2, true, { runsOpen: 0, runsPartly: 1 })), "partlyOneEst");
  eq("T4.13 result label", [R.resultVariant(lv(2, false, { lodgesActive: 0 })), R.resultVariant(lv(2, false, { lodgesActive: 2 })), R.resultVariant(lv(2, false, { lodgesActive: -1 })), R.resultVariant(null)], ["noLodge", "result", "result", "result"]);
  // "Powder day" at 50 (lv(3) has no skiDaysPowderPct: a row without the field reads "season").
  eq("T4.14 status hint", [R.statusHint(row(5), lv(3, false, { skiDaysPowderPct: 50 })), R.statusHint(row(5), lv(3, false, { skiDaysPowderPct: 49 })),
    R.statusHint(row(5), lv(3, false, { skiDaysPowderPct: -1 })), R.statusHint(row(5), lv(3)), R.statusHint(row(0), lv(0, false, { skiDaysPowderPct: 100 })),
    R.statusHint(row(2, 1), lv(3, false, { skiDaysPowderPct: 100 })), R.statusHint(row(5), null)],
    ["powder", "season", "season", "season", "none", "none", "none"]);
  // The slot shows the snow while it is known, except a warning hint (Thawing 3, Waiting for snow 4, Too warm 5) or powder.
  const sn = (extra) => lv(3, false, Object.assign({ snowDepthCm: 64, snowPct: 88, seasonHint: 1 }, extra));
  eq("T4.15 status hint with snow", [R.statusHint(row(5), sn({})), R.statusHint(row(5), sn({ seasonHint: 3 })), R.statusHint(row(5), sn({ seasonHint: 4 })),
    R.statusHint(row(5), sn({ seasonHint: 5 })), R.statusHint(row(5), sn({ seasonHint: 6 })), R.statusHint(row(5), sn({ snowDepthCm: -1, snowPct: -1 })),
    R.statusHint(row(5), sn({ snowDepthCm: -1 })), R.statusHint(row(5), sn({ seasonHint: 5, skiDaysPowderPct: 60 })), R.statusHint(row(0), sn({}))],
    ["snow", "warn", "warn", "warn", "snow", "season", "snow", "powder", "none"]);

  eq("T126.10 summer: the status line says Closed for the summer itself, the hint slot is empty (no \"Closed\" beside it, no 0 cm)",
    [R.statusHint(row(5), sn({ seasonHint: 7, snowDepthCm: 0, snowPct: 0 })), R.statusHint(row(5), sn({ summer: true, seasonHint: 3 })), R.statusHint(row(5), lv(3, false, { seasonHint: 7 }))],
    ["none", "none", "none"]);
  {
    // The game never shrinks a bare text node, so a long text beside a button pushed the button out of the panel (seen in the game, not here).
    eq("T3.10b the words of a .syncLine stand in .syncWords", fs.readdirSync(path.join(srcDir, "hub")).filter((n) => n.endsWith(".tsx") &&
      /className=\{styles\.syncLine\}>\s*<LocText/.test(fs.readFileSync(path.join(srcDir, "hub", n), "utf8"))), []);
  }
  {
    // r126 (r128 D9): the Today card's lessons are booked at the gate, the skiers count at the first lift top; the row says so.
    const tc = fs.readFileSync(path.join(srcDir, "hub", "TodayCard.tsx"), "utf8");
    eq("T126.12 the Today card names its lessons row Lessons booked, with the gate-versus-lift-top tip", [tc.includes("HUB_LOC.todayLessons") && tc.includes("HUB_LOC.todayTipLessons"), !tc.includes("HUB_LOC.guestsRowLessons")], [true, true]);
  }

  {
    // r133 hub truth and wording: the Trails tile while the area takes no skier, the grooming row, the status line's fixed condition
    // place and labeled snow pair, the summer month, the lift rows' state-only line 2, sightseeing and worst-state dot, one length unit
    // per Trails column, the cat-track marker, the danger tone and event, one vocabulary with the boards.
    const LS = BIND.LIFT_STATUS, LF = BIND.LIFT_FEED, LW = BIND.LIFT_CLOSED_WHY;
    const row5 = { kind: 0, runs: 5, liftRows: 3 };
    const lv = (x) => Object.assign({ runsOpen: 4, runsClosed: 0, liftsComplete: 3, liftsClosed: 0, summer: false, seasonHint: 1,
      skiDaysPowderPct: 0, snowDepthCm: 80, snowPct: 90 }, x);
    eq("R133.1 areaShut: summer or no complete lift taking riders; a lift running or no lift known keeps the count",
      [R.areaShut(row5, lv({})), R.areaShut(row5, lv({ liftsClosed: 3 })), R.areaShut(row5, lv({ summer: true })), R.areaShut(row5, lv({ liftsClosed: 2 })),
        R.areaShut(row5, lv({ liftsComplete: 0, liftsClosed: 0 })), R.areaShut(row5, null)],
      [false, true, true, false, false, false]);
    eq("R133.2 groomTonight: all lifts closed for the night after rides; before the first ride and while open: last night",
      [R.groomTonight({ kind: "night", stopped: 0 }, true), R.groomTonight({ kind: "night", stopped: 0 }, false), R.groomTonight({ kind: "all" }, true),
        R.groomTonight({ kind: "closed", stopped: 0 }, true)],
      [true, false, false, false]);
    eq("R133.3 statusCondition: powder, then a season warning; none in summer or unknown; the snow pair shows whenever known",
      [R.statusCondition(row5, lv({ skiDaysPowderPct: 60 })), R.statusCondition(row5, lv({ seasonHint: 3 })), R.statusCondition(row5, lv({ seasonHint: 4 })),
        R.statusCondition(row5, lv({})), R.statusCondition(row5, lv({ summer: true, seasonHint: 3 })), R.statusCondition(row5, lv({ runsOpen: -1, seasonHint: 3 })),
        R.statusSnowShown(row5, lv({ seasonHint: 3 })), R.statusSnowShown(row5, lv({ skiDaysPowderPct: 60 })), R.statusSnowShown(row5, lv({ summer: true })),
        R.statusSnowShown(row5, lv({ snowDepthCm: -1, snowPct: -1 }))],
      ["powder", "warn", "warn", null, null, null, true, true, false, false]);
    eq("R133.4 seasonOpenMonth: the winter's month less one (TodayCard's formula), -1 while unknown",
      [R.seasonOpenMonth({ seasonFirstMonth: 7, winterStart: 5 }), R.seasonOpenMonth({ seasonFirstMonth: 1, winterStart: 0 }),
        R.seasonOpenMonth({ seasonFirstMonth: 0, winterStart: 5 }), R.seasonOpenMonth({ seasonFirstMonth: 7, winterStart: -1 }), R.seasonOpenMonth(null)],
      [10, 11, -1, -1, -1]);
    const lift = (x) => Object.assign({ status: LS.Running, state: 0, runsServed: 2, capacityPerHour: 1800, type: "fixedGrip", hasBase: true, hasTop: true }, x);
    eq("R133.5 liftLine2Shown: closed (held, night, storm) and unpowered rows show their state only; a summer tram sightseeing",
      [R.liftLine2Shown(lift({}), false, 0, 0, false), R.liftLine2Shown(lift({ status: LS.Closed, capacityPerHour: -1, runsServed: 0 }), false, 0, 0, false),
        R.liftLine2Shown(lift({}), false, 0, LW.Night, false), R.liftLine2Shown(lift({}), false, 0, LW.Storm, false),
        R.liftLine2Shown(lift({ status: LS.NoPower, capacityPerHour: -1 }), false, 0, 0, false),
        R.liftLine2Shown(lift({ type: "tram", runsServed: 0, capacityPerHour: 1734 }), false, 0, 0, true),
        R.liftLine2Shown(lift({ type: "tram", runsServed: 0, capacityPerHour: 1734 }), false, 0, 0, false),
        R.liftLine2Shown(lift({}), false, LF.NoWayIn, 0, false), R.liftLine2Shown(lift({ status: LS.SectionMissing }), false, 0, 0, false)],
      ["detail", "state", "state", "state", "state", "sightseeing", "detailNone", "noRidersWay", "sectionMissing"]);
    // r295: a closed lift says why on line 2, and when it opens if that is known
    {
      const cl = (status, why, clock = false, areaOpen = true) => R.liftClosedLine(status, why, clock, areaOpen);
      eq("T-r295.1 liftClosedLine: each reason by day; no power first; stopped chairs without a reason stay empty; the area's hold after a trail opened reads 'reopens', without one 'no open trail'",
        [cl(LS.Running, LW.Opening), cl(LS.Running, LW.NoTrail), cl(LS.Closed, LW.NoTrail, false, false), cl(LS.Running, LW.Player), cl(LS.Running, LW.Storm), cl(LS.Running, LW.Debris),
          cl(LS.Running, LW.Destroyed), cl(LS.NoPower, LW.None), cl(LS.NoPower, LW.NoTrail), cl(LS.ChairsStopped, LW.None), cl(LS.ChairsStopped, LW.NoTrail), cl(LS.Closed, LW.None), cl(LS.Closed, LW.None, false, false)],
        ["control", "noTrail", "noTrail", "player", "why", "why", "why", "power", "power", "", "noTrail", "reopens", "noTrail"]);
      eq("T-r295.2 liftClosedLine at night: 'Opens 09:00' and 'Last ride' stand alone; avalanche control still says so (it has no clock, and it does not open at 09:00); a night without a clock has its words",
        [cl(LS.Running, LW.Night, true), cl(LS.Running, LW.Dark, true), cl(LS.Closed, LW.NoTrail, true), cl(LS.Closed, LW.Opening, false), cl(LS.Running, LW.Night), cl(LS.Running, LW.Dark),
          R.liftClock({ status: LS.Closed, lastRideMin: 960 }, LW.Opening, false, true), R.liftClock({ status: LS.Running, lastRideMin: 960 }, LW.Opening, true, true)],
        ["", "", "", "control", "night", "night", null, null]);
      eq("T-r295.2b liftClosedLine out of the season: no trail opens, so the row says off-season; the player's close, no power and a ruin keep their words",
        [[LS.Running, LW.NoTrail], [LS.Closed, LW.None], [LS.Running, LW.Player], [LS.NoPower, LW.NoTrail], [LS.Destroyed, LW.NoTrail], [LS.Running, LW.None]].map(([s, w]) => R.liftClosedLine(s, w, false, false, true)),
        ["season", "season", "player", "power", "ruin", ""]);
      const every = Object.keys(LW).filter((k) => k !== "None").map((k) => cl(LS.Running, LW[k]));
      {
        // 19:11, unlit trails dark since 16:46, lit ones open until 22:00; 2 = open by the snow, 1 = partly, 0 = closed, -1 = not linked
        const H = BIND.RUN_HAZARD, hz = (hazard, hazardUntilMin, night) => R.trailHazardShown({ hazard, hazardUntilMin }, night);
        eq("T-r344.1 a trail closed for the night has the closed mark, whatever its snow says; by day its own; one without an area none",
          [540, -1, R.TRAIL_SEASON_DONE, 0].map((night) => [2, 1, 0, -1].map((s) => R.trailStateShown(s, false, night))),
          [[0, 0, 0, -1], [0, 0, 0, -1], [0, 0, 0, -1], [2, 1, 0, -1]]);
        eq("T-r344.2 at night a control that ends in it (-1) says nothing; one with a time, or up to the trail's close (-2: 06:00, a hold of the whole day), shows; by day it always shows; danger and debris stay",
          [hz(H.Control, -2, 540), hz(H.Control, -1, 540), hz(H.Control, 612, 540), hz(H.Control, -1, 0), hz(H.Danger, -1, 540), hz(H.Debris, 700, 540), R.trailHazardShown(null, 540)],
          [H.Control, H.None, H.Control, H.Control, H.Danger, H.Debris, H.None]);
        const base = { index: 9, version: 1 }, row = [{ entity: base, status: LS.Running }], sign = { index: 5, version: 1 };
        const riders = (why, s = sign) => ({ ready: true, sign: s, lifts: [{ entity: base, closed: false, closedWhy: why }] });
        eq("T-r344.3 the area's night: its hours, or its lifts all closed for the night; the riders of another area do not count",
          [R.areaTrailsNight({ outOfHours: true, seasonHint: 1 }, row, null, sign), R.areaTrailsNight({ outOfHours: false, seasonHint: 1 }, row, riders(LW.Dark), sign),
            R.areaTrailsNight({ outOfHours: false, seasonHint: 1 }, row, riders(LW.Opening), sign), R.areaTrailsNight({ outOfHours: false, seasonHint: 1 }, row, riders(LW.Dark, base), sign)],
          [true, true, false, false]);
        const last = { outOfHours: false, dark: true, unlitOpenMin: 540, seasonHint: 1, summer: false, openSeason: true, seasonOver: true };
        eq("T-r344.4 the last evening before 22:00: with every lift closed the lit trails are done too, with the lit lift running they go on",
          [LW.Dark, LW.Opening].map((why) => R.trailNightMin(R.areaTrailsNight(last, row, riders(why), sign), last, true)), [R.TRAIL_SEASON_DONE, 0]);
        // the plan: a lit open, an unlit open, an unlit one under control, a lit one with debris, a thin one
        const ent = (i) => ({ index: 20 + i, version: 1 }), trails = [2, 2, 2, 2, 0].map((openState, i) => ({ entity: ent(i), openState }));
        const lights = [60, 0, 0, 60, 0].map((lightSpacingM, i) => ({ entity: ent(i), lightSpacingM }));
        const hazards = [H.None, H.None, H.Control, H.Debris, H.None].map((hazard, i) => ({ entity: ent(i), hazard, hazardUntilMin: -1 }));
        const day = { outOfHours: false, dark: false, unlitOpenMin: 540, seasonHint: 1 };
        eq("T-r344.5 the plan draws a trail under control or debris closed by day too; after sunset the unlit ones, at night all",
          [R.trailsShutKey(trails, lights, hazards, day, false), R.trailsShutKey(trails, lights, [], day, false), R.trailsShutKey(trails, lights, hazards, { ...day, dark: true }, false),
            R.trailsShutKey(trails, lights, hazards, { ...day, dark: true, outOfHours: true }, true)], ["00111", "00001", "01111", "11111"]);
        eq("T-r344.6 the trails open now: less the closed ones while a lift runs, none without one, unknown before the counts",
          [[7, 5, 1], [7, 0, 3], [-1, -1, 1]].map(([runsOpen, runsClosed, liftsClosed]) => R.trailsOpenNow({ runs: 7, liftRows: 3 }, { runsOpen, runsClosed, liftsComplete: 3, liftsClosed })), [2, 0, -1]);
      }
      eq("T-r295.3 every closedWhy C# can send gives a reason while no clock shows", [every.length, every.every((x) => x !== "")], [8, true]);
      const tsx = fs.readFileSync(path.join(srcDir, "hub", "LiftTable.tsx"), "utf8"), view = fs.readFileSync(path.join(srcDir, "hub", "LiftsView.tsx"), "utf8");
      const words = fs.readFileSync(path.join(srcDir, "hub", "hubText.ts"), "utf8");
      const tx = (k) => (words.match(new RegExp("\\b" + k + ': \\["[^"]+", "([^"]*)"\\]')) || [, null])[1];
      const until = (min, twelve) => { const c = TM.clockText(min, twelve); return c ? tx("liftClosedControlUntil").replace("{TIME}", c) : tx("liftClosedControl"); };
      eq("T-r295.4 the control line names the time in the player's clock, and the reason alone without one",
        [until(780, false), until(780, true), until(-1, false)], ["Avalanche control until 13:00", "Avalanche control until 1:00 PM", "Avalanche control"]);
      eq("T-r295.5 one wording: the row's line and the picked lift's Close row use the same words",
        [tx("liftClosedNoTrail").toLowerCase() === tx("liftWhyNoTrail"), tx("liftClosedControl").toLowerCase() === tx("liftWhyOpening"),
          tx("liftClosedControlUntil").toLowerCase().startsWith(tx("liftWhyOpening") + " until "), tsx.includes("HUB_LOC[LIFT_WHY_WORDS[i]]")], [true, true, true, true]);
      eq("T-r295.6 the row gets the time and the area's state, and its memo compares every prop",
        [view.includes("opensMin: opensOf.get(id) ?? -1") && view.includes("{...infoOf(l)}"), view.includes("areaOpen: !!liveNow && !liveNow.summer"),
          tsx.includes("opensAt={clockText(opensMin, twelve)} clock={!!clockTime} areaOpen={areaOpen}"), tsx.includes('sameFields(a, b, ["row"])')], [true, true, true, true]);
      // C#: a field of a lift's rider row that is not in the signature changes without a push, so the hub keeps the old reason or time
      const cs = fs.readFileSync(path.join(srcDir, "..", "..", "SkiResortMod", "Systems", "SkiResortHubUISystem.Riders.cs"), "utf8").replace(/\r/g, "");
      const body = (cs.match(/private struct RiderCount\n\s*\{([\s\S]*?)\n        \}/) || [, ""])[1];
      const fields = body.split("\n").map((l) => l.replace(/\/\/.*/, "")).flatMap((l) => { const m = l.match(/public \w+ ([\w, ]+);/); return m ? m[1].split(",").map((x) => x.trim()) : []; });
      const missing = fields.filter((f) => !new RegExp("m_RidersSigNow\\.Add\\([^;]*\\bc\\." + f + "\\b").test(cs));
      eq("T-r295.7 C# the rider signature holds every field of a lift's row, the reason and the opening minute with them; the minute is written",
        [fields.includes("ClosedWhy") && fields.includes("OpensMin") && fields.length >= 13, missing, cs.includes('writer.PropertyName("opensMin");'),
          cs.includes("c.OpensMin = c.ClosedWhy == LiftClosedWhy.Opening ? riders.OpensMinuteOf(l.Entity) : -1;")], [true, [], true, true]);
      eq("T-r295.8 the control event is true before and after the opening", [tx("todayEventControl"), tx("todayEventControlOne")],
        ["Avalanche control: {N} trails open late", "Avalanche control: 1 trail opens late"]);
      eq("T-r295.9 the total: no lift running reads the dash; the rated sum counts chairlifts, so only an all-tram area reads it in riders",
        [R.areaCapacityShown(-1, [{ type: "tram", capacityPerHour: 910 }]), tsx.includes("value(rated, riders && allTrams)"), tsx.includes("value(capacity, riders)")], [-1, true, true]);
    }
    eq("R133.6 liftRowMark: a running lift without riders carries the caution dot; the others keep liftMark",
      [R.liftRowMark(LS.Running, LF.NoWayIn), R.liftRowMark(LS.Running, LF.OnlyFromUnfed), R.liftRowMark(LS.Running, 0), R.liftRowMark(LS.Closed, LF.NoWayIn)],
      [{ ring: false, tone: "warn" }, { ring: false, tone: "warn" }, { ring: false, tone: "normal" }, { ring: false, tone: "dim" }]);
    eq("R133.7 columnLength: one unit per column, two decimals (miles or km); a bad length NaN",
      [R.columnLength(457, true), R.columnLength(1800, true), R.columnLength(1420, false), R.columnLength(0, false), Number.isNaN(R.columnLength(-1, true)), Number.isNaN(R.columnLength(NaN, false))],
      [0.28, 1.12, 1.42, 0, true, true]);
    eq("R133.8 isCatTrackRow: the cat-track run kind or trail kind",
      [R.isCatTrackRow({ kind: BIND.RUN_KIND.CatTrack, trailKind: 0 }), R.isCatTrackRow({ kind: 0, trailKind: BIND.TRAIL_KIND.CatTrack }), R.isCatTrackRow({ kind: 3, trailKind: 2 })],
      [true, true, false]);
    eq("R133.9 dangerTone: Considerable and above in the caution color", [0, 1, 2, 3, 4, -1].map((d) => R.dangerTone(d)), ["none", "none", "warn", "warn", "warn", "none"]);
    const ht = fs.readFileSync(path.join(srcDir, "hub", "hubText.ts"), "utf8");
    const tx = (k) => (ht.match(new RegExp("\\b" + k + ': \\["[^"]+", "([^"]*)"\\]')) || [, null])[1];
    eq("R133.10 one vocabulary with the boards: Open, All open, Last ride, open again, closed: storm; no Closes / Lifts close entry; r191 H9: one off-season form ('opens in {MONTH}')",
      [ht.includes('["SkiResort.Hub.LIFT_STATUS[Running]", "Open"]'), tx("todayAllRunning"), tx("todayEventPowerBack"), tx("todayEventStormStop"),
        ht.includes("LIFT_FMT[Closes]"), ht.includes("TODAY[LiftsClose]"), tx("statusSnowIn"), tx("statusLineSummer"), tx("todayGroomingTonight")],
      [true, "All open", "{NAME} open again", "{NAME} closed: storm", false, false, "{DEPTH} in · {PCT} covered",
        "Closed for the summer · opens in {MONTH}", "Grooming tonight"]);
    const tcx = fs.readFileSync(path.join(srcDir, "hub", "TodayCard.tsx"), "utf8"), vtx = fs.readFileSync(path.join(srcDir, "hub", "ViewTiles.tsx"), "utf8");
    const ltx = fs.readFileSync(path.join(srcDir, "hub", "LiftTable.tsx"), "utf8"), rlx = fs.readFileSync(path.join(srcDir, "hub", "RunList.tsx"), "utf8");
    eq("R133.11 source facts: the tile reads trailsOpenNow, Today reads groomTonight and the danger tone and event, the rows read liftLine2Shown / liftRowMark, the Trails column ColumnLength",
      [vtx.includes("value={trailsOpenNow(row, l)} total"), tcx.includes("groomTonight(liftsNow, rodeToday(a))"), tcx.includes("dangerTone(danger)"),
        tcx.includes("SKI_DAY_EVENT.DangerChange"), ltx.includes("liftLine2Shown(row, partner, feed, why, summer)"), ltx.includes("liftRowMark(status, feed)"),
        rlx.includes("<ColumnLength m={row.lengthM} />"), rlx.includes("catTrack={isCatTrackRow(row)}"), BIND.SKI_DAY_EVENT.DangerChange],
      [true, true, true, true, true, true, true, true, 21]);
  }

  // T5 footer
  eq("T5.1 next no sign", R.nextVariant(false, false, null), "sign");
  eq("T5.2 next unlinked", R.nextVariant(true, true, null), "unlinked");
  eq("T5.3 next steps", [0, 1, 2, 3].map((s) => R.nextVariant(true, false, { nextStep: s })), ["done", "lodge", "lift", "run"]);
  eq("T5.4 next missing live", R.nextVariant(true, false, null), "done");
  const item = (extra) => Object.assign({ id: "x", locked: false, active: false, reason: "" }, extra);
  // line1Variant takes the item's KIND (buildItems.ts BuildItemMeta.kind), not its id.
  eq("T5.5 line1 run", R.line1Variant("run", item({ price: 500, pricePerHa: 250 })), "run");
  eq("T5.6 line1 run no per-ha (contract-2 DLL)", R.line1Variant("run", item({ price: 2000 })), "name");
  eq("T5.7 line1 lift", R.line1Variant("line", item({ costPerKm: 7500 })), "lift");
  eq("T5.8 line1 lift unknown", R.line1Variant("line", item({ costPerKm: -1 })), "name");
  eq("T5.9 line1 cost", R.line1Variant("lodge", item({ cost: 40000 })), "cost");
  eq("T5.10 line1 cost zero", R.line1Variant("sign", item({ cost: 0 })), "cost");
  eq("T5.11 line1 name", R.line1Variant("station", item({})), "name");
  // Every kind (a line of any lift type reads "about per km", and an unknown kind reads its cost).
  const full = item({ cost: 125000, costPerKm: 15000, price: 500, pricePerHa: 250 });
  eq("T5.14 line1 every kind", ["sign", "lodge", "school", "patrol", "station", "line", "run", undefined, "bogus"].map((k) => R.line1Variant(k, full)),
    ["cost", "cost", "cost", "cost", "cost", "lift", "run", "cost", "cost"]);

  // T6 money and guests
  eq("T6.1 ticketNote", [[0, 40], [1, 40], [2, 40], [3, 40], [4, 40], [0, 0]].map(([g, p]) => R.ticketNote(g, p)), ["open", "off", "noEfficiency", "nothingOpen", "notKnownYet", "off"]);
  eq("T6.2 ticketsRow last", R.ticketsRow(lv(2), 40), "last");
  eq("T6.3 ticketsRow est", R.ticketsRow(lv(2, false, { ticketIncomeEstimated: true }), 40), "est");
  eq("T6.4 ticketsRow unknown", R.ticketsRow(lv(2, false, { ticketIncomeMonth: -1, ticketIncomeEstimated: true }), 40), "unknown");
  eq("T6.5 ticketsRow off", R.ticketsRow(lv(2), 0), "off");
  eq("T6.7 buildingsAndWages", [R.buildingsAndWages(lv(2)), R.buildingsAndWages(lv(2, false, { wagesMonth: -1 }))], [21000, -1]);
  eq("T6.8 hectares", [R.hectares(160000), R.hectares(-5), R.hectares(NaN)], [16, 0, 0]);
  // A since-load last month is "partial", never "–".
  eq("T6.9 lastMonthMark", [R.lastMonthMark({ lastMonthFull: true, guestsLastMonth: 46 }), R.lastMonthMark({ lastMonthFull: false, guestsLastMonth: 46 }),
    R.lastMonthMark({ lastMonthFull: false, guestsLastMonth: 0 }), R.lastMonthMark({ lastMonthFull: false, guestsLastMonth: -1 }), R.lastMonthMark(null)],
    ["full", "partial", "partial", "none", "none"]);

  // T8 lifts
  const lift = (status, state, extra = {}) => Object.assign({ status, state, hasBase: true, hasTop: true, runsServed: 5 }, extra);
  eq("T8.1 line2 detail", [R.liftLine2(lift(0, 0)), R.liftLine2(lift(1, 0, { runsServed: 0 })), R.liftLine2(lift(2, 1, { runsServed: 1 }))], ["detail", "detailNone", "detailOne"]);
  eq("T8.2 line2 section", R.liftLine2(lift(3, 2)), "sectionMissing");
  eq("T8.3 line2 unfinished", R.liftLine2(lift(4, 3, { hasTop: false })), "unfinished");
  eq("T8.4 line2 stations", [R.liftLine2(lift(4, 4)), R.liftLine2(lift(4, 4, { hasTop: false })), R.liftLine2(lift(4, 4, { hasBase: false })), R.liftLine2(lift(4, 4, { hasBase: false, hasTop: false }))],
    ["stationsPair", "stationsBaseOnly", "stationsTopOnly", "unfinished"]);
  // r65 (contract 96): LiftRiderCount.feed. A lift that gets no riders says why in place of the detail; other states keep theirs.
  const FEED = BIND.LIFT_FEED;
  eq("T8.4b line2 feed", [R.liftLine2(lift(0, 0), false, FEED.NoWayIn), R.liftLine2(lift(0, 0), false, FEED.OnlyFromUnfed), R.liftLine2(lift(0, 0), false, FEED.Lodge),
    R.liftLine2(lift(0, 0), false, FEED.Skiing), R.liftLine2(lift(0, 0), false, FEED.Unknown), R.liftLine2(lift(3, 2), false, FEED.NoWayIn), R.liftLine2(lift(4, 3, { hasTop: false }), false, FEED.NoWayIn)],
    ["noRidersWay", "noRidersUnfed", "detail", "detail", "detail", "sectionMissing", "unfinished"]);
  eq("T8.5 marks", [0, 1, 2, 3, 4].map(R.liftMark), [{ ring: false, tone: "normal" }, { ring: false, tone: "warn" }, { ring: false, tone: "dim" }, { ring: true, tone: "warn" }, { ring: true, tone: "dim" }]);
  // No live row, or liftsComplete -1 (Not linked, no result) -> 0, never a guess.
  eq("T8.6 unfinishedLifts", [R.unfinishedLifts(row(7), lv(2)), R.unfinishedLifts(row(7), null), R.unfinishedLifts({ liftRows: 1 }, lv(2))], [1, 0, 0]);
  eq("T8.7 unfinishedLifts unknown complete", R.unfinishedLifts(row(7), Object.assign({}, lv(2), { liftsComplete: -1 })), 0);
  // Lone stations pair across rows (the census never builds a StationsOnly row with both).
  eq("T8.8 line2 partner placed", [R.liftLine2(lift(4, 4, { hasTop: false }), true), R.liftLine2(lift(4, 4, { hasBase: false }), true),
    R.liftLine2(lift(4, 4, { hasBase: false, hasTop: false }), true), R.liftLine2(lift(4, 3, { hasTop: false }), true)],
    ["stationsPair", "stationsPair", "unfinished", "unfinished"]);
  {
    // A gondola with a mid station: its lifts stand together, the lowest first, and every other lift keeps its place
    const E = (n) => ({ index: n, version: 1 }), at = (n, below, x = {}) => lift(0, 0, Object.assign({ entity: E(n), top: E(n + 100), below: E(below) }, x));
    const ids = (rows) => R.liftGroups(rows).map((g) => g.map((r) => r.entity.index));
    eq("T-mid.1 liftGroups", [ids([at(1, 0), at(2, 0)]), ids([at(1, 3), at(2, 0), at(3, 0)]), ids([at(1, 2), at(2, 3), at(3, 0), at(4, 0)]), ids([])],
      [[[1], [2]], [[2], [3, 1]], [[3, 2, 1], [4]], []]);
    eq("T-mid.2 liftGroups: a lower lift of another area, a row without a base, a ring and two uppers on one top lose no row",
      [ids([at(1, 9), at(2, 0)]), ids([at(1, 2, { hasBase: false }), at(2, 0)]), ids([at(1, 2), at(2, 1)]), ids([at(1, 0), at(2, 1), at(3, 1)])],
      [[[1], [2]], [[1], [2]], [[1, 2]], [[1, 2], [3]]]);
    {
      const n = (i, type, status = 0, below = 0) => at(i, below, { type, status });
      const show = (rows) => R.liftSections(rows).map((s) => `${s.id}(${s.lifts}):${s.groups.map((g) => g.map((r) => r.entity.index).join("+")).join(" ")}`);
      eq("T-sect.1 the Lifts list: unfinished lifts last under their own heading; no heading while nothing is finished; a pair with a finished lift stays whole",
        [show([n(1, "gondola", 4), n(2, "fixedGrip"), n(3, "tram", 4)]), show([n(1, "gondola", 4)]), show([n(1, "tbar"), n(2, "tbar", 3)]), show([n(1, "gondola"), n(2, "gondola", 4, 1)]), show([])],
        [["(1):2", "unfinished(2):1 3"], ["(1):1"], ["(2):1 2"], ["(2):1+2"], []]);
      const many = [n(1, "tbar"), n(2, "gondola"), n(3, "fixedGrip"), n(4, "gondola", 0, 2), n(5, "fixedGrip"), n(6, "detachable"), n(7, "fixedGrip"), n(8, "detachable"), n(9, "")];
      eq("T-sect.2 nine finished lifts of several types: one part per type, a lift without a type is not lost; eight, or one type, stay one list",
        [show(many).length, show(many).join(" ").replace(/[^0-9+ ]/g, " ").split(/[ +]+/).filter(Boolean).length, show(many)[show(many).length - 1], show(many.slice(0, 8)).length, show(many.map((r, i) => n(i + 1, "tram"))).length],
        [5 + 0, 9 + 5, "(1):9", 1, 1]);
      const st = fs.readFileSync(path.join(srcDir, "hub", "hubState.ts"), "utf8"), open = /lifts: "([^"]+)"/.exec(st)[1].split(",");
      eq("T-sect.3 a list of up to twelve lifts starts with every part open", R.liftSections(many.concat(n(10, "tram", 4), n(11, "tram"))).map((s) => s.id).filter((id) => id !== "" && !open.includes(id)), []);
    }
    const summer = { type: "gondola", sights: true, capacityPerHour: 2400 }, plain = { type: "gondola", sights: false, capacityPerHour: 2400 };
    eq("T-mid.3 a gondola with a mid station runs for sightseers in summer, like a tram; another gondola does not",
      [R.runsInSummer(summer), R.runsInSummer(plain), R.runsInSummer(null), R.liftRidersSightseeing(true, summer), R.liftRidersSightseeing(false, summer),
        R.capacityInRiders([summer], true), R.capacityInRiders([summer, plain], true)],
      [true, false, false, true, false, true, false]);
    const money = { costRunning: 5000, costClosed: 500 }, low = (x) => at(2, 0, Object.assign({ summer: 1 }, money, x)), up = (x) => at(1, 2, Object.assign({ summer: -1 }, money, x));
    const pair = (a, b) => R.summerPairCost(a, [b, a]);
    eq("T-mid.4 the summer cost of both lifts: running or standing; none for an unfinished one, the upper lift, or a lift without a mid station",
      [pair(low({ sights: true }), up({ sights: true })), pair(low({ summer: 0 }), up()).now, pair(low({ sights: false }), up({ sights: true })).now, pair(low(), up({ costRunning: -1 })),
        R.summerPairCost(up(), [up(), low()]), R.summerPairCost(low({ summer: -1 }), [low()])],
      [{ now: 10000, running: 10000, closed: 1000 }, 1000, 5500, null, null, null]);
  }
  const lone = (rows) => R.loneStations(rows);
  eq("T8.9 loneStations", [lone([lift(4, 4, { hasTop: false }), lift(4, 4, { hasBase: false })]), lone([lift(4, 4, { hasTop: false }), lift(0, 0)]),
    lone([lift(4, 3, { hasBase: false })]), lone(null)],
    [{ base: true, top: true }, { base: true, top: false }, { base: false, top: true }, { base: false, top: false }]);
  eq("T8.10 partnerPlaced", [R.partnerPlaced(lift(4, 4, { hasTop: false }), { base: true, top: true }), R.partnerPlaced(lift(4, 4, { hasTop: false }), { base: true, top: false }),
    R.partnerPlaced(lift(4, 4, { hasBase: false }), { base: true, top: false }), R.partnerPlaced(lift(0, 0), { base: true, top: true })],
    [true, false, true, false]);
  // A complete, powered lift billed reduced reads "no open run" (Running 0, ChairsStopped 2), one the player closed says so, power or not.
  eq("T8.11 liftCostReason", [lift(0, 0, { billedReduced: false }), lift(1, 0, { billedReduced: true }), lift(3, 2, { billedReduced: true }),
    lift(4, 3, { billedReduced: true }), lift(0, 0, { billedReduced: true }), lift(2, 1, { billedReduced: true }),
    lift(0, 0, { billedReduced: true, billedClosed: true }), lift(1, 0, { billedReduced: true, billedClosed: true })].map(R.liftCostReason),
    [null, "noPower", "sectionMissing", "unfinished", "noOpenRun", "noOpenRun", "closedByYou", "closedByYou"]);

  {
    const bill = (why, service, night, more = {}) => R.liftCostFullClosed({ billedReduced: false, costClosed: 300, ...more }, why, service, night);
    const { Player, Night } = BIND.LIFT_CLOSED_WHY, { Closing, Closed } = BIND.LIFT_SERVICE;
    eq("T8.12 liftCostFullClosed: closed by the player at night and still billed in full; not by day, with riders, at the tenth, unfinished or closed for the night alone",
      [bill(Player, Closed, true), bill(Player, Closed, false), bill(Player, Closing, true), bill(Player, Closed, true, { billedReduced: true }),
        bill(Player, Closed, true, { costClosed: -1 }), bill(Night, Closed, true)], [true, false, false, false, false, false]);
  }

  // T9 ski days: the state line, its tooltip and the walk count.
  const sd = (state, limit = 0, extra = {}) => Object.assign({ skiDaysState: state, skiDaysLimit: limit, skiDaysCap: 154 }, extra);
  eq("T9.1 skiDayLine states", [0, 1, 2, 3, 4, 5, 7, 99].map((s) => R.skiDayLine(sd(s))), ["unknown", "off", "signOff", "noRun", "noLodge", "night", "full", "unknown"]);
  eq("T9.2 skiDayLine room by limit", [R.skiDayLine(sd(6, 1)), R.skiDayLine(sd(6, 2)), R.skiDayLine(sd(6, 3)), R.skiDayLine(sd(6, 0)), R.skiDayLine(null)], ["roomRuns", "roomLodges", "roomParking", "room", "unknown"]);
  eq("T9.2b skiDayRoomLeft", [R.skiDayRoomLeft({ skiDaysCap: 480, skiDaysNow: 310 }), R.skiDayRoomLeft({ skiDaysCap: 310, skiDaysNow: 310 }), R.skiDayRoomLeft({ skiDaysCap: 300, skiDaysNow: 310 }),
    R.skiDayRoomLeft({ skiDaysCap: -1, skiDaysNow: 310 }), R.skiDayRoomLeft({ skiDaysCap: 480, skiDaysNow: -1 }), R.skiDayRoomLeft(null)], [170, 0, 0, -1, -1, -1]);
  eq("T9.3 skiDayWalk", [R.skiDayWalk({ skiDaysSent: 52, skiDaysSentCar: 41, skiDaysSentNoCar: 3 }), R.skiDayWalk({ skiDaysSent: 5, skiDaysSentCar: 4, skiDaysSentNoCar: 3 }),
    R.skiDayWalk({ skiDaysSent: -1, skiDaysSentCar: -1, skiDaysSentNoCar: -1 }), R.skiDayWalk(null)], [8, 0, -1, -1]);
  eq("T9.4 skiDayTip", [R.skiDayTip(sd(1)), R.skiDayTip(sd(4)), R.skiDayTip(sd(6, 1)), R.skiDayTip(sd(7, 2)), R.skiDayTip(sd(5)), R.skiDayTip(sd(6, 0)), R.skiDayTip(sd(6, 3)), R.skiDayTip(sd(7, 3))],
    ["off", "noLodge", "runs", "lodges", null, null, "parking", "parking"]);
  // 1.1 L2 + L3: SKI_DAY_LIMIT.Lifts (4) = the lifts' seats a day bind; an unknown limit (9) stays the generic room line, no tip
  eq("T9.5 skiDayLine / skiDayTip lifts", [R.skiDayLine(sd(6, 4)), R.skiDayTip(sd(6, 4)), R.skiDayTip(sd(7, 4)), R.skiDayLine(sd(6, 9)), R.skiDayTip(sd(6, 9))],
    ["roomLifts", "lifts", "lifts", "room", null]);
  eq("T9.5b after sunset the lit trails are the limit: the tip says so, not in the night, and not for another limit",
    [sd(7, 1, { dark: true, outOfHours: false }), sd(6, 1, { dark: true, outOfHours: false }), sd(7, 1, { dark: true, outOfHours: true }), sd(7, 1, { dark: false }), sd(7, 2, { dark: true, outOfHours: false })].map(R.skiDayTip),
    ["dark", "dark", "runs", "runs", "lodges"]);
  // r23/hub (contract 92): Cut off (8) = avalanche debris on the area's road; its own line and tip, whatever the limit
  eq("T9.6 skiDayLine / skiDayTip cut off", [R.skiDayLine(sd(8)), R.skiDayTip(sd(8)), R.skiDayLine(sd(8, 2)), R.skiDayTip(sd(8, 3))],
    ["cutOff", "cutOff", "cutOff", "cutOff"]);
  // r23/hub: the sweep line's form (one trail open: "swept" / "not swept"; else "N of M") and the street name as vanilla renders it
  eq("T9.7 sweepLine", [R.sweepLine(1, 1), R.sweepLine(0, 1), R.sweepLine(4, 5), R.sweepLine(0, 5)], ["one", "none", "count", "count"]);
  const tr = (id) => ({ "Assets.STREET_NAME:7": "Maple", "Assets.ROAD_TYPE[Street]": "Street", "Assets.NAMED_ROAD": "{NAME} {TYPE}" })[id] ?? null;
  eq("T9.8 entityNameText", [
    R.entityNameText({ __Type: "names.CustomName", name: "Maple Road" }, tr),
    R.entityNameText({ __Type: "names.LocalizedName", nameId: "Assets.STREET_NAME:7" }, tr),
    R.entityNameText({ __Type: "names.FormattedName", nameId: "Assets.NAMED_ROAD", nameArgs: { NAME: "Assets.STREET_NAME:7", TYPE: "Assets.ROAD_TYPE[Street]" } }, tr),
    R.entityNameText({ __Type: "names.LocalizedName", nameId: "Assets.UNKNOWN" }, tr),
    R.entityNameText(null, tr), R.entityNameText({ __Type: "other" }, tr)],
    ["Maple Road", "Maple", "Maple Street", "Assets.UNKNOWN", "", ""]);

  // T10 ticket price line: the price factor. T10.1's table is also ResortBatch HubRulesTests H17 (the C# half, on factors).
  const prices = [0, 5, 40, 45, 80, 100, 120, 150, 200, 220, 260];
  // priceFactor / priceFactorPct take a tolerance (default 0), so every row calls them through an arrow.
  const pf = (p) => R.priceFactor(p), pfp = (p) => R.priceFactorPct(p);
  eq("T10.1 priceFactor table", prices.map(pf), [1, 1, 1, 0.975, 0.8, 0.7, 0.6, 0.45, 0.2, 0.1, 0]);
  eq("T10.2 unknown price (priceFactor, priceFactorPct)", [[-1, -5, NaN, Infinity].map(pf), [-1, -5, NaN, Infinity].map(pfp)],
    [[-1, -1, -1, -1], [-1, -1, -1, -1]]);
  eq("T10.3 price constants", [R.PRICE_FULL_AT, R.PRICE_SPAN, R.PRICE_MAX, R.PRICE_NO_EFFECT_MAX], [240, 200, 500, 40]);
  eq("T10.4 priceFactorPct table (45 rounds half up)", prices.map(pfp), [100, 100, 100, 98, 80, 70, 60, 45, 20, 10, 0]);
  eq("T10.6 hubPrice", [R.hubPrice({ known: true, ticketPrice: 40 }), R.hubPrice({ known: true, ticketPrice: 0 }),
    R.hubPrice({ known: false, ticketPrice: 0 }), R.hubPrice({ known: true, ticketPrice: -3 }), R.hubPrice(null)],
    [40, 0, -1, -1, -1]);

  // T11 trip-planner note.
  const tp = (tripPlanner, tripPlannerBlocksSkiDays) => Object.assign({}, BIND.FALLBACK.city, { known: true, tripPlanner, tripPlannerBlocksSkiDays });
  eq("T11.1 tripPlannerNote fallback city", R.tripPlannerNote(BIND.FALLBACK.city), "none");
  eq("T11.2 known mod", R.tripPlannerNote(tp("Realistic PathFinding", false)), "known");
  eq("T11.3 known mod blocks ski days", R.tripPlannerNote(tp("Realistic Trips", true)), "knownOff");
  eq("T11.4 unknown", R.tripPlannerNote(tp("?", false)), "unknown");
  eq("T11.5 unknown blocks ski days", R.tripPlannerNote(tp("?", true)), "unknownOff");
  eq("T11.6 empty label", R.tripPlannerNote(tp("", true)), "none");
  eq("T11.7 no city, no field", [null, { tripPlanner: undefined }].map(R.tripPlannerNote), ["none", "none"]);
  eq("T11.8 TRIP_PLANNER_UNKNOWN", BIND.TRIP_PLANNER_UNKNOWN, "?");

  const META = ITEMS.BUILD_ITEMS;
  const sent = (...ids) => ids.map((id) => item({ id }));
  // T12 (r25 hubbuild) the build half's families over the real buildItems.ts BUILD_ITEMS. The lift-type and lodge-tier choices are gone:
  // every sent item of a complete lift type is drawn, in its type's family.
  const sorted = (s) => [...s].sort();
  const FG_ONLY = sent("sign", "lodge", "baseStation", "topStation", "lift", "runNatural", "runGroomed", "runSnowmaking", "runNight");
  const DQ = ["baseStationDetachable", "topStationDetachable", "liftDetachable"];
  const GD = ["baseStationGondola", "topStationGondola", "liftGondola"];
  eq("T12.2 FG-only city: eight tiles (r28: the sign has none)", sorted(R.visibleIds(FG_ONLY, META)),
    ["baseStation", "lift", "lodge", "runGroomed", "runNatural", "runNight", "runSnowmaking", "topStation"]);
  const TWO_LODGES = FG_ONLY.concat(sent("lodgeMid"));
  eq("T12.4 T114: every sent tier drawn", [R.visibleIds(TWO_LODGES, META).has("lodge"), R.visibleIds(TWO_LODGES, META).has("lodgeMid")], [true, true]);
  const FG_DQ = FG_ONLY.concat(sent(...DQ));
  eq("T12.10 two lift types: both visible, both in the ONE Lifts family (r28, DECISIONS 820)", [sorted(R.visibleIds(FG_DQ, META)).filter((x) => /Station|lift/.test(x)),
    R.familyOfItem("liftDetachable", META), R.familyOfItem("baseStation", META)],
  [["baseStation", "baseStationDetachable", "lift", "liftDetachable", "topStation", "topStationDetachable"], "lifts", "lifts"]);
  const HALF_DQ = FG_ONLY.concat(sent("baseStationDetachable", "topStationDetachable"));
  eq("T12.11 half-imported type (stations, no line): not complete", sorted(R.completeLiftTypes(HALF_DQ, META)), ["fixedGrip"]);
  eq("T12.12 ... and never drawn", [R.visibleIds(HALF_DQ, META).has("baseStationDetachable"), R.visibleIds(HALF_DQ, META).has("baseStation")], [false, true]);
  eq("T12.13 three lift types complete", sorted(R.completeLiftTypes(FG_DQ.concat(sent(...GD)), META)), ["detachable", "fixedGrip", "gondola"]);
  eq("T12.19 school and patrol huts are all drawn", sorted(R.visibleIds(FG_ONLY.concat(sent("school", "patrolHut", "patrolHQ")), META)).filter((x) => /school|patrol/.test(x)),
    ["patrolHQ", "patrolHut", "school"]);
  eq("T12.20 unknown ids and junk are ignored", sorted(R.visibleIds([null, { id: 7 }, item({ id: "runPowder" })].concat(FG_ONLY), META)), sorted(R.visibleIds(FG_ONLY, META)));
  // r25: the family rules (hubRules familyOfKind ... dotFamily)
  // r28 families (DECISIONS 820, 821; OOUX object map 4.1): ONE labeled row of 5, one Lifts family with a Type row, Safety (was Hazards)
  eq("T12.21 the five families, one row in this order", R.BUILD_FAMILIES, ["lifts", "trails", "lodges", "services", "safety"]);
  eq("T12.22 familyOfKind: runs -> trails, lodges -> lodges, depot / school -> services, patrol / shed / fence -> safety, the sign -> none (no tile)",
    ["run", "fence", "sign", "lodge", "depot", "school", "patrol", "shed", "weird", undefined].map((k) => R.familyOfKind(k)),
    ["trails", "safety", null, "lodges", "services", "services", "safety", "safety", null, null]);
  eq("T12.23 familyOfKind: stations and lines of every known lift type -> lifts; an unknown type has none",
    [R.familyOfKind("station", "fixedGrip"), R.familyOfKind("line", "detachable"), R.familyOfKind("station", "gondola"), R.familyOfKind("line", "tram"),
      R.familyOfKind("line", "funicular"), R.familyOfKind("station", "")], ["lifts", "lifts", "lifts", "lifts", null, null]);
  const famHas = (ids, extra) => sorted(R.familiesWithTiles(R.visibleIds(sent(...ids), META), META, extra));
  eq("T12.23b liftTiles: the lift first, the stations behind Parts", [R.liftTiles(DQ, false), R.liftTiles(DQ, true), R.liftTiles(["liftDetachable"], true), R.liftTiles([], true)],
    [["liftDetachable", "liftParts"], ["liftDetachable", "liftParts", "baseStationDetachable", "topStationDetachable"], ["liftDetachable"], []]);
  eq("T12.24 familiesWithTiles: drawn items, plus the tool tiles' Trails (the sign adds no family)", [famHas(["sign", "baseStation", "topStation", "lift"], []),
    famHas(["sign", "lodge", "baseStation", "topStation", "lift"], ["trails"]), famHas(["sign"], []), famHas([], [])], [["lifts"], ["lifts", "lodges", "trails"], [], []]);
  const HAS = new Set(["lifts", "trails", "lodges"]);
  eq("T12.25 familyOfNext: lodge -> lodges, run -> trails, lift -> lifts, sign / done / unlinked -> none (the Start card holds the sign)",
    ["sign", "lodge", "run", "lift", "done", "unlinked"].map((n) => R.familyOfNext(n, HAS)), [null, "lodges", "trails", "lifts", null, null]);
  eq("T12.26 familyOfNext lift without lift tiles: still lifts (no first-lift-family pick left)", R.familyOfNext("lift", new Set(["trails"])), "lifts");
  eq("T12.27 effectiveFamily: remembered with tiles > the NEXT step's > the first with tiles > \"\"",
    [R.effectiveFamily("lodges", "run", HAS), R.effectiveFamily("safety", "run", HAS), R.effectiveFamily("", "done", HAS), R.effectiveFamily("", "sign", HAS),
      R.effectiveFamily("hazards", "lift", HAS), R.effectiveFamily("chairlift", "lodge", HAS), R.effectiveFamily("trails", "run", new Set())],
    ["lodges", "trails", "lifts", "lifts", "lifts", "lodges", ""]);
  const VIS = R.visibleIds(FG_DQ, META);
  eq("T12.28 dotFamily: a drawn tile's family; not drawn or none -> null", [R.dotFamily("liftDetachable", VIS, META), R.dotFamily("school", VIS, META),
    R.dotFamily(null, VIS, META), R.dotFamily("runGroomed", VIS, META), R.dotFamily("sign", R.visibleIds(FG_ONLY, META), META)], ["lifts", null, null, "trails", null]);
  // r28 F1: the ONE Lifts family stands for one type (the lit one > the remembered one > the first complete type), the Type row's chips
  // start the same role in another type, and the row locks while a line is drawn (a type change would drop it: LiftLineToolSystem.TryActivate)
  eq("T12.29 liftTileType: the lit type > the remembered type > the first complete type in LIFT_TYPE_IDS order > none",
    [R.liftTileType(["fixedGrip", "gondola"], "gondola", "fixedGrip"), R.liftTileType(["fixedGrip", "gondola"], null, "gondola"),
      R.liftTileType(["gondola", "fixedGrip"], null, ""), R.liftTileType(["gondola", "tram"], null, "fixedGrip"), R.liftTileType(["gondola"], "tram", "detachable"),
      R.liftTileType([], "gondola", "gondola")], ["gondola", "gondola", "fixedGrip", "gondola", "gondola", null]);
  eq("T12.30 liftItemOfType: the same role in another type (base, top, line); a type without it -> none",
    [R.liftItemOfType(META, "base", "gondola"), R.liftItemOfType(META, "top", "fixedGrip"), R.liftItemOfType(META, "line", "tram"),
      R.liftItemOfType(META, "line", "detachable"), R.liftItemOfType(META, "base", "funicular")],
    ["baseStationGondola", "topStation", "liftTram", "liftDetachable", null]);
  eq("T12.31 liftTypeLocked: the Type row is locked while the running lift tool has its type from a standing station (typeFree false)",
    [[true, true], [true, false], [false, false]].map(([on, free]) => R.liftTypeLocked(on, free)), [false, true, false]);
  {
    const strip = fs.readFileSync(path.join(srcDir, "hub", "BuildStrip.tsx"), "utf8");
    const dock = fs.readFileSync(path.join(srcDir, "hub", "BuildDock.tsx"), "utf8");
    const state = fs.readFileSync(path.join(srcDir, "hub", "hubState.ts"), "utf8");
    eq("T12.32 the Lifts tiles: one type (liftTileType over liftTypeLast$), the remembered type follows the lit lift item, the Type row reads the same role per type",
      [/export const liftTypeLast\$ = bindLocalValue<string>\(""\)/.test(state), strip.includes("const liftType = liftTileType(liftTypes, activeLiftType, liftLast);"),
        strip.includes("(!isLiftItem(e.id) || liftTypeOf(e.id) === liftType)"),
        strip.includes("if (activeLiftType && liftTypeLast$.value !== activeLiftType) liftTypeLast$.update(activeLiftType);"),
        strip.includes('tool === "liftLine" && !activeEntry ? liftRoleItems("line")')],
      [true, true, true, true, true]);
    eq("T12.33 the Type row: label Type, chips read LIFT_TYPE, the lit chip does nothing, the others launch their item; locked while a standing station gives the type; a station's row is never locked",
      [dock.includes('key: "type", label: t(HUB_LOC.dockType), wide: true'), dock.includes("label: LIFT_TYPE[type] ? t(LIFT_TYPE[type]) : type, on, disabled: locked && !on"),
        dock.includes("onSelect: () => { if (!on) hubTriggers.launch(s.id); }"), dock.includes("typeCell(types, lit, liftTypeLocked(line.active, line.typeFree), t)") &&
          dock.includes("liftTypeChip(active ? active.id : null, types.map((s) => [s.id, buildMeta(s.id)?.liftType ?? \"\"] as const), line.active ? line.type : \"\")"),
        dock.includes("typeCell(siblings, active.id, false, t)")],
      [true, true, true, true, true]);
  }
  // T12.34 (r31, contract 95) the key-opened lift tool lights the Type chip of liftLine.type: none before the base (the tool takes any
  // station), the base's type after it; a lit build item (a tile, a lift's Edit) wins. The Lifts tiles follow the same type.
  {
    const chips = [["lift", "fixedGrip"], ["liftDetachable", "detachable"], ["liftGondola", "gondola"], ["liftTram", "tram"], ["liftTbar", "tbar"]];
    const strip = fs.readFileSync(path.join(srcDir, "hub", "BuildStrip.tsx"), "utf8");
    eq("T12.34 liftTypeChip: the lit item, else the chip of the tool's type, else none; BuildStrip's lift type falls back to liftLine.type",
      [R.liftTypeChip(null, chips, ""), R.liftTypeChip(null, chips, "detachable"), R.liftTypeChip("liftGondola", chips, "detachable"),
        R.liftTypeChip(null, chips, "tbar"), R.liftTypeChip(null, chips, "unknown"), R.liftTypeChip(null, [], "gondola"),
        strip.includes(": d?.liftLine.active && d.liftLine.type ? d.liftLine.type : null;")],
      [null, "liftDetachable", "liftGondola", "liftTbar", null, null, true]);
  }
  // T12.35 six tiles (HUB_TILES). History has no tile and no header button: the status line opens it, and the season page has a row that does.
  // The Overview's tile stays lit on the pages behind it. HUB_VIEWS keeps its order (same indices).
  {
    const state = fs.readFileSync(path.join(srcDir, "hub", "hubState.ts"), "utf8");
    const tilesTs = fs.readFileSync(path.join(srcDir, "hub", "ViewTiles.tsx"), "utf8");
    const header = fs.readFileSync(path.join(srcDir, "hub", "HubHeader.tsx"), "utf8");
    const histTsx = fs.readFileSync(path.join(srcDir, "hub", "HistoryView.tsx"), "utf8");
    const statusTsx = fs.readFileSync(path.join(srcDir, "hub", "StatusBlock.tsx"), "utf8");
    const seasonTsx = fs.readFileSync(path.join(srcDir, "hub", "SeasonView.tsx"), "utf8");
    eq("T12.35 six view tiles; the status line opens the History view at its first page, Today on the mountain (then a page break), the season page and a record's news open it at the charts; the header has words, no History button",
      [state.includes('export const HUB_VIEWS: readonly HubView[] = ["overview", "runs", "lifts", "buildings", "guests", "money", "history", "season", "attraction", "news"];'),
        state.includes('export const HUB_TILES: readonly HubView[] = HUB_VIEWS.filter((v) => v !== "history" && v !== "season" && v !== "attraction" && v !== "news");'),
        tilesTs.includes("{HUB_TILES.map((v) => {"), tilesTs.includes("HUB_VIEWS.map"),
        seasonTsx.includes('onSelect={() => { historyBack$.update("season"); historyToday$.update(false); view$.update("history"); }}'), seasonTsx.includes("<HistoryLink t={t} />"),
        tilesTs.includes('(view === "attraction" || view === "season" || view === "history" || view === "news")'), !/tileHistory|historyBack|IconLegend/.test(header),
        histTsx.indexOf("{dayFirst && <TodayCard />}") >= 0 && histTsx.indexOf("<TodayCard />") < histTsx.indexOf("{dayFirst && todayBreak && <div className={styles.pageBreak} />}") &&
          histTsx.indexOf("<div className={styles.pageBreak} />") < histTsx.indexOf("<PagePart name={t(HUB_LOC.pageHistoryGuests)} />"),
        statusTsx.includes('if (view === "history" && dayFirst) { view$.update(historyBack$.value); return; }') && statusTsx.includes("historyToday$.update(true);") &&
          statusTsx.includes('const todayOpen = todayOk && view === "history" && dayFirst;') && fs.readFileSync(path.join(srcDir, "hub", "NewsView.tsx"), "utf8").includes('toggleFold("history", "records"); historyToday$.update(false);'),
        header.includes("{t(HUB_LOC.mapOpen)}")],
      [true, true, true, false, true, true, true, true, true, true, true]);
  }
  // T12.36 (r32) the header's map button is lit while the trail map is open: it reads trailMap.open (useTrailMapOpen), the same signal
  // that decides its click (open or close), so a hotkey open or a close from the map itself lights or clears it too. No new binding.
  {
    const header = fs.readFileSync(path.join(srcDir, "hub", "HubHeader.tsx"), "utf8");
    const mapTsx = fs.readFileSync(path.join(srcDir, "hub", "TrailMap.tsx"), "utf8");
    eq("T12.36 the map header button is lit from trailMap.open",
      [header.includes("cx(styles.headerWords, mapOpen && styles.buttonOn)} selected={mapOpen}") && header.includes("onSelect={() => hubTriggers.trailMapOpen(!mapOpen)}"), header.includes("const mapOpen = useTrailMapOpen();"),
        mapTsx.includes("return !!useValue(trailMap$).open;")],
      [true, true, true]);
  }
  // T13 price tolerance (C# SkiDayRules.PriceFactor(price, tolerance)). ResortBatch SkiDayTests holds the C# half.
  eq("T13.1 priceFactor(price, tolerance)", [[80, 0], [80, 20], [80, 40], [200, 40], [250, 40], [0, 40], [200, 0]].map(([p, t]) => R.priceFactor(p, t)),
    [0.8, 0.9, 1, 0.4, 0.15, 1, 0.2]);
  eq("T13.2 priceFactorPct(price, tolerance)", [[80, 0], [80, 20], [80, 40], [200, 40], [250, 40]].map(([p, t]) => R.priceFactorPct(p, t)), [80, 90, 100, 40, 15]);
  eq("T13.3 a bad tolerance reads 0", [R.priceFactor(80, -20), R.priceFactor(80, NaN), R.priceFactorPct(80, Infinity)], [0.8, 0.8, 80]);
  eq("T13.4 priceFullWith", [R.priceFullWith(40), R.priceFullWith(20), R.priceFullWith(0), R.priceFullWith(-5)], [80, 60, 40, 40]);

  // T14 band rows 23-25, ids, lift types, receipt and money helpers.
  eq("T14.0 code 46, a traffic jam: a warning with the card's words, the click goes to the stop", [[0, 1, 3].map((detail) => R.problemVariant(P(A, BIND.PROBLEM.BusTraffic, 2, { detail }))),
    R.problemClick(P(A, 46, 2)), R.problemIcon(P(A, 46, 2)).tone], [["busTraffic", "busTrafficStuck", "busTrafficAllStuck"], "sign", "warn"]);
  eq("T14.1 codes 23-25 variants", [23, 24, 25].map((c) => R.problemVariant(P(A, c, c === 23 ? 2 : 1))), ["mixedLiftTypes", "summitLodgeNotLiftServed", "schoolNoGreenRun"]);
  eq("T14.2 codes 23-25 clicks", [23, 24, 25].map((c) => R.problemClick(P(A, c, 1))), ["lift", "sign", "sign"]);
  eq("T14.3 kept in the band, C# order; the mixed row's line item is the dot",
    [R.bandRowsOf([P(A, 23, 2, { buildItem: "liftDetachable" }), P(A, 24, 1, { count: 1 }), P(A, 25, 1)], A).map((p) => p.code),
      R.dotItem([P(A, 23, 2, { buildItem: "liftDetachable" })], A, true)], [[23, 24, 25], "liftDetachable"]);
  eq("T14.4 isBuildItemId: all 39 ids", BIND.BUILD_ITEM_IDS.filter((id) => R.isBuildItemId(id)).length, 39); // includes runCatTrack, safetyFence, ropeLine, busDepot, the 3 sheds, the 2 operations buildings and the avalanche cannon
  eq("T14.5 isBuildItemId: strangers", ["lift2", "", null, "Lodge", "liftCable"].map((id) => R.isBuildItemId(id)), [false, false, false, false, false]);
  eq("T14.6 liftTypesOf", [R.liftTypesOf([{ type: "fixedGrip" }, { type: "fixedGrip" }, { type: "" }, { type: "detachable" }, {}]), R.liftTypesOf(null)],
    [["fixedGrip", "detachable"], []]);
  eq("T14.7 receiptPartsVariant", [R.receiptPartsVariant({ schoolValue: 12 }), R.receiptPartsVariant({ schoolValue: 0 }), R.receiptPartsVariant({ schoolValue: -1 }),
    R.receiptPartsVariant({}), R.receiptPartsVariant(null)], ["school", "plain", "plain", "plain", "plain"]);
  // 1.1 T355c: the terrain park term joins the parts line while parkValue > 0
  eq("T14.7b receiptPartsVariant parks", [R.receiptPartsVariant({ schoolValue: 12, parkValue: 16 }), R.receiptPartsVariant({ schoolValue: 0, parkValue: 8 }),
    R.receiptPartsVariant({ schoolValue: 0, parkValue: 0 }), R.receiptPartsVariant({ schoolValue: 12, parkValue: 0 })], ["schoolParks", "parks", "plain", "school"]);
  // 1.1 T355c critique v1 M6: a park's "not counted" reason (closed first, then no lift; none while nothing stands, off or empty); L14: maxed at 24
  const pk = (o) => Object.assign({ park: true, parkFeatures: 5, parkStanding: 4, served: true }, o);
  eq("T14.7c parkUncounted", [R.parkUncounted(pk({}), 2), R.parkUncounted(pk({ served: false }), 2), R.parkUncounted(pk({ served: false }), 0),
    R.parkUncounted(pk({}), 0), R.parkUncounted(pk({ parkStanding: 0, served: false }), 2), R.parkUncounted(pk({ park: false, served: false }), 0),
    R.parkUncounted(pk({ parkFeatures: 0 }), 0), R.parkUncounted(null, 2)],
    [null, "trailParkUncountedNoLift", "trailParkUncountedClosed", "trailParkUncountedClosed", null, null, null, null]);
  // A T-bar at a counted park: its 4 points join the parks' row, not the parks' cap.
  eq("T14.7e parkScore: the parks and the T-bar's bonus in one row; -1 without a result; the cap reads the parks alone",
    [R.parkScore({ parkValue: 12, parkLiftValue: 4 }), R.parkScore({ parkValue: 12, parkLiftValue: 0 }), R.parkScore({ parkValue: 12 }), R.parkScore(null),
      R.receiptMaxed({ parkValue: 24, parkLiftValue: 4 }, "parks"), R.receiptMaxed({ parkValue: 20, parkLiftValue: 4 }, "parks")],
    [16, 12, 12, -1, true, false]);
  {
    const over = fs.readFileSync(path.join(srcDir, "hub", "AttractionView.tsx"), "utf8"), table = fs.readFileSync(path.join(srcDir, "hub", "LiftTable.tsx"), "utf8");
    const dock = fs.readFileSync(path.join(srcDir, "hub", "BuildDock.tsx"), "utf8"), tiles = fs.readFileSync(path.join(srcDir, "hub", "buildTiles.tsx"), "utf8");
    eq("T14.7f every T-bar text stands behind a T-bar: a lift of the type, the bonus",
      [over.includes("l.parkLiftValue > 0 && t(HUB_LOC.receiptTipParkLift)"),
        table.includes('row.type === "tbar" && t(HUB_LOC.liftTBarStorm)'), dock.includes('tip: type === "tbar" ? t(HUB_LOC.buildShortTBar) : undefined'),
        tiles.includes('liftType === "tbar" ? HUB_LOC.buildShortTBar : null')], [true, true, true, true]);
  }
  eq("T14.7d receiptMaxed parks at the cap 24", [R.receiptMaxed({ parkValue: 24 }, "parks"), R.receiptMaxed({ parkValue: 20 }, "parks"), R.PARK_SCORE_CAP],
    [true, false, 24]);
  eq("T14.8 lodgeSpendShown", [R.lodgeSpendShown({ lodgeSpendMonth: 150 }), R.lodgeSpendShown({ lodgeSpendMonth: 0 }), R.lodgeSpendShown({ lodgeSpendMonth: -1 }),
    R.lodgeSpendShown(null)], [true, false, false, false]);
  // The pass rows show while the share is above 0 or a pass sold / a holder skied.
  const pl = (o) => Object.assign({ passesSoldSeason: 0, passHoldersThisMonth: 0, passHoldersLastMonth: 0 }, o);
  eq("T15.1 passesShown", [R.passesShown(pl({}), { passShare: 50 }), R.passesShown(pl({}), { passShare: 0 }), R.passesShown(pl({ passesSoldSeason: 3 }), { passShare: 0 }),
    R.passesShown(pl({ passHoldersThisMonth: 4 }), { passShare: 0 }), R.passesShown(pl({ passHoldersLastMonth: 1 }), { passShare: 0 }),
    R.passesShown(pl({ passesSoldSeason: -1, passHoldersThisMonth: -1, passHoldersLastMonth: -1 }), { passShare: 0 }), R.passesShown(null, { passShare: 50 })],
    [true, false, true, true, true, false, false]);
  // T16 lessons, the pre-season sale and the city-income estimate rows.
  eq("T16.1 lessonsShown", [R.lessonsShown({ lessonsThisMonth: 3, lessonsLastMonth: 0 }), R.lessonsShown({ lessonsThisMonth: 0, lessonsLastMonth: 5 }),
    R.lessonsShown({ lessonsThisMonth: 0, lessonsLastMonth: 0 }), R.lessonsShown({ lessonsThisMonth: -1, lessonsLastMonth: -1 }), R.lessonsShown(null)],
    [true, true, false, false, false]);
  eq("T16.2 presaleShown", [R.presaleShown({ passesPreSeason: 12 }), R.presaleShown({ passesPreSeason: 0 }), R.presaleShown({ passesPreSeason: -1 }),
    R.presaleShown(null)], [true, false, false, false]);
  eq("T16.3 cityIncomeShown", [R.cityIncomeShown({ cityIncomeEst: 4200 }, { tourismOverhaul: false }), R.cityIncomeShown({ cityIncomeEst: 0 }, { tourismOverhaul: false }),
    R.cityIncomeShown({ cityIncomeEst: -1 }, { tourismOverhaul: false }), R.cityIncomeShown({ cityIncomeEst: 4200 }, { tourismOverhaul: true }),
    R.cityIncomeShown(null, { tourismOverhaul: false })], [true, true, false, true, false]);
  // T226 / T225 (contract 50): the Overview tourism group.
  eq("T16.4 touristSpendingDrawn: the city-income estimate alone (never added to the net), only where that row is drawn and never as 0",
    [R.touristSpendingDrawn({ netMonth: 138600, cityIncomeEst: 390000 }, { tourismOverhaul: false }), R.touristSpendingDrawn({ netMonth: -5000, cityIncomeEst: 2000 }, { tourismOverhaul: false }),
      R.touristSpendingDrawn({ netMonth: 138600, cityIncomeEst: -1 }, { tourismOverhaul: false }), R.touristSpendingDrawn({ netMonth: 138600, cityIncomeEst: 390000 }, { tourismOverhaul: true }),
      R.touristSpendingDrawn(null, { tourismOverhaul: false }), R.touristSpendingDrawn({ netMonth: 138600, cityIncomeEst: 0 }, { tourismOverhaul: false }), R.touristSpendingDrawn({ netMonth: 138600, cityIncomeEst: 0.4 }, { tourismOverhaul: false })], [390000, 2000, null, 390000, null, null, null]);
  eq("T16.5 hotelShown", [R.hotelShown({ hotelGuests: 0 }), R.hotelShown({ hotelGuests: 1240 }), R.hotelShown({ hotelGuests: -1 }), R.hotelShown({}), R.hotelShown(null)],
    [true, true, false, false, false]);
  eq("T16.6 bonusCapped", [R.bonusCapped({ tourismBonusCapPct: 10, tourismBonusSumPct: 12.5 }), R.bonusCapped({ tourismBonusCapPct: 10, tourismBonusSumPct: 10 }),
    R.bonusCapped({ tourismBonusCapPct: 0, tourismBonusSumPct: 7 }), R.bonusCapped({ tourismBonusCapPct: 10, tourismBonusSumPct: 2.9 })], [true, false, false, false]);
  eq("T16.7 bonusParts: 2 % base, 0.25 % per lift line and lodge point, 1 % a star, only for a qualifying area",
    [R.bonusParts({ bonusPct: 5.63, bonusSizePct: 3.25, bonusLiftLines: 2, bonusTierPoints: 3, bonusStars: 3, bonusOpenSharePct: 90 }),
      R.bonusParts({ bonusPct: 0, bonusSizePct: 0, bonusLiftLines: 0, bonusTierPoints: 2, bonusStars: 0, bonusOpenSharePct: 100 }),
      R.bonusParts({ bonusPct: -1, bonusSizePct: -1, bonusLiftLines: -1, bonusTierPoints: -1, bonusStars: -1, bonusOpenSharePct: -1 }), R.bonusParts(null)],
    [{ base: 2, lifts: 0.5, lodges: 0.75, stars: 3, openPct: 90 }, { base: 0, lifts: 0, lodges: 0, stars: 0, openPct: 100 }, null, null]);
  {
    const cs = fs.readFileSync(path.join(__dirname, "..", "..", "SkiResortMod/Systems/TourismBonusRules.cs"), "utf8"), stars = fs.readFileSync(path.join(__dirname, "..", "..", "SkiResortMod/Systems/ResortStarRules.cs"), "utf8");
    eq("T16.8 the stars' part and the score bar's ticks are the C# numbers; 0 in the Options turns all of it off",
      [[R.BONUS_PER_STAR, R.BONUS_STARS_MAX], R.bonusMax({ tourismBonusCapPct: 10 }), R.bonusMax({ tourismBonusCapPct: 0 }), [0, 0, ...R.SCORE_TICKS]],
      [cs.match(/PerStarPct = ([\d.]+), StarsMaxPct = ([\d.]+);/).slice(1).map(Number), 15, 0, stars.match(/AttractionGoal = \{ ([\d, ]+) \}/)[1].split(",").map(Number)]);
    const area = (i, o) => Object.assign({ sign: { index: i, version: 1 }, planOnDefault: true, areaTicket: 100, passEarly: 600 }, o), here = area(1);
    const at = (...all) => R.passNotGoodAt(here, 600, [here, ...all]).map((l) => l.sign.index);
    eq("T16.9 passNotGoodAt: another area on the default plan whose pass costs over a quarter more; not one with a plan of its own, without tickets, or Not linked",
      [at(area(2, { passEarly: 750 }), area(3, { passEarly: 760 })), at(area(4, { passEarly: 1200, planOnDefault: false }), area(5, { passEarly: 1200, areaTicket: 0 }), area(0, { passEarly: 1200, sign: { index: 0, version: 0 } })),
        R.passNotGoodAt(area(1, { planOnDefault: false }), 600, [area(2, { passEarly: 1200 })]), R.passNotGoodAt(null, 600, []), R.PASS_MARGIN_PCT],
      [[3], [], [], [], Number(fs.readFileSync(path.join(__dirname, "..", "..", "SkiResortMod/Systems/SkiPassPlanRules.cs"), "utf8").match(/PoolPriceMarginPct = (\d+);/)[1])]);
  }

  // r25 hubbuild: the build half's eight families over the real BUILD_ITEMS table (the three tabs retired).
  const kindFams = {};
  for (const m of META) kindFams[m.id] = R.familyOfItem(m.id, META);
  const famCount = (f) => Object.values(kindFams).filter((x) => x === f).length;
  eq("T17.1 every one of the 39 items but the sign is in exactly one family, by kind", [Object.keys(kindFams).length, Object.values(kindFams).filter((x) => x === null).length], [39, 1]);
  eq("T17.1b the sign is in no family (r28 F4: the area list's New ski area row and the Start card launch it)", kindFams.sign, null);
  eq("T17.2 family sizes (r28): 15 lifts (3 roles x 5 types, ONE family), 5 trails items, 5 lodge tiers, 5 services, 8 safety (2 patrol, 3 shed widths, 2 fences, the avalanche cannon)",
    ["lifts", "trails", "lodges", "services", "safety"].map(famCount), [15, 5, 5, 5, 8]);
  eq("T17.2c Safety membership: Patrol hut, Patrol HQ, the shed widths, the fences, the avalanche cannon; Services keeps the bus stop, the bus station, the school, the grooming shed and the pump house",
    [META.filter((m) => kindFams[m.id] === "safety").map((m) => m.id), META.filter((m) => kindFams[m.id] === "services").map((m) => m.id)],
    [["patrolHut", "patrolHQ", "safetyFence", "ropeLine", "snowShed08", "snowShed16", "snowShed24", "avalancheCannon"], ["busDepot", "busStation", "school", "groomingShed", "pumpHouse"]]);
  // r25 + r24: the snow sheds sit in Hazards as ONE tile (the running width, else the last started, else 16 m) and the dock's Width row
  // switches the width (BuildDock.vanillaCells: one chip per sent width, a click launches it; labels BUILD_LABEL[snowShedNN]).
  {
    const SH = ["snowShed08", "snowShed16", "snowShed24"];
    const dockS = fs.readFileSync(path.join(srcDir, "hub", "BuildDock.tsx"), "utf8");
    const stripS = fs.readFileSync(path.join(srcDir, "hub", "BuildStrip.tsx"), "utf8");
    const textS = fs.readFileSync(path.join(srcDir, "hub", "hubText.ts"), "utf8");
    eq("T17.3c the snow sheds: kind shed, Safety, not a run item, their own build group of three, a Card icon each",
      [SH.map((id) => [META.find((m) => m.id === id).kind, kindFams[id], R.RUN_ITEMS.has(id)]), R.familyOfKind("shed"),
        ITEMS.BUILD_GROUPS.filter((g) => g.includes("snowShed08")).map((g) => g.join(",")), new Set(SH.map((id) => ITEMS.BUILD_ITEM_ICON[id])).size],
      [SH.map(() => ["shed", "safety", false]), "safety", [SH.join(",")], 3]);
    eq("T17.3d ONE shed tile: the running width, else the last started, else 16 m, else the first sent; none sent = none",
      [R.shedTileId(SH, null, null), R.shedTileId(SH, "snowShed24", "snowShed08"), R.shedTileId(SH, "lodge", "snowShed08"), R.shedTileId(["snowShed08", "snowShed24"], null, ""),
        R.shedTileId(SH, null, "gone"), R.shedTileId([], "snowShed16", null)],
      ["snowShed16", "snowShed24", "snowShed08", "snowShed08", "snowShed16", null]);
    eq("T17.3e the shed tile and its Width row: the strip filters to shedTileId, the dock's Width row has one chip per sibling width that launches it, the chips read the widths",
      [stripS.includes('(kindOf(e.id) !== "shed" || e.id === shedTile)'), dockS.includes('if (siblings.length > 1 && (kind === "shed" || kind === "fence")) {') && dockS.includes('cells.push({ key: shed ? "width" : "type", label: t(shed ? HUB_LOC.dockWidth : HUB_LOC.dockType), wide: true'),
        dockS.includes("siblings.map((s) => ({ key: s.id, label: t(BUILD_LABEL[s.id] ?? labelEntry(s.id)), on: s.id === active.id, onSelect: () => hubTriggers.launch(s.id) }))"),
        ['snowShed08: ["SkiResort.Hub.BUILD_LABEL[Shed08]", "8 m"]', 'snowShed16: ["SkiResort.Hub.BUILD_LABEL[Shed16]", "16 m"]', 'snowShed24: ["SkiResort.Hub.BUILD_LABEL[Shed24]", "24 m"]',
          'shed: ["SkiResort.Hub.BUILD_LABEL[Shed]", "Snow shed"]'].every((x) => textS.includes(x))],
      [true, true, true, true]);
    // The safety net and the rope line: ONE fence tile, the dock's Type row switches (the same code as the Width row above).
    const FE = ["safetyFence", "ropeLine"];
    eq("T17.3f the rope line: kind fence, Safety, not a run item, a Card icon of its own",
      [META.find((m) => m.id === "ropeLine").kind, kindFams.ropeLine, R.RUN_ITEMS.has("ropeLine"), new Set(FE.map((id) => ITEMS.BUILD_ITEM_ICON[id])).size],
      ["fence", "safety", false, 2]);
    eq("T17.3g ONE fence tile: the running fence, else the last started, else the safety net; the rope line not sent (no prefab) = the net alone; none sent = none",
      [R.fenceTileId(FE, null, ""), R.fenceTileId(FE, "ropeLine", "safetyFence"), R.fenceTileId(FE, "lodge", "ropeLine"), R.fenceTileId(["safetyFence"], null, "ropeLine"),
        R.fenceTileId(["ropeLine"], null, ""), R.fenceTileId([], "ropeLine", null)],
      ["safetyFence", "ropeLine", "ropeLine", "safetyFence", "ropeLine", null]);
    eq("T17.3h the strip filters to fenceTileId and remembers the fence started, the chips read Safety net / Rope line",
      [stripS.includes('(kindOf(e.id) !== "fence" || e.id === fenceTile)'), stripS.includes('kindOf(activeId) === "fence" && fenceLast$.value !== activeId) fenceLast$.update(activeId);'),
        ['safetyFence: ["SkiResort.Hub.BUILD_LABEL[SafetyNet]", "Safety net"]', 'ropeLine: ["SkiResort.Hub.BUILD_LABEL[RopeLine]", "Rope line"]'].every((x) => textS.includes(x))],
      [true, true, true]);
  }
  eq("T17.2b the cat track is a run item in Trails", [kindFams.runCatTrack, R.RUN_ITEMS.has("runCatTrack")], ["trails", true]);
  eq("T17.3a the Ski Bus Stop: kind depot, Services, in the lodges' build group", [META.find((m) => m.id === "busDepot").kind, kindFams.busDepot, R.familyOfKind("depot"),
    ITEMS.BUILD_GROUPS[0].includes("busDepot")], ["depot", "services", "services", true]);
  eq("T17.3 spot rows", [kindFams.sign, kindFams.lodgeGrand, kindFams.school, kindFams.patrolHQ, kindFams.liftTram, kindFams.topStationGondola, kindFams.runNight],
    [null, "lodges", "services", "safety", "lifts", "lifts", "trails"]);
  // The safety net fence (a net prefab drawn like a path) is a Safety tile of its own kind (r28, DECISIONS 821). It is not a run item.
  eq("T17.3b the safety fence: kind fence, Safety, not a run item, in the fences' group, its own style-E icon (SkiSafetyFenceCard.png: the hub card set since T210)",
    [META.find((m) => m.id === "safetyFence").kind, kindFams.safetyFence, R.RUN_ITEMS.has("safetyFence"), R.familyOfKind("fence"),
      ITEMS.BUILD_GROUPS.filter((g) => g.includes("safetyFence")).map((g) => g.length), ITEMS.BUILD_ITEM_ICON.safetyFence === "assetdb://global/0e897d5b08f9709ec85c012e572319b5"],
    ["fence", "safety", false, "safety", [2], true]);
  eq("T17.4 familyOfItem of an unknown id / null", [R.familyOfItem("nope", META), R.familyOfItem(null, META)], [null, null]);
  eq("T17.5 the Trails order (r28, r247): Trail, Trees, Planner; no Bowl or Cat track tile (Mode chips of the trail tool); the tool tiles Trees, Planner, Merge, Signs (r114, Safety)",
    [ITEMS.TRAILS_ORDER, Object.keys(ITEMS.TOOL_TILE_GLYPH)], [["runGroomed", "trees", "planner"], ["trees", "planner", "merge", "signs", "liftParts"]]);
  eq("T17.6 every family has an icon: a card or a glyph card; Lifts the chairlift line card, Safety the Patrol HQ card (no placeholder glyph)",
    [R.BUILD_FAMILIES.map((f) => !!ITEMS.FAMILY_ICON[f] !== !!ITEMS.FAMILY_GLYPH[f]), ITEMS.FAMILY_ICON.lifts === ITEMS.BUILD_ITEM_ICON.lift,
      ITEMS.FAMILY_ICON.safety === ITEMS.BUILD_ITEM_ICON.patrolHQ, Object.keys(ITEMS.FAMILY_GLYPH)], [R.BUILD_FAMILIES.map(() => true), true, true, []]);
  {
    // r28 F3, F4, F5 in the strip and the header: the Bowl is a Shape chip, the sign row in the area list, the Merge tile in Lodges
    const strip = fs.readFileSync(path.join(srcDir, "hub", "BuildStrip.tsx"), "utf8");
    const dock = fs.readFileSync(path.join(srcDir, "hub", "BuildDock.tsx"), "utf8");
    const header = fs.readFileSync(path.join(srcDir, "hub", "AreaList.tsx"), "utf8");
    const text = fs.readFileSync(path.join(srcDir, "hub", "hubText.ts"), "utf8");
    eq("T17.7a no Bowl tile; the Bowl chip keeps its logic (setDrawRun bowl 1); the bowl mode's dock tile is the Trail tile",
      [/bowlClick|BUILD_LABEL\.bowl/.test(strip), dock.includes('{ key: "bowl", label: t(HUB_LOC.drawShapeBowl), on: mode === "bowl", tip: t(HUB_LOC.trailBowlNote),\n          onSelect: () => hubTriggers.setDrawRun("bowl", 1) }'),
        strip.includes('case "trail": case "bowl": case "park": return trailEntry ? viewOf(trailEntry) : null;'), /BUILD_LABEL\[Bowl\]/.test(text)],
      [false, true, true, false]);
    eq("T17.7b the area list ends with New ski area: it launches the sign, its tooltip is the sign tile's, a lock glyph when locked",
      [header.includes('onSelect={() => { close(); hubTriggers.launch("sign"); }}'), header.includes('tileTip({ id: "sign", item: sign }, t)'), header.includes("t(HUB_LOC.resortNew)"),
        text.includes('resortNew: ["SkiResort.Hub.RESORT_NEW", "New ski area"]')],
      [true, true, true, true]);
    eq("T17.7c the tile Use as lodge: a Lodges tool tile (ok panel, a sign exists or armed) that arms / disarms the overlay; arming ends the tool that runs; the status line has no merge toggle",
      [strip.includes('if (f === "lodges") return d && (d.mergeTile || mergeOn) ? [...mine, "merge"] : mine;'),
        strip.includes("if (mergeOn) { hubTriggers.armMergeOverlay(false); return; }"), strip.includes("cancelEngaged(false);\n    hubTriggers.armMergeOverlay(true);"),
        dock.includes('data-tool="merge"'), dock.includes("armMergeOverlay"), text.includes('merge: ["SkiResort.Hub.BUILD_LABEL[Merge]", "As lodge"]')],
      [true, true, true, false, false, true]);
  }
  eq("T14.9 BUILD_ITEMS covers every id once, table order = BUILD_ITEM_IDS", META.map((m) => m.id), BIND.BUILD_ITEM_IDS);

  const bi = (id, active) => ({ id, active, locked: false, reason: "" });
  // Field test 3: the follow is keyed on WHICH tool is active (quick > lift tool > active Build item id), not on "a run tool is on".
  eq("T17.6a activeToolKey: Quick runs, then the lift tool, then the active Build item, else none",
    [R.activeToolKey([bi("runGroomed", true)], true, true), R.activeToolKey([bi("runGroomed", true)], false, true), R.activeToolKey([bi("runCatTrack", true)], false, false),
      R.activeToolKey([bi("runNight", false)], false, false), R.activeToolKey(null, undefined, undefined), R.activeToolKey([bi("nope", true)], false, false)],
    ["quick", "lift", "runCatTrack", "", "", ""]);
  eq("T17.6b toolView: run items, cat track, Quick runs -> runs; line items, the lift tool -> lifts; stations, buildings, fence, none -> null",
    ["runNatural", "runCatTrack", "quick", "lift", "liftGondola", "baseStation", "lodge", "safetyFence", "", "nope"].map((k) => R.toolView(k)),
    ["runs", "runs", "runs", "lifts", "lifts", null, null, null, null, null]);
  eq("T17.6c toolTabFollow: none -> run tool selects Runs, run tool -> other run tool selects Runs again, run tool -> lift tool selects Lifts",
    [R.toolTabFollow("", "runGroomed"), R.toolTabFollow("runGroomed", "runCatTrack"), R.toolTabFollow("runCatTrack", "quick"), R.toolTabFollow("quick", "lift"),
      R.toolTabFollow("runGroomed", "liftGondola")],
    [{ select: "runs", seen: "runGroomed" }, { select: "runs", seen: "runCatTrack" }, { select: "runs", seen: "quick" }, { select: "lifts", seen: "lift" },
      { select: "lifts", seen: "liftGondola" }]);
  eq("T17.6d toolTabFollow: the same tool staying active selects nothing; a tool without a view, or none, selects nothing and is remembered",
    [R.toolTabFollow("runGroomed", "runGroomed"), R.toolTabFollow("lift", "lift"), R.toolTabFollow("lift", "baseStation"), R.toolTabFollow("runGroomed", ""),
      R.toolTabFollow("", "")],
    [{ select: null, seen: "runGroomed" }, { select: null, seen: "lift" }, { select: null, seen: "baseStation" }, { select: null, seen: "" }, { select: null, seen: "" }]);
  eq("T17.6e toolTabFollow held (the lift build queue runs): the lift tool or a line item selects nothing and is not remembered; a tool without a view is remembered; the hold ending then follows",
    [R.toolTabFollow("", "lift", true), R.toolTabFollow("quick", "liftGondola", true), R.toolTabFollow("quick", "", true), R.toolTabFollow("", "quick", true),
      R.toolTabFollow("", "lift", false), R.toolTabFollow("lift", "lift", true)],
    [{ select: null, seen: "" }, { select: null, seen: "quick" }, { select: null, seen: "" }, { select: "runs", seen: "quick" }, { select: "lifts", seen: "lift" },
      { select: null, seen: "lift" }]);
  // 1.1 T355c: an inline <svg> without a class (sized in rem) grows to fill its flex row (the legend's park swatch covered a row)
  const unsizedSvg = [];
  for (const f of fs.readdirSync(path.join(srcDir, "hub")).filter((n) => n.endsWith(".tsx"))) {
    const s = fs.readFileSync(path.join(srcDir, "hub", f), "utf8");
    for (const m of s.match(/<svg\b[^>]*>/g) || []) if (!/className=/.test(m)) unsizedSvg.push(`${f}: ${m}`);
  }
  eq("T17.6f every inline <svg> in the hub carries a className (its rem size)", unsizedSvg, []);
  const panelSrc = fs.readFileSync(path.join(srcDir, "hub", "HubPanel.tsx"), "utf8");
  eq("T17.7 the panel mounts the follow once, keys it on the three tool bindings and resets its memory on unmount",
    [(panelSrc.match(/<RunsTabFollow [/]>/g) || []).length, panelSrc.includes("activeToolKey(items, quick?.active, lift?.active)"),
      panelSrc.includes("toolTabFollow(runToolSeen.value, key, hold)"), panelSrc.includes('runToolSeen.value = ""')],
    [1, true, true, true]);
  // T33 (contract 20) the Quick runs "N lines dropped: A, B, C" line: the top three of the scan's reject buckets.
  eq("T33.1 rejectSummary: top three by count, ties by bucket order, total of all",
    [R.rejectSummary([18, 15, 9, 3, 0, 0, 1, 0]), R.rejectSummary([0, 5, 0, 5, 5, 5, 0, 0])],
    [{ total: 46, top: [{ bucket: 0, n: 18 }, { bucket: 1, n: 15 }, { bucket: 2, n: 9 }] }, { total: 20, top: [{ bucket: 1, n: 5 }, { bucket: 3, n: 5 }, { bucket: 4, n: 5 }] }]);
  eq("T33.2 rejectSummary: under 2 dropped lines and missing input say nothing, junk counts are skipped",
    [R.rejectSummary([0, 0, 0, 0, 0, 0, 0, 0]), R.rejectSummary([1, 0, 0, 0, 0, 0, 0, 0]), R.rejectSummary(null), R.rejectSummary([NaN, -4, "x", 2.7, 0])],
    [{ total: 0, top: [] }, { total: 1, top: [] }, { total: 0, top: [] }, { total: 2, top: [{ bucket: 3, n: 2 }] }]);
  const hubTextSrc = fs.readFileSync(path.join(srcDir, "hub", "hubText.ts"), "utf8");
  const rejectKeys = (hubTextSrc.match(/"SkiResort\.Hub\.QUICK_REJECT\[/g) || []).length;
  eq("T33.3 one plain-word text per bucket, the binding has the field and the fallback has the zeros",
    [rejectKeys, BIND.QUICK_REJECT_BUCKETS, BIND.FALLBACK.quickRuns.rejects.length, BIND.HUB_CONTRACT >= 20], [BIND.QUICK_REJECT_BUCKETS, 8, 8, true]);
  // T18 source checks over the texts and the Attraction view. (a) Snow is ALWAYS two numbers, depth in cm and run coverage in %:
  // the MOUNTAIN snow entries name both, no "Snow now" label survives, and AttractionView.tsx renders both fields. (b) No wall of
  // text: every tooltip entry (a key with "TIP") is at most 25 words. A word is a token with a letter, a digit or a {PLACEHOLDER}
  // ("·", ">", "×", "%" do not count). The two lift-money tips carry live figures and a billing rule, so they are capped at
  // their own length (CG-T8 caps them at 42 / 44).
  const textSrc = fs.readFileSync(path.join(srcDir, "hub", "hubText.ts"), "utf8") + "\n" + fs.readFileSync(path.join(srcDir, "l10n.ts"), "utf8");
  const tuples = new Map();
  for (const m of textSrc.matchAll(/\["([^"]+)",\s*"((?:[^"\\]|\\.)*)"\]/g)) if (!tuples.has(m[1])) tuples.set(m[1], m[2]);
  const depth = tuples.get("SkiResort.Hub.MOUNTAIN[SnowDepth]") || "";
  const cover = tuples.get("SkiResort.Hub.MOUNTAIN[SnowCover]") || "";
  eq("T18.1 MOUNTAIN snow: one entry names the depth, one the coverage", [/depth/i.test(depth), /coverage/i.test(cover)], [true, true]);
  eq("T18.2 no 'Snow now' label and no single-number snow key left", [[...tuples.values()].some((v) => /^Snow now/i.test(v)),
    ["SkiResort.Hub.MOUNTAIN[Snow]", "SkiResort.Hub.MOUNTAIN[SnowMeasured]", "SkiResort.Hub.MOUNTAIN[SnowEstimated]"].some((k) => tuples.has(k))], [false, false]);
  const overview = fs.readFileSync(path.join(srcDir, "hub", "AttractionView.tsx"), "utf8");
  eq("T18.3 AttractionView renders depth (snowDepthCm) and coverage (snowPct) with their labels",
    ["HUB_LOC.mountainSnowDepth", "HUB_LOC.mountainSnowCover", "snowDepthCm", "live.snowPct"].map((s) => overview.includes(s)), [true, true, true, true]);
  const words = (s) => s.split(/\s+/).filter((w) => /[A-Za-z0-9{]/.test(w)).length;
  const CAPS = { "SkiResort.Hub.MONEY_TIP[Lifts]": 60, "SkiResort.Hub.MONEY_TIP[LiftsTypes]": 60 };
  const over = [];
  for (const [k, v] of tuples) if (/TIP/.test(k) && words(v) > (CAPS[k] ?? 40)) over.push(`${k} ${words(v)}`);
  eq("T18.4 every tooltip text is at most 40 words (lift-money tips: 60); check-ste holds a sentence to 25", over, []);

  // T19 the ski school's row state. The Lessons and School rows flag a 0 with "No ski school" / "No green run".
  const S1 = { index: 1, version: 1 }, S2 = { index: 2, version: 1 };
  const P25 = [{ sign: S1, code: BIND.PROBLEM.SchoolNoGreenRun }];
  eq("T19.1 schoolState", [R.schoolState({ schoolValue: 12 }, P25, S1), R.schoolState({ schoolValue: 0 }, P25, S1), R.schoolState({ schoolValue: 0 }, P25, S2),
    R.schoolState({ schoolValue: 0 }, [], S1), R.schoolState({ schoolValue: -1 }, [], S1), R.schoolState(null, P25, S1)],
    ["on", "noGreen", "none", "none", "unknown", "unknown"]);
  // A built school (the tile's AlreadyBuilt lock) at 0 is never "No ski school": no counted run (live.summer) -> "waiting", runs
  // count with no row 25 -> "off" (switched off). Row 25 still wins. The lock must be the school's.
  const AB = R.REASON_ALREADY_BUILT;
  eq("T19.2 schoolBuiltOf", [R.schoolBuiltOf([{ id: "school", locked: true, reason: AB }]), R.schoolBuiltOf([{ id: "school", locked: true, reason: "SkiResort.Hub.REASON[Locked]" }]),
    R.schoolBuiltOf([{ id: "lodge", locked: true, reason: AB }]), R.schoolBuiltOf([{ id: "school", locked: false, reason: "" }]), R.schoolBuiltOf(null)],
    [true, false, false, false, false]);
  eq("T19.3 schoolState with a built school", [R.schoolState({ schoolValue: 0, summer: true }, [], S1, true), R.schoolState({ schoolValue: 0, summer: false }, [], S1, true),
    R.schoolState({ schoolValue: 0, summer: false }, P25, S1, true), R.schoolState({ schoolValue: 12, summer: false }, [], S1, true),
    R.schoolState({ schoolValue: 0, summer: true }, [], S1, false), R.schoolState({ schoolValue: -1, summer: true }, [], S1, true)],
    ["waiting", "off", "noGreen", "on", "none", "unknown"]);
  eq("T19.4 schoolFlagOf", ["none", "noGreen", "off", "waiting", "on", "unknown"].map(R.schoolFlagOf),
    ["noSchool", "schoolNoGreen", "schoolOff", "schoolWaiting", null, null]);
  eq("T19.5 the field case (Ash Flat 22:13, log: school on, runs 0/0, SUMMER) reads waiting, not none",
    R.schoolState({ schoolValue: 0, summer: true }, [], S1, R.schoolBuiltOf([{ id: "school", locked: true, reason: AB }])), "waiting");
  // T186: row 25 can be cut from a full band (8 rows). The score's green bit decides then: bits without green -> "noGreen", with green
  // -> "off" (switched off). Unknown bits (-1) keep "off". Summer still waits.
  eq("T19.7 schoolState reads the green bit (T186)", [R.schoolState({ schoolValue: 0, summer: false, varietyBands: 6 }, [], S1, true),
    R.schoolState({ schoolValue: 0, summer: false, varietyBands: 0 }, [], S1, true), R.schoolState({ schoolValue: 0, summer: false, varietyBands: 1 }, [], S1, true),
    R.schoolState({ schoolValue: 0, summer: false, varietyBands: 7 }, [], S1, true), R.schoolState({ schoolValue: 0, summer: false, varietyBands: -1 }, [], S1, true),
    R.schoolState({ schoolValue: 0, summer: true, varietyBands: 0 }, [], S1, true), R.schoolState({ schoolValue: 0, summer: false, varietyBands: 0 }, [], S1, false)],
    ["noGreen", "noGreen", "off", "off", "off", "waiting", "none"]);
  eq("T19.8 the Lessons row flags no green run (T186)", fs.readFileSync(path.join(srcDir, "hub", "MoneyView.tsx"), "utf8").includes('school === "noGreen" ? t(HUB_LOC.schoolNoGreen)'), true);
  // T211 / T212: row 25's detail 1 = the school's runs (green or cat track) exist, none open. Without the row, bandsWhenOpen decides
  // (green or cat track bit set: "noOpenGreen"). Both flag and missing line.
  const P25c = [{ sign: S1, code: BIND.PROBLEM.SchoolNoGreenRun, detail: 1 }];
  eq("T19.9 schoolState noOpenGreen (T212)", [R.schoolState({ schoolValue: 0 }, P25c, S1), R.schoolState({ schoolValue: 0 }, P25, S1),
    R.schoolState({ schoolValue: 0, summer: false, varietyBands: 6, bandsWhenOpen: 7 }, [], S1, true),
    R.schoolState({ schoolValue: 0, summer: false, varietyBands: 6, bandsWhenOpen: 6 | 8 }, [], S1, true),
    R.schoolState({ schoolValue: 0, summer: false, varietyBands: 6, bandsWhenOpen: 6 }, [], S1, true),
    R.schoolState({ schoolValue: 0, summer: false, varietyBands: 6 }, [], S1, true), R.schoolState({ schoolValue: 12 }, P25c, S1)],
    ["noOpenGreen", "noGreen", "noOpenGreen", "noOpenGreen", "noGreen", "noGreen", "on"]);
  eq("T19.10 noOpenGreen's flag and missing line; the Lessons row and the problem row read it",
    [R.schoolFlagOf("noOpenGreen"), R.schoolMissingOf("noOpenGreen"), R.schoolMissingOf("noGreen"),
      fs.readFileSync(path.join(srcDir, "hub", "MoneyView.tsx"), "utf8").includes('school === "noOpenGreen" ? t(HUB_LOC.schoolNoOpenGreen)'),
      fs.readFileSync(path.join(srcDir, "hub", "StatusBlock.tsx"), "utf8").includes("p.detail === 1 ? HUB_LOC.problemSchoolNoOpenRun : HUB_LOC.problemSchoolNoGreenRun")],
    ["schoolNoOpenGreen", "receiptMissingSchoolGreen", "receiptMissingSchoolGreen", true, true]);
  // T-r396: a number of trails never counts the cat tracks.
  {
    const r = { kind: 0, runs: 52, catTracks: 21, lodges: 2, rated: 31 }, l = { status: 2, runsOpen: 40, runsPartly: 6, runsClosed: 9, catTracksOpen: 18, catTracksPartly: 2, catTracksClosed: 5, liftsComplete: 1, liftsClosed: 0 };
    const row = (number, kind, trailKind) => ({ number, kind, trailKind });
    eq("T-r396.1 the tile, the status line, the tips and the area list show trails without cat tracks",
      [R.trailsOf(r), R.trailsBySnow(l), R.runsTile(r, l), R.closedRuns(r, l), R.resortListCounts(r).runs, R.trailsBySnow({ runsOpen: -1 }).open],
      [31, { open: 22, partly: 4, closed: 4 }, { open: 18, total: 31, closed: 4 }, 5, 31, -1]);
    eq("T-r396.2 only cat tracks: no trails yet; a single trail beside them reads as one; only patchy trails read partly though a track is open",
      [R.statusVariant({ kind: 0, runs: 3, catTracks: 3 }, l), R.statusVariant({ kind: 0, runs: 4, catTracks: 3 }, { status: 3, runsOpen: 4, runsPartly: 0, catTracksOpen: 3 }),
        R.statusVariant({ kind: 0, runs: 9, catTracks: 3 }, { status: 2, runsOpen: 3, runsPartly: 2, catTracksOpen: 3, catTracksPartly: 0 })], ["noRuns", "one", "partly"]);
    eq("T-r396.3 the Trails list: numbered, unnumbered, then the cat tracks as a group",
      R.trailListOrder([row(0, 4, 3), row(7, 0, 1), row(0, 3, 4), row(2, 0, 1), row(0, 4, 3)]).map((x) => x.number + "/" + x.kind), ["2/0", "7/0", "0/3", "0/4", "0/4"]);
    eq("T-r396.4 the trail map's Trails cell", TM.frameFacts({ runs: 52, catTracks: 21, liftRows: 3, verticalM: 300 }, 3, 900, 600).trails, 31);
    // The plan sheet after the build: no built rows, one line for the bases without power, nothing once they have it
    const s = (state, need, index) => ({ state, need, station: { index, version: index ? 1 : 0 } });
    const parts = (rows, running) => { const p = R.sheetParts({ rows, running }); return [p.list.length, p.next.length]; };
    eq("T-r396.5 the plan sheet: the queue shows every row, then only what is left",
      [parts([s("Built", 1, 5), s("Proposed", 0, 0)], true), parts([s("Built", 1, 5), s("Refused", 0, 0)], false), parts([s("Built", 1, 5), s("Built", 2, 6), s("Built", 0, 7)], false),
        parts([s("Built", 0, 5)], false), parts([s("Built", 1, 0)], false)], [[2, 0], [1, 1], [0, 2], [0, 0], [0, 0]]);
  }

  // T177: the Mountain fact sheet. Pistes exclude cat tracks; longest by lengthM over every trail (cat tracks too); snowmaking share of piste plan area; complete lifts by type.
  {
    const CT = BIND.RUN_KIND.CatTrack, G = BIND.RUN_KIND.Groomed, N = BIND.RUN_KIND.Natural, LS = BIND.LIFT_STATE;
    const runs = [
      { kind: G, name: "A", lengthM: 800, areaM2: 3000, gunSpacingM: 50, lightSpacingM: 0 },
      { kind: N, name: "B", lengthM: 1200, areaM2: 1000, gunSpacingM: -1, lightSpacingM: -1 },
      { kind: G, name: "C", lengthM: 1200, areaM2: 0, gunSpacingM: 0, lightSpacingM: 60 },
      { kind: CT, name: "T", lengthM: 5000, areaM2: 9000, gunSpacingM: 80, lightSpacingM: 80 },
    ];
    const lifts = [{ state: LS.Running, type: "gondola" }, { state: LS.Static, type: "fixedGrip" }, { state: LS.Open, type: "gondola" },
      { state: LS.Running, type: "gondola" }, { state: LS.StationsOnly, type: "tram" }, { state: LS.Running, type: "" }];
    const m = R.mountainFacts(runs, lifts, BIND.LIFT_TYPE_IDS);
    eq("T177.1 mountainFacts", [m.pistes, m.catTracks, m.longestM, m.longestName, m.snowmakingPct, m.nightRuns, m.lifts, JSON.stringify(m.liftsByType)],
      [3, 1, 5000, "T", 75, 1, 4, JSON.stringify([{ type: "fixedGrip", count: 1 }, { type: "gondola", count: 2 }])]);
    const e = R.mountainFacts(null, null, BIND.LIFT_TYPE_IDS);
    eq("T177.2 mountainFacts empty", [e.pistes, e.longestM, e.longestName, e.snowmakingPct, e.lifts, e.liftsByType.length], [0, -1, "", -1, 0, 0]);
  }
  eq("T19.6 the views pass the lock", [fs.readFileSync(path.join(srcDir, "hub", "AttractionView.tsx"), "utf8").includes("schoolBuiltOf(build)"), fs.readFileSync(path.join(srcDir, "hub", "MoneyView.tsx"), "utf8").includes("schoolBuiltOf(build)")], [true, true]);
  // The run stripe has its own band: .buildTile lays out from the top under an 8 rem padding (the
  // stripe is absolute at top 2, height 4), border-box, height 12 rem + 44 rem x fontScale. Do not center the content again.
  {
    const scss = fs.readFileSync(path.join(srcDir, "hub", "hub.module.scss"), "utf8");
    const tile = (scss.match(/\n\.buildTile \{[^}]*\}/) || [""])[0].replace(/\/\/[^\n]*/g, "");
    const stripe = (scss.match(/\n\.buildStripe \{[^}]*\}/) || [""])[0].replace(/\/\/[^\n]*/g, "");
    const num = (re, txt) => { const m = txt.match(re); return m ? parseFloat(m[1]) : NaN; };
    const padTop = num(/padding:\s*([\d.]+)rem/, tile), top = num(/\btop:\s*([\d.]+)rem/, stripe), h = num(/\bheight:\s*([\d.]+)rem/, stripe);
    eq("T23.1 build tile: stripe band above the icon (top + height < padding-top), content from the top, border-box",
      [top + h < padTop, /justify-content:\s*flex-start/.test(tile), /box-sizing:\s*border-box/.test(tile),
        tile.includes("height: calc(12rem + 44rem * var(--fontScale))")],
      [true, true, true, true]);
  }
  // T23.3 tier names vs building names (DECISIONS 621). A tier is a role ("Base lodge"). A building is ours ("Chalet"). Our own
  // lodges (build tiles, parking rows) use LODGE_BUILDING. A view that can show a MERGED building (the building card, the best tier) uses
  // LODGE_TIER. r30: the Buildings view lists both, so it uses both words, LODGE_TIER only in the merged fold. No tier word equals a building word.
  {
    const rd = (f) => fs.readFileSync(path.join(srcDir, "hub", f), "utf8");
    const uses = (src, name) => new RegExp("\\b" + name + "\\[").test(src);
    const own = ["buildTiles.tsx", "GuestsView.tsx", "StatusBlock.tsx"].map(rd);   // r25: the tile code moved to buildTiles.tsx
    const merged = ["BuildingCard.tsx", "AttractionView.tsx"].map(rd);
    eq("T23.3 own-lodge views name buildings", own.map((s) => [uses(s, "LODGE_BUILDING"), uses(s, "LODGE_TIER")]),
      own.map(() => [true, false]));
    eq("T23.3 merged-capable views name tiers", merged.map((s) => [uses(s, "LODGE_TIER"), uses(s, "LODGE_BUILDING"), uses(s, "ASSET_NAME")]),
      merged.map(() => [true, false, false]));
    const bv = rd("BuildingsView.tsx");
    eq("T23.3 r30: the Buildings view names own lodges by building, merged ones by tier (in the fold), never by asset name",
      [uses(bv, "LODGE_BUILDING"), uses(bv, "LODGE_TIER"), uses(bv, "ASSET_NAME"), bv.includes("const tierEntry = merged ? LODGE_TIER[")],
      [true, true, false, true]);
    const src = rd("hubText.ts");
    const words = (set) => [...src.matchAll(new RegExp("\"SkiResort\\.Hub\\." + set + "\\[\\w+\\]\", \"([^\"]+)\"", "g"))]
      .map((m) => m[1].toLowerCase());
    const tiers = words("LODGE_TIER"), buildings = words("LODGE_BUILDING");
    eq("T23.3 five tiers, five buildings, no shared word", [tiers.length, buildings.length, tiers.filter((w) => buildings.includes(w))],
      [5, 5, []]);
  }
  // The Lodge tile names its building. No tile says it joins the sign.
  {
    const strip = fs.readFileSync(path.join(srcDir, "hub", "buildTiles.tsx"), "utf8");
    const header = fs.readFileSync(path.join(srcDir, "hub", "HubHeader.tsx"), "utf8");
    eq("T23.2 building label, upgrade line", [strip.includes("LODGE_BUILDING[id] ?? BUILD_LABEL.lodge"),
      (strip.match(/HUB_LOC\.buildActiveUpgrade/g) || []).length], [true, 0]);
  }
  // T24 the header selector. Its item counts (singular forms, and the Not linked row adds its free lodges) and the source facts the
  // gate cannot see: the vanilla Dropdown with FOCUS_DISABLED, DropdownItem from the shim, picking = selectResort(entrySign), the
  // drag guard around it, the note.
  eq("T24.1 resortCountsVariant", [[5, 3], [1, 3], [5, 1], [1, 1], [0, 0], [1, 0], [0, 1]].map(([r, l]) => R.resortCountsVariant(r, l)),
    ["many", "runOne", "lodgeOne", "one", "many", "runOne", "lodgeOne"]);
  // r33 (in-game, a562bbd3): the Not linked row read "0 trails · 2 lodges" with the binding's lodges 1 + freeLodges 1 (C# counts a free
  // lodge in both: SkiResortAggregate Lodges++ and FreeLodges++) while the Buildings view listed 1. The row counts `lodges` only.
  eq("T24.2 resortListCounts: the row's own lodges (Not linked's free ones are already in them); null and negatives read 0",
    [R.resortListCounts({ kind: 0, runs: 5, lodges: 3, freeLodges: 1 }), R.resortListCounts({ kind: 1, runs: 0, lodges: 1, freeLodges: 1 }),
      R.resortListCounts(null), R.resortListCounts({ kind: 0, runs: -1, lodges: -1, freeLodges: 4 })],
    [{ runs: 5, lodges: 3 }, { runs: 0, lodges: 1 }, { runs: 0, lodges: 0 }, { runs: 0, lodges: 0 }]);
  {
    // T24.2b the C# half: a free lodge is counted in the row's Lodges and again in FreeLodges (so the UI must not add them)
    const agg = fs.readFileSync(path.resolve(__dirname, "..", "..", "SkiResortMod", "Systems", "SkiResortAggregate.cs"), "utf8");
    eq("T24.2b C# SkiResortAggregate counts a free lodge in Lodges and FreeLodges", /a\.Lodges\+\+;\s*if \(d\.Free\)\s*a\.FreeLodges\+\+;/.test(agg), true);
  }
  {
    // The name is a plain Button (FOCUS_DISABLED, drag guard) that opens AreaList, an overlay in the content (no Dropdown, no
    // Portal). Picking = selectResort(entrySign(r)). The caption (the list title) stays. r27 tooltip sweep: the how-to note is gone (no note).
    const header = fs.readFileSync(path.join(srcDir, "hub", "HubHeader.tsx"), "utf8");
    const list = fs.readFileSync(path.join(srcDir, "hub", "AreaList.tsx"), "utf8");
    const panel = fs.readFileSync(path.join(srcDir, "hub", "HubPanel.tsx"), "utf8");
    eq("T24.3 T114 selector source: no Dropdown, name Button with FOCUS_DISABLED + drag guard, AreaList in the panel body, selectResort(entrySign(r)), no how-to note, caption",
      [!/\bDropdown\b/.test(header.replace(/\/\*[\s\S]*?\*\//g, "")), /theme=\{\{ button: cx\(styles\.areaName/.test(header),
        /focusKey=\{FOCUS_DISABLED\}\s*\n\s*theme=\{\{ button: cx\(styles\.areaName/.test(header), list.includes("hubTriggers.selectResort(entrySign(r))"),
        /<AreaList \/>/.test(panel), !list.includes("HUB_LOC.resortMenuNote"), list.includes("HUB_LOC.resortCaption")],
      [true, true, true, true, true, true, true]);
  }

  // T26 folded per-lift band rows, the name list, the Lifts tile (built / drawn), and the source facts of "never a scrollbar"
  // (folds closed by default and accordion, the pager always drawn).
  {
    const L = (code, name, sev = 2) => P(A, code, sev, { name });
    const rows = [L(7, "Lift 3"), L(4, ""), L(7, "Lift 4"), L(5, "Lift 9"), L(7, "Lift 5"), L(12, "", 1)];
    const folded = R.foldBandRows(rows);
    eq("T26.1 foldBandRows: three LiftUnfinished -> one row at the first one's rank, lone codes untouched",
      folded.map((b) => [b.row.code, b.group.length]), [[7, 3], [4, 1], [5, 1], [12, 1]]);
    eq("T26.2 foldBandRows: group names in C#'s order", folded[0].group.map((p) => p.name), ["Lift 3", "Lift 4", "Lift 5"]);
    eq("T26.3 foldBandRows: two no-power rows fold too; one row of a code never does",
      R.foldBandRows([L(5, "Lift 1"), L(5, "Lift 2"), L(6, "Lift 7")]).map((b) => [b.row.code, b.group.length]), [[5, 2], [6, 1]]);
    eq("T26.3b gainShown (B5b, C# HubRules.GainOrNone's bar): above the attraction only; 0 never; unknown attraction leaves it to C#",
      [R.gainShown(51, 44), R.gainShown(44, 44), R.gainShown(3, 44), R.gainShown(0, 0), R.gainShown(-1, 10), R.gainShown(7, null), R.gainShown(7, -1)],
      [true, false, false, false, false, true, true]);
    eq("T26.4 liftNameList: every name whole (r191 H8: 'Lift 6, 7' read as one lift and a number)", [R.liftNameList(["Lift 3", "Lift 4", "Lift 5"]), R.liftNameList(["Meadow Quad", "Lift 4"]),
      R.liftNameList(["Lift 3"]), R.liftNameList(["Lift 3", "Gondola 4"]), R.liftNameList(["", "Lift 2"]), R.liftNameList([])],
      ["Lift 3, Lift 4, Lift 5", "Meadow Quad, Lift 4", "Lift 3", "Lift 3, Gondola 4", "–, Lift 2", "–"]);
    eq("T26.5 bandSlots over folded rows: 8 raw rows (3 unfinished) -> 6 band rows, +5", R.bandSlots(R.foldBandRows(rows.concat([L(9, ""), L(15, "", 1)]))).more, 5);
    eq("T26.6 liftsTile: built / drawn; unknown -> null; drawn never below built",
      [R.liftsTile({ liftRows: 5 }, { liftsComplete: 1 }), R.liftsTile({ liftRows: 5 }, null), R.liftsTile({ liftRows: 5 }, { liftsComplete: -1 }),
        R.liftsTile({ liftRows: 1 }, { liftsComplete: 2 })],
      [{ built: 1, drawn: 5, open: 1, closed: 0 }, null, null, { built: 2, drawn: 2, open: 2, closed: 0 }]);
    const read = (n) => fs.readFileSync(path.join(srcDir, "hub", n), "utf8");
    const fit = read("fit.tsx"), state = read("hubState.ts"), strip = read("BuildStrip.tsx"), tiles = read("ViewTiles.tsx");
    eq("T299 folds are independent: opening one never closes another; a click on an open one closes only it",
      [R.toggledFolds("", "a"), R.toggledFolds("a", "b"), R.toggledFolds("a,b", "a"), R.toggledFolds("a,b", "b"), R.toggledFolds("b", "b")],
      ["a", "a,b", "b", "a", ""]);
    eq("T26.7 never a scrollbar, source facts: folds closed by default except the Finances view's prices, the News page's newest season + independent folds (T299), pager always drawn, folds in Attraction (the figures apart) / Guests / Finances, no pager in Runs / Lifts (T131); r30: Guests 3 (the car spaces fold left for the Buildings view)",
      [/export const FOLD_DEFAULT: Readonly<Record<string, string>> = \{ money: "prices", news: "asideOnly,now", trails: "r0,r1,r2,r3,r4,r5,r7,r8,r9", lifts: "unfinished,fixedGrip,detachable,gondola,tram,tbar", bldFamilies: "lodges,services,safety" \};/.test(state), /toggledFolds[(]openFold[(]cur, view[)], id[)]/.test(state),
        /<div ref=\{fit\.rowRef\} className=\{styles\.pagerRow\}/.test(fit),
        (read("AttractionView.tsx").match(/<Fold\b/g) || []).length, (read("GuestsView.tsx").match(/<Fold\b/g) || []).length,
        (read("MoneyView.tsx").match(/<Fold\b/g) || []).length, /<Pager fit=\{fit\} \/>/.test(read("RunsView.tsx")), /<Pager fit=\{fit\} \/>/.test(read("LiftsView.tsx"))],
      [true, true, true, 3, 3, 4, false, false]);   // Attraction: Mountain, Welcome Sign (1.1), Tourism bonus (T226). Finances: Prices, Season pass, Income, Running costs
    {
      // The default folds exist in their view, and the price controls stand in the Prices and Season pass folds, above the month's rows
      const ids = (f) => [...read(f).matchAll(/<Fold view="\w+" id="(\w+)"/g)].map((m) => m[1]), mv = read("MoneyView.tsx"), gv = ids("GuestsView.tsx");
      const at = (s) => mv.lastIndexOf(s);
      eq("R360 the folds of the Guests view have their ids; Finances: the prices first, the pass plan a fold of its own, then the month",
        [ids("MoneyView.tsx"), ["who", "tickets", "room"].every((id) => gv.includes(id)), at('id="prices"') < at("<PriceLine ") && at("<LessonPrice ") < at('id="pass"') && at('id="pass"') < at("<PassLine ") && at("<PassLine ") < at('id="income"')],
        [["prices", "pass", "income", "costs"], true, true]);
      // Every <Fold ...> tag has a value: a closed heading without one hides that there is something to see
      const bare = [];
      for (const f of fs.readdirSync(path.join(srcDir, "hub")).filter((n) => n.endsWith(".tsx"))) {
        const src = read(f);
        for (const m of src.matchAll(/<Fold\b/g)) {
          let depth = 0, end = m.index;
          while (end < src.length && !(depth === 0 && src[end] === ">")) { if (src[end] === "{") depth++; else if (src[end] === "}") depth--; end++; }
          const tag = src.slice(m.index, end);
          if (!/\bvalue=\{/.test(tag)) bare.push(f + ":" + (/id="(\w+)"/.exec(tag) || [])[1]);
        }
      }
      eq("R362 every fold heading carries its result", bare, []);
      eq("R362 passFold: the limit only while the passes fit under it; lodgeGuests: the sum, or unknown",
        [R.passFold({ passesInForce: 32, passLimit: 173 }), R.passFold({ passesInForce: 180, passLimit: 173 }), R.passFold({ passesInForce: 0, passLimit: 0 }), R.passFold({ passesInForce: 5, passLimit: -1 }),
          R.passFold({ passesInForce: -1, passLimit: 173 }), R.passFold(null), R.lodgeGuests({ touristsThisMonth: 40, residentsThisMonth: 2 }), R.lodgeGuests({ touristsThisMonth: -1, residentsThisMonth: 2 }), R.lodgeGuests(null)],
        [{ sold: 32, max: 173 }, { sold: 180, max: 0 }, { sold: 0, max: 0 }, { sold: 5, max: 0 }, null, null, 42, -1, -1]);
      const texts = read("hubText.ts"), pass = mv.slice(mv.indexOf("function PassLine("), mv.indexOf("function DestLine("));
      eq("R360 once this season's pass price is locked the slider's line names the next season and the sale line says fixed; no rise in brackets, no day tickets in the automatic line",
        [/locked\s*\? <LocText entry=\{HUB_FMT\.moneyPassLineAutoNext\}[^\n]*\s*: <LocText entry=\{HUB_FMT\.moneyPassLineAuto\}/.test(pass), /locked\s*\? <LocText entry=\{HUB_FMT\.moneyPassLineNext\}[^\n]*\s*: <LocText entry=\{HUB_FMT\.moneyPassLine\}/.test(pass), /locked\s*\? <LocText entry=\{HUB_FMT\.moneySaleFixed\}[^\n]*\s*: <LocText entry=\{HUB_FMT\.moneySaleOpening\}/.test(pass),
          /MONEY_SALE_LINE\[Stepped\]|\(\+\{PCT\}\)/.test(texts), /moneyPassLineAuto\w*: \[[^\n]*day tickets/.test(texts)],
        [true, true, true, false, false]);
      const head = (src, name) => { const b = src.slice(src.indexOf(`function ${name}(`)); return b.slice(0, b.indexOf("<Slider ")); };
      eq("R360 the default button stands in the label line above each slider and keeps its room while it is not drawn",
        [head(mv, "PriceLine").includes("<UseDefault "), head(mv, "PassLine").includes("<UseDefault "), head(read("LessonPrice.tsx"), "LessonPrice").includes("{children}"),
          (mv.match(/<UseDefault /g) || []).length, mv.includes("!live && styles.hiddenKeepSpace"),
          /\.hiddenKeepSpace \{\s*visibility: hidden;/.test(fs.readFileSync(path.join(srcDir, "hub", "hub.module.scss"), "utf8"))], [true, true, true, 3, true, true]);
      eq("R360 out of the sale one line names the next sale months; the next season's line stands only beside this season's fixed price",
        [/moneySaleClosed: \["[^"]+", "Next pass sale: \{MONTH\} to \{MONTH2\} · \{WORD\}"\]/.test(texts),
          pass.includes('const nextLine = locked && win !== null && (win.phase === "opening" || win.phase === "stepped");'), pass.includes("{nextLine && ("),
          pass.includes('saleMask={win && win.phase === "closed" ? plan.saleMask : inForce.saleMask}')], [true, true, true, true]);
    }
    // T27 the Lifts-tab toggle mirrors the tree tool: liftLine$ + liftLineToggle, ok panel only.
    const binds = fs.readFileSync(path.join(srcDir, "bindings.ts"), "utf8");
    eq("T27.1 lift generator: contract 12 or later (13 = T136), liftLine binding + liftLineToggle trigger, toggle on the Lifts tab only in the ok panel",
      [BIND.HUB_CONTRACT >= 12 ? 12 : BIND.HUB_CONTRACT, /liftLine: "liftLine"/.test(binds), /liftLineToggle: "liftLineToggle"/.test(binds), BIND.CORE_NAMES.indexOf("liftLine") < 0,
        // r25: the line tiles open the lift tool; the dock's lift tool tile stops it; the dock data is the ok panel's only
        strip.includes('return kindOf(e.id) === "line" ? d.keys.liftLine : "";'), strip.includes("onClick: () => hubTriggers.liftLineToggle()"),
        /quick, liftLine,/.test(strip), !/dock/.test(strip.slice(strip.indexOf("export const MISMATCH_FOOTER"), strip.indexOf("export const MISMATCH_FOOTER") + 120))],
      [12, true, true, true, true, true, true, true]);
    eq("T26.8 r25: no lodge chips, the family grid; Lifts tile = liftsTile",
      [/set="lodge"/.test(strip), strip.includes("<FamilyGrid has={has}"), tiles.includes("liftsTile(row, l)")], [false, true, true]);
  }

  // T25 problem 26 (top-level schools on no sign) renders and flies to the school. The school's hints say "goes near the sign", and
  // its active line is the plain one (it is no upgrade). A launcher click with no mounted HubRoot reports and still sends toggleHub.
  eq("T25.1 code 26: variant schoolsNotLinked, click flies to the subject", [BIND.PROBLEM.SchoolsNotLinked, R.problemVariant(P(NUL, 26, 1, { count: 2 })), R.problemClick(P(NUL, 26, 1))],
    [26, "schoolsNotLinked", "sign"]);
  {
    const strip = fs.readFileSync(path.join(srcDir, "hub", "buildTiles.tsx"), "utf8");
    const status = fs.readFileSync(path.join(srcDir, "hub", "StatusBlock.tsx"), "utf8");
    eq("T25.2 school hints: never the selected-sign hint; active line plain; row 26 drawn with its FMT text and tip",
      // The school's hint is its own BUILD_SHORT[School]. No selected-sign hint exists.
      [(strip.match(/case "school": return HUB_LOC\.buildShortSchool;/g) || []).length === 1, !strip.includes("buildHintLodgeSelected"),
        strip.includes('k === "lodge" || k === "school"'), status.includes("HUB_FMT.problemSchoolsNotLinked"), status.includes("HUB_LOC.problemTipSchoolsNotLinked")],
      [true, true, false, true, true]);
    const state = fs.readFileSync(path.join(srcDir, "hub", "hubState.ts"), "utf8");
    const root = fs.readFileSync(path.join(srcDir, "hub", "HubRoot.tsx"), "utf8");
    const toggleBody = (state.match(/export function toggleHub\(connected: boolean\): void \{([\s\S]*?)\n\}/) || [, ""])[1];
    eq("T25.3 M12: toggleHub reports when no HubRoot is mounted, then still sends; HubRoot sets and clears the flag",
      [toggleBody.indexOf("if (!rootMounted)") >= 0 && toggleBody.indexOf("reportUiError(\"launcher\"") > toggleBody.indexOf("if (!rootMounted)"),
        toggleBody.indexOf("if (connected) hubTriggers.toggleHub();") > toggleBody.indexOf("reportUiError("),
        root.includes("setRootMounted(true);") && root.includes("return () => setRootMounted(false);")], [true, true, true]);
    const hubCsT = fs.readFileSync(path.resolve(__dirname, "..", "..", "SkiResortMod", "Systems", "SkiResortHubUISystem.cs"), "utf8");
    eq("T25.4 C#: an upgrade-kind item launches like a station after TopLevelUpgradeLaunchAllowed (no sign-Upgrade path); one no-uiHello WARN per session",
      [hubCsT.includes("if (!TopLevelUpgradeLaunchAllowed(item, id, source, out link))"),
        !/LaunchUpgrade\(|m_ItemViaUpgrade/.test(hubCsT),
        hubCsT.includes("private static bool s_NoHelloWarned;")], [true, true, true]);
  }

  // T20 the History view. Source checks plus the pure helper's own oracles (tools/test-history-rules.js, run here so gate R18
  // covers them).
  const read = (rel) => fs.readFileSync(path.join(srcDir, rel), "utf8");
  const csDir = path.resolve(__dirname, "..", "..", "SkiResortMod");
  const stateSrc = read(path.join("hub", "hubState.ts"));
  const viewsLit = (stateSrc.match(/export const HUB_VIEWS: readonly HubView\[\] = \[([^\]]*)\]/) || [, ""])[1].split(",").map((s) => s.trim().replace(/"/g, "")).filter(Boolean);
  eq("T20.1 HUB_VIEWS: ten views, Buildings after Lifts (r30), then history after money (Finances), the season page, the attraction's page and the news (the four without a tile)", viewsLit,
    ["overview", "runs", "lifts", "buildings", "guests", "money", "history", "season", "attraction", "news"]);
  const locale = fs.readFileSync(path.join(csDir, "LocaleEN.cs"), "utf8");
  const csTuples = new Map();
  for (const m of locale.matchAll(/\{\s*"([^"]+)",\s*"((?:[^"\\]|\\.)*)"\s*\}/g)) csTuples.set(m[1], m[2]);
  const histKeys = [...tuples.keys()].filter((k) => /^SkiResort\.Hub\.(HISTORY|TILE\[History\]|TILE_TIP\[History\])/.test(k));
  eq("T20.2 every HISTORY key of hubText.ts is in LocaleEN.cs with the same text (65 keys; Finances / Both went with the charts segment; T245 added 15; R3-A added 4; T266 added 1; r27 cut the revenue chart's tip; r146 added No data yet; the two unread mix labels went)",
    [histKeys.length, histKeys.filter((k) => csTuples.get(k) !== tuples.get(k))], [65, []]);
  const viewSrc = read(path.join("hub", "HistoryView.tsx"));
  const H = HR;
  eq("T20.3 three range options (12 months, this season vs last, by season), each with a label and a tooltip in HistoryView",
    [H.HISTORY_RANGES, [(viewSrc.match(/const RANGE_LABEL[^=]*= \{([^}]*)\}/) || [, ""])[1].split("\n").filter((l) => /:\s*HUB_LOC\./.test(l)).length, new Set(viewSrc.match(/\bhistoryTipRange(12|Seasons|BySeason)\b/g)).size],
      viewSrc.includes("options={HISTORY_RANGES}")], [["months12", "seasonVs", "bySeason"], [3, 3], true]);
  const allSrc = [];
  const walk = (d) => { for (const e of fs.readdirSync(d, { withFileTypes: true })) { const p = path.join(d, e.name); if (e.isDirectory()) walk(p); else if (/\.(ts|tsx)$/.test(e.name)) allSrc.push([p, fs.readFileSync(p, "utf8")]); } };
  walk(srcDir);
  eq("T20.4 no chart.js import in src/ (inline SVG, React only)", allSrc.filter(([, s]) => /(from\s+|require\s*\(\s*|import\s*\(\s*)["']chart\.js["']/.test(s)).map(([p]) => path.relative(srcDir, p)), []);
  const histCs = fs.readFileSync(path.join(csDir, "Systems", "SkiResortHistory.cs"), "utf8");
  const hubCs = fs.readFileSync(path.join(csDir, "Systems", "SkiResortHubUISystem.cs"), "utf8");
  const csFlags = {};
  for (const m of (histCs.match(/class HistoryFlags\s*\{([\s\S]*?)\}/) || [, ""])[1].matchAll(/const byte (\w+) = (\d+);/g)) csFlags[m[1]] = Number(m[2]);
  csFlags.Current = Number((hubCs.match(/public const int HistoryFlagCurrent = (\d+);/) || [, "-1"])[1]);
  eq("T20.5 HISTORY_FLAG = C# HistoryFlags (stored bits) + HistoryFlagCurrent (binding only)", BIND.HISTORY_FLAG, csFlags);
  const historyUsers = allSrc.filter(([p, s]) => /\bhistory\$/.test(s) && !/bindings\.ts$/.test(p)).map(([p]) => path.relative(srcDir, p).split(path.sep).join("/"));
  eq("T20.6 history$ is subscribed only by the History view, the Guests view, the season page, the Overview, the News page and the open area list (C# builds `history` only while it is observed)", historyUsers.sort(), ["hub/AreaList.tsx", "hub/GuestsView.tsx", "hub/HistoryView.tsx", "hub/NewsView.tsx", "hub/OverviewPage.tsx", "hub/OverviewReason.tsx", "hub/SeasonView.tsx"]);
  // T142 B7b (contract 15): the store has the depth too, so the Attraction strip's hover names a month's snow, always as the pair
  // (both labels, both fields, in one conditional block: neither number alone). A chart still has no snow line or series.
  const snowBlock = (viewSrc.match(/hovered\.snowDepthCm >= 0 \|\| hovered\.snowPct >= 0\) \? \[([\s\S]*?)\] : \[\]/) || [, ""])[1];
  eq("T20.7 History shows snow only as depth + coverage together in the strip hover (T18), never as a chart line",
    [["HUB_LOC.mountainSnowDepth", "HUB_LOC.mountainSnowCover", "hovered.snowDepthCm", "hovered.snowPct"].map((x) => snowBlock.includes(x)),
      (viewSrc.match(/snowPct|snowDepthCm/g) || []).length === (snowBlock.match(/snowPct|snowDepthCm/g) || []).length + 2],
    [[true, true, true, true], true]);
  eq("T20.8 the History tile shows a glyph, not a number from `history` (ViewTiles never reads history$)", /history\$/.test(read(path.join("hub", "ViewTiles.tsx"))), false);
  // T21 source checks for what the pure rules cannot see: two money series (income blue, costs red, the validated pair) and the
  // legend Income / Costs / Net. Lines take linePoints. The chart hatches gaps and has a scale gutter with "0". The status line
  // renders STATUS_SNOW with depth and coverage. The receipt has six operator cells, no "of 200". Whole city has no attraction
  // control or strip. The view uses our own History glyph.
  const chartSrc = read(path.join("hub", "HistoryChart.tsx"));
  const statusSrc = read(path.join("hub", "StatusBlock.tsx"));
  const tilesSrc = read(path.join("hub", "ViewTiles.tsx"));
  eq("T21.1 B2: HISTORY_COLOR income / costs = the game's --city-income-color / --city-expenses-color; one income and one cost series; legend Income, Costs, Net",
    [/income: "rgba\(65, 216, 128, 0\.8\)"/.test(chartSrc), /costs: "rgba\(223, 95, 127, 0\.8\)"/.test(chartSrc), (viewSrc.match(/const incomeUp: ChartSeries\[\] = \[([^\]]*)\]/) || [, ""])[1].split("key:").length - 1,
      (viewSrc.match(/const costsDown: ChartSeries\[\] = \[([^\]]*)\]/) || [, ""])[1].split("key:").length - 1,
      ["HUB_LOC.historyIncome) }", "HUB_LOC.historyCosts) }", "HUB_LOC.historyNet), line: true }"].every((x) => viewSrc.includes(x))], [true, true, 1, 1, true]);
  eq("T21.2 B3: every line through linePoints; gap hatch; scale gutter with a \"0\" label",
    [(viewSrc.match(/points: linePoints\(/g) || []).length, chartSrc.includes("gapMarks(slots"), chartSrc.includes("hatchPath("), chartSrc.includes('node: "0"'), /value: \(i\) => b\(i\)\.(skiDays|net|attraction)/.test(viewSrc)],
    [5, true, true, true, false]);
  eq("T21.3 B5a: the status line renders STATUS_SNOW (or its inch form, T130) from snowDepthCm and snowPct (snow is two numbers, T18)",
    ["HUB_FMT.statusSnow", "HUB_FMT.statusSnowIn", "l.snowDepthCm", "l.snowPct", "useUnits().depthImperial"].map((x) => statusSrc.includes(x)), [true, true, true, true, true]);
  eq("T21.4 B6: operator cells on the receipt, one running sum: trails + lifts + school + terrain parks x x = sum, x diminishing returns, = the terrain's points, + lodge base, x efficiency, = result; no SCORE_OF key left",
    [(overview.match(/op="([^"]*)"/g) || []).map((m) => m.slice(4, -1)), tuples.has("SkiResort.Hub.SCORE_OF")],
    [["", "+", "+", "+", "×", "×", "=", "×", "=", "+", "×", "="], false]);
  eq("T21.5 B7a: the Attraction strip only in area scope, always on there (no check box since the 2026-11-07 redesign)",
    [viewSrc.includes('const attraction = scope === "area";'), viewSrc.includes("attractionToggle"), viewSrc.includes("<CheckBox")], [true, false, false]);
  // T22 the Finances column holds the Net's eight rows in order, and they add up to netMonth (C#'s invariant: Σ max(0, income) −
  // Σ max(0, cost). -1 reads 0). An income row is hidden only while it is 0. The harness rows satisfy the invariant and equal
  // their area's month in progress in History.
  const N8 = { ticketsThisMonth: 1000, lodgeIncomeMonth: 200, lessonIncomeMonth: 50, passIncomeMonth: 3000, liftChargedMonth: 300, runCostMonth: 100,
    buildingsSoFar: 400, wagesSoFar: 600, busChargedMonth: 0 };
  eq("T22.1 netRows: the nine rows in the column's order, income +, costs -", [R.netRows(lv(3, false, N8)).map((r) => r.id), R.netRows(lv(3, false, N8)).map((r) => r.sign)],
    [["tickets", "lodge", "lessons", "passes", "lifts", "runs", "bus", "buildings", "wages"], [1, 1, 1, 1, -1, -1, -1, -1, -1]]);
  eq("T22.1b the bill of the ski buses is in the Net; the Ski bus row shows only with money",
    [R.netRowsTotal(lv(3, false, Object.assign({}, N8, { busChargedMonth: 150 }))),
      R.netRowShown("bus", lv(3, false, { depots: 0, busChargedMonth: 0 }), { passShare: 0 }), R.netRowShown("bus", lv(3, false, { depots: 1, busChargedMonth: 0 }), { passShare: 0 }),
      R.netRowShown("bus", lv(3, false, { depots: 0, busChargedMonth: 9 }), { passShare: 0 })], [2700, false, false, true]);
  // The player text repeats the coach bill: SkiBusRules.cs is the truth.
  const busRules = fs.readFileSync(path.join(csDir, "Systems", "SkiBusRules.cs"), "utf8");
  const bill = ["BillFixedPerMonth", "BillPerKmPerMonth"].map((k) => new RegExp(k + " = (\\d+)f;").exec(busRules)?.[1]);
  const localeCs = fs.readFileSync(path.join(csDir, "LocaleEN.cs"), "utf8");
  const depotTexts = localeCs.split("\n").filter((l) => /DESCRIPTION\[SkiBusDepot\]|BUILD_TIP_DEPOT"|MONEY_TIP\[BusBooked\]|BUILD_SHORT\[Depot\]/.test(l));
  // A player text that names our building says Ski Bus Stop or bus stop. "Bus depot" is the game's own building.
  const playerTexts = [localeCs, fs.readFileSync(path.join(csDir, "Settings", "LocaleEN.cs"), "utf8")].flatMap((f) => f.split("\n").filter((l) => !/^\s*\/\//.test(l)).map((l) => l.replace(/\{ "[^"]*",/, "")));
  eq("T22.1c the stop's texts name the bill of its bus and no bus depot of the city",
    [bill, depotTexts.length, depotTexts.filter((l) => l.includes("1,500 a month, plus 300 a month for each km")).length, depotTexts.filter((l) => /bus line|\d buses/i.test(l)).length,
      playerTexts.filter((l) => /"[^"]*\bdepots?\b/i.test(l))],
    [["1500", "300"], 4, 2, 0, []]);
  eq("T22.2 netRowsTotal: 4250 - 1400 = 2850; an unknown row (-1) reads 0; all unknown = 0",
    [R.netRowsTotal(lv(3, false, N8)), R.netRowsTotal(lv(3, false, Object.assign({}, N8, { lodgeIncomeMonth: -1, wagesSoFar: -1 }))),
      R.netRowsTotal(lv(3, false, Object.fromEntries(Object.keys(N8).map((k) => [k, -1]))))], [2850, 3250, 0]);
  const C0 = { passShare: 0 }, C50 = { passShare: 50 };
  eq("T22.3 netRowShown: lodge / lessons / passes hidden only while they hold no money; costs and tickets always",
    [R.netRowShown("lodge", lv(3, false, { lodgeSpendMonth: 0, lodgeIncomeMonth: 0 }), C0), R.netRowShown("lodge", lv(3, false, { lodgeSpendMonth: 0, lodgeIncomeMonth: 5 }), C0),
      R.netRowShown("lessons", lv(3, false, { lessonsThisMonth: 0, lessonsLastMonth: 0, lessonIncomeMonth: 0 }), C0),
      R.netRowShown("lessons", lv(3, false, { lessonsThisMonth: 0, lessonsLastMonth: 0, lessonIncomeMonth: 80 }), C0),
      R.netRowShown("passes", lv(3, false, { passesSoldSeason: 0, passHoldersThisMonth: 0, passHoldersLastMonth: 0, passIncomeMonth: 0 }), C0),
      R.netRowShown("passes", lv(3, false, { passesSoldSeason: 0, passHoldersThisMonth: 0, passHoldersLastMonth: 0, passIncomeMonth: 0 }), C50),
      R.netRowShown("passes", lv(3, false, { passesSoldSeason: 0, passHoldersThisMonth: 0, passHoldersLastMonth: 0, passIncomeMonth: 9 }), C0),
      R.netRowShown("tickets", lv(3), C0), R.netRowShown("wages", lv(3), C0)],
    [false, true, false, true, false, true, true, true, true]);
  const harnessWin = {};
  vm.runInNewContext(fs.readFileSync(path.resolve(__dirname, "..", "harness", "scenarios.js"), "utf8"), { window: harnessWin, Math, Object, JSON });
  const harnessRows = [];
  for (const [name, sc] of Object.entries(harnessWin.SkiScenarios)) {
    for (const l of sc.resortLive || []) {
      const h = (sc.history || []).find((x) => x.sign.index === l.sign.index && x.sign.version === l.sign.version);
      const last = h ? HR.lastKeyOf(h) : 0;
      harnessRows.push([name, l.sign.index, R.netRowsTotal(l) === l.netMonth, h ? HR.sumRange(h, "month", last, last, last).net === l.netMonth : true]);
    }
  }
  eq("T22.4 harness: every live row's nine rows add up to its netMonth, and its area's month in progress in History nets to the same",
    harnessRows.filter((r) => !r[2] || !r[3]), []);
  const moneySrc = read(path.join("hub", "MoneyView.tsx"));
  eq("T22.5 MoneyView draws the nine Net rows from their fields; the season pass total sits in the Season pass fold, below the plan",
    [["l.ticketsThisMonth", "l.lodgeIncomeMonth", "l.lessonIncomeMonth", "l.passIncomeMonth", "l.liftChargedMonth", "l.runCostMonth", "l.buildingsSoFar", "l.wagesSoFar", "l.busChargedMonth"].map((x) => moneySrc.includes(x)), /id="pass"[\s\S]{0,300}?<PassLine [^\n]*\n\s*<PassRows [^\n]*\n\s*<\/Fold>/.test(moneySrc), (moneySrc.match(/<PassRows /g) || []).length],
    [[true, true, true, true, true, true, true, true, true], true, 1]);
  // T29 a building tile shows what the building draws, from the prefab. BUILDING_DRAW must equal every building
  // prefab's ServiceConsumption (upkeep only where CityServiceBuilding bills it), its Workplace (or SkiCatalog's SignJobs for a roadless
  // row) and its BuildingTerraformOverride's terrain state (BUILDING_DRAW.terrain): no block or neither flag = "level", m_DontRaise only =
  // "cut" (the fill window is empty, BuildingUtils.cs:614-617, so the lot only cuts), both = "slope". A "cut" lot must keep its flat zone
  // in the lot (|m_LevelMinOffset| < 100 m, not block A's 1600 m away), or the pad it cuts has no level plane. m_DontLower alone is no state.
  const mirror = path.resolve(__dirname, "..", "..", "..", "gamedata-mirror", "ImportedData");
  const catalogCs = fs.readFileSync(path.join(csDir, "Systems", "SkiCatalog.cs"), "utf8");
  // T210 (1.0.2): two icon sets. The prefab m_Icon is <Name>.png (bare, the vanilla menu look); the hub Build strip keeps the card,
  // <Name>Card.png. Every BUILD_ITEM_ICON must resolve to a Card file in the mirror, and every Card file must have its bare twin
  // with other bytes (a bulk copy of a card run over the prefab icons, or a hub id left on a prefab icon, fails here).
  {
    const iconDir = path.join(mirror, "SkiResortIcons");
    const byCid = {};
    for (const f of fs.readdirSync(iconDir).filter((f) => f.endsWith(".png.cid"))) byCid[fs.readFileSync(path.join(iconDir, f), "utf8").trim()] = f.slice(0, -4);
    // The rope line's icons join the mirror with its import; until then their ids come from the staged files.
    const staged = path.join(mirror, "..", "..", "tools", "r290", "icons");
    if (fs.existsSync(staged)) for (const f of fs.readdirSync(staged).filter((f) => f.endsWith(".png.cid"))) byCid[fs.readFileSync(path.join(staged, f), "utf8").trim()] ??= f.slice(0, -4);
    const hubFiles = Object.entries(ITEMS.BUILD_ITEM_ICON).map(([id, url]) => [id, byCid[String(url).replace("assetdb://global/", "")] || "(no file)"]);
    const notCard = hubFiles.filter(([, f]) => !f.endsWith("Card.png")).map(([id, f]) => id + " -> " + f);
    // The twelve flat glyphs (lift lines, run types, cat track, fence, rope line) keep the card in the menu too (owner verdict G1, 2026-11-16):
    // their twin is byte-identical on purpose. Every other Card file must differ from its twin.
    const KEEP_CARD = new Set(["SkiChairliftLine", "SkiDetachableLine", "SkiGondolaLine", "SkiTramLine", "SkiTBarLine", "SkiRunCatTrackA", "SkiRunGroomedA",
      "SkiRunNaturalA", "SkiRunNightA", "SkiRunSnowmakingA", "SkiSafetyFence", "SkiRopeLine"]);
    // The snow sheds have no prefab icon (no UIObject: the hub is their only menu), so their Card has no bare twin.
    const HUB_ONLY = new Set(["SkiSnowShed08", "SkiSnowShed16", "SkiSnowShed24"]);
    const cards = fs.readdirSync(iconDir).filter((f) => f.endsWith("Card.png"));
    const twins = cards.filter((c) => { const base = c.replace(/Card\.png$/, ""); const b = path.join(iconDir, base + ".png");
      if (HUB_ONLY.has(base)) return fs.existsSync(b);
      if (!fs.existsSync(b)) return true;
      const same = fs.readFileSync(b).equals(fs.readFileSync(path.join(iconDir, c)));
      return KEEP_CARD.has(base) ? !same : same; });
    eq("T17.13 (T210) the hub shows the Card set; each Card file has a twin (bare, other bytes; the twelve flat glyphs identical; the hub-only sheds none)", [notCard, twins, cards.length + (fs.existsSync(path.join(iconDir, "SkiRopeLineCard.png")) ? 0 : 1) + (fs.existsSync(path.join(iconDir, "SkiAvalancheCannonCard.png")) ? 0 : 1) >= hubFiles.length], [[], [], true]);
  }
  const blocksOf = (txt) => {
    const re = /"\$type": "\d+\|Game\.Prefabs\.(\w+), Game"/g; const at = []; let m;
    while ((m = re.exec(txt))) at.push({ i: m.index, name: m[1] });
    return at.map((b, k) => ({ name: b.name, text: txt.slice(b.i, k + 1 < at.length ? at[k + 1].i : txt.length) }));
  };
  const num = (t, fld) => { const m = new RegExp('"' + fld + '": (-?[0-9.]+)').exec(t); return m ? Number(m[1]) : 0; };
  const terrainOf = (tf) => {
    if (!tf) return "level";
    const flag = (fld) => { const all = [...tf.text.matchAll(new RegExp('"' + fld + '": (true|false)', "g"))]; return all.length ? all[all.length - 1][1] === "true" : false; };
    const dr = flag("m_DontRaise"), dl = flag("m_DontLower");
    if (dr && dl) return "slope";
    if (dl) return "fill only (no state)";
    if (!dr) return "level";
    const lm = /"m_LevelMinOffset": \{[^}]*"x": (-?[0-9.]+),\s*"y": (-?[0-9.]+)/.exec(tf.text);
    return lm && Math.abs(Number(lm[1])) < 100 && Math.abs(Number(lm[2])) < 100 ? "cut" : "cut, flat zone out of the lot (no state)";
  };
  const prefabDraw = (id, prefab) => {
    const txt = fs.readFileSync(path.join(mirror, prefab, prefab + ".Prefab"), "utf8");
    const bl = blocksOf(txt);
    const cons = bl.find((b) => b.name === "ServiceConsumption");
    const billed = bl.some((b) => b.name === "CityServiceBuilding");
    const work = bl.find((b) => b.name === "Workplace");
    const tf = bl.find((b) => b.name === "BuildingTerraformOverride");
    // The catalog row that names this build id (rows start at "new LodgeDef(" / "new PatrolDef(" / "new SchoolDef("), with its signJobs if any.
    const rows = catalogCs.split(/new (?:LodgeDef|PatrolDef|SchoolDef|DepotDef)\(/).slice(1).map((r) => r.slice(0, r.indexOf(")")));
    const own = rows.find((r) => r.includes('"' + id + '"'));
    const sj = own ? /signJobs: (\d+)/.exec(own) : null;
    const signJobs = sj ? Number(sj[1]) : 0;
    // a row with prefabUpkeep / prefabJobs bills its running Upkeep / Jobs (ResortParkRulesSystem P5 writes them over the
    // prefab at every load), so the tile shows the running numbers, not the shipped file's.
    const runUpkeep = own && /prefabUpkeep:/.test(own) ? Number(/ upkeep: (\d+)/.exec(own)[1]) : -1;
    // A base station shows the jobs of its finished lift (LiftTypeSpec.Jobs, in catalog order)
    const stationAt = ["baseStation", "baseStationDetachable", "baseStationGondola", "baseStationTram", "baseStationTbar"].indexOf(id);
    const liftJobs = stationAt < 0 ? 0 : Number((/ Jobs = (\d+),/.exec(catalogCs.split("new LiftTypeSpec\n")[stationAt + 1] || "") || [])[1]);
    const runJobs = own && /prefabJobs:/.test(own) ? Number(/ jobs: (\d+)/.exec(own)[1]) : -1;
    return { prefab, upkeep: cons && billed ? (runUpkeep >= 0 ? runUpkeep : num(cons.text, "m_Upkeep")) : 0, power: cons ? num(cons.text, "m_ElectricityConsumption") : 0,
      water: cons ? num(cons.text, "m_WaterConsumption") : 0, garbage: cons ? num(cons.text, "m_GarbageAccumulation") : 0,
      workers: (runJobs >= 0 ? runJobs : (work ? num(work.text, "m_Workplaces") : 0)) || signJobs || liftJobs,
      terrain: terrainOf(tf) };
  };
  // A building whose prefab is not imported yet (its NAMES line ends in "pending", and the mirror has no file) has nothing to compare with.
  const waits = (prefab) => !fs.existsSync(path.join(mirror, prefab)) && new RegExp('"' + prefab + '"; // BuildingPrefab, item \\w+, pending').test(catalogCs);
  const drawIds = Object.keys(ITEMS.BUILDING_DRAW);
  const buildingIds = ITEMS.BUILD_ITEMS.filter((m) => m.kind !== "line" && m.kind !== "run" && m.kind !== "fence" && m.kind !== "shed").map((m) => m.id);
  eq("T29.1 BUILDING_DRAW has one row per building tile (sign, lodges, school, patrol, stations, operations), none for lines, runs, the fence or the sheds", drawIds, buildingIds);
  eq("T29.2 every BUILDING_DRAW row equals its prefab (consumption, billed upkeep, workers / SignJobs, terrain state level / cut / slope; a lodge's and the Ski Bus Stop's running numbers from SkiCatalog)",
    drawIds.filter((id) => !waits(ITEMS.BUILDING_DRAW[id].prefab)).filter((id) => JSON.stringify(prefabDraw(id, ITEMS.BUILDING_DRAW[id].prefab)) !== JSON.stringify(ITEMS.BUILDING_DRAW[id]))
      .map((id) => id + " prefab " + JSON.stringify(prefabDraw(id, ITEMS.BUILDING_DRAW[id].prefab))), []);
  const linkText = [...tuples.entries()].filter(([, v]) => /join(s|ed)? (this ski area's |the )?Welcome Sign|(near|on) (this ski area's |the |a )?(selected )?Welcome Sign|needs staff/i.test(v)).map(([k]) => k);
  eq("T29.3 no hub text tells the player a building joins or goes near the Welcome Sign, or that it \"needs staff\" (T129)", linkText, []);
  // A depth is a number with cm or ft, or with in not followed by a word ("0 in Options", "0 in the net" are not depths). Checked
  // on the text WITHOUT its placeholders, so a {DEPTH} text cannot also bake a threshold. The first version let "3 ft reached" and
  // "opens at 3 ft (91 cm)" slip through because of the "ft + word" exception and the {DEPTH} exemption (DECISIONS 381).
  const bakedDepth = [...tuples.entries()].filter(([, v]) => /\d\s*(cm|ft)\b|\d\s*in\b(?!\s+[A-Za-z])/.test(v.replace(/\{[A-Z_]+\}/g, ""))).map(([k]) => k);
  eq("T29.4 no hub text bakes a snow depth (the open depth is C#'s and changes, T133; depth goes through {DEPTH})", bakedDepth, []);
  // T29.5: the run tooltip's {OPEN} / {KEEP} come from hubRules SNOW_OPEN_CM / SNOW_KEEP_CM, which must equal RunSnowRules.cs (T183).
  const snowRulesCs = fs.readFileSync(path.join(csDir, "Systems", "RunSnowRules.cs"), "utf8");
  const csDepthCm = (name) => { const m = snowRulesCs.match(new RegExp("const float " + name + " = ([0-9.]+)f;")); return m ? Math.round(parseFloat(m[1]) * 100) : -1; };
  eq("T29.5 hubRules snow bars equal RunSnowRules.cs (SkiableDepthM, KeepDepthM) in cm", [R.SNOW_OPEN_CM, R.SNOW_KEEP_CM], [csDepthCm("SkiableDepthM"), csDepthCm("KeepDepthM")]);
  eq("T29.5b the trail bars equal RunSnowRules.cs (NaturalSkiableDepthM, NaturalKeepDepthM) in cm",
    [R.SNOW_OPEN_NATURAL_CM, R.SNOW_KEEP_NATURAL_CM], [csDepthCm("NaturalSkiableDepthM"), csDepthCm("NaturalKeepDepthM")]);
  // T29.5c a row's bars (RunSnowRules.TrailOpenBarM): one pair for every trail, snow guns or not; a 1.0.x run area (trailKind 0) keeps its own
  const bars = (trailKind, gunSpacingM) => { const b = R.snowBarsCm({ trailKind, gunSpacingM }); return b.open + "/" + b.keep; };
  eq("T29.5c snowBarsCm by trail kind, snowmaking or not",
    [bars(2, -1), bars(4, -1), bars(1, 0), bars(3, 0), bars(1, 40), bars(3, 60), bars(0, -1), bars(0, 0), bars(0, 40)],
    ["50/16", "50/16", "50/16", "50/16", "50/16", "50/16", "91/30", "91/30", "91/30"]);
  eq("T29.5e C# reads the same bars for every trail, snow guns or not", [/TrailOpenBarM\(RunFeatures f\) => NaturalSkiableDepthM;/.test(snowRulesCs), /TrailKeepBarM\(RunFeatures f\) => NaturalKeepDepthM;/.test(snowRulesCs)], [true, true]);
  eq("T29.5d RunList names the row's own bars (snowBarsCm), never the gun bars for every row",
    [read(path.join("hub", "RunList.tsx")).includes("snowBarsCm(row)"), /depthArg\(SNOW_(OPEN|KEEP)_CM\)/.test(read(path.join("hub", "RunList.tsx")))], [true, false]);
  const stripSrc = read(path.join("hub", "BuildStrip.tsx"));
  const buildTilesSrc = read(path.join("hub", "buildTiles.tsx"));
  const dockSrc = read(path.join("hub", "BuildDock.tsx"));
  eq("T29.5 the tile tooltip (and the vanilla dock) draws the vanilla rows from BUILDING_DRAW (Power / VolumePerMonth / WeightPerMonth / MoneyPerMonth) and the terrain line",
    ["...drawFacts(e.id, t)", "Unit.Power", "Unit.VolumePerMonth", "Unit.WeightPerMonth", "Unit.MoneyPerMonth", "HUB_LOC.terrainSlope", "HUB_LOC.terrainLevel", "HUB_LOC.terrainCut", "TERRAIN_LINE[d.terrain]"].map((x) => buildTilesSrc.includes(x)),
    [true, true, true, true, true, true, true, true, true]);
  // T30 the Runs and Lifts views list every row (no pager) and carry listAll, the class the layout test lets scroll.
  const listViews = ["RunsView.tsx", "LiftsView.tsx"].map((v) => read(path.join("hub", v)));
  eq("T30.1 Runs / Lifts: every row in one list (styles.listAll), no useFitPage, no <Pager>",
    listViews.map((v) => [v.includes("styles.listAll"), /useFitPage|<Pager/.test(v)]), [[true, false], [true, false]]);
  // PG.1 (1.0.4 price edges, owner harness pass: "page jumps around a lot"): the view pager keeps the rows in view. After a re-page the
  // shown page follows the row that was first on it, until the player pages (hubRules.anchoredPage, fit.tsx useViewPager).
  {
    const PG = [0, 0, 0, 1, 1, 2];
    eq("PG.1 pager anchor: no anchor = the asked page, within the count", [R.anchoredPage(PG, 1, -1, -1), R.anchoredPage(PG, 5, -1, -1), R.anchoredPage([], 2, -1, -1)], [1, 2, 0]);
    eq("PG.1 pager anchor: a re-cut moves the anchor row to another page, the view follows it", [R.anchoredPage(PG, 1, 2, 1), R.anchoredPage(PG, 2, 4, 2)], [0, 1]);
    eq("PG.1 pager anchor: the player paged (asked != the anchor's page): the asked page", [R.anchoredPage(PG, 2, 3, 1), R.anchoredPage(PG, 0, 3, 1)], [2, 0]);
    eq("PG.1 pager anchor: an anchor row past the rows is ignored", R.anchoredPage(PG, 1, 9, 1), 1);
    eq("PG.1 fit.tsx pages by the anchor", /anchoredPage\(pageOf, state\.current\.page/.test(fs.readFileSync(path.join(srcDir, "hub", "fit.tsx"), "utf8")), true);
    // PG.1b (the History blink, measured in game): page 2 shown, anchor = its first row Y (index 3). A note row comes on page 1 and pushes
    // page 1's last row X onto page 2's top. When the note goes, X goes back to page 1. Re-anchoring to X made page 1 come back by itself.
    {
      const before = [0, 0, 0, 1, 1, 1, 2], withNote = [0, 0, 0, 1, 1, 1, 1, 2];   // the note is row 1: X is row 3, Y is row 4
      const keep = R.nextAnchorRow(withNote, 4, R.anchoredPage(withNote, 1, 4, 1));
      eq("PG.1b anchor: a pushed-in row never takes the anchor (Y stays, page 2 stays when the note goes)",
        [keep, R.anchoredPage(before, 1, keep - 1, 1), R.nextAnchorRow(before, 3, 2), R.nextAnchorRow(before, -1, 1), R.nextAnchorRow([], -1, 0)],
        [4, 1, 6, 3, -1]);
      eq("PG.1b fit.tsx keeps the anchor by nextAnchorRow", /rows\[nextAnchorRow\(pageOf, anchorIdx, shown\)\]/.test(fs.readFileSync(path.join(srcDir, "hub", "fit.tsx"), "utf8")), true);
    }
    // PG.2: row heights by margin-box tops, so a row's margin-top never counts in the row above it (a divider at a page's end flipped
    // between pages every two frames: the tooltip pass that never went quiet at 2160 x 1.5)
    // PG.3 (r8-testpass B1): Gameface's getComputedStyle returns "4rem" and a root font size of "0.0520833vw" (1 px of rem per 1920 px of
    // width); Chrome returns px, so the harness cannot catch a parseFloat. cssPx converts; fit.tsx reads every length through it.
    const r4k = R.rootFontPx("0.0520833vw", 3840, 2160), r1080 = R.rootFontPx("0.0520833vw", 1920, 1080);
    eq("PG.3 root rem from a vw root (1080p, 4K), from px, unparsable = 16", [Math.round(r1080 * 1000) / 1000, Math.round(r4k * 1000) / 1000,
      R.rootFontPx("16px", 1920, 1080), R.rootFontPx("", 1920, 1080), R.rootFontPx("auto", 1920, 1080)], [1, 2, 16, 16, 16]);
    eq("PG.3 a Gameface margin of \"4rem\" in px (1080p, 4K), and the other units", [Math.round(R.cssPx("4rem", r1080, 1920, 1080) * 100) / 100,
      Math.round(R.cssPx("4rem", r4k, 3840, 2160) * 100) / 100, R.cssPx("4px", r4k, 3840, 2160), R.cssPx("12", 2, 100, 100), R.cssPx("10vh", 2, 100, 500),
      R.cssPx("2.5REM", 2, 0, 0), R.cssPx("auto", 2, 100, 100), R.cssPx("", 2, 100, 100), R.cssPx(undefined, 2, 100, 100), R.cssPx("1em", 2, 100, 100)],
      [4, 8, 4, 12, 50, 5, 0, 0, 0, 0]);
    {
      const fitSrc = fs.readFileSync(path.join(srcDir, "hub", "fit.tsx"), "utf8");
      eq("PG.3 fit.tsx reads lengths through cssPx (no bare parseFloat of a computed style)", [/parseFloat\(cs\./.test(fitSrc), /cssPx\(v, rem, w, h\)/.test(fitSrc)], [false, true]);
    }
    // SL.1 (r8-testpass B2): after a commit the slider holds the asked value until any echo from C# (a paused game took up to 5 s,
    // n=5), with an 8 s cap for no answer
    eq("SL.1 pending holds: no echo yet / the asked echo / another echo (clamped or refused) / nothing pending",
      [R.pendingHolds(120, 100, 100), R.pendingHolds(120, 100, 120), R.pendingHolds(120, 100, 115), R.pendingHolds(null, 100, 100)], [true, false, false, false]);
    eq("SL.1 the cap outlasts the slowest paused echo seen (5 s)", R.PENDING_ECHO_MS > 5000 && R.PENDING_ECHO_MS <= 10000, true);
    {
      const sl = fs.readFileSync(path.join(srcDir, "hub", "Slider.tsx"), "utf8");
      eq("SL.1 Slider.tsx uses the rule (no fixed 3 s)", [/pendingHolds\(pend\.v, pend\.from, value\)/.test(sl), /setPend\(null\), PENDING_ECHO_MS/.test(sl), /PENDING_MS = 3000/.test(sl)], [true, true, false]);
    }
    // PG.2: margin-box tops (see above)
    eq("PG.2 fit.tsx measures margin-box tops", /getBoundingClientRect\(\)\.top - mt\[i\]/.test(fs.readFileSync(path.join(srcDir, "hub", "fit.tsx"), "utf8")), true);
  }
  // SV.1 (r8-testpass T288): with the game's Snow visuals off the runs draw almost no snow. The Runs view says so in a note, shown only
  // while C# reports the option off (CityStats.snowVisualsOff, read live in SkiSnowInjectionSystem.GetSnowSummary), and the harness has the case.
  {
    const rv = fs.readFileSync(path.join(srcDir, "hub", "RunsView.tsx"), "utf8");
    const sc = fs.readFileSync(path.join(__dirname, "..", "harness", "scenarios.js"), "utf8");
    eq("SV.1 Runs view: the note only while snowVisualsOff, a harness case with it on",
      [/\{city\.snowVisualsOff && \(/.test(rv), /HUB_LOC\.runsNoteSnowVisuals/.test(rv), /"Ash Flat, snow visuals off"[\s\S]{0,400}snowVisualsOff: true/.test(sc)],
      [true, true, true]);
  }
  // T31 (DECISIONS 423b) the cat track delete: only for a picked cat track or trail, armed by the first click
  // and sent by the second. The trigger is the deleteCatTrack one (C# queues it and applies it in OnUpdate).
  const runList = read(path.join("hub", "RunList.tsx"));
  // The Delete button is the last one of the picked trail's card (CardButtons), so every list row keeps the same columns.
  const propRowsSrc = read(path.join("hub", "RunPropControls.tsx"));
  // A trail is refunded (deleteTrail); an old cat track keeps deleteCatTrack.
  eq("T31.1 Delete is the picked cat track's or trail's only (RunPropRows), no list row draws one",
    [/<CardButtons del=\{catTrack \? \{[^]*?onDelete: \(\) => hubTriggers\.deleteCatTrack\(row\.entity\) \} : undefined\}>/.test(propRowsSrc),
      propRowsSrc.includes("onDelete: () => hubTriggers.deleteTrail(row.entity) }}>"), runList.includes("<DeleteButton")], [true, true, false]);
  // r99: DeleteButton lives in parts.tsx (the shared widgets)
  const partsTsx = read(path.join("hub", "parts.tsx"));
  const trashAt = partsTsx.indexOf("export function DeleteButton(");
  const trashSrc = trashAt < 0 ? "" : partsTsx.slice(trashAt, partsTsx.indexOf("\n}\n", trashAt));
  eq("T31.2 two clicks: the first arms (setArmed(true); return), the second calls onDelete",
    [/if \(!armed\) \{\s*setArmed\(true\);\s*return;/.test(trashSrc), /setArmed\(false\);\s*onDelete\(\);/.test(trashSrc)], [true, true]);
  // .rowPen is invisible outside a list row (opacity 0 until its row is hovered or picked): the released trash in the details was never seen
  const srcHub = path.join(srcDir, "hub");
  eq("T31.2b Delete is a word in a visible button; only the list rows' pen has .rowPen", [trashSrc.includes("styles.rowPen"), /\{armed \? labels\[1\] : labels\[0\]\}/.test(trashSrc),
    fs.readdirSync(srcHub).filter((f) => f.endsWith(".tsx") && fs.readFileSync(path.join(srcHub, f), "utf8").includes("styles.rowPen"))], [false, true, ["parts.tsx"]]);
  eq("T31.3 the arm times out (4 s) and picking another run disarms (RunPropRows keyed by the focused run)",
    [trashSrc.includes("useResetAfter(armed, () => setArmed(false), 4000)"), read(path.join("hub", "RunsView.tsx")).includes("<RunPropRows key={focusedId} row={focusedRow} editing={reshaping} draw={draw} parkWhy={parkWhy} live={focusedLive} liftName={focusedLift} gating={gating} night={nightOf(focusedRow)} closedSeason={closedSeason} joins={joins} gain={starGain(starsOf(stars, selected), STAR_PART.Trail)} convert={convert} />")], [true, true]);
  eq("T31.4 an old run that waits has the way to the conversion on its card, and every old run but a cat track says what deletes it; a deleted trail says how it comes back",
    [/\{convert && <Act label=\{t\(HUB_LOC\.convertLineOffer\)\} onSelect=\{\(\) => hubTriggers\.convertCard\(true\)\} \/>\}/.test(propRowsSrc),
      propRowsSrc.includes("{!catTrack && <div className={styles.noteArea}><div className={styles.note1}>{t(HUB_LOC.runOldDelete)}</div></div>}"),
      read(path.join("hub", "RunsView.tsx")).includes("const convert = convertWaiting(useValue(convert$));"),
      propRowsSrc.includes("lines: [back, catTrack && t(HUB_LOC.trailDeleteGround), t(HUB_LOC.trailDeleteUndo)]")], [true, true, true, true]);
  eq("T31.5 a dock chip that is off is no button, so its tooltip (why it is off) shows: Create, Lights, Park",
    [(dockSrc.match(/isabled \? <div className=\{cx\(styles\.dockChip, styles\.dockChipOff/g) ?? []).length, /styles\.dockChip[^\n]*\n?[^\n]* disabled=/.test(dockSrc)], [2, false]);
  // T32 one trail tile: a graded road (the cat track kind) and one that only digs are chips of the Shape row (setDrawRun("ground")), read from
  // drawRun; the old cat track tool's Delete mode, its value and both triggers are gone (the Runs row's trash still deletes a cat track).
  eq("T32.1 no cat track tool values or triggers left; drawRun carries catTrack and skiWay (off)",
    [BIND.BINDING.catTrackDeleteMode, BIND.TRIGGER.setCatTrackDeleteMode, BIND.BINDING.catTrackSkiWay, BIND.TRIGGER.setCatTrackSkiWay,
      BIND.FALLBACK.drawRun.catTrack, BIND.FALLBACK.drawRun.skiWay, BIND.TRIGGER.deleteCatTrack, BIND.HUB_CONTRACT >= 107],
    [undefined, undefined, undefined, undefined, false, false, "deleteCatTrack", true]);
  eq("T32.2 the Shape row holds Trail | Graded road | Dig only | Bowl; the first three send setDrawRun(\"ground\", TRAIL_GROUND); no Park chip and no Dig only check beside it",
    [(dockSrc.match(/ground\("(trail|road|dig)", HUB_LOC\.\w+, HUB_LOC\.\w+, TRAIL_GROUND\.(AsIs|Graded|DigOnly)\)/g) ?? []).length,
      dockSrc.includes('hubTriggers.setDrawRun("ground", id)'), JSON.stringify(BIND.TRAIL_GROUND), /setDrawRun\("(skiWay|catTrack)"/.test(dockSrc),
      dockSrc.includes("focusKey={FOCUS_DISABLED}")], [3, true, '{"AsIs":0,"Graded":1,"DigOnly":2}', false, true]);
  eq("T32.3 OkFooter reads no cat track tool value (the mode comes with drawRun; ok panel only: the mismatch footer has no dock)",
    [stripSrc.includes("catTrackDeleteMode$"), stripSrc.includes("catTrackSkiWay$"),
      /dock/.test(stripSrc.slice(stripSrc.indexOf("export const MISMATCH_FOOTER"), stripSrc.indexOf("export const MISMATCH_FOOTER") + 120))], [false, false, false]);
  eq("T32.4b Even slope: a chip of a graded road that sends setDrawRun(\"evenSlope\", on); drawRun carries it (off, contract 120)",
    [BIND.FALLBACK.drawRun.evenSlope, dockSrc.includes('hubTriggers.setDrawRun("evenSlope", draw.evenSlope ? 0 : 1)'), dockSrc.indexOf('key: "evenSlope"') > dockSrc.indexOf("function roadCells("), BIND.HUB_CONTRACT >= 120],
    [false, true, true, true]);
  {
    const cs = fs.readFileSync(path.join(__dirname, "..", "..", "SkiResortMod", "Systems", "SkiResortHubUISystem.DrawRun.cs"), "utf8");
    eq("T32.4c Smooth rolls: the chip before Even slope sends setDrawRun(\"smoothRolls\", on), off by default (contract 165); each of the two turns the other off; a graded road has no more cells than the two pages hold",
      [BIND.FALLBACK.drawRun.smoothRolls, dockSrc.includes('hubTriggers.setDrawRun("smoothRolls", draw.smoothRolls ? 0 : 1)'), dockSrc.indexOf('key: "smoothRolls"') < dockSrc.indexOf('key: "evenSlope"'), BIND.HUB_CONTRACT >= 165,
        cs.includes('key == "evenSlope" ? on : settings.CatTrackGradeConstant && !on;') && cs.includes('key == "smoothRolls" ? on : settings.CatTrackSmoothRolls && !on;'),
        (dockSrc.slice(dockSrc.indexOf("function roadCells("), dockSrc.indexOf("function treeCells(")).match(/\n    (\{ key: |\w+Cell\(|\.\.\.headCells)/g) ?? []).length <= 1 + 2 * (2 * R.DOCK_ROWS - 1)],
      [false, true, true, true, true, true]);
  }
  eq("T32.4 the first row of a trail and of a road is one function: strokes that wait show Create and Cancel, else the shapes; a picked trail takes the whole dock",
    [(dockSrc.match(/\.\.\.headCells\(draw, t, buildKey\),/g) ?? []).length, dockSrc.includes("return draw.pending && !draw.direct ? pendingCells(draw, buildKey, t) : [shapeCell(draw, t)];"),
      dockSrc.includes("&& !sameEntity(draw.picked, NULL_ENTITY)) return pickedCells(draw, t, d ? d.stars : null);")], [2, true, true]);
  eq("T32.6 a built trail's Ground row sends setTrailGround with TRAIL_GROUND and shows what a road costs; its Undo shows only for its own last step; a refused grade has its note",
    [(propRowsSrc.match(/set\(TRAIL_GROUND\.(AsIs|Graded|DigOnly)\)/g) ?? []).length, propRowsSrc.includes("hubTriggers.setTrailGround(row.entity, g)"),
      propRowsSrc.includes("cost(row.roadCost)") && propRowsSrc.includes("cost(row.digCost)"), propRowsSrc.includes("{row.undo && <Act"),
      propRowsSrc.includes("r.ground ? HUB_LOC.trailGroundRefused")], [3, true, true, true, true]);
  eq("T32.5 (contract 108) Snowmaking on new cat tracks and Snapping start on; Snapping, lights and signs are one cell each for a trail and a road",
    [BIND.FALLBACK.drawRun.trackGuns, BIND.FALLBACK.drawRun.snap, dockSrc.includes('hubTriggers.setDrawRun("trackGuns", on ? 1 : 0)'),
      dockSrc.includes('hubTriggers.setDrawRun("snap", on ? 1 : 0)'), (dockSrc.match(/^    snapCell\(draw, t\),/gm) ?? []).length, BIND.HUB_CONTRACT >= 108],
    [true, true, true, true, 2, true]);
  // T34 hub text states what a player cannot find by trying: no how-to for a road snap, a tool's stop or a plain click (PIPELINE).
  const obvious = /\bsnap\b|like a path|point at a (bar|tile)|click (here |again )?to (stop|close|turn|fly|open|show|list|pick)|^pick (the|a) /i;
  const hubTuples = read(path.join("hub", "hubText.ts")).split("\n")
    .map((l) => /\["(?:SkiResort|Assets)[^"]*", "([^"]*)"\]/.exec(l)).filter(Boolean).map((m) => m[1]);
  eq("T34 no over-instructive hub text", [hubTuples.length > 500, hubTuples.filter((s) => obvious.test(s))], [true, []]);
  // T34b (DECISIONS 676 / 677) lever lines read "To <goal>, <action>.", never "X raises it" ("Better lodges raise it", "lodges raise that
  // limit"). Over every en-US entry (locale/en-US.json: hub, tools, Options, assets) and every hubText tuple. "To raise it" passes.
  // LEVER_ALLOW: a line that names a cause, not a lever (weather), with its reason.
  const leverForm = /(?<!\bto )\b(raises?|lowers?|adds?)\s+(it|that|them)\b|\b(better|bigger|more|larger)\s+\w+\s+(raises?|adds?|lowers?)\b/i;
  const LEVER_ALLOW = new Set([
    "SkiResort.Hub.TOURISTS_TIP[Snow]",          // snowfall and storms: weather, not a lever
    "SkiResort.Tooltip.QUICK_PROMPT[Preview]",   // "add it back": a trail of the plan, no lever
  ]);
  const enUs = JSON.parse(fs.readFileSync(path.resolve(__dirname, "..", "..", "..", "locale", "en-US.json"), "utf8"));
  const leverPairs = [...Object.entries(enUs), ...read(path.join("hub", "hubText.ts")).split("\n")
    .map((l) => /\["((?:SkiResort|Assets)[^"]*)", "([^"]*)"\]/.exec(l)).filter(Boolean).map((m) => [m[1], m[2]])];
  eq("T34b lever lines: no \"X raises it\" form", [Object.keys(enUs).length > 1500, [...new Set(leverPairs.filter(([k, s]) => !LEVER_ALLOW.has(k) && leverForm.test(s)).map(([k]) => k))]], [true, []]);
  // T-noun a player text names its subject and its moment: it never opens with a pronoun that points at nothing ("It counts at the end"), and an
  // end is the end of something. Weather ("It is too warm") is no pronoun of that kind, and the chirps are
  // people talking.
  const pronounFirst = /^(?:(?:It|They|Its|Their|Those)\b(?! is too (?:warm|cold))|(?:This|That|These) (?:is|are|was|were|will|does|do|can|counts?|has|have|needs?)\b)/;
  const loneEnd = /\bat the end\b(?! of\b)/i;
  eq("T-noun the rule on its own examples", ["It counts at the end", "Counts at the end", "This is checked yearly", "It is too warm for snow guns.", "This plan costs more", "The trails close at the end of May"]
    .map((x) => pronounFirst.test(x) || loneEnd.test(x)), [true, true, true, false, false, false]);
  eq("T-noun no player text opens with a bare pronoun or says \"at the end\" without of what",
    [...new Set(leverPairs.filter(([k, x]) => !k.startsWith("SkiResort.Chirp[") && (pronounFirst.test(x) || loneEnd.test(x))).map(([k, x]) => `${k} = ${x}`))], []);
  // T34c (r27 tooltip sweep) T34 for the tools' cursor prompts and notices, which live in LocaleEN.cs only (Trail, LiftTool, LiftTooltip,
  // CatTrack, GladeTooltip, Tooltip.QUICK_PROMPT). A prompt names a hidden shortcut or a rule, never a standard control: no "right click
  // closes / goes back / cancels / leaves / stops", no Esc, no "Point at", no "Release to build / move / place", no "Drag to move".
  // A right click that does a real job ("Right-click deletes this trail", "Right click reopens the region") passes.
  const toolHowTo = /right[ -]?click (closes|goes back|steps back|cancels|leaves|stops)|\besc(ape)?\b|^point at|\brelease (it )?to (build|move|set|place|put|change|cut)|\bdrag to (move|widen|narrow)|any camera move/i;
  const toolPairs = [...locale.matchAll(/\{ "(SkiResort\.(?:GladeTooltip|CatTrack|LiftTool|LiftTooltip|Trail|Tooltip\.QUICK_PROMPT)[^"]*)", "((?:[^"\\]|\\.)*)" \}/g)];
  eq("T34c no standard-control how-to in the tools' prompts (LocaleEN.cs)", [toolPairs.length > 150, toolPairs.filter((m) => toolHowTo.test(m[2])).map((m) => m[1])], [true, []]);
  // T-budget (r27 tooltip sweep, "a picture is worth 1000 words") a per-view character budget of the hub text, so the text cannot creep
  // back. A view's count is the English of every HUB_LOC / HUB_FMT entry its files name (each entry once per view); "tools" is every tool
  // prompt and notice of T34c. The limits are the r27 result plus about 3 %. A view that needs more text cuts elsewhere first; raising a
  // limit is a decision with its reason in this comment. r31: the Buildings view (r30) joins at its merged size, 245, plus 3 % (the
  // r31 sweep cut MERGED_FOLD_TIP, LIFT_EDIT_TIP and RUN_PROPS_UNPAID and shortened the Buildings tooltips first). r33: 253 -> 307 (+54) for
  // BUILDINGS_TIP[TooFar] (53 characters, the reach a Not counted merged row lacked in game), 298 used plus 3 %. HUB_BUDGET_PRINT=1
  // prints every view's count. r114: build 3100 -> 3300 for the Safety family's Signs tile and dock (its name, its one fact, the dock's two row
  // labels: 120 characters), 3199 used plus 3 %. overview 17300 -> 17650 and lifts 2450 -> 2500 for the
  // states the hub misread (Closed for the night · opens, the closed / stopped mixes, the Lifts close / open clock rows, the no-riders
  // problem rows and tip, the Lifts tile's not-running count): about 270 and 6 characters over, plus a small margin. r132: overview 17650 -> 17700
  // for the autumn note and its tram variant (TODAY_FMT[Autumn] / [AutumnTram], 108 characters: October no longer reads "in summer").
  // r133: overview 17700 -> 18100 for the hub truth wave (the summer line with the season's month, Grooming tonight and its tip, the two
  // danger events, the Trails tile's snow-to-open tip, "covered" on the snow pair): about 212 characters over the r132 count, plus about 1 %.
  // r141: overview 18100 -> 18250 for the long-line band row and its two-line tip, the riders/h total (about 102 characters over, plus a small margin).
  {
    // overview 18250 -> 18450, lifts 2500 -> 2550, money 5200 -> 5250 for hub wave 5 (one word per lift state, the off-season line,
    // the summer price lines, the island lift's note, the skier and spending tips; about 150 / 30 / 5 characters over, plus a small margin).
    // r157: overview 18450 -> 18560 for the closed-season lines (H2: an old save waiting for the conversion read "Closed for the summer" in
    // February; the status line and the Today note name the conversion, a closed winter reads "No trail is open.": 104 characters), tools
    // 12500 -> 12660 for the trail readout's singular forms (G4: "Room for 1 skiers a day"; three _ONE keys, 158 characters).
    // r160: lifts 2550 -> 2730 for a summer tram's sightseers (Follow a rider, the sightseers' way tip) and a closed lift's
    // walkers (Still on the way and its tip): 168 characters over, plus a small margin. overview 18560 -> 18660 for the closed school and
    // lodges lines by cause (O1: "Closed: no open trail", "Lodges closed until the old runs are converted"; 83 characters over, plus a margin).
    // r163: overview 18660 -> 18720 for the Lifts row's sightseeing tram line (F2: "Trams count in full for sightseeing, ..."; 46 over, plus a margin).
    // r163: tools 12660 -> 12720 for the trail readout's lot warning (F3: "Crosses the lot of {NAME}" and its "and {N} more" form; 48 over, plus a margin).
    // r168: tools 12720 -> 12800 for the Welcome Sign lot line (T2: "Crosses the lot of the Welcome Sign" and its "and {N} more" form; 71 over, plus a margin).
    // overview 19000 holds the Lifts row's reasons ("2 of 7 running · 3 storm hold · 2 no power": six reason forms in place of five
    // whole-row sentences), "Limited", the neutral empty Events line and three day events, plus a margin. lifts 2750 holds "Open until
    // {TIME}" beside "Last ride", plus a margin. lifts 2750 -> 2790 for the tram row's storm fact ("Stops only in the strongest storms.", 35 over, plus a margin).
    // overview 19300 adds the folded loose-end line and the depth labels that name what they average. 19200 held the loose-end band row (two forms and its two-line tip) and the snow stake's units, plus a margin.
    // overview 19300 -> 19400 for "Closed: waiting for snow" and its two Today notes, and the 24 h snow row's month fact (59 over, plus a margin).
    // tools: 13200 held the halfpipe earthworks notices (the bed depth, water, a building, another trail, the ground; the Earthworks line)
    // and the measured value with its limit in the slope, bend and evenness notices; 13300 adds the park wait lines and the morning-check closed line. 13400: the other station's name twice in the "faces away" lines.
    // buildings 355 holds the staff line and the split of a lodge that carries the ski area's jobs and a margin.
    // Merged rounds: overview 19400 -> 19500 (the staff line beside the season texts, 27 over) and money 5250 -> 5300 (the off-season tip names the lifts, 24 over).
    // build 3400 holds the trail tool's Snapping check (its name and its one tip, which says what still joins when it is off; the
    // tip is 92 characters), plus a small margin.
    // overview 19500 -> 19600: the row and the two tips of a lodge whose cat track stops short (how far, and of what), 74 over.
    // build 3400 -> 3480: the one fact line of the grooming shed tile and of the pump house tile (67 characters, 63 over), plus a small margin.
    // Contract 113: trails 10500 -> 10560 (why a trail is not groomed or its guns stand still, 36 over), lifts 2790 -> 2820 (the rated sum in the
    // capacity tooltip, 2 over), buildings 355 -> 1240 (the grooming shed and pump house folds, the snowmaking order, the season's notice).
    // buildings 1240 -> 1320: what missed grooming costs in guests, with the rule in its tooltip (76 over).
    // money 5300 -> 5620: the lesson price of a ski area (its line, four tooltip lines and the button; 304 over), plus a small margin.
    // money 5620 -> 5800: what sets the pass limit (three lines, one shows), the two ways to charge more on their own lines (159 over).
    // overview 19600 -> 19720: the row "Guests not arriving in time" with its tip, and the Top resort mark (86 over), plus a small margin.
    // overview 19720 -> 19770, buildings 1320 -> 1360: what snowmaking misses (no pump house, or off on every trail), found in a first town played
    // from zero: the pump house read "Open", the hub "No problems", and no snow came.
    // overview 19770 -> 19800: the status tooltip of an area closed by its own season months (25 over).
    // trails 10700 -> 11010: the season line, its two months and their tooltips (292 over), plus a small margin.
    // City limits: tools 13400 -> 13640 (the refusals of a trail, bowl, cat track and halfpipe outside the city, and Connect's "no other trail";
    // 180 over), build 3480 -> 3520 (the dock's Create reason, 8 over), trails 10560 -> 10700 (why Connect left a trail's end loose, 81 over).
    // money 5800 -> 5950: a pass by the player's season months (its worth, and the season left for a late buyer; 138 over).
    // money 5950 -> 6190: passes sold out, in a line of its own with the numbers (three lines, one shows), and what the limit is made of (197 over).
    // lifts 2820 -> 2850, build 3520 -> 3570: a T-bar's storm line and its menu line (24 and 68 characters, drawn for a T-bar only).
    // tools 13640 -> 14290: why the ground does not suit a T-bar, one sentence each (eight reasons, one shows; 625 over).
    // overview 19800 -> 19900, tools 14290 -> 14400: a T-bar's rope that is low or high names bars, not chairs (71 and 76 over).
    // tools 14400 -> 14470: why a T-bar's bottom station needs flatter ground, a refusal of its own (60 over).
    // history 2250 -> 1420, season 2080: the season totals and the income and cost mix moved to the season page.
    // overview 19900 -> 19790: the six texts of the loose trail ends left with their band rows (the trail's row marks them); the season tiles' tooltip
    // and the temperature on the waiting-for-snow line came.
    // money 6190 -> 6330: the slider's line for the next season's pass (own and automatic price), the whole automatic rule in the tooltip.
    // trails 11010 -> 11050: Connect's tooltip says why a loose end matters (the sentence of the band row that left; 22 over), plus a small margin.
    // lifts 2920 -> 2960, money 6330 -> 6380: why a closed lift still costs its full price at night (37), and why no pass is for sale (47).
    // lifts 2850 -> 2920: when the lower upkeep of a closed lift counts, and that it adds no attraction then (65 over).
    // buildings 1360 -> 1380, tools 14470 -> 14500: the button that adds snow guns to every trail of an area without any, and the trail fee that
    // names the snow guns in it (the price has to show before the click).
    // buildings 1380 -> 1640, build 3570 -> 3645, tools 14500 -> 14555: before the player pays for snow guns, the area they cover and the area the
    // pumps feed, the closed trails left out, the second click, and why the check is on (one of each pair shows).
    // page 2690: the first page (OverviewPage, OverviewReason, WorthALook, SeasonNet). It reads as sentences: each fault and hint says what it costs, and
    // of the 30 such sentences at most three stand on the page at once.
    // build 3645 -> 3960: the small card while a tool runs: its switch and what is wrong with the drawn trail or lift line (one line shows).
    // build 3960 -> 4025: the lift's card says its price and skiers per hour, and the Parts tile what is behind it.
    // tools 14555 -> 14650: rise, skiers per hour and price of the lift under the cursor, before the second click.
    // tools 14650 -> 14800: a lift in one act: which station does not fit, the city's land, another lift in the works, the money back (one shows).
    // tools 14800 -> 14960: a lift that ended because the player took another tool, and a road or building under a span at a station (one shows).
    // page 2690 -> 2780, overview 19790 -> 20200: skiing that an error stopped, for everybody or on the trails, for some hours or until the next load, and a
    // lift that takes no guests (five rows, three tips, two cost lines; one row shows).
    // build 4025 -> 4065: the price of several drawn trails or cat tracks says of how many it is.
    // news 580 -> 595: a broken record's line and its x. records 400: the names of thirteen records (six show), the folds, the date words.
    // page 2780 -> 3060: the opening guide (FirstSteps): what misses for the first ski day, why a lift has no power, what the first skier waits for. One step has text at a time.
    // lifts 2960 -> 3060: the switch that opens the two lifts of a mid station in summer, what it does and what both cost a month (three texts).
    // build 4065 -> 4215, tools 14960 -> 15065 (15090 with "not today" and the plainer names of the avalanche morning): a trail is built when the button comes up (the check and its tip) and a click picks one (its bar, and
    // one prompt per act beside the cursor, one shows); the five words of the old Mode row left. trails 11050 -> 11290: a built trail's Ground row
    // with what a road costs, and its Undo (232 over).
    // page 4810 -> 4830: why the upper lift of a mid station has no power (one of the reasons, one shows).
    // page 4060 -> 4810, season 2080 -> 2220: the resort stars (nine things a star can need, at most three show) and the season card.
    // page 3060 -> 3810: the avalanche morning (MorningRow): its line, the three choices with their times, and one short tooltip each. One line of six shows.
    // 3810 -> 4060: the quiet morning (its title, its line in two forms, its second choice and two tooltips) and the number of trails to blast.
    // overview 19384 -> 19434: the line of the Today page for a blast (two forms, one shows).
    // overview 20200 -> 19384, card 816: the building card stands beside the game's panel, not in the Overview. The two budgets together are the
    // overview's old one.
    // trails 11290 -> 11430: the planner's cards (three plan names, the lifts and trails, the price and its tip, the skiers, the line that says a pick drops the player's changes) in place of its How many row.
    // page 4830 -> 5600: the season goals (fifteen kinds of goal, three show in a fold), their tip and their two lines on the season card.
    // page 5600 -> 6040: what a ski area is known for: one line under the stars, its tip names what the four need.
    // page 6040 -> 6620: what the stars 3 to 5 ask for (the counts, the extras, the good months with their reasons); three show, the others in a fold and in tips.
    // page 6620 -> 6760: a row that is put aside says until when, and an avalanche row is put aside for the day only
    // page 6760 -> 6840: the length that a trail and a lift need, in the first star's rows and in the Big mountain tip; what counts as an extra, by name.
    // page 6840 -> 6880: the tip of the goal "No full ski month at a loss" says which ski months do not count.
    // page 6880 -> 6980: a month too full for the fifth star names what set the room (trails, lodges or lifts; one of them shows, in a tip).
    // guests 5650 -> 5710: the room's tip after sunset, when only the lit trails count (in place of the trails' tip).
    // overview 19434 -> 19460, card 816 -> 1010, buildings 1640 -> 1795, build 4215 -> 4365: the avalanche cannon: its line of the Today page (two
    // forms, one shows), its card (six lines, at most four show), why one clears nothing (four lines, one shows), its tile.
    // overview 19460 -> 19600: the trail ends that stop short of another trail are one hint again, with their number (one, several, its tooltip).
    // page 6980 -> 7010: the trail end hint of "Worth a look" and what a full ski month is, two rounds together.
    // All down (r398): the texts are shorter and a row and its tooltip no longer say the same thing.
    // records 400 -> 500: four more records of avalanches, two units of snow, and a size has its word.
    // build 4070 -> 4098: the row "Mid station" of a held gondola station with its three ways (Straight, Left, Right).
    // page 6590 -> 6735: an avalanche that nobody prevents and that can hit a building or a lift (two forms, one shows), one row for several large blasts, and what a trail
    // that stays closed costs: its snow stays.
    // page 6830 -> 7170: four more things a ski area can be known for (names of two to five words, one or two show) and what they need, in the tip.
    // tools 14750 -> 14890: the game's bulldozer says what a click on a trail does and how to take it back, and that a drag removes a whole lift line.
    // lifts 2840 -> 2945: the Delete lift button, with what goes, what comes back and that nothing brings the lift back in its tooltip.
    // The limits leave about a third of free room on purpose: they catch a page that doubles its text, and never ask for a shorter sentence. Clear
    // text that needs more room gets a higher limit; whether it fits is the layout check's answer.
    const HUB_TEXT_BUDGET = { page: 10800, news: 900, records: 700, overview: 25600, card: 1700, trails: 15100, lifts: 4400, guests: 7000, buildings: 2500, money: 9400, history: 1600, season: 2500, build: 6100, tools: 21400 };
    const VIEW_FILES = {
      page: ["OverviewPage", "FirstSteps", "OverviewReason", "WorthALook", "MorningRow", "SeasonNet", "ResortStars", "SeasonGoals"],
      news: ["NewsView"],
      records: ["Records"],
      overview: ["AttractionView", "StatusBlock", "ViewTiles", "SyncCard", "SnowReport", "TodayCard", "HubHeader", "AreaList", "StartCard"],
      card: ["BuildingCard"],
      trails: ["RunsView", "RunList", "RunPropControls", "QuickRunsControls", "ConvertCard", "TrailMap", "TreeControls", "SeasonDates"],
      lifts: ["LiftsView", "LiftTable", "LiftRiders"],
      guests: ["GuestsView", "LodgeSeats", "SkierFolds"],
      buildings: ["BuildingsView", "Operations"],
      money: ["MoneyView", "LessonPrice"],
      history: ["HistoryView", "HistoryChart"],
      season: ["SeasonView", "SeasonLink", "RevenueChart", "SeasonCard"],
      build: ["BuildDock", "BuildStrip", "buildTiles", "ToolCard"],
    };
    const english = new Map();
    for (const m of read(path.join("hub", "hubText.ts")).matchAll(/^\s*([A-Za-z0-9_]+): \["[^"]+", "((?:[^"\\]|\\.)*)"\]/gm)) if (!english.has(m[1])) english.set(m[1], m[2]);
    const used = {};
    for (const [view, files] of Object.entries(VIEW_FILES)) {
      const props = new Set();
      for (const f of files) for (const m of read(path.join("hub", f + ".tsx")).matchAll(/\bHUB_(?:LOC|FMT)\.([A-Za-z0-9_]+)/g)) props.add(m[1]);
      used[view] = [...props].reduce((a, p) => a + (english.get(p) || "").length, 0);
    }
    used.tools = toolPairs.reduce((a, m) => a + m[2].length, 0);
    if (process.env.HUB_BUDGET_PRINT) console.log("T-budget used: " + JSON.stringify(used));
    eq("T-budget hub text per view within its budget (characters; view: used > budget)", [english.size > 1000,
      Object.keys(HUB_TEXT_BUDGET).filter((v) => !(used[v] > 0) || used[v] > HUB_TEXT_BUDGET[v]).map((v) => `${v}: ${used[v]} > ${HUB_TEXT_BUDGET[v]}`)], [true, []]);
  }
  // T-join (r33, in-game a562bbd3: "Off: no made snow, no upkeep To change how many stand ...") a hub function that joins strings with
  // " " into one tooltip (RunList featureTip, which the build dock reuses) runs sentences together unless every part ends a sentence. The joined
  // sets: every HUB_LOC entry named in a src/hub function body that calls .join(" ") (functions with no HUB_LOC entry, such as class name
  // or SVG point joins, are not text). Each such entry's English ends in ".", "!" or "?". The check also names the sets it found, so a
  // parse that finds none cannot pass. r34: also every function that builds a sentence tooltip from a `lines` array and hands it to
  // TipLines (`<TipLines lines={[...lines`: the spacing slider's tip, RunPropControls spacingTip, whose FeeFirst / FeePaid / Spacing lines
  // had no final period), title line included.
  {
    const english = new Map();
    for (const m of read(path.join("hub", "hubText.ts")).matchAll(/^\s*([A-Za-z0-9_]+): \["[^"]+", "((?:[^"\\]|\\.)*)"\]/gm)) if (!english.has(m[1])) english.set(m[1], m[2]);
    const hubDir = path.join(srcDir, "hub");
    const sets = [];
    for (const f of fs.readdirSync(hubDir).filter((n) => /\.tsx?$/.test(n)).sort()) {
      const src = fs.readFileSync(path.join(hubDir, f), "utf8");
      for (const jm of src.matchAll(/\.join\(" "\)|<TipLines lines=\{\[\.\.\.lines\b/g)) {
        const start = Math.max(src.lastIndexOf("\nfunction ", jm.index), src.lastIndexOf("\nexport function ", jm.index));
        const body = src.slice(start < 0 ? 0 : start, jm.index);
        const keys = [...new Set([...body.matchAll(/\bHUB_LOC\.([A-Za-z0-9_]+)/g)].map((m) => m[1]))];
        if (keys.length > 0) sets.push({ at: f + ":" + (src.slice(0, jm.index).split("\n").length), keys });
      }
    }
    const bad = [];
    for (const s of sets) for (const k of s.keys) if (!/[.!?]$/.test(english.get(k) || "")) bad.push(`${s.at} ${k}: "${english.get(k)}"`);
    eq("T-join every hub string joined with \" \" or listed as lines into one tooltip ends a sentence (found the RunList featureTip " +
      "set and the spacing tip set; bad list)",
      [sets.filter((s) => /^RunList\.tsx:/.test(s.at) && s.keys.includes("runPropsGunsOff") && s.keys.includes("trailPropsSpacing")).length,
        sets.filter((s) => /^RunPropControls\.tsx:/.test(s.at) && ["runPropsSpacingTip", "runPropsSpacingTipCatTrack", "runPropsFeeFirst", "runPropsFeePaid"]
          .every((k) => s.keys.includes(k))).length, bad],
      [1, 1, []]);
  }
  // T-units (r33, in-game a562bbd3 on an imperial save: the status line read "within 800 m") the lodge reach is SLOPESIDE_M (C#
  // SkiDayRules.SlopesideMaxM, also MergeRules' TooFar), shown through numArg(..., Unit.Length) in the player's unit: NEXT[Lodge] and
  // BUILDINGS_TIP[TooFar] carry {DIST}, BuildStrip and BuildingsView fill it, NEXT_LINE1 has no lodge entry left.
  {
    const dayCs = fs.readFileSync(path.join(csDir, "Systems", "SkiDayRules.cs"), "utf8");
    const mergeCs = fs.readFileSync(path.join(csDir, "Systems", "MergeRules.cs"), "utf8");
    const hubTextSrc = read(path.join("hub", "hubText.ts")), strip = read(path.join("hub", "BuildStrip.tsx")), bldView = read(path.join("hub", "BuildingsView.tsx"));
    const nextBlock = hubTextSrc.slice(hubTextSrc.indexOf("export const NEXT_LINE1"), hubTextSrc.indexOf("};", hubTextSrc.indexOf("export const NEXT_LINE1")));
    eq("T-units.1 SLOPESIDE_M equals C# SkiDayRules.SlopesideMaxM, and MergeRules' TooFar is that reach",
      [R.SLOPESIDE_M, new RegExp("SlopesideMaxM = " + R.SLOPESIDE_M + "f;").test(dayCs), /TooFar = 2,\s*\/\/ linked, but farther than SlopesideMaxM/.test(mergeCs)], [800, true, true]);
    eq("T-units.2 the lodge hint and the too-far tooltip take {DIST} in the player's length unit; no lodge entry in NEXT_LINE1",
      [/nextLodge: \["SkiResort\.Hub\.NEXT\[Lodge\]", "[^"]*\{DIST\}[^"]*"\]/.test(hubTextSrc), /\blodge:/.test(nextBlock),
        strip.includes("<LocText entry={HUB_FMT.nextLodge} args={{ DIST: numArg(SLOPESIDE_M, Unit.Length) }} />"),
        bldView.includes("entry={HUB_FMT.buildingsTipTooFar} args={{ DIST: numArg(SLOPESIDE_M, Unit.Length) }}"),
        /\{ "SkiResort\.Hub\.NEXT\[Lodge\]", "[^"]*\{DIST\}[^"]*" \}/.test(locale)],
      [true, false, true, true, true]);
  }
  // T-units.3..5 (r34, the r33 list of metric player strings) every rule distance a player string states comes from the C# constant that
  // enforces it, in the player's unit. .3: each hubRules RULE_DIST_M copy equals its C# constant (every along-line lift row's serve radius and
  // top margin too, so a per-type change cannot hide behind the fixed-grip const). .4: each text is a HUB_FMT entry whose placeholders the
  // render site fills with numArg of that copy (lengths Unit.Length, the lift's top margin Unit.Height), and no HUB_LOC reference is left.
  // .5: the C#-drawn ALIGN_NO_PARTNER takes {DIST} from SkiStationAlignSystem.PartnerRadiusM through DisplayText.Length.
  {
    const cs = (rel) => fs.readFileSync(path.join(csDir, "Systems", rel), "utf8");
    const D = R.RULE_DIST_M || {};
    const catalog = cs("SkiCatalog.cs");
    const patrolBlock = catalog.slice(catalog.indexOf("public static class Patrol"), catalog.indexOf("}", catalog.indexOf("public static class Patrol")));
    const fixedGrip = catalog.slice(catalog.indexOf("public static class FixedGrip"), catalog.indexOf("}", catalog.indexOf("public static class FixedGrip")));
    const tuning = cs("SkiSlopeOverlaySystem.cs");
    const rows = [...catalog.matchAll(/ServeRule = ServeRuleKind\.AlongLine, ServeRadiusM = ([^,]+), TopMarginM = ([^,]+),/g)].map((m) => [m[1], m[2]]);
    const rowOk = (v, want, fg) => v === fg || v === want + "f";
    const consts = [
      ["parking", /public const float RadiusM = (\d+)f;/.exec(cs("SkiParkingRules.cs"))],
      ["walk", /public const double WalkMaxM = (\d+)\.0;/.exec(cs("SkiDayRules.cs"))],
      ["summitLift", /public const float SummitServedRadiusM = (\d+)f;/.exec(catalog)],
      ["summitTrail", /public const float SummitRunRadiusM = (\d+)f;/.exec(catalog)],
      ["liftServe", /public const float ServeRadiusM = (\d+)f;/.exec(fixedGrip)],
      ["liftTopMargin", /public const float TopMarginM = (\d+)f;/.exec(fixedGrip)],
      ["catTrackLink", ((m) => m && /OutlineM = 0\.5f \* LinkM;/.test(cs("BaseAreaRules.cs")) ? [m[0], String(m[1] / 2)] : null)(/public const float LinkM = (\d+)f;/.exec(cs("BaseAreaRules.cs")))],
      ["patrol", /public const float RadiusM = (\d+)f;/.exec(patrolBlock)],
      ["cannon", /public const float ReachM = (\d+)f;/.exec(cs("AvalancheCannonRules.cs"))],
      ["slopeOverlay", /public static class Tuning[\s\S]*?public const float RadiusM = (\d+)f;/.exec(tuning)],
      ["plannerScanSide", /public const float MaxScanSideM = (\d+)f;/.exec(cs("PlanGeometry.cs"))],   // r36: QUICK_STATUS[TooLarge]
      ["busParking", /public const float SpacesM = (\d+)f;/.exec(cs("SkiBusParkRules.cs"))],
      ["busWalk", /public const float WalkM = (\d+)f;/.exec(cs("SkiBusPlanRules.cs"))],
      ["regradeDepth", /public const float MaxDepthM = (\d+)f;/.exec(cs("TrailRegradeRules.cs"))],
    ];
    eq("T-units.3 every RULE_DIST_M copy equals its C# constant; every along-line lift row serves within liftServe and liftTopMargin (name: hub / C#)",
      [Object.keys(D).length, consts.filter(([k, m]) => !m || Number(m[1]) !== D[k]).map(([k, m]) => `${k}: ${D[k]} / ${m ? m[1] : "not found"}`),
        rows.length >= 2 && rows.every(([r, t]) => rowOk(r, D.liftServe, "FixedGrip.ServeRadiusM") && rowOk(t, D.liftTopMargin, "FixedGrip.TopMarginM"))],
      [consts.length, [], true]);
    const fmtEnglish = new Map();
    const hubTextAll = read(path.join("hub", "hubText.ts"));
    const fmtBlock = hubTextAll.slice(hubTextAll.indexOf("export const HUB_FMT"));
    for (const m of fmtBlock.matchAll(/^\s*([A-Za-z0-9_]+): \["[^"]+", "((?:[^"\\]|\\.)*)"\]/gm)) if (!fmtEnglish.has(m[1])) fmtEnglish.set(m[1], m[2]);
    const L = (c) => `numArg(${c}, Unit.Length)`;
    // [file, entry, the args text at the render site, the placeholders it fills]
    const sites = [
      ["FirstSteps", "ovStepLodge", `DIST: ${L("SLOPESIDE_M")}`, ["DIST"]],
      ["buildTiles", "buildHintLodge", `DIST: ${L("SLOPESIDE_M")}`, ["DIST"]],
      ["StatusBlock", "problemTipNoLodge", `DIST: ${L("SLOPESIDE_M")}`, ["DIST"]],
      ["StatusBlock", "problemTipLodgeNotSlopeside", `DIST: ${L("SLOPESIDE_M")}`, ["DIST"]],
      ["GuestsView", "skiDaysTipNoLodge", `DIST: ${L("SLOPESIDE_M")}`, ["DIST"]],
      ["StatusBlock", "problemTipNoParkingNearLodge", `PARK: ${L("RULE_DIST_M.parking")}, WALK: ${L("RULE_DIST_M.walk")}`, ["PARK", "WALK"]],
      ["LodgeCard", "guestsTipCarSpaces", `DIST: ${L("RULE_DIST_M.parking")}`, ["DIST"]],
      ["GuestsView", "guestsTipCarSpacesAll", `DIST: ${L("RULE_DIST_M.parking")}`, ["DIST"]],
      ["GuestsView", "skiDaysTipParking", `DIST: ${L("RULE_DIST_M.parking")}`, ["DIST"]],
      ["StatusBlock", "problemTipSummitLodgeNotLiftServed", `LIFT: ${L("RULE_DIST_M.summitLift")}, TRAIL: ${L("RULE_DIST_M.summitTrail")}`, ["LIFT", "TRAIL"]],
      ["StatusBlock", "problemTipNoLift", "PCT, DIST: LIFT_SERVE, RISE: LIFT_RISE", ["PCT", "DIST", "RISE"]],
      ["StatusBlock", "problemTipRunsUnserved", "PCT, DIST: LIFT_SERVE, RISE: LIFT_RISE", ["PCT", "DIST", "RISE"]],
      ["buildTiles", "buildTipRoadOptional", `DIST: ${L("RULE_DIST_M.catTrackLink")}`, ["DIST"]],
      ["buildTiles", "buildTipPatrol", `DIST: ${L("RULE_DIST_M.patrol")}`, ["DIST"]],
      ["buildTiles", "buildTipDepot", `DIST: ${L("RULE_DIST_M.busWalk")}`, ["DIST"]],
      ["BusStop", "busSpacesTip", `DIST: ${L("RULE_DIST_M.busParking")}`, ["DIST"]],
      ["BusStop", "busParkingTip", `DIST: ${L("RULE_DIST_M.busParking")}`, ["DIST"]],
      ["BusStop", "busParkLever", `DIST: ${L("RULE_DIST_M.busParking")}`, ["DIST"]],
      ["BuildDock", "slopeOverlayTip", `DIST: ${L("RULE_DIST_M.slopeOverlay")}`, ["DIST"]],
      ["BuildDock", "slopeOverlayTipEu", `DIST: ${L("RULE_DIST_M.slopeOverlay")}`, ["DIST"]],
      ["QuickRunsControls", "quickStatusTooLarge", `DIST: ${L("RULE_DIST_M.plannerScanSide")}`, ["DIST"]],
    ];
    const hubSrc = fs.readdirSync(path.join(srcDir, "hub")).filter((n) => /\.tsx?$/.test(n)).map((n) => read(path.join("hub", n))).join("\n");
    const status = read(path.join("hub", "StatusBlock.tsx"));
    eq("T-units.4 each rule-distance text is a HUB_FMT entry with its placeholders, filled at its render site from the constant in the player's unit; no HUB_LOC reference left (bad list)",
      [sites.length, sites.filter(([f, e, args, ph]) => {
        const en = fmtEnglish.get(e) || "";
        return !ph.every((p) => en.includes("{" + p + "}")) || /\d\s*(m|km)\b/.test(en) ||
          !read(path.join("hub", f + ".tsx")).replace(/\s+/g, " ").includes(`entry={HUB_FMT.${e}} args={{ ${args} }}`) || new RegExp("HUB_LOC\\." + e + "\\b").test(hubSrc);
      }).map(([f, e]) => f + ":" + e),
        status.includes(`const LIFT_SERVE = ${L("RULE_DIST_M.liftServe")}, LIFT_RISE = numArg(RULE_DIST_M.liftTopMargin, Unit.Height);`)],
      [21, [], true]);
    const liftTip = cs("SkiLiftTooltipSystem.cs");
    eq("T-units.5 ALIGN_NO_PARTNER: {DIST} in LocaleEN, filled from SkiStationAlignSystem.PartnerRadiusM by DisplayText.Length at show time",
      [/\{ "SkiResort\.LiftTooltip\.ALIGN_NO_PARTNER", "[^"]*within \{DIST\}" \}/.test(locale),
        liftTip.includes('LocalizedString.Id(KeyAlignNoPartner, ("DIST", DisplayText.Length(SkiStationAlignSystem.PartnerRadiusM)))'),
        liftTip.includes("m_NoPartner.value = NoPartnerText();"), /internal const float PartnerRadiusM = \d+f;/.test(cs("SkiStationAlignSystem.cs"))],
      [true, true, true, true]);
    // T-units.6 (r36, the r34 report) QUICK_STATUS[TooLarge] stated "about 5 km by 5 km", a cap that no longer applied. It now takes {DIST} =
    // PlanGeometry.MaxScanSideM: the C# planner tooltip through DisplayText.Length, the hub through RULE_DIST_M.plannerScanSide (T-units.3/.4).
    // The tool reports the scan cap as TooLarge, not BadInput. TooNarrow (never returned) has no string and no enum value left.
    const quickTip = cs("QuickRunsTooltipSystem.cs"), scan = cs("QuickRunsToolSystem.Scan.cs"), contract = cs("PlanContract.cs");
    const hubText6 = read(path.join("hub", "hubText.ts"));
    eq("T-units.6 QUICK_STATUS[TooLarge] names PlanGeometry.MaxScanSideM in the player's unit (C# tooltip and hub); the scan cap says TooLarge; no TooNarrow left",
      [/\{ "SkiResort\.Tooltip\.QUICK_STATUS\[TooLarge\]", "[^"]*about \{DIST\} across\." \}/.test(locale),
        quickTip.includes('LocalizedString.Id(TooLargeKey, ("DIST", DisplayText.Length(PlanGeometry.MaxScanSideM)))'),
        scan.includes("if (PlanGeometry.SnapshotTooLarge(w, d))") && scan.includes("m_SnapTooLarge ? AutoPlanStatus.TooLarge : AutoPlanStatus.BadInput"),
        /QUICK_STATUS\[TooNarrow\]/.test(locale) || /QUICK_STATUS\[TooNarrow\]/.test(hubText6) || /^\s*TooNarrow\b/m.test(contract)],
      [true, true, true, false]);
    // T-units.7 (r37, in-game 2026-12-09) the planner's map label read 703 ft / 637 ft where the hub row read 702 ft / 636 ft (metric 214 m /
    // 194 m both): the row rounded to whole meters, then converted. Both now convert the raw meters (C# DisplayUnits.HeightText /
    // LengthText; hub meterArg -> units.ts labelMeters -> vanilla Unit.Height: toFixed(0) of 3.28084 m). The sweep replays both roundings on
    // float32 meters (the binding writes C# floats). C# converts in double with vanilla's factor (DisplayUnits.FeetPerMeterExact /
    // MetersPerYardExact); the yards path (units.ts imperialYards) is swept the same way. Both must agree everywhere; the old row path must not.
    const f32 = Math.fround, whole = (v) => Math.sign(v) * Math.round(Math.abs(v));
    const csFeet = (m) => whole(f32(m) * 3.28084), csYards = (m) => whole(f32(m) / 0.9144);
    const vanillaFeet = (m) => Number((3.28084 * m).toFixed(0));
    const hubFeet = (m) => vanillaFeet(U.labelMeters(f32(m), true)), oldFeet = (m) => vanillaFeet(Math.round(f32(m)));
    let csDiff = 0, oldDiff = 0, ydDiff = 0;
    for (let i = 0; i <= 15000; i++) {
      const m = i * 0.1 + 0.03;
      if (hubFeet(m) !== csFeet(m)) csDiff++;
      if (oldFeet(m) !== csFeet(m)) oldDiff++;
      if (m < 457.2 && U.imperialYards(U.labelMeters(f32(m), true), true) !== csYards(m)) ydDiff++;
    }
    const qrc = read(path.join("hub", "QuickRunsControls.tsx")), du = cs("DisplayUnits.cs");
    eq("T-units.7 planner rows round lengths and heights as the map labels do: labelMeters cases, the field case, a 0..1500 m sweep, the render sites (r41: tree line, region vertical)",
      [[U.labelMeters(214.3, true), U.labelMeters(214.3, false), U.labelMeters(65.44, false), U.labelMeters(-2.5, false), U.labelMeters(1234.5, false),
        Number.isNaN(U.labelMeters(NaN, false))],
        [hubFeet(214.3), csFeet(214.3), oldFeet(214.3), hubFeet(194.2), csFeet(194.2), oldFeet(194.2)], csDiff, ydDiff, oldDiff > 1000,
        du.includes("long v = imperial ? WholeD(m * FeetPerMeterExact) : Whole(m);") && du.includes("WholeD(m / MetersPerYardExact)") &&
          du.includes("public const double FeetPerMeterExact = 3.28084, MetersPerYardExact = 0.9144;"),
        /numArg\(Math\.round\([^)]*\), Unit\.(Length|Height)\)/.test(qrc),
        (qrc.match(/RISE: meterArg\([lr]\.riseM, Unit\.Height, imperial\)/g) || []).length,
        (qrc.match(/LENGTH: meterArg\([lr]\.lengthM, Unit\.Length, imperial\)/g) || []).length,
        // r41: the tree line and the region line's vertical are elevations: meterArg with Unit.Height (never feet of a rounded meter,
        // never yards or miles of Unit.Length)
        qrc.includes("meterArg(q.treeLine, Unit.Height, imperial)"), qrc.includes("V: meterArg(q.verticalM, Unit.Height, units.lengthImperial)"),
        /numArg\(q\.(treeLine|verticalM)\b/.test(qrc)],
      [[214.3, 214, 65, -3, 1234.5, true], [703, 703, 702, 637, 637, 636], 0, 0, true, true, false, 2, 2, true, true, false]);
  }
  // TB.11 (r33, in-game: a Not counted row's hover showed only its name) buildingStateTip: Closed says why; a merged Not counted row says
  // why (too far: the reach; another reason: its MERGE_STATE word); every other row adds nothing. MERGE_TOO_FAR is C#'s TooFar.
  {
    const K = BIND.BUILDING_KIND, ST = BIND.BUILDING_STATE;
    const b = (kind, state, merge) => ({ sign: E(1), building: E(2), kind, item: "", number: 0, name: "", state, tier: -1, merge, monthly: 0 });
    eq("TB.11 buildingStateTip and MERGE_TOO_FAR",
      [BR.MERGE_TOO_FAR, BR.buildingStateTip(b(K.Merged, ST.NotCounted, 2)), BR.buildingStateTip(b(K.Merged, ST.NotCounted, 1)),
        BR.buildingStateTip(b(K.Merged, ST.NotCounted, 3)), BR.buildingStateTip(b(K.Merged, ST.NotCounted, 6)), BR.buildingStateTip(b(K.Lodge, ST.Closed, -1)),
        BR.buildingStateTip(b(K.Merged, ST.Closed, 4)), BR.buildingStateTip(b(K.Lodge, ST.Open, -1)), BR.buildingStateTip(b(K.Merged, ST.Open, 0)),
        BR.buildingStateTip(b(K.Patrol, ST.Off, -1)), BR.buildingStateTip(b(K.Depot, ST.Destroyed, -1)), BR.buildingStateTip(b(K.Lodge, 9, -1))],
      [2, "tooFar", "reason", "reason", "reason", "closed", "closed", null, null, null, null, null]);
    const bldView = read(path.join("hub", "BuildingsView.tsx"));
    eq("TB.12 the Buildings row tooltip draws every buildingStateTip case",
      [bldView.includes('why === "closed" && t(HUB_LOC.buildingsTipClosed)'), bldView.includes('why === "tooFar" && <LocText'),
        bldView.includes('const reason = why === "reason" ? MERGE_STATE[r.merge] : undefined;'), bldView.includes("!!reason && t(reason)")], [true, true, true, true]);
  }
  // T24.4 (r33) AreaNameButton keeps its Tip in every state (`off` while the list is open or the area is linked): a Tip that came and went
  // remounted the button when the area list opened in the Not linked view. Tip passes `off` as the cs2/ui Tooltip's `disabled`.
  {
    const header = read(path.join("hub", "HubHeader.tsx")), partsSrc = read(path.join("hub", "parts.tsx"));
    const btn = header.slice(header.indexOf("function AreaNameButton"), header.indexOf("\n}\n", header.indexOf("function AreaNameButton")));
    eq("T24.4 AreaNameButton: one Tip in every state (off, never an undefined tip); Tip hands off to Tooltip disabled",
      // r36: the tip leads with the long entry (the header shows the short form, HUB_LOC.unlinkedShort)
      [btn.includes("<Tip tip={<TipLines lines={[t(HUB_LOC.unlinkedEntry), t(HUB_LOC.unlinkedHint)]} />} off={open || !unlinked}>"), /tip=\{[^}]*\? undefined/.test(btn),
        (partsSrc.match(/disabled=\{off \|\| undefined\}/g) || []).length], [true, false, 2]);
  }
  // T43 (DECISIONS 677) the Guests view's lodge skier-room table equals C# SkiCatalog.Lodges Capacity per tier, and SKI_DAYS_TIP[Lodges]
  // states the powder boost of SkiDayRules (PowderCapacityBoost 0.25 = "25 %").
  {
    const cap = {};
    for (const m of catalogCs.matchAll(/new LodgeDef\(\d+, "\w+", [\w.]+, "(\w+)",[\s\S]*?capacity: (\d+)/g)) cap[m[1]] = Number(m[2]);
    const rulesCs = fs.readFileSync(path.join(csDir, "Systems", "SkiDayRules.cs"), "utf8");
    const boost = /PowderCapacityBoost = ([0-9.]+)/.exec(rulesCs);
    const tipLodges = (hubTuples.find((s) => /^To fit more skiers, build more or bigger lodges/.test(s)) || "");
    eq("T43 LODGE_SKIER_ROOM = SkiCatalog capacities; the tip's powder share = PowderCapacityBoost",
      [ITEMS.LODGE_SKIER_ROOM.map(([id, n]) => [id, n, cap[id]]).filter(([, n, c]) => n !== c), ITEMS.LODGE_SKIER_ROOM.length === Object.keys(cap).length,
        boost ? tipLodges.includes(Math.round(Number(boost[1]) * 100) + "%") : "no PowderCapacityBoost"],
      [[], true, true]);
  }
  // T35 (contract 28) the Runs view's prop rows: a slider on the spacing ladder (r3/sliders; was Fewer / More, DECISIONS 601). Range from RunPropPlacerRules
  // (tools/check-run-props.js compares the constants). The rows act on the focused run.
  {
    const S = R.RUN_PROP_SPACING_STOPS, pos = (v) => Math.round(R.sliderPos(S, v) * 1000) / 1000;
    eq("T35.1 spacing stops: Off, then sparse to dense", S, [0, 200, 160, 130, 100, 80, 60, 50, 40, 30, 20]);
    // 90 m (a kind's default) sits halfway between 100 and 80, not on the Off-to-200 segment (the tightest pair wins)
    eq("T35.1b slider position: Off, 200, 90, 20, unknown", [pos(0), pos(200), pos(90), pos(20), R.sliderPos(S, NaN), R.sliderPos(S, 500)], [0, 0.1, 0.45, 1, -1, -1]);
    eq("T35.1c stop at a track fraction: ends, middle, clamped, not finite", [R.sliderStopAt(S, 0), R.sliderStopAt(S, 1), R.sliderStopAt(S, 0.5), R.sliderStopAt(S, -3), R.sliderStopAt(S, 7), R.sliderStopAt(S, NaN)],
      [0, 20, 80, 0, 20, 0]);
  }
  const propRows = read(path.join("hub", "RunPropControls.tsx"));
  const runsView = read(path.join("hub", "RunsView.tsx"));
  eq("T35.2 the rows send the two triggers, read C#'s value and are the card of the picked row, with the planner open too",
    [propRows.includes("hubTriggers.setRunGunSpacing(row.entity, m)"), propRows.includes("hubTriggers.setRunLightSpacing(row.entity, m)"), propRows.includes("row.gunSpacingM"), propRows.includes("row.lightSpacingM"),
      /const detail = focusedRow \? <RunPropRows key=\{focusedId\} row=\{focusedRow\} editing=\{reshaping\} draw=\{draw\} parkWhy=\{parkWhy\} live=\{focusedLive\} liftName=\{focusedLift\} gating=\{gating\} night=\{nightOf\(focusedRow\)\} closedSeason=\{closedSeason\} joins=\{joins\} gain=\{starGain\(starsOf\(stars, selected\), STAR_PART\.Trail\)\} convert=\{convert\} \/>/.test(runsView), /\}>\{id === focusedId && detail\}<\/CardRow>/.test(runsView)],
    [true, true, true, true, true, true]);
  eq("T35.3 a picked trail folds like a picked lift: a second click on its row",
    [/if \(pickFolds\(f\.kind === "run" \? entityId\(f\.entity\) : "", runId\(row\)\)\) \{\s*focused\$\.update\(NO_FOCUS\);/.test(runsView)], [true]);
  // T170 -> 1.1 T6: a trail's Edit opens the trail tool at it (editTrail) and names it; a pick or the tool closing clears it. A 1.0.x run area
  // has no Reshape any more (no hub path paints an area run), and nothing launches the Run tile from a row.
  eq("T35.4 Edit (T6, was Reshape T170)", [propRows.includes("hubTriggers.editTrail(row.entity)") && !propRows.includes('hubTriggers.launch("runGroomed")'),
    (propRows.match(/reshapeRun\$\.update\(row\.entity\);/g) || []).length === 2 && !/reshapeRun\$\.update\([^)]*NULL_ENTITY/.test(propRows),
    read(path.join("hub", "BuildStrip.tsx")).includes("useEffect(() => { if (!draw.active) reshapeRun$.update(NULL_ENTITY); }, [draw.active]);"),
    /const onPick = useCallback\(\(row: RunRow\) => \{\s*reshapeRun\$\.update\(NULL_ENTITY\);/.test(runsView)], [true, true, true, true]);
  eq("T35.3 every trail but a natural one shows its running cost, a cat track too (billed by plan area while its guns can run)",
    [read(path.join("hub", "TrailCard.tsx")).includes("const cost = row.kind !== RUN_KIND.Natural && row.bound ?"), read(path.join("hub", "TrailCard.tsx")).includes("{cost && <InfoLine label={t(HUB_LOC.runCost)} value={cost} />}")], [true, true]);

  // T36 (geometry limits warn, never refuse: DECISIONS 600) code 30 LiftBend: a dim band row naming the lift, the bend (detail = tenths) and the
  // tower (count). Its click flies to the bent tower (focusLift with the tower node as subject and no top, SkiResortHubUISystem).
  eq("T36.1 code 30: variant liftBend, click lift, info glyph", [BIND.PROBLEM.LiftBend, R.problemVariant(P(A, 30, 1, { count: 7, detail: 124 })),
    R.problemClick(P(A, 30, 1)), R.problemIcon(P(A, 30, 1)).tone], [30, "liftBend", "lift", "info"]);
  {
    const status = read(path.join("hub", "StatusBlock.tsx"));
    eq("T36.2 row 30 drawn with its FMT text (DEG from detail / 10, N from count) and its tip",
      [status.includes("HUB_FMT.problemLiftBend} args={{ NAME, DEG: numArg(p.detail / 10, Unit.Angle), N }}"),
        status.includes("HUB_LOC.problemTipLiftBend")], [true, true]);
  }
  // T37 code 31 LiftTrainLimit: a dim band row naming the lift and the tower (count) whose rope goes past what its sheave train follows.
  // Its click flies to that tower like LiftBend (subject = the tower node, no top).
  eq("T37.1 code 31: variant liftTrainLimit, click lift, info glyph", [BIND.PROBLEM.LiftTrainLimit,
    R.problemVariant(P(A, 31, 1, { count: 7 })), R.problemClick(P(A, 31, 1)), R.problemIcon(P(A, 31, 1)).tone],
    [31, "liftTrainLimit", "lift", "info"]);
  {
    const status = read(path.join("hub", "StatusBlock.tsx"));
    eq("T37.2 row 31 drawn with its FMT text (N from count) and its tip",
      [status.includes("HUB_FMT.problemLiftTrainLimit} args={{ NAME, N }}"), status.includes("HUB_LOC.problemTipLiftTrainLimit")],
      [true, true]);
  }
  // T38 code 32 LiftLowSpan: a dim band row naming the lift, its carriers (pct 1 = cabins, 2 = bars), their height (detail tenths, 0 = touching)
  // and the span (count / more = tower numbers, 0 = a station). Its click flies to the low point (subject = the span's edge, no top).
  eq("T38.1 code 32: variant liftLowSpan, click lift, info glyph", [BIND.PROBLEM.LiftLowSpan,
    R.problemVariant(P(A, 32, 1, { count: 3 })), R.problemClick(P(A, 32, 1)), R.problemIcon(P(A, 32, 1)).tone],
    [32, "liftLowSpan", "lift", "info"]);
  {
    const status = read(path.join("hub", "StatusBlock.tsx"));
    eq("T38.2 row 32 drawn with its FMT texts (above / touching), its tip naming the span (towers, one station, none)",
      [status.includes('case "liftLowSpan": return <LowSpanText p={p} t={t} NAME={NAME} />;'),
        status.includes("HUB_FMT.lowSpanTowers} args={{ A: numArg(p.count, Unit.Integer), B: numArg(p.more, Unit.Integer) }}"),
        status.includes("HUB_FMT.lowSpanStation} args={{ N: numArg(Math.max(p.count, p.more), Unit.Integer) }}"),
        status.includes("t(HUB_LOC.lowSpanStations)"),
        status.includes("HUB_FMT.problemLiftLowSpan} args={{ NAME, CARRIERS, M: numArg(p.detail / 10, Unit.Height) }}"),
        status.includes("HUB_FMT.problemLiftLowSpanGround} args={{ NAME, CARRIERS }}"),
        status.includes("p.pct === 1 ? HUB_LOC.carriersCabins : p.pct === 2 ? HUB_LOC.carriersBars : HUB_LOC.carriersChairs") &&
          status.includes("if (p.pct === 2) return <LocText entry={HUB_FMT.problemTipLiftLowSpanTBar} args={{ WHERE }} />;"),
        status.includes('case "liftLowSpan": body = <LowSpanTip p={p} t={t} />;') && status.includes("HUB_FMT.problemTipLiftLowSpan} args={{ WHERE, CHAIR: numArg(3, Unit.Height), TRAM: numArg(5, Unit.Height) }}")],
      [true, true, true, true, true, true, true, true]);
  }
  {
    // T39 band slots (DECISIONS 588 f): C# SortAndCut counts a folded code as ONE of MaxBandRows slots, so its folded codes must be
    // the ones foldBandRows folds. And the C# cut of P50 (lodges off, four "No power", a missing section, an unfinished line, chairs
    // stopped, a bend, a train limit, a low span: eight slots in eleven rows) folds to eight band rows with the low span last.
    // the real C# beside this tool (a --src= copy run, check-bundle R18 and the gate fixtures, has no C# tree at srcDir/../..)
    const cs = fs.readFileSync(path.join(__dirname, "..", "..", "SkiResortMod", "Systems", "HubRules.cs"), "utf8");
    const decl = /FoldedCodes\s*=\s*\{([^}]*)\}/.exec(cs);
    const names = decl ? decl[1].split(",").map((t) => t.trim().replace(/^HubProblemCode\./, "")).filter((t) => t !== "") : [];
    const codes = names.map((n) => { const m = new RegExp("\\b" + n + " = (\\d+)").exec(cs); return m ? Number(m[1]) : -1; });
    eq("T39.1 C# HubRules.FoldedCodes == FOLDED_PROBLEM_CODES", codes.slice().sort((a, b) => a - b),
      R.FOLDED_PROBLEM_CODES.slice().sort((a, b) => a - b));
    const L = (code, name, sev = 2) => P(A, code, sev, { name });
    const cut = [L(2, "", 3), L(5, "Lift 1"), L(5, "Lift 2"), L(5, "Lift 3"), L(5, "Lift 4"), L(6, "Lift 5"), L(7, "Lift 6"),
      L(11, "Lift 7", 1), L(30, "Lift 7", 1), L(31, "Lift 7", 1), L(32, "Lift 8", 1)];
    const band = R.foldBandRows(cut);
    eq("T39.2 the C# cut of 4 No power + 6 other rows + a low span folds to 8 band rows, No power one of them, the low span last",
      [band.length, band[1].group.length, band[band.length - 1].row.code, R.bandSlots(band).more], [8, 4, 32, 7]);
  }
  {
    // Loose trail ends are one row with a count (C# sends one), behind a real problem (C# sorts by severity)
    const loose = P(A, 37, 1, { subject: E(100), subjectTop: E(200), count: 49 });
    eq("T39.3 49 loose trail ends: one band line, after the No power row",
      R.foldBandRows(R.bandRowsOf([P(A, 6, 2, { name: "Lift 1" }), loose], A)).map((b) => [b.row.code, b.group.length, b.row.count]), [[6, 1, -1], [37, 1, 49]]);
    // The pager moves a section heading (with its divider and PagePart) to the next page with its board
    // rows: 0 PagePart, 1 content, 2 PagePart, 3 divider, 4 heading, 5 board (does not fit). A heading at a page start stays.
    const h = [false, false, false, false, true, false], m = [true, false, true, true, false, false], ht = [0, 40, 0, 9, 30, 200];
    eq("T39.5 breakBeforeHeading: board over -> the break moves up to the part's first marker / the heading itself over -> the same / not when the page would hold only markers / heading at the page start stays / two headings in a row move together",
      [R.breakBeforeHeading(5, 0, h, m, ht), R.breakBeforeHeading(4, 0, h, m, ht), R.breakBeforeHeading(5, 2, h, m, ht), R.breakBeforeHeading(5, 4, h, m, ht),
        R.breakBeforeHeading(5, 0, h, m, [0, 0, 0, 0, 30, 200]), R.breakBeforeHeading(5, 1, h, m, ht),
        R.breakBeforeHeading(6, 0, [false, false, false, false, true, true, false], [true, false, true, true, false, false, false], [0, 40, 0, 9, 30, 30, 200])],
      [2, 2, 5, 5, 5, 2, 2]);
    // rows: 0 a family's fold heading, 1 a closed building, 2 an open one, 3 picture, 4 board, 5 "All figures", 6 a closed building
    const hold = (o) => { const x = Object.assign({ open: [2], fold: [0, 1, 2, 5, 6], heading: [0], marker: [], ht: [30, 30, 30, 60, 90, 30, 30], room: 400 }, o), on = (a) => x.ht.map((_, i) => a.includes(i)); return R.holdBlocks(on(x.open), on(x.fold), on(x.heading), on(x.marker), x.ht, x.room); };
    eq("T-cards.11 holdBlocks: an open building and its card, down to the next fold / a divider ends it too / right under its heading it takes that along / two open ones / higher than a page: free / exactly a page",
      [hold({}), hold({ marker: [4] }), hold({ open: [1], fold: [0, 1, 4] }), hold({ open: [2, 6] }), hold({ room: 179 }), hold({ room: 180 })],
      [[-1, -1, 2, 2, 2, -1, -1], [-1, -1, 2, 2, -1, -1, -1], [0, 0, 0, 0, -1, -1, -1], [-1, -1, 2, 2, 2, -1, 6], [-1, -1, -1, -1, -1, -1, -1], [-1, -1, 2, 2, 2, -1, -1]]);
  }
  {
    // 2026-11-02 small calls: a band row whose tooltip only repeated it has none. The CAR SPACES header names every lodge, its rows
    // "this lodge". The Guests tooltips name the bare month, as the bars do.
    const status = read(path.join("hub", "StatusBlock.tsx"));
    const guests = read(path.join("hub", "GuestsView.tsx"));
    const text = read(path.join("hub", "hubText.ts"));
    // Run-types round: the unlinked, noRuns and runsFlat rows are title-only, and no hub text says "Month of" (tiles, tickets and
    // history name the bare month too). T182 (2026-11-14): LodgeNoRoad left the set, its tooltip states the cat track supply rule.
    eq("T37.1 title-only band rows have no tooltip; header and rows of CAR SPACES have their own tips (r30: the header in Guests, each lodge's in its card); no 'Month of' in hub text",
      [status.includes('TITLE_ONLY_TIP: ReadonlySet<ProblemVariant> = new Set<ProblemVariant>(["unlinked", "noRuns", "runsFlat"])') &&
        status.includes('case "lodgeNoRoad": body = <NoRoadTip') && status.includes("const rule = t(HUB_LOC.problemTipLodgeNoRoad)") &&
        status.includes("TITLE_ONLY_TIP.has(v) ? null : problemTip("),
        guests.includes("tip={<LocText entry={HUB_FMT.guestsTipCarSpacesAll}"),   // r34: HUB_FMT, the radius in the player's unit (T-units.4)
        [(guests.match(/HUB_FMT\.guestsTipCarSpaces\b/g) || []).length, (read(path.join("hub", "LodgeCard.tsx")).match(/HUB_FMT\.guestsTipCarSpaces\b/g) || []).length],
        /guestsTipPaid: \[[^\]]*"Month of/.test(text), /skiDaysTipSent: \[[^\]]*"Month of/.test(text), /"Month of/.test(text)],
      [true, true, [0, 1], false, false, false]);
  }

  // T40 the design language (hub redesign 2026-11-07, docs/research/ui/redesign-2026-11-07/vanilla-design-language.md section 5):
  // every color literal of hub.module.scss stands in the token block (rgba(0, 0, 0, 0) excepted). No legacy-only variable outside
  // the .legacy-interface block (they follow the old interface, and the hub follows the game's current one through --hubGood / Bad /
  // Caution). The tokens sit on the panel, the cards and the tooltip body.
  {
    const scss = fs.readFileSync(path.join(srcDir, "hub", "hub.module.scss"), "utf8");
    // Two rules of one name with their own "display" are two elements that share a style by accident (the building card got the season card's padding).
    // legendItem: two legends, both looks are approved.
    const own = [...scss.matchAll(/^\.(\w+) \{\n  display:/gm)].map((m) => m[1]);
    eq("T46.9 no class name stands for two elements", [...new Set(own.filter((n, k) => own.indexOf(n) !== k))], ["legendItem"]);
    const end = scss.indexOf("// ---- end of tokens");
    const rest = end < 0 ? scss : scss.slice(end).replace(/\/\/[^\n]*/g, "");
    const literals = rest.match(/rgba?\((?!0, 0, 0, 0\))[^)]*\)|#[0-9a-fA-F]{3,8}\b/g) || [];
    const legacy = rest.match(/var\(--(warningColor|positiveColor|negativeColor|textColorDim\w*)\)/g) || [];
    eq("T40.1 color literals and legacy variables below the token block", [end > 0, scss.includes(":global(.legacy-interface) .tipLines {"), literals, legacy], [true, true, [], []]);
  }

  // T283 (1.0.4) the pager names the next page: its first row when titled, else its first titled row, else -1. Never a part whose title is on the shown page.
  eq("T283.1 nextPageTitleRow: first row titled / continued part is not named / title later on the page / last page / no title",
    [R.nextPageTitleRow([0, 0, 1, 1, 2], [true, false, true, false, false], 0), R.nextPageTitleRow([0, 0, 1, 1, 2], [true, false, true, false, false], 1),
      R.nextPageTitleRow([0, 0, 1, 1], [false, false, false, true], 0), R.nextPageTitleRow([0, 0, 1, 1, 2], [true, false, true, false, false], 2),
      R.nextPageTitleRow([0, 1], [false, false], 0)],
    [2, -1, 3, -1, -1]);
  eq("T283.3 nextPageTitleRow: the continued part's title is on the shown page -> the next page's first title, else -1",
    [R.nextPageTitleRow([0, 0, 1, 1, 1], [true, false, false, true, false], 0), R.nextPageTitleRow([0, 0, 1, 1, 1], [true, false, false, false, false], 0)],
    [3, -1]);
  // Owner review (2026-11-21): the parts have fixed names (PagePart markers); a page that starts with a divider is named by its next row.
  eq("T283.2 nextPageTitleRow: a leading divider is skipped / not past the page / without skip",
    [R.nextPageTitleRow([0, 0, 1, 1, 1], [true, false, false, true, false], 0, [false, false, true, false, false]),
      R.nextPageTitleRow([0, 1], [true, false], 0, [false, true]),
      R.nextPageTitleRow([0, 0, 1, 1, 1], [true, false, false, true, false], 0)],
    [3, -1, 3]);

  // T46 the control scale (T202, DECISIONS 668, docs/DESIGN-SYSTEM.md section 2.1): every class a hub <Button> carries either declares a
  // height that stands in CONTROL_HEIGHT with exactly that value, or is a modifier / inherits its height (NO_OWN_HEIGHT). A text button is
  // 26 rem x fontScale, whatever its class (the three heights of one role, 22.4 / 26 / 30, were the 2026-11-15 audit's F1). A new Button
  // class that is in neither table fails: pick its height from the scale and list it with the reason.
  {
    const TEXT = "calc(26rem * var(--fontScale))";
    const CONTROL_HEIGHT = {
      // text buttons: one height
      actionButton: TEXT, segButton: TEXT, mornOption: TEXT, treeToolButton: TEXT, areaName: TEXT,
      // icon buttons, tabs, chips, check rows
      headerButton: "calc(24rem * var(--fontScale))", famButton: "$tabH", rowPen: "calc(22rem * var(--fontScale))",
      pickerChip: "calc(22rem * var(--fontScale))", toggleAct: "calc(22rem * var(--fontScale))", pagerButton: "calc(20rem * var(--fontScale))",
      monthChip: "calc(22rem * var(--fontScale))",
      // r111 P16: a trail row's three toggle glyphs (smaller than a chip so the row keeps its height)
      rowToggle: "calc(18rem * var(--fontScale))",
      // hubui (2026-12-04): the build strip's tool icon buttons, a chip's height so chips and tools share one row
      toolButton: "calc(22rem * var(--fontScale))",
      // r25 hubbuild: the dock's option chips, check boxes, park palette buttons and the More options fold (the chip height)
      dockChip: "calc(22rem * var(--fontScale))", dockCheck: "calc(22rem * var(--fontScale))", dockGlyphButton: "calc(22rem * var(--fontScale))",
      dockMore: "calc(22rem * var(--fontScale))",
      // the trail map's area card: a list row, an icon button
      mapAreaLine: "calc(22rem * var(--fontScale))", mapIconAct: "calc(22rem * var(--fontScale))",
      // "Use the default" beside an own price (MoneyView), as the pen
      priceDefault: "calc(22rem * var(--fontScale))",
      // the Overview's "N put aside" in a heading: the line height of a heading row
      headLink: "1.3em",
      headerWords: "calc(24rem * var(--fontScale))",   // "Trail map" in the header, as its arrow buttons
      cardSwitch: "calc(22rem * var(--fontScale))",   // full panel / small panel, in the build lead (4 rem over it on each side)
      // tiles
      tile: "calc(33.1rem * var(--fontScale) + 36.315rem * var(--fontScaleChange) + 8.5rem)",
      buildTile: "calc(12rem + 44rem * var(--fontScale))",
      // rows that hold text: em of the text
      infoLine: "calc(1.3em + 10rem)", overlayItem: "calc(1.3em + 10rem)", liftFly: "1.4em", nameButton: "1.4em", pisteToggle: "1.6em", popoverRow: "1.45em",
      problemSlot: "1.45em", runFly: "1.9em",
      // 1.1 hub life (H-C): the status line as the Today card's button keeps the status row's height
      statusButton: "1.6em",
    };
    // 1.1 T6: the trail map's name chips sit at map positions and take their height from their text (line-height), like a tooltip.
    const NO_OWN_HEIGHT = new Set([
      "areaNameOpen", "buildTileActive", "buildTileLocked", "buttonOn", "fitText", "foldRow", "foldRowLast", "foldRowOpen", "hiddenKeepSpace", "histSeg",
      "histSegNext", "infoHeader", "lodgeRow", "monthNow", "monthRise", "monthSale", "monthWinter", "overlayItemOn", "pagerButtonOff", "pagerButtonText", "pickerChipOn", "planRow", "planRowOff",
      "problemClickable", "problemDim", "problemMoreButton", "problemMoreOn", "deleteArmed", "segButtonNext", "tileOn",
      // r25 hubbuild: state and spacing modifiers of the family and dock buttons
      "famButtonOn", "famButtonEmpty", "rowToggleOn", "rowToggleIdle", "rowToggleOff", "seasonLink", "pagerKeepTail", "pagerHold", "dockChipOn", "dockChipNext", "dockChipKeep", "dockGlyphButtonOn", "dockRatingOn", "dockMoreOn",
      "mapLabel", "mapLabelDisc", "mapLabelBase", "toolButtonOn", "tileWide",
      // the Overview: rows whose text wraps to a second line (the row takes its height from it), and the button that brings a hint back (a segButton)
      "infoSub", "boardRow", "boardBuy", "boardBuyArmed", "lookRow", "lookMain", "lookClose", "lookBring", "loadLink", "scoreRow", "passRow",
      // the list of ski areas: a row whose sentence wraps to a second line
      "areaMain",
      // r28: the area list's New ski area row (an overlayItem with a top hairline)
      "areaNew",
      // 1.1 panorama P3a (T348): the view chips are .pickerChip (its height); these place them in their row
      "mapViewChip", "mapViewChipNext", "mapExportChip", "mapExportButton",
      // the planner's plan cards: a name, a map and five lines, the row's cards take the height of the tallest;
      // the trail map's area card: modifiers of its list row and icon button; the click box over a printed name takes the name's size
      "planCard", "planCardOn",
      "mapAreaPick", "mapAreaPickOn", "mapIconActOn", "panoHit",
    ]);
    const hubDir = path.join(srcDir, "hub");
    const scssNoComments = fs.readFileSync(path.join(hubDir, "hub.module.scss"), "utf8").replace(/\/\/[^\n]*/g, "");
    const used = new Set();
    for (const f of fs.readdirSync(hubDir).filter((n) => n.endsWith(".tsx"))) {
      const s = fs.readFileSync(path.join(hubDir, f), "utf8");
      // r99: a RowShell's flyClass is its fly Button's class (parts.tsx RowShell)
      for (const tag of ["<Button", "<RowShell"]) for (let i = s.indexOf(tag); i >= 0; i = s.indexOf(tag, i + 1)) {
        let j = i + tag.length, depth = 0;   // the opening tag ends at the first ">" outside braces that is not an arrow
        for (; j < s.length; j++) {
          const c = s[j];
          if (c === "{") depth++; else if (c === "}") depth--; else if (c === ">" && depth === 0 && s[j - 1] !== "=") break;
        }
        for (const m of s.slice(i, j).matchAll(/styles\.(\w+)/g)) used.add(m[1]);
      }
    }
    const heightOf = (cls) => {
      const m = scssNoComments.match(new RegExp("(?:^|[\\s,}])\\." + cls + "\\s*\\{([^}]*)\\}", "m"));
      const h = m && m[1].match(/(?<![-\w])height:\s*([^;]+);/);
      return h ? h[1].trim().replace(/\s+/g, " ") : null;
    };
    const bad = [];
    for (const cls of [...used].sort()) {
      const h = heightOf(cls);
      if (cls in CONTROL_HEIGHT) { if (h !== CONTROL_HEIGHT[cls]) bad.push(`${cls}: height ${h} (the control scale says ${CONTROL_HEIGHT[cls]})`); }
      else if (NO_OWN_HEIGHT.has(cls)) { if (h !== null) bad.push(`${cls}: listed as no own height, but declares ${h}`); }
      else bad.push(`${cls}: a hub Button class in neither table (declare a height from the scale and list it in CONTROL_HEIGHT, or list it in NO_OWN_HEIGHT)`);
    }
    const stale = [...Object.keys(CONTROL_HEIGHT), ...NO_OWN_HEIGHT].filter((c) => !used.has(c));
    eq("T46.1 every hub Button class has a height from the control scale (text buttons 26 rem x fontScale)", [bad, stale, used.size > 30], [[], [], true]);
    eq("T46.2 the text-button classes all share one height", [...["actionButton", "segButton", "treeToolButton"].map(heightOf)], Array(3).fill(TEXT));
    // r3/sliders: the slider row is a control of the scale too (the chip / check row height), so a slider row and a chip row line up.
    eq("T46.3 the slider row is 22 rem x fontScale", heightOf("slider"), "calc(22rem * var(--fontScale))");
    // T300 -> r25 hubbuild: the tab row and its chevron are gone; the family grid's buttons and their labels share the $tabH size token.
    {
      const block = (cls) => { const m = scssNoComments.match(new RegExp("(?:^|[\\s,}])\\." + cls + "\\s*\\{([^}]*)\\}", "m")); return m ? m[1] : ""; };
      const prop = (b, p) => { const m = b.match(new RegExp("(?<![-\\w])" + p + ":\\s*([^;]+);")); return m ? m[1].trim() : null; };
      eq("T300.2 the size token: $tabH is declared once and the family button and its label use it",
        [(scssNoComments.match(/^\$tabH:/gm) || []).length, prop(block("famButton"), "height"), prop(block("famLabel"), "line-height")], [1, "$tabH", "$tabH"]);
      // r25: every open state has one height: the dock is the tile's height (the tile row's), and its rows fit inside it at every text scale
      eq("T300.3 fixed height: .dock height = .buildTile height; DOCK_ROWS rows of 26 rem x fontScale fit in it",
        [prop(block("dock"), "height") === heightOf("buildTile"), prop(block("dockRow"), "height"), [1, 1.25, 1.5].every((f) => R.DOCK_ROWS * 26 * f <= 12 + 44 * f)], [true, "calc(26rem * var(--fontScale))", true]);
    }
  }

  // T41 a count names what it counts (hub redesign 2026-11-07, DECISIONS 613): the band's "+3" read as an attraction delta and
  // "3 more" still left "3 more what?". No player string may show a count placeholder (N, COUNT, MORE, NUM) signed ("+{N}")
  // or end on "{N} more" without its noun. "Runs without a lift: {N}", "{N} more problems" and "{NAME} and {N} more" (the named
  // item is the noun) are fine.
  {
    const COUNT = "\\{(?:N|COUNT|MORE|NUM)\\}";
    const bare = (s) => new RegExp(`\\+${COUNT}|(?<!and )${COUNT} more$|^${COUNT}$`).test(s);
    eq("T41.0 the bare-count rule catches the old forms and passes the new ones",
      ["+{N}", "{N} more", "No parking: {NAME} +{N}", "{N}", "{N} more problems", "No parking: {NAME} and {N} more", "Runs without a lift: {N}", "+{FEE} per ha"].map(bare),
      [true, true, true, true, false, false, false, false]);
    const settings = fs.readFileSync(path.join(csDir, "Settings", "LocaleEN.cs"), "utf8");
    const all = new Map(csTuples);
    for (const m of settings.matchAll(/\{\s*"([^"]+)",\s*"((?:[^"\\]|\\.)*)"\s*\}/g)) all.set(m[1], m[2]);
    eq("T41.1 no player string shows a bare count (LocaleEN.cs, Settings/LocaleEN.cs, hubText.ts)",
      [...all, ...tuples].filter(([, v]) => bare(v)).map(([k, v]) => `${k} = ${v}`), []);
  }

  // T44 one player noun for a ski run: "trail" (DECISIONS 770, T334). r47: "that runs" / "here runs" are verbs too (r46 snow shed texts). "run"/"runs" survives only as a verb (an allowed phrase), "rise over
  // run", a trail name (RUN_NAME), the older-save conversion card (CONVERT_*, it names the legacy painted object) and the pinned hover line.
  {
    const KEEP_KEY = /^SkiResort\.(Hub\.CONVERT_|RUN_NAME:|Trail\.HOVER_PINNED$)/;
    const KEEP_PHRASE = /rise over run|run out of time|\b(chairs|guns|they|time|game|lift|line|rope|part|which|would|that|here)( still)? runs?\b/gi;
    const nounRun = (k, v) => !KEEP_KEY.test(k) && /\b[Rr]uns?\b/.test(String(v).replace(KEEP_PHRASE, ""));
    eq("T44.0 the run-noun rule catches the noun and passes the verbs, names and the kept keys",
      [["a", "Runs open"], ["a", "No run is open"], ["a", "Natural runs · {HA}"], ["a", "the chairs run until the top"], ["a", "rise over run"], ["a", "Real lift lines: the rope runs off"],
        ["a", "the path that runs through it"], ["a", "The road here runs {HEIGHT} above"],
        ["SkiResort.RUN_NAME:0", "Fox Run"], ["SkiResort.Hub.CONVERT_CARD[Tip]", "Painted runs"], ["SkiResort.Trail.HOVER_PINNED", "the old run"], ["a", "{RUNS} trails"], ["a", "Trails"]]
        .map(([k, v]) => nounRun(k, v)),
      [true, true, true, false, false, false, false, false, false, false, false, false, false]);
    const joinedCs = (f) => fs.readFileSync(path.join(csDir, f), "utf8").replace(/"\s*\+\s*\r?\n\s*"/g, "");
    const everything = new Map();
    for (const f of ["LocaleEN.cs", path.join("Settings", "LocaleEN.cs")]) {
      for (const m of joinedCs(f).matchAll(/\{\s*(?:"([^"]+)"|[^,"{}]*\([^)]*\)),\s*"((?:[^"\\]|\\.)*)"\s*\}/g)) everything.set(m[1] || `${f}#${m.index}`, m[2]);
    }
    for (const [k, v] of tuples) everything.set(k, v);
    eq("T44.1 no player string uses \"run\" as a noun for a ski run; say \"trail\" (LocaleEN.cs, Settings/LocaleEN.cs, hubText.ts; allow list in this test)",
      [...everything].filter(([k, v]) => nounRun(k, v)).map(([k, v]) => `${k} = ${v}`), []);
  }

  // T42 icon scheme (hub contract 40, DECISIONS 620). The pure rules of hubRules.ts (literal oracles), the text side of the R-icon gate,
  // T18.5 (a missing line has at most 14 words with all its parts) and the icon SVG gate (well-formed XML, colors from the token block).
  {
    const W = (n) => ({ green: "green", openpatchy: "open or patchy", black: "black", dblack: "double-black" }[n] || `?${n}`);
    eq("T42.1 iconTokens splits text and tags; an untagged text is one run; junk gives []",
      [R.iconTokens("a <icon:green> run is <icon:openpatchy>."), R.iconTokens("plain"), R.iconTokens(null), R.iconTokens("<mark:open> Open")],
      [[{ kind: "text", text: "a " }, { kind: "icon", name: "green" }, { kind: "text", text: " run is " }, { kind: "icon", name: "openpatchy" }, { kind: "text", text: "." }],
        [{ kind: "text", text: "plain" }], [], [{ kind: "mark", name: "open" }, { kind: "text", text: " Open" }]]);
    eq("T42.2 iconWordForm: an icon becomes its word, a mark goes with the spaces after it",
      [R.iconWordForm("at least one <icon:green>, one <icon:black> or <icon:dblack> run is <icon:openpatchy>.", W),
        R.iconWordForm("<mark:open> Open: 60 %. <mark:closed> Closed: under 40 %.", W), R.iconWordForm("no tag", W)],
      ["at least one green, one black or double-black run is open or patchy.", "Open: 60 %. Closed: under 40 %.", "no tag"]);
    eq("T42.3 iconRows: one row per mark, trimmed; text before the first mark is its own row; no mark = one row",
      [R.iconRows(R.iconTokens("<mark:open> Open: a. <mark:closed> Closed: b.")).map((r) => [r.mark, r.tokens.map((t) => t.text || t.name).join("|")]),
        R.iconRows(R.iconTokens("Lead. <mark:open> Open")).map((r) => [r.mark, r.tokens.length]), R.iconRows(R.iconTokens("x <icon:green> y")).length],
      [[["open", "Open: a."], ["closed", "Closed: b."]], [[null, 1], ["open", 1]], 1]);
    eq("T42.4 iconPieces glue: an icon takes its neighbor icons and the next word or punctuation (never starts a line alone)",
      R.iconPieces(R.iconTokens("one <icon:green>, one <icon:black> or <icon:dblack> run is <icon:open><icon:patchy>.")).map((p) =>
        p.kind === "text" ? p.text : "[" + p.items.map((t) => t.kind === "text" ? t.text : "@" + t.name).join("") + "]"),
      ["one ", "[@green,]", " one ", "[@black or]", " ", "[@dblack run]", " is ", "[@open@patchy.]"]);
    eq("T42.5 iconLineItems: trimmed text items, a gap where a space stood, none before punctuation",
      R.iconLineItems(R.iconTokens("Missing: <icon:blue> run, <icon:green>.")).map((i) => `${i.kind === "text" ? i.text : "@" + i.name}${i.gap ? "+" : ""}`),
      ["Missing:", "@blue+", "run,+", "@green+", "."]);
    const L = (o) => Object.assign({ varietyBands: 7, summer: false, verticalShortM: 0, liftsComplete: 2, liftsCounted: 2, runsOpen: 3, runsPartly: 0,
      lodgesActive: 2, lodgeExtra: 24, efficiencyPct: 90 }, o);
    eq("T42.6 varietyMissing names the cleared VARIETY_BAND bits; nothing while full, unknown (-1, older contract) or summer",
      [R.varietyMissing(L({ varietyBands: 3 })), R.varietyMissing(L({ varietyBands: 4 })), R.varietyMissing(L({ varietyBands: 0 })),
        R.varietyMissing(L({})), R.varietyMissing(L({ varietyBands: -1 })), R.varietyMissing(L({ varietyBands: undefined })),
        R.varietyMissing(L({ varietyBands: 1, summer: true })), R.varietyMissing(null)],
      [["black"], ["green", "blue"], ["green", "blue", "black"], [], [], [], [], []]);
    eq("T42.7 VARIETY_BAND bits equal C# SkiResortScore.VarietyGreen / Blue / Black / All and BandCatTrack (ResortBatch VB / CT212-7 guard the C# side)",
      BIND.VARIETY_BAND, { Green: 1, Blue: 2, Black: 4, All: 7, CatTrack: 8 });
    eq("T42.21 varietyClosed (T212): a need whose runs exist (bandsWhenOpen) but none counts says open; unknown or absent bandsWhenOpen never does",
      [R.varietyClosed(L({ varietyBands: 2, bandsWhenOpen: 3 }), "green"), R.varietyClosed(L({ varietyBands: 2, bandsWhenOpen: 3 }), "black"),
        R.varietyClosed(L({ varietyBands: 0, bandsWhenOpen: 4 | 8 }), "black"), R.varietyClosed(L({ varietyBands: 0, bandsWhenOpen: 8 }), "green"),
        R.varietyClosed(L({ varietyBands: 0, bandsWhenOpen: -1 }), "green"), R.varietyClosed(L({ varietyBands: 0 }), "green"), R.varietyClosed(null, "blue")],
      [true, false, true, false, false, false, false]);
    const ROW = { runs: 6, liftRows: 4 };
    eq("T42.8 verticalShort / liftsMissing / runsMissing / lodgeExtraShort / efficiencyAtFloor",
      [R.verticalShort(L({ verticalShortM: 140 })), R.verticalShort(L({ verticalShortM: 0.2 })), R.verticalShort(L({ verticalShortM: -1 })),
        R.liftsMissing(ROW, L({ liftsComplete: 3, liftsCounted: 1 })), R.liftsMissing({ runs: 6, liftRows: 2 }, L({})), R.liftsMissing(ROW, L({ liftsComplete: -1 })),
        R.runsMissing(ROW, L({ runsOpen: 2, runsPartly: 1 }), [{ member: true, served: false }, { member: false, served: false }, { member: true, served: true }]),
        R.runsMissing({ runs: 3, liftRows: 0 }, L({}), []), R.runsMissing(ROW, L({ runsOpen: -1 }), []),
        R.lodgeExtraShort(L({ lodgeExtra: 8 })), R.lodgeExtraShort(L({ lodgeExtra: 24 })), R.lodgeExtraShort(L({ lodgeExtra: 8, summer: true })),
        R.lodgeExtraShort(L({ lodgeExtra: 8, lodgesActive: 0 })), R.efficiencyAtFloor(L({ efficiencyPct: 25 })), R.efficiencyAtFloor(L({ efficiencyPct: 26 })),
        R.efficiencyAtFloor(L({ efficiencyPct: -1 }))],
      [140, -1, -1, { noPower: 2, unfinished: 1, season: 0 }, null, null, { closed: 3, patchy: 1, noLift: 1 }, null, null, 8, -1, -1, -1, true, false, false]);
    eq("T42.8b liftsMissing (r152, contract 102): the lifts held for the season (liftsHeld, of liftsCounted) join the line; none held or unknown adds nothing",
      [R.liftsMissing({ runs: 6, liftRows: 3 }, L({ liftsComplete: 3, liftsCounted: 3, liftsHeld: 2 })),
        R.liftsMissing({ runs: 6, liftRows: 3 }, L({ liftsComplete: 3, liftsCounted: 3, liftsHeld: 0 })),
        R.liftsMissing({ runs: 6, liftRows: 3 }, L({ liftsComplete: 3, liftsCounted: 3, liftsHeld: -1 })),
        R.liftsMissing({ runs: 6, liftRows: 3 }, L({ liftsComplete: 3, liftsCounted: 2, liftsHeld: 5 }))],
      [{ noPower: 0, unfinished: 0, season: 2 }, null, null, { noPower: 1, unfinished: 0, season: 2 }]);
    {
      const shut = { costClosed: 300, powered: true, counted: false, status: 0 };
      eq("T42.8c liftsClosedForDay: a lift the player closed for a whole lift day; not one closed today, without power, held for the season or unfinished",
        [R.liftsClosedForDay([shut, { ...shut, counted: true }, { ...shut, powered: false }, { ...shut, status: BIND.LIFT_STATUS.Closed }, { ...shut, costClosed: -1 }]),
          R.liftsClosedForDay([])], [1, 0]);
    }
    // r163 F2: a closed winter (old runs waiting) read 'Lifts 30' on the receipt beside a Lifts tile at 0 open; the row's tip names the tram
    eq("T-r163.1 liftsSightseeing: the summer mode with lift points (a sightseeing tram) shows the line; winter, no points or unknown do not",
      [R.liftsSightseeing(L({ summer: true, liftsValue: 30 })), R.liftsSightseeing(L({ summer: true, liftsValue: 0 })),
        R.liftsSightseeing(L({ summer: false, liftsValue: 30 })), R.liftsSightseeing(L({ summer: true, liftsValue: -1 })), R.liftsSightseeing(null)],
      [true, false, false, false, false]);
    {
      const ov = fs.readFileSync(path.join(srcDir, "hub", "AttractionView.tsx"), "utf8");
      const ht = fs.readFileSync(path.join(srcDir, "hub", "hubText.ts"), "utf8");
      const m = ht.match(/receiptTipLiftsSightseeing: \["[^"]+", "([^"]*)"\]/);
      eq("T-r163.2 the Lifts row's tip carries the sightseeing line under liftsSightseeing; the text names the tram, no em dash, no how-to",
        [ov.includes("liftsSightseeing(l) && t(HUB_LOC.receiptTipLiftsSightseeing)"), !!m && /tram/i.test(m[1]) && !/—/.test(m[1]) && !/^To /.test(m[1])],
        [true, true]);
    }
    {
      // r163 W1: one state word on a closing lift; no In line on a lift closed for good today
      const SV = BIND.LIFT_SERVICE, CW = BIND.LIFT_CLOSED_WHY, ST = BIND.LIFT_STATUS;
      const C = (o) => Object.assign({ service: SV.Open, closed: false, closedWhy: CW.None }, o);
      eq("T-r163.3 liftLineRowOn: an open lift and a held line (storm, debris, a timed opening) keep In line; Close, Closing, Closed, no trail, a ruin, the night drop it",
        [C({}), C({ closedWhy: CW.Storm }), C({ closedWhy: CW.Debris }), C({ closedWhy: CW.Opening }), C({ closed: true }), C({ service: SV.Closing }),
          C({ service: SV.Closed }), C({ closedWhy: CW.Player }), C({ closedWhy: CW.NoTrail }), C({ closedWhy: CW.Destroyed }), C({ closedWhy: CW.Night }), null].map((c) => R.liftLineRowOn(c)),
        [true, true, true, true, false, false, false, false, false, false, false, false]);
      eq("T-r163.4 liftRowClosing: a row read Closed with riders still aboard says Closing (its Close row's word); Storm / Debris, an open service or a running row do not",
        [R.liftRowClosing({ status: ST.Closed, word: null }, SV.Closing), R.liftRowClosing({ status: ST.Closed, word: "storm" }, SV.Closing),
          R.liftRowClosing({ status: ST.Closed, word: null }, SV.Closed), R.liftRowClosing({ status: ST.Closed, word: null }, SV.Open),
          R.liftRowClosing({ status: ST.Running, word: null }, SV.Closing)],
        [true, false, false, false, false]);
      const lt = fs.readFileSync(path.join(srcDir, "hub", "LiftTable.tsx"), "utf8");
      const lv = fs.readFileSync(path.join(srcDir, "hub", "LiftsView.tsx"), "utf8");
      const lr = fs.readFileSync(path.join(srcDir, "hub", "LiftRiders.tsx"), "utf8");
      eq("T-r163.5 the wiring: the row reads liftRowClosing with its service and samples the Closing word; the rider rows gate In line on liftLineRowOn",
        [lt.includes("const closing = liftRowClosing(shown, service);") && lt.includes("t(closing ? HUB_LOC.liftServiceClosing"),
          lv.includes("service: serviceOf.get(id) ?? 0") && lv.includes("LIFT_ROW_DEBRIS, HUB_LOC.liftServiceClosing]"),
          read(path.join("hub", "LiftCard.tsx")).includes("{liftLineRowOn(c) && <InfoLine")],
        [true, true, true]);
    }
    eq("T42.9 schoolMissingOf: none / off -> the active-school line, noGreen -> the green line, waiting -> no run counts, else none",
      ["none", "off", "noGreen", "waiting", "on", "unknown"].map((s) => R.schoolMissingOf(s)),
      ["receiptMissingSchoolNone", "receiptMissingSchoolNone", "receiptMissingSchoolGreen", "receiptMissingSchoolWaiting", null, null]);
    // T42.10 (DECISIONS 676 / 677) receiptMaxed: a maxed receipt row says so instead of its lever line. Lodge base: a top tier (summit,
    // grand) and the extras at the 24 cap, winter only. Variety: all three bits. Vertical: under half a meter short. School: its 12.
    // Efficiency: 100 % as displayed (from 99.5). Unknown (-1) never.
    eq("T42.10 receiptMaxed per row",
      [R.receiptMaxed(L({ lodgeBest: "lodgeGrand", lodgeExtra: 24 }), "lodgeBase"), R.receiptMaxed(L({ lodgeBest: "lodgeSummit", lodgeExtra: 23.96 }), "lodgeBase"),
        R.receiptMaxed(L({ lodgeBest: "lodgeMid", lodgeExtra: 24 }), "lodgeBase"), R.receiptMaxed(L({ lodgeBest: "lodgeGrand", lodgeExtra: 20 }), "lodgeBase"),
        R.receiptMaxed(L({ lodgeBest: "lodgeGrand", lodgeExtra: 24, summer: true }), "lodgeBase"),
        R.receiptMaxed(L({ varietyBands: 7 }), "variety"), R.receiptMaxed(L({ varietyBands: 3 }), "variety"), R.receiptMaxed(L({ varietyBands: -1 }), "variety"),
        R.receiptMaxed(L({ verticalShortM: 0 }), "vertical"), R.receiptMaxed(L({ verticalShortM: 0.6 }), "vertical"), R.receiptMaxed(L({ verticalShortM: -1 }), "vertical"),
        R.receiptMaxed(L({ schoolValue: 12 }), "school"), R.receiptMaxed(L({ schoolValue: 0 }), "school"), R.receiptMaxed(L({ schoolValue: -1 }), "school"),
        R.receiptMaxed(L({ efficiencyPct: 100 }), "efficiency"), R.receiptMaxed(L({ efficiencyPct: 99.5 }), "efficiency"), R.receiptMaxed(L({ efficiencyPct: 94 }), "efficiency"),
        R.receiptMaxed(L({ efficiencyPct: -1 }), "efficiency"), R.receiptMaxed(null, "variety")],
      [true, true, false, false, false, true, false, false, true, false, false, true, false, false, true, true, false, false, false]);

    // T42.19 the tooltip key (legend at the point of use): icon names once, in legend order, 3 per row; marks never; "flex" counts only
    // one-line rows, "words" gives no key; a name without a legend row is dropped.
    const ORD = ["green", "blue", "black", "dblack", "open", "patchy", "closed", "openpatchy", "school", "lift", "power", "snow"];
    const variety = { text: "+15 % while at least one <icon:green>, one <icon:blue> and one <icon:black> or <icon:dblack> run is <icon:openpatchy>.", line: false };
    eq("T42.19 iconKeyRows",
      [R.iconKeyRows([variety, { text: "Missing: <icon:black> or <icon:dblack> run", line: true }], "inline", ORD),
        R.iconKeyRows([{ text: "<mark:open> Open. <mark:closed> Closed.", line: false }], "inline", ORD),
        R.iconKeyRows([variety, { text: "{N} <icon:patchy>", line: true }, { text: "{N} <icon:closed>", line: true }], "flex", ORD),
        R.iconKeyRows([variety], "words", ORD), R.iconKeyRows([{ text: "<icon:Media/x.svg> <icon:power>", line: true }], "inline", ORD),
        R.iconKeyRows([], "inline", ORD), R.ICON_KEY_PER_ROW,
        R.iconKeyRows([{ text: "{N} no <icon:lift>", line: true }, { text: "Missing: an active <icon:school>", line: true }], "flex", ORD)],
      [[["green", "blue", "black"], ["dblack", "openpatchy"]], [], [["patchy", "closed"]], [], [["power"]], [], 3, [["school", "lift"]]]);

    // T42.20 the NBSP rescue of the inline layout (S0: Gameface drops the leading ASCII space of a run after an inline element). Render
    // time only: the word form keeps ASCII spaces. A space after an icon inside a glue run becomes U+00A0; a run after a glue run hands its
    // leading spaces to the end of that glue run (so a broken line never starts with a visible space); a run of spaces only goes; a
    // trailing ASCII space before an icon stays (it survives in Gameface and stays a break point). No ASCII space ever leads a run that
    // follows an inline element.
    {
      const show = (ps) => ps.map((p) => (p.kind === "text" ? p.text : "[" + p.items.map((t) => t.kind === "text" ? t.text : "@" + t.name).join("") + "]").split(R.NBSP).join("~"));
      const variety = R.iconTokens("one <icon:green>, one <icon:blue> and one <icon:black> or <icon:dblack> run is <icon:openpatchy>. Otherwise no bonus.");
      const school = R.iconTokens("An active ski school adds 12 while at least one <icon:green> run is <icon:openpatchy>.");
      const leadAfterInline = (ps) => {
        const bad = [];
        ps.forEach((p, i) => {
          if (p.kind === "text" && i > 0 && /^ /.test(p.text)) bad.push(p.text);
          if (p.kind === "glue") p.items.forEach((it, j) => { if (it.kind === "text" && j > 0 && /^ /.test(it.text)) bad.push(it.text); });
        });
        return bad;
      };
      const tagged = [...tuples].map(([, v]) => v).filter((v) => /<icon:/.test(v));
      eq("T42.20 iconInlinePieces: NBSP after an inline element, the space ends the glue run, word form untouched",
        [show(R.iconInlinePieces(variety)), show(R.iconInlinePieces(school)), show(R.iconInlinePieces(R.iconTokens("<icon:open> <icon:patchy>"))),
          show(R.iconInlinePieces(R.iconTokens("plain text"))), R.NBSP.charCodeAt(0),
          R.iconWordForm("one <icon:green> run", W).includes(R.NBSP), tagged.filter((v) => leadAfterInline(R.iconInlinePieces(R.iconTokens(v))).length)],
        [["one ", "[@green,~]", "one ", "[@blue~and~]", "one ", "[@black~or~]", "[@dblack~run~]", "is ", "[@openpatchy.~]", "Otherwise no bonus."],
          ["An active ski school adds 12 while at least one ", "[@green~run~]", "is ", "[@openpatchy.]"],
          ["[@open~]", "[@patchy]"], ["plain text"], 0xa0, false, []]);
    }

    // The text side of R-icon, over every hub tuple and LocaleEN.cs (+ Settings/LocaleEN.cs).
    const iconSrc = fs.readFileSync(path.join(srcDir, "hub", "hubIcons.ts"), "utf8");
    const tableBlock = (iconSrc.split("export const HUB_ICON")[1] || "").split("};")[0];
    const names = [...tableBlock.matchAll(/^\s*([a-z]+): \{ src:/gm)].map((m) => m[1]);
    const wordKeys = [...tableBlock.matchAll(/word: HUB_LOC\.(\w+)/g)].map((m) => m[1]);
    eq("T42.10 HUB_ICON is the v1 core (4 ratings, 4 states, power, snow) plus v2 (ski school, lift), each with its word entry",
      [names, wordKeys.length], [["green", "blue", "black", "dblack", "open", "patchy", "closed", "openpatchy", "school", "lift", "power", "snow"], 12]);
    // Every icon has its word at the point of use: a tooltip with icons carries a key (iconKey.tsx), in the order of HUB_ICON_ORDER. The order
    // holds every HUB_ICON name exactly once, and T42.11 below allows a tag NAME in text only when it is in there.
    const orderLine = (iconSrc.split("export const HUB_ICON_ORDER")[1] || "").split("];")[0];
    const legend = [...orderLine.matchAll(/"([a-z]+)"/g)].map((x) => x[1]);
    eq("T42.18 the key's order lists every HUB_ICON name exactly once", [legend.slice().sort(), legend.length], [names.slice().sort(), names.length]);
    const tagRe = new RegExp(R.ICON_TAG_SOURCE, "g");
    const settingsCs = fs.readFileSync(path.join(csDir, "Settings", "LocaleEN.cs"), "utf8");
    const allCs = new Map(csTuples);
    for (const m of settingsCs.matchAll(/\{\s*"([^"]+)",\s*"((?:[^"\\]|\\.)*)"\s*\}/g)) allCs.set(m[1], m[2]);
    const bad = [];
    for (const [k, v] of [...allCs, ...tuples]) {
      if (!/<(icon|mark):/.test(v)) continue;
      if (!k.startsWith("SkiResort.Hub.")) bad.push(`${k}: a tag outside SkiResort.Hub.* (C# tool tooltips render through vanilla and print it)`);
      for (const m of v.matchAll(tagRe)) {
        if (!legend.includes(m[2])) bad.push(`${k}: icon "${m[2]}" is not in the key's order (HUB_ICON_ORDER in hubIcons.ts; a Media/ path has none either)`);
        const before = v.slice(0, m.index);
        const sentenceStart = /^\s*$/.test(before) || /[.:!?]\s+$/.test(before);
        // A part of a missing line (RECEIPT_MISSING[X.Y]) is a list item after its head ("Missing: <icon:blue> run"), not a sentence.
        const listPart = /^SkiResort\.Hub\.RECEIPT_MISSING\[\w+\.\w+\]$/.test(k);
        if (m[1] === "icon" && !listPart && /^\s*$|[.!?]\s+$/.test(before)) bad.push(`${k}: <icon:${m[2]}> starts a sentence (an icon stands for a word inside a line)`);
        if (m[1] === "mark" && !sentenceStart) bad.push(`${k}: <mark:${m[2]}> must open the text or a sentence (a hanging row)`);
      }
      if (/<(icon|mark):/.test(v.replace(tagRe, ""))) bad.push(`${k}: malformed tag (grammar ${R.ICON_TAG_SOURCE})`);
    }
    for (const n of names) if (!tuples.has(`SkiResort.Hub.ICON[${n}]`) || !csTuples.has(`SkiResort.Hub.ICON[${n}]`)) bad.push(`ICON[${n}]: word key missing`);
    eq("T42.11 R-icon text side: tags only in SkiResort.Hub.*, every NAME in the key's order and with its ICON[NAME] word, no icon starts a sentence, marks open one",
      bad, []);
    // T18.5: a missing line (RECEIPT_MISSING[X] and its parts RECEIPT_MISSING[X.*]) is at most 14 words with every part shown. A tag is one
    // word (T18.4's rule). Placeholders count as the one word they print.
    const fam = new Map();
    for (const [k, v] of tuples) {
      const m = /^SkiResort\.Hub\.RECEIPT_MISSING\[([A-Za-z]+)(?:\.([A-Za-z]+))?\]$/.exec(k);
      if (m && !(m[2] && /Open$/.test(m[2]))) fam.set(m[1], (fam.get(m[1]) || 0) + words(v));   // the T212 "open" parts: T18.5b
    }
    eq("T18.5 every missing line is at most 14 words with all its parts", [fam.size >= 7, [...fam].filter(([, n]) => n > 14)], [true, []]);
    // T18.5b (T212): a part may show as its "open" variant. Outside summer a counted piste sets one band, so at most two needs show:
    // the head plus the two longest parts, each in its longer form, is at most 10 words.
    {
      const tv = new Map(tuples);
      const part = (n) => Math.max(words(tv.get("SkiResort.Hub.RECEIPT_MISSING[Variety." + n + "]") || ""),
        words(tv.get("SkiResort.Hub.RECEIPT_MISSING[Variety." + n + "Open]") || ""));
      const sizes = ["Green", "Blue", "Black"].map(part).sort((a, b) => b - a);
      eq("T18.5b the Variety line with its open parts (two needs at most) is at most 10 words",
        words(tv.get("SkiResort.Hub.RECEIPT_MISSING[Variety]") || "") + sizes[0] + sizes[1] <= 10, true);
    }

    // The icon SVGs: well-formed XML (no "--" in a comment, balanced tags, quoted attributes) and every fill / stroke (with its opacity)
    // from the on-dark palette, the --hubOnDark* tokens of the token block (the icons sit on the dark tooltip ground). Two of them repeat
    // vanilla variables (normalTextColor, highlightYellow): T42.14 checks those against the installed index.css when CSII_INSTALLATIONPATH
    // is set. Inline icons cannot be tinted, so a color drift would be invisible in review.
    const scss = fs.readFileSync(path.join(srcDir, "hub", "hub.module.scss"), "utf8");
    const tokenEnd = scss.indexOf("// ---- end of tokens");
    const allowed = new Set();
    const key = (r, g, b, a) => `${+r},${+g},${+b},${Math.round(+a * 100) / 100}`;
    const onDark = {};
    for (const m of scss.slice(0, tokenEnd).matchAll(/--(hubOnDark\w+):\s*rgba?\(\s*(\d+),\s*(\d+),\s*(\d+)(?:,\s*([\d.]+))?\s*\);/g)) {
      onDark[m[1]] = key(m[2], m[3], m[4], m[5] ?? 1);
      allowed.add(onDark[m[1]]);
    }
    eq("T42.16 the on-dark palette: one token per icon color (ratings, the European red and ski route orange, edge, open, closed, caution)", Object.keys(onDark).sort(),
      ["hubOnDarkBlack", "hubOnDarkBlue", "hubOnDarkCaution", "hubOnDarkClosed", "hubOnDarkDoubleBlack", "hubOnDarkEdge", "hubOnDarkGreen", "hubOnDarkOpen", "hubOnDarkOrange",
        "hubOnDarkRed"]);
    const VANILLA = { normalTextColor: [240, 251, 255], highlightYellow: [255, 203, 0] };
    eq("T42.17 hubOnDarkOpen / hubOnDarkCaution repeat normalTextColor / highlightYellow", [onDark.hubOnDarkOpen, onDark.hubOnDarkCaution],
      Object.values(VANILLA).map((c) => key(c[0], c[1], c[2], 1)));
    {
      const install = require("./user-env").readCsiiVar("CSII_INSTALLATIONPATH").value;
      const css = install && path.join(install, "Cities2_Data", "Content", "Game", "UI", "index.css");
      if (css && fs.existsSync(css)) {
        const text = fs.readFileSync(css, "utf8");
        const hex = (n) => { const m = new RegExp(`--${n}:\\s*#([0-9a-fA-F]{6})\\s*;`).exec(text); return m ? [0, 2, 4].map((i) => parseInt(m[1].slice(i, i + 2), 16)) : null; };
        eq("T42.14 the vanilla icon colors equal the installed index.css", Object.keys(VANILLA).map(hex), Object.values(VANILLA));
      }
    }
    const iconDir = path.join(srcDir, "hub", "icons");
    const svgs = fs.existsSync(iconDir) ? fs.readdirSync(iconDir).filter((f) => f.endsWith(".svg")).sort() : [];
    const svgBad = [];
    const wellFormed = (text) => {
      const stack = [];
      const re = /<!--([\s\S]*?)-->|<(\/?)([A-Za-z][\w:-]*)((?:\s+[\w:-]+="[^"<]*")*)\s*(\/?)>|<|>/g;
      let m, last = 0;
      while ((m = re.exec(text)) !== null) {
        if (text.slice(last, m.index).trim()) return `text outside a tag near ${m.index}`;
        last = re.lastIndex;
        if (m[1] !== undefined) { if (m[1].includes("--")) return `"--" inside a comment`; continue; }
        if (!m[3]) return `stray "${m[0]}" at ${m.index}`;
        if (m[2]) { if (stack.pop() !== m[3]) return `unbalanced </${m[3]}>`; } else if (!m[5]) stack.push(m[3]);
      }
      return stack.length ? `unclosed <${stack[stack.length - 1]}>` : null;
    };
    for (const f of svgs) {
      const text = fs.readFileSync(path.join(iconDir, f), "utf8");
      const err = wellFormed(text);
      if (err) svgBad.push(`${f}: not well-formed XML (${err})`);
      for (const el of text.matchAll(/<(?:circle|rect|path|polygon|ellipse|line)\b([^>]*)>/g)) {
        for (const prop of ["fill", "stroke"]) {
          const v = new RegExp(`\\s${prop}="([^"]*)"`).exec(el[1]);
          if (!v || v[1] === "none") continue;
          const c = /^rgb\((\d+),(\d+),(\d+)\)$/.exec(v[1]);
          const op = new RegExp(`\\s${prop}-opacity="([\\d.]+)"`).exec(el[1]);
          if (!c) svgBad.push(`${f}: ${prop}="${v[1]}" is not rgb(r,g,b)`);
          else if (!allowed.has(key(c[1], c[2], c[3], op ? op[1] : 1))) svgBad.push(`${f}: ${prop} ${v[1]}${op ? " opacity " + op[1] : ""} is not an on-dark token (--hubOnDark*)`);
        }
      }
    }
    const imported = [...iconSrc.matchAll(/from "\.\/icons\/([\w-]+\.svg)"/g)].map((m) => m[1]).sort();
    // T42.21 (hubui, 2026-12-04) the build strip's own tool glyphs (src/hub/toolGlyphs/): masks, so one color (the on-dark edge; the
    // stylesheet tints it), well-formed, each imported by hubIcons.ts TOOL_GLYPH; every strip tool button draws a TOOL_GLYPH entry.
    {
      const gDir = path.join(srcDir, "hub", "toolGlyphs");
      const gFiles = fs.existsSync(gDir) ? fs.readdirSync(gDir).filter((x) => x.endsWith(".svg")).sort() : [];
      const gBad = [];
      for (const g of gFiles) {
        const text = fs.readFileSync(path.join(gDir, g), "utf8");
        const err = wellFormed(text);
        if (err) gBad.push(`${g}: not well-formed XML (${err})`);
        for (const m of text.matchAll(/\s(?:fill|stroke)="([^"]*)"/g)) {
          if (m[1] !== "none" && m[1] !== "rgb(240,251,255)") gBad.push(`${g}: color ${m[1]} (a mask glyph is one color, rgb(240,251,255))`);
        }
      }
      const R25_GLYPHS = ["bowl.svg", "bus.svg", "caution.svg", "clock.svg", "groomed.svg", "hill.svg", "liftparts.svg", "lifttool.svg", "lights.svg", "lodge.svg", "merge.svg", "monthly.svg", "parkBox.svg", "parkBoxWide.svg", "parkKickL.svg", "parkKickM.svg", "parkKickS.svg", "parkPipe.svg",
        "parkRail.svg", "parkRailKink.svg", "planner.svg", "rope.svg", "seat.svg", "shed.svg", "signMerge.svg", "signs.svg", "skier.svg", "skiway.svg", "slow.svg", "snowmaking.svg", "town.svg", "trail.svg", "tree.svg", "wait.svg"];   // r111: the trail row toggles; r114: the Signs tile and the hazard signs
      const gImported = [...iconSrc.matchAll(/from "\.\/toolGlyphs\/([\w-]+\.svg)"/g)].map((m) => m[1]).sort();
      const strip = ["BuildStrip.tsx", "BuildDock.tsx", "QuickRunsControls.tsx"].map((n) => fs.readFileSync(path.join(srcDir, "hub", n), "utf8")).join("\n");
      const toolButtons = (strip.match(/button: cx\(styles\.toolButton\b/g) || []).length;
      const toolGlyphs = (strip.match(/<Glyph src=\{TOOL_GLYPH\.\w+\} className=\{styles\.toolGlyph\} \/>/g) || []).length;
      // hubui round 2 (critique item 12): one family. Every own glyph is on the 24 grid, and every stroke is 2 px (the planner's trail 2.4,
      // the tree's 1 px edge that rounds its solid tiers).
      for (const g of gFiles) {
        const text = fs.readFileSync(path.join(gDir, g), "utf8");
        if (!/<svg [^>]*viewBox="0 0 24 24"/.test(text)) gBad.push(`${g}: not on the 24 grid (viewBox 0 0 24 24)`);
        for (const m of text.matchAll(/stroke-width="([\d.]+)"/g)) {
          if (!["2", "2.4", "1"].includes(m[1]) || (m[1] === "1" && g !== "tree.svg") || (m[1] === "2.4" && g !== "planner.svg")) gBad.push(`${g}: stroke ${m[1]} (the family's strokes are 2 px)`);
        }
      }
      eq("T42.21 tool glyphs: one-color masks on the 24 grid with 2 px strokes, well-formed, imported by TOOL_GLYPH; every strip tool button draws a TOOL_GLYPH (r25 hubbuild: the tools became tiles and dock modes; r28: one view toggle left, Slope colors; Merge is a Lodges tile)",
        [gFiles, gImported, gBad, toolButtons, toolGlyphs], [R25_GLYPHS, R25_GLYPHS, [], 1, 1]);
    }
    // T42.22 (hubui round 2, critique item 13) no opacity on text (DESIGN-SYSTEM section 2: dim text takes a color, --hubTextDim): no rule
    // of the hub stylesheet sets both font-size and opacity. A glyph's opacity (no font-size) stays allowed.
    {
      const css = fs.readFileSync(path.join(srcDir, "hub", "hub.module.scss"), "utf8").replace(/\/\*[\s\S]*?\*\//g, "").replace(/\/\/[^\n]*/g, "");
      const textOpacity = [];
      for (const m of css.matchAll(/([^{}]+)\{([^{}]*)\}/g)) {
        if (/(^|[;\s])font-size\s*:/.test(m[2]) && /(^|[;\s])opacity\s*:/.test(m[2])) textOpacity.push(m[1].trim().replace(/\s+/g, " "));
      }
      eq("T42.22 no opacity on text: no hub rule sets font-size and opacity together", textOpacity, []);
    }
    eq("T42.12 icon SVGs: 10 files plus the 6 European rating icons (T162 rev. 2: green or blue, red, black, ski route; r114: the green and the blue disc of the Signs dock), every one imported by hubIcons.ts, well-formed, colors only from the on-dark tokens", [svgs, imported, svgBad],
      [["black.svg", "blue.svg", "closed.svg", "dblack.svg", "eublack.svg", "eublue.svg", "eugreen.svg", "eugreenblue.svg", "eured.svg", "euroute.svg", "green.svg", "lift.svg", "open.svg",
        "openpatchy.svg", "patchy.svg", "school.svg"],
        ["black.svg", "blue.svg", "closed.svg", "dblack.svg", "eublack.svg", "eublue.svg", "eugreen.svg", "eugreenblue.svg", "eured.svg", "euroute.svg", "green.svg", "lift.svg", "open.svg",
        "openpatchy.svg", "patchy.svg", "school.svg"], []]);
    // The harness base scenario sends the contract number. A stale one shows the mismatch card in every harness scenario, and the
    // layout test then fails with "reading 'click'" instead of a clear message (round 620 hit this). The harness sits next to src/;
    // a --src= copy without it (tools/test-gate-fixtures.js) skips the check.
    const scenariosJs = path.join(srcDir, "..", "harness", "scenarios.js");
    if (fs.existsSync(scenariosJs)) {
      const harnessBase = /const base = \{[^\n]*\bcontract: (\d+),/.exec(fs.readFileSync(scenariosJs, "utf8"));
      eq("T42.15 harness/scenarios.js base contract equals HUB_CONTRACT", harnessBase ? +harnessBase[1] : null, BIND.HUB_CONTRACT);
    }
    eq("T42.13 the gate catches a bad SVG (fixtures)", [wellFormed("<svg><!-- a -- b --></svg>"), wellFormed("<svg><g></svg>"), wellFormed("<svg/>")],
      ['"--" inside a comment', "unbalanced </svg>", null]);
  }

  // T47 hubfix (critique item 2): the Finances tile's short money form. Full up to 999,999 (six digits fit at text scale 1.5, 1080), short from
  // 1,000,000 up. The text itself is the game's (Unit.IntegerRounded + Common.VALUE_MONEY), so the oracles cover the rule and the sign.
  {
    eq("T47.1 moneyShort: the short form only from 1,000,000 in size, either sign; never for non-finite",
      [0, 173238, -173238, 999999, -999999, 1000000, -1000000, 1234567, -123456789, NaN, Infinity].map((v) => R.moneyShort(v)),
      [false, false, false, false, false, true, true, true, true, false, false]);
    eq("T47.2 moneySign: - below 0, + only when signed and above 0, never for 0", [[-5, true], [-5, false], [5, true], [5, false], [0, true]].map(([v, g]) => R.moneySign(v, g)), ["-", "-", "+", "", ""]);
    eq("T47.3 MONEY_SHORT_FROM", R.MONEY_SHORT_FROM, 1000000);
  }

  // T43 round 624 polish (field/2026-11-09/icons2-pass "Unexpected"): (a) a number keeps its unit on one line. At render time only,
  // the number-unit space becomes U+00A0 (vanilla's own no-break space, index.js@503140). Every hub text passes unitNbsp (useT,
  // LocText, Num, IconText). (b) The tooltip key packs its pairs by a width budget (no flex-wrap in Gameface, no measure loop).
  {
    const sh = (s) => s.split(R.NBSP).join("~");
    eq("T43.1 unitNbsp: the space between a number and its unit becomes U+00A0; words that only start like a unit stay; idempotent",
      ["Vertical bonus: +1 % per 6 m, so 600 m doubles runs.", "From the lowest to the highest run: 376 m.", "Default 3.3 °C (6 °F): guns run",
        "Default 7 km (4.3 mi).", "{DEPTH} cm", "30 in · 60 %", "Base to top at 5 m/s line speed", "Largest bench: 12 ha, 1.2 km²",
        "2 months, 10 pairs, 1,500 a month, 3 miles, 4 hats, 5 mines", "+15 % (1.15)", "60  % twice", "no number m", ""]
        .map((s) => sh(R.unitNbsp(s))).concat([sh(R.unitNbsp(R.unitNbsp("600 m"))), R.unitNbsp(null), R.unitNbsp(undefined)]),
      ["Vertical bonus: +1% per 6~m, so 600~m doubles runs.", "From the lowest to the highest run: 376~m.", "Default 3.3~°C (6~°F): guns run",
        "Default 7~km (4.3~mi).", "{DEPTH} cm", "30~in · 60%", "Base to top at 5~m/s line speed", "Largest bench: 12~ha, 1.2~km²",
        "2 months, 10 pairs, 1,500 a month, 3 miles, 4 hats, 5 mines", "+15% (1.15)", "60% twice", "no number m", "", "600~m", null, undefined]);
    const showP = (ps) => ps.map((p) => (p.kind === "text" ? p.text : "[" + p.items.map((t) => t.kind === "text" ? t.text : "@" + t.name).join("") + "]").split(R.NBSP).join("~"));
    eq("T43.2 the inline pieces keep the U+00A0 of a number and its unit inside one run (a glued word takes \"600 m\" whole)",
      [showP(R.iconInlinePieces(R.iconTokens(R.unitNbsp("From the lowest to the highest <icon:openpatchy> run: 376 m.")))),
        showP(R.iconInlinePieces(R.iconTokens(R.unitNbsp("at least one <icon:green> 600 m long run"))))],
      [["From the lowest to the highest ", "[@openpatchy~run:~]", "376~m."], ["at least one ", "[@green~600~m~]", "long run"]]);
    // The sweep: every hub string (hubText.ts, l10n.ts) as the hub renders it, with each placeholder filled by a vanilla-style number
    // (LocalizedNumber writes "376 m", an ASCII space). After unitNbsp, and after the inline pieces for a string with icons, no number
    // may stand apart from its unit: not by an ASCII space, and not across a run boundary.
    const unitRe = new RegExp(`\\d[ ]+(?:${R.UNIT_WORDS.map((u) => u.replace(/[/\\^$*+?.()|[\]{}]/g, "\\$&")).join("|")})(?![A-Za-z0-9²])`);
    const unitAnyRe = new RegExp(`\\d[ ${R.NBSP}]+(?:${R.UNIT_WORDS.map((u) => u.replace(/[/\\^$*+?.()|[\]{}]/g, "\\$&")).join("|")})(?![A-Za-z0-9²])`);
    const splitBad = [];
    let withUnit = 0;
    for (const [k, v0] of tuples) {
      const v = v0.replace(/\\"/g, "\"").replace(/\{[A-Z_0-9]+(?::[A-Za-z]+)?\}/g, (ph) => /^\{(M|HEIGHT|LENGTH|DROP|VERTICAL|SPAN|DIST)\b/.test(ph) ? "376 m" : "376");
      const shown = R.unitNbsp(v);
      if (unitAnyRe.test(shown)) withUnit++;
      if (unitRe.test(shown)) splitBad.push(`${k}: ASCII space left in "${shown}"`);
      if (/<icon:/.test(v)) {
        const runs = R.iconInlinePieces(R.iconTokens(shown)).flatMap((p) => p.kind === "text" ? [p.text] : [p.items.map((t) => t.kind === "text" ? t.text : "@").join("")]);
        for (let i = 1; i < runs.length; i++) {
          if (/\d$/.test(runs[i - 1]) && new RegExp(`^[ ${R.NBSP}]*(?:${R.UNIT_WORDS.join("|").replace(/[/\\^$*+?.()[\]{}]/g, "\\$&")})(?![A-Za-z])`).test(runs[i])) {
            splitBad.push(`${k}: run boundary between "${runs[i - 1]}" and "${runs[i]}"`);
          }
        }
      }
    }
    eq(`T43.3 sweep: no hub string splits a number from its unit (${withUnit} strings with a number and a unit; at least 40)`,
      [splitBad, withUnit >= 40], [[], true]);
    // Locale strings stay ASCII: U+00A0 is render time only (check-ste and export-locale read the strings as written).
    const settingsCs2 = fs.readFileSync(path.join(csDir, "Settings", "LocaleEN.cs"), "utf8");
    eq("T43.4 no U+00A0 in any locale string (hubText.ts, l10n.ts, LocaleEN.cs, Settings/LocaleEN.cs)",
      [[...tuples].filter(([, v]) => v.includes(R.NBSP)).map(([k]) => k), locale.includes(R.NBSP), settingsCs2.includes(R.NBSP)], [[], false, false]);
    // (b) the key row width budget. Literal oracles from the font table (Overpass-Regular hmtx) and vanilla --fontSizeS (index.css :root).
    const r2 = (x) => Math.round(x * 100) / 100;
    eq("T43.5 textEm / tipFontRem / iconKeyBudgetEm / iconKeyPairEm",
      [r2(R.textEm("double-black")), r2(R.textEm("open or patchy")), r2(R.textEm("Ab")), [1, 1.25, 1.5].map((s) => r2(R.tipFontRem(s))),
        [1, 1.25, 1.5].map((s) => r2(R.iconKeyBudgetEm(s))), r2(R.iconKeyPairEm("double-black", true, 1.25)), r2(R.tipFontRem(NaN))],
      [5.82, 6.7, 1.36, [14, 21.35, 28.7], [25.2, 16.52, 12.29], 7.83, 14]);
    const KW = { green: "green", blue: "blue", black: "black", dblack: "double-black", open: "open", patchy: "patchy", closed: "closed",
      openpatchy: "open or patchy", school: "ski school", lift: "lift", power: "power", snow: "snow" };
    const WIDE = new Set(["dblack", "openpatchy"]);
    const fit = (rows, s) => R.iconKeyFit(rows, (n) => R.iconKeyPairEm(KW[n], WIDE.has(n), s), R.iconKeyBudgetEm(s));
    const varietyKey = [["green", "blue", "black"], ["dblack", "openpatchy"]];
    eq("T43.6 iconKeyFit: the Variety key is 2 rows at text scale 1, the long pair moves down at 1.25 (B4: 730 px in 720), 3 rows at 1.5",
      [fit(varietyKey, 1), fit(varietyKey, 1.25), fit(varietyKey, 1.5), fit([], 1.25), R.iconKeyFit([["a", "b"]], () => 99, 10)],
      [varietyKey, [["green", "blue", "black"], ["dblack"], ["openpatchy"]], [["green", "blue"], ["black", "dblack"], ["openpatchy"]], [],
        [["a"], ["b"]]]);
    // Every icon pair fits the budget alone at 1.5 (so a fitted row is always inside the balloon), checked with the words of hubText.ts.
    const wordOfKey = (n) => { for (const [k, v] of tuples) if (k === `SkiResort.Hub.ICON[${n}]`) return v; return null; };
    const missingWords = Object.keys(KW).filter((n) => wordOfKey(n) === null);
    const tooWide = Object.keys(KW).filter((n) => wordOfKey(n) !== null && R.iconKeyPairEm(wordOfKey(n), WIDE.has(n), 1.5) > R.iconKeyBudgetEm(1.5));
    eq("T43.7 every icon word is in hubText.ts and its key pair fits the budget alone at text scale 1.5", [missingWords, tooWide], [[], []]);
    // Gameface rejects ":scope" in a selector ("Invalid CSS selector", round 624 in-game pass). Scan src/ and the bridge helpers.
    const helpersJs = path.join(srcDir, "..", "..", "..", "tools", "testbridge", "helpers.js");
    const scoped = allSrc.concat(fs.existsSync(helpersJs) ? [[helpersJs, fs.readFileSync(helpersJs, "utf8")]] : [])
      .filter(([, s]) => /:scope\b/.test(s)).map(([p]) => path.basename(p));
    eq("T43.8 no :scope selector in src/ or tools/testbridge/helpers.js (Gameface rejects it)", scoped, []);
  }

  // T60 the display layer (src/hub/units.ts, post-release round 1 T160 T161 T162). Literal oracles, the same numbers as ResortBatch
  // DisplayUnitsTests (DU-*) pins on the C# twin DisplayUnits.cs.
  {
    eq("T60.1 deg1: the band thresholds 6 / 25 / 40 / 60 % read 3.4 / 14 / 21.8 / 31 deg; sign kept; not finite gives NaN",
      [U.deg1(0.06), U.deg1(0.25), U.deg1(0.40), U.deg1(0.60), U.deg1(-0.25), U.deg1(1), Number.isNaN(U.deg1(NaN)), Number.isNaN(U.deg1(Infinity))],
      [3.4, 14, 21.8, 31, -14, 45, true, true]);
    eq("T60.2 pctToDeg1: percent grade to shown degrees; unknown (negative) stays -1",
      [U.pctToDeg1(25), U.pctToDeg1(35), U.pctToDeg1(0), U.pctToDeg1(-1), U.pctToDeg1(NaN)], [14, 19.3, 0, -1, -1]);
    eq("T60.3 round1 half away from zero (C# MidpointRounding.AwayFromZero)", [U.round1(2.25), U.round1(-2.25), U.round1(0.04)], [2.3, -2.3, 0]);
    eq("T60.4 areaHa / speed / depth: metric and US customary",
      [U.areaHa(3.24, false), U.areaHa(1, true), U.speed(5, false), U.speed(5, true), U.speed(2.3, true), U.depth(254, true), U.depth(100, true), U.depth(80, false)],
      [3.2, 2.5, 5, 984, 453, 100, 39, 80]);
    eq("T60.5 the factors equal DisplayUnits.cs", [U.ACRES_PER_HECTARE, U.CM_PER_INCH, U.FEET_PER_MINUTE_PER_MPS, U.EU_SUFFIX],
      [2.471054, 2.54, 196.8504, "@EU"]);
    const EU = { "K[a]@EU": "eu a" };
    eq("T60.6 schemeEntry: the @EU variant only while European and only when the table has it",
      [U.schemeEntry(["K[a]", "a"], 0, EU), U.schemeEntry(["K[a]", "a"], 1, EU), U.schemeEntry(["K[b]", "b"], 1, EU), U.schemeEntry(["K[a]", "a"], 7, EU)],
      [["K[a]", "a"], ["K[a]@EU", "eu a"], ["K[b]", "b"], ["K[a]", "a"]]);
    eq("T60.7 GRADE_SCHEME values equal C# GradeScheme (0 / 1); the fallback is North American",
      [BIND.GRADE_SCHEME.NorthAmerican, BIND.GRADE_SCHEME.European, BIND.FALLBACK.gradeScheme], [0, 1, 0]);
    const B = BIND.BAND;
    eq("T60.8 bandShape: North American shapes; European by class (a Green band with no grade is both discs); flat, pending and cannot-be-rated unchanged",
      [[B.Flat, B.Green, B.Blue, B.Black, B.DoubleBlack, B.Unrateable, -1].map((b) => U.bandShape(b, 0)),
        [B.Flat, B.Green, B.Blue, B.Black, B.DoubleBlack, B.Unrateable, -1].map((b) => U.bandShape(b, 1)),
        [U.bandShape(B.Green, 1, 10), U.bandShape(B.Green, 1, 15), U.bandShape(B.Green, 1, 26), U.bandShape(B.Blue, 1, 30), U.bandShape(B.Green, 0, 10), U.bandShape(-1, 1, 10)]],
      [["flat", "green", "blue", "black", "dblack", "unrateable", "pending"], ["flat", "euGreenBlue", "euRed", "euBlack", "euRoute", "unrateable", "pending"],
        ["euGreen", "euBlue", "euBlue", "euRed", "green", "pending"]]);
    eq("T60.9 schemeIconName swaps only the four rating icons", [["green", "blue", "black", "dblack", "open", "snow"].map((n) => U.schemeIconName(n, 1)),
      U.schemeIconName("green", 0)], [["euGreenBlue", "euRed", "euBlack", "euRoute", "open", "snow"], "green"]);
    // Every European text has its base entry in hubText.ts (a variant never stands alone), and only texts that name a run color have one.
    const hubTextSrc = fs.readFileSync(path.join(srcDir, "hub", "hubText.ts"), "utf8");
    const allKeys = new Set([...hubTextSrc.matchAll(/\["((?:SkiResort|Assets)\.[^"]+)", "/g)].map((m) => m[1]));
    const euKeys = [...allKeys].filter((k) => k.endsWith("@EU"));
    const orphans = euKeys.filter((k) => !allKeys.has(k.slice(0, -3)));
    eq("T60.10 every @EU entry of hubText.ts has its base entry, at least 20 of them", [orphans, euKeys.length >= 20], [[], true]);
    // T162 rev. 2: the European class on the crux grade (C# DisplayUnits.EuClassOf, ResortBatch DU-8 pins the same cases).
    const csUnits0 = fs.readFileSync(path.join(srcDir, "..", "..", "SkiResortMod", "Systems", "DisplayUnits.cs"), "utf8");
    const EC = U.EU_CLASS;
    const csEuGreen = (() => { const m = csUnits0.match(/const float EuGreenMaxPct = ([\d.]+)f;/); return m ? Number(m[1]) : null; })();
    eq("T60.16 euClassOf: green under 15 %, blue 15 to 25 (the Green band), red / black / route ARE the Blue / Black / DoubleBlack bands; EU_GREEN_MAX_PCT and EU_CLASS equal C#",
      [[6, 14.99, 15, 24.99, 26, NaN, -1].map((g) => U.euClassOf(B.Green, g)), U.euClassOf(B.Green), U.euClassOf(B.Blue, 45), U.euClassOf(B.Black, 40),
        U.euClassOf(B.DoubleBlack, 60), U.euClassOf(B.Flat, 3), U.euClassOf(-1, 20), U.EU_GREEN_MAX_PCT, csEuGreen, [EC.Flat, EC.Green, EC.Blue, EC.Red, EC.Black, EC.Route]],
      [[EC.Green, EC.Green, EC.Blue, EC.Blue, EC.Blue, EC.Green, EC.Green], EC.Blue, EC.Red, EC.Black, EC.Route, EC.Flat, EC.Flat, 15, 15, [0, 1, 2, 3, 4, 5]]);
    eq("T60.17 euCounts: the Green band split by euGreen, the rest by band; clamped (a stale euGreen never makes a negative blue)",
      [U.euCounts([1, 5, 3, 2, 1], 2), U.euCounts([0, 2, 0, 0, 0], 9), U.euCounts([0, 2, 0, 0, 0], -1), U.euCounts([], 0)],
      [[1, 2, 3, 3, 2, 1], [0, 2, 0, 0, 0, 0], [0, 0, 2, 0, 0, 0], [0, 0, 0, 0, 0, 0]]);
    // The edges (T162 rev. 2): a European green and blue are one score band, so no European text calls one harder or easier than the
    // other, a text about the whole Green band says "green or blue" (or "green and blue"), and no text keeps the old shifted names.
    const euValue = new Map([...hubTextSrc.matchAll(/\["([^"]+@EU)", "([^"]*)"\]/g)].map((m) => [m[1], m[2]]));
    const euBad = [...euValue].filter(([, v]) =>
      /\b(green|blue)\b[^.]*\b(harder|easier|steeper|gentler)\b[^.]*\b(green|blue)\b/i.test(v) || /\bexpert black\b/i.test(v) ||
      /\bgreen\b/i.test(v) !== /\bblue\b/i.test(v)).map(([k]) => k);
    eq("T60.18 European texts: none ranks green against blue, none says expert black, a green always comes with its blue (one band)", [euBad, euValue.size >= 20], [[], true]);
    // The four Options (grading, lengths, weather, slope) are independent: the hub reads grading from gradeScheme and the other three
    // from the packed displayUnits (C# DisplayUnits.PackUnits; ResortBatch DU-7 pins the same packed values).
    const csUnits = fs.readFileSync(path.join(srcDir, "..", "..", "SkiResortMod", "Systems", "DisplayUnits.cs"), "utf8");
    const csConst = (n) => { const m = csUnits.match(new RegExp("const int " + n + " = (\\d+);")); return m ? Number(m[1]) : null; };
    eq("T60.11 UNITS bits equal C# DisplayUnits.Pack*; the fallback is metric, °C, degrees",
      [BIND.UNITS.LengthImperial, BIND.UNITS.DepthImperial, BIND.UNITS.TempShift, BIND.UNITS.TempMask, BIND.UNITS.SlopePercent, BIND.FALLBACK.displayUnits],
      [csConst("PackLengthImperial"), csConst("PackDepthImperial"), csConst("PackTempShift"), csConst("PackTempMask"), csConst("PackSlopePercent"), 0]);
    const show = (scheme, packed) => { const u = U.unpackUnits(packed); return [U.isEuropean(scheme), u.lengthImperial, u.depthImperial, u.temperature, u.slopePercent]; };
    eq("T60.12 mixed choices: North American + metric + °C (0), European + imperial + °F (7), all imperial + percent (23), Kelvin from the game (8), metric lengths + inches + °F (6)",
      [show(0, 0), show(1, 7), show(0, 23), show(0, 8), show(0, 6)],
      [[false, false, false, 0, false], [true, true, true, 1, false], [false, true, true, 1, true], [false, false, false, 2, false], [false, false, true, 1, false]]);
    eq("T60.12b unpackUnits: an unknown temperature value (3) or a non-number reads metric °C degrees",
      [U.unpackUnits(12).temperature, U.unpackUnits(NaN), U.unpackUnits(undefined)],
      [0, { lengthImperial: false, depthImperial: false, temperature: 0, slopePercent: false }, { lengthImperial: false, depthImperial: false, temperature: 0, slopePercent: false }]);
    const game = { timeFormat: 1, temperatureUnit: 0, unitSystem: 0 };
    const imp = U.unpackUnits(1 | (1 << 2));
    eq("T60.13 unitSettingsFor: lengths take the chosen unit system, temperature the chosen unit, other units and an equal choice keep the game's object",
      [U.unitSettingsFor(game, "length", imp), U.unitSettingsFor(game, "height", imp).unitSystem, U.unitSettingsFor(game, "area", imp).unitSystem,
        U.unitSettingsFor(game, "temperature", imp), U.unitSettingsFor(game, "percentage", imp) === game, U.unitSettingsFor(game, "length", U.unpackUnits(0)) === game,
        U.unitSettingsFor(game, "volume", imp) === game],
      [{ timeFormat: 1, temperatureUnit: 0, unitSystem: 1 }, 1, 1, { timeFormat: 1, temperatureUnit: 1, unitSystem: 0 }, true, true, true]);
    eq("T60.14 slopeValue: degrees one decimal, or whole percent grade; unknown stays -1",
      [U.slopeValue(25, false), U.slopeValue(25, true), U.slopeValue(35.4, true), U.slopeValue(40, false), U.slopeValue(-1, true), U.slopeValue(NaN, false)],
      [14, 25, 35, 21.8, -1, -1]);
    eq("T60.19 imperialMiles (T215): yards under 500 yd (457.2 m), miles with one decimal from there up to vanilla's own switch at 1,609 m; metric and non-finite give NaN; equals DisplayUnits.ImperialMilesFromM",
      [U.imperialMiles(457.1, true), U.imperialMiles(457.2, true), U.imperialMiles(-457.2, true), U.imperialMiles(1000, true), U.imperialMiles(1608, true),
        U.imperialMiles(1609, true), U.imperialMiles(1000, false), U.imperialMiles(NaN, true), U.IMPERIAL_MILES_FROM_M, U.METERS_PER_YARD, U.METERS_PER_MILE],
      [NaN, 0.3, -0.3, 0.6, 1, NaN, NaN, NaN, 457.2, 0.9144, 1609.344]);
    eq("T60.19b imperialYards (T215, bridge r1c nit): whole yards under 500 yd (vanilla showed 65.4 yd), half away from zero; metric, 500 yd and over and non-finite give NaN",
      [U.imperialYards(59.8, true), U.imperialYards(0.4572, true), U.imperialYards(-59.8, true), U.imperialYards(457.1, true), U.imperialYards(457.2, true),
        U.imperialYards(59.8, false), U.imperialYards(NaN, true), U.imperialYards(0, true)],
      [65, 1, -65, 500, NaN, NaN, NaN, 0]);
    const partsSrc = fs.readFileSync(path.join(srcDir, "hub", "parts.tsx"), "utf8");
    const viewSrcs = allSrc.filter(([p]) => /[\\/]hub[\\/]/.test(p) && !/units\.ts$/.test(p));
    eq("T60.15 every number goes through renderNumber = unitLoc + the 500 yd miles (Num, numArg, the width samples); no view reads the game's unit setting itself; slopes use slopeArg",
      [partsSrc.includes("LocalizedNumber.renderString(unitLoc(loc, p.unit as string), p)") && partsSrc.includes("unitNbsp(renderNumber(loc, { value, unit, signed }))"),
        partsSrc.includes("<UnitNumber value={value}"), partsSrc.includes("zeroDigits(String(renderNumber(loc, { value, unit, signed })))"),
        viewSrcs.filter(([, x]) => /useInches|unitSettings\.unitSystem/.test(x)).map(([p]) => path.basename(p)),
        viewSrcs.filter(([, x]) => /pctToDeg1\(/.test(x)).map(([p]) => path.basename(p))],
      [true, true, true, [], []]);
  }

  // T44 the Resort Planner's step strip (T167, post-release round 1): order region, scan, build, trees, lifts (5 = all done).
  {
    const base = { phase: "Region", corners: 0, batchRuns: 0, treesPlanted: false, treeJob: false, liftsToBuild: 0, liftsRunning: false, liftsStarted: false };
    const st = (o) => R.plannerStepIndex(Object.assign({}, base, o));
    eq("T44.0 the order", Array.from(R.PLANNER_STEPS), ["region", "scan", "build", "trees", "lifts"]);
    eq("T44.1 no corners: region", st({}), 0);
    eq("T44.2 two corners: region", st({ corners: 2 }), 0);
    eq("T44.3 three corners: scan", st({ corners: 3 }), 1);
    eq("T44.4 scanning: scan", st({ phase: "Scanning", corners: 4 }), 1);
    eq("T44.5 preview: build", st({ phase: "Preview", corners: 4 }), 2);
    eq("T44.6 building (Emitted / Retry): build", [st({ phase: "Emitted" }), st({ phase: "Retry" })], [2, 2]);
    eq("T44.7 built, no trees yet: trees", st({ corners: 4, batchRuns: 12, liftsToBuild: 3 }), 3);
    eq("T44.8 built, planting in flight: trees", st({ corners: 4, batchRuns: 12, treeJob: true, treesPlanted: true, liftsToBuild: 3 }), 3);
    eq("T44.9 built, trees planted: lifts", st({ corners: 4, batchRuns: 12, treesPlanted: true, liftsToBuild: 3 }), 4);
    eq("T44.10 built, a lift started (trees skipped): lifts", st({ corners: 4, batchRuns: 12, liftsStarted: true, liftsToBuild: 2 }), 4);
    eq("T44.11 built, lifts all done: done", st({ corners: 4, batchRuns: 12, liftsStarted: true, liftsToBuild: 0 }), 5);
    eq("T44.12 built, trees planted, no lift to build: done", st({ corners: 4, batchRuns: 12, treesPlanted: true }), 5);
    eq("T44.13 the lift queue running wins in Region", st({ corners: 0, liftsRunning: true }), 4);
    eq("T44.14 a region without a build or a started lift: scan", st({ corners: 5, liftsToBuild: 2 }), 1);
    eq("T44.15 back from the lift build (region kept, Undo ended, a lift started): lifts", st({ corners: 5, liftsStarted: true, liftsToBuild: 2 }), 4);
    eq("T44.16 back from the lift build, every lift done: done", st({ corners: 5, liftsStarted: true }), 5);
    eq("T44.17 a lift started but no region: region", st({ corners: 0, liftsStarted: true, liftsToBuild: 2 }), 0);
  }

  // T246 / T262, r25 hubbuild (owner pick 2026-12-07, direction C): a family click opens the build half on it; a click on the open family
  // closes it and ends the tool it runs. Every family pads to one slot count. The dock's options fill two rows, the rest goes behind the
  // "More options" fold (fixed height, never a scrollbar). Key hints never print a default (an unbound key has no hint).
  {
    eq("T246.1 a click on a closed half opens it on the family", R.familyClick("lodges", false, "trails"), { open: true, family: "lodges", cancel: false });
    eq("T246.2 a click on another family while open shows it (no close, no cancel)", R.familyClick("gondola", true, "trails"), { open: true, family: "gondola", cancel: false });
    eq("T246.3 a click on the open family closes it and cancels", R.familyClick("trails", true, "trails"), { open: false, family: "trails", cancel: true });
    eq("T246.4 open state: engaged or stored keeps it open; the mismatch footer is always open",
      [R.footerOpen(false, false, true), R.footerOpen(true, false, true), R.footerOpen(false, true, true), R.footerOpen(false, false, false)], [false, true, true, true]);
    const none = { activeId: null, tree: false, quickRuns: false, liftTool: false };
    eq("T262.2 nothing engaged: nothing to cancel", R.closeCancel(none), []);
    eq("T262.3 a lit tile: its launch (the lift tool lights its own)", R.closeCancel({ ...none, activeId: "run0" }), ["launch"]);
    eq("T262.4 a lit tile and the lift tool flag: launch only (a lift toggle would open it again)", R.closeCancel({ ...none, activeId: "liftChair", liftTool: true }), ["launch"]);
    eq("T262.5 tree / quick runs / lift tool without a tile", [R.closeCancel({ ...none, tree: true }), R.closeCancel({ ...none, quickRuns: true }), R.closeCancel({ ...none, liftTool: true })],
      [["tree"], ["quickRuns"], ["liftTool"]]);
    eq("T262.7 a lit tile beside the tree tool: both end", R.closeCancel({ ...none, activeId: "run0", tree: true }), ["launch", "tree"]);
    eq("T262.6 r28: the merge overlay is a tool (the Merge tile): a close disarms it, beside any other tool", [R.closeCancel({ ...none, tree: true, merge: true }),
      R.closeCancel({ ...none, merge: true }), R.closeCancel({ ...none, activeId: "runGroomed", merge: true })], [["tree", "merge"], ["merge"], ["launch", "merge"]]);
    {
      const stripSrc = fs.readFileSync(path.join(srcDir, "hub", "BuildStrip.tsx"), "utf8");
      eq("T262.8 r28: a close (a click on the open family) sends every cancel, the merge one as armMergeOverlay(false)",
        [stripSrc.includes('else if (act === "merge") hubTriggers.armMergeOverlay(false);'), stripSrc.includes("cancelEngaged(true);")], [true, true]);
    }
    eq("T246.6 strip slots: the most tiles, at least 6", [R.stripSlots([3, 3, 6, 4]), R.stripSlots([3, 9, 2]), R.stripSlots([]), R.STRIP_MIN_SLOTS], [6, 9, 6, 6]);
    // dockTool: the engaged tool, in activeToolKey's order
    const di = (o) => Object.assign({ activeId: null, activeKind: "", trail: { active: false, bowl: false, park: false, catTrack: false }, tree: false, quickRuns: false, liftTool: false }, o);
    const tr = (bowl, park, catTrack) => ({ active: true, bowl, park, catTrack: !!catTrack });
    eq("T246.8b dockTool (r28): the merge overlay is a tool, after every other one", [R.dockTool(di({ merge: true })), R.dockTool(di({ merge: true, activeId: "lodgeMid", activeKind: "lodge" })),
      R.dockTool(di({ merge: true, tree: true }))], ["merge", "vanilla", "trees"]);
    eq("T246.8 dockTool: planner > trees > lift > trail (mode: trail, bowl, park, cat track) > any tile > none; the retired Cat track tile is no tool",
      [R.dockTool(di({ quickRuns: true, tree: true })), R.dockTool(di({ tree: true, activeId: "runGroomed", trail: tr(false, false) })), R.dockTool(di({ liftTool: true })),
        R.dockTool(di({ activeId: "liftGondola", activeKind: "line" })), R.dockTool(di({ activeId: "runGroomed", trail: tr(false, false) })),
        R.dockTool(di({ activeId: "runGroomed", trail: tr(true, false) })), R.dockTool(di({ activeId: "runGroomed", trail: tr(false, true) })),
        R.dockTool(di({ activeId: "runGroomed", trail: tr(false, false, true) })), R.dockTool(di({ activeId: "runCatTrack", activeKind: "run" })), R.dockTool(di({ activeId: "lodgeMid", activeKind: "lodge" })), R.dockTool(di({}))],
      ["planner", "trees", "liftLine", "liftLine", "trail", "bowl", "park", "catTrack", "vanilla", "vanilla", null]);
    const META = ITEMS.BUILD_ITEMS, HAS = new Set(["lifts", "trails", "lodges"]);
    eq("T246.9 dockFamily: our trail tools -> Trails, a tile -> its family, the lift tool (with or without a tile) -> Lifts, merge -> Lodges, the sign -> none",
      [R.dockFamily("park", "runGroomed", META, HAS), R.dockFamily("planner", null, META, HAS), R.dockFamily("vanilla", "school", META, HAS),
        R.dockFamily("liftLine", "liftTram", META, HAS), R.dockFamily("liftLine", null, META, HAS), R.dockFamily(null, "school", META, HAS),
        R.dockFamily("merge", null, META, HAS), R.dockFamily("vanilla", "sign", META, HAS), R.dockFamily("vanilla", "patrolHQ", META, HAS),
        R.dockFamily("vanilla", "safetyFence", META, HAS), R.dockFamily("vanilla", "baseStationGondola", META, HAS)],
      ["trails", "trails", "services", "lifts", "lifts", null, "lodges", null, "safety", "safety", "lifts"]);
    // T114 (r114, contract 100): the hand-placed signs. The object tool on one of our sign props is the "signs" tool of the Safety family:
    // after our own tools (they replace the object tool anyway), before any lit tile and the merge overlay; a close sends placeSign("").
    eq("T114.1 dockTool: the object tool on a sign is \"signs\"; the planner, trees, lift, trail and cat track tools win; it beats a lit tile and the merge overlay",
      [R.dockTool(di({ sign: true })), R.dockTool(di({ sign: true, tree: true })), R.dockTool(di({ sign: true, liftTool: true })),
        R.dockTool(di({ sign: true, activeId: "runGroomed", trail: tr(false, false) })), R.dockTool(di({ sign: true, activeId: "runGroomed", trail: tr(false, false, true) })),
        R.dockTool(di({ sign: true, activeId: "lodgeMid", activeKind: "lodge" })), R.dockTool(di({ sign: true, merge: true })), R.dockTool(di({ sign: false }))],
      ["signs", "trees", "liftLine", "trail", "catTrack", "signs", "signs", null]);
    eq("T114.2 dockFamily: the signs are Safety's", R.dockFamily("signs", null, ITEMS.BUILD_ITEMS, new Set(["safety"])), "safety");
    eq("T114.3 closeCancel: a close stops the sign tool, beside any other engaged tool",
      [R.closeCancel({ activeId: null, tree: false, quickRuns: false, liftTool: false, sign: true }),
        R.closeCancel({ activeId: null, tree: true, quickRuns: false, liftTool: false, sign: true, merge: true })],
      [["sign"], ["tree", "merge", "sign"]]);
    {
      const stripSrc = fs.readFileSync(path.join(srcDir, "hub", "BuildStrip.tsx"), "utf8");
      const dockSrc = fs.readFileSync(path.join(srcDir, "hub", "BuildDock.tsx"), "utf8");
      eq("T114.4 the strip: a close sends placeSign(\"\"), the Signs tile toggles, Safety carries the tile while C# offers a kind; the dock has the Signs cells",
        [stripSrc.includes('else if (act === "sign") hubTriggers.placeSign("");'), stripSrc.includes('if (signOn) { hubTriggers.placeSign(""); return; }'),
          stripSrc.includes('if (f === "safety") return signTile ? [...mine, "signs"] : mine;'), dockSrc.includes('case "signs": return d ? signCells(d.signs, t) : [];')],
        [true, true, true, true]);
      // Every kind C# can offer (PlacedSignRules.Kinds ids) has its dock art and its name; markers draw in color, hazard signs as masks.
      const csRules = path.join(srcDir, "..", "..", "SkiResortMod", "Systems", "PlacedSignRules.cs");
      if (fs.existsSync(csRules)) {
        const csKinds = [...fs.readFileSync(csRules, "utf8").matchAll(/new PlacedSignKind\("(\w+)",[^,]+,[^,]+,[^,]+,[^,]+, (true|false),/g)].map((m) => [m[1], m[2] === "true"]);
        const iconSrc = fs.readFileSync(path.join(srcDir, "hub", "hubIcons.ts"), "utf8");
        const textSrc = fs.readFileSync(path.join(srcDir, "hub", "hubText.ts"), "utf8");
        const artBad = [], nameBad = [];
        for (const [id, marker] of csKinds) {
          const art = new RegExp(`\\n  ${id}: \\{ src: \\w+, mask: (true|false), wide: (true|false) \\}`).exec(iconSrc);
          if (!art || (art[1] === "true") === marker) artBad.push(id);
          if (!new RegExp(`[\\s{]${id}: (BAND_NAME\\[[1-4]\\]|EU_CLASS_NAME\\[[1-5]\\]|\\["SkiResort\\.Hub\\.SIGN_KIND\\[\\w+\\]")`).test(textSrc)) nameBad.push(id);
        }
        eq("T114.5 every C# sign kind (13) has its dock art (a marker in color, a hazard sign a mask) and its name", [csKinds.length, artBad, nameBad], [13, [], []]);
      }
    }
    // dockLayout: rows of DOCK_COLUMNS, a wide cell spans both, rows past DOCK_ROWS go to the fold's page
    eq("T246.10 dock: the trail tool (Mode, Groomed / Snowmaking, Night lights / Signs) -> two rows + a fold of 1",
      R.dockLayout([1, 1, 1, 1, 1], false), { rows: [[0, 1], [2, 3]], fold: true, hidden: 1, dropped: 0 });
    eq("T246.11 dock: the fold open shows the second page in place of the first", R.dockLayout([1, 1, 1, 1, 1], true), { rows: [[4]], fold: true, hidden: 1, dropped: 0 });
    eq("T246.12 dock: a wide cell starts its own row; the park mode fits without a fold", [R.dockLayout([1, 2], false), R.dockLayout([1, 1, 2], false)],
      [{ rows: [[0], [1]], fold: false, hidden: 0, dropped: 0 }, { rows: [[0, 1], [2]], fold: false, hidden: 0, dropped: 0 }]);
    eq("T246.13 dock: a vanilla building's 7 facts (2 cost, 4 draw, terrain wide) -> 2 rows shown, 3 behind the fold", R.dockLayout([1, 1, 1, 1, 1, 1, 2], false),
      { rows: [[0, 1], [2, 3]], fold: true, hidden: 3, dropped: 0 });
    eq("T246.16 dock (r111, playtest P10): a second page of facts alone is no page: its facts drop, no fold; one control there keeps the fold",
      [R.dockLayout([1, 1, 1, 1, 1, 1, 2], false, [false, false, false, false, false, false, false]),
        R.dockLayout([1, 1, 1, 1, 1], false, [true, true, true, true, true]), R.dockLayout([1, 1, 1, 1, 2], true, [false, false, false, false, true]),
        R.dockLayout([2, 2], false, [true, false])],
      [{ rows: [[0, 1], [2, 3]], fold: false, hidden: 0, dropped: 3 }, { rows: [[0, 1], [2, 3]], fold: true, hidden: 1, dropped: 0 },
        { rows: [[4]], fold: true, hidden: 1, dropped: 0 }, { rows: [[0], [1]], fold: false, hidden: 0, dropped: 0 }]);
    let worst = 0;
    for (let n = 0; n <= 8; n++) for (let mask = 0; mask < (1 << n); mask++) {
      const spans = Array.from({ length: n }, (_, i) => ((mask >> i) & 1) ? 2 : 1);
      for (const more of [false, true]) worst = Math.max(worst, R.dockLayout(spans, more).rows.length);
    }
    eq("T246.14 fixed height: no span list of up to 8 cells shows more than DOCK_ROWS rows, folded or not", [worst, R.DOCK_ROWS, R.DOCK_COLUMNS], [2, 2, 2]);
    {
      const dock = fs.readFileSync(path.join(srcDir, "hub", "BuildDock.tsx"), "utf8");
      const van = dock.slice(dock.indexOf("function vanillaCells("), dock.indexOf("export function dockCells("));
      eq("T246.14b dock: a gondola station with an angle to choose shows its Type and Mid station rows, no fold; the fact row drops; the row is in no trail or road dock",
        [R.dockLayout([2, 2, 2], false, [true, true, false]), van.indexOf("typeCell(") < van.indexOf('key: "mid"') && van.includes("directCell(") === false, (dock.match(/key: "mid"/g) ?? []).length],
        [{ rows: [[0], [1]], fold: false, hidden: 0, dropped: 1 }, true, 1]);
    }
    eq("T246.15 dock: no cells -> no rows, no fold; junk spans read 1", [R.dockLayout([], false), R.dockLayout([0, NaN, 5], false)],
      [{ rows: [], fold: false, hidden: 0, dropped: 0 }, { rows: [[0, 1], [2]], fold: false, hidden: 0, dropped: 0 }]);
    // toolKeyHints: the player's own chords; an unbound one is left out, never a default
    const K = { build: "Enter", gladeDensity: "Ctrl+Shift+N", gladeTarget: "Ctrl+Shift+M" };
    const words = (hs) => hs.map((h) => (h.cap ? h.cap + " " : "") + (h.mouse ? h.mouse + " " : "") + h.word);
    eq("T246.16 key hints: trail, bowl, park, at most 4",
      [words(R.toolKeyHints("trail", K)), words(R.toolKeyHints("bowl", K)), words(R.toolKeyHints("park", K))],
      [["LMB draw", "Ctrl wheel width", "RMB stepBack", "Ctrl+Z undo"], ["LMB paint", "Shift LMB cut", "Ctrl wheel size", "Ctrl+Z undo"], 
        ["1-8 feature", "LMB place", "RMB remove", "Ctrl+Z undo"]]);
    eq("T246.17 key hints: cat track (the trail tool's), trees, planner, lift (stations / towers), a vanilla tool's one Esc hint, and none",
      [words(R.toolKeyHints("catTrack", K)), words(R.toolKeyHints("trees", K)), words(R.toolKeyHints("planner", K)),
        words(R.toolKeyHints("liftLine", K, { liftStep: "PickTop" })), words(R.toolKeyHints("liftLine", K, { liftStep: "Edit" })), words(R.toolKeyHints("vanilla", K)), R.toolKeyHints(null, K)],
      [["LMB draw", "Ctrl wheel width", "RMB stepBack", "Ctrl+Z undo"], ["LMB apply", "Ctrl+Shift+N density", "Ctrl+Shift+M target"],
        ["LMB corner", "Enter scan", "RMB back"], ["LMB station", "Esc back"], ["LMB tower", "RMB towerOff", "Enter build", "Esc back"], ["Esc back"], []]);
    eq("T246.17a key hints: a picked trail shows the Delete key in place of the width", [words(R.toolKeyHints("trail", K, { picked: true })), words(R.toolKeyHints("park", K, { picked: true })), words(R.toolKeyHints("bowl", K, { picked: true }))],
      [["LMB draw", "Del delete", "RMB stepBack", "Ctrl+Z undo"], ["1-8 feature", "LMB place", "RMB remove", "Ctrl+Z undo"],
        ["LMB paint", "Shift LMB cut", "Del delete", "Ctrl+Z undo"]]);
    eq("T246.17c the bowl dock of an edited bowl: its name with Delete over the Shape row",
      /function bowlCells\([^]*?if \(!sameEntity\(draw\.picked, NULL_ENTITY\)\) return \[pickedNameCell\(draw, t\), shapeCell\(draw, t\)\];/.test(fs.readFileSync(path.join(srcDir, "hub", "BuildDock.tsx"), "utf8")), true);
    eq("T246.17d no Del hint for a picked trail while a drawn one waits for Create: the key cancels that one",
      fs.readFileSync(path.join(srcDir, "hub", "BuildStrip.tsx"), "utf8").includes("picked: !isNullEntity(d.draw.picked) && !(d.draw.pending && !d.draw.direct) })"), true);
    eq("T246.17b key hints: signs place / rotate / back", words(R.toolKeyHints("signs", K)), ["LMB place", "RMB rotate", "Esc back"]);
    const UNBOUND = { build: "", gladeDensity: "", gladeTarget: "" };
    eq("T246.18 key hints: an unbound action has no hint (never a default)", [words(R.toolKeyHints("trees", UNBOUND)), words(R.toolKeyHints("planner", UNBOUND)),
      R.KEY_HINTS_MAX], [["LMB apply"], ["LMB corner", "RMB back"], 4]);
    // every hint word has its hubText entry (one word after its key cap)
    const allWords = new Set();
    for (const tool of ["trail", "bowl", "park", "catTrack", "trees", "planner", "liftLine", "signs", "vanilla"]) for (const o of [{}, { liftStep: "Edit" }, { picked: true }])
      for (const h of R.toolKeyHints(tool, K, o)) allWords.add(h.word);
    const kwSrc = fs.readFileSync(path.join(srcDir, "hub", "hubText.ts"), "utf8");
    eq("T246.19 every key hint word is a KEY_WORD entry", [...allWords].filter((w) => !kwSrc.includes(`  ${w}: ["SkiResort.Hub.KEY_WORD[`)), []);
    // Labeled rows (owner pick: B's option rows): each dock cell is its label at the left, its control at the right; the fold is a
    // button at the last shown row's end; the dock reads no binding (the mismatch footer mounts no non-core subscription).
    const dockSrc = fs.readFileSync(path.join(srcDir, "hub", "BuildDock.tsx"), "utf8");
    const stripSrc = fs.readFileSync(path.join(srcDir, "hub", "BuildStrip.tsx"), "utf8");
    eq("T246.20 dock cells: label left, control right; the fold at the last row's end; no binding read in BuildDock.tsx; the key never a default",
      [/\{c\.label !== "" && <div className=\{styles\.dockLabel\}>\{c\.label\}<\/div>\}\s*<div className=\{cx\(styles\.dockControl, c\.fact && styles\.dockControlFact\)\}>\{c\.control\}<\/div>/.test(dockSrc),
        /\{layout\.fold && ri === last && \(/.test(dockSrc), /useValue\(/.test(dockSrc), /Ctrl\+Shift/.test(dockSrc + stripSrc),
        stripSrc.includes("toolKeyHints(tool, d.keys,")], [true, true, false, false, true]);
    eq("T246.21 a vanilla tool keeps its line with name and price, and its key hint stands beside it (never in its place)",
      [/const OUR_TOOLS[^;]*"vanilla"/.test(stripSrc), stripSrc.includes("lineCls = styles.buildLineName; sideHints = backHint;"),
        stripSrc.includes("{sideHints.length > 0 && <KeyHintsView hints={sideHints} side t={t} />}")], [false, true, true]);
  }

  // the area's lesson price and its demand (C# SkiMoneyRules.LessonPriceMax / LessonFactor: MoneyBatch T16 has the same bounds)
  {
    eq("LP.1 the most a lesson costs: twice the default price, 0 without lessons or unknown", [150, 98, 8, 0, -1, NaN].map((x) => R.lessonPriceMax(x)), [300, 196, 16, 0, 0, 0]);
    const s150 = R.lessonPriceStops(150);
    eq("LP.2 the slider's stops: money in steps of 5 up to that", [s150.length, s150[0], s150[29], s150[59], R.lessonPriceStops(98).pop()], [60, 5, 150, 300, 195]);
    eq("LP.3 no lessons: two stops, so the dead slider keeps its track", [R.lessonPriceStops(0), R.lessonPriceStops(-1)], [[5, 10], [5, 10]]);
    eq("LP.4 the default price 98 has a thumb between two stops", R.sliderPos(R.lessonPriceStops(98), 98) > 0, true);
    eq("LP.6 demand: 120 % from three quarters of the default down, 100 at it, 60 at one and a half, 20 at twice, 0 off, -1 unknown",
      [5, 75, 112, 150, 170, 225, 300, 0, -1].map((p) => R.lessonFactorPct(p, 150)).concat(R.lessonFactorPct(100, -1)), [120, 120, 120, 100, 89, 60, 20, 0, -1, -1]);
    eq("LP.7 income peaks beside the default price (170 of 300), not at an end", s150.reduce((m, p) => (p * R.lessonFactor(p, 150) > m * R.lessonFactor(m, 150) ? p : m)), 170);
    {
      const cs = fs.readFileSync(path.join(srcDir, "..", "..", "SkiResortMod", "Systems", "SkiMoneyRules.cs"), "utf8");
      const num = (n) => Number((new RegExp("const (?:int|double) " + n + " = ([0-9.]+);").exec(cs) || [])[1]);
      eq("LP.8 the curve is the C# one", [num("LessonPriceStep"), num("LessonPriceSpan"), num("LessonFactorMax"), num("LessonCurveAt0"), num("LessonCurveSlope"), num("LessonCurveUnit")],
        [R.LESSON_PRICE_STEP, R.LESSON_PRICE_SPAN, R.LESSON_FACTOR_MAX, 9, 4, 5]);
    }
    const lp = fs.readFileSync(path.join(srcDir, "hub", "LessonPrice.tsx"), "utf8"), mv = fs.readFileSync(path.join(srcDir, "hub", "MoneyView.tsx"), "utf8");
    eq("LP.5 the control sends the area's own price, the button goes back to the default, and it stands under the ticket price in the Prices fold",
      [lp.includes("onCommit={(v) => hubTriggers.setAreaLesson(sign, v)}") && lp.includes("heat={(v) => demandHeat(lessonFactorPct(v, fair))}"), mv.includes("hubTriggers.setAreaUseDefault(row.sign, 3)"),
        /<PriceLine [^\n]*\n[^\n]*\/>\s*\{l && school !== "none" && school !== "unknown" && \(\s*<LessonPrice /.test(mv)], [true, true, true]);
  }

  // T317: the guests' own budgets (C# SkiBudgetRules; ResortBatch BudgetTests GB-7 and GB-8 hold the same rows)
  {
    const start = [144, 72, 63, 117, 108, 99, 90, 207, 26, 7, 8, 8, 7, 7, 8, 29], prices = [100, 130, 160, 200, 300, 400];
    const pct = (b, tol, q) => prices.map((p) => R.factorPct(R.guestPriceFactor(b, p, tol, q)));
    eq("T317.1 the average guest at attraction 200 and on a small hill", [pct(start, 40, 2), pct(start, 0, 1)], [[100, 97, 91, 81, 56, 33], [70, 55, 40, 20, 0, 0]]);
    eq("T317.2 without the shares the plain curve", [pct([], 40, 1.88), pct(undefined, 40, 1)], [prices.map((p) => R.priceFactorPct(p, 40, 1.88)), prices.map((p) => R.priceFactorPct(p, 40, 1))]);
    eq("T317.3 a guest's worth lies between 1 and the area's worth squared", [R.guestWorth(2, 0.7), R.guestWorth(1.2, 0.7), R.guestWorth(1, 0.6), R.guestWorth(1, 1.4), R.guestWorth(1.88, 1), R.guestWorth(1.88, NaN)], [1.4, 1, 1, 1, 1.88, 1.88]);
    eq("T317.4 the price that turns nobody away is the smallest budget's", [R.guestPriceFull(start, 40, 2), R.guestPriceFull(start, 0, 1), R.guestPriceFull([], 40, 2), R.guestPartyPriceFull(start, 40, 2), R.guestPartyPriceFull(start, 0, 1)],
      [96, 40, 120, 180, 100]);
    const both = [0, 0, 0, 500, 0, 0, 0, 0, 500, 0, 0, 0, 0, 0, 0, 0];   // average residents, poor tourists
    eq("T317.4b the tourists count as well as the residents", [R.guestPriceFull(both, 40, 2), Math.round(1000 * R.guestPriceFactor(both, 200, 40, 2)),
      Math.round(500 * (R.priceFactor(200, 40, 2) + R.priceFactor(200, 40, 1.4)))], [96, 714, 714]);
    eq("T317.5 and up to it the track stays green, above it not", [96, 98, 105].map((p) => R.guestPriceFactor(start, p, 40, 2) === 1), [true, false, false]);
    eq("T317.6 a budget that hardly a guest has does not set that price", [R.budgetRange([5, 995, 0, 0, 0, 0, 0, 0], false), R.budgetRange(start, true), R.budgetRange([], false)].map((r) => r.map((v) => Math.round(v * 10))), [[8, 8], [7, 14], [10, 10]]);
    eq("T317.7 the ticket a household judges its pass by", [R.guestPassTicket(200, 2, 0.7), R.guestPassTicket(200, 2, 1.4), R.guestPassTicket(200, 1.2, 0.7), R.guestPassTicket(200, 2, 1)], [140, 280, 167, 200]);
    eq("T317.8 the pass demand is the residents' average", [R.factorPct(R.guestPassDemand(start, 800, 200, 1, 2)), R.factorPct(R.guestPassDemand([], 800, 200, 1, 2)), R.factorPct(R.guestPassDemand(start, 400, 100, 1, 1)), R.guestPriceFactor(start, -1)], [95, 100, 100, -1]);
    const rules = fs.readFileSync(path.join(srcDir, "..", "..", "SkiResortMod", "Systems", "SkiBudgetRules.cs"), "utf8");
    eq("T317.9 the steps are the C# ones", [rules.includes("Steps = " + R.BUDGET_STEPS + ", Rows = 2 * Steps"), rules.includes("StepFirst = " + R.BUDGET_FIRST + ", StepSize = " + R.BUDGET_STEP)], [true, true]);
  }

  // T314: what a day at the area is worth (C# SkiWorthRules; ResortBatch WorthTests holds the same rows)
  {
    const q = R.dayWorth({ dayWorthPct: 188 });
    eq("T314.1 the worth from the live row, 1 while unknown", [q, R.dayWorth({ dayWorthPct: -1 }), R.dayWorth(null), R.dayWorth({ dayWorthPct: 100 })], [1.88, 1, 1, 1]);
    eq("T314.2 the ticket curve at attraction 188 with a luxury lodge", [100, 130, 200, 220, 300, 400].map((p) => R.priceFactorPct(p, 40, q)), [100, 96, 77, 72, 51, 24]);
    eq("T314.3 the same prices at attraction 100", [100, 130, 200, 220, 300, 400].map((p) => R.priceFactorPct(p, 40, 1)), [90, 75, 40, 30, 0, 0]);
    eq("T314.4 full-demand prices: ski days and tourist groups", [R.priceFullWith(40, q), R.priceFullWith(40, 2), R.priceFullWith(0, 1), R.partyPriceFullWith(40, q), R.partyPriceFullWith(0, 1)], [115, 120, 40, 228, 100]);
    eq("T314.5 the ticket a lesson is judged against", [R.judgedTicket(130, 1), R.judgedTicket(400, 1), R.judgedTicket(400, 1.5), R.judgedTicket(400, 2), R.judgedTicket(0, 2)], [130, 200, 300, 400, 0]);
    eq("T314.8 a lesson is judged against the whole ticket while the worth is not known", [R.judgedShare({ areaTicket: 246, dayWorthPct: -1 }), R.judgedShare({ areaTicket: 400, dayWorthPct: 100 }), R.judgedShare({ areaTicket: 0, dayWorthPct: 100 })], [1, 0.5, 1]);
    // C# SkiWorthRules.BestTicket / PassTicket (WorthTests W-12 holds the same rows)
    eq("T314.9 the ticket that earns the most", [[0, 1], [40, 1], [20, 1.5], [40, 1.88], [40, 2]].map(([tol, w]) => R.bestTicket(tol, w)), [120, 140, 190, 246, 260]);
    eq("T314.10 a pass counts the ticket only up to there", [[100, 0, 1], [200, 0, 1], [400, 0, 1], [246, 40, q], [400, 40, q], [0, 40, q]].map(([p, tol, w]) => R.passTicket(p, tol, w)), [100, 120, 120, 246, 246, 0]);
    eq("T314.11 the live row's pass ticket wins, the ticket stands in before it", [R.passTicketOf({ passTicket: 120 }, 200), R.passTicketOf({ passTicket: -1 }, 200), R.passTicketOf(null, 90)], [120, 200, 90]);
    eq("R334 the season pass is judged against its own ticket, the pass ticket stands in before it",
      [R.seasonPassTicketOf({ passTicket: 100, seasonPassTicket: 58 }, 200), R.seasonPassTicketOf({ passTicket: 100, seasonPassTicket: -1 }, 200), R.seasonPassTicketOf(null, 90)], [58, 100, 90]);
    eq("T314.12 a ticket above the best one sells no destination pass more", [R.destSharePct(50, 700, 400, 0, 1), R.destSharePct(50, 700, 400, 0, 1, 120), R.destSharePct(50, 700, 400, 0, 1, 200)], [13, 13, 16]);
    // The Money view: a price that cannot change now gives no advice, and an unknown worth draws no red track
    const money = fs.readFileSync(path.join(srcDir, "hub", "MoneyView.tsx"), "utf8");
    const saleLine = money.slice(money.indexOf("function SaleLine("), money.indexOf("function DestLine("));
    eq("T314.13 the sale line names what limits the room and says nothing about the locked price", [saleLine.includes("LIMIT_BY[limitBy]"), saleLine.includes("moneyPassTipLower"), money.includes("locked && open ? null : judged > full")], [true, false, true]);
    eq("T314.14 the ticket track stays green until the worth of a day is known", [money.includes("const known = tolerance >= 0 && worth > 0;"), money.includes("demandHeat(known ? factorPct(guestPriceFactor(budgets, v, tol, worth)) : 100)"), money.includes("worth={l && l.dayWorthPct > 0 ? dayWorth(l) : 0} budgets={l?.budgets} passPrice")], [true, true, true]);
    eq("T314.15 each lever line shows only while it still raises something", [money.includes("known && worth < DAY_WORTH_MAX && t(HUB_LOC.moneyPriceTipAttraction)"), money.includes("known && tol < LUXURY_PRICE_TOLERANCE && t(HUB_LOC.moneyPriceTipLodges)"), money.includes("known && worth >= DAY_WORTH_MAX && tol >= LUXURY_PRICE_TOLERANCE && t(HUB_LOC.moneyPriceTipMax)")], [true, true, true]);
    const salePlan = R.defaultPlan(260);   // on sale in season months 1 to 4, the rise in month 3
    const sold = (passLimit, passesInForce, month = 1) => R.passesSoldOut({ passLimit, passesInForce }, R.planWindow(salePlan, month, 7));
    eq("T314.6 sold out: at the limit, above it, not below, not at limit 0 (no trails, no lodge) or unknown", [sold(41, 41), sold(41, 60), sold(41, 40), sold(0, 0), sold(0, 5), sold(-1, 5), sold(41, -1)], [true, true, false, false, false, false, false]);
    eq("R335 sold out only in the sale months, before and after the rise", [0, 1, 2, 3, 4, 5, 11].map((m) => sold(41, 41, m)), [false, true, true, true, true, false, false]);
    eq("R335 no live row, no known month: no line", [R.passesSoldOut(null, R.planWindow(salePlan, 2, 7)), sold(41, 41, -1)], [false, false]);
    const none = (passLimit, passLimitBy, month = 1) => R.passesNoLift({ passLimit, passLimitBy }, R.planWindow(salePlan, month, 7));
    eq("T314.8 no lift open: a limit of 0 set by the lifts, in the sale months; not one by the price (0), with room or unknown",
      [none(0, 4), none(0, 0), none(0, 2), none(41, 4), none(-1, 0), none(0, 4, 11), R.passesNoLift(null, null)], [true, false, false, false, false, false, false]);
    eq("T314.7 a dearer fee keeps more tourists on a pass where a day is worth more", [R.destSharePct(50, 1200, 200, 40, q) > R.destSharePct(50, 1200, 200, 40, 1), R.destSharePct(50, 400, 100, 0, 1) === R.destSharePct(50, 400, 100)], [true, true]);
  }

  // T240: the Money view's price stepper (C# SkiMoneyRules.SnapTicketPrice mirrors snapTicketPrice: MoneyBatch has the same rows)
  {
    eq("T240.1 snap: below 0", R.snapTicketPrice(-5), 0);
    eq("T240.2 snap: 2 down, 3 up", [R.snapTicketPrice(2), R.snapTicketPrice(3)], [0, 5]);
    eq("T240.3 snap: on the step", R.snapTicketPrice(105), 105);
    eq("T240.4 snap: 198 up, 999 to the max", [R.snapTicketPrice(198), R.snapTicketPrice(999)], [200, 500]);
    eq("T240.5 price slider stops: 0..300 step 5, then step 10 to 500, so the low prices keep their width", [R.PRICE_STOPS.length, R.PRICE_STOPS[1], R.PRICE_STOPS[60], R.PRICE_STOPS[61], R.PRICE_STOPS[80]], [81, 5, 300, 310, 500]);
    eq("T240.6 every price stop is one C# takes as it is", R.PRICE_STOPS.every((v) => R.snapTicketPrice(v) === v) && R.PASS_PRICE_STOPS.every((v) => R.clampPassPrice(v) === v), true);
    eq("T240.7 an old price between two stops keeps its place: 305 of the Options slider, a pass at 1,020", [R.sliderPos(R.PRICE_STOPS, 305), R.sliderPos(R.PASS_PRICE_STOPS, 1020)], [60.5 / 80, 49.5 / 99]);
    eq("T240.9 full demand by tolerance (A-frame / hut 0, chalet 20, summit / grand 40)", [0, 20, 40].map((x) => R.priceFullWith(x)), [40, 60, 80]);
  }

  // r3/sliders (DECISIONS 677): the one demand word, the "N % fewer" line and pass demand. The pass table is the same literal as MoneyBatch's
  // PassFactor rows (C# SkiMoneyRules.PassFactor); the word edges sit on round factors.
  {
    eq("R3S.1 demand words at the band edges", [100, 99, 85, 84, 60, 59, 40, 39, 0, -1].map(R.demandWord),
      ["unaffected", "high", "high", "fair", "fair", "low", "low", "veryLow", "veryLow", null]);
    // the price words by lodge: no better lodge, a Chalet, a luxury lodge (DESIGN.md 0.2)
    const word = (p, tol) => R.demandWord(R.priceFactorPct(p, tol));
    eq("R3S.2 price words, no better lodge: 40, 45, 70, 75, 120, 125, 160, 165, 200", [40, 45, 70, 75, 120, 125, 160, 165, 200].map((p) => word(p, 0)),
      ["unaffected", "high", "high", "fair", "fair", "low", "low", "veryLow", "veryLow"]);
    eq("R3S.3 price words, luxury lodge: 80, 85, 110, 115, 160, 165, 200", [80, 85, 110, 115, 160, 165, 200].map((p) => word(p, 40)),
      ["unaffected", "high", "high", "fair", "fair", "low", "low"]);
    eq("R3S.4 fewer %: rounded to 5 (0.7 -> 30, 0.975 -> 5, 0.2 -> 80, 1 -> 0, unknown)", [0.7, 0.975, 0.2, 1, 0.3, -1].map(R.fewerPct), [30, 5, 80, 0, 70, -1]);
    eq("R3S.5 the price example: 120 with a Chalet = 30 % fewer than at 60", R.fewerPct(R.priceFactor(120, 20)), 30);
    eq("R3S.6 heat: green, amber at 60, red at 20, unknown green", [100, 60, 20, -1].map((p) => R.demandHeat(p)), [[0, 0], [1, 0], [1, 1], [0, 0]]);
    eq("R3S.7 pass price stops: 20..1000 step 20, then step 40 to 3000", [R.PASS_PRICE_STOPS.length, R.PASS_PRICE_STOPS[0], R.PASS_PRICE_STOPS[49], R.PASS_PRICE_STOPS[50], R.PASS_PRICE_STOPS[99]], [100, 20, 1000, 1040, 3000]);
    // the same literals as C# tests/ResortBatch PlanRulesTests: three cities, a short season, no ticket, a player's own price
    eq("R351.1 the default early price: 0 = 6 day tickets, 1,200 at most", [[0, 120], [0, 211], [0, 130], [0, 42], [0, 100], [0, 200], [0, 0], [0, 1], [1200, 130], [405, 130]].map(([o, k]) => R.defaultEarly(o, k)),
      [720, 1200, 780, 260, 600, 1200, 600, 20, 1200, 400]);
    const sale = R.planWindow(R.defaultPlan(600), 3, 7);
    eq("R351.3 the pass price now: the live row's, 0 = nothing sold", [[{ passNow: 0 }, sale, false], [{ passNow: 0 }, sale, true], [{ passNow: 620 }, sale, false], [{ passNow: 620 }, sale, true], [null, sale, false],
      [{ passNow: 620 }, R.planWindow(R.defaultPlan(600), 7, 7), false], [{ passNow: 620 }, null, false]].map((a) => R.passPriceNow(...a)), [0, 0, 620, sale.price, sale.price, 0, 0]);
    eq("R351.2 the day ticket the automatic price names", [120, 200, 211].map(R.autoTicket), [120, 200, 200]);
    // ticket 100: full up to 400, 50 % at 800, 25 % at 1,000, 0 from 1,200; no ticket or no pass price = 0
    eq("R3S.8 pass factor % at ticket 100", [100, 400, 500, 600, 800, 1000, 1200, 2000].map((p) => R.passFactorPct(p, 100)), [100, 100, 88, 75, 50, 25, 0, 0]);
    eq("R3S.9 pass factor edges: no ticket, no price, unknown", [R.passFactor(400, 0), R.passFactor(0, 100), R.passFactor(NaN, 100)], [0, 0, -1]);
    eq("R3S.10 pass limit = 4 x the ticket", [R.passFullPrice(65), R.passFullPrice(100), R.passFullPrice(-1)], [260, 400, 0]);
  }
  {
    // 1.0.3 R3-B: the destination pass and the sale window. The same literals as C# tests/ResortBatch/PassRulesTests.cs (parity).
    eq("R3B.1 dest fee = round(pass / 4), at most 80 % of the ticket, 0 tickets off", [[320, 80], [400, 80], [240, 80], [300, 80], [20, 80], [2000, 200], [400, 0], [400, 1], [780, 130], [1200, 400]]
      .map(([p, t]) => R.destFee(p, t)), [64, 64, 60, 64, 5, 160, 0, 1, 104, 300]);
    eq("R3B.1b the fee tooltip names the most of the rule", fs.readFileSync(path.join(srcDir, "hub", "hubText.ts"), "utf8").includes(`at most ${R.DEST_FEE_MAX_PCT}% of the lift ticket."`), true);
    eq("R3B.2 dest share %: PASS-3 (50, 320, 80) = 44, pass 240 = 45, Chalet at 320 = 49, off, tickets off, 90 with a luxury lodge", [
      R.destSharePct(50, 320, 80), R.destSharePct(50, 240, 80), R.destSharePct(50, 320, 80, 20), R.destSharePct(0, 320, 80), R.destSharePct(50, 320, 0),
      R.destSharePct(100, 400, 200, 40), R.destSharePct(NaN, 320, 80)], [44, 45, 49, 0, 0, 90, -1]);
    eq("R3B.3 stepped price +15 %, snapped to 20", [320, 400, 100, 20, 2000, 3000].map(R.steppedPassPrice), [360, 460, 120, 20, 2000, 3000]);
    eq("R3B.4 clamp pass price", [0, -5, 29, 30, 410, 5000].map(R.clampPassPrice), [20, 20, 20, 40, 420, 3000]);
    // a December winter (season starts in July = 7): Jul before, Aug-Sep opening, Oct-Nov stepped, Dec-Jun closed
    eq("R3B.5 phases, July season", [6, 7, 8, 9, 10, 11, 0, 5].map((m) => R.salePhaseOf(R.seasonMonthOf(m, 7))),
      ["before", "opening", "opening", "stepped", "stepped", "closed", "closed", "closed"]);
    // a June winter (season starts in January = 1): Jan before, Feb-Mar opening, Apr-May stepped, Jun-Dec closed
    eq("R3B.6 phases, January season", [0, 1, 2, 3, 4, 5, 11].map((m) => R.salePhaseOf(R.seasonMonthOf(m, 1))),
      ["before", "opening", "opening", "stepped", "stepped", "closed", "closed"]);
    eq("R3B.7 unknown month or season", [R.seasonMonthOf(-1, 7), R.seasonMonthOf(3, 0), R.salePhaseOf(-1), R.saleWindow(3, 0, 320)], [-1, -1, null, null]);
    eq("R3B.8 sale window, July season in August at 320", R.saleWindow(7, 7, 320),
      { phase: "opening", open: 7, stepAt: 8, last: 10, price: 320, stepped: 360 });
    eq("R3B.9 sale window, January season in December", R.saleWindow(11, 1, 400),
      { phase: "closed", open: 1, stepAt: 2, last: 4, price: 400, stepped: 460 });
    eq("T265.3 the step is 15 %", R.SALE_STEP_PCT, 15);
    eq("T265.4 the rise shown is the real one (20 step snap, a rise ends at 2,000)", [320, 100, 80, 2400, 20].map((p) => R.stepRisePct(R.saleWindow(7, 7, p))), [13, 20, 25, 0, 0]);
    eq("T258.3 full-demand price = default ticket + tolerance", [R.partyPriceFullWith(0), R.partyPriceFullWith(40), R.partyPriceFullWith(-1)], [100, 140, 100]);
    eq("T258.6 turned-away row shown", [R.priceTurnedShown(null), R.priceTurnedShown({ priceTurnedThisMonth: 0, priceTurnedLastMonth: 0 }),
      R.priceTurnedShown({ priceTurnedThisMonth: 3, priceTurnedLastMonth: -1 }), R.priceTurnedShown({ priceTurnedThisMonth: -1, priceTurnedLastMonth: 2 })],
      [false, false, true, true]);
    // T284 (contract 62): the per-area plan rules, mirror of C# SkiPassPlanRules (tests/ResortBatch PlanRulesTests, same rules).
    const DEF = { early: 400, risePct: 15, saleMask: 0x1e, riseMask: 0x8 };
    eq("T284.1 rise clamp (0-50, step 5, half up)", [-5, 0, 2, 3, 7, 8, 48, 50, 51, 100].map(R.clampRisePct), [0, 0, 0, 5, 5, 10, 50, 50, 50, 50]);
    eq("T284.1 rise stops", [R.RISE_STOPS.length, R.RISE_STOPS[0], R.RISE_STOPS[10]], [11, 0, 50]);
    eq("T284.1 the default plan is the 1.0.3 calendar", R.defaultPlan(390), { early: 400, risePct: 15, saleMask: 0x1e, riseMask: 0x8 });
    eq("T284.2 sanitize: gap filled, rise outside the run and on its first month dropped, prices clamped",
      R.sanitizePlan({ early: 330, risePct: 17, saleMask: 0x801, riseMask: 0x1001 }), { early: 340, risePct: 15, saleMask: 0xfff, riseMask: 0 });
    eq("T284.2 sanitize: no sale month = the default run; first three rises only",
      [R.sanitizePlan({ early: 400, risePct: 15, saleMask: 0, riseMask: 0x3e }), R.sanitizePlan({ early: 400, risePct: 15, saleMask: 0xfff, riseMask: 0xffe })],
      [{ early: 400, risePct: 15, saleMask: 0x1e, riseMask: 0x1c }, { early: 400, risePct: 15, saleMask: 0xfff, riseMask: 0xe }]);
    eq("T284.3 compound rises, each snapped to 20, capped", [R.priceAfter(DEF, 0), R.priceAfter(DEF, 1), R.priceAfter(DEF, 2),
      R.priceAfter({ early: 3000, risePct: 50, saleMask: 0x1e, riseMask: 0x8 }, 3)], [400, 460, 520, 3000]);
    eq("T320.1 a plan from before the 3,000 slider keeps its prices: 1,900 with 15 % rises, 800 with 50 % rises; an early price above 2,000 does not rise",
      [[1900, 15], [800, 50], [2400, 15]].map(([early, risePct]) => [1, 2, 3].map((n) => R.priceAfter({ early, risePct, saleMask: 0x1e, riseMask: 0x1c }, n))),
      [[2000, 2000, 2000], [1200, 1800, 2000], [2400, 2400, 2400]]);
    eq("T284.3 default plan phases by season month", Array.from({ length: 12 }, (_, m) => R.planPhaseAt(DEF, m)),
      ["before", "opening", "opening", "stepped", "stepped", "closed", "closed", "closed", "closed", "closed", "closed", "closed"]);
    {
      // the default plan = the 1.0.3 calendar at every month and early price (oracle: the tested 1.0.3 functions)
      let same = true;
      for (const early of [20, 100, 320, 400, 1980, 2000]) {
        for (let m = 0; m < 12; m++) {
          const p = R.defaultPlan(early), ph = R.salePhaseOf(m);
          same = same && R.planPhaseAt(p, m) === ph;
          if (ph === "opening" || ph === "stepped") { const w = R.saleWindow((6 + m) % 12, 7, early); same = same && R.priceInMonth(p, m) === (w && w.phase === "stepped" ? R.steppedPassPrice(early) : R.clampPassPrice(early)); }
        }
      }
      eq("T284.3 default plan == the 1.0.3 calendar (phase and price paid)", same, true);
    }
    eq("T284.4 month chips of the default plan", Array.from({ length: 6 }, (_, m) => R.monthChip(DEF, m)), ["off", "sale", "sale", "rise", "sale", "off"]);
    eq("T284.4 cycle: off joins, first leaves, middle rises, rise clears, last rises, far month extends",
      [0, 1, 2, 3, 4, 6].map((m) => { const p = R.cycleMonth(DEF, m); return [p.saleMask, p.riseMask]; }),
      [[0x1f, 0x8], [0x1c, 0x8], [0x1e, 0xc], [0x1e, 0], [0x1e, 0x18], [0x7e, 0x8]]);
    eq("T284.4 cycle: a rise at the run's end leaves the run; a one-month run keeps its month",
      [R.cycleMonth({ ...DEF, riseMask: 0x18 }, 4), R.cycleMonth({ early: 400, risePct: 15, saleMask: 0x2, riseMask: 0 }, 1)].map((p) => [p.saleMask, p.riseMask]),
      [[0x0e, 0x8], [0x2, 0]]);
    eq("T284.4 cycle: no fourth rise; a middle month at three rises stays on sale",
      ((p) => [p.saleMask, p.riseMask])(R.cycleMonth({ early: 400, risePct: 15, saleMask: 0x7e, riseMask: 0x1c }, 5)), [0x7e, 0x1c]);
    eq("T284.5 window before the run (July season, July)", R.planWindow(DEF, 0, 7), { phase: "before", open: 7, through: 8, last: 10, price: 400, next: 460, risePct: 0 });
    eq("T284.5 window after the first rise", R.planWindow(DEF, 3, 7), { phase: "stepped", open: 7, through: 10, last: 10, price: 460, next: 0, risePct: 15 });
    eq("T284.5 window after the run", R.planWindow(DEF, 7, 7).phase, "closed");
    eq("T284.5 window unknown", [R.planWindow(DEF, -1, 7), R.planWindow(DEF, 0, 0), R.planWindow(DEF, 12, 7)], [null, null, null]);
    eq("T284.6 value-left demand (ticket 100, pass 400): s 1, 0.8, 0.5, 0.25, 0", [1, 0.8, 0.5, 0.25, 0].map((s) => Math.round(R.planDemand(400, 100, s) * 100)),
      [100, 70, 25, 0, 0]);
    eq("T284.6 winter months (season positions)", [R.winterMonthMask(5, 9), R.winterMonthMask(5.5, 8.2), R.winterMonthMask(6, 6), R.winterMonthMask(NaN, 9)],
      [0x1e0, 0x1e0, 0, 0]);
    eq("T284.7 months argument (sale | rise << 12)", [R.planMonthsArg(DEF), R.planMonthsArg({ ...DEF, saleMask: 0x1fff, riseMask: 0x800 })], [0x801e, 0x800fff]);
    eq("T284.7 calendar month of a season month", [R.calendarMonthOf(0, 7), R.calendarMonthOf(5, 7), R.calendarMonthOf(6, 7), R.calendarMonthOf(11, 1)], [6, 11, 0, 11]);
    const LIVE = { areaTicket: 90, passEarly: 260, passRisePct: 15, passSaleMask: 0x1e, passRiseMask: 0x8,
      passNextEarly: 300, passNextRisePct: 20, passNextSaleMask: 0x3e, passNextRiseMask: 0x10 };
    eq("T284.7 plans as sent (in force / next / unknown)", [R.planOf(LIVE, false), R.planOf(LIVE, true), R.planOf(null, true), R.planOf({ ...LIVE, passEarly: -1 }, false)],
      [{ early: 260, risePct: 15, saleMask: 0x1e, riseMask: 0x8 }, { early: 300, risePct: 20, saleMask: 0x3e, riseMask: 0x10 }, null, null]);
    eq("T284.7 the area ticket, else the Options price, else unknown", [R.areaTicketOf(LIVE, { known: true, ticketPrice: 65 }),
      R.areaTicketOf(null, { known: true, ticketPrice: 65 }), R.areaTicketOf({ areaTicket: -1 }, { known: true, ticketPrice: 65 }),
      R.areaTicketOf({ areaTicket: 0 }, { known: true, ticketPrice: 65 }), R.areaTicketOf(null, { known: false, ticketPrice: 65 })], [90, 65, 65, 0, -1]);

    // 1.0.4 price edges (owner harness pass: "page jumps around a lot, and the slider acts weird and disappears if I jump to 0"); the
    // pager half is PG.1 (hubRules.anchoredPage), next to T30.
    // The minima: the ticket 0 (lift tickets off, C# TicketGate.Off), the pass 20 (no free pass: the slider has no 0), the rise 0 ("No
    // price rise"). Each minimum is a stop, so the thumb is drawn at the left end and stays grabbable.
    eq("T284.9 slider minima (ticket / pass / rise) and their thumb at the left end", [R.PRICE_STOPS[0], R.PASS_PRICE_STOPS[0], R.RISE_STOPS[0],
      R.sliderPos(R.PRICE_STOPS, 0), R.sliderPos(R.PASS_PRICE_STOPS, 20), R.sliderPos(R.RISE_STOPS, 0)], [0, 20, 0, 0, 0, 0]);
    {
      // Stable rows: the Income fold's price blocks draw the same rows in every state (no row comes or goes under the pointer)
      const mv = fs.readFileSync(path.join(srcDir, "hub", "MoneyView.tsx"), "utf8");
      const body = (name) => { const i = mv.indexOf(`function ${name}(`); const j = mv.indexOf("\nfunction ", i + 1); return i < 0 ? "" : mv.slice(i, j < 0 ? mv.length : j); };
      const price = body("PriceLine"), pass = body("PassLine"), sale = body("SaleLine"), dest = body("DestLine");
      eq("T284.10 stable rows: no conditional row in the ticket and pass blocks, no block that vanishes at ticket 0",
        [/\{[^{}]*&&\s*<UseDefault/.test(price + pass), /\{showNext &&/.test(pass), /ticket > 0\)\) return null/.test(pass),
          /return null/.test(sale), /return null/.test(dest), /disabled=\{ticketsOff\}/.test(pass), /off=\{ticketsOff\}/.test(pass)],
        [false, false, false, false, false, true, true]);
      eq("T284.10 a 0 % rise says \"No price rise\"; the ticket at 0 says lift tickets are off", [pass.includes("HUB_LOC.moneyRiseNone"), price.includes("HUB_LOC.moneyPriceLineOff")], [true, true]);
      const txt = fs.readFileSync(path.join(srcDir, "hub", "hubText.ts"), "utf8");
      eq("T284.11 demand in plain words: 5 guest words, 5 buyer words, no \"Demand:\" template, no DEMAND_WORD key",
        [(txt.match(/"SkiResort\.Hub\.GUESTS_WORD\[/g) || []).length, (txt.match(/"SkiResort\.Hub\.BUYERS_WORD\[/g) || []).length, /Demand: \{WORD\}/.test(txt), txt.includes("DEMAND_WORD[")],
        [5, 5, false, false]);
      eq("T284.12 the month strip legend (on sale / price rise / winter / now)",
        ["moneyLegendSale", "moneyLegendRise", "moneyLegendWinter", "moneyLegendNow"].map((k) => mv.includes(`HUB_LOC.${k}`)), [true, true, true, true]);
    }
  }

  // T-map (1.1 T6, contract 70): the trail map's pure rules (trailMapRules.ts) and the lift rows' clock.
  {
    // 1.1 T355c critique v1 M5: the park badge half way along the trail (not the middle vertex) and the room it keeps free of names
    eq("T-park.1 parkBadgeAt: the mid arc; none without a park or a spine", [TM.parkBadgeAt(2, [0, 0, 10, 0, 100, 0]), TM.parkBadgeAt(0, [0, 0, 10, 0]),
      TM.parkBadgeAt(1, [5, 5])], [[50, 0], null, null]);
    const pr = TM.parkBadgeRect([100, 200]);
    eq("T-park.2 parkBadgeRect covers the oval and its keyline", [pr.x <= 100 - TM.PARK_BADGE_RX - 2, pr.x + pr.w >= 100 + TM.PARK_BADGE_RX + 2,
      pr.y <= 200 - TM.PARK_BADGE_RY - 2, pr.y + pr.h >= 200 + TM.PARK_BADGE_RY + 2], [true, true, true, true]);
    const pkl = TM.placeLabels([{ x: 100, y: 200, chars: 12, prio: 1, alt: [[100, 260]], mark: true }], [pr], 1, []);
    const lu = TM.labelLineU(1), lw = TM.labelWidthU(12, true, 1);
    const hit = pkl.length === 1 && pkl[0].x < pr.x + pr.w && pr.x < pkl[0].x + lw && pkl[0].y < pr.y + pr.h && pr.y < pkl[0].y + lu;
    eq("T-park.3 placeLabels keeps a name anchored on the badge off it (the 2026-12-06 crop case)", [pkl.length, hit], [1, false]);
    const tmSrc = fs.readFileSync(path.join(srcDir, "hub", "TrailMap.tsx"), "utf8");
    // batch 7: T352f moved the Plan's candidates and reserved boxes into trailMapRules planLabels; the park badge reservation moved with them
    const tmRules = fs.readFileSync(path.join(srcDir, "hub", "trailMapRules.ts"), "utf8");
    const planSrc = tmRules.slice(tmRules.indexOf("export function planLabels("), tmRules.indexOf("export function planDropped("));
    eq("T-park.4 planLabels (the Plan's placement, called by TrailMap) reserves every park badge's rect for placeLabels",
      [planSrc.includes("reserved.push(parkBadgeRect(at))"), tmSrc.includes("planLabels({ trails: trailsS,")], [true, true]);
    // the park legend item cost the full Ash Flat map a row at text scale 1.5 (an empty band under the picture): the text-only items pair up in
    // their group (Lodges + Lit trails, the two car-space counts); the first of a group still starts its own row (r14)
    const grp = TM.legendRows([4, 9, 13], 1.5, undefined, TM.MAP_COL_INNER_REM, [false, true, false]);
    eq("T-park.5 legendRows: Lodges and Lit trails share a row after a swatch item; each group's first starts a row",
      [grp, tmSrc.includes("br: si === 0"), tmSrc.includes(", lotSpaces <= 0);"), /chars: textChars\(/.test(tmSrc)], [[1, 2], true, true, true]);
    // fix check: a name disc never joins the last text row (by width alone "35 on the street  (4) Steep Gullies" fit one row at 1.0 stacked).
    // batch 7: T352f moved the number key out of the legend into the count-line block (mapMore), so a disc can no longer join a legend text
    // row; the legendRows rule for a break item stays (pure check), and the source checks pin the move.
    const dsc = TM.legendRows([24, 24, 13, 9], 1, [0, 0, 40, 40], undefined, [true, false, true, false]);
    eq("T-park.6 legendRows: a break item starts its own row after the car counts; TrailMap lists the number discs in the count-line block, not the legend",
      [dsc, !/discs\.forEach\(/.test(tmSrc) && tmSrc.includes("discRows.map((d) => (") && tmSrc.includes("styles.mapMoreDisc"),
        /br\?: boolean\): void => \{\s*out\.push\(\{ key, chars: word\.length, extra, br,/.test(tmSrc)],
      [[2, 2], true, true]);
    // T-num (T355a, contract 87): the trail label with its saved number, and the map as the Plan and the panorama label it
    eq("T-num.1 trailLabel: number before the name; none, zero or no name gives the name alone",
      [TM.trailLabel(12, "Falcon Plunge"), TM.trailLabel(0, "Falcon Plunge"), TM.trailLabel(-3, "Falcon Plunge"), TM.trailLabel(7, ""), TM.trailLabel(undefined, "Ridge")],
      ["12 Falcon Plunge", "Falcon Plunge", "Falcon Plunge", "", "Ridge"]);
    {
      const raw = { numbersOn: true, trails: [{ name: "Falcon Plunge", number: 12 }, { name: "Cat Track", number: 0 }], lifts: [{ name: "Quad" }] };
      const on = TM.numberedMap(raw), off = TM.numberedMap(Object.assign({}, raw, { numbersOn: false }));
      eq("T-num.2 numberedMap: on labels numbered trails only (never a lift); the saved number stays",
        [on.trails.map((t) => t.name), on.trails.map((t) => t.number), on.lifts.map((l) => l.name)],
        [["12 Falcon Plunge", "Cat Track"], [12, 0], ["Quad"]]);
      eq("T-num.3 numberedMap: the same object while the switch is off or nothing is numbered",
        [off === undefined, TM.numberedMap(Object.assign({}, raw, { trails: [{ name: "A", number: 0 }] })).trails[0].name], [false, "A"]);
      // lead fix 1: a trail named by the fallback "Trail N" (defaultName) holds its number: no prefix
      const fb = { numbersOn: true, trails: [{ entity: { index: 202, version: 1 }, name: "Trail 2", number: 2, defaultName: true },
        { entity: { index: 201, version: 1 }, name: "Falcon Plunge", number: 1, defaultName: false }] };
      const fbOn = TM.numberedMap(fb);
      eq("T-num.5 numberedMap: a fallback Trail N name keeps its name alone, a pool name takes the prefix",
        [fbOn.trails.map((t) => t.name)], [["Trail 2", "1 Falcon Plunge"]]);
      eq("T-num.4 numberedMap off keeps the plain names", off.trails.map((t) => t.name), ["Falcon Plunge", "Cat Track"]);
    }
    // T-map.1: every MAP_COLOR literal equals the hub.module.scss token it mirrors (an SVG attribute takes no CSS variable).
    const scss = fs.readFileSync(path.join(srcDir, "hub", "hub.module.scss"), "utf8");
    const tokenValue = (name) => { const m = scss.match(new RegExp(name.replace(/[-]/g, "\\-") + ":\\s*([^;]+);")); return m ? m[1].trim() : null; };
    const keys = Object.keys(TM.MAP_COLOR);
    eq("T-map.1 MAP_COLOR mirrors its tokens", keys.map((k) => tokenValue(TM.MAP_COLOR_TOKEN[k]) === TM.MAP_COLOR[k]), keys.map(() => true));
    eq("T-map.1b every color has a token", keys.every((k) => typeof TM.MAP_COLOR_TOKEN[k] === "string"), true);
    // T-map.2: colors by grading. North American: green / blue / black (double black too). European: the class (crux splits Green).
    eq("T-map.2 NA colors", [0, 1, 2, 3, 4, -1, -2].map((b) => TM.mapColorKey(b, 0, 10)), ["flat", "green", "blue", "black", "black", "flat", "flat"]);
    eq("T-map.2b EU colors", [[1, 10], [1, 20], [2, 30], [3, 45], [4, 60]].map(([b, g]) => TM.mapColorKey(b, 1, g)),
      [U.euClassOf(1, 10), U.euClassOf(1, 20), U.euClassOf(2, 30), U.euClassOf(3, 45), U.euClassOf(4, 60)]
        .map((c) => ({ 1: "green", 2: "blue", 3: "red", 4: "black", 5: "route" })[c] || "flat"));
    // T-map.3 (contract 73, wave 4 R1): the terrain is one base-36 code per cell, tone x 3 + band. The decode constants equal C#
    // TrailMapRules (read from the source, so the two cannot drift); runs merge equal codes per row and down, the skip code (the
    // background, shadeBase = the most common) is left out; fills run from the shadow hue to the band's snow tint.
    const mapRulesCs = fs.readFileSync(path.join(csDir, "Systems", "TrailMapRules.cs"), "utf8");
    const csConst = (name) => { const m = mapRulesCs.match(new RegExp("\\b" + name + "\\s*=\\s*([0-9.]+)f?[,;]")); return m ? Number(m[1]) : null; };
    eq("T-map.3 decode constants equal C# TrailMapRules", [TM.SHADE_TONES, TM.SHADE_BANDS, TM.SHADE_FLAT_TONE, TM.TONE_FLAT],
      [csConst("ShadeTones"), csConst("ShadeBands"), csConst("ShadeFlatTone"), csConst("ToneFlat")]);
    eq("T-map.3a codes: digits then letters, anything else -1", ["0", "9", "a", "z", "A", "#"].map((ch) => TM.shadeCode(ch.charCodeAt(0))), [0, 9, 10, 35, -1, -1]);
    eq("T-map.3b shade runs (skip r = flat valley, code 27)", TM.shadeRuns("rrs" + "ttt" + "rrr", 3, 27), [{ r: 0, h: 1, c0: 2, c1: 3, d: 28 }, { r: 1, h: 1, c0: 0, c1: 3, d: 29 }]);
    eq("T-map.3c short shade, no skip", [TM.shadeRuns("rr", 4), TM.shadeRuns("ab" + "ab", 2).length], [[], 2]);
    eq("T-map.3d background = the most common code (lowest on a tie), -1 short", [TM.shadeBase("rrs" + "ttt" + "rrr", 3), TM.shadeBase("ab" + "ba", 2), TM.shadeBase("r", 3)], [27, 10, -1]);
    eq("T-map.3e rects merge down only on equal columns and code", TM.shadeRuns("rssr" + "rssr" + "rsss" + "rrrr", 4, 27),
      [{ r: 0, h: 2, c0: 1, c1: 3, d: 28 }, { r: 2, h: 1, c0: 1, c1: 4, d: 28 }]);
    // fills: flat valley (step 9, band 0) = shadow x 0.14 + valley x 0.86; the top step clamps to the snow tint; step 0 sits on the T337
    // shadow floor (slate rgb(107, 120, 141); T328 drew the near-bare shadow hue rgb(69, 85, 110), the game slot's navy face)
    eq("T-map.3f fills: shadow hue to the band's snow tint", [TM.shadeFill(27), TM.shadeFill(35), TM.shadeFill(33), TM.shadeFill(0), TM.shadeFill(29)],
      ["rgba(215, 221, 230, 1)", "rgba(252, 253, 255, 1)", "rgba(240, 244, 250, 1)", "rgba(107, 120, 141, 1)", "rgba(225, 229, 234, 1)"]);
    // T-map.3m (T337): the shadow floor equals C# ShadowCurve: the constants from the source, the floor at 0, continuous with slope 1 at
    // the knee, rising, unchanged from the knee up (flat ground, lit faces)
    const knee = TM.TONE_KNEE, slopeAtKnee = (TM.shadeTone(knee) - TM.shadeTone(knee - 1e-4)) / 1e-4;
    eq("T-map.3m shadow floor: C# constants, floor at 0, slope 1 at the knee, rising, unchanged above",
      [TM.TONE_FLOOR === csConst("ToneFloor"), knee === csConst("ToneKnee"), TM.shadeTone(0) === TM.TONE_FLOOR, TM.shadeTone(-2) === TM.TONE_FLOOR,
        Math.abs(TM.shadeTone(knee) - knee) < 1e-9, Math.abs(slopeAtKnee - 1) < 0.01,
        Array.from({ length: 100 }, (_, i) => TM.shadeTone((i + 1) / 100) > TM.shadeTone(i / 100)).every(Boolean),
        TM.shadeTone(0.7) === 0.7, TM.shadeTone(TM.TONE_FLAT) === TM.TONE_FLAT, /ShadowCurve\(ReliefOfGradient\(/.test(mapRulesCs)],
      [true, true, true, true, true, true, true, true, true, true]);
    eq("T-map.3g a darker step is darker in every band", [0, 1, 2].every((band) => {
      const sum = (code) => TM.shadeFill(code).match(/\d+/g).slice(0, 3).reduce((x, y) => x + Number(y), 0);
      for (let step = 1; step < TM.SHADE_TONES; step++) if (!(sum(step * 3 + band) >= sum((step - 1) * 3 + band))) return false;
      return sum(TM.SHADE_FLAT_TONE * 3 + band) > sum((TM.SHADE_FLAT_TONE - 2) * 3 + band);
    }), true);
    // T-map.3i..3l (contract 74, T328): the relief texture (C# TrailMapRules.ReliefColor) paints with the cells' own colors, read from the
    // C# source; the middle tint is derived (valley-to-summit at 0.5 ^ 0.8), so the valley is the one tuned value; the flat valley is
    // paper-like now (WAVE4 open call 6: rgb(186, 195, 208) read darker than the paper strip); the image shows unless its URL failed.
    const csRgb = (p) => [csConst(p + "R"), csConst(p + "G"), csConst(p + "B")];
    eq("T-map.3i the relief texture's colors equal the cells' (C# ShadowR.. / ValleyR.. / MiddleR.. / SummitR..)",
      [csRgb("Shadow"), csRgb("Valley"), csRgb("Middle"), csRgb("Summit")], [[...TM.SHADE_SHADOW], ...TM.SHADE_SNOW.map((c) => [...c])]);
    eq("T-map.3j the middle tint is the valley-to-summit mix at 0.5 ^ 0.8",
      TM.SHADE_SNOW[1], [0, 1, 2].map((k) => Math.round(TM.SHADE_SNOW[0][k] + (TM.SHADE_SNOW[2][k] - TM.SHADE_SNOW[0][k]) * Math.pow(0.5, 0.8))));
    const paperLuma = (c) => 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];
    const flatValley = TM.shadeFill(TM.SHADE_FLAT_TONE * TM.SHADE_BANDS).match(/\d+/g).slice(0, 3).map(Number);
    eq("T-map.3k flat valley ground is paper-like (luma >= 210, wave 4: 194) and still a shade darker than the paper strip",
      [paperLuma(flatValley) >= 210, paperLuma(flatValley) < paperLuma([232, 237, 242])], [true, true]);
    eq("T-map.3l the relief shows when C# sends a URL the UI has not seen fail; the cells otherwise",
      [TM.reliefShown("live://skiresort/SkiResortRelief", ""), TM.reliefShown("live://skiresort/SkiResortRelief", "live://skiresort/SkiResortRelief"),
        TM.reliefShown("", ""), TM.reliefShown(undefined, ""), TM.RELIEF_LOAD_MS >= 1000], [true, false, false, false, true]);
    eq("T-map.3h spot text spots: right, left, above, below the point, then above right and above left (T337)", TM.spotSpots(500, 500, 100, 30, 10),
      [[560, 500], [440, 500], [500, 475], [500, 525], [560, 475], [440, 475]]);
    // T353a (calls 1 and 10): the summit and the secondary peaks sit above their point, the base below, all before any name
    eq("T-map.3h2 the above fan: straight above, a quarter and a half box width to either side, one ring higher, then the old order (T353a)",
      [TM.spotSpots(500, 500, 100, 30, 10, "above").slice(0, 5), TM.spotSpots(500, 500, 100, 30, 10, "above")[5][1], TM.spotSpots(500, 500, 100, 30, 10, "above").length],
      [[[500, 475], [475, 475], [525, 475], [450, 475], [550, 475]], 440, 16]);
    eq("T-map.3h3 the below fan mirrors it; the default is the old order; the fan spots fit the near-spot cap of a spot label",
      [TM.spotSpots(500, 500, 100, 30, 10, "below").slice(0, 3), TM.spotSpots(500, 500, 100, 30, 10, "right")[0], TM.SPOT_FAN_SPOTS >= 10, TM.SPOT_FIRST_PRIO > TM.labelPriority("lift", 1e6)],
      [[[500, 525], [475, 525], [525, 525]], [560, 500], true, true]);
    {
      const cs = [{ x: 500, y: 500, chars: 8, prio: TM.SPOT_FIRST_PRIO, alt: TM.spotSpots(500, 500, TM.labelWidthU(8, false, 1), TM.labelLineU(1), 14, "above").slice(1), mark: false, max: TM.SPOT_FAN_SPOTS },
        { x: 500, y: 470, chars: 8, prio: 5000, alt: [], mark: false }];
      cs[0].x = TM.spotSpots(500, 500, TM.labelWidthU(8, false, 1), TM.labelLineU(1), 14, "above")[0][0];
      cs[0].y = TM.spotSpots(500, 500, TM.labelWidthU(8, false, 1), TM.labelLineU(1), 14, "above")[0][1];
      const got = TM.placeLabels(cs, [], 1, []);
      eq("T-map.3h4 Plan: a spot height is placed before a name (prio SPOT_FIRST_PRIO): the summit label takes its spot above the point, the name that wanted it is dropped",
        [got.length, got[0].i, got[0].y + TM.labelLineU(1) / 2 < 500], [1, 0, true]);
    }
    // T-map.3n (contract 75, T337): the image sits at the box the texture holds; none before the first build (plain paper, no cells flash);
    // the layer bits equal C# TrailMapReliefSystem.LayerForest / LayerWater
    const reliefCs = fs.readFileSync(path.join(csDir, "Systems", "TrailMapReliefSystem.cs"), "utf8");
    const layerCs = (n) => { const m = reliefCs.match(new RegExp("\\b" + n + "\\s*=\\s*(\\d+)")); return m ? Number(m[1]) : null; };
    eq("T-map.3n relief rect: same box = the whole map; an old box in place, cut by the map; no box = none",
      [TM.reliefRect(-800, -800, 1600, -800, -800, 1600), TM.reliefRect(0, 0, 1000, 500, 0, 1000), TM.reliefRect(0, 0, 1000, 0, 0, 0), TM.reliefRect(0, 0, 0, 0, 0, 1000)],
      [{ left: 0, top: 0, size: 100 }, { left: 50, top: 0, size: 100 }, null, null]);
    eq("T-map.3o layer bits: bindings TRAIL_MAP_LAYER = C# LayerForest / LayerWater; reliefHas reads them",
      [BIND.TRAIL_MAP_LAYER.Forest, BIND.TRAIL_MAP_LAYER.Water, TM.reliefHas(3, BIND.TRAIL_MAP_LAYER.Forest), TM.reliefHas(1, BIND.TRAIL_MAP_LAYER.Water), TM.reliefHas(0, 1)],
      [layerCs("LayerForest"), layerCs("LayerWater"), true, false, false]);
    // T-map.3p (T337): the legend's forest and water swatches are the colors the relief draws: full forest on flat valley snow
    // (ReliefColor's multiply at ForestAlpha) and deep water, computed here from the C# constants
    const flatC = [0, 1, 2].map((k) => TM.SHADE_SHADOW[k] * (1 - TM.TONE_FLAT) + TM.SHADE_SNOW[0][k] * TM.TONE_FLAT);
    const fa = csConst("ForestAlpha"), forestRgb = csRgb("Forest");
    const forestC = flatC.map((c, k) => Math.round(c * (1 - fa) + c * (forestRgb[k] / 255) * fa));
    eq("T-map.3p forest and water tokens = C# full forest on flat valley snow, C# water",
      [tokenValue("--hubMapForest"), tokenValue("--hubMapWater")],
      [`rgba(${forestC.join(", ")}, 1)`, `rgba(${csRgb("Water").join(", ")}, 1)`]);
    // T-map.4: sub-polylines by permille of length, dashes, label anchors.
    const L = [0, 0, 100, 0, 100, 100];
    eq("T-map.4 sub polyline", TM.subPolyline(L, 250, 750), [50, 0, 100, 0, 100, 50]);
    eq("T-map.4b empty range", [TM.subPolyline(L, 600, 600), TM.subPolyline(L, 700, 300), TM.subPolyline([0, 0], 0, 1000)], [[], [], []]);
    eq("T-map.4c dashes", TM.dashes([0, 0, 100, 0], 20, 10).map((d) => [d[0], d[d.length - 2]]), [[0, 20], [30, 50], [60, 80], [90, 100]]);
    eq("T-map.4d anchors", [TM.labelAnchor(L, false), TM.labelAnchor([0, 0, 10, 0, 10, 10, 0, 10], true)], [[100, 0], [5, 5]]);
    // T-map.5: greedy labels by priority, clamped to the map, overlaps dropped.
    const placed = TM.placeLabels([{ x: 500, y: 500, chars: 10, prio: 1 }, { x: 505, y: 505, chars: 10, prio: 5 }, { x: 0, y: 0, chars: 4, prio: 0 }]);
    eq("T-map.5 labels", placed.map((k) => [k.i, Math.round(k.x), Math.round(k.y)]), [[1, 430, 488], [2, 0, 0]]);
    // T-map.5b..5f (T6b): up to six spots per label, the first free one wins, none free drops it, reserved corners hold, spots clear the line.
    const wide = TM.labelWidthU(10, false);
    const blocker = { x: 500, y: 500, chars: 10, prio: 9 };
    const free = TM.placeLabels([blocker, { x: 505, y: 505, chars: 10, prio: 1, alt: [[500, 400], [500, 600]] }]);
    eq("T-map.5b the next spot is tried when the anchor is taken", free.map((k) => [k.i, Math.round(k.x + wide / 2), Math.round(k.y + TM.LABEL_LINE_U / 2)]),
      [[0, 500, 500], [1, 500, 400]]);
    const dropped = TM.placeLabels([blocker, { x: 505, y: 505, chars: 10, prio: 1, alt: [[502, 500], [498, 503]] }]);
    eq("T-map.5c a label with no free spot is dropped", dropped.map((k) => k.i), [0]);
    const six = TM.placeLabels([blocker, { x: 505, y: 505, chars: 10, prio: 1, alt: [[501, 500], [502, 500], [503, 500], [504, 500], [505, 500], [500, 300]] }]);
    eq("T-map.5d only six spots count (the seventh is never tried)", six.map((k) => k.i), [0]);
    const held = TM.placeLabels([{ x: 20, y: 980, chars: 4, prio: 1 }], [{ x: 0, y: 925, w: 120, h: 75 }]);
    eq("T-map.5e a reserved corner holds", held, []);
    const spots = TM.labelSpots([0, 500, 1000, 500], [0.5, 0.35, 0.65], wide);
    eq("T-map.5f six spots on a horizontal line, above first, each box clear of the line",
      [spots.length, spots[0][1] < 500, spots[1][1] > 500, spots.every(([, y]) => Math.abs(y - 500) >= TM.LABEL_LINE_U / 2)], [6, true, true, true]);
    const vspots = TM.labelSpots([500, 0, 500, 1000], [0.5], wide);
    eq("T-map.5g on a vertical line the spots move sideways by half the chip width", vspots.map(([x]) => Math.round(Math.abs(x - 500) - wide / 2)), [4, 4]);
    eq("T-map.5h loop spots: up to six, the middle first", [TM.loopLabelSpots(500, 500, wide).length, TM.loopLabelSpots(500, 500, wide)[0]], [6, [500, 500]]);
    eq("T-map.5i chip width: the mark adds a fixed width", [TM.labelWidthU(5, false), TM.labelWidthU(5, true) - TM.labelWidthU(5, false)], [5 * 13.5 + 16, 40]);
    eq("T-map.5k chips grow with the text scale (text and mark, not the border)", [TM.labelWidthU(5, true, 1.25), TM.labelLineU(1), TM.labelLineU(1.25)],
      [5 * 13.5 * 1.25 + 16 + 40 * 1.25, 34, 30 * 1.25 + 4]);
    const near = [{ x: 500, y: 500, chars: 8, prio: 9 }, { x: 500, y: 500 + 36, chars: 8, prio: 1 }];
    eq("T-map.5l a tighter fit at a larger text scale drops the label that fit at 1", [TM.placeLabels(near, [], 1).length, TM.placeLabels(near, [], 1.25).length], [2, 1]);
    // T-map.5m..5r (T337): leader spots, rank, line avoidance
    const lead = TM.labelLeadSpots([0, 500, 1000, 500], [0.5], wide);
    eq("T-map.5m leader spots: farther out than the near spots, above first, pinned to the line",
      [lead.length, lead[0][1] < spots[0][1], lead[1][1] > spots[1][1], lead[0].slice(2), TM.labelLeadSpots([5, 5], [0.5], wide)], [2, true, true, [500, 500], []]);
    const ledBlock = { x: 500, y: 500, chars: 10, prio: 9 };
    const led = TM.placeLabels([ledBlock, { x: 505, y: 505, chars: 10, prio: 1, alt: [[500, 505]], lead: [[820, 505, 640, 505]] }]);
    eq("T-map.5n a name whose near spots are taken goes to a leader spot and carries its pin", led.map((k) => [k.i, k.pin ?? null]), [[0, null], [1, [640, 505]]]);
    const ledBlocked = TM.placeLabels([ledBlock, { x: 500, y: 445, chars: 2, prio: 5 }, { x: 505, y: 505, chars: 10, prio: 1, lead: [[500, 380, 500, 505]] }]);
    eq("T-map.5o a leader across a placed name is not taken", ledBlocked.map((k) => k.i), [0, 1]);
    eq("T-map.5p rank: lifts first, then trails by length (closed counts half), spot heights last",
      [TM.labelPriority("lift", 10) > TM.labelPriority("trail", 5000), TM.labelPriority("trail", 400) > TM.labelPriority("trail", 300),
        TM.labelPriority("trail", 400, true), TM.labelPriority("spot", 999), TM.polyLength([0, 0, 30, 40]), TM.polyLength([0, 0, 10, 0, 10, 10], true)],
      [true, true, 200, -1, 50, 34.14213562373095]);
    eq("T-map.5q segment vs rect", [TM.segmentHitsRect(0, 0, 100, 100, { x: 40, y: 40, w: 10, h: 10 }), TM.segmentHitsRect(0, 0, 100, 0, { x: 40, y: 10, w: 10, h: 10 }),
      TM.segmentHitsRect(45, 45, 46, 46, { x: 40, y: 40, w: 10, h: 10 }), TM.segmentHitsRect(0, 100, 30, 100, { x: 40, y: 90, w: 10, h: 20 })], [true, false, true, false]);
    // a name over a crossing line moves to its free clean spot; one with no clean spot keeps its place (never dropped for it)
    const cross = [[0, 500, 1000, 500], [500, 0, 500, 1000]];
    const avoid = TM.placeLabels([{ x: 500, y: 520, chars: 6, prio: 1, alt: [[700, 540]], line: 0 }], [], 1, cross);
    const stuck = TM.placeLabels([{ x: 500, y: 520, chars: 6, prio: 1, line: 0 }], [], 1, cross);
    const lw6 = TM.labelWidthU(6, false);
    eq("T-map.5r a name moves off a crossing line when a clean spot is free; with none it stays",
      [avoid.map((k) => Math.round(k.x + lw6 / 2)), stuck.map((k) => Math.round(k.x + lw6 / 2))], [[700], [500]]);
    // T-map.5j: the scale bar is the longest round length that fits (metric and imperial)
    const sb = TM.scaleBar(1600, false, 280), sbi = TM.scaleBar(1600, true, 280);
    eq("T-map.5j scale bar", [sb.m, Math.round(sb.u), Math.round(sbi.m), TM.scaleBar(0, false, 280)], [200, 125, 402, null]);
    // T-map.6: widths, spines, the clock.
    eq("T-map.6 stroke width, capped at 28 units", [TM.strokeWidthU(40, 1600, 5), TM.strokeWidthU(2, 1600, 5), TM.strokeWidthU(500, 1000, 5), TM.strokeWidthU(10, 0, 5)], [25, 5, 28, 5]);
    eq("T-map.6f dash pattern grows with the stroke so a gap never closes", [TM.dashPattern(5), TM.dashPattern(20), TM.dashPattern(28)],
      [{ dash: 16, gap: 10 }, { dash: 30, gap: 20 }, { dash: 42, gap: 28 }]);
    eq("T-map.6g a closed trail is hollow: paper core 4 units narrower (8 on a stroke from 16), never thinner than a 4 unit core", [TM.hollowWidths(5), TM.hollowWidths(20)],
      [{ outer: 8, inner: 4 }, { outer: 20, inner: 12 }]);
    eq("T-map.6b spines", [1, 2, 3, 4, 0].map((k) => TM.isSpine(k, false)).concat([TM.isSpine(1, true)]), [true, true, true, false, false, false]);
    eq("T-map.6c clock 24 h", [0, 963, 1150, 1439].map((m) => TM.clockText(m, false)), ["00:00", "16:03", "19:10", "23:59"]);
    eq("T-map.6d clock 12 h", [0, 59, 720, 963].map((m) => TM.clockText(m, true)), ["12:00 AM", "12:59 AM", "12:00 PM", "4:03 PM"]);
    eq("T-map.6e no clock", [TM.clockText(-1, false), TM.clockText(NaN, true)], [null, null]);
    eq("T-map.7 map units match C# TrailMapRules.MapUnits", BIND.TRAIL_MAP_UNITS, 1000);
    // T-map.8 (T6b): the typewriter lesson. Gameface has no italic face in the game's font family, so an italic label falls back to a
    // monospace face and breaks the width estimate. No font-style anywhere in the hub CSS (DESIGN-SYSTEM section 2: uppercase and bold only).
    const scssClean = scss.replace(/\/\/[^\n]*/g, "").replace(/\/\*[\s\S]*?\*\//g, "");
    eq("T-map.8 no font-style in the hub CSS", (scssClean.match(/font-style\s*:/g) || []).length, 0);
    // T-map.9: the map blocks (.map*) never use flex-wrap: wrap (DESIGN-SYSTEM section 2: Gameface layouts never wrap); the legend is two fixed rows.
    const mapBlocks = [...scssClean.matchAll(/(?:^|\n)(\.map[A-Za-z]*(?::[a-z]+)?)\s*\{([^}]*)\}/g)];
    eq("T-map.9 the map blocks exist", mapBlocks.length > 20, true);
    eq("T-map.9b no flex-wrap: wrap in a .map* block", mapBlocks.filter((m) => /flex-wrap\s*:\s*wrap\b/.test(m[2])).map((m) => m[1]), []);
    // T-map.10: the map opens at the left screen edge, clear of the fly-to target (the hub is at the right edge).
    const tm = fs.readFileSync(path.join(srcDir, "hub", "TrailMap.tsx"), "utf8") + fs.readFileSync(path.join(srcDir, "hub", "TrailMapAreas.tsx"), "utf8");
    // r11 map-fit (slot 5): the panel starts right of the top-left button row: x = 150 rem over the free width (screen width less the panel's)
    eq("T-map.10 initial position: x is MAP_PANEL_LEFT_REM over the free width, so the left edge is 150 rem on every screen, stacked and wide; no room = 0",
      [TM.MAP_PANEL_LEFT_REM, [[1920, 548], [1920, 960], [2560, 548], [3840, 548], [3840, 960]].map(([w, p]) => Math.round(TM.mapInitialX(w, p) * (w - p) / 2) * 2 === 150 || Math.abs(TM.mapInitialX(w, p) * (w - p) - 150) < 1.5), TM.mapInitialX(500, 548),
        tm.includes("initialPosition={trailMapInitialPosition(screenWidthRem(), sbs ? MAP_PANEL_SBS_REM : MAP_PANEL_REM, viewRem, panelH)}"), TM.MAP_PANEL_REM, TM.MAP_PANEL_SBS_REM],
      [150, [true, true, true, true, true], 0, true, 548, 960]);
    // r12 (test slot 7 FAIL 3): the panel's top clears the game's top-left buttons for any height up to the cap; the game keeps the mount's position,
    // so the panel remounts (key) when its layout mode changes; the harness's Panel keeps the mount's position too
    const lc = fs.readFileSync(path.join(__dirname, "..", "harness", "layout-check.js"), "utf8"), mock = fs.readFileSync(path.join(__dirname, "..", "harness", "cs2-mock.js"), "utf8");
    const tops = [[1080, 700], [1080, 960], [1080, 300], [720, 600], [1440, 1200]].map(([v, hgt]) => {
      const y = TM.mapInitialY(v, hgt), free = Math.max(TM.MAP_PANEL_MARGIN_REM, v - hgt);
      return y * free >= TM.MAP_TOP_CLEAR_REM - 0.01 || y >= 0.5;
    });
    eq("T-map.10c the panel's top clears the top-left buttons (MAP_TOP_CLEAR_REM over the free height, at least 0.12, at most 0.5); remount per layout mode; the harness and the layout gate agree",
      [tops, TM.mapInitialY(0, 500), TM.mapInitialY(1080, 300), TM.MAP_TOP_CLEAR_REM > TM.MAP_TOP_BUTTONS_REM, tm.includes("key={panelKey}"),
        new RegExp("const TOP_BUTTONS_REM = " + TM.MAP_TOP_BUTTONS_REM + ";").test(lc), mock.includes("React.useState(props.initialPosition)")],
      [[true, true, true, true, true], TM.MAP_PANEL_TOP, TM.MAP_PANEL_TOP, true, true, true, true]);
    eq("T-map.10b the panel widths in the rules are the scss widths (.mapPanel / .mapPanelWide)",
      [/\.mapPanel \{\s*width: 548rem;/.test(scssClean), /\.mapPanelWide \{\s*width: 960rem;/.test(scssClean)], [true, true]);
    eq("T-map.11 the legend draws one row per entry of legendRows (r9 slot3-map: no fixed four rows, no empty row; T337 forest and water and P3a services are items)", [(tm.match(/className={styles.mapLegendRow}/g) || []).length, tm.includes("rows.map((n, r) =>"), tm.includes('add("fo"') && tm.includes('add("wa"') && tm.includes("services.forEach((c, si) =>")], [1, true, true]);
    // T-map.12 (P3a, T348): the map panel's buttons use the hub's flat classes through theme= (no vanilla variant, no vanilla selected
    // look), and the view chips are the hub's chips with its one chosen look (pickerChipOn, as the pickers elsewhere in the hub).
    {
      const tags = [];
      for (let i = tm.indexOf("<Button"); i >= 0; i = tm.indexOf("<Button", i + 1)) {
        let j = i + 7, depth = 0;
        for (; j < tm.length; j++) { const c = tm[j]; if (c === "{") depth++; else if (c === "}") depth--; else if (c === ">" && depth === 0 && tm[j - 1] !== "=") break; }
        tags.push(tm.slice(i, j));
      }
      const hubCls = (t) => [...t.matchAll(/styles\.(\w+)/g)].every((m) => new RegExp("(?:^|[\\s,}])\\." + m[1] + "\\b").test(scssClean));
      eq("T-map.12 every map panel Button: theme= with hub classes only, no variant= or selected=",
        [tags.length >= 4, tags.filter((t) => !/theme=\{\{\s*button:/.test(t) || /\b(variant|selected)=/.test(t) || !hubCls(t)).length], [true, 0]);
      const chips = tags.filter((t) => /styles\.mapViewChip\b/.test(t));
      eq("T-map.12b the view chips: pickerChip, chosen = pickerChipOn, no own plate",
        [chips.length, chips.every((t) => /styles\.pickerChip\b/.test(t) && /styles\.pickerChipOn\b/.test(t)), /mapViewToggle|hubMapTogglePlate/.test(scssClean + tm)],
        [1, true, false]);
    }
    // T-map.13 (P3a, T347): the paper frame (mapFrame): shares only for the ratings present, in rating order; the stats cells in their
    // fixed order; unknown values a dash (-1); services only when there.
    {
      const fr = TM.mapFrame({ summitM: 2310.4, baseM: 1650, verticalM: 660.4, longestM: 2400, trails: 9, lifts: 3, capacity: 4200, snowPct: 40,
        lodges: 2, lit: 0, counts: [0, 3, 4, 2, 0], eu: false });
      eq("T-map.13 frame: shares, cells, services", [fr.shares.map((x) => [x.seg, x.n]), fr.cells.map((r) => r.map((c) => c.id)),
        fr.cells[0][0].value, fr.services.map((c) => c.id)],
        [[["segGreen", 3], ["segBlue", 4], ["segBlack", 2]], [["summit", "base", "vertical", "longest"], ["trails", "lifts", "capacity", "snowmaking"]],
          2310.4, ["lodges"]]);
      const none = TM.mapFrame({ summitM: -1, baseM: NaN, verticalM: -1, longestM: -1, trails: 0, lifts: 0, capacity: -1, snowPct: -1,
        lodges: 0, lit: 0, counts: [0, 0, 0, 0, 0, 1], eu: true });
      eq("T-map.13b frame of an empty area: dashes, no services; European classes use their own segments",
        [none.cells[0].map((c) => c.value), none.services.length, none.shares.map((x) => x.seg)], [[-1, -1, -1, -1], 0, ["segRoute"]]);
      const prop = (block, name) => {
        const m = scssClean.match(new RegExp("\\n\\." + block + "\\s*\\{([^}]*)\\}"));
        const v = m && m[1].match(new RegExp("(?<![-\\w])" + name + ":\\s*([^;]+);"));
        return v ? v[1].trim() : null;
      };
      eq("T-map.13c the frame's stats lines are fixed (3em, no wrap) and the labels dim by color, never by opacity",
        [prop("mapStatRow", "height"), prop("mapStatRow", "flex-wrap"), prop("mapStatLabel", "opacity"), prop("mapStatLabel", "color")],
        ["3em", "nowrap", null, "var(--hubMapLabelDim)"]);
    }
    // T-map.17 (r17, test slot 11: on the Plan at text scale 1.5 discs 2 and 4 drew over each other, disc 6 under a name): seven parallel
    // trails 20 units apart (the harness "parallel trails" scenario). No two discs meet at text scale 1, 1.25 or 1.5; a ringed disc paints
    // after every name (paintOrder), and TrailMap paints in that order.
    {
      const E7 = (i) => ({ index: i, version: 1 });
      const names7 = ["Lone Pine", "Cliffhanger", "Ptarmigan", "Snow Squall", "Snowdrift", "Acorn", "Chimney Sweep Run Through the Old Larches"];
      const trails7 = names7.map((name, i) => ({ entity: E7(720 + i), name, band: 2, gradePct: 20, kind: 1, trailKind: 1, number: i + 1, defaultName: false,
        openState: 2, loop: false, widthM: 30, pts: [500 + i * 20, 450 + (i % 2) * 15, 500 + i * 20, 570], thin: [], icy: [] }));
      const lifts7 = [{ entity: E7(740), top: E7(741), name: "Lift 5", x0: 480, y0: 600, x1: 480, y1: 430, status: 0 }];
      const meets7 = [], rings7 = [];
      for (const ts of [1, 1.25, 1.5]) {
        const sc = TM.xsFontRem(ts) / 12, lineU = TM.labelLineU(sc);
        const got = TM.planLabels({ trails: trails7, lifts: lifts7, spots: [{ x: 480, y: 410, m: 1900, kind: 0 }], numbersOn: true, scale: sc, barU: null });
        const ds = got.filter((k) => k.disc);
        for (let a = 0; a < ds.length; a++) for (let b = a + 1; b < ds.length; b++) {
          const A = ds[a], B = ds[b];
          if (A.x < B.x + B.w && B.x < A.x + A.w && A.y < B.y + lineU && B.y < A.y + lineU) meets7.push(`${ts}: ${A.i + 1}/${B.i + 1}`);
        }
        const po = TM.paintOrder(got), firstHalo = po.findIndex((k) => k.halo);
        rings7.push(firstHalo < 0 || po.slice(firstHalo).every((k) => k.halo));
      }
      eq("T-map.17 seven parallel trails 20 units apart: no two Plan discs meet at text scale 1, 1.25, 1.5; ringed discs paint last; TrailMap paints in paintOrder",
        [meets7, rings7, fs.readFileSync(path.join(srcDir, "hub", "TrailMap.tsx"), "utf8").includes("paintOrder(labels).map((k) =>")], [[], [true, true, true], true]);
    }
    // T-r14 (r14/map-fixes3, test slot 8 FAIL 3): at text scale 1.5 a numbered trail whose "N Name" label finds no spot keeps its number in a
    // disc ON its line (the legend lists "N Name"); trails rank above cat tracks for label room; the disc never takes a name's room.
    {
      const fs15 = 24.9 / 12;   // the chip scale at text scale 1.5 (xsFontRem: 24.9 rem, TrailMap.tsx fs)
      const trailC = (i, name, pts, prio) => {
        const [x, y] = TM.labelAnchor(pts, false);
        const w = TM.labelWidthU(name.length, true, fs15), lineU = TM.labelLineU(fs15);
        return { x, y, chars: name.length, prio, alt: TM.labelSpots(pts, [0.5, 0.35, 0.65], w, lineU), lead: TM.labelLeadSpots(pts, [0.5, 0.3, 0.7], w, lineU),
          mark: true, line: i, disc: { chars: String(i + 1).length, spots: TM.discSpots(pts) } };
      };
      // nine numbered trails in a column band (every label is about 600 units wide at 1.5: nothing else fits beside the first)
      const ns = ["Lower Chickadee", "First Time", "Sawmill", "Lower Highland Way", "Gully Washer", "Mountain Goat", "Promenade", "Steep Gullies", "Upper Village Way"];
      const spines = ns.map((_, i) => [80 + i * 100, 100, 100 + i * 100, 500, 80 + i * 100, 900]);
      const cs = ns.map((n, i) => trailC(i, `${i + 1} ${n}`, spines[i], TM.labelPriority("trail", TM.polyLength(spines[i]))));
      const got = TM.placeLabels(cs, [], fs15, spines);
      const named = got.filter((k) => !k.disc), discs = got.filter((k) => k.disc);
      eq("T-r14.1 text scale 1.5, nine numbered trails: every one keeps a label or a disc, at least one is a disc, none is lost",
        [got.length, discs.length >= 1, named.length + discs.length], [9, true, 9]);
      const boxes = got.map((k) => ({ x: k.x, y: k.y, w: k.w, h: TM.labelLineU(fs15) }));
      let overlap = 0;
      for (let a = 0; a < boxes.length; a++) for (let b = a + 1; b < boxes.length; b++)
        if (boxes[a].x < boxes[b].x + boxes[b].w && boxes[b].x < boxes[a].x + boxes[a].w && boxes[a].y < boxes[b].y + boxes[b].h && boxes[b].y < boxes[a].y + boxes[a].h) overlap++;
      eq("T-r14.2 no label or disc box overlaps another", overlap, 0);
      eq("T-r14.3 a disc is as wide as discWidthU (a circle for one digit, wider for more)",
        [discs.every((k) => k.w === TM.discWidthU(String(k.i + 1).length, fs15)), TM.discWidthU(1, fs15) === TM.labelLineU(fs15), TM.discWidthU(3, 1) > TM.discWidthU(1, 1)], [true, true, true]);
      // a disc on a lone numbered trail with a name too wide for any spot: the name drops, the disc stays on the line; numbers off (no disc spec) drops it
      const sides = [{ x: 0, y: 0, w: 300, h: 1000 }, { x: 700, y: 0, w: 300, h: 1000 }];   // only a 400 unit lane stays free: no 60 character name fits
      const wide = (disc) => ({ x: 500, y: 500, chars: 60, prio: 1, line: 0, mark: true, disc });
      const lone = TM.placeLabels([wide({ chars: 1, spots: TM.discSpots([500, 100, 500, 900]) })], sides, 1, [[500, 100, 500, 900]]);
      const noNum = TM.placeLabels([wide(undefined)], sides, 1, [[500, 100, 500, 900]]);
      eq("T-r14.4 a name too wide for the map falls back to its disc on the line; with no disc spec it drops",
        [lone.length, lone[0] && lone[0].disc === true, lone[0] && Math.round(lone[0].x + lone[0].w / 2), noNum.length], [1, true, 500, 0]);
      // a disc never takes a name's room: the long names place first, the discs take what is left
      const one = TM.placeLabels([{ x: 500, y: 500, chars: 8, prio: 5, mark: true, line: 0 },
        { x: 500, y: 500, chars: 60, prio: 1, line: 1, mark: true, disc: { chars: 1, spots: [[500, 500]] } }], [], 1, [[500, 100, 500, 900], [300, 500, 700, 500]]);
      // T352f step 5: the disc whose spot is under the placed name moves along its own line to a free point (it never vanishes, no halo)
      eq("T-r14.5 the name that fits is placed first; a disc under it moves along its own line to a free point",
        [one.filter((k) => !k.disc).map((k) => k.i), one.filter((k) => k.disc).length, one.filter((k) => k.disc && !k.halo && k.y === 500 - TM.labelLineU(1) / 2).length], [[0], 1, 1]);
      eq("T-r14.6 cat tracks rank below every trail (a long cat track under a short trail), above spot heights",
        [TM.labelPriority("cat", 900) < TM.labelPriority("trail", 40), TM.labelPriority("cat", 900) < TM.labelPriority("trail", 40, true), TM.labelPriority("cat", 900) > TM.labelPriority("spot", 0), TM.labelPriority("lift", 5) > TM.labelPriority("trail", 900)],
        [true, true, true, true]);
      // source gates: a disc only while Options "Trail numbers" is on; the legend lists them; the Save as picture label clips and shrinks with room on its right
      const mapSrc = fs.readFileSync(path.join(srcDir, "hub", "TrailMap.tsx"), "utf8");
      const rulesSrcMap = fs.readFileSync(path.join(srcDir, "hub", "trailMapRules.ts"), "utf8");   // T352f: the Plan's candidates live in planLabels / planDiscOn
      eq("T-r14.9 the Plan's disc needs the switch (numbersOn), a number and a spine; the count-line block gets the disc rows (T352f: movable under the picture)",
        [/return numbersOn && r\.number >= 1 && !!r\.name && isSpine\(r\.trailKind, r\.loop\);/.test(rulesSrcMap) && /numbersOn: !!map\.numbersOn/.test(mapSrc), /const moreLines = discRows\.length \+/.test(mapSrc) && /\{discRows\.map\(\(d\) =>/.test(mapSrc), /map\.numbersOn\]\);/.test(mapSrc)],
        [true, true, true]);
      const exportCss = scssClean.match(/\n\.mapExportLabel\s*\{([^}]*)\}/);
      eq("T-r14.10 the Save as picture label is its own box: fitText (clips, shrinks) with 4 rem or more of room on its right",
        [/mapExportLabel, styles\.fitText\)\}>\{t\(HUB_LOC\.mapExport\)\}/.test(mapSrc), !!exportCss && Number((exportCss[1].match(/padding-right:\s*([0-9.]+)rem/) || [0, 0])[1]) >= 4], [true, true]);
      // T352f (test slot 9 FAIL 3) and r16 (test slot 10 FAIL 2): the key row's disc swatch was an oval at text scale 1.5 in game twice.
      // T352f gave it a fixed em height and a min-width; Gameface did not honor that min-width (the width followed the digit: 22.4-24.4 x
      // 29.9 px at 1080, 1.5). Now width and height are set inline in rem (discSwatchRem, as the map disc's width): one digit round, more
      // digits a capsule of the same height; border-box, no padding, no min-width. Fails on main: main's block has min-width, no inline size.
      const discCss = scssClean.match(/\n\.mapDiscSwatch\s*\{([^}]*)\}/);
      const dsr = typeof TM.discSwatchRem === "function" ? TM.discSwatchRem : null;
      const dsRound = !!dsr && [1, 1.25, 1.5].every((fs) => { const d = dsr(1, fs); return d.h > 0 && Math.abs(d.w - d.h) < 1e-6 && Math.abs(d.h - (1.2 * TM.xsFontRem(fs) + 2)) < 0.01; });
      const dsCapsule = !!dsr && [1, 1.5].every((fs) => { const a = dsr(2, fs), b = dsr(1, fs); return a.h === b.h && a.w > a.h; });
      eq("T-r15.1 the key row's disc swatch keeps its shape at every text scale: inline rem width = height (one digit), no min-width, border-box, centered",
        [!!discCss, dsRound, dsCapsule,
          !!discCss && !/min-width\s*:/.test(discCss[1]) && !/(?:^|\n)\s*(?:width|height)\s*:/.test(discCss[1]) && /box-sizing:\s*border-box;/.test(discCss[1]) && /\n\s*padding:\s*0(?:rem|em)?;/.test(discCss[1]),
          /className=\{cx\(styles\.mapDiscSwatch, CHIP_CLASS\[d\.color\]\)\} style=\{discSwatchStyle\(String\(d\.number\)\.length, tscale\)\}/.test(mapSrc),
          !!discCss && /align-self:\s*center;/.test(discCss[1]) && /justify-content:\s*center;/.test(discCss[1]) && /align-items:\s*center;/.test(discCss[1]) && /flex-shrink:\s*0;/.test(discCss[1])],
        [true, true, true, true, true, true]);
    }
    // T-num (T352f steps 4 and 5): a numbered trail never vanishes, and the label hierarchy (lift names, each lift's lead trail, the rest).
    // Fails on main: r14 gave a disc only a free spot among its three discSpots shares, so on the harness Ash Flat Plan at text scale 1.5
    // "4 Steep Gullies" (its line between Trail 2 and Lift 2) got neither name nor disc ("1 name not shown", r14 batch 6); main has no
    // planLabels / planDropped / leadTrails / panoLeadTrails and no halo.
    {
      const fn = (f) => typeof TM[f] === "function";
      const mapSrcNum = fs.readFileSync(path.join(srcDir, "hub", "TrailMap.tsx"), "utf8");
      const numWin = {};
      const numCtx = { window: numWin, Math, Object, JSON };
      vm.runInNewContext(fs.readFileSync(path.resolve(__dirname, "..", "harness", "panorama-ashflat.js"), "utf8"), numCtx);
      vm.runInNewContext(fs.readFileSync(path.resolve(__dirname, "..", "harness", "scenarios.js"), "utf8"), numCtx);
      const planSc = numWin.SkiScenarios["Trail map open, Ash Flat (runs, lifts, problems)"];
      // TrailMap.tsx: numberedMap, the smoothed spines, the chip scale xsFontRem(text scale) / 12, the scale bar (SCALE_MAX_U 280)
      const planAt = (textScale) => {
        const map = TM.numberedMap(planSc.trailMap);
        const trailsS = map.trails.map((r) => (TM.isSpine(r.trailKind, r.loop) ? Object.assign({}, r, { pts: TM.smoothLine(r.pts) }) : r));
        const bar = TM.scaleBar(map.sizeM, false, 280);
        const labels = TM.planLabels({ trails: trailsS, lifts: map.lifts, spots: map.spots || [], numbersOn: !!map.numbersOn, scale: TM.xsFontRem(textScale) / 12, barU: bar ? bar.u : null });
        return { map, labels };
      };
      const p10 = fn("planLabels") ? planAt(1) : null, p15 = fn("planLabels") ? planAt(1.5) : null;
      const numbered = (m) => m.trails.map((r, i) => (TM.planDiscOn(r, true) ? i : -1)).filter((i) => i >= 0);
      const steep = p15 ? p15.map.trails.findIndex((r) => r.name === "4 Steep Gullies") : -1;
      eq("T-num.1 harness Ash Flat Plan, numbers on: at text scale 1.5 every numbered trail keeps a name or a disc (\"4 Steep Gullies\" a disc), none counts as not shown; at 1.0 every name shows",
        p15 ? [steep >= 0, numbered(p15.map).every((i) => p15.labels.some((k) => k.i === i)), p15.labels.some((k) => k.i === steep && k.disc === true),
          TM.planDropped(p15.map.trails, p15.map.lifts, p15.labels, true), p10.labels.length, p10.labels.filter((k) => k.disc).length, TM.planDropped(p10.map.trails, p10.map.lifts, p10.labels, true)] : null,
        [true, true, true, 0, 12, 0, 0]);
      // the last resort: no free point along the line (the whole map reserved) -> the disc sits over it with a paper ring (halo) at the line's
      // middle; a free point past the three discSpots shares -> a plain disc there (no halo)
      const lone = (reserved, line) => TM.placeLabels([{ x: 500, y: 500, chars: 60, prio: 1, line: 0, mark: true, disc: { chars: 1, spots: TM.discSpots(line) } }], reserved, 1, [line]);
      const all = lone([{ x: 0, y: 0, w: 1000, h: 1000 }], [100, 500, 900, 500]);
      const right = lone([{ x: 0, y: 0, w: 700, h: 1000 }], [100, 500, 900, 500]);
      eq("T-num.2 Plan: with no free point the disc goes over the rest with a halo at the line's middle; a free point along the line takes a plain disc",
        [all.length, all[0] && all[0].disc === true, all[0] && all[0].halo === true, all[0] && Math.round(all[0].x + all[0].w / 2),
          right.length, right[0] && right[0].disc === true, right[0] && !right[0].halo, right[0] && right[0].x >= 700],
        [1, true, true, 500, 1, true, true, true]);
      // step 4: each lift's lead trail (its top nearest that lift's top; the longest of them) ranks above every other trail, under the lifts
      const T = (name, pts) => ({ name, number: 0, pts, loop: false, trailKind: 1, openState: 0 });
      const trails4 = [T("Long West", [110, 110, 300, 500, 300, 880]), T("Short West", [120, 130, 200, 320]), T("Shorter East", [890, 120, 880, 250])];
      const lifts4 = [{ name: "West Lift", x0: 100, y0: 900, x1: 100, y1: 100 }, { name: "East Lift", x0: 900, y0: 900, x1: 900, y1: 100 }];
      const order4 = fn("planLabels") ? TM.planLabels({ trails: trails4, lifts: lifts4, spots: [], numbersOn: false, scale: 1, barU: null }).map((k) => k.i) : [];
      eq("T-num.4 Plan hierarchy: leadTrails picks each lift's longest trail by top; the lifts, then the lead trails, then the rest",
        [fn("leadTrails") ? [...TM.leadTrails([[110, 110], [120, 130], [890, 120], null], [830, 190, 130, 999], [[100, 100], [900, 100]])].sort() : null, order4],
        [[0, 2], [3, 4, 0, 2, 1]]);
      eq("T-num.6 source: TrailMap.tsx takes its labels and count from planLabels / planDropped and rings a halo disc",
        [mapSrcNum.includes("planLabels({ trails: trailsS, lifts: map.lifts, spots, numbersOn: !!map.numbersOn, scale: fs, barU: bar ? bar.u : null })"),
          mapSrcNum.includes("planDropped(map.trails, map.lifts, labels, !!map.numbersOn, map.bases ?? [], baseNames.length)"), (mapSrcNum.match(/\{k\.halo && <div style=\{haloStyle\(/g) || []).length],
        [true, true, 1]);
    }
    // The painted map in areas: the view buttons' rows, the rating percents, the card that changes the areas, the click boxes, C# twins
    {
      const areasCs = fs.readFileSync(path.join(csDir, "Systems", "SkiResortHubUISystem.TrailMapAreas.cs"), "utf8");
      const hubPanoCs = fs.readFileSync(path.join(csDir, "Systems", "PanoramaSystem.Hub.cs"), "utf8");
      const hubTextSrc = fs.readFileSync(path.join(srcDir, "hub", "hubText.ts"), "utf8");
      const areasTsx = fs.readFileSync(path.join(srcDir, "hub", "TrailMapAreas.tsx"), "utf8");
      const cs = [areasCs, hubPanoCs, ...["TrailMapRules.cs", "PrintRules.cs", "PanoramaAreaEdits.cs"].map((n) => fs.readFileSync(path.join(csDir, "Systems", n), "utf8"))].join("\n");
      const fields = (type) => ((areasCs.match(new RegExp('TypeBegin\\("SkiResortMod\\.' + type + '"\\);([\\s\\S]*?)TypeEnd')) || ["", ""])[1].match(/PropertyName\("(\w+)"\)/g) || []).map((p) => p.slice(14, -2));
      eq("T-area.1 TrailMapArea and TrailMapPanoName: C# writes exactly the TS fields", [fields("TrailMapArea"), fields("TrailMapPanoName")],
        [["id", "name", "picture", "poster", "view"], ["kind", "entity", "name", "number", "x", "y", "w", "h", "angle"]]);
      eq("T-area.2 viewRows: two buttons on one row, five short ones too; long names count VIEW_NAME_CHARS and wrap; a larger text scale wraps sooner; every button has a row",
        [TM.viewRows([4, 8], 1, false), TM.viewRows([4, 14, 9, 9, 9], 1, true).length, TM.viewRows([4, 14, 80, 80, 80], 1, true).length > 1,
          TM.viewRows([4, 14, 80], 1, true).join() === TM.viewRows([4, 14, TM.VIEW_NAME_CHARS], 1, true).join(),
          TM.viewRows([4, 14, 9, 9, 9], 1.5, true).length >= TM.viewRows([4, 14, 9, 9, 9], 1, true).length,
          [1, 1.25, 1.5].every((x) => TM.viewRows([4, 14, 22, 22, 22, 22], x, true).reduce((a, b) => a + b, 0) === 6)],
        [[2], 1, true, true, true, true]);
      eq("T-area.3 sharePercents adds up to 100 (largest remainder, then the larger count, then the first); zeros stay, no trail is all zero",
        [TM.sharePercents([2, 7, 6, 6]), TM.sharePercents([1, 1, 1]), TM.sharePercents([0, 3, 4, 2, 0]), TM.sharePercents([1, 2, 5]), TM.sharePercents([200, 1]), TM.sharePercents([0, 0]), TM.sharePercents([])],
        [[9, 33, 29, 29], [34, 33, 33], [0, 33, 45, 22, 0], [12, 25, 63], [100, 0], [0, 0], []]);
      eq("T-area.4 pictoOfMask: the key's glyphs from the picture's mask, in id order", [TM.pictoOfMask(0), TM.pictoOfMask(1 | 2 | 1 << 7 | 1 << 10)], [[], [0, 1, 7, 10]]);
      eq("T-area.5 the compass corner no printed name takes (C# PanoCompassShare) holds the panel's compass, and the panel is where it sits",
        [(+(cs.match(/PanoCompassShare = ([0-9.]+)f/) || [])[1]) * 520 >= TM.PANO_COMPASS_REM + TM.PANO_COMPASS_INSET_REM, hubPanoCs.includes("TrailMapRules.PanoCompassShare * Px")], [true, true]);
      eq("T-area.6 a click on a printed name flies to its trail, lift or base; its tooltip gives a number's name",
        [["Trail", "Lift", "Base"].map((k) => BIND.TRAIL_MAP_PANO_NAME[k]), areasTsx.includes("styles.panoHit")], [[0, 1, 2], true]);
      const views = +(cs.match(/\bViews = (\d+)/) || [])[1];
      eq("T-area.7 an area's view has 24 steps in C#, eight words in the hub", [views, [0, 1, 2, 3, 4, 5, 6, 7].every((k) => hubTextSrc.includes("mapAreaLook" + k))], [24, true]);
    }
    // 1.1 T346 (contract 81): Save as picture. The note per export state, and the C# constants equal the binding's (read from the source).
    const X = BIND.TRAIL_MAP_EXPORT, XF = BIND.TRAIL_MAP_EXPORT_FAIL;
    eq("T-export.1 the note: none, saving, saved with a name (none without), the folder or any other failure",
      [TM.exportNote(X.Idle, 0, ""), TM.exportNote(X.Saving, 0, ""), TM.exportNote(X.Saved, 0, "Ash trail map 2026-12-05.png"), TM.exportNote(X.Saved, 0, ""),
        TM.exportNote(X.Failed, XF.Folder, ""), TM.exportNote(X.Failed, XF.Other, ""), TM.exportNote(X.Failed, XF.None, "")],
      ["", "saving", "saved", "", "failFolder", "fail", "fail"]);
    const exportCs = fs.readFileSync(path.join(csDir, "Systems", "PanoramaSystem.Export.cs"), "utf8")
      + fs.readFileSync(path.join(csDir, "Systems", "SkiResortHubUISystem.TrailMapExport.cs"), "utf8");
    const xInt = (name) => { const m = exportCs.match(new RegExp("\\b" + name + "\\s*=\\s*([0-9]+)[,;]")); return m ? Number(m[1]) : null; };
    eq("T-export.2 export states, failure kinds and sizes equal C# PanoramaSystem / SkiResortHubUISystem",
      [xInt("ExportIdle"), xInt("ExportBusy"), xInt("ExportSaved"), xInt("ExportFailed"), xInt("ExportFailFolder"), xInt("ExportFailOther"),
        xInt("ExportSizeScreen"), xInt("ExportSizePoster")],
      [X.Idle, X.Saving, X.Saved, X.Failed, XF.Folder, XF.Other, BIND.TRAIL_MAP_EXPORT_SIZE.Screen, BIND.TRAIL_MAP_EXPORT_SIZE.Poster]);
    const remOf = (block) => { const m = scssClean.match(new RegExp("\\n\\." + block + "\\s*\\{[^}]*font-size:\\s*([0-9.]+)rem")); return m ? Number(m[1]) : null; };

    eq("T-pano.19 the glyph and tag sizes in the CSS equal the placer's (a trail name along its line, a road name, a highway tag)",
      [remOf("panoGlyphTrail"), remOf("panoGlyphRoad"), remOf("panoTag")], [TM.PANO_NAME_REM, TM.PANO_ROAD_REM, TM.PANO_TAG_REM]);
  }

  // T-life: 1.1 hub life (DESIGN-HUB-LIFE.md): the skier levels (H-B) and the Today card (H-C) rules, hubRules.ts.
  {
    const en = (i) => ({ index: i, version: 1 });
    const area = (i, extra) => Object.assign({ sign: en(i), levels: [0, 0, 0, 0], missingLevel: -1, events: [], moreEvents: 0 }, extra || {});
    const day = { ready: true, areas: [area(5), area(6, { skiers: 9 })] };
    eq("T-life.1 skiDayOf: the area's row; null for no ledger, not ready, Not linked or an unlisted area",
      [R.skiDayOf(day, en(6)) && R.skiDayOf(day, en(6)).skiers, R.skiDayOf(null, en(6)), R.skiDayOf({ ready: false, areas: day.areas }, en(6)),
        R.skiDayOf(day, { index: 0, version: 0 }), R.skiDayOf(day, en(7))],
      [9, null, null, null, null]);
    eq("T-life.2 levelParts: four integer flex parts, a missing, negative or not finite count is 0",
      [R.levelParts([3, -1, NaN, 2.6]), R.levelParts(null), R.levelParts([1, 2])], [[3, 0, 0, 3], [0, 0, 0, 0], [1, 2, 0, 0]]);
    eq("T-life.3 skierMissingLevel: C#'s level 0..3, none in summer, none out of range",
      [R.skierMissingLevel(area(1, { missingLevel: 2 }), false), R.skierMissingLevel(area(1, { missingLevel: 2 }), true),
        R.skierMissingLevel(area(1, { missingLevel: 4 }), false), R.skierMissingLevel(area(1), false), R.skierMissingLevel(null, false)],
      [2, -1, -1, -1, -1]);
    eq("T-life.4 todaySummer: the score's SummerMode or the ClosedForSummer hint",
      [R.todaySummer(lv(0, false, { summer: true, seasonHint: 0 })), R.todaySummer(lv(0, false, { summer: false, seasonHint: 7 })),
        R.todaySummer(lv(3, false, { summer: false, seasonHint: 1 })), R.todaySummer(null)],
      [true, true, false, false]);
    // A July season with a December winter (position 5): the open season starts at position 4 (November); September and October are
    // the autumn note, June to August the summer one; unknown reads summer
    const sm = (m, ws) => lv(0, false, { summer: true, seasonMonth: m, seasonFirstMonth: 7, winterStart: ws, winterEnd: ws + 3 });
    eq("T-life.4b todayAutumn: one or two months before the open season (October never reads summer)",
      [R.todayAutumn(sm(2, 5)), R.todayAutumn(sm(3, 5)), R.todayAutumn(sm(4, 5)), R.todayAutumn(sm(0, 5)), R.todayAutumn(sm(1, 5)),
        R.todayAutumn(sm(11, 5)), R.todayAutumn(sm(3, 5.6)), R.todayAutumn(sm(3, -1)), R.todayAutumn(sm(3, NaN)), R.todayAutumn(null),
        R.todayAutumn(sm(11, 1)), R.OPEN_MONTHS_BEFORE_WINTER],
      [true, true, false, false, false, false, true, false, false, false, true, 1]);
    // r157 H2: an old 1.0 save in February (-15 C, old runs waiting for the conversion) read "Closed for the summer"
    const cv = (phase, runs, total, undone) => ({ phase, runs, total, undone: !!undone });
    eq("T-life.4c convertWaiting: Preparing / Offer / Saving with runs, or an undone conversion with runs; never None or Review",
      [R.convertWaiting(cv(1, 0, 11)), R.convertWaiting(cv(2, 7, 11)), R.convertWaiting(cv(3, 7, 11)), R.convertWaiting(cv(4, 7, 11)),
        R.convertWaiting(cv(0, 0, 0)), R.convertWaiting(cv(0, 7, 0, true)), R.convertWaiting(cv(2, 0, 0)), R.convertWaiting(null)],
      [true, true, true, false, false, true, false, false]);
    const ls = (season, m) => lv(0, false, { summer: true, lodgeSeason: season, seasonMonth: m, seasonFirstMonth: 7, winterStart: 5, winterEnd: 8 });
    eq("T-life.4d closedSeasonLine: the conversion in a closed winter or spring, a closed winter never summer, the fall, else summer",
      [R.closedSeasonLine(ls(BIND.LODGE_SEASON.Winter, 7), true), R.closedSeasonLine(ls(BIND.LODGE_SEASON.Winter, 7), false),
        R.closedSeasonLine(ls(BIND.LODGE_SEASON.Spring, 10), true), R.closedSeasonLine(ls(BIND.LODGE_SEASON.Autumn, 3), true),
        R.closedSeasonLine(ls(BIND.LODGE_SEASON.Autumn, 3), false), R.closedSeasonLine(ls(BIND.LODGE_SEASON.SummerQuiet, 0), true),
        R.closedSeasonLine(ls(BIND.LODGE_SEASON.Summer, 0), false), R.closedSeasonLine(ls(-1, 0), false), R.closedSeasonLine(null, true)],
      ["convert", "snow", "convert", "autumn", "autumn", "summer", "summer", "summer", "summer"]);
    // Inside the calendar's open season (openSeason) the hub never says summer or off-season, whatever the lodge season's word
    {
      const os = (season) => Object.assign(ls(season, 4), { openSeason: true, lodgesActive: 2, lodgesOffSeason: 0, seasonHint: 5 });
      const seasons = [BIND.LODGE_SEASON.Summer, BIND.LODGE_SEASON.Spring, BIND.LODGE_SEASON.Autumn, BIND.LODGE_SEASON.SummerQuiet, BIND.LODGE_SEASON.Winter];
      eq("T-r254.1 the open season with no open trail: waiting for snow in every line, the conversion first, no season word on the lodge base",
        [seasons.map((x) => R.closedSeasonLine(os(x), false)).join(), seasons.map((x) => R.closedSeasonLine(os(x), true)).join(),
          seasons.map((x) => R.closedWhy(os(x), false)).join(), seasons.map((x) => R.lodgeBaseLabelKey(os(x))).join(),
          R.lodgeBaseLabelKey(os(BIND.LODGE_SEASON.Full)), R.priceLineMode({ liftRows: 3 }, Object.assign(os(3), { liftsComplete: 3, liftsClosed: 3 })),
          R.priceLineMode({ liftRows: 3 }, Object.assign(os(3), { liftsComplete: 3, liftsClosed: 2 }))],
        [Array(5).fill("snow").join(), Array(5).fill("convert").join(), Array(5).fill("noTrail").join(), Array(5).fill("receiptLodgeBaseTrailsClosed").join(),
          "receiptLodgeBase", "snow", "tram"]);
      const src = (f) => fs.readFileSync(path.join(srcDir, "hub", f), "utf8");
      const texts = src("hubText.ts"), cs254 = (f) => fs.readFileSync(path.join(srcDir, "..", "..", "SkiResortMod", "Systems", f), "utf8");
      eq("T-r254.2 the texts and their places; C# publishes openSeason, hashes it and passes it to the season hint",
        [/statusLineSnow: \["[^"]+", "Closed: waiting for snow"\]/.test(texts), /schoolClosedNoTrail: \["[^"]+", "Closed: waiting for snow"\]/.test(texts),
          /kind === "snow"\) return live\.topTempKnown\s*\? <LocText entry=\{HUB_FMT\.statusLineSnowTemp\}[^\n]*live\.topTempC, Unit\.Temperature[^\n]*\s*: <>\{t\(HUB_LOC\.statusLineSnow\)\}<\/>/.test(src("StatusBlock.tsx")), src("TodayCard.tsx").includes("HUB_LOC.todayWinterTram : HUB_LOC.todayWinterClosed"),
          /todayTipNewSnow: \[.*one month of game time/.test(texts) && src("SnowReport.tsx").includes("HUB_LOC.snowReportNew24Tip"),
          cs254("SkiResortStatsSystem.cs").includes("m_OffSeason.IsOffSeason(sign), live.OpenSeason,") && cs254("SkiResortStatsSystem.cs").includes("h = Mix(h, (r.OpenSeason ? 1u : 0u) | (r.SeasonOwn ? 2u : 0u)"),
          cs254("SkiResortHubUISystem.cs").includes('writer.PropertyName("openSeason");')],
        [true, true, true, true, true, true, true]);
    }
    {
      // The tiles show totals while the area is closed for the season, never at night, in a storm, while it waits for snow or for the conversion
      const S = BIND.LODGE_SEASON, os = (o) => Object.assign(ls(S.Summer, 0), { openSeason: false }, o);
      eq("R360 tilesOffSeason: summer, fall and the area's own closed months; not the open season, not a running season, not the conversion, not unknown",
        [os({}), os({ lodgeSeason: S.Autumn, seasonMonth: 3 }), os({ lodgeSeason: S.Winter, seasonMonth: 8, seasonOpen: 10, seasonClose: 1, seasonOwn: true }),
          os({ openSeason: true, seasonMonth: 4 }), lv(3, true, { summer: false, seasonHint: 1 }), null].map((l) => R.tilesOffSeason(l, false)).concat(R.tilesOffSeason(os({ lodgeSeason: S.Winter, seasonMonth: 7 }), true)),
        [true, true, true, false, false, false, false]);
      const vt = fs.readFileSync(path.join(srcDir, "hub", "ViewTiles.tsx"), "utf8");
      eq("R360 a lift that runs out of season keeps the open count on its tile", [vt.includes("if (lt && off && lt.open === 0) return numArgEl(lt.drawn);"), vt.includes("(lt && lt.open === 0 && offSeason) || t(HUB_LOC.tileTipLifts)")], [true, true]);
    }
    // The ski season of an area: the map's months or the player's
    {
      const w = BIND.LODGE_SEASON.Winter, area = (o) => Object.assign(ls(w, 8), { seasonOpen: 10, seasonClose: 1, seasonOwn: true, openSeason: false }, o);
      eq("T-r330.1 closed by the player's months: never waiting for snow or summer, in a winter too; with the climate's dates as before",
        [R.closedSeasonLine(area({}), false), R.closedWhy(area({}), false), R.closedSeasonLine(area({ lodgeSeason: BIND.LODGE_SEASON.Summer, seasonMonth: 0 }), false),
          R.closedSeasonLine(area({ openSeason: true }), false), R.closedSeasonLine(area({ seasonOwn: false }), false)],
        ["autumn", "offSeason", "autumn", "snow", "snow"]);
      const at = (seasonMonth, seasonOpen) => R.todayAutumn(area({ seasonOwn: false, seasonMonth, seasonOpen }));
      eq("T-r330.2 the month in the texts is the area's opening month; the note before the season follows it",
        [R.seasonOpenMonth(area({ seasonOpen: 8 })), R.seasonOpenMonth(area({ seasonOpen: -1 })), R.seasonOpenMonth({ seasonFirstMonth: 7, winterStart: 5 }),
          at(0, 8), at(1, 8), at(2, 8), at(3, 10), at(4, 10), at(2, -1)],
        [8, -1, 10, true, true, false, true, false, false]);
      const m = (open, close) => ({ open, close }), map = m(10, 4), none = m(-1, -1);
      eq("T-r330.3 the pickers' tooltips: the map's months are named only while the area has others; the last month ends a season of the player's own, not one of all year",
        [R.seasonTips(map, map), R.seasonTips(m(11, 4), map), R.seasonTips(m(5, 4), map), R.seasonTips(m(10, 9), m(10, 9)), R.seasonTips(none, none), R.seasonTips(m(10, 3), none)],
        [{ last: "map", map: "" }, { last: "own", map: "months" }, { last: "year", map: "months" }, { last: "year", map: "" }, { last: "map", map: "none" }, { last: "own", map: "none" }]);
      eq("T-r330.4 a click moves one month from the dates in force, over the New Year too, and back to them; a climate without a season gets November to April",
        [R.seasonStep(map, "open", 1), R.seasonStep(m(11, 4), "open", -1), R.seasonStep(m(11, 4), "open", 1), R.seasonStep(m(11, 0), "close", -1), R.seasonStep(none, "close", 1)],
        [m(11, 4), map, m(0, 4), m(11, 11), m(10, 3)]);
      const tsx = fs.readFileSync(path.join(srcDir, "hub", "SeasonDates.tsx"), "utf8"), hub = fs.readFileSync(path.join(srcDir, "..", "..", "SkiResortMod", "Systems", "SkiResortHubUISystem.cs"), "utf8");
      eq("T-r330.5 the trigger's one int on both sides: opening month | last month << 4; C# writes the six fields",
        [R.seasonArg(m(11, 4)) === 75 && tsx.includes("hubTriggers.setAreaSeason(sign, seasonArg(next))"), hub.includes("m_Seasons.Edit(r.Entity, r.Int & 15, r.Int >> 4,"),
          ["seasonOpen", "seasonClose", "seasonOwn", "seasonMapOpen", "seasonMapClose", "seasonOver"].every((x) => hub.includes('writer.PropertyName("' + x + '");'))], [true, true, true]);
      const H = BIND.SEASON_HINT, over = (o) => R.seasonOwnOver(area(Object.assign({ seasonHint: H.ClosedForSummer }, o)));
      eq("T-r330.6 a cold winter closed by the player's months never says it is too warm; the climate's summer keeps its own text",
        [over({}), over({ seasonOwn: false }), over({ openSeason: true }), over({ seasonHint: H.SnowSeason }), R.seasonOwnOver(null),
          /seasonTip = opens >= 0 && seasonOwnOver\(live\) \? <LocText key="s" entry=\{HUB_FMT\.seasonOwnOver\}/.test(fs.readFileSync(path.join(srcDir, "hub", "StatusBlock.tsx"), "utf8"))],
        [true, false, false, false, false, true]);
      eq("T-r330.7 with 'Trails need snow to open' off the months do nothing, so the line is not drawn",
        fs.readFileSync(path.join(srcDir, "hub", "RunsView.tsx"), "utf8").includes("{gating && seasonLive && <SeasonDates"), true);
      // two clicks from November: December, January. C# answers December first, then January
      eq("T-r330.8 the answer to an older click does not end the clicked months; the answer to the last one does, and so does a time without one",
        [R.seasonAnswered(m(0, 4), m(11, 4)), R.seasonAnswered(m(0, 4), m(0, 3)), R.seasonAnswered(m(0, 4), m(0, 4)),
          tsx.includes("seasonAnswered(s, { open: seasonOpen, close: seasonClose }) ? null : s)), [seasonOpen, seasonClose])"),
          tsx.includes("useResetAfter(sent !== null, () => setSent(null), ANSWER_MS, [sent])"), (tsx.match(/setSent\(null\)/g) || []).length],
        [false, false, true, true, true, 1]);
    }
    // r160 O1: the old save in a closed February read "Closed: off-season" for the school and "Lodges closed for the off-season"
    eq("T-life.4e closedWhy / schoolFlagOf / lodgesClosedKey: winter with no open trail is no off-season; the waiting conversion says so",
      [R.closedWhy(ls(BIND.LODGE_SEASON.Winter, 7), true), R.closedWhy(ls(BIND.LODGE_SEASON.Winter, 7), false),
        R.closedWhy(ls(BIND.LODGE_SEASON.Autumn, 3), true), R.closedWhy(ls(BIND.LODGE_SEASON.Summer, 0), false), R.closedWhy(null, false),
        R.schoolFlagOf("closed"), R.schoolFlagOf("closed", "noTrail"), R.schoolFlagOf("closed", "convert"), R.schoolFlagOf("off", "convert"),
        R.lodgesClosedKey("offSeason"), R.lodgesClosedKey("noTrail"), R.lodgesClosedKey("convert")],
      ["convert", "noTrail", "offSeason", "offSeason", "offSeason",
        "schoolClosed", "schoolClosedNoTrail", "schoolClosedConvert", "schoolOff",
        "lodgesOffSeason", "lodgesOffSeasonNoTrail", "lodgesOffSeasonConvert"]);
    // r166 L2: an old save in a closed February read "Not counted: 4 off-season" on the Lifts receipt; the lifts wait for the old runs
    eq("T-life.4f liftsSeasonKey: the held lifts take the school's reason words (old runs wait, no open trail; off-season only off-season)",
      [R.liftsSeasonKey("convert"), R.liftsSeasonKey("noTrail"), R.liftsSeasonKey("offSeason"),
        R.liftsSeasonKey(R.closedWhy(ls(BIND.LODGE_SEASON.Winter, 7), true)), R.liftsSeasonKey(R.closedWhy(ls(BIND.LODGE_SEASON.Summer, 0), false))],
      ["liftsMissingConvert", "liftWhyNoTrail", "liftsMissingSeason", "liftsMissingConvert", "liftsMissingSeason"]);
    eq("T-life.5 todayAvailable: the status line opens the card only with a day to show (not Not linked, no trails, settling or unknown)",
      [R.todayAvailable(row(5), lv(3)), R.todayAvailable(row(2, 1), null), R.todayAvailable(row(0), lv(0)), R.todayAvailable(row(7), null),
        R.todayAvailable(row(7), lv(0, false, { runsOpen: -1 })), R.todayAvailable(row(5), lv(1, false, { summer: true, runsOpen: 0, runsPartly: 0 }))],
      [true, false, false, false, false, true]);
    const lift = (i, status) => ({ entity: en(i), status, lastRideMin: -1 });
    const ids = (...n) => new Set(n.map((i) => BIND.entityId(en(i))));
    // No lift running is closed (or night), with the stopped count; a stopped lift beside running ones is "stopped"
    eq("T-life.6 todayLifts: unfinished lifts do not count; held for no trail or closed by the player is closed, never stopped; nothing running reads closed with its stopped count",
      [R.todayLifts([], ids()), R.todayLifts([lift(1, 4)], ids()), R.todayLifts([lift(1, 0), lift(2, 1)], ids()), R.todayLifts([lift(1, 2), lift(2, 3), lift(3, 5)], ids()),
        R.todayLifts([lift(1, 5), lift(2, 0)], ids(2)), R.todayLifts([lift(1, 0), lift(2, 5)], ids()), R.todayLifts([lift(1, 0), lift(2, 0)], ids(2)),
        R.todayLifts([lift(1, 0), lift(2, 4)], ids())],
      [{ kind: "none" }, { kind: "none" }, { kind: "stopped", n: 1 }, { kind: "closed", stopped: 2 }, { kind: "closed", stopped: 0 }, { kind: "closedSome", n: 1 },
        { kind: "closedSome", n: 1 }, { kind: "all" }]);
    eq("T-life.7 todayLastRide: the latest lastRideMin of the area's lifts, -1 none",
      [R.todayLastRide([]), R.todayLastRide([{ lastRideMin: 963 }, { lastRideMin: 1150 }, { lastRideMin: -1 }]), R.todayLastRide([{ lastRideMin: NaN }])],
      [-1, 1150, -1]);
    const ev = (kind, minute) => ({ kind, minute, subject: en(0), name: "" });
    const evs = R.todayEvents(area(1, { events: [ev(2, 900), ev(0, 880), ev(9, 800), ev(1, 700), ev(5, 600)], moreEvents: 2 }));
    eq("T-life.8 todayEvents: known kinds, newest first, all of them, only C#'s dropped ones counted",
      [evs.rows.map((e) => e.minute), evs.more, R.todayEvents(null), R.todayEvents(area(1)).more, R.SKI_DAY_EVENTS_SHOWN, R.SKI_DAY_EVENTS_FIRST_PAGE],
      [[900, 800, 700, 600], 2, { rows: [], more: 0 }, 0, 12, 3]);
    const many = R.todayEvents(area(1, { events: Array.from({ length: 14 }, (_, i) => ev(2, 900 - i)), moreEvents: 1 }));
    eq("T-life.8b todayEvents: past 12 rows the surplus is counted (14 sent + 1 dropped = 3 more)", [many.rows.length, many.more], [12, 3]);
    // P2: at night the trail's detail leads with the night line; its snow line follows only when the snow would still keep it shut
    const rl = (openState, snowPct, snowGap, snowEstimated) => ({ openState, snowPct, snowGap, snowEstimated });
    eq("T-r201.1 nightSnowLineShown: open or unknown = no snow line; patchy, a gap, estimated, or closed under 60% = the line; closed at 60%+ waits for the morning check",
      [R.nightSnowLineShown(undefined), R.nightSnowLineShown(rl(2, 100, 0, false)), R.nightSnowLineShown(rl(-1, -1, 0, false)), R.nightSnowLineShown(rl(1, 70, 0, false)),
        R.nightSnowLineShown(rl(0, 78, 1, false)), R.nightSnowLineShown(rl(0, 100, 0, true)), R.nightSnowLineShown(rl(0, 45, 0, false)), R.nightSnowLineShown(rl(0, 78, 0, false)),
        R.nightSnowLineShown(rl(0, 60, 0, false)), R.TRAIL_OPEN_SHARE_PCT],
      [false, false, false, true, true, true, true, false, false, 60]);
    {
      const listSrc = fs.readFileSync(path.join(srcDir, "hub", "RunList.tsx"), "utf8"), viewSrc = fs.readFileSync(path.join(srcDir, "hub", "RunsView.tsx"), "utf8");
      eq("T-r201.2 the night line is the status line's entry; the trail's state and tooltip take night; RunsView reads the area's hours, then the lift state (r229)",
        [listSrc.includes("open: night ? nightLine : openLine"), listSrc.includes("HUB_FMT.statusLineNight"), listSrc.includes("trailState(p.row, p.live, p.gating, p.t, units, twelve, p.night, p.closedSeason)"),
          viewSrc.includes("areaTrailsNight(liveOf(areaLive, selected), liftsOf(lifts, selected), riders, selected)") && viewSrc.includes("night={nightOf(row)}") &&
            viewSrc.includes("trailNightMin(night, liveOf(areaLive, selected), r.lightSpacingM > 0)")],
        [true, true, true, true]);
    }
    {
      // The status line says the night before the closed-season lines (ResortLive.summer is set on any night with every trail shut), and a
      // closed trail in the calendar's closed season reads "Closed: off-season", not a share or the morning check (both untrue off-season)
      const statusSrc = fs.readFileSync(path.join(srcDir, "hub", "StatusBlock.tsx"), "utf8");
      const listSrc = fs.readFileSync(path.join(srcDir, "hub", "RunList.tsx"), "utf8");
      const nightAt = statusSrc.indexOf("if (trailsNightClosed(live, lifts)) return"), summerAt = statusSrc.indexOf("if (todaySummer(live)");
      eq("T-r230.1 status line: night before the closed season, that before the lifts' night; off-season trail line",
        [nightAt > 0 && summerAt > nightAt && statusSrc.indexOf("if (lifts.kind === \"night\")") > summerAt, listSrc.includes("live.openState === 0 && closedSeason ? t(HUB_LOC.runOpenSeason)"),
          R.trailsNightClosed({ outOfHours: true, seasonHint: R.SEASON_HINT ? R.SEASON_HINT.SnowSeason : 1 }, { kind: "closed" }),
          R.trailsNightClosed({ outOfHours: true, seasonHint: 7 }, { kind: "night" })],
        [true, true, true, false]);
    }
    // A trail closed for the night reads "Closed for the night" whatever the lifts do. A lift whose trails all wait for the morning check
    // reads "no open trail" (C# LiftClosedWhyOf ranks it over the night), so the lifts alone give "closed"
    {
      const lk = (kind) => (kind === "night" ? { kind, stopped: 0 } : kind === "closed" ? { kind, stopped: 0 } : { kind });
      eq("T-r229.1 trailsNightClosed: out of hours = night whatever the lifts (closed / all / none); in hours only a night lift state; never in the closed season; unknown live = the lifts",
        [R.trailsNightClosed({ outOfHours: true, seasonHint: 4 }, lk("closed")), R.trailsNightClosed({ outOfHours: true, seasonHint: 1 }, lk("all")),
          R.trailsNightClosed({ outOfHours: true, seasonHint: 0 }, lk("none")), R.trailsNightClosed({ outOfHours: false, seasonHint: 4 }, lk("closed")),
          R.trailsNightClosed({ outOfHours: false, seasonHint: 1 }, lk("night")), R.trailsNightClosed({ outOfHours: true, seasonHint: 7 }, lk("night")),
          R.trailsNightClosed(null, lk("night")), R.trailsNightClosed(null, lk("closed")), R.trailsNightClosed({}, lk("all"))],
        [true, true, true, false, true, false, true, false, false]);
      // the first night after the last month: no trail counts and the date is out of the season, so the night line would promise 09:00
      eq("T-r338.1 a night out of the area's season is never the night close, with the player's months or the map's; in the season, and with a trail still open, it is",
        [R.trailsNightClosed({ outOfHours: true, seasonHint: 7, summer: true, openSeason: false, seasonOwn: true }, lk("closed")),
          R.trailsNightClosed({ outOfHours: true, seasonHint: 4, summer: true, openSeason: false, seasonOwn: false }, lk("night")),
          R.trailsNightClosed({ outOfHours: true, seasonHint: 4, summer: true, openSeason: true, seasonOwn: true }, lk("closed")),
          R.trailsNightClosed({ outOfHours: true, seasonHint: 1, summer: false, openSeason: false, seasonOwn: false }, lk("night"))],
        [false, false, true, true]);
      {
        // three evenings: the last one of the player's months (the trails still count open), an October night on a December map (cold, no trail
        // open), and a normal winter night. Only the last promises the morning, in the status line, on the trails and on the lifts
        const base = { outOfHours: true, dark: true, unlitOpenMin: 540, seasonHint: 1, summer: false, openSeason: true, seasonOwn: true, seasonOver: false, lodgeSeason: 5 };
        const last = { ...base, seasonOver: true }, october = { ...base, seasonHint: 4, summer: true, openSeason: false, seasonOwn: false };
        const WHY = BIND.LIFT_CLOSED_WHY, gondola = { entity: null, type: "gondola", status: 5, lastRideMin: 1260 }, tram = { ...gondola, type: "tram", status: 0 }, tramAt = { ...tram, entity: { index: 7, version: 1 } };
        const says = (l) => [R.seasonDone(l), R.trailsNightClosed(l, lk("night")), R.seasonOverNight(l, lk("night")), R.trailNightMin(R.trailsNightClosed(l, lk("night")), l, false),
          R.trailNightMin(R.trailsNightClosed(l, lk("night")), l, true),
          R.liftClock(gondola, WHY.Night, false, !R.seasonDone(l), 540, R.seasonDone(l)), R.liftClock(gondola, WHY.NoTrail, false, !R.seasonDone(l), 540, R.seasonDone(l))];
        const opens = { kind: "opens", min: 540 };
        eq("T-r340.1 no morning is promised out of the season: the last evening of the player's months, an October night before a December winter; a winter night promises it",
          [says(last), says(october), says(base)],
          [[true, false, true, R.TRAIL_SEASON_DONE, R.TRAIL_SEASON_DONE, null, null], [true, false, false, 0, 0, null, null], [false, true, false, 540, 540, opens, opens]]);
        eq("T-r340.2 the last day: closed for the season with its month from the evening on, open by day; at sunset the unlit trails are done and the lit ones go on; a tram still opens, in its row and in the Today card; the last ride stays; at 19:00 with the only lit lift out the season is over too",
          [R.closedSeasonLine(last, false), R.closedSeasonLine(base, false), R.seasonOverNight({ ...last, outOfHours: false }, lk("all")), R.seasonOverNight({ ...last, outOfHours: false }, lk("night")), R.seasonOverNight({ ...base, outOfHours: false }, lk("night")),
            R.trailNightMin(false, { ...last, outOfHours: false }, false), R.trailNightMin(false, { ...last, outOfHours: false }, true), R.trailNightMin(false, { ...last, outOfHours: false, dark: false }, false),
            R.liftClock(tram, WHY.Night, false, false, 540, true), R.liftClock(gondola, WHY.Night, true, false, 540, true),
            R.todayClock([gondola], lk("night"), new Set(), false, true), R.todayClock([gondola], lk("night"), new Set(), false),
            R.todayClock([gondola, tramAt], lk("night"), new Set(), false, true, new Set(["7:1"])), R.todayClock([gondola, tramAt], lk("night"), new Set(), false, true, new Set())],
          ["autumn", "snow", false, true, false, R.TRAIL_SEASON_DONE, 0, 0, opens, { kind: "lastRide", min: 1260 }, null, { kind: "open", min: 540 }, { kind: "open", min: 540 }, null]);
      }
      // The game's December night on Corwen: every trail shut, so the score's summer flag is set (no counted run), seasonHint 4 WaitingForSnow,
      // lodgeSeason 5 (a closed winter), out of hours. That is winter: the night line shows. Only ClosedForSummer (7) hides it
      eq("T-r229.4 a winter night with every trail shut (summer flag set by no counted run) reads the night; ClosedForSummer does not; RunsView passes no off-season flag",
        [R.trailsNightClosed({ outOfHours: true, seasonHint: 4, summer: true, lodgeSeason: 5 }, lk("closed")),
          R.trailsNightClosed({ outOfHours: true, seasonHint: 7, summer: true, lodgeSeason: 1 }, lk("closed")),
          /trailsNightClosed\([^;]*\), offSeason\)/.test(fs.readFileSync(path.join(srcDir, "hub", "RunsView.tsx"), "utf8"))],
        [true, false, false]);
      // The owner's row: closed at 100%, no gap, out of hours = the night line alone (no snow line: the check opens it, nightSnowLineShown)
      eq("T-r229.2 the 22:26 row: closed 100% at the bar out of hours leads with the night and shows no snow line; a thin trail keeps its snow line under it",
        [R.trailsNightClosed({ outOfHours: true, seasonHint: 4 }, lk("closed")) && !R.nightSnowLineShown(rl(0, 100, 0, false)),
          R.trailsNightClosed({ outOfHours: true, seasonHint: 4 }, lk("closed")) && R.nightSnowLineShown(rl(0, 40, 0, false))],
        [true, true]);
      const cs = (f) => fs.readFileSync(path.join(srcDir, "..", "..", "SkiResortMod", "Systems", f), "utf8");
      const stats = cs("SkiResortStatsSystem.cs"), hub = cs("SkiResortHubUISystem.cs");
      eq("T-r229.3 C# publishes outOfHours with the lifts' hours rule and the lift charge's night-run read; hashed; written on every path",
        [stats.includes("LiftHoursRules.OutOfHours(SkiResortDayRules.HourOf(m_TimeSystem.normalizedTime)") && stats.includes("!v.WriteHeld && v.Result.NightRunsCounted > 0") && stats.includes("live.OutOfHours = AreaOutOfHours(in v);"),
          stats.includes("h = Mix(h, r.OutOfHours ? 1u : 0u);"), hub.includes('writer.PropertyName("outOfHours");')],
        [true, true, true]);
    }
    // A closed trail whose snow reaches the opening share is held by the morning check, not by the snow: its row must not say "It opens at 60%"
    eq("T-r228.1 closedWaitsForCheck: closed at 60%+ with no gap = the check holds it (71% read as a contradiction at night); under 60%, a gap, estimated, open or patchy = no",
      [R.closedWaitsForCheck(undefined), R.closedWaitsForCheck(rl(0, 71, 0, false)), R.closedWaitsForCheck(rl(0, 60, 0, false)), R.closedWaitsForCheck(rl(0, 59, 0, false)),
        R.closedWaitsForCheck(rl(0, 71, 1, false)), R.closedWaitsForCheck(rl(0, 71, 0, true)), R.closedWaitsForCheck(rl(2, 100, 0, false)), R.closedWaitsForCheck(rl(1, 70, 0, false))],
      [false, true, true, false, false, false, false, false]);
    eq("T-r349.1 closedTrailsStay: out of the season a closed trail stays closed, also while another trail is still open",
      [{ seasonHint: 1, summer: false, openSeason: false }, { seasonHint: 1, summer: true, openSeason: false }, { seasonHint: 1, summer: false, openSeason: true, seasonOver: true },
        { seasonHint: 1, summer: false, openSeason: true }, { seasonHint: 1, summer: true, openSeason: true }, { seasonHint: 1 }, null].map((l) => R.closedTrailsStay(l)),
      [true, true, true, false, false, false, false]);
    {
      const listSrc = fs.readFileSync(path.join(srcDir, "hub", "RunList.tsx"), "utf8"), parkSrc = fs.readFileSync(path.join(srcDir, "hub", "RunPropControls.tsx"), "utf8");
      eq("T-r228.2 the closed row picks the check text when the snow reaches the share; the park row shows why a feature waits, in the player's depth unit",
        [listSrc.includes("closedWaitsForCheck(live)") && listSrc.includes("HUB_FMT.runOpenClosedCheck"),
          parkSrc.includes("row.parkWait === PARK_WAIT.Guns") && parkSrc.includes("HUB_FMT.parkWaitSnow") && parkSrc.includes("row.parkWaitNowCm") && parkSrc.includes("useUnits().depthImperial")],
        [true, true]);
    }
    {
      const rd = (f) => fs.readFileSync(path.join(srcDir, "hub", f), "utf8");
      const scss = rd("hub.module.scss");
      eq("T-r201.3 the status line drops the condition word, then the snow pair, before the sentence is cut (data-fit boxes, two frames)",
        [rd("StatusBlock.tsx").includes("function useStatusDrop("), rd("StatusBlock.tsx").includes("condWord && drop < 1"), rd("StatusBlock.tsx").includes("{drop < 2 && <div data-fit"),
          (rd("StatusBlock.tsx").match(/data-fit="1"/g) || []).length === 3],
        [true, true, true, true]);
      eq("T-r201.4 the scrolling views keep one right gutter on the body (the list adds none); the serving lift's name shrinks with a tooltip",
        [rd("HubPanel.tsx").includes('(view === "runs" || view === "lifts") && styles.bodyScrolls'), /\.bodyScrolls \{\s*padding-right: 8rem;/.test(scss), /\.listAll \{\s*padding-right: 0rem;/.test(scss),
          rd("TrailCard.tsx").includes("value={<div className={styles.infoValueName}>{liftName}</div>} tip={liftName}")],
        [true, true, true, true]);
      eq("T-r214.1 a trail row with a loose end carries the caution Warning mark and names the host trail in its tooltip (RunsView passes both joins by name)",
        [rd("RunList.tsx").includes('(p.joinTop !== null || p.joinBottom !== null) && <Glyph src="Media/Glyphs/Warning.svg" className={cx(styles.rowLooseMark, styles.glyphWarnTone)} />'),
          rd("RunList.tsx").includes("HUB_FMT.trailJoinEndTop") && rd("RunList.tsx").includes("HUB_FMT.trailJoinEndBottom"),
          rd("RunsView.tsx").includes("joinTop={joinName(row.joinTop)}") && rd("RunsView.tsx").includes("joinBottom={joinName(row.joinBottom)}"), /\.rowLooseMark \{/.test(scss)],
        [true, true, true, true]);
      eq("T-r214.2 the status tooltip holds the band's own facts only: the snow report lives on Today and the sign card",
        [rd("StatusBlock.tsx").includes("snowReportTipLines"), rd("SnowReport.tsx").includes("snowReportTipLines"), rd("StatusBlock.tsx").includes("live.snowReport")],
        [false, false, false]);
      eq("T-r214.3 the stake's room and the lift name's room grow with the text scale",
        [/\.stake \{[^}]*width: calc\(46rem \+ 46rem \* var\(--fontScaleChange\)\)/.test(scss), /\.infoValueName \{\s*max-width: calc\(170rem \+ 230rem \* var\(--fontScaleChange\)\)/.test(scss)],
        [true, true]);
      eq("T-r201.5 Close trail is the check box's label; the Events part breaks to page 2 past 3 events",
        [rd("RunPropControls.tsx").includes("close={{ label: t(HUB_LOC.trailClose)"), rd("TodayCard.tsx").includes("events.rows.length > SKI_DAY_EVENTS_FIRST_PAGE && <div className={styles.pageBreak} />")],
        [true, true]);
    }
  }

  // T-seats: 1.1 T345b (contract 79, docs/research/1.1/T345-DESIGN.md): the Lodge seats fold, hubRules.seat* and the harness data.
  {
    const row = (o) => Object.assign({ sign: E(101), lodge: E(401), item: "lodge", number: 0, name: "", road: true, seats: 100, inside: -1, skiers: -1,
      fullest: -1, fullestMin: -1, sinceLoad: false, perMonth: -1, lunchLink: false, lunches: 0, lunchOn: true }, o);
    eq("T-seats.3 the header total: rows with a known count only; none known = -1 / -1",
      [R.seatTotals([row({ seats: 200, inside: 125 }), row({ seats: 100, inside: 112 }), row({ seats: 55, inside: 0 })]),
        R.seatTotals([row({ seats: 200, inside: 125 }), row({ seats: 100, inside: -1 })]), R.seatTotals([row({ seats: 100, inside: -1 })]),
        R.seatTotals([]), R.seatTotals(null), R.seatTotals([row({ seats: -1, inside: 4 })])],
      [{ inside: 237, seats: 355 }, { inside: 125, seats: 200 }, { inside: -1, seats: -1 }, { inside: -1, seats: -1 }, { inside: -1, seats: -1 }, { inside: -1, seats: -1 }]);
    const parts = (o) => { const p = R.seatTipParts(row(o)); return Object.keys(p).filter((k) => p[k]).join(","); };
    eq("T-seats.7 a roadless lodge says exactly one of three things (T351b): a station in reach, none in reach, the lunch break off; the since-load line only with the Fullest line",
      [parts({ road: false, lunchLink: true }), parts({ road: false }), parts({ road: false, lunchOn: false }), parts({ road: false, lunchOn: false, lunchLink: true }), parts({ road: true }),
        parts({ road: false, lunchLink: true, seats: 55, inside: 0, skiers: 0 }), parts({ sinceLoad: true, fullest: 5, fullestMin: 60, inside: 5, skiers: 0 }),
        parts({ sinceLoad: true, fullest: -1 })],
      ["lunches,noArrivals", "noLink", "noArrivalsOff", "noArrivalsOff", "", "lunches,noArrivals", "sinceLoad", ""]);
    eq("T-seats.7b the Lunches line (T351b): the break on and a lodge with a link or a lunch today; never with the break off; a line whose number is -1 is skipped",
      [parts({ lunchLink: true }), parts({ lunchLink: true, lunches: 12 }), parts({ lunches: 3 }), parts({ lunches: 0 }), parts({ lunchLink: true, lunchOn: false, lunches: 5 }),
        parts({ lunchLink: true, lunches: -1 })],
      ["lunches", "lunches", "lunches", "", "", ""]);
    eq("T-seats.7c the header says the break is off only when every row says so (T351b); no rows, no line",
      [R.seatsLunchOff([row({ lunchOn: false }), row({ lunchOn: false })]), R.seatsLunchOff([row({ lunchOn: false }), row({})]), R.seatsLunchOff([row({})]), R.seatsLunchOff([]),
        R.seatsLunchOff(null)],
      [true, false, false, false, false]);
    eq("T-seats.7d the Today card's Lunches row shows while the area has a lodge and the Lunch break is on, whatever the day's count",
      [R.lunchesShown([row({ sign: E(1), lunches: 0 })], E(1)), R.lunchesShown([row({ sign: E(1), lunches: 9 })], E(2)), R.lunchesShown([row({ sign: E(1), lunchOn: false, lunches: 5 })], E(1)),
        R.lunchesShown([], E(1)), R.lunchesShown(null, E(1))],
      [true, false, false, false, false]);
    eq("T-seats.7e the link reach in the tooltip copies C# SkiLunchRules.LinkM",
      [R.LUNCH_LINK_M, new RegExp("LinkM = " + R.LUNCH_LINK_M + "f;").test(fs.readFileSync(path.join(csDir, "Systems", "SkiLunchRules.cs"), "utf8"))], [200, true]);
    // 1.1 T354c (contract 88): the mountain hazards in the hub. The copies of C# numbers, the row rules and the harness data.
    {
      const patrolCs = fs.readFileSync(path.join(csDir, "Systems", "PatrolCoverageRules.cs"), "utf8");
      const catCs = fs.readFileSync(path.join(csDir, "Systems", "SkiCatalog.cs"), "utf8");
      eq("T-haz.1 the patrol reach and the hut area copy C# (PatrolCoverageRules.HutHa, SkiCatalog.Patrol.RadiusM)",
        [new RegExp("HutHa = " + R.PATROL_HUT_HA + "\.0,").test(patrolCs), new RegExp("RadiusM = " + R.PATROL_RADIUS_M + "f;").test(catCs)], [true, true]);
      eq("T-haz.2 the Today danger row and the coverage row show only with the switch on and a known value",
        [R.dangerShown(null), R.dangerShown({ hazardsOn: false, dangerLevel: 2 }), R.dangerShown({ hazardsOn: true, dangerLevel: -1 }), R.dangerShown({ hazardsOn: true, dangerLevel: 4 }),
          R.dangerShown({ hazardsOn: true, dangerLevel: 5 }), R.patrolShown({ hazardsOn: true, patrolCoveragePct: 100 }), R.patrolShown({ hazardsOn: true, patrolCoveragePct: -1 }),
          R.patrolShown({ hazardsOn: false, patrolCoveragePct: 50 }), R.patrolShown({ hazardsOn: true, patrolCoveragePct: 0 }, false),
          R.patrolShown({ hazardsOn: true, patrolCoveragePct: 0 }, true), R.patrolShown({ hazardsOn: true, patrolCoveragePct: 40 }, true)],
        [-1, -1, -1, 4, -1, 100, -1, -1, 0, -1, 40]);
      const cause = (o) => R.dangerCause(Object.assign({ hazardsOn: true, dangerLevel: 2, dangerCause: 1 }, o));
      const av = fs.readFileSync(path.join(csDir, "Systems", "AvalancheRules.cs"), "utf8"), sr = fs.readFileSync(path.join(csDir, "Systems", "SnowReportRules.cs"), "utf8");
      eq("T-haz.2b the danger's cause: new snow, a warm spell, none; none without a danger word; the numbers are C#'s",
        [cause({}), cause({ dangerCause: 2 }), cause({ dangerCause: 0 }), cause({ hazardsOn: false }), cause({ dangerLevel: -1 }), R.dangerCause(null),
          /enum DangerCause : byte \{ None = 0, NewSnow = 1, WarmSpell = 2 \}/.test(av), BIND.DANGER_CAUSE],
        ["snow", "warm", "none", "none", "none", "none", true, { None: 0, NewSnow: 1, WarmSpell: 2 }]);
      eq("T-haz.2c the snowfall words in the order of C#'s SnowNow; every report of the harness has a value for each end",
        [R.SNOW_NOW_WORDS, /enum SnowNow : sbyte \{ Unknown = -1, None = 0, Light = 1, Steady = 2, Heavy = 3 \}/.test(sr), BIND.SNOW_NOW,
          Object.values(harnessWin.SkiScenarios).flatMap((x) => x.resortLive || []).filter((l) => l.snowReport.known).every((l) => R.SNOW_NOW_WORDS[l.snowReport.baseSnowNow] && R.SNOW_NOW_WORDS[l.snowReport.summitSnowNow])],
        [["snowNowNone", "snowNowLight", "snowNowSteady", "snowNowHeavy"], true, { None: 0, Light: 1, Steady: 2, Heavy: 3 }, true]);
      const today = read(path.join("hub", "TodayCard.tsx"));
      eq("T-haz.2d the Today card's rows go by what the resort has (a school, a lodge, the hazards switch) and the season, not by the day's count",
        [today.includes("{school && ("), today.includes("{lunches && ("), today.includes("{!!l && l.hazardsOn && ("), today.includes("{!reportShown && !summer && <InfoLine"),
          /lessonsShown/.test(today)], [true, true, true, true, false]);
      eq("T-haz.3 the two problem codes are band rows that open the Trails view",
        [R.problemVariant({ code: BIND.PROBLEM.HazardClosed }), R.problemVariant({ code: BIND.PROBLEM.HazardDebris }),
          R.problemClick({ code: BIND.PROBLEM.HazardClosed }), R.problemClick({ code: BIND.PROBLEM.HazardDebris })],
        ["hazardClosed", "hazardDebris", "runsView", "runsView"]);
      {
        // a running lift without riders is a problem row (the why by its detail), the geometry facts move to the lift row
        const S = { index: 9, version: 1 };
        const P = (code, sev, name, detail = 0) => ({ code, severity: sev, name, detail, sign: S });
        const probs = [P(BIND.PROBLEM.LiftNoRiders, 2, "Lift 2", BIND.LIFT_FEED.NoWayIn), P(BIND.PROBLEM.LiftLowSpan, 1, "Lift 4"),
          P(BIND.PROBLEM.LiftBend, 1, "Lift 4"), P(BIND.PROBLEM.LiftNoPower, 2, "Lift 6"), P(BIND.PROBLEM.LiftTrainLimit, 1, "Lift 5")];
        const csH = fs.readFileSync(path.join(srcDir, "..", "..", "SkiResortMod", "Systems", "HubRules.cs"), "utf8");
        const spread = fs.readFileSync(path.join(srcDir, "..", "..", "SkiResortMod", "Systems", "SkiLiftSpreadRules.cs"), "utf8");
        eq("T-r122.7 LiftNoRiders: variants by feed, opens the lift; the band leaves out the geometry facts, liftFactsOf hands them to their lift row",
          [R.problemVariant(probs[0]), R.problemVariant(P(BIND.PROBLEM.LiftNoRiders, 1, "Lift 3", BIND.LIFT_FEED.OnlyFromUnfed)), R.problemClick(probs[0]),
            R.bandRowsOf(probs, S).map((p) => p.name), R.liftFactsOf(probs, S, "Lift 4").map((p) => p.code), R.liftFactsOf(probs, S, "Lift 2").length,
            R.liftFactsOf(probs, { index: 8, version: 1 }, "Lift 4").length],
          ["liftNoRidersWay", "liftNoRidersUnfed", "lift", ["Lift 2", "Lift 6"], [BIND.PROBLEM.LiftLowSpan, BIND.PROBLEM.LiftBend], 0, 0]);
        eq("T-r122.8 C# parity: HubRules.FeedNoWayIn / FeedOnlyFromUnfed are LiftFeed NoWayIn / OnlyFromUnfed and the TS LIFT_FEED; LiftNoRiders = 35",
          [/FeedNoWayIn = 3, FeedOnlyFromUnfed = 4;/.test(csH), /NoWayIn = 3, OnlyFromUnfed = 4 \}/.test(spread),
            BIND.LIFT_FEED.NoWayIn, BIND.LIFT_FEED.OnlyFromUnfed, /LiftNoRiders = 35,/.test(csH), BIND.PROBLEM.LiftNoRiders],
          [true, true, 3, 4, true, 35]);
      }
      const hsc = harnessWin.SkiScenarios;
      const A = "Ash Flat (runs, lifts, problems)";
      const shapeOf = (rows) => rows.map((r) => Object.keys(r).sort().join(",")).filter((v, i, a) => a.indexOf(v) === i).length;
      const names = ["hazards", "hazards maxed", "hazards debris", "hazards singular", "hazards storm"];
      eq("T-haz.4 harness: the hazard scenarios exist, every live row and event holds the one shape, maxed reads 100 %",
        [names.every((n) => !!hsc[A + ", " + n]), names.every((n) => shapeOf(hsc[A + ", " + n].runLive) === 1 && shapeOf(hsc[A + ", " + n].resortLive.slice(0, 1)) === 1),
          names.every((n) => hsc[A + ", " + n].skiDay.areas.every((a) => shapeOf(a.events) <= 1 && a.events.every((e) => typeof e.count === "number"))),
          hsc[A + ", hazards maxed"].resortLive[0].patrolCoveragePct, hsc[A].resortLive[0].hazardsOn,
          Object.keys(hsc).filter((k) => /lift clos/.test(k)).length],
        [true, true, true, 100, false, 3]);
      // r13 batch 5 (T354c x T354e): a storm-held lift reads "Closed: storm". The C# enum copy, the word index, the word, the format,
      // and LiftRiders.tsx reads both through hubRules (one table, not a second copy).
      const hubRulesCs = fs.readFileSync(path.join(csDir, "Systems", "HubRules.cs"), "utf8");
      const hubTextTs = fs.readFileSync(path.join(srcDir, "hub", "hubText.ts"), "utf8");
      const ridersTsx = fs.readFileSync(path.join(srcDir, "hub", "LiftTable.tsx"), "utf8");
      const textOf = (k) => (hubTextTs.match(new RegExp("\\b" + k + ': \\["[^"]+", "([^"]*)"\\]')) || [, null])[1];
      const why = (cw) => { const i = R.liftWhyIndex(cw); return i < 0 ? null : (textOf("liftServiceWhy") || "").replace("{WORD}", textOf("liftServiceClosed")).replace("{REASON}", textOf(R.LIFT_WHY_WORDS[i])); };
      eq("T-haz.5 a storm hold reads \"Closed: storm\"; the player's Close and None read no reason; C# LiftClosedWhy copies LIFT_CLOSED_WHY; the closed line uses the hubRules table",
        [/Storm = 6, Night = 7, Dark = 8 \}/.test(hubRulesCs) && BIND.LIFT_CLOSED_WHY.Dark === 8 && BIND.LIFT_CLOSED_WHY.Storm === 6 && BIND.LIFT_CLOSED_WHY.Night === 7, why(BIND.LIFT_CLOSED_WHY.Storm), why(BIND.LIFT_CLOSED_WHY.Debris), why(BIND.LIFT_CLOSED_WHY.NoTrail),
          why(BIND.LIFT_CLOSED_WHY.Player), why(BIND.LIFT_CLOSED_WHY.None), ridersTsx.includes("liftWhyIndex(why)") && ridersTsx.includes("LIFT_WHY_WORDS[i]")],
        [true, "Closed: storm", "Closed: avalanche debris", "Closed: no open trail at the top", null, null, true]);
      // r15 (slot 9 note, contract 89): closures count. The Trails and Lifts tiles subtract them, a Running row reads Storm / Debris /
      // Closed, the Today card reads a hazard-closed lift as closed (never "All running"), and a hazard-closed trail's tip never says "Open".
      const W = (cw) => R.liftRowShown(BIND.LIFT_STATUS.Running, cw);
      eq("T-haz.6 the tiles: open = open - closed (clamped), the closed count for the tip; unknown -> null",
        [R.runsTile({ runs: 5 }, { runsOpen: 4, runsClosed: 3 }), R.runsTile({ runs: 5 }, { runsOpen: 4, runsClosed: -1 }), R.runsTile({ runs: 5 }, { runsOpen: 2, runsClosed: 9 }),
          R.runsTile({ runs: 5 }, { runsOpen: -1, runsClosed: 0 }), R.liftsTile({ liftRows: 3 }, { liftsComplete: 2, liftsClosed: 2 }), R.liftsTile({ liftRows: 3 }, { liftsComplete: 2, liftsClosed: -1 })],
        [{ open: 1, total: 5, closed: 3 }, { open: 4, total: 5, closed: 0 }, { open: 0, total: 5, closed: 2 }, null,
          { built: 2, drawn: 3, open: 0, closed: 2 }, { built: 2, drawn: 3, open: 2, closed: 0 }]);
      eq("T-haz.7 liftRowShown: a Running row that takes no riders reads Closed with Storm / Debris / no word; other statuses and None keep theirs",
        [W(BIND.LIFT_CLOSED_WHY.Storm), W(BIND.LIFT_CLOSED_WHY.Debris), W(BIND.LIFT_CLOSED_WHY.Player), W(BIND.LIFT_CLOSED_WHY.NoTrail), W(BIND.LIFT_CLOSED_WHY.None),
          R.liftRowShown(BIND.LIFT_STATUS.NoPower, BIND.LIFT_CLOSED_WHY.Debris)],
        [{ status: 5, word: "storm" }, { status: 5, word: "debris" }, { status: 5, word: null }, { status: 5, word: null }, { status: 0, word: null }, { status: 1, word: null }]);
      const cnt = (i, closed, closedWhy) => ({ entity: E(i), closed, closedWhy });
      const twoRunning = [{ entity: E(1), status: 0, lastRideMin: -1 }, { entity: E(2), status: 0, lastRideMin: -1 }];
      eq("T-haz.8 closedLiftIds + todayLifts: the player's Close and any closedWhy close a lift; a storm on one of two is closedSome n 1 (1 closed, a count), on both All closed",
        [[...R.closedLiftIds([cnt(1, true, 1), cnt(2, false, 6), cnt(3, false, 0), null])], [...R.closedLiftIds(null)],
          R.todayLifts(twoRunning, R.closedLiftIds([cnt(1, false, 6), cnt(2, false, 0)])), R.todayLifts(twoRunning, R.closedLiftIds([cnt(1, false, 6), cnt(2, false, 4)]))],
        [[BIND.entityId(E(1)), BIND.entityId(E(2))], [], { kind: "closedSome", n: 1 }, { kind: "closed", stopped: 0 }]);
      const nightOf = (cs) => R.todayLifts(twoRunning, R.closedLiftIds(cs), R.nightLiftIds(cs));
      // No lift running with one closed for the night is the night (a storm or the player's Close on another stays its own row)
      eq("T-r108.1 nightLiftIds + todayLifts: no lift running and one closed for the night is Closed for the night; one open is not; no night set keeps Closed",
        [[...R.nightLiftIds([cnt(1, false, 7), cnt(2, true, 7), cnt(3, false, 6), null])], [...R.nightLiftIds(null)],
          nightOf([cnt(1, false, 7), cnt(2, false, 7)]), nightOf([cnt(1, true, 1), cnt(2, false, 7)]), nightOf([cnt(1, false, 6), cnt(2, false, 7)]),
          nightOf([cnt(1, false, 7), cnt(2, false, 0)]), R.todayLifts(twoRunning, R.closedLiftIds([cnt(1, false, 7), cnt(2, false, 7)])),
          BIND.LIFT_CLOSED_WHY.Night, textOf("todayLiftsNight"), fs.readFileSync(path.join(srcDir, "hub", "TodayCard.tsx"), "utf8").includes("todayLifts(lifts, closedIds, nightIds)")],
        [[BIND.entityId(E(1))], [], { kind: "night", stopped: 0 }, { kind: "night", stopped: 0 }, { kind: "night", stopped: 0 }, { kind: "closedSome", n: 1 },
          { kind: "closed", stopped: 0 }, 7, "Closed for the night", true]);
      const statusTsx = fs.readFileSync(path.join(srcDir, "hub", "StatusBlock.tsx"), "utf8");
      const kindOf = (s) => s.kind;
      eq("T-r117.1 areaLifts: the status line reads the Today card's state; not ready (null) reads every Running lift as running; StatusBlock uses it, never Open while no lift runs",
        [kindOf(R.areaLifts(twoRunning, [cnt(1, false, 7), cnt(2, false, 7)])), kindOf(R.areaLifts(twoRunning, null)), kindOf(R.areaLifts(twoRunning, [cnt(1, false, 7), cnt(2, false, 0)])),
          kindOf(R.areaLifts(twoRunning, [cnt(1, true, 1), cnt(2, false, 7)])), kindOf(R.areaLifts([], [cnt(1, false, 7)])),
          statusTsx.includes("areaLifts(areaLiftRows, counts)"), statusTsx.includes("if (lifts.kind === \"night\") return <LocText entry={HUB_FMT.statusLineNight}"),
          statusTsx.includes("if (lifts.kind === \"closed\") return <>{t(STATUS_WORD.closed)}</>;"), R.noLiftRuns({ kind: "night", stopped: 1 }), R.noLiftRuns({ kind: "stopped", n: 1 })],
        [ "night", "all", "closedSome", "night", "none", true, true, true, true, false]);
      // the 21:44 shot (five closed for the night, Lift 6 no power) and every mix the Lifts row and the status line must agree on
      {
        const L = (i, status) => ({ entity: E(i), status, lastRideMin: 1260 });
        const six = [L(1, 0), L(2, 0), L(3, 0), L(4, 0), L(5, 0), L(6, 1)];
        const night5 = [cnt(1, false, 7), cnt(2, false, 7), cnt(3, false, 7), cnt(4, false, 7), cnt(5, false, 7), cnt(6, false, 0)];
        const rows = [
          // [lifts, counts, expected todayLifts, status line says Open?]
          [six, night5, { kind: "night", stopped: 1 }, false],                                                   // the shot: night + 1 no power
          [[L(1, 0), L(2, 1)], [cnt(1, false, 0), cnt(2, false, 0)], { kind: "stopped", n: 1 }, true],          // one runs, one no power
          [[L(1, 1), L(2, 2)], [cnt(1, false, 0), cnt(2, false, 0)], { kind: "closed", stopped: 2 }, false],    // all stopped by problems
          [[L(1, 0), L(2, 0)], [cnt(1, true, 1), cnt(2, true, 1)], { kind: "closed", stopped: 0 }, false],      // both closed by the player
          [[L(1, 0), L(2, 0)], [cnt(1, true, 1), cnt(2, false, 7)], { kind: "night", stopped: 0 }, false],      // player + night
          [[L(1, 0), L(2, 0), L(3, 1)], [cnt(1, true, 1), cnt(2, false, 0), cnt(3, false, 0)], { kind: "closedStopped", closed: 1, stopped: 1 }, true],
          [[L(1, 0), L(2, 0)], [cnt(1, false, 6), cnt(2, false, 0)], { kind: "closedSome", n: 1 }, true],       // a storm on one
          [[L(1, 0), L(2, 0)], [cnt(1, false, 0), cnt(2, false, 0)], { kind: "all" }, true],
          [[L(1, 4)], [], { kind: "none" }, true],                                                               // unfinished only: no lift state
        ];
        eq("T-r122.1 todayLifts table: Today's Lifts value and the status line agree in every mix; never Open while no lift runs",
          rows.map(([l, c]) => R.areaLifts(l, c)).concat(rows.map(([l, c]) => !R.noLiftRuns(R.areaLifts(l, c)))),
          rows.map((r) => r[2]).concat(rows.map((r) => r[3])));
        const tc = fs.readFileSync(path.join(srcDir, "hub", "TodayCard.tsx"), "utf8");
        eq("T-r122.2 TodayCard words every todayLifts kind (closedStopped, night with stopped, closed with stopped); r191 H5: a mix names each reason",
          [tc.includes("case \"closedStopped\":"), tc.includes("HUB_FMT.todayNightStopped"), tc.includes("HUB_FMT.todayAllClosedStopped"),
            textOf("todayNightStopped"), textOf("todayLiftsRunningTwo"), textOf("statusLineNight")],
          [true, true, true, "Closed for the night · {N} stopped", "{RUN} of {ALL} open · {A} · {B}", "Closed for the night · opens {TIME}"]);
        // the clocks (item 4): a running lift says when it closes, a night-closed one its last ride after rides today, else when it opens
        const row = (status, m) => ({ entity: E(1), status, lastRideMin: m });
        const W = BIND.LIFT_CLOSED_WHY;
        eq("T-r122.3 liftClock: Closes while it takes riders, Last ride after closing today, Opens 09:00 before any ride; none when stopped or closed for another reason",
          [R.liftClock(row(0, 975), W.None, true), R.liftClock(row(0, 1260), W.Night, true), R.liftClock(row(0, 1260), W.Night, false),
            R.liftClock(row(0, 975), W.Storm, true), R.liftClock(row(1, 975), W.None, true), R.liftClock(row(0, -1), W.None, true),
            R.liftClock(row(0, -1), W.Night, true), R.LIFTS_OPEN_MIN],
          [{ kind: "closes", min: 975 }, { kind: "lastRide", min: 1260 }, { kind: "opens", min: 540 }, null, null, null, null, 540]);
        // R279 the sunset rule: a lift with unlit trails only closes with the sun, a trail without lights too, while the lit ones go on
        eq("T-r279.1 a lift closed for the dark reads as one closed for the night: its set, its line row, its reason (closed, never no power) and its clock; before a late sunrise it opens with its trails, without daylight it names no time",
          [[...R.nightLiftIds([{ entity: E(1), closed: false, closedWhy: W.Dark }, { entity: E(2), closed: true, closedWhy: W.Dark }])],
            R.liftLineRowOn({ service: 0, closed: false, closedWhy: W.Dark }),
            R.liftReasons([row(BIND.LIFT_STATUS.NoPower, 960), { entity: E(2), status: 0, lastRideMin: 1320 }], [{ entity: E(1), closed: false, closedWhy: W.Dark }]).parts,
            R.liftClock(row(0, 960), W.Dark, true), R.liftClock(row(0, 960), W.Dark, false, false, 615), R.liftClock(row(0, -1), W.Dark, false, false, -1)],
          [[BIND.entityId(E(1))], false, [{ kind: "closed", n: 1 }], { kind: "lastRide", min: 960 }, { kind: "opens", min: 615 }, null]);
        const dk = (dark, open, hint = 1) => ({ dark, unlitOpenMin: open, seasonHint: hint });
        eq("T-r279.2 trailNightMin: after sunset a trail without lights is closed for the night and a lit one is not; at night both; no daylight today = -1 for the unlit one; never by the dark in the closed season",
          [R.trailNightMin(false, dk(true, 540), false), R.trailNightMin(false, dk(true, 540), true), R.trailNightMin(false, dk(false, 540), false),
            R.trailNightMin(true, dk(true, 540), true), R.trailNightMin(true, dk(true, 610), false), R.trailNightMin(false, dk(true, -1), false),
            R.trailNightMin(true, dk(true, -1), true), R.trailNightMin(false, dk(true, 540, 7), false), R.trailNightMin(true, null, false)],
          [540, 0, 0, 540, 610, -1, 540, 0, 540]);
        {
          const csd = (f) => fs.readFileSync(path.join(srcDir, "..", "..", "SkiResortMod", "Systems", f), "utf8");
          const st = csd("SkiResortStatsSystem.cs"), hb = csd("SkiResortHubUISystem.cs"), tcs = fs.readFileSync(path.join(srcDir, "hub", "TodayCard.tsx"), "utf8");
          eq("T-r279.3 the sunset facts: set on every row with or without a score, hashed, written; the Today card shows the closing time or No daylight",
            [(st.match(/SetDaylight\(ref live\);/g) || []).length, st.includes("UnlitOpenMin = -1, UnlitCloseMin = -1,"),
              st.includes("h = Mix(h, (r.Dark ? 1u : 0u) | ((uint)(r.UnlitOpenMin + 1) << 1) | ((uint)(r.UnlitCloseMin + 1) << 16));"),
              ["dark", "unlitOpenMin", "unlitCloseMin"].every((n) => hb.includes('writer.PropertyName("' + n + '");')),
              tcs.includes("l.unlitCloseMin < 0 ? t(HUB_LOC.todayNoDaylight) : clockText(l.unlitCloseMin, twelve)")],
            [1, true, true, true, true]);
        }
        // the chairlifts held by "no open trail" at night (status Closed, why NoTrail) read the clock the tram does
        eq("T-r232.1 liftClock: a Closed lift with why NoTrail reads Opens / Last ride when the area is in its night hours; none by day, none without areaNight",
          [R.liftClock(row(5, 1260), W.NoTrail, false, true), R.liftClock(row(5, 1260), W.NoTrail, true, true), R.liftClock(row(5, 1260), W.NoTrail, false, false),
            R.liftClock(row(5, 1260), W.None, true, true), R.liftClock(row(5, 1260), W.Night, false, false), R.liftClock(row(1, 1260), W.NoTrail, false, true)],
          [{ kind: "opens", min: 540 }, { kind: "lastRide", min: 1260 }, null, null, { kind: "opens", min: 540 }, null]);
        const two = [{ entity: E(1), status: 0, lastRideMin: 975 }, { entity: E(2), status: 0, lastRideMin: 1260 }];
        const st = (cs) => R.areaLifts(two, cs);
        const run = (cs) => R.runningLiftIds(two, R.closedLiftIds(cs));
        const clk = (cs, rode) => R.todayClock(two, st(cs), run(cs), rode);
        eq("T-r122.4 todayClock: close = the latest of the lifts running now; last after rides today with none running; open before any ride at night; none otherwise",
          [clk([cnt(1, false, 0), cnt(2, false, 0)], true), clk([cnt(1, false, 0), cnt(2, true, 1)], true), clk([cnt(1, false, 7), cnt(2, false, 7)], true),
            clk([cnt(1, false, 7), cnt(2, false, 7)], false), clk([cnt(1, true, 1), cnt(2, true, 1)], false), R.todayClock([], { kind: "none" }, new Set(), true)],
          [{ kind: "close", min: 1260 }, { kind: "close", min: 975 }, { kind: "last", min: 1260 }, { kind: "open", min: 540 }, null, null]);
        const dayRules = fs.readFileSync(path.join(srcDir, "..", "..", "SkiResortMod", "Systems", "SkiDayRules.cs"), "utf8");
        eq("T-r122.6 NIGHT_CLOSE_MIN, the closing time that the texts of lit trails show, is C# SkiDayRules.NightCloseHour x 60",
          Number(/NightCloseHour = ([\d.]+)[,;]/.exec(dayRules)[1]) * 60, R.NIGHT_CLOSE_MIN);
        eq("T-r122.5 LIFTS_OPEN_MIN is C# SkiDayRules.LiftsOpenHour x 60; rodeToday reads the ledger's rides",
          [/LiftsOpenHour = 9\.0[,;]/.test(dayRules), R.LIFTS_OPEN_MIN === 9 * 60, R.rodeToday({ rides: 3 }), R.rodeToday({ rides: 0 }), R.rodeToday(null)],
          [true, true, true, false, false]);
        eq("T-r122.6 liftsCapacitySum: the total is the sum of the capacities the rows show; '–' rows (-1) add nothing; none -> -1",
          [R.liftsCapacitySum([{ capacityPerHour: 1800 }, { capacityPerHour: -1 }, { capacityPerHour: 1200.4 }]), R.liftsCapacitySum([{ capacityPerHour: -1 }]), R.liftsCapacitySum([])],
          [3000, -1, -1]);
        {   // E1 (r150): fractional rows. Per-row rounding read 3,003 while the C# area sum 3,001.8 reads 3,002 in the Overview
          const frac = [{ capacityPerHour: 1000.6 }, { capacityPerHour: 1000.6 }, { capacityPerHour: 1000.6 }, { capacityPerHour: -1 }];
          eq("T-r151.1 capacity: the Lifts view shows one number for fractional rows (the area sum, rounded once); no area row falls back to the rows' sum; none -> -1",
            [R.liftsCapacitySum(frac), R.areaCapacityShown(3001.8, frac), R.areaCapacityShown(3001.8, frac) === R.liftsCapacitySum(frac), R.areaCapacityShown(null, frac), R.areaCapacityShown(-1, frac), R.areaCapacityShown(undefined, [])],
            [3002, 3002, true, 3002, -1, -1]);
          const lt = fs.readFileSync(path.join(srcDir, "hub", "LiftTable.tsx"), "utf8"), lv = fs.readFileSync(path.join(srcDir, "hub", "LiftsView.tsx"), "utf8"), ov = fs.readFileSync(path.join(srcDir, "hub", "AttractionView.tsx"), "utf8");
          const tm = fs.readFileSync(path.join(srcDir, "hub", "TrailMap.tsx"), "utf8"), ex = fs.readFileSync(path.join(srcDir, "..", "..", "SkiResortMod", "Systems", "SkiResortHubUISystem.TrailMapExport.cs"), "utf8");
          eq("T-r151.2 the Overview and the Lifts view draw one capacity line (the lifts that take riders, the rated sum in its tooltip); Uphill capacity on the trail map and on the poster is the rated sum of every lift, and the poster's lift rows are rated too",
            [lv.includes("<CapacityLine row={row} lifts={lifts}") && ov.includes("<CapacityLine row={row} lifts={areaLifts}"),
              lt.includes("areaCapacityShown(row ? row.capacityPerHour : null, lifts)") && !/ratedPerHour|capacityPerHour/.test(ov) && !lv.includes("ratedPerHour"), tm.includes("capacity: row ? row.ratedPerHour : -1"),
              ex.includes("hasRow ? row.RatedPerHour : -1f") && ex.includes("found ? l.RatedPerHour : -1f") && !ex.includes("CapacityPerHour")], [true, true, true, true]);
        }
      }
      const ord = (ns) => R.trailListOrder(ns.map((n, i) => ({ number: n, k: i }))).map((r) => `${r.number}:${r.k}`);
      eq("T-r117.2 trailListOrder: numbered trails by number (7 before 10), unnumbered (cat tracks, 0) after in C#'s order; the view sorts with it",
        [ord([0, 1, 2, 3, 4, 0, 0, 5, 6, 0, 8, 9, 10, 7]), ord([]), ord([0, 0]),
          fs.readFileSync(path.join(srcDir, "hub", "RunsView.tsx"), "utf8").includes("trailListOrder(runsOf(runs, selected))")],
        [["1:1", "2:2", "3:3", "4:4", "5:7", "6:8", "7:13", "8:10", "9:11", "10:12", "0:0", "0:5", "0:6", "0:9"], [], ["0:0", "0:1"], true]);
      {
        const tr = (n, band, gradePct = 10, kind = 0, trailKind = 1) => ({ n, band, gradePct, kind, trailKind });
        const all = [tr(1, 2), tr(2, 1, 8), tr(3, 4), tr(4, 1, 22), tr(5, 2), tr(6, -1), tr(7, -2), tr(8, 1, 5, 4, 3), tr(9, 0), tr(10, 3)];
        const eu = (band, pct) => (band === 1 ? (pct >= 15 ? 2 : 1) : [0, 1, 3, 4, 5][band]);   // units.ts euClassOf
        const show = (euClass) => R.trailGroups(all, euClass).map((g) => `${g.id}${g.cat ? "c" : ""}:${g.rows.map((r) => r.n).join("+")}`);
        eq("T-groups.1 the trails by rating, the easiest first, being rated and unrateable after them, cat tracks last whatever they read; no empty group",
          [show(null), R.trailGroups([], null)], [["r0:9", "r1:2+4", "r2:1+5", "r3:10", "r4:3", "r7:6", "r8:7", "r9c:8"], []]);
        eq("T-groups.2 European grading: the Green band splits into green and blue pistes", show(eu), ["r0:9", "r1:2", "r2:4", "r3:1+5", "r4:10", "r5:3", "r7:6", "r8:7", "r9c:8"]);
        const st = fs.readFileSync(path.join(srcDir, "hub", "hubState.ts"), "utf8"), open = /trails: "([^"]+)"/.exec(st)[1].split(",");
        eq("T-groups.3 a short list starts with every group open", show(null).concat(show(eu)).map((s) => s.replace(/c?:.*/, "")).filter((id) => !open.includes(id)), []);
      }
      const runListSrc = fs.readFileSync(path.join(srcDir, "hub", "RunList.tsx"), "utf8");
      eq("T-r117.3 source facts: an on toggle off-season is on-but-idle with its why (guns: the out-of-season gun word; lights, groomed: their own)",
        [runListSrc.includes("g.idle ? styles.rowToggleIdle : styles.rowToggleOn"), runListSrc.includes("gunWhy === RUN_GUN_WHY.OutOfSeason"),
          runListSrc.includes("t(HUB_LOC.runLightsSeason)"), runListSrc.includes("t(HUB_LOC.runGroomedSeason)"), textOf("runLightsSeason"), textOf("runGroomedSeason")],
        [true, true, true, true, "Lights off: off-season", "Not groomed: off-season"]);
      const tilesTsx = fs.readFileSync(path.join(srcDir, "hub", "ViewTiles.tsx"), "utf8");
      const tableTsx = fs.readFileSync(path.join(srcDir, "hub", "LiftTable.tsx"), "utf8");
      const liftsViewTsx = fs.readFileSync(path.join(srcDir, "hub", "LiftsView.tsx"), "utf8");
      const todayCardTsx = fs.readFileSync(path.join(srcDir, "hub", "TodayCard.tsx"), "utf8");
      const runListTsx = fs.readFileSync(path.join(srcDir, "hub", "RunList.tsx"), "utf8");
      const hubUiCs = fs.readFileSync(path.join(csDir, "Systems", "SkiResortHubUISystem.cs"), "utf8");
      eq("T-haz.9 source facts: the tiles read runsTile / lt.open, the row reads liftRowShown with the Storm / Debris samples, Today reads closedLiftIds, a shut trail says Snow, C# writes both counts",
        [tilesTsx.includes("runsTile(row, l)") && tilesTsx.includes("value={lt.open}") && tilesTsx.includes("HUB_FMT.tileTipClosed"),
          tableTsx.includes("liftRowShown(row.status, why)") && liftsViewTsx.includes("[...LIFT_STATUS_TEXT, LIFT_ROW_STORM, LIFT_ROW_DEBRIS, HUB_LOC.liftServiceClosing]") && liftsViewTsx.includes("c.closedWhy > 0"),
          todayCardTsx.includes("closedLiftIds("), runListTsx.includes("(shut ? <LocText key=\"o\" entry={HUB_FMT.runOpenSnow}"),
          /writer\.PropertyName\("runsClosed"\);\s*writer\.Write\(r\.RunsClosed\);\s*writer\.PropertyName\("liftsClosed"\);\s*writer\.Write\(r\.LiftsClosed\);/.test(hubUiCs),
          textOf("tileTipClosed"), textOf("runOpenSnow")],
        [true, true, true, true, true, "Closed now: {N}", "Snow: {PCT} of the trail has at least {KEEP}"]);
      const lc = hsc[A + ", hazards lifts closed"];
      eq("T-haz.10 harness: the closures scenario reads 0 / 3 lifts and 2 / 4 trails (its open cat track is no trail); every live row carries both counts",
        [!!lc && R.liftsTile(lc.resorts[0], lc.resortLive[0]).open, !!lc && R.runsTile(lc.resorts[0], lc.resortLive[0]).open,
          Object.values(hsc).every((x) => !x.resortLive || x.resortLive.every((l) => typeof l.runsClosed === "number" && typeof l.liftsClosed === "number"))],
        [0, 2, true]);
      eq("T-haz.11 liftsPoweredTip: the Lifts tip's power line yields to Closed now; it shows liftsCounted only while no lift is closed, never on an unknown count; the tile reads it",
        [R.liftsPoweredTip({ liftRows: 3 }, { liftsComplete: 3, liftsCounted: 3, liftsClosed: 1 }),
          R.liftsPoweredTip({ liftRows: 3 }, { liftsComplete: 3, liftsCounted: 2, liftsClosed: 0 }),
          R.liftsPoweredTip({ liftRows: 3 }, { liftsComplete: 3, liftsCounted: 3, liftsClosed: -1 }),
          R.liftsPoweredTip({ liftRows: 3 }, { liftsComplete: 3, liftsCounted: -1, liftsClosed: 0 }), R.liftsPoweredTip({ liftRows: 3 }, null),
          !!lc && R.liftsPoweredTip(lc.resorts[0], lc.resortLive[0]),
          tilesTsx.includes("liftsPoweredTip(row, l)") && tilesTsx.includes("numArg(powered, Unit.Integer)") && !tilesTsx.includes("numArg(l.liftsCounted")],
        [null, 2, 3, null, null, null, true]);
    }
    // the harness data: its road rows keep lodgeParking's order, every row writes every field, no row in an area with no lodge, the empty scenario
    const sc = harnessWin.SkiScenarios;
    const base = sc["Ash Flat (runs, lifts, problems)"];
    const shape = "sign,lodge,item,number,name,road,seats,inside,skiers,fullest,fullestMin,sinceLoad,perMonth,lunchLink,lunches,lunchOn";
    const key = (e) => e.index + ":" + e.version;
    eq("T-seats.8 harness: every seat row has the one shape of BIND LodgeSeatRow (contract 82)",
      [...new Set(Object.values(sc).flatMap((x) => (x.lodgeSeats || []).map((r) => Object.keys(r).join(","))))], [shape]);
    eq("T-seats.9 harness: a sign's road rows list its lodges in lodgeParking's order",
      [...new Set(base.lodgeSeats.map((r) => key(r.sign)))].map((sg) => [base.lodgeSeats.filter((r) => key(r.sign) === sg && r.road).map((r) => key(r.lodge)).join(","),
        base.lodgeParking.filter((r) => key(r.sign) === sg).map((r) => key(r.lodge)).join(",")]).filter(([a, b]) => a !== b), []);
    eq("T-seats.10 harness: roadless lodges are listed (the Hut, the Summit), the second area has no row, and the empty scenario has none",
      [base.lodgeSeats.filter((r) => !r.road).map((r) => r.item), base.lodgeSeats.filter((r) => key(r.sign) === key(base.resorts[1].sign)).length,
        sc["Ash Flat (runs, lifts, problems), lodge seats empty"].lodgeSeats.length],
      [["lodgeHut", "lodgeSummit", "lodgeHut"], 0, 0]);
    eq("T-seats.11 harness: the summer scenario holds no skier at lunch; the unknown scenario holds seats and no count",
      [sc["Ash Flat (runs, lifts, problems), summer"].lodgeSeats.every((r) => r.skiers <= 0),
        sc["Ash Flat (runs, lifts, problems), lodge seats unknown"].lodgeSeats.every((r) => r.seats > 0 && r.inside === -1 && r.skiers === -1 && r.fullest === -1 && r.perMonth === -1)],
      [true, true]);
    const seatsTsx = read(path.join("hub", "LodgeSeats.tsx")), guestsTsx = read(path.join("hub", "GuestsView.tsx"));
    const bldTsx = read(path.join("hub", "BuildingsView.tsx"));
    eq("T-seats.12 r30: Guests keeps the area's seat total directly above the car spaces total, only with rows; each lodge's seat line is in its Buildings fold",
      [guestsTsx.indexOf("<SeatTotal ") > 0, guestsTsx.indexOf("<SeatTotal ") < guestsTsx.indexOf("HUB_FMT.guestsTipCarSpacesAll"), /seats\.length > 0 && <SeatTotal /.test(guestsTsx),
        /seats = seatRows\.filter\(\(r\) => sameEntity\(r\.sign, sign\)\)/.test(guestsTsx), guestsTsx.includes("<LodgeSeats "), guestsTsx.includes('id="parking"'),
        bldTsx.includes("<LodgeFold r={r} seat={seat} parking={parking}")],
      [true, true, true, true, false, false, true]);
    eq("T-seats.13 the lodge card draws its bar from lodgeBar, the value as '{N} of {SEATS}'; the Buildings row click flies to the building",
      [read(path.join("hub", "LodgeCard.tsx")).includes("bar = lodgeBar(f)"), seatsTsx.includes("HUB_FMT.seatsOf"), bldTsx.includes("hubTriggers.focusBuilding(r.building)")],
      [true, true, true]);
    const seatsCs = fs.readFileSync(path.join(csDir, "Systems", "SeatRules.cs"), "utf8");
    eq("T-seats.14 C# SeatRules counts the park visitor counter's month in 262,144 frames (vanilla's) and the hub contract is the same number in both (T351b: 82; T353a: 83; T352d: 84; T353b: 85; r12: 86; T355a: 87; T354c: 88; r15 hazfix: 89; T355c: 90; T352f: 91; r23 hub: 92; r25 hubbuild: 93; r29 objectactions: 94; r30 buildings: 95; r65 liftfeed: 96; r70 fixes: 97; r112 picking: 98; r113 drawconfirm: 99; r114 signs: 100; r143 people in line: 101; r152 season hold: 102; r154 lodge season: 103; r206 loose ends: 104; r228 park wait: 105; r229 night hours: 106; r247 cat track mode: 107; r254 open season + r257 lodge jobs + r255 trail tool checks: 108; r264 base areas: 109; r268 connect refused: 110; trail map areas: 111; r277 grooming sheds and pump houses: 113; r279 sunset: 114; r286 grooming demand: 115; r293 snowfall now and danger cause: 116; r295 lift reason: 117; r296 avalanche legend: 118; r304 even slope: 120; r310 lesson price: 123; r311 lesson demand: 124; r307 map slide line: 122; r301 art style: 125; worth of a day: 126; room without parking: 127; budgets: 128; out of time: 129; season months: 130; end of the season: 131; automatic pass price: 132; T-bar: 133; season report: 134; closed lift: 135; snow guns for all: 136; pumps before the purchase: 137; skier card: 138; lifts without power: 139; hidden hints: 140; small card: 141; motion: 142; build card: 143; several trails: 144; painted mountain: 145; opening guide: 146; lift in one act: 147; hotels and the building card: 148; avalanche morning: 149; resort stars: 150; trail tool: 151; mid station: 152; plans to pick from: 153; season goals and specialties: 154; what the stars need: 155; put aside for today: 270; news: 157; news seen: 158; trails without cat tracks: 159; avalanche cannons: 160; what fills a month: 161; climbs on foot: 163; Smooth rolls: 165; mid station at an angle: 166; snow load: 168; snow of an avalanche: 169; skier of a record: 172; trail rating: 173; Keep to: 174; regrade: 176; ski bus stop: 177; ski bus routes: 178; drop-off card: 181; r484 traffic jam: 182; short cards: 184)",
      [/MonthFrames = 262144\.0/.test(seatsCs), BIND.HUB_CONTRACT, new RegExp("HubContract = " + BIND.HUB_CONTRACT + ";").test(fs.readFileSync(path.join(csDir, "Systems", "SkiResortHubUISystem.cs"), "utf8"))],
      [true, 184, true]);
    // 1.1 T351b: the harness scenarios of the lunch break: a roadless linked row, a roadless unlinked row, the break off (header tip), the Today row
    const lunchSc = (n) => sc["Ash Flat (runs, lifts, problems), " + n];
    eq("T-seats.15 harness (T351b): roadless linked and roadless unlinked rows exist in the scenarios; the lunch off scenario turns every row off and has no lunches",
      [lunchSc("lodge seats roadless linked").lodgeSeats.filter((r) => !r.road).every((r) => r.lunchLink), lunchSc("lodge seats roadless unlinked").lodgeSeats.filter((r) => !r.road).every((r) => !r.lunchLink),
        R.seatsLunchOff(lunchSc("lodge seats lunch off").lodgeSeats), lunchSc("lodge seats lunch off").lodgeSeats.every((r) => r.lunches === 0),
        base.lodgeSeats.some((r) => !r.road && r.lunchLink) && base.lodgeSeats.some((r) => !r.road && !r.lunchLink)],
      [true, true, true, true, true]);
    const lunchRow = (s) => R.lunchesShown(s.lodgeSeats, s.skiDay.areas[0].sign);
    eq("T-seats.16 harness: the Today row shows with lunches, with the long lodge name, and before the first lunch; not with the break off",
      [lunchRow(base), lunchRow(lunchSc("today lunches long name")), lunchRow(lunchSc("today no lunches yet")), lunchRow(lunchSc("lodge seats lunch off")),
        lunchSc("today lunches long name").lodgeSeats.some((r) => r.lodge.index === lunchSc("today lunches long name").skiDay.areas[0].busiestLodge.index)],
      [true, true, true, false, true]);
  }

  // T-r29 (r29 objectactions, contract 94, DECISIONS 821): the lift's Edit and the trail's Closed. Edit opens THE lift tool through editLift and
  // closes it through liftLineToggle, lit only for the lift whose Edit opened it. Closed is a check box (ToggleAct) that sends !closed. A closed
  // trail reads Closed in its row (the state, the tooltip line, the memo) and on the map (C# sends openState Closed). Every harness run row
  // writes `closed` (the one-shape rule).
  {
    const rd = (...a) => fs.readFileSync(path.join(srcDir, ...a), "utf8");
    const liftsTsx = rd("hub", "LiftsView.tsx"), ridersTsx = rd("hub", "LiftRiders.tsx"), propsTsx = rd("hub", "RunPropControls.tsx"), listTsx = rd("hub", "RunList.tsx");
    const mapCs = fs.readFileSync(path.join(csDir, "Systems", "SkiResortHubUISystem.TrailMap.cs"), "utf8");
    eq("T-r29.1 Edit: editLift opens, liftLineToggle closes, lit only while the tool is on from this lift; every picked lift has it",
      [liftsTsx.includes("hubTriggers.editLift(focusedRow.entity, focusedRow.top)"), liftsTsx.includes("hubTriggers.liftLineToggle()"),
        liftsTsx.includes("liftTool.active && editing === focusedId"), liftsTsx.includes("<LiftDetail key={focusedId} row={focusedRow}"), ridersTsx.includes("<CardButtons edit={edit}")],
      [true, true, true, true, true]);
    eq("T-r29.1b Delete lift: every picked lift has it, with the row's own (entity, top), and only the second click sends it",
      [(ridersTsx.match(/<CardButtons /g) || []).length, /del=\{\{[^}]*onDelete: \(\) => hubTriggers\.deleteLift\(row\.entity, row\.top\) \}\}/.test(ridersTsx),
        /if \(!armed\) \{\s*setArmed\(true\);\s*return;/.test(rd("hub", "parts.tsx"))], [1, true, true]);
    eq("T-r29.2 Closed: a check box (ToggleAct) that sends !row.closed",
      [/close=\{\{ label: t\(HUB_LOC\.trailClose\)[^]*?setTrailClosed\(row\.entity, !row\.closed\)/.test(propsTsx), /\{close && <ToggleAct /.test(rd("hub", "CardRow.tsx"))], [true, true]);
    const cardRow = rd("hub", "CardRow.tsx"), at = ["{close && <ToggleAct", "{edit && <Act", "{children}", "{del && ("].map((s) => cardRow.indexOf(s, cardRow.indexOf("styles.cardButtons")));
    eq("T-one.1 the buttons of a card stand in one order, whatever it is the card of: Close, Edit, its own, Delete", [at.every((i, k) => i > 0 && (k === 0 || i > at[k - 1])),
      ["LiftRiders.tsx", "RunPropControls.tsx", "BuildingCard.tsx", "Operations.tsx"].map((f) => rd("hub", f).includes("<CardButtons"))], [true, [true, true, true, true]]);
    const css0 = rd("hub", "hub.module.scss").replace(/\r/g, "");
    eq("T-one.2 trails, lifts and buildings open in one box with one mark", [["RunsView.tsx", "LiftsView.tsx"].map((f) => rd("hub", f).includes("<CardRow ") && rd("hub", f).includes("useOpenCard(listRef, ")),
      ["RunList.tsx", "LiftTable.tsx", "BuildingsView.tsx"].map((f) => rd("hub", f).includes("<CardMark open={")), rd("hub", "BuildingsView.tsx").includes("styles.pagerGroup, open ? styles.cardOpen : styles.cardShut"), /\n\.pagerGroup \{/.test(css0)], [[true, true], [true, true, true], true, true]);
    eq("T-one.6 every class that a hub file names is in the stylesheet (cx drops one that is not, without a word)",
      fs.readdirSync(path.join(srcDir, "hub")).filter((f) => f.endsWith(".tsx")).flatMap((f) => [...new Set([...rd("hub", f).matchAll(/\bstyles\.(\w+)/g)].map((m) => m[1]))].filter((c) => !new RegExp("\\." + c + "\\b").test(css0)).map((c) => f + " " + c)), []);
    eq("T-one.7 a list knows the group of its open card and whether a tool's small card hides it; the same pick opens a folded group again", [
      rd("hub", "RunsView.tsx").includes("focused, focusedGroup, shown);") && rd("hub", "LiftsView.tsx").includes("focused, focusedPart, shown);"),
      rd("hub", "RunsView.tsx").includes("[focused, focusedGroup, foldView]") && rd("hub", "LiftsView.tsx").includes("[focused, focusedPart, foldView]"),
      (rd("hub", "HubPanel.tsx").match(/<(Runs|Lifts)View listRef=\{listRef\} shown=\{!card\} \/>/g) || []).length], [true, true, 2]);
    eq("T-one.3 a card comes into sight with the smallest move; one higher than the view starts at its row", [R.scrollToCard(0, 500, 100, 200), R.scrollToCard(0, 500, 450, 200), R.scrollToCard(300, 500, 100, 200), R.scrollToCard(50, 500, 100, 700), R.scrollToCard(-20, 500, 0, 100)],
      [0, 150, 100, 100, 0]);
    eq("T-one.4 a close keeps the rows in place; a row that had gone out at the top comes back in", [R.scrollAfterClose(300, 400), R.scrollAfterClose(300, 120), R.scrollAfterClose(0, 50), R.scrollAfterClose(10, -5)], [300, 120, 0, 0]);
    eq("T-r29.3 a closed trail reads Closed: the row state, the tooltip line, the memo, the map's openState from C#",
      [R.trailStateShown(2, true, 0) === 0, listTsx.includes("!!p.row.closed && p.t(HUB_LOC.trailClosed)"), listTsx.includes("sameFields(a, b, [\"row\", \"live\"])"),
        /mt\.OpenState = r\.Closed \? \(int\)RunOpenState\.Closed/.test(mapCs)],
      [true, true, true, true]);
    const rsc = harnessWin.SkiScenarios;
    const runRows = Object.values(rsc).flatMap((x) => x.runs || []);
    eq("T-r29.4 harness: every run row writes closed, the closed-trail scenarios close Trail 2 in its row and on the map",
      [runRows.every((r) => typeof r.closed === "boolean"), rsc["Ash Flat, no tool on, a closed trail"].runs.filter((r) => r.closed).map((r) => r.name).join(","),
        rsc["Trail map open, Ash Flat, a closed trail"].trailMap.trails.find((t) => t.entity.index === 202).openState],
      [true, "Trail 2", 0]);
  }

  // T-r47 (r45 check: an unfolded lift row would not collapse): a second click on the open lift row's header folds it (no camera fly), and a
  // view switch folds a picked lift (the Lifts view clears focused$ when it unmounts, as the Overview closes its Sync card). The harness
  // walk is `node tools/test-hub-layout.js --shots=<dir> --list=r47` (it prints the open block after each click).
  {
    // r99: the rows memoize on every field (sameFields: entities by index / version, the named props one level down); liftKey is the row id
    eq("T-r99.1 sameFields: every key, entities by value, nested props by field, a missing or extra key differs",
      [R.sameFields({ a: 1, e: E(3) }, { a: 1, e: E(3) }), R.sameFields({ a: 1, e: E(3) }, { a: 1, e: E(3, 2) }), R.sameFields({ a: 1 }, { a: 1, b: 2 }),
        R.sameFields({ a: 1, b: undefined }, { a: 1, c: undefined }), R.sameFields({ r: { x: 1, e: E(4) } }, { r: { x: 1, e: E(4) } }),
        R.sameFields({ r: { x: 1 } }, { r: { x: 1 } }, ["r"]), R.sameFields({ r: { x: 1 } }, { r: { x: 2 } }, ["r"]), R.sameFields({ r: undefined }, { r: undefined }, ["r"]),
        R.sameFields({ r: undefined }, { r: { x: 1 } }, ["r"]), R.sameFields(undefined, undefined), R.sameFields({ w: [1] }, { w: [1] })],
      [true, false, false, false, false, true, false, true, false, true, false]);
    eq("T-r99.2 liftKey: entity / top as index:version, Null for a missing top", [R.liftKey(E(3), E(5, 2)), R.liftKey(E(3), undefined)], ["3:1/5:2", "3:1/0:0"]);
    eq("T-r47.1 pickFolds: the open row folds, another row or no open row picks",
      [R.pickFolds("1:0/2:0", "1:0/2:0"), R.pickFolds("1:0/2:0", "3:0/4:0"), R.pickFolds("", "1:0/2:0"), R.pickFolds("", "")],
      [true, false, false, false]);
    const lv = fs.readFileSync(path.join(srcDir, "hub", "LiftsView.tsx"), "utf8");
    const between = (from, to) => { const i = lv.indexOf(from); const j = i < 0 ? -1 : lv.indexOf(to, i); return i < 0 || j < 0 ? "" : lv.slice(i, j); };
    const pick = between("const onPick = useCallback(", "useFalling(liftTool.active");
    const unmount = between("useEffect(() => () => {", "}, []);");
    const at = (s, x) => s.indexOf(x);
    eq("T-r47.2 LiftsView: onPick folds through pickFolds (NO_FOCUS, return) before it picks and flies; the unmount clears a lift focus",
      [at(pick, "pickFolds(") >= 0 && at(pick, "pickFolds(") < at(pick, "focused$.update(NO_FOCUS);") && at(pick, "focused$.update(NO_FOCUS);") < at(pick, "return;") &&
        at(pick, "return;") < at(pick, "hubTriggers.focusLift("),
        unmount.includes('if (focused$.value.kind === "lift") focused$.update(NO_FOCUS);'), unmount.includes("hubTriggers.ridersOpen(NULL_ENTITY);")],
      [true, true, true]);
  }

  // T-slot3 (1.1 r9/slot3-map, test slot 3 D and G): ONE number for summit, base and vertical, the hub's totals in the frame, the picture that
  // shrinks to the screen at every text scale, the compass N inside its disc, the Today card with the ledger off.
  {
    const rd = (...a) => fs.readFileSync(path.join(srcDir, ...a), "utf8");
    const rdCs = (f) => fs.readFileSync(path.join(csDir, "Systems", f), "utf8");
    const mapTsx = rd("hub", "TrailMap.tsx"), todayTsx = rd("hub", "TodayCard.tsx");
    const ash = { runs: 11, liftRows: 3, verticalM: 610 };
    eq("T-slot3.1 frame facts: trails = the hub's Runs total (cat tracks included), lifts = the hub's lift total (built or not), the heights the hub's Mountain values",
      [TM.frameFacts(ash, 5, 2010, 1400), TM.frameFacts(ash, -1, 2010, 1400).lifts, TM.frameFacts(ash, 2, 2010, 1400).lifts],
      [{ summitM: 2010, baseM: 1400, verticalM: 610, trails: 11, lifts: 5 }, 3, 3]);
    eq("T-slot3.2 no vertical or no summit: the three heights drop together (never a base the vertical does not match); no row: everything -1",
      [TM.frameFacts({ runs: 4, liftRows: 1, verticalM: -1 }, 1, 2010, 1400), TM.frameFacts(ash, 1, -1, 1400), TM.frameFacts(null, 1, 2010, 1400)],
      [{ summitM: -1, baseM: -1, verticalM: -1, trails: 4, lifts: 1 }, { summitM: -1, baseM: -1, verticalM: -1, trails: 11, lifts: 3 },
        { summitM: -1, baseM: -1, verticalM: -1, trails: -1, lifts: -1 }]);
    const ff = TM.frameFacts(ash, 5, 2010, 1400);
    eq("T-slot3.3 summit - base = vertical in the frame, and the facts go through mapFrame unchanged (trails and lifts cells, share bar set = Runs)",
      [ff.summitM - ff.baseM === ff.verticalM, /frameFacts\(row, live \? live\.liftsComplete : -1, map\.summitM \?\? -1, map\.baseM \?\? -1, units\.lengthImperial\)/.test(mapTsx),
        /trails: ff\.trails/.test(mapTsx) && /lifts: ff\.lifts/.test(mapTsx) && /verticalM: ff\.verticalM/.test(mapTsx)],
      [true, true, true]);
    // The map base is the base area (not the lowest trail point): the r120 poster read 2,976 - 1,761 = 1,215 beside a printed 1,223
    const ft = (m) => Math.round(m * 3.28084);
    const s1 = 907.1, b1 = 536.75;   // 2,976 ft and 1,761 ft
    const v1 = TM.frameVerticalM(s1, b1, true);
    eq("T-r122.9 frameVerticalM: the frame vertical is its own summit minus base in the shown whole unit (feet: 2,976 - 1,761 = 1,215); bad or inverted heights -1",
      [ft(s1), ft(b1), ft(v1), TM.frameVerticalM(907.4, 536.6, false), TM.frameVerticalM(-1, 3, true), TM.frameVerticalM(500, 600, false),
        TM.frameFacts({ runs: 11, liftRows: 3, verticalM: 372.8 }, 5, s1, b1, true).verticalM === v1, TM.FEET_PER_METER],
      [2976, 1761, 1215, 370, -1, -1, true, 3.28084]);
    // C#: one definition (ResortStats.SummitM / BaseM from RunHi / RunLo, the pair behind ResortRow.verticalM), the binding writes it unrounded,
    // the poster band's Trails, Lifts and Vertical cells read the hub's row
    const statsCs = rdCs("SkiResortStatsSystem.cs"), mapCs = rdCs("SkiResortHubUISystem.TrailMap.cs"), expCs = rdCs("SkiResortHubUISystem.TrailMapExport.cs");
    eq("T-slot3.5 C#: ResortStats.SummitM / BaseM are RunHi / RunLo (one definition with VerticalM), the map's summit is never below a listed trail's top (PosterRules.SummitOf), it sends them unrounded, the poster's vertical is summit minus base",
      [/SummitM = a\.RunVerticalM >= 0f \? a\.RunHi : float\.NaN/.test(statsCs), /BaseM = a\.RunVerticalM >= 0f \? a\.RunLo : float\.NaN/.test(statsCs),
        /m_MapTopM = PosterRules\.SummitOf\(rs\.SummitM, m_MapTrailFacts\)/.test(mapCs) && /m_MapLowM = rs\.BaseM/.test(mapCs), /writer\.PropertyName\("summitM"\);[^\n]*\n\s*writer\.Write\(Fin\(m_MapTopM\)\)/.test(mapCs) || /Fin\(m_MapTopM\)/.test(mapCs),
        /int trailsTotal = hasRow \? math\.max\(0, row\.Runs - row\.CatTracks\) : pistes;/.test(expCs), /int liftsTotal = hasRow \? math\.max\(row\.LiftRows, math\.max\(0, liftsComplete\)\) : 0;/.test(expCs),
        /vertical = PosterRules\.VerticalOf\(m_MapTopM, m_MapBaseM, /.test(expCs) && /longest = PosterRules\.LongestOf\(m_MapTrailFacts\)/.test(expCs)],
      [true, true, true, true, true, true, true]);
    eq("T-slot3.5b C#: the hub contract is the same number in both, 81 or later (the map's summitM / baseM keep their shape, only their meaning is the hub's)",
      [BIND.HUB_CONTRACT >= 81, new RegExp("HubContract = " + BIND.HUB_CONTRACT + ";").test(rdCs("SkiResortHubUISystem.cs"))], [true, true]);
    // T353b (contract 85): slot 6 fix (a grading scheme or unit switch with the map open repainted nothing: the map signature lacked both)
    {
      const placesCs = rdCs("PanoramaPlaces.cs"), hubPlacesCs = rdCs("SkiResortHubUISystem.TrailMapPlaces.cs");
      const sigCall = (mapCs.match(/long sig = PanoramaPlaces\.MapSignature\(([\s\S]*?)\);/) || [])[1] || "";
      eq("T353b.1 PushTrailMap's signature holds the grading scheme, the unit setting, the places scan and the parking groups (slot 6)",
        [sigCall.includes("(int)DisplayState.Scheme"), sigCall.includes("DisplayState.Packed"), sigCall.includes("PlacesRevisionForMap"), sigCall.includes("ParkingRevisionForMap"),
          placesCs.includes("h = MixInt(h, scheme);") && placesCs.includes("h = MixInt(h, units);")], [true, true, true, true, true]);
      eq("T353b.2 C# writes places, the painted view's fields, lotSpaces and streetSpaces every time (one shape), the fallback has them",
        ["places", "panoAreas", "panoNames", "panoBusy", "panoArea", "panoWanted", "panoMask", "panoCanEdit", "panoEdited", "panoStyle", "exportList", "lotSpaces", "streetSpaces"].map((k) => mapCs.includes('writer.PropertyName("' + k + '");') && k in BIND.FALLBACK.trailMap),
        Array(13).fill(true));
      const rowFields = (hubPlacesCs.match(/TypeBegin\("SkiResortMod\.TrailMapPlace"\);([\s\S]*?)TypeEnd/) || ["", ""])[1].match(/PropertyName\("(\w+)"\)/g) || [];
      eq("T353b.3 TrailMapPlace: C# writes exactly the TS fields in order (x, y, facts, spaces, members, kind, rank)",
        rowFields.map((p) => p.slice(14, -2)), ["x", "y", "facts", "spaces", "members", "kind", "rank"]);
      const csConst = (name) => { const m = placesCs.match(new RegExp("\\b" + name + " = (\\d+)")); return m ? +m[1] : null; };
      eq("T353b.4 TRAIL_MAP_FACT / _PLACE_KIND / _PLACE_RANK equal C# PanoramaPlaces",
        [Object.entries(BIND.TRAIL_MAP_FACT).every(([k, v]) => csConst("Fact" + k) === v),
          Object.entries(BIND.TRAIL_MAP_PLACE_KIND).every(([k, v]) => csConst("Kind" + k) === v),
          Object.entries(BIND.TRAIL_MAP_PLACE_RANK).every(([k, v]) => csConst("Rank" + k) === v)], [true, true, true]);
    }
    // the picture's side: the panel fits the screen at every text scale 1.0 .. 1.5 at 1080 and 2160 (the screen height in rem; the harness measures the real
    // values at 1080, 1440 and 2160, here the formula's bounds)
    const lays = [{ legendRows: 3, moreLines: 0 }, { legendRows: 5, moreLines: 2 }];
    const sides = [];
    for (const view of [900, 1040, 1080, 1440, 2160]) for (const f of [1, 1.25, 1.5]) for (const lay of lays) sides.push([view, f, lay, TM.mapSideRem(view, f, lay)]);
    const fitsAll = sides.every(([view, f, lay, sd]) => sd >= TM.MAP_SIDE_MIN_REM && sd <= TM.MAP_SIDE_REM
      && (sd === TM.MAP_SIDE_MIN_REM || sd + TM.MAP_PANEL_MARGIN_REM + TM.mapPanelOtherRem(f, lay) <= view + 1));
    eq("T-slot3.6 mapSideRem: between the minimum and 520, and (above the minimum) side + the panel's other parts fit the panel's cap at every text scale and layout",
      [fitsAll, TM.mapSideRem(2160, 1.5, lays[0]), TM.mapSideRem(0, 1.5, lays[1]),
        TM.mapSideRem(1200, 1.5, lays[1]) < TM.mapSideRem(1200, 1, lays[1]), TM.mapSideRem(1080, 1.5, lays[0]) > TM.mapSideRem(1080, 1.5, lays[1])], [true, 520, 520, true, true]);
    const sp = TM.mapStackParts(1, lays[0]);
    eq("T-slot3.6b the stack's formula is the CSS: rem + em + 74 rem * s (TrailMap.tsx's inline height from mapStackParts, the .mapStack fallback = text scale 1, side 520, 3 legend rows, no count line)",
      [mapTsx.includes("mapStackHeightCss(parts, tscale, sbs ? 0 : side)"),
        rd("hub", "hub.module.scss").includes(`calc(${Math.round(sp.rem + 520 + sp.em * TM.xsFontRem(1))}rem + ${sp.fsRem}rem * var(--fontScale))`)],
      [true, true]);
    const scssR = rd("hub", "hub.module.scss").replace(/\/\/[^\n]*/g, "").replace(/\/\*[\s\S]*?\*\//g, "");
    // r11 map-fit (test slot 5 G2): the stack's height has NO em. Gameface resolved the em of this one height against the parent's font size
    // (16 rem, not the stack's 12): 36 rem too tall at text scale 1.0. mapStackHeightCss turns the em into rem with xsFontRem.
    {
      const css = [1, 1.25, 1.5].map((f) => TM.mapStackHeightCss(TM.mapStackParts(f, lays[1], true), f, 480));
      const remOf = (c) => parseFloat(c.match(/^calc\(([0-9.]+)rem/)[1]);
      eq("T-r11.1 mapStackHeightCss: no em unit, rem + fsRem * var(--fontScale), and the rem part is partsRem less the text-scale part (1.0: 12 rem to the em)",
        [css.every((c) => !/[0-9.]em\b/.test(c)), css.every((c) => /^calc\([0-9.]+rem \+ 74rem \* var\(--fontScale\)\)$/.test(c)),
          [1, 1.25, 1.5].map((f, i) => Math.abs(remOf(css[i]) + 74 * f - 480 - TM.partsRem(TM.mapStackParts(f, lays[1], true), f)) < 0.02), TM.xsFontRem(1)],
        [true, true, [true, true, true], 12]);
      eq("T-r11.1b TrailMap.tsx and the scss fallback carry no em in the stack's height", [!/\$\{Math\.round\(parts\.em/.test(mapTsx), !/\.mapStack \{[^}]*height: calc\([^;]*[0-9.]em\b/.test(scssR)], [true, true]);
    }
    // r9 slot3-map lead review: the stats take two columns above text scale 1.05, the legend flows by width, no empty row
    const words = [4, 14, 14, 12, 7, 6, 4, 9, 4, 6, 11, 11];
    eq("T-slot3.10 stats: four columns up to 1.05, three above it (three rows, 2.4 em a row); the legend's rows hold every item, none empty, more rows at a larger scale",
      [[1, 1.05, 1.25, 1.5].map(TM.mapStatCols), [1, 1.5].map(TM.mapStatRows), TM.mapStatRowEm(1.5),
        [1, 1.25, 1.5].map((f) => TM.legendRows(words, f)).map((r) => [r.reduce((x, y) => x + y, 0), r.every((n) => n > 0)]), TM.legendRows([], 1.5),
        TM.legendRows(words, 1).length <= TM.legendRows(words, 1.25).length && TM.legendRows(words, 1.25).length <= TM.legendRows(words, 1.5).length && TM.legendRows(words, 1.5).length > TM.legendRows(words, 1).length],
      [[4, 4, 3, 3], [2, 3], 2.4, [[12, true], [12, true], [12, true]], [], true]);    eq("T-slot3.11 TrailMap.tsx lays out from those rules: the Legend gets the rows, the Frame the columns, the count lines are one box each and only when not zero",
      [mapTsx.includes("legendRows(legendChars"), mapTsx.includes("cols={sbs ? MAP_COL_STAT_COLS : mapStatCols(tscale)}"), mapTsx.includes("const moreBlock = moreLines > 0 ?"), mapTsx.includes("{unnamed > 0 && <div className={styles.mapMoreItem}>")],
      [true, true, true, true]);
    // r10 map-fill: no dead bars, no empty band. The note takes its lines only while it shows (the cap keeps reserving them), and the panel goes side
    // by side exactly when the stacked layout would shrink the picture.
    const lyNote = { legendRows: 4, moreLines: 1 };
    const withNote = TM.mapStackParts(1.5, lyNote, true), noNote = TM.mapStackParts(1.5, lyNote, false);
    eq("T-r10.1 mapStackParts: the note's 3.4 em only with a note; mapSideRem reserves it (the default), so the picture never changes size when a note appears",
      [Math.round((withNote.em - noNote.em) * 100) / 100, withNote.rem === noNote.rem, TM.mapStackParts(1.5, lyNote).em === withNote.em, TM.mapSideRem(1080, 1.5, lyNote) === TM.mapSideRem(1080, 1.5, lyNote)],
      [TM.NOTE_EM, true, true, true]);
    const L3 = { legendRows: 3, moreLines: 0 };
    const sbsAt = [[1080, 1], [1080, 1.25], [1080, 1.5], [2160, 1.5], [500, 1.5]].map(([v, f]) => TM.mapSideBySide(v, f, L3, { legendRows: 5, moreLines: 0 }));
    eq("T-r10.2 the layout is side by side only when the stacked picture would shrink and the side-by-side one fits (never at an unknown screen)",
      [sbsAt, TM.mapSideBySide(0, 1.5, L3, L3)], [[false, true, true, false, false], false]);
    const sbsBad = [];
    let sbsOn = 0;
    for (const view of [700, 800, 900, 1080, 1440]) for (const f of [1.1, 1.25, 1.5]) for (const ly of [{ legendRows: 5, moreLines: 2 }, { legendRows: 4, moreLines: 0 }]) {
      if (!TM.mapSideBySide(view, f, L3, ly)) continue;
      sbsOn++;
      const need = TM.mapSbsHeightRem(f, ly, false) + TM.mapHeaderRem(f) + TM.MAP_PANEL_MARGIN_REM;
      if (need > view + 1 || TM.mapSbsHeightRem(f, ly, false) > TM.mapSbsHeightRem(f, ly, true)) sbsBad.push([view, f, ly.legendRows, Math.round(need)]);
    }
    const sbsFits = sbsBad.length === 0 && sbsOn > 0;
    eq("T-r10.3 side by side: the taller column plus the header fits the panel cap at every screen and text scale (the note is a plate on the picture) " + JSON.stringify(sbsBad), [sbsFits, TM.MAP_COL_STAT_COLS, TM.mapColStatRows()], [true, 2, 4]);
    eq("T-r10.4 TrailMap.tsx: two columns in one stack, the facts column keeps the Save as picture block, the note renders only with text, no fitText clip on the button",
      [mapTsx.includes("sbs && styles.mapStackSbs"), mapTsx.includes("styles.mapExportBlock") && mapTsx.includes("mapSbsPlace(tscale, lay)"), mapTsx.includes("if (!can || !exportNoteVisible(note, oldKey === key ? EXPORT_NOTE_MS : 0)) return null;"),
        !/styles.mapExportButton, styles.fitText/.test(mapTsx), mapTsx.includes("mapSideBySide(viewRem, tscale")], [true, true, true, true, true]);
    // r11 map-fit (slot 5 G3): both columns start at the top; the two movable blocks go where the columns end up closest in height, so neither shows a band
    {
      const cases = [];
      for (const f of [1.25, 1.5]) for (const ly of [{ legendRows: 5, moreLines: 1 }, { legendRows: 4, moreLines: 0 }, { legendRows: 7, moreLines: 2 }, { legendRows: 3, moreLines: 0 }]) {
        const pl = TM.mapSbsPlace(f, ly);
        const more = TM.mapSbsMoreParts(ly), exp = TM.mapSbsExportParts(false);
        const col = (right) => {
          let l = TM.mapSbsPicParts(ly), r = TM.mapSbsFactsParts(ly);
          if (pl.moreRight) r = TM.partsAdd(r, more); else l = TM.partsAdd(l, more);
          if (pl.exportRight) r = TM.partsAdd(r, exp); else l = TM.partsAdd(l, exp);
          return TM.partsRem(right ? r : l, f);
        };
        const best = Math.abs(col(true) - col(false));
        // no other pairing is closer (by more than the 0.5 rem tolerance)
        const rowR = TM.xsFontRem(f) * TM.MAP_SBS_ROW_EM;
        const all = [[false, true], [true, true], [false, false], [true, false]].filter(([er, mr]) => ly.moreLines > 0 || mr).map(([er, mr]) => {
          let l = TM.mapSbsPicParts(ly), r = TM.mapSbsFactsParts(ly);
          if (mr) r = TM.partsAdd(r, more); else l = TM.partsAdd(l, more);
          if (er) r = TM.partsAdd(r, exp); else l = TM.partsAdd(l, exp);
          return TM.partsRem(r, f) - TM.partsRem(l, f);
        });
        // r12: closest among the pairings without a band under the picture (all of them when none is)
        const free = all.filter((d) => d <= rowR);
        const others = (free.length > 0 ? free : all).map(Math.abs);
        cases.push(others.every((d) => best <= d + 0.5));
        if (ly.moreLines === 0) cases.push(pl.moreRight === true);
        cases.push(TM.mapSbsHeightRem(f, ly, false) === Math.max(col(true), col(false)));
      }
      eq("T-r11.2 mapSbsPlace: the pairing leaves the columns closest in height (among those without a band under the picture), count lines stay right when there are none, the stack is the taller column", cases.every(Boolean), true);
      // r12 (slot 7, the European legend at 1.5 left a 75 px band under the picture): the picture column cannot spread a difference, the facts
      // column can; so when any pairing leaves the facts column at most one text row taller, the chosen one does too
      const bandBad = [];
      for (const f of [1, 1.25, 1.5]) for (let lr = 1; lr <= 14; lr++) for (let ml = 0; ml <= 2; ml++) {
        const ly = { legendRows: lr, moreLines: ml };
        const row = TM.xsFontRem(f) * TM.MAP_SBS_ROW_EM;
        const more = TM.mapSbsMoreParts(ly), exp = TM.mapSbsExportParts(false);
        const over = (er, mr) => {
          let l = TM.mapSbsPicParts(ly), r = TM.mapSbsFactsParts(ly);
          if (mr) r = TM.partsAdd(r, more); else l = TM.partsAdd(l, more);
          if (er) r = TM.partsAdd(r, exp); else l = TM.partsAdd(l, exp);
          return TM.partsRem(r, f) - TM.partsRem(l, f);
        };
        const any = [[false, true], [true, true], [false, false], [true, false]].filter(([, mr]) => ml > 0 || mr).some(([er, mr]) => over(er, mr) <= row);
        const pl = TM.mapSbsPlace(f, ly);
        if (any && over(pl.exportRight, pl.moreRight) > row) bandBad.push([f, lr, ml]);
      }
      eq("T-r11.2b mapSbsPlace: no empty band under the picture when a pairing avoids it (r12, the European legend at 1.5) " + JSON.stringify(bandBad), bandBad.length, 0);
      // r13 batch 4: the North American legend lists only the bands present (naBandsShown, twin of C# PosterRules.NaBandsShown, PanoramaBatch PT-nakey)
      eq("T-r13.1 naBandsShown: green + black lists Easy and Most difficult; no rated trail or no counts: all four; flat never; the panel passes it in North American grading",
        [U.naBandsShown([5, 3, 0, 2, 0]), U.naBandsShown([4, 0, 0, 0, 0]), U.naBandsShown([]), U.euClassesShown([0, 1, 0, 0, 2, 0]),
          /naShown: eu \? undefined : naBandsShown\(row \? bands : \[\]\)/.test(mapTsx), /PosterRules\.NaBandsShown\(hasRow, row\.Green, row\.Blue, row\.Black, row\.DoubleBlack\)/.test(
            fs.readFileSync(path.join(csDir, "Systems", "SkiResortHubUISystem.TrailMapExport.cs"), "utf8"))],
        [[false, true, false, true, false], [false, true, true, true, true], [false, true, true, true, true], [false, true, false, false, true, false], true, true]);
      eq("T-r11.3 the picture column starts at the top: .mapPicColSbs flex-start, no .mapPicColMid centering, the movable blocks pinned low in .mapPicLow",
        [/\.mapPicColSbs \{[^}]*justify-content: flex-start/.test(scssR), !/mapPicColMid/.test(scssR) && !/mapPicColMid/.test(mapTsx), /\.mapPicLow \{[^}]*margin-top: auto/.test(scssR), mapTsx.includes("styles.mapPicLow")], [true, true, true, true]);
    }
    // r11 map-fit (slot 5): a Plan label's width estimate uses the game's XS font ratio (24.9 rem at 1.5, 12 at 1.0), not the text scale (1.5)
    eq("T-r11.4 label chips estimate with the XS font ratio: 1.0 -> 1, 1.5 -> 2.075 (the slot 5 labels were cut at the picture's right edge at 1.5)",
      [TM.xsFontRem(1) / 12, Math.round(TM.xsFontRem(1.5) / 12 * 1000) / 1000, mapTsx.includes("const fs = xsFontRem(textScale()) / 12;")], [1, 2.075, true]);
    // r11 map-fit item 8: trail and cat track lines are drawn smoothed (Chaikin, ends pinned). A Corwen-like fixture: 120 seeded switchback lines whose
    // corners turn up to 61 degrees (the Corwen source's sharpest) with segment lengths varying by 1 to 2.
    {
      let seed = 12345;
      const rnd = () => { seed = (seed * 1103515245 + 12345) & 0x7fffffff; return seed / 0x7fffffff; };
      const lines = [];
      for (let k = 0; k < 120; k++) {
        const pts = [100 + rnd() * 800, 100 + rnd() * 800];
        let ang = rnd() * 6.28;
        const n = 6 + Math.floor(rnd() * 14);
        for (let i = 0; i < n; i++) {
          const len = 20 + rnd() * 20;
          pts.push(pts[pts.length - 2] + Math.cos(ang) * len, pts[pts.length - 1] + Math.sin(ang) * len);
          ang += (rnd() < 0.5 ? -1 : 1) * (0.3 + rnd() * 0.76);   // 17 to 61 degrees
        }
        lines.push(pts);
      }
      const maxTurn = (pts) => {
        let m = 0;
        for (let i = 2; i + 3 < pts.length; i += 2) {
          const a1 = Math.atan2(pts[i + 1] - pts[i - 1], pts[i] - pts[i - 2]), a2 = Math.atan2(pts[i + 3] - pts[i + 1], pts[i + 2] - pts[i]);
          let d = Math.abs(a2 - a1); if (d > Math.PI) d = 2 * Math.PI - d;
          m = Math.max(m, d * 180 / Math.PI);
        }
        return m;
      };
      const sm = lines.map((l) => TM.smoothLine(l));
      const before = Math.max(...lines.map(maxTurn)), after = Math.max(...sm.map(maxTurn));
      eq("T-r11.5 smoothLine: no corner turns over 20 degrees (sources up to 61), both end points exactly unchanged, more points",
        [before > 55, after <= 20, sm.every((p, i) => p[0] === lines[i][0] && p[1] === lines[i][1] && p[p.length - 2] === lines[i][lines[i].length - 2] && p[p.length - 1] === lines[i][lines[i].length - 1]), sm.every((p, i) => p.length > lines[i].length)],
        [true, true, true, true]);
      const straight = [0, 0, 100, 0, 200, 0, 300, 0];
      const big = []; for (let i = 0; i < 700; i++) big.push(i * 3, (i % 2) * 5);
      eq("T-r11.6 smoothLine: a straight line stays straight, two points and a short line pass through, a very long line is capped (no growth past the cap), never NaN",
        [TM.smoothLine(straight).every((v, i) => (i % 2 === 1 ? v === 0 : true)), TM.smoothLine([1, 2, 3, 4]).join(), TM.smoothLine([]).length, TM.smoothLine(big).length === big.length || TM.smoothLine(big).length <= TM.MAP_SMOOTH_MAX_PTS * 2, sm.every((p) => p.every(Number.isFinite))],
        [true, "1,2,3,4", 0, true, true]);
      eq("T-r11.7 TrailMap.tsx smooths the spines only (lifts are drawn from their own ends): trailsS feeds the lines, the names and the label lines",
        [mapTsx.includes("isSpine(r.trailKind, r.loop) ? { ...r, pts: smoothLine(r.pts) } : r"), mapTsx.includes("planLabels({ trails: trailsS,") && rd("hub", "trailMapRules.ts").includes("...p.trails.map((r, i) => {"), !mapTsx.includes("smoothLine(l.")], [true, true, true]);
    }
    const nr = TM.panoCompassNReach();
    eq("T-slot3.7 compass: the N glyph stays inside the disc at every turn (farthest corner at least 2 rem inside the inner radius), the poster's N too",
      [nr.reach <= nr.inner - 2, Math.round(nr.reach * 10) / 10, nr.inner], [true, 13.5, 17]);
    // Today card (item 5): ledger rows dash with the ledger off, Lifts and Last ride keep their values; New snow is held back with the ledger
    const rep = { known: true, summitNew24Cm: 12 };
    eq("T-slot3.8 todayNewSnowCm: the snow report's number with the ledger, the dash (-1) without it, and for an unknown or empty report",
      [R.todayNewSnowCm({ newSnowCm: 21 }, rep), R.todayNewSnowCm(null, rep), R.todayNewSnowCm({ newSnowCm: 21 }, { known: false, summitNew24Cm: 12 }),
        R.todayNewSnowCm({ newSnowCm: 21 }, null), R.todayNewSnowCm({ newSnowCm: 21 }, { known: true, summitNew24Cm: -1 })], [12, -1, -1, -1, -1]);
    eq("T-slot3.9 TodayCard: the events section shows the dash with no ledger row and 'Nothing unusual' only with one; Lifts and Last ride read the lift rows",
      [/\{!a && <div className=\{styles\.todayEvent\}>/.test(todayTsx), /\{!!a && events\.rows\.length === 0/.test(todayTsx), todayTsx.includes("todayNewSnowCm(a, report)"),
        /todayLifts\(/.test(todayTsx) && /todayClock\(/.test(todayTsx)], [true, true, true, true]);
  }

  // T353c: the place pictograms. PICTO-twin: the glyph table in C# (PosterPictos.cs) and TS (trailMapRules.ts) is the same numbers between
  // the PICTO-SHAPES markers, with the same colors and shares; the rows, the merge order, the badge placement, the slot 6 note timer.
  {
    const csP = fs.readFileSync(path.join(csDir, "Systems", "PosterPictos.cs"), "utf8");
    const tsP = fs.readFileSync(path.join(srcDir, "hub", "trailMapRules.ts"), "utf8");
    const nums = (src) => {
      const a = src.indexOf("PICTO-SHAPES-BEGIN"), b = src.indexOf("PICTO-SHAPES-END");
      if (a < 0 || b < 0) return [];
      return src.slice(src.indexOf("\n", a) + 1, b).split("\n").filter((l) => !/^\s*\/\//.test(l)).join(" ")
        .split(",").map((x) => x.trim().replace(/f$/, "")).filter((x) => x !== "").map(Number);
    };
    const cn = nums(csP), tn = nums(tsP);
    const same = cn.length > 100 && cn.length === tn.length && cn.every((v, i) => Math.abs(v - tn[i]) < 1e-6);
    eq("T-picto.1 PICTO-twin: the C# and TS glyph tables hold the same numbers (" + cn.length + " vs " + tn.length + "), 11 glyphs, each ends with 0",
      [same, TM.pictoStarts().length, TM.PICTO_SHAPES[TM.PICTO_SHAPES.length - 1]], [true, 11, 0]);
    const csNum = (name) => { const m = csP.match(new RegExp("\\b" + name + "\\s*=\\s*([0-9.]+)f?")); return m ? Number(m[1]) : NaN; };
    eq("T-picto.2 PICTO-twin: the shares and the caps match C# Pictos",
      [csNum("GapShare"), csNum("CornerShare"), csNum("GlyphShare"), csNum("KeylineShare"), csNum("OffsetShare"), csNum("RingShare"), csNum("LeaderShare"), csNum("RowMax"), csNum("PlanRows"), csNum("PlanLots")],
      [TM.PICTO_GAP_SHARE, TM.PICTO_CORNER_SHARE, TM.PICTO_GLYPH_SHARE, TM.PICTO_KEYLINE_SHARE, TM.PICTO_OFFSET_SHARE, TM.PICTO_RING_SHARE, TM.PICTO_LEADER_SHARE, TM.PICTO_ROW_MAX, TM.PICTO_PLAN_ROWS, TM.PICTO_PLAN_LOTS]);
    const rgb = (src, name) => { const m = src.match(new RegExp(name + "\\s*=\\s*new float3\\((\\d+),\\s*(\\d+),\\s*(\\d+)")); return m ? `rgb(${m[1]},${m[2]},${m[3]})` : "?"; };
    eq("T-picto.3 PICTO-twin: the badge colors match C# (ink, first aid green, parking and medical blue); first aid is never red",
      [rgb(csP, "Ink"), rgb(csP, "Aid"), rgb(csP, "Blue"), TM.pictoBg(TM.PICTO.FirstAid), TM.pictoBg(TM.PICTO.Parking), TM.pictoBg(TM.PICTO.Food)],
      [TM.PICTO_BG[0], TM.PICTO_BG[1], TM.PICTO_BG[2], 1, 2, 0]);
    eq("T-picto.4 pictoIds: building facts in bit order, at most 5; a lot is one P badge, a paid lot P$",
      [TM.pictoIds(1 | 2 | 128), TM.pictoIds(511).length, TM.pictoIds(512), TM.pictoIds(512 | 1024), TM.pictoIds(0)],
      [[0, 1, 7], 5, [TM.PICTO.Parking], [TM.PICTO.PaidParking], []]);
    const row = (x, y, facts) => ({ x, y, facts, spaces: 0, members: 1, kind: 0, rank: 0 });
    const many = Array.from({ length: 14 }, (_, i) => row(40 + (i % 7) * 140, 200 + Math.floor(i / 7) * 400, 2));
    // The base names on the Plan: under the outline first, off boxes, off lines when a spot allows it, left out without a free spot
    const ring = (x, y, r) => [[x - r, y, x, y - r, x + r, y, x, y + r, x - r, y]];
    const b1 = { entity: { index: 1, version: 1 }, name: "Main base", lines: ring(500, 500, 80) };
    const bn = (bases, boxes, lines) => TM.planBaseNames(bases, boxes, lines, 1);
    const plain = bn([b1], [], [])[0];
    const under = { x: 380, y: 582, w: 240, h: 60 };
    const boxed = bn([b1], [under], [])[0], lined = bn([b1], [], [[0, 595, 1000, 595]])[0];
    eq("T-base.1 planBaseNames: centered under the outline; above it when a name or a line is there; two bases on one spot keep apart",
      [Math.abs(plain.x + plain.w / 2 - 500) < 0.01, plain.y > 580, boxed.y < 420, lined.y < 420, (([p0, p1]) => p0.y !== p1.y || Math.abs(p0.x - p1.x) >= p0.w)(bn([b1, b1], [], []))],
      [true, true, true, true, true]);
    eq("T-base.2 planBaseNames: over a line rather than not at all; none on a full map, without a name or without an outline",
      [bn([b1], [], [[0, 595, 1000, 595], [0, 405, 1000, 405], [0, 500, 1000, 500], [0, 410, 1000, 410]]).length, bn([b1], [{ x: 0, y: 0, w: 1000, h: 1000 }], []).length,
        bn([{ ...b1, name: "" }], [], []).length, bn([{ ...b1, lines: [] }], [], []).length], [1, 0, 0, 0]);
    eq("T-base.3 planDropped: a named base without a spot counts, a nameless one does not",
      [TM.planDropped([], [], [], true, [b1, b1, { ...b1, name: "" }], 1), TM.planDropped([], [], [], true, [b1], 1), TM.planDropped([], [], [], true)], [1, 0, 0]);
    const pl = TM.planBadges(many, [], []);
    const over = (a, b) => Math.abs(a.x - b.x) * 2 < a.w + b.w && Math.abs(a.y - b.y) * 2 < a.h + b.h;
    eq("T-picto.5 planBadges: at most PICTO_PLAN_ROWS building rows, no two rows overlap, every row inside the map",
      [pl.length, pl.some((a, i) => pl.some((b, j) => i < j && over(a, b))), pl.every((b) => b.x - b.w / 2 >= 0 && b.y - b.h / 2 >= 0 && b.x + b.w / 2 <= 1000 && b.y + b.h / 2 <= 1000)],
      [TM.PICTO_PLAN_ROWS, false, true]);
    const line = [0, 500, 1000, 500];
    const nl = TM.planBadges([row(500, 520, 2)], [{ x: 440, y: 400, w: 120, h: 60 }], [line]);
    eq("T-picto.6 planBadges: a row keeps off a name box and off a drawn line (it moves around its place or drops)",
      [nl.every((b) => !TM.lineHitsRect(line, { x: b.x - b.w / 2, y: b.y - b.h / 2, w: b.w, h: b.h }) && !(b.x + b.w / 2 > 440 && b.x - b.w / 2 < 560 && b.y + b.h / 2 > 400 && b.y - b.h / 2 < 460))],
      [true]);
    eq("T-picto.7 pictoShown: the legend names only the glyphs on the picture, in id order",
      [TM.pictoShown([{ ids: [7, 1] }, { ids: [9] }, { ids: [1] }])], [[1, 7, 9]]);
    eq("T-picto.8 slot 6: a saved or failed note shows for EXPORT_NOTE_MS (10 s), Saving stays, no note never",
      [TM.EXPORT_NOTE_MS, TM.exportNoteVisible("saved", 9999), TM.exportNoteVisible("saved", 10000), TM.exportNoteVisible("fail", 20000), TM.exportNoteVisible("saving", 60000), TM.exportNoteVisible("", 0)],
      [10000, true, false, false, true, false]);
    const mapT = fs.readFileSync(path.join(srcDir, "hub", "TrailMap.tsx"), "utf8");
    eq("T-picto.9 TrailMap.tsx: the note is a plate (ExportNote in the picture frame, noteOn false: the stack never grows), the Plan draws badge rows, the legend names the shown glyphs",
      [mapT.includes("const noteOn = false;"), /<ExportNote t=\{t\}/.test(mapT), mapT.includes("planBadges(planPlaces, boxes, lines)"), mapT.includes("panoView ? pictoOfMask(numOf(map.panoMask)) : pictoShown(planBadgeRows)")],
      [true, true, true, true]);
    const s = TM.PICTO_PLAN_U, csPaint = fs.readFileSync(path.join(csDir, "Systems", "PosterPaint.cs"), "utf8");
    // r11 batch 3: the poster tests the line between the row and its place's painted body (PB-side), not the anchor
    // r98: lineBetween (C# PosterPaint.LineBetween twin) directly: a line between the row and its place, none, one short of the line
    const crossLine = [[0, 500 - s * 0.3, 1000, 500 - s * 0.3]];
    eq("T-picto.10a lineBetween: crossed, no lines, short of the line, parallel to it",
      [TM.lineBetween(500, 500, 500, 500 - s * 1.1, crossLine), TM.lineBetween(500, 500, 500, 500 - s * 1.1, []),
        TM.lineBetween(500, 500, 500, 500 - s * 0.2, crossLine), TM.lineBetween(0, 500, 1000, 500, crossLine)],
      [true, false, false, false]);
    eq("T-picto.10 the poster's leader: a row far from its place's body, or with a line between, gets one (C# PosterPaint)",
      /bool across = LineBetween\(body, eb\);/.test(csPaint) && /> Pictos\.LeaderShare \* s \|\| across;/.test(csPaint), true);
    // r11 batch 3 (PB-side twin): a line just above the anchor; the "above" spots are across it, so the row takes a spot on the anchor's side
    // (left or right, no leader). With every same-side spot taken, it falls back to a spot across the line, with a leader.
    const sideLine = [[0, 500 - s * 0.3, 1000, 500 - s * 0.3]], sideRow = [{ x: 500, y: 500, facts: 2, spaces: 0, members: 1, kind: 0, rank: 0 }];
    const side = TM.placeBadges(sideRow, s, 4, 4, () => true, sideLine).placed[0];
    const across = TM.placeBadges(sideRow, s, 4, 4, (x, y, w, h) => y + h / 2 < 500 - s * 0.3, sideLine).placed[0];
    eq("T-picto.11 placeBadges: a row stays on its anchor side of a line first (C# PlaceBadges pass 0); across only as the fallback, with a leader",
      [side !== undefined && side.y + side.h / 2 > 500 - s * 0.3 && side.lead === null, across !== undefined && across.lead !== null],
      [true, true]);
    // The Ash Flat base case (C# BodyOf / ClusterOf twins): the anchor is on the lodge's roof line above a trail line that crosses the painted
    // lodge; the lodge's body is below the line, so the row goes beside the lodge at its body's height, not above the anchor.
    const lodge = { x: 480, y: 500, w: 40, h: s * 3 }, roofLine = [[0, 500 + s * 0.3, 1000, 500 + s * 0.3]];
    const body = TM.badgeBodyOf(500, 500, [lodge], s), beside = TM.placeBadges(sideRow, s, 4, 4, () => true, roofLine, [lodge]).placed[0];
    eq("T-picto.12 placeBadges with building boxes: the side test runs from the place's body (badgeBodyOf), so the row sits on the body's side",
      [body.y === 500 && body.h === s * 3, beside !== undefined && beside.y - beside.h / 2 > 500 + s * 0.3 && beside.lead === null],
      [true, true]);
  }

  // TB r30 buildings (contract 95, DECISIONS 821): the Buildings view's pure rules (buildingRules.ts), the harness rows, and the source facts
  // of "no fact twice" (the per-lodge seat and car space rows left Guests, the Merged buildings fold left the Attraction view).
  {
    const K = BIND.BUILDING_KIND, ST = BIND.BUILDING_STATE;
    const b = (sign, building, kind, state, o) => Object.assign({ sign, building, kind, item: kind === K.Merged ? "" : "lodge", number: 0, name: "", state,
      tier: -1, merge: -1, monthly: 0, jobs: -1, staff: -1, carried: 0, units: 0 }, o || {});
    const s1 = E(1), s2 = E(2);
    const rows = [b(s1, E(10), K.Lodge, ST.Open), b(s1, E(11), K.Merged, ST.NotCounted, { tier: 2, merge: 2 }), b(s1, E(12), K.School, ST.Closed),
      b(s2, E(20), K.Patrol, ST.Off), b(NUL, E(30), K.Depot, ST.Destroyed)];
    eq("TB.1 BUILDING_KIND / BUILDING_STATE literals (C# BuildingRowRules.cs, gate R17)", [BIND.BUILDING_KIND, BIND.BUILDING_STATE],
      [{ Lodge: 0, School: 1, Patrol: 2, Depot: 3, Merged: 4, GroomingShed: 5, PumpHouse: 6, Cannon: 7 }, { Open: 0, Closed: 1, Off: 2, Destroyed: 3, NotCounted: 4 }]);
    eq("TB.2 buildingsOf: one area's rows in C#'s order; Null = the Not linked rows; no rows / no sign -> none for a real sign",
      [BR.buildingsOf(rows, s1).map((r) => r.building.index), BR.buildingsOf(rows, s2).map((r) => r.building.index), BR.buildingsOf(rows, NUL).map((r) => r.building.index),
        BR.buildingsOf(rows, null).map((r) => r.building.index), BR.buildingsOf(null, s1).length, BR.buildingsOf(rows, E(3)).length],
      [[10, 11, 12], [20], [30], [30], 0, 0]);
    {
      const list = (kinds) => kinds.map((k, i) => b(s1, E(50 + i), k, ST.Open)), show = (kinds) => BR.buildingSections(list(kinds)).map((s) => `${s.id}:${s.rows.map((r) => r.building.index - 50).join(",")}`);
      const mix = [K.Lodge, K.Lodge, K.School, K.Patrol, K.Depot, K.Merged, K.GroomingShed, K.PumpHouse, K.Cannon];
      eq("TB.2b buildingSections: a long list stands in the build menu's families, each in C#'s order; a short list, one family or an unknown kind loses no row",
        [show(mix), show(mix.slice(1)), show(Array(12).fill(K.Lodge)), show([]), show([...mix, 99])],
        [["lodges:0,1,5", "services:2,4,6,7", "safety:3,8"], [":0,1,2,3,4,5,6,7"], [":0,1,2,3,4,5,6,7,8,9,10,11"], [], ["lodges:0,1,5", "services:2,4,6,7,9", "safety:3,8"]]);
    }
    const seat = (seats, inside) => ({ seats, inside });
    eq("TB.3 buildingWord: the state word; an open own lodge at or over its seats reads Full; never Full with no seats, unknown counts, a merged or a closed row; an unknown state reads Not counted",
      [BR.buildingWord(rows[0], null), BR.buildingWord(rows[0], seat(100, 99)), BR.buildingWord(rows[0], seat(100, 100)), BR.buildingWord(rows[0], seat(100, 112)),
        BR.buildingWord(rows[0], seat(0, 0)), BR.buildingWord(rows[0], seat(-1, -1)), BR.buildingWord(b(s1, E(13), K.Merged, ST.Open), seat(10, 20)),
        BR.buildingWord(b(s1, E(14), K.Lodge, ST.Closed), seat(10, 20)), BR.buildingWord(rows[1], null), BR.buildingWord(rows[2], null), BR.buildingWord(rows[3], null),
        BR.buildingWord(rows[4], null), BR.buildingWord(b(s1, E(15), K.Lodge, 9), null)],
      ["open", "open", "full", "full", "open", "open", "open", "closed", "notCounted", "closed", "off", "destroyed", "notCounted"]);
    eq("TB.4 BUILDING_WORDS: every word once, in BuildingWord order (the word cell's samples)", BR.BUILDING_WORDS, ["open", "full", "closed", "off", "destroyed", "notCounted"]);
    eq("TB.5 buildingsTile: open (full or not) of all; the rest are not open; an empty area is 0 of 0",
      [BR.buildingsTile(BR.buildingsOf(rows, s1)), BR.buildingsTile([]), BR.buildingsTile([rows[0], b(s1, E(16), K.Lodge, ST.Open)])],
      [{ open: 1, total: 3, notOpen: 2 }, { open: 0, total: 0, notOpen: 0 }, { open: 2, total: 2, notOpen: 0 }]);
    const park = { carSpaces: 10 };
    eq("TB.6 buildingFold: an own lodge folds its seats and car spaces only while C# lists it there; a merged row always folds; any own building with jobs folds its staff (a hut's jobs are at the carrier: -1, no fold)",
      [BR.buildingFold(rows[0], seat(1, 0), park), BR.buildingFold(rows[0], seat(1, 0), null), BR.buildingFold(rows[0], null, park), BR.buildingFold(rows[0], null, null),
        BR.buildingFold(rows[1], seat(1, 0), park), BR.buildingFold(rows[2], seat(1, 0), park), BR.buildingFold(b(s1, E(12), K.School, ST.Open, { jobs: 6, staff: 5 }), null, null),
        BR.buildingFold(b(s1, E(12), K.School, ST.Open, { jobs: 0, staff: 0 }), null, null)],
      [{ staff: false, seats: true, carSpaces: true, merged: false, ops: false, cannon: false, bus: false, any: true }, { staff: false, seats: true, carSpaces: false, merged: false, ops: false, cannon: false, bus: false, any: true },
        { staff: false, seats: false, carSpaces: true, merged: false, ops: false, cannon: false, bus: false, any: true }, { staff: false, seats: false, carSpaces: false, merged: false, ops: false, cannon: false, bus: false, any: false },
        { staff: false, seats: false, carSpaces: false, merged: true, ops: false, cannon: false, bus: false, any: true }, { staff: false, seats: false, carSpaces: false, merged: false, ops: false, cannon: false, bus: false, any: false },
        { staff: true, seats: false, carSpaces: false, merged: false, ops: false, cannon: false, bus: false, any: true }, { staff: false, seats: false, carSpaces: false, merged: false, ops: false, cannon: false, bus: false, any: false }]);
    {   // contract 113: the grooming shed and the pump house (Operations.tsx)
      const op = (kind, state, o) => b(s1, E(17), kind, state, Object.assign({ units: 2 }, o || {}));
      const cs = (f) => fs.readFileSync(path.join(csDir, "Systems", f), "utf8");
      const num = (f, name) => { const m = cs(f).match(new RegExp("\\b" + name + " = ([0-9.]+)f?[;,]")); return m ? Number(m[1]) : NaN; };
      eq("TB.13 a standing shed or pump house folds (switched off too), a destroyed one does not; its state word is the building's",
        [BR.buildingFold(op(K.GroomingShed, ST.Open), null, null).ops, BR.buildingFold(op(K.PumpHouse, ST.Off), null, null).any, BR.buildingFold(op(K.PumpHouse, ST.Destroyed), null, null).any,
          BR.buildingWord(op(K.PumpHouse, ST.Off), null), BR.buildingWord(op(K.GroomingShed, ST.Open), null)], [true, true, false, "off", "open"]);
      eq("TB.14 the numbers of the fold's tooltips equal C#'s (GroomCapacityRules, SnowCapacityRules)",
        [BR.OPS_UNITS_MAX, BR.OPS_UNITS_MAX, BR.GROOMER_HA, BR.PUMP_HA, BR.pumpHaAt(BR.PUMP_TEMP_C), BR.pumpHaAt(BR.PUMP_WARM), BR.pumpHaAt(10), BR.pumpHaAt(BR.PUMP_COLD), BR.pumpHaAt(-30),
          /math\.clamp\(0\.5f - airC \/ 8f, 0\.5f, 1\.5f\)/.test(cs("SnowCapacityRules.cs"))],
        [Number(cs("GroomCapacityRules.cs").match(/MaxGroomers = (\d+)/)[1]), Number(cs("SnowCapacityRules.cs").match(/MaxPumps = (\d+)/)[1]), num("GroomCapacityRules.cs", "NightHa"), num("SnowCapacityRules.cs", "PumpM2") / 10000,
          6, 3, 3, 9, 9, true]);
      const W = BIND.RUN_GUN_WHY;
      eq("TB.15 orderWord: one word per reason of the guns; ORDER_WORDS holds each once",
        [Object.keys(W).map((k) => BR.orderWord({ gunWhy: W[k] })), BR.orderWord(undefined), BR.ORDER_WORDS],
        [["off", "making", "done", "warm", "off", "off", "warm", "waiting", "off", "off"], "off", ["making", "waiting", "done", "warm", "off"]]);
      const cn = (state, units, idle) => Object.assign(op(K.Cannon, state), { units, idle: idle || 0 }), CI = BIND.CANNON_IDLE;
      eq("TB.17 avalanche cannon: its gas price is C#'s, the fold (switched on, reach known) and why it clears nothing",
        [R.CANNON_GAS === num("AvalancheCannonRules.cs", "GasPerTrail"), BR.buildingFold(cn(ST.Open, 0), null, null).cannon, BR.buildingFold(cn(ST.Open, -1), null, null).any, BR.buildingFold(cn(ST.Off, 2), null, null).any,
          Object.keys(CI).map((k) => BR.cannonIdle(cn(ST.Open, k === "None" ? 2 : 0, CI[k]))), BR.cannonIdle(cn(ST.Off, 0, CI.NoZone)), BR.cannonIdle(cn(ST.Open, -1, CI.NoZone)), BR.cannonIdle(op(K.Patrol, ST.Open))],
        [true, true, false, false, Object.values(CI), 0, 0, 0]);
      {   // contract 177: the Ski Bus Stop (BusStop.tsx)
        const none = { dropOff: false, buses: -1, nextMin: -1, lastMin: -1, onBoard: -1, brought: -1, left: -1, why: BIND.BUS_WHY_NOT.NoLodge, home: BIND.NULL_ENTITY }, stop = b(s1, E(18), K.Depot, ST.Open);
        const folds = (o, r) => BR.buildingFold(r || stop, null, null, o === null ? null : Object.assign({}, none, o)).bus;
        eq("TB.18 a Ski Bus Stop folds with any fact its fold shows; not with nothing known, not with a reason alone, and no other building does",
          [folds(null), folds({}), folds({ home: E(3) }), folds({ buses: 1 }), folds({ nextMin: 0 }), folds({ lastMin: 0 }), folds({ onBoard: 0 }), folds({ brought: 0 }), folds({ left: 3 }), folds({ dropOff: true }), folds({ buses: 1 }, op(K.Patrol, ST.Open)), BR.buildingFold(stop, null, null).any],
          [false, false, true, true, true, true, true, true, true, true, false, false]);
        const busTsx = fs.readFileSync(path.join(srcDir, "hub", "BusStop.tsx"), "utf8");
        const ofDropOff = busTsx.slice(busTsx.indexOf("function DropOffFold("), busTsx.indexOf("/** Every figure of a stop with buses"));
        eq("TB.21 the fold of a drop-off has the bus home and no bus to buy, no route, no parking and no bill of buses",
          [["busNextHome)", "busFreeHomeTip)", "busLastHereTip)", "busFromStops)", "busNoBillTip)"].filter((k) => !ofDropOff.includes("HUB_LOC." + k)),
            /busNext\)|busUnits|BusRoute|busSpaces|busBrought|busesMonthly/.test(ofDropOff), /s\.dropOff \? <DropOffFold /.test(busTsx)], [[], false, true]);
        eq("TB.22 a traffic jam: the row under a stop says it, one bus without a number",
          [/s\.why !== BUS_WHY_NOT\.None \? <BusWhy [^:]+: s\.stuck > 0 \? <BusStuck/.test(busTsx), /of > 1 \? <LocText entry=\{HUB_FMT\.busStuckOf\}/.test(busTsx), busTsx.includes("t(HUB_LOC.busStuck)")], [true, true, true]);
        const sb = (o) => Object.assign({ buses: 1, maxBuses: 4, buyPrice: 45000, seats: 80, dayTrips: 2, left: 0, why: 0 }, o);
        eq("TB.23 the buy row: so many more trips as one bus makes, 0 when that is not known, no row without room or price, and none for any reason why no bus runs",
          [BR.busGain(sb({})), BR.busGain(sb({ dayTrips: 1 })), BR.busGain(sb({ dayTrips: -1 })), BR.busGain(sb({ buses: 4 })), BR.busGain(sb({ buyPrice: -1 })), BR.busGain(sb({ buses: -1, maxBuses: -1 })),
            Object.values(BIND.BUS_WHY_NOT).filter((why) => BR.busGain(sb({ why })) !== null)], [2, 1, 0, null, null, null, [0]]);
        eq("TB.24 the buses that take everybody who was left behind: by their seats on all trips of a day, no more than the stop has room for",
          [sb({ left: 57 }), sb({ left: 161 }), sb({ left: 161, dayTrips: 1 }), sb({ left: 700, dayTrips: -1 }), sb({ left: 57, buses: 4 }), sb({}), sb({ left: -1 })].map(BR.busesForAll),
          [{ n: 1, all: true }, { n: 2, all: true }, { n: 3, all: true }, { n: 3, all: false }, null, null, null]);
        const tr = (state, day) => ({ state, day, min: 500, free: 0, aboard: 0, stuck: false }), BT = BIND.BUS_TRIP, BD = BIND.BUS_DAY;
        eq("TB.25 the board says Tomorrow once, above its first bus of tomorrow, and not above a bus that is away",
          [BR.boardRows([tr(BT.Leaves, BD.Today), tr(BT.Leaves, BD.Tomorrow), tr(BT.Leaves, BD.Tomorrow), tr(BT.ToTown, -1)]).map((r) => r.tomorrow), BR.boardRows([tr(BT.Leaves, BD.Tomorrow)]).map((r) => r.tomorrow), BR.boardRows([])], [[false, true, false, false], [true], []]);
        const home = (o) => { const l = BR.homeLine(Object.assign({ nextMin: 970, nextDay: 0, lastMin: 1080, nowMin: 850 }, o)); return l && [l.tomorrow, l.points.map((p) => [p.min, p.last]), l.now >= 0 && l.now <= l.points[0].x, l.points.every((p, k) => p.x > 0 && p.x < 1 && (k === 0 || p.x - l.points[0].x >= 0.239))]; };
        eq("TB.27 the day of a station at the hill: next and last bus home in this order, one point for one bus, after midnight still today's evening, tomorrow alone, nothing without an hour",
          [home({}), home({ lastMin: 970 }), home({ nextMin: 90, nextDay: 1, lastMin: 90, nowMin: 1380 }), home({ nextMin: 1380, lastMin: 15, nowMin: 1300 }), home({ nextMin: 560, nextDay: 1, lastMin: 1380, nowMin: 1400 }), home({ nextMin: -1 }), home({ nextMin: -1, nowMin: 1200 }), home({ nextMin: -1, lastMin: -1 }), home({ nextMin: 1020, nowMin: 1000 })],
          [[false, [[970, false], [1080, true]], true, true], [false, [[970, true]], true, true], [false, [[90, true]], true, true], [false, [[1380, false], [15, true]], true, true], [true, [[560, false]], false, true], [false, [[1080, true]], true, true], null, null, [false, [[1020, false], [1080, true]], true, true]]);
        eq("TB.26 every place of a bus has its words, and the stripes of a full meter have the color of a problem",
          [Object.keys(BT).filter((k) => k !== "Leaves" && !busTsx.includes("[BUS_TRIP." + k + "]:")), read(path.join("hub", "cardParts.tsx")).includes('STRIPE_COLOR = "rgb(' + (/--hubOnDarkCaution: rgba\(([^)]*), 1\)/.exec(read(path.join("hub", "hub.module.scss"))) || [])[1] + ')"')], [[], true]);
        eq("TB.20 every reason why a stop cannot share a bus has its text", Object.keys(BIND.BUS_JOIN).filter((k) => k !== "Can" && !busTsx.includes("[BUS_JOIN." + k + "]:")), []);
        eq("TB.19 every reason why no bus runs has its text, and one text says where a bus spends the night",
          [Object.keys(BIND.BUS_WHY_NOT).filter((k) => k !== "None" && !busTsx.includes("[BUS_WHY_NOT." + k + "]:")),
            fs.readFileSync(path.join(csDir, "LocaleEN.cs"), "utf8").split("\n").filter((l) => /BUS_(STOP|WHY)/.test(l) && /\b(over)?night|\bbus(es)? parks?\b/i.test(l)).map((l) => /"([^"]+)"/.exec(l)[1])], [[], ["SkiResort.Hub.BUS_STOP_TIP[Night]"]]);
      }
      const idleLine = fs.readFileSync(path.join(srcDir, "hub", "BuildingsView.tsx"), "utf8");
      eq("TB.17 the row has a line for every CANNON_IDLE but the last, which is the rest", Object.keys(CI).slice(0, 4).filter((k) => !idleLine.includes("CANNON_IDLE." + k)), []);
      const area = (o) => Object.assign({ sign: s1, pumpHouses: 1, pumpHousesOff: 0, order: [E(1), E(2)] }, o);
      const ready = (o) => BR.operationsReady(Object.assign({ sheds: 0, shedsOff: 0, pumpHouses: 0, pumpHousesOff: 0 }, o));
      eq("TB.15b the season's notice leaves an area with a shed and a pump house (on or off), not one that misses either",
        [ready({ sheds: 1, pumpHouses: 1 }), ready({ shedsOff: 1, pumpHousesOff: 1 }), ready({ sheds: 2 }), ready({ pumpHouses: 1 }), BR.operationsReady(null),
          read(path.join("hub", "HubPanel.tsx")).includes("!operationsReady(operationsAreaOf(operations, shownSign))")], [true, true, false, false, false, true]);
      // what snowmaking misses: no pump house first, then no trail with snowmaking on; nothing before the operations are known or needed
      const S1 = { index: 7, version: 1 };
      const misses = (o, top) => BR.snowmakingMisses(Object.assign({ needed: true, pumpBuy: 40000, areas: o ? [Object.assign({ sign: S1, pumpHouses: 0, pumpHousesOff: 0, order: [] }, o)] : [] }, top), S1);
      eq("T-r326.1 the snow note: pump house, then snowmaking on a trail, then nothing",
        [misses(null), misses({}), misses({ pumpHouses: 1 }), misses({ pumpHousesOff: 1 }), misses({ pumpHouses: 1, order: [S1] }), misses(null, { needed: false }), misses(null, { pumpBuy: 0 }), BR.snowmakingMisses(null, S1)],
        ["pump", "pump", "guns", "guns", null, null, null, null]);
      // the pump house's button: C#'s price first; cat tracks with guns do not count, an old run area that makes snow does
      const TK = BIND.TRAIL_KIND, run = (i, o) => Object.assign({ entity: E(i), sign: S1, trailKind: TK.Groomed, kind: 0, gunSpacingM: 0 }, o);
      const gunless = (o, runs) => { const g = BR.gunlessOffer(Object.assign({ sign: S1, order: [], gunsCost: 500, gunsSome: false, gunless: [E(1), E(5), E(9)] }, o), runs); return g && [g.trails.map((r) => r.entity.index), g.none]; };
      const oldArea = (o) => run(6, Object.assign({ trailKind: TK.Area, kind: 1, gunSpacingM: 60 }, o));
      eq("T-r363.1 the pump house's offer: C#'s trails also while others have snow guns, no offer without a price; a cat track's guns do not count, a 1.0 run area's do; a cat track without guns is in the offer",
        [gunless({}, [run(5, { trailKind: TK.CatTrack })]), gunless({}, [run(1), run(2), run(3, { trailKind: TK.CatTrack, gunSpacingM: 60 }), run(5)]), gunless({ gunsCost: 0, gunsSome: true }, [run(1), run(5)]),
          gunless({ gunsCost: -1 }, [run(1)]), gunless({}, [run(1), oldArea()]), gunless({}, [run(1), oldArea({ sign: s2 })]), BR.gunlessOffer(null, [run(1)]),
          misses({ pumpHouses: 1, order: [S1], gunsCost: 61400, gunsSome: false }), misses({ pumpHouses: 1, order: [S1], gunsCost: 61400, gunsSome: true }),
          misses({ order: [S1], gunsCost: 0, gunsSome: true }), misses({ pumpHouses: 1, order: [S1], gunsCost: -1 })],
        [[[5], true], [[1, 5], true], [[1, 5], false], null, [[1], false], [[1], true], null, "guns", null, null, null]);
      eq("TB.16 the snowmaking order shows with a pump house (on or off) and two or more trails with snow guns; operationsAreaOf finds the sign's area",
        [BR.snowOrderShown(area({})), BR.snowOrderShown(area({ pumpHouses: 0, pumpHousesOff: 1 })), BR.snowOrderShown(area({ pumpHouses: 0 })), BR.snowOrderShown(area({ order: [E(1)] })), BR.snowOrderShown(null),
          BR.operationsAreaOf({ areas: [area({ sign: s2 }), area({})] }, s1) !== null, BR.operationsAreaOf({ areas: [area({ sign: s2 })] }, s1), BR.operationsAreaOf(null, s1)],
        [true, true, false, false, false, true, null, null]);
    }
    eq("TB.6b (r257) the road row names its building from the buildings$ rows (a school too)",
      [read(path.join("hub", "StatusBlock.tsx")).includes('case "lodgeNoRoad": return <NoRoadProblemText p={p} t={t} />;'),
        read(path.join("hub", "StatusBlock.tsx")).includes("sameEntity(x.building, p.subject)")],
      [true, true]);
    {
      const zoneCs = fs.readFileSync(path.join(csDir, "Systems", "AvalancheZoneColors.cs"), "utf8"), mapCs = fs.readFileSync(path.join(csDir, "Systems", "SkiAvalancheMapSystem.Jobs.cs"), "utf8");
      const legendCs = fs.readFileSync(path.join(csDir, "Systems", "SkiResortHubUISystem.AvalancheLegend.cs"), "utf8"), legendTs = read(path.join("hub", "AvalancheLegend.tsx"));
      eq("T-legend.1 the legend reads only avalancheLegend$ while it is hidden; the game's bindings are read in the shown card only",
        [[...legendTs.slice(legendTs.indexOf("export function AvalancheLegend(")).matchAll(/useValue\(([\w.]+\$)\)/g)].map((m) => m[1]), /return legend\.shown \? <LegendCard/.test(legendTs)],
        [["avalancheLegend$"], true]);
      // One source: the overlay's constants. C# sends them (Css), the UI has no color of its own, and the harness copy equals them.
      const byte = (v) => Math.round(Number(v) * 255).toString(16).padStart(2, "0");
      const drawn = [...zoneCs.matchAll(/(?:case AvalancheAreaRules\.\w+|default): return new float4\(([\d.]+)f, ([\d.]+)f, ([\d.]+)f, FillAlpha\)/g)].map((m) => "#" + byte(m[1]) + byte(m[2]) + byte(m[3]));
      const lg = harnessWin.SkiScenarios["Avalanche legend"].avalancheLegend;
      eq("T-legend.2 the legend's three colors are the ones the areas are drawn in",
        [drawn, /AvalancheZoneColors\.Of\(/.test(mapCs), ["Small", "Large", "VeryLarge"].every((c) => legendCs.includes(`s_Legend${c} = AvalancheZoneColors.Css(AvalancheAreaRules.${c})`)), /#[0-9a-f]{3,8}\b|rgba?\(/i.test(legendTs.replace(/\/\*[\s\S]*?\*\//g, ""))],
        [[lg.small, lg.large, lg.veryLarge], true, true, false]);
      eq("T-legend.3 where the game's panel stands: left, beside the open info view menu, nowhere (a blocking panel, photo mode, an object's panel)",
        [R.infoviewPanelSpot(null, false, false), R.infoviewPanelSpot("Game.UI.InGame.ChirperPanel", false, false), R.infoviewPanelSpot("Game.UI.InGame.InfoviewMenu", false, true),
          R.infoviewPanelSpot("Game.UI.InGame.EconomyPanel", true, false), R.infoviewPanelSpot("Game.UI.InGame.PhotoModePanel", false, false), R.infoviewPanelSpot(null, false, true)],
        ["left", "left", "menu", "none", "none", "none"]);
      eq("T-legend.4 the info view menu's width: its longest row, 35 rem a button and 20 rem of padding",
        [R.infoviewMenuRem([{ group: 1 }, { group: 2 }, { group: 2 }, { group: 2 }]), R.infoviewMenuRem([]), R.infoviewMenuRem(null)], [125, 20, 20]);
      const box = (left, top, right, bottom) => ({ left, top, right, bottom }), screen = box(0, 0, 1920, 1080), hub = box(1160, 80, 1896, 580);
      const spot = (panel, hubBox, height, min, root, rem) => { const p = R.sideCardPlace(panel, hubBox, root || screen, height, min, rem || 1); return [p.left, p.top, p.maxWidth]; };
      eq("T-side.1 a side card stands 6 rem right of the game's panel, with a family list and without, and no wider than the space up to the hub",
        [spot(box(10, 60, 410, 450), hub, 160, 320), spot(box(236, 60, 636, 450), hub, 160, 320), spot(box(236, 60, 636, 450), null, 160, 320), spot(box(472, 120, 1272, 900), null, 320, 640, box(0, 0, 3840, 2160), 2)],
        [[416, null, 738], [642, null, 512], [642, null, 1272], [1284, null, 2544]]);
      eq("T-side.2 no room beside it: under the panel. The panel too tall for that: beside it in the space there is, and with too little the hub is drawn over the card",
        [spot(box(236, 60, 769, 620), hub, 250, 510), spot(box(236, 60, 769, 900), hub, 250, 510), spot(box(236, 60, 769, 900), hub, 250, 585)],
        [[236, 626, 1678], [775, null, 379], [775, null, null]]);
      eq("T-side.3 a hub under the card or left of it is not in the way, and the place counts from the card's container",
        [spot(box(236, 60, 636, 450), box(700, 400, 1400, 900), 160, 320), spot(box(700, 60, 1100, 450), box(10, 60, 690, 500), 160, 320), spot(box(536, 60, 936, 450), null, 160, 320, box(300, 0, 1920, 1080))],
        [[642, null, 1272], [1106, null, 808], [642, null, 972]]);
      const words = read(path.join("hub", "hubText.ts")), tx = (k) => (words.match(new RegExp("\\b" + k + ': \\["[^"]+", "([^"]*)"\\]')) || [, ""])[1];
      const optionCs = fs.readFileSync(path.join(csDir, "Settings", "LocaleEN.cs"), "utf8").replace(/"\s*\+\s*\r?\n\s*"/g, "");
      // the areas leave the ski areas out: the option must say so in the same breath, never "every slope" or "of the map"
      const areas = "slopes outside your ski areas " + tx("avaLegendAreas").replace(/^Slopes |\..*$/g, ""), danger = "buildings of every kind, and people can die", kills = "can destroy any building and kill people";
      eq("T-legend.5 the legend uses the option's words", [optionCs.includes(areas) && optionCs.includes(danger) && tx("avaLegendAreas").includes(kills), tx("avaLegendAreas").includes("Ski areas are not shown.") && !/every slope|slope(s)? of the map/i.test(optionCs), optionCs.includes("the largest avalanche that can reach that place") && tx("avaLegendLargest") === "Largest avalanche possible there",
        optionCs.includes("yellow is small, red is medium, purple is " + tx("avaLegendMost").toLowerCase() + "."), [...words.matchAll(/"SkiResort\.Hub\.AVALANCHE_SIZE\[\d\]", "([^"]*)"/g)].map((m) => m[1])],
        [true, true, true, true, ["Minor", "Small", "Medium", "Large", "Historic"]]);
    }
    eq("TB.7 buildingFoldId: one id per building (its entity); byEntity joins by entity and skips holes",
      [BR.buildingFoldId(rows[0]), BR.buildingFoldId(b(s1, E(10, 2), K.Lodge, 0)), [...BR.byEntity([{ lodge: E(10) }, null, { lodge: E(11, 3) }], (r) => r.lodge).keys()],
        BR.byEntity(null, (r) => r.lodge).size],
      ["b10:1", "b10:2", ["10:1", "11:3"], 0]);
    // the harness rows: one shape (BIND BuildingRow), C#'s order per area, own lodges join their seat rows, the used city buildings are Merged rows
    const sc = harnessWin.SkiScenarios;
    const hb = sc["Ash Flat (runs, lifts, problems)"];
    const key = (e) => e.index + ":" + e.version;
    eq("TB.8 harness: every buildings row has the one shape of BIND BuildingRow (contract 95, jobs / staff / carried 108, units 113, idle 160, street 184)",
      [...new Set(Object.values(sc).flatMap((x) => (x.buildings || []).map((r) => Object.keys(r).join(","))))],
      ["sign,building,kind,item,number,name,street,state,tier,merge,monthly,jobs,staff,carried,units,idle"]);
    const order = (r) => [r.kind === K.Lodge ? 0 : r.kind === K.Merged ? 1 : r.kind === K.School ? 2 : r.kind === K.Patrol ? 3 : 4, r.kind === K.Merged ? r.name : "", r.building.index];
    const cmp = (x, y) => x[0] - y[0] || (x[1] < y[1] ? -1 : x[1] > y[1] ? 1 : 0) || x[2] - y[2];
    const sorted = (rs) => rs.every((r, i) => i === 0 || cmp(order(rs[i - 1]), order(r)) <= 0);
    const signs = [...new Set(hb.buildings.map((r) => key(r.sign)))];
    eq("TB.9 harness: each area's rows in C#'s order (lodges, merged by name, school, patrol, depot), the Not linked rows last, every own lodge with a seat row joins it",
      [signs.every((sg) => sorted(hb.buildings.filter((r) => key(r.sign) === sg))), signs[signs.length - 1],
        hb.buildings.filter((r) => r.kind === K.Lodge).every((r) => hb.lodgeSeats.some((x) => key(x.lodge) === key(r.building))),
        hb.buildings.filter((r) => r.kind === K.Merged).map((r) => key(r.building)).sort()],
      [true, "0:0", true, ["431:1", "432:1", "433:1", "434:1"]]);
    eq("TB.10 harness: the r30 scenarios (an empty area, the Not linked view, no building at all) and every state word in Ash Flat or the big resort",
      [BR.buildingsOf(sc["Ash Flat (runs, lifts, problems), Resort 2 picked (no building)"].buildings, sc["Ash Flat (runs, lifts, problems), Resort 2 picked (no building)"].selectedResort).length,
        BR.buildingsOf(sc["Ash Flat (runs, lifts, problems), Not linked picked"].buildings, NUL).length, sc["Ash Flat (runs, lifts, problems), buildings none"].buildings.length,
        [...new Set(hb.buildings.map((r) => BR.buildingWord(r, hb.lodgeSeats.find((x) => key(x.lodge) === key(r.building)))))].sort()],
      [0, 2, 0, ["closed", "destroyed", "full", "notCounted", "off", "open"]]);
    // source facts: no fact twice; the view is wired as the 4th tile
    const rd = (n) => read(path.join("hub", n));
    const ov = rd("AttractionView.tsx"), gv = rd("GuestsView.tsx"), panelSrc = rd("HubPanel.tsx"), tilesSrc = rd("ViewTiles.tsx");
    eq("TB.11 no fact twice: Guests no per-lodge seat or car space row, the Buildings view both",
      [/LodgeParkingLines|<LodgeSeats\b|<SeatLine\b/.test(gv), /lodgeParking\$/.test(rd("BuildingsView.tsx")) && /<LodgeCard /.test(rd("BuildingsView.tsx"))],
      [false, true]);
    // the building card: a line for every fact, a reason for every CARD_WHY, a title for every kind, and only the fields of the binding
    const card = rd("BuildingCard.tsx"), names = (o) => Object.keys(o);
    eq("TB.13 the building card draws every CARD_FACT (GuestsElsewhere in the tooltip of the size, Restart and NoRestart in the Stop tooltip, StarNeed in the star line, SeatSplit, SeatPeak and NoLunchLink in the card of a lodge; no card has BusLodges and NeedsBusLine), every CARD_WHY, every kind (one of our buildings has its own name), every slot",
      [names(BIND.CARD_FACT).filter((n) => !card.includes("[CARD_FACT." + n + "]:")).sort(), names(BIND.CARD_WHY).filter((n) => !card.includes("CARD_WHY." + n)),
        names(BIND.CARD_KIND).filter((n) => !card.includes("[CARD_KIND." + n + "]:")), names(BIND.CARD_SLOT).filter((n) => !card.includes("[CARD_SLOT." + n + ",")),
        card.includes("l.fact === CARD_FACT.Restart") && card.includes("l.fact === CARD_FACT.NoRestart"), card.includes("card.kind === CARD_KIND.Own && card.item !== \"\" ? nameEntry(card.item)")],
      [["HotelNoWalk", "GuestsElsewhere", "BusLodges", "NeedsBusLine", "NoLunchLink", "NoRestart", "Restart", "SeatPeak", "SeatSplit", "StarNeed"].sort(), [], ["None", "Own"], [], true, true]);
    const cards = Object.values(sc).map((x) => x.buildingCard).filter(Boolean);
    eq("TB.14 harness: one shape for every building card, its lines and the hotels",
      [[...new Set(cards.map((c) => Object.keys(c).join(",")))], [...new Set(cards.flatMap((c) => c.lines.map((l) => Object.keys(l).join(","))))],
        [...new Set(Object.values(sc).flatMap((x) => (x.hotels || []).map((r) => Object.keys(r).join(","))))]],
      [["kind,building,area,item,action,payable,lines,bus"], ["slot,fact,a,b,c"], ["sign,building,name,rented,rooms,people,skiing"]]);
    eq("TB.12 the Buildings view is mounted for its tile; the tile reads buildingsTileShown over the area's rows (Not linked: the count only; '–' before the first rows)",
      [panelSrc.includes('case "buildings": shownView = <BuildingsView />'),
        tilesSrc.includes("buildingsTileShown("), tilesSrc.includes("buildingsOf(")],
      [true, true, true]);
  }

  // T126b (r126) the attraction bar and one multiplier style
  {
    const ab = (points, total) => { const b = CR.attractionBar(points, total, R.SCORE_TICKS, R.SCORE_MAX), p = (x) => Math.round(x * 100);
      return [b.goal, p(b.share), b.beside, b.parts.map((x) => `${x.part}:${p(x.from)}+${p(x.share)}${x.icon ? "" : "-"}`).join(" "), b.stars.map((x) => `${x.star}@${p(x.share)}`).join(" ")]; };
    eq("T-cards.3 attractionBar: it ends at the points of the next star and has one piece for each part that adds something; a piece under 6% has no symbol; the number stands beside the pieces while there is room; 200 and more: the scale is 300; not known: no piece",
      [ab([28, 6, 13, 8, 0], 55), ab([20, 0, 24, 0, 0], 44), ab([30, 2, 10, 8, 0], 50), ab([60, 60, 60, 20, 30], 230), ab([-1, -1, -1, -1, -1], -1), R.SCORE_TICKS, R.SCORE_MAX],
      [[100, 55, true, "0:0+28 1:28+6 2:34+13 3:47+8", "2@50 3@100"], [50, 88, false, "0:0+40 2:40+48", "2@100"], [100, 50, true, "0:0+30 1:30+2- 2:32+10 3:42+8", "2@50 3@100"],
        [-1, 77, false, "0:0+20 1:20+20 2:40+20 3:60+7 4:67+10", "2@17 3@33 4@50 5@67"], [50, 0, false, "", "2@100"], [50, 100, 150, 200], 300]);
    eq("T-cards.4 the harness shows parts that add up to the attraction, as HubRules.AttractionParts sends them",
      Object.entries(harnessWin.SkiScenarios).filter(([, v]) => (v.resortLive || []).some((l) => l && l.attraction >= 0 && l.partLodge + l.partTrails + l.partLifts + l.partSchool + l.partParks !== l.attraction)).map(([n]) => n), []);
    const halfSum = (fs.readFileSync(path.join(srcDir, "..", "..", "SkiResortMod", "Systems", "SkiResortScore.cs"), "utf8").match(/VarietyFactor = 1\.(\d+);/) || [])[1];
    const lb = (o) => { const b = CR.lodgeBar(Object.assign({ seats: 200, inside: 125, skiers: 64, fullest: 171, fullestMin: 760, perMonth: 0, cars: 0, noLinkM: -1 }, o)); return b && [b.skiers, b.others, b.over, b.peak, b.full, b.wasFull]; };
    eq("T-cards.6 a lodge: skiers, others and whoever is too many fill the bar together; the mark of the fullest moment stands only above the guests of now; nothing without a count",
      [lb({}), lb({ inside: 250, skiers: 50, fullest: 250 }), lb({ inside: 200, skiers: 300, fullest: 200 }), lb({ inside: 100, skiers: -1, fullest: 220 }), lb({ inside: 0, skiers: 0, fullest: -1, fullestMin: -1 }), lb({ inside: -1 }), lb({ seats: 0 })],
      [[0.32, 0.305, 0, 0.855, false, false], [0.2, 0.6, 0.2, -1, true, false], [1, 0, 0, -1, true, false], [0, 0.5, 0, 1, false, true], [0, 0, 0, -1, false, false], null, null]);
    const gc = (n) => ({ guests: n, tourists: n < 0 ? -1 : n, residents: n < 0 ? -1 : 0 });
    const gm = (months, month, now, last) => CR.guestMonths(months, month, gc(now), gc(last), () => null).map((m) => m.month + ":" + m.guests + (m.now ? "*" : ""));
    eq("T-cards.7 the months of the Guests page: the newest four, the month now as the last one, last month as the area counts it when its row is missing, nothing that is not known",
      [gm([{ month: 9, guests: 5 }, { month: 10, guests: 60 }, { month: 11, guests: 120 }, { month: 0, guests: 180 }], 1, 140, 180), gm([], 0, 12, 9), gm([], 0, 12, -1), gm([], 3, -1, -1), gm([{ month: 3, guests: 8 }], 3, 0, 0)],
      [["10:60", "11:120", "0:180", "1:140*"], ["11:9", "0:12*"], ["0:12*"], [], ["3:0*"]]);
    const mc = (guests, goal) => { const c = CR.monthChart(guests.map((n, i) => ({ month: i, guests: n, tourists: -1, residents: -1, now: false })), goal); return [c.goal, c.bars.map((b) => [b.share, b.inside])]; };
    const HIST = { sign: null, firstMonthKey: 24, seasonFirstMonth0: 6, flags: [0, 0, 16, 1], tourists: [5, 30, 0, 8], residents: [5, 10, 0, 2], skiDays: [0, 0, 0, 0], ticketsPaid: [0, 0, 0, 0], ticketIncome: [0, 0, 0, 0], lodgeIncome: [0, 0, 0, 0], passIncome: [0, 0, 0, 0],
      lessonIncome: [0, 0, 0, 0], liftCost: [0, 0, 0, 0], runCost: [0, 0, 0, 0], buildingsCost: [0, 0, 0, 0], wagesCost: [0, 0, 0, 0], attraction: [0, 0, 0, 0], snowPct: [0, 0, 0, 0], snowDepthCm: [0, 0, 0, 0] };
    eq("T-one.5 the two parts of a month come from the history, those of the month now from its own count; a month that is not on record has none",
      [CR.monthChart(CR.guestMonths([{ month: 0, guests: 10 }, { month: 1, guests: 40 }, { month: 2, guests: 9 }], 3, { guests: 10, tourists: 8, residents: 2 }, gc(-1), (m) => HR.guestSplit(HIST, m)), -1).bars.map((b) => b.touristShare),
        HR.guestSplit(HIST, 7), HR.guestSplit(null, 1)], [[0.5, 0.75, -1, 0.8], null, null]);
    eq("T-cards.8 the months and the star's line have one scale; a number stands in its bar when the line crosses the place above it",
      [mc([50, 200], 250), mc([500, 250], 250), mc([0], -1)], [[1, [[0.2, false], [0.8, true]]], [0.5, [[1, false], [0.5, true]]], [-1, [[0, false]]]]);
    // The game draws a text beside an element in a plain div as two lines, and its amount per month ends with "/mo."
    const tsx = fs.readdirSync(path.join(srcDir, "hub")).filter((n) => n.endsWith(".tsx")).map((n) => read(path.join("hub", n))).join("\n"), css = read(path.join("hub", "hub.module.scss"));
    const beside = [...tsx.matchAll(/<div className=\{styles\.(\w+)\}>(?:\{"[^"]+"\}|[^<>{}\n]*[^<>{}\s][^<>{}\n]*)\{[a-zA-Z]/g)].map((m) => m[1]);
    eq("T-cards.12 a text and a number side by side stand in a row", [beside.includes("tripTimes"), beside.filter((c) => !new RegExp("\\." + c + "\\b[^{}]*\\{[^}]*display: flex;").test(css))], [true, []]);
    const perMonth = [...tsx.matchAll(/entry=\{HUB_FMT\.(\w+)\} args=\{\{(.*?)\}\} \/>/gs)].flatMap(([, key, args]) => [...args.matchAll(/(\w+): (?:monthly\(|upkeepOfOne|numArg\([^,]*, Unit\.MoneyPerMonth)/g)].map((m) => [key, m[1]]));
    const fmtOf = (key) => (new RegExp("^  " + key + ': \\["[^"]+", "(.*?)"\\]', "m").exec(read(path.join("hub", "hubText.ts"))) || [])[1];
    eq("T-cards.13 no sentence ends with an amount per month", [perMonth.length >= 6, perMonth.filter(([key, arg]) => !fmtOf(key) || fmtOf(key).includes("{" + arg + "}."))], [true, []]);
    eq("T-cards.5 the bonus for a trail of every level is the model's", [halfSum, read(path.join("hub", "AttractionCard.tsx")).includes(`>+${halfSum}%<`)], ["15", true]);
    eq("T126.8 multiplierPct: 1.15 -> 115, 1.625 -> 163, 1 -> 100; unknown -> -1", [1.15, 1.625, 1, 0, -1, NaN].map(R.multiplierPct), [115, 163, 100, 0, -1, -1]);
    const ov126 = read(path.join("hub", "AttractionView.tsx"));
    eq("T126.9 the receipt: Variety and Vertical as percents, the sum and the diminishing step as rows (no \"counts as\"), no halved label",
      [/VARIETY: numArg\(multiplierPct\(/.test(ov126), /VERTICAL: numArg\(multiplierPct\(/.test(ov126), ov126.includes("HUB_LOC.receiptRowSum"),
        ov126.includes("HUB_LOC.receiptRowDiminishing"), tuples.has("SkiResort.Hub.RECEIPT_FMT[Diminishing]"), tuples.has("SkiResort.Hub.RECEIPT_TIMES"),
        tuples.get("SkiResort.Hub.RECEIPT[LodgeBaseHalf]")],
      [true, true, true, true, false, false, "Lodges in summer"]);
  }

  // T126 (r126) a percent sign follows its number with no space: "60%", the US form of vanilla's own prose. (a) percentTight drops the
  // space vanilla's number format writes (Common.VALUE_PERCENT "{SIGN}{VALUE} %"), unitNbsp does it for every hub text, and the hub's one
  // number render (parts.tsx renderNumber) calls it. (b) No player string has a space before "%": LocaleEN.cs, LocaleEN.Chirps.cs,
  // Settings/LocaleEN.cs and every hubText tuple. (c) C# texts take a whole percent through DisplayText.Percent (SkiResort.Unit.PERCENT
  // "{N}%"), never LocalizedNumber "percentage" as a text argument (vanilla widgets, IntTooltip units and sliders keep theirs).
  {
    eq("T126.1 percentTight: digit, spaces (ASCII, U+00A0, U+202F), % -> no space; a word before % stays; idempotent; not a string unchanged",
      ["60 %", "+15 % (1.15)", "1,250\u00A0%", "7\u202F%", "60  % twice", "rate %", "{PCT} %", "60%", "100 % and 25 %", ""]
        .map((x) => R.percentTight(JSON.parse('"' + x + '"'))).concat([R.percentTight(R.percentTight("9 %")), R.percentTight(null), R.percentTight(undefined)]),
      ["60%", "+15% (1.15)", "1,250%", "7%", "60% twice", "rate %", "{PCT} %", "60%", "100% and 25%", "", "9%", null, undefined]);
    eq("T126.2 unitNbsp tightens the percent and still glues the other units", R.unitNbsp("30 in · 60 % at 5 m").split(R.NBSP).join("~"), "30~in · 60% at 5~m");
    const partsSrc = read(path.join("hub", "parts.tsx"));
    eq("T126.3 the hub's one number render tightens percentages", /function renderNumber\([^)]*\): string \{\s*return percentTight\(renderNumberRaw\(/.test(partsSrc), true);
    const literals = (f) => {
      const src = fs.readFileSync(path.join(csDir, f), "utf8").replace(/^\s*\/\/.*$/gm, "").replace(/"\s*\+\s*\r?\n\s*"/g, "");
      return [...src.matchAll(/"((?:[^"\\\r\n]|\\.)*)"/g)].map((m) => [f, m[1]]);
    };
    const playerLits = [...literals("LocaleEN.cs"), ...literals("LocaleEN.Chirps.cs"), ...literals(path.join("Settings", "LocaleEN.cs")),
      ...read(path.join("hub", "hubText.ts")).split("\n").filter((l) => !/^\s*(\/\/|\*|\/\*)/.test(l))
        .flatMap((l) => [...l.matchAll(/"((?:[^"\\]|\\.)*)"/g)].map((m) => ["hubText.ts", m[1]]))];
    const spaced = /[0-9}][ \u00A0]+%/;
    eq("T126.4 no player string has a space before %: \"60%\", never \"60 %\" (LocaleEN.cs, LocaleEN.Chirps.cs, Settings/LocaleEN.cs, hubText.ts)",
      [playerLits.length > 2000, playerLits.filter(([, v]) => spaced.test(v)).map(([f, v]) => `${f}: ${v}`)], [true, []]);
    const sysDir = path.join(csDir, "Systems");
    const pctArgs = fs.readdirSync(sysDir).filter((f) => f.endsWith(".cs"))
      .filter((f) => /\(\s*"[A-Z]+"\s*,\s*new LocalizedNumber<[a-z]+>\([^;]*"percentage"\)/.test(fs.readFileSync(path.join(sysDir, f), "utf8")));
    const locale126 = fs.readFileSync(path.join(csDir, "LocaleEN.cs"), "utf8");
    eq("T126.5 C# text arguments take DisplayText.Percent (SkiResort.Unit.PERCENT = \"{N}%\"), never vanilla's spaced \"percentage\"",
      [pctArgs, locale126.includes('{ "SkiResort.Unit.PERCENT", "{N}%" }')], [[], true]);
  }

  {
    // r141 hub wave 4: small truths and a long-line hint
    const cs = (f) => fs.readFileSync(path.join(__dirname, "..", "..", "SkiResortMod", "Systems", f), "utf8");
    const hubRulesCs = cs("HubRules.cs"), riderRulesCs = cs("LiftRiderRules.cs");
    const constOf = (re) => { const m = re.exec(riderRulesCs); return m ? Number(m[1]) : NaN; };
    eq("T-r141.1 code 36 LiftLongLine: the C# enum value, variant liftLongLine, click lift, info glyph",
      [BIND.PROBLEM.LiftLongLine, /LiftLongLine = (\d+),/.exec(hubRulesCs)?.[1] === "36", R.problemVariant(P(A, 36, 1, { detail: 10 })),
        R.problemClick(P(A, 36, 1)), R.problemIcon(P(A, 36, 1)).tone],
      [36, true, "liftLongLine", "lift", "info"]);
    {
      const status = read(path.join("hub", "StatusBlock.tsx")), text = read(path.join("hub", "hubText.ts"));
      eq("T-r141.2 (r143) the long-line row says '{NAME}: {N} in line' (detail = people); its tip is the fact, then the one lever",
        [status.includes("HUB_FMT.problemLiftLongLine} args={{ NAME, N: numArg(p.detail, Unit.Integer) }}"),
          status.includes('case "liftLongLine": body = <TipLines lines={[t(HUB_LOC.problemTipLiftLongLine), t(HUB_LOC.problemTipLiftLongLineLever)]} />;'),
          text.includes('"{NAME}: {N} in line"'), text.includes('"To shorten the line, add a second lift beside this one."'),
          text.includes('"More skiers wait than the lift takes in 15 minutes."')],
        [true, true, true, true, true]);
    }
    // The mod's own errors: every SkiingOff detail and LiftOut has a row, a tip and a cost line, and the click goes to the lift or nowhere
    {
      const off = [1, 2, 3, 4].map((detail) => P(A, BIND.PROBLEM.SkiingOff, detail <= 2 ? 3 : 2, { detail })), out = P(A, BIND.PROBLEM.LiftOut, 2);
      eq("T-off.1 codes 40 SkiingOff and 41 LiftOut: the C# values, one variant per detail, no click and the lift, warning glyphs",
        [/SkiingOff = (\d+),/.exec(hubRulesCs)?.[1], /LiftOut = (\d+),/.exec(hubRulesCs)?.[1], BIND.PROBLEM.SkiingOff, BIND.PROBLEM.LiftOut, off.map(R.problemVariant), R.problemVariant(out),
          off.map(R.problemClick), R.problemClick(out), [...off, out].every((p) => R.problemIcon(p).tone === "warn")],
        ["40", "41", 40, 41, ["skiingOffForNow", "skiingOff", "trailsOffForNow", "trailsOff"], "liftOut", [null, null, null, null], "lift", true]);
      const status = read(path.join("hub", "StatusBlock.tsx")), looks = read(path.join("hub", "WorthALook.tsx")), tips = status.slice(status.indexOf("function problemTip("));
      const variants = [...off.map(R.problemVariant), "liftOut"];
      eq("T-off.2 each of them has its row text, its tip and its cost line in the Overview",
        [variants.filter((v) => !status.includes(`case "${v}": return`)), variants.filter((v) => !tips.includes(`case "${v}":`)), variants.filter((v) => !looks.includes(`\n  ${v}: HUB_LOC.`))], [[], [], []]);
      const text = read(path.join("hub", "hubText.ts")), keys = ["PROBLEM[SkiingOffForNow]", "PROBLEM[SkiingOff]", "PROBLEM[TrailsOffForNow]", "PROBLEM[TrailsOff]", "PROBLEM[LiftOut]", "PROBLEM_TIP[SkiingOff]", "PROBLEM_TIP[TrailsOff]", "PROBLEM_TIP[LiftOut]"];
      const lines = keys.map((k) => { const at = text.indexOf(`["SkiResort.Hub.${k}", "`); return at < 0 ? k + " is missing" : text.slice(at, text.indexOf("],", at)); });
      eq("T-off.3 their texts name no file, log or other word of the program", lines.filter((l) => /is missing|\blog\b|exception|custody|code/i.test(l)), []);
      const area = (index) => ({ sign: { index, version: 1 }, kind: 0, name: "x", liftRows: 1, runs: 1, lodges: 1 }), all = [7, 8].map((index) => P({ index, version: 1 }, BIND.PROBLEM.SkiingOff, 3, { detail: 2 }));
      eq("T-off.4 skiing is off in every area at once: the Overview says it once, the list of areas in each row",
        [OV.otherAreaFaults([area(7), area(8)], all, [], [], area(7)).length, OV.otherAreaFaults([area(7), area(8)], all, [], [], null).length,
          [7, 8].map((i) => OV.areaFault(area(i), all, [], null, null)?.row.code)], [0, 2, [40, 40]]);
    }
    // The numbers under a record are several text nodes: the game stacks them unless the cell is a flex row
    eq("T-record.row the numbers of a record stand in a flex row",
      /\.recordFacts \{[^}]*display: flex;\s*flex-direction: row;/.test(read(path.join("hub", "hub.module.scss"))), true);
    // A lift with a ruined station: its own row, word, line and icon, never "no power"
    {
      const D = BIND.LIFT_STATUS.Destroyed, p = P(A, BIND.PROBLEM.LiftRuin, 2), row = { status: D, billedReduced: true, billedClosed: false };
      eq("T-ruin.1 code 42 LiftRuin and LIFT_STATUS.Destroyed: variant, click, icon, dot, line 2 by day and night, bill, reasons",
        [/LiftRuin = (\d+),/.exec(hubRulesCs)?.[1], BIND.PROBLEM.LiftRuin, R.problemVariant(p), R.problemClick(p), R.problemIcon(p).src, R.liftMark(D),
          [BIND.LIFT_CLOSED_WHY.Destroyed, BIND.LIFT_CLOSED_WHY.Night].map((w) => R.liftClosedLine(D, w, true, true)), R.liftCostReason(row),
          R.liftReasons([{ status: D, entity: { index: 1, version: 1 } }], null).parts, R.todayLifts([{ status: D, entity: { index: 1, version: 1 } }], new Set())],
        ["42", 42, "liftRuin", "lift", "Media/Game/Notifications/Destroyed.svg", { ring: false, tone: "warn" }, ["ruin", "ruin"], "destroyed",
          [{ kind: "debris", n: 1 }], { kind: "closed", stopped: 1 }]);
    }
    // r143: the line levels are C#'s (LiftRiderRules): minutes of loading and floors in people, one pure rule on each side
    eq("T-r143.1 the line levels are C#'s: row 8 / 6 min, band 15 / 10 min of loading; floors 6 / 4 (row), 12 / 8 (band)",
      [constOf(/RowOnMin = (\d+)f/), constOf(/RowOffMin = (\d+)f/), constOf(/LongLineOnMin = (\d+)f/), constOf(/LongLineOffMin = (\d+)f/),
        constOf(/RowOnFloor = (\d+)/), constOf(/RowOffFloor = (\d+)/), constOf(/LongLineOnFloor = (\d+)/), constOf(/LongLineOffFloor = (\d+)/)],
      [R.LIFT_LINE_ROW_ON_MIN, R.LIFT_LINE_ROW_OFF_MIN, R.LIFT_LINE_BAND_ON_MIN, R.LIFT_LINE_BAND_OFF_MIN,
        R.LIFT_LINE_ROW_ON_FLOOR, R.LIFT_LINE_ROW_OFF_FLOOR, 12, 8]);
    eq("T-r143.2 the tip says a quarter of the hourly capacity: the band's on level is 15 minutes of an hour",
      [R.LIFT_LINE_BAND_ON_MIN / 60], [0.25]);
    eq("T-r143.3 lineLimit: capacity x minutes / 60 rounded down, at least the floor; unknown capacity -1 (C# LineLimit)",
      [R.lineLimit(1200, 15, 12), R.lineLimit(1200, 8, 6), R.lineLimit(100, 15, 12), R.lineLimit(30, 15, 12), R.lineLimit(0, 15, 12), R.lineLimit(-1, 15, 12),
        R.lineLimit(NaN, 15, 12), R.lineLimit(Infinity, 15, 12)],
      [300, 160, 25, 12, -1, -1, -1, -1]);
    eq("T-r143.4 liftLineRowShown: on above 8 min of loading, held down to 6, off at or under; unknown capacity never; a wobble does not flicker",
      [R.liftLineRowShown(false, 160, 1200), R.liftLineRowShown(false, 161, 1200), R.liftLineRowShown(true, 121, 1200), R.liftLineRowShown(true, 120, 1200),
        R.liftLineRowShown(true, 500, 0), R.liftLineRowShown(false, 500, NaN), R.liftLineRowShown(false, 0, 1200),
        [165, 155, 162, 150, 170, 130, 125].reduce((st, n) => { const on = R.liftLineRowShown(st.on, n, 1200); return { on, flips: st.flips + (on !== st.on ? 1 : 0) }; }, { on: false, flips: 0 }).flips],
      [false, true, true, false, false, false, false, 1]);
    eq("T-r143.5 lineOver: more than, never equal; a slow lift needs more than the floor",
      [R.lineOver(300, 1200, 15, 12), R.lineOver(301, 1200, 15, 12), R.lineOver(12, 30, 15, 12), R.lineOver(13, 30, 15, 12), R.lineOver(NaN, 1200, 15, 12)],
      [false, true, false, true, false]);
    eq("T-r143.6 lineLongerThanRide: line x 3600 / capacity above the ride seconds; no line, capacity or ride: no",
      [R.lineLongerThanRide(300, 2400, 420), R.lineLongerThanRide(200, 2400, 420), R.lineLongerThanRide(0, 2400, 420), R.lineLongerThanRide(300, 0, 420),
        R.lineLongerThanRide(300, 2400, 0), R.lineLongerThanRide(300, 2400, NaN)],
      [true, false, false, false, false, false]);
    {
      const near = (x) => x && [x.waitMin, x.rideMin, Math.round(x.waitShare * 100), Math.round(x.rideShare * 100)];
      eq("T-cards.1 the two bars of a lift have one scale: 10 minutes, or the longer one; nothing without a capacity or a ride; the wait is long when C# says so",
        [near(CR.liftTimes(80, 2400, 420)), near(CR.liftTimes(320, 2400, 420)), near(CR.liftTimes(0, 2400, 420)), near(CR.liftTimes(800, 2400, 420)), CR.liftTimes(5, -1, 420), CR.liftTimes(5, 2400, 0), R.lineLongerThanRide(320, 2400, 420), R.lineLongerThanRide(80, 2400, 420)],
        [[2, 7, 20, 70], [8, 7, 80, 70], [0, 7, 0, 70], [20, 7, 100, 35], null, null, true, false]);
      const tokens = read(path.join("hub", "hub.module.scss")), token = (n) => (new RegExp("--" + n + ": rgba\\(([^)]*), 1\\)").exec(tokens) || [])[1], hex = (h) => [1, 3, 5].map((i) => parseInt(h.slice(i, i + 2), 16)).join(", ");
      const hue = { flat: "Flat", green: "Green", blue: "Blue", black: "Black", dblack: "Black", euGreen: "Green", euBlue: "Blue", euRed: "Red", euBlack: "Black", euRoute: "Route" };
      eq("T-cards.9 the steep piece of a trail's slope has the color of its level's mark", CR.LEVEL_COLOR, Object.fromEntries(Object.entries(hue).map(([k, v]) => [k, `rgb(${token("hubDiff" + v)})`])));
      const sb = (o, shut, over) => { const b = CR.trailSnowBar(Object.assign({ snowPct: 70, snowEstimated: false, openState: 1 }, o), !!shut, !!over, R.TRAIL_OPEN_SHARE_PCT); return b && [b.pct, b.share, b.word, b.mark]; };
      eq("T-cards.10 the snow bar: the mark stands where a closed or patchy trail opens; no word while something else shuts it; nothing when not measured or off-season",
        [sb({}), sb({ openState: 2, snowPct: 96 }), sb({ openState: 0, snowPct: 34 }), sb({}, true), sb({ openState: 0 }, false, true), sb({ openState: 2 }, false, true), sb({ snowEstimated: true }), sb({ snowPct: -1 }), sb({ openState: -1 })],
        [[70, 0.7, 1, 0.6], [96, 0.96, 2, -1], [34, 0.34, 0, 0.6], [70, 0.7, -1, 0.6], null, [70, 0.7, 2, -1], null, null, null]);
      eq("T-cards.2 the colors of the pictures are the tokens'", [CR.PIC_COLOR.warn, CR.PIC_COLOR.accent], [`rgb(${token("hubOnDarkCaution")})`, `rgb(${hex(/--accentColorNormal: (#\w+)/.exec(fs.readFileSync(path.join(__dirname, "..", "harness", "index.html"), "utf8"))[1])})`]);
      // the minute words are gone from every player-facing wait
      const text = read(path.join("hub", "hubText.ts")), locale = fs.readFileSync(path.join(__dirname, "..", "..", "SkiResortMod", "LocaleEN.cs"), "utf8");
      eq("T-r143.7 no player text names a wait in minutes for a line; the rows say people in line. Only the card of a lift has the minutes, beside those of the ride",
        [/min wait|Longest wait|Time until the last skier|wait for the last skier/.test(text), /min wait|Longest wait|Time until the last skier|wait for the last skier/.test(locale),
          text.includes('"{N} in line"'), locale.includes('{ "SkiResort.Sign.LINE", "{N} in line" }'), locale.includes('{ "SkiResort.Sign.LINE[None]", "No line" }'),
          text.includes('"Longest line"'), text.includes('"People in line at {TIME}: {N}."')],
        [false, false, true, true, true, true, true]);
    }
    eq("T-r141.6 capacityInRiders: summer and only trams carry; a chairlift carrying, no carrying lift, or winter reads skiers",
      [R.capacityInRiders([{ type: "tram", capacityPerHour: 1734 }, { type: "detachable", capacityPerHour: -1 }], true),
        R.capacityInRiders([{ type: "tram", capacityPerHour: 1734 }, { type: "detachable", capacityPerHour: 2400 }], true),
        R.capacityInRiders([{ type: "tram", capacityPerHour: 1734 }], false), R.capacityInRiders([{ type: "tram", capacityPerHour: -1 }], true), R.capacityInRiders([], true)],
      [true, false, false, false, false]);
    {
      // the tile counts what the list calls Open (the summer tram scenario): open = complete - closed, the list's Open = rows Running with no closedWhy
      const win = {};
      vm.runInNewContext(fs.readFileSync(path.resolve(__dirname, "..", "harness", "scenarios.js"), "utf8"), { window: win, Math, Object, JSON });
      const sc = win.SkiScenarios["Ash Flat, closed for the summer, a tram open"];
      const tile = R.liftsTile(sc.resorts[0], sc.resortLive[0]);
      const listOpen = sc.lifts.filter((l) => R.liftRowShown(l.status, 0).status === 0).length;
      eq("T-r141.7 summer, a tram open: the Lifts tile reads 1 / 3 and the list has one Open; the total reads riders/h",
        [tile.open, tile.drawn, listOpen, R.capacityInRiders(sc.lifts, true), R.liftsCapacitySum(sc.lifts), sc.resorts[0].capacityPerHour],
        [1, 3, 1, true, 1734, 1734]);
    }
    {
      // C# side: the tile's "open" and the list's "Open" are one rule (HubRules.LiftCarriesNow vs LiftStatusOf + closedWhy None), pinned in ResortBatch
      const t = fs.readFileSync(path.join(__dirname, "..", "..", "..", "tests", "ResortBatch", "HubRulesTests.cs"), "utf8");
      eq("T-r141.8 ResortBatch pins the tile / list rule (HubRules.LiftCarriesNow == status Running and no closedWhy) and the long-line row",
        [t.includes("HK-r141a"), t.includes("HK-r141b")], [true, true]);
    }
  }

  // T-r146 hub wave 5 (truth and polish from the r140 check): one word per state, the summer's own price line, the receipt's factor,
  // the closed lift's riders, short month names, the capacity fixture and the pre-season pass row.
  {
    const S = BIND.LIFT_STATUS, W = BIND.LIFT_CLOSED_WHY, F = BIND.LIFT_FEED;
    const L = (i, status) => ({ entity: E(i), status, lastRideMin: -1 });
    eq("T-r146.1 todayStoppedNoPower: every stopped lift without power reads the list's word; a missing section or stopped chairs keep 'stopped'; none stopped: no",
      [R.todayStoppedNoPower([L(1, S.NoPower), L(2, S.NoPower), L(3, S.Running)]), R.todayStoppedNoPower([L(1, S.NoPower), L(2, S.SectionMissing)]),
        R.todayStoppedNoPower([L(1, S.ChairsStopped)]), R.todayStoppedNoPower([L(1, S.Running), L(2, S.Closed)]), R.todayStoppedNoPower([L(1, S.Unfinished), L(2, S.NoPower)]),
        R.todayStoppedNoPower([])],
      [true, false, false, false, true, false]);
    const run = new Set([BIND.entityId(E(1)), BIND.entityId(E(2))]);
    const cnt = (i, feed) => ({ entity: E(i), feed });
    eq("T-r146.2 liftsWithoutRiders: running lifts that get no skiers (NoWayIn, OnlyFromUnfed); a closed one or a fed one does not count; not ready: 0",
      [R.liftsWithoutRiders([cnt(1, F.NoWayIn), cnt(2, F.Lodge), cnt(3, F.NoWayIn)], run), R.liftsWithoutRiders([cnt(1, F.OnlyFromUnfed), cnt(2, F.NoWayIn)], run),
        R.liftsWithoutRiders(null, run), R.liftsWithoutRiders([cnt(1, F.Unknown)], run)],
      [1, 2, 0, 0]);
    // r152 (D14): the Lifts tile's tip names the open lifts no skier reaches; the island lift stays counted open (5 / 7 stays 5 / 7)
    const SG152 = { index: 900, version: 1 }, OTHER152 = { index: 901, version: 1 };
    const lr152 = (i, status, sign = SG152) => ({ entity: E(i), sign, status });
    const nr152 = (i, feed, closed = false, closedWhy = 0) => ({ entity: E(i), feed, closed, closedWhy });
    const lifts152 = [lr152(1, BIND.LIFT_STATUS.Running), lr152(2, BIND.LIFT_STATUS.Running), lr152(3, BIND.LIFT_STATUS.Running), lr152(4, BIND.LIFT_STATUS.Running, OTHER152)];
    const rid152 = (rows, sign = SG152, ready = true) => ({ ready, sign, lifts: rows });
    eq("T-r152.1 liftsOpenNoRiders: a running lift of the area that no skier reaches counts; a closed one, a fed one, another area's snapshot, not ready, none open: 0; at most the open count",
      [R.liftsOpenNoRiders(lifts152, rid152([nr152(1, F.NoWayIn), nr152(2, F.Lodge), nr152(3, F.Skiing)]), SG152, 3),
        R.liftsOpenNoRiders(lifts152, rid152([nr152(1, F.NoWayIn, true), nr152(2, F.OnlyFromUnfed)]), SG152, 2),
        R.liftsOpenNoRiders(lifts152, rid152([nr152(1, F.NoWayIn)], OTHER152), SG152, 3),
        R.liftsOpenNoRiders(lifts152, rid152([nr152(1, F.NoWayIn)], SG152, false), SG152, 3),
        R.liftsOpenNoRiders(lifts152, rid152([nr152(1, F.NoWayIn), nr152(2, F.NoWayIn)]), SG152, 1),
        R.liftsOpenNoRiders(lifts152, rid152([nr152(1, F.NoWayIn)]), SG152, 0),
        R.liftsOpenNoRiders(lifts152, rid152([nr152(4, F.NoWayIn)]), SG152, 3),
        R.liftsOpenNoRiders(lifts152, null, SG152, 3)],
      [1, 1, 0, 0, 1, 0, 0, 0]);
    // r154 (W4): the lodge base's label names C#'s lodge season (contract 103); never "summer" in the fall; -1 reads the summer flag
    {
      const LS = BIND.LODGE_SEASON;
      const ll = (x) => Object.assign({ lodgesActive: 2, lodgesOffSeason: 0, summer: true, lodgeSeason: -1 }, x);
      const score = fs.readFileSync(path.join(csDir, "Systems", "SkiResortScore.cs"), "utf8");
      eq("T-r154.1 lodgeBaseLabelKey: full / summer / spring / fall / quiet summer / closed winter by lodgeSeason; unknown reads summer; no lodge and closed lodges first; C# share 0.25",
        [R.lodgeBaseLabelKey(ll({ lodgeSeason: LS.Full, summer: false })), R.lodgeBaseLabelKey(ll({ lodgeSeason: LS.Summer })), R.lodgeBaseLabelKey(ll({ lodgeSeason: LS.Spring })),
          R.lodgeBaseLabelKey(ll({ lodgeSeason: LS.Autumn })), R.lodgeBaseLabelKey(ll({ lodgeSeason: LS.SummerQuiet })), R.lodgeBaseLabelKey(ll({ lodgeSeason: LS.Winter })),
          R.lodgeBaseLabelKey(ll({})), R.lodgeBaseLabelKey(ll({ summer: false })), R.lodgeBaseLabelKey(ll({ lodgesActive: 0, lodgesOffSeason: 2, lodgeSeason: LS.Autumn })),
          R.lodgeBaseLabelKey(ll({ lodgesActive: 0, lodgeSeason: LS.Spring })), R.lodgeBaseLabelKey(null),
          /OffSeasonLodgeShare = 0\.25;/.test(score), /receiptLodgeBaseFall: \["[^"]+", "[^"]*summer/.test(fs.readFileSync(path.join(srcDir, "hub", "hubText.ts"), "utf8"))],
        ["receiptLodgeBase", "receiptLodgeBaseHalf", "receiptLodgeBaseSpring", "receiptLodgeBaseFall", "receiptLodgeBaseQuiet", "receiptLodgeBaseTrailsClosed",
          "receiptLodgeBaseHalf", "receiptLodgeBase", "receiptLodgeBaseClosed", "receiptLodgeBaseNone", "receiptLodgeBase", true, false]);
    }
    const money = fs.readFileSync(path.join(csDir, "Systems", "SkiMoneyRules.cs"), "utf8");
    eq("T-r146.3 sightseeingFare mirrors C# SkiMoneyRules.SightseeingFare (50 %, step 5 half up, at least 5): 135 -> 70, 100 -> 50, 5 -> 5, 0 / unknown -> 0",
      [/SightseeingFarePercent = 50;/.test(money) && R.SIGHTSEEING_FARE_PERCENT === 50, R.sightseeingFare(135), R.sightseeingFare(100), R.sightseeingFare(5), R.sightseeingFare(0), R.sightseeingFare(-1),
        R.sightseeingFare(145), R.sightseeingFare(200)],
      [true, 70, 50, 5, 0, 0, 75, 100]);
    const row3 = { liftRows: 3 };
    const lv = (x) => Object.assign({ summer: false, seasonHint: 1, liftsComplete: 3, liftsClosed: 0 }, x);
    eq("T-r146.4 priceLineMode: winter the demand word; summer with a tram open the fare; summer with nothing open the off-season (never 'guests turned away')",
      [R.priceLineMode(row3, lv({})), R.priceLineMode(row3, lv({ summer: true, liftsClosed: 2 })), R.priceLineMode(row3, lv({ summer: true, liftsClosed: 3 })),
        R.priceLineMode(null, lv({ summer: true })), R.priceLineMode(row3, lv({ seasonHint: BIND.SEASON_HINT.ClosedForSummer, liftsClosed: 3 }))],
      ["ski", "tram", "off", "ski", "off"]);
    eq("T-r146.5 diminishingPct: the step as a factor (terrain / sum in percent); unknown or no sum -1",
      [Math.round(R.diminishingPct(70.7, 313) * 10) / 10, Math.round(R.diminishingPct(93.8, 550) * 10) / 10, R.diminishingPct(10, 0), R.diminishingPct(-1, 50), R.diminishingPct(60, 50)],
      [22.6, 17.1, -1, -1, 100]);
    const rc = (x) => Object.assign({ service: 0, closed: false, closedWhy: 0, chair: 9 }, x);
    eq("T-r146.6 liftStillRiding: a closed lift (service Closed, the player's Close, any closedWhy) with riders aboard; open or empty: no",
      [R.liftStillRiding(rc({ service: BIND.LIFT_SERVICE.Closed })), R.liftStillRiding(rc({ closed: true })), R.liftStillRiding(rc({ closedWhy: W.Night })),
        R.liftStillRiding(rc({})), R.liftStillRiding(rc({ service: BIND.LIFT_SERVICE.Closed, chair: 0 })), R.liftStillRiding(null)],
      [true, true, true, false, false, false]);
    // r160 O2: a closed lift's walkers out of the lodge; a summer tram's riders are sightseers
    eq("T-r160.1 liftStillOnWay / liftRidersSightseeing: walkers to a closed lift (any close) read still on the way; a tram in summer only is sightseeing",
      [R.liftStillOnWay({ service: BIND.LIFT_SERVICE.Closed, closed: false, closedWhy: 0, way: 41 }), R.liftStillOnWay({ service: 0, closed: true, closedWhy: 0, way: 3 }),
        R.liftStillOnWay({ service: 0, closed: false, closedWhy: 0, way: 41 }), R.liftStillOnWay({ service: BIND.LIFT_SERVICE.Closed, closed: true, closedWhy: 0, way: 0 }),
        R.liftStillOnWay(null), R.liftRidersSightseeing(true, { type: "tram" }), R.liftRidersSightseeing(false, { type: "tram" }), R.liftRidersSightseeing(true, { type: "gondola" }),
        R.liftRidersSightseeing(true, null)],
      [true, true, false, false, false, true, false, false, false]);
    eq("T-r146.7 monthShortCut: the vanilla English 'June', 'July', 'Sept' read three letters; 'Aug' and names in other languages stay",
      [R.monthShortCut("June", "Jun"), R.monthShortCut("July", "Jul"), R.monthShortCut("Sept", "Sep"), R.monthShortCut("Aug", "Aug"), R.monthShortCut("juin", "Jun"), R.monthShortCut("Mai", "May")],
      ["Jun", "Jul", "Sep", "Aug", "juin", "Mai"]);
    eq("T-r146.8 presaleShown: the pre-season row only while it is a part of the season's figure (not the Income head's figure a third time)",
      [R.presaleShown({ passesPreSeason: 12, passesSoldSeason: 12, passIncomePreSeason: 9600, passIncomeSeason: 9600 }),
        R.presaleShown({ passesPreSeason: 12, passesSoldSeason: 20, passIncomePreSeason: 9600, passIncomeSeason: 17600 }),
        R.presaleShown({ passesPreSeason: 0, passesSoldSeason: 20, passIncomePreSeason: 0, passIncomeSeason: 17600 })],
      [false, true, false]);
    // the harness fixtures tell the truth (r140 D1: "2 / 3" and 3,600/h beside one open 2,400/h lift)
    const win = {};
    vm.runInNewContext(fs.readFileSync(path.resolve(__dirname, "..", "harness", "scenarios.js"), "utf8"), { window: win, Math, Object, JSON });
    const shotOf = (name) => {
      const sc = win.SkiScenarios[name];
      const ash = sc.lifts.filter((l) => BIND.sameEntity(l.sign, sc.resorts[0].sign));
      const tile = R.liftsTile(sc.resorts[0], sc.resortLive[0]);
      return [tile.open, tile.drawn, R.liftsCapacitySum(ash), sc.resorts[0].capacityPerHour];
    };
    eq("T-r146.9 the base fixture: Lift 2 has no power, so 1 / 3 and 2,400/h (row sum = area total); the long line: Lift 2 runs, 2 / 3 and 3,600/h",
      [shotOf("Ash Flat (runs, lifts, problems)"), shotOf("Ash Flat (runs, lifts, problems), a long line")],
      [[1, 3, 2400, 2400], [2, 3, 3600, 3600]]);
    // the texts: one word per state, the off-season line, the short band warning, the C# rule and the gate
    const ht = fs.readFileSync(path.join(srcDir, "hub", "hubText.ts"), "utf8");
    const txt = (k) => (ht.match(new RegExp("\\b" + k + ': \\["[^"]+", "([^"]*)"\\]')) || [, null])[1];
    const hubRulesCs = fs.readFileSync(path.join(csDir, "Systems", "HubRules.cs"), "utf8");
    const stats = fs.readFileSync(path.join(csDir, "Systems", "SkiResortStatsSystem.cs"), "utf8");
    eq("T-r146.10 texts: r191 H5 '{N} no power' as a reason of the Lifts row; October's 'Closed for the season'; the island warning fits; C# LiftCapacityNow feeds the row, RunningCapacity the area sum",
      [txt("todayReasonNoPower"), txt("statusLineOffSeason"), txt("problemLiftNoRidersWay"), txt("todayAllOpenNoRiders"),
        /LiftCapacityNow\(float capacity, LiftClosedWhy closedWhy\)/.test(hubRulesCs), /capacity = HubRules\.LiftCapacityNow\(capacity, why\);\s*float running = HubRules\.RunningCapacity\(capacity, takesRiders\);/.test(stats)],
      ["{N} without power", "Closed for the season · opens in {MONTH}", "{NAME}: skiers cannot reach it", "All open · {N} without riders", true, true]);
  }

  // T-r191 hub polish: the Lifts row's reasons, "Limited", the empty Events line, the idle lifts' power rows,
  // the day ledger's new events, the summer Guests rows, the Buildings tile before its first rows and the texts.
  {
    const S = BIND.LIFT_STATUS, W = BIND.LIFT_CLOSED_WHY;
    const L = (i, status, type = "chair") => ({ entity: E(i), status, type, lastRideMin: -1 });
    const C = (i, closedWhy, closed = false) => ({ entity: E(i), closed, closedWhy });
    const r1 = R.liftReasons([L(1, S.Running), L(2, S.Running), L(3, S.Closed), L(4, S.Closed), L(5, S.Closed), L(6, S.NoPower), L(7, S.NoPower), L(8, S.Unfinished)],
      [C(3, W.Storm), C(4, W.Storm), C(5, W.Storm)]);
    eq("T-r191.1 liftReasons: 2 of 7 running, 3 storm hold, 2 no power (the r187 storm-and-cut frame); an unfinished lift does not count",
      [r1.running, r1.counted, r1.parts], [2, 7, [{ kind: "storm", n: 3 }, { kind: "noPower", n: 2 }]]);
    const r2 = R.liftReasons([L(1, S.Running), L(2, S.Closed), L(3, S.NoPower), L(4, S.ChairsStopped), L(5, S.Closed), L(6, S.Closed)],
      [C(2, W.Storm), C(5, W.Debris), C(6, W.Player, true)]);
    eq("T-r191.2 liftReasons: five reasons fold the 3rd on into 'other' (storm, no power, then debris + stopped + closed = 3)",
      r2.parts, [{ kind: "storm", n: 1 }, { kind: "noPower", n: 1 }, { kind: "other", n: 3 }]);
    const allRun = { kind: "all" }, someClosed = { kind: "closedSome", n: 1 }, night = { kind: "night", stopped: 0 };
    const rClosed = R.liftReasons([L(1, S.Running), L(2, S.Closed)], [C(2, W.Player, true)]);
    eq("T-r191.3 liftsLimited: a storm hold or a cut while others run is Limited; a player close or nothing running is not",
      [R.liftsLimited(r1, { kind: "closedStopped", closed: 3, stopped: 2 }), R.liftsLimited(rClosed, someClosed), R.liftsLimited(r1, night),
        R.liftsLimited(R.liftReasons([L(1, S.Running)], []), allRun)],
      [true, false, false, false]);
    eq("T-r191.4 noEventsWord: calm only while nothing is out but plain closes and no band row warns",
      [R.noEventsWord(r1, false), R.noEventsWord(rClosed, false), R.noEventsWord(rClosed, true), R.noEventsWord(R.liftReasons([L(1, S.Running)], []), false)],
      ["none", "calm", "none", "calm"]);
    const NP = (i) => ({ sign: E(90), code: BIND.PROBLEM.LiftNoPower, severity: 2, subject: E(i), subjectTop: NUL, name: "Lift " + i });
    const idleNight = R.liftsIdleNow([L(6, S.NoPower), L(7, S.NoPower)], new Set([BIND.entityId(E(6))]), false);
    const idleSummer = R.liftsIdleNow([L(6, S.NoPower), L(7, S.NoPower, "tram")], new Set(), true);
    eq("T-r191.5 bandRowsShown + liftsIdleNow: a lift closed for the night or the season does not list its power; a summer tram still does",
      [R.bandRowsShown([NP(6), NP(7)], idleNight).map((p) => p.subject.index), R.bandRowsShown([NP(6), NP(7)], idleSummer).map((p) => p.subject.index),
        R.bandRowsShown([NP(6)], new Set()).length],
      [[7], [7], 1]);
    eq("T-r191.5b bandRowsListed: the panel keeps the row of an idle lift as a hint, a lift that should run stays a fault, other rows stay",
      [R.bandRowsListed([NP(6), { ...NP(7), code: BIND.PROBLEM.LiftUnfinished }, { ...NP(7), code: BIND.PROBLEM.LiftNoRiders, severity: 1 }], idleNight).map((p) => [p.code, p.severity]), R.bandRowsListed([NP(6), NP(7)], idleNight).map((p) => p.severity), R.bandRowsListed([{ ...NP(6), code: BIND.PROBLEM.LiftUnfinished }], idleNight)[0].severity,
        ["StatusBlock", "OverviewPage"].every((f) => /foldBandRows\(bandRowsListed\(/.test(fs.readFileSync(path.join(srcDir, "hub", f + ".tsx"), "utf8")))],
      [[[BIND.PROBLEM.LiftUnfinished, 2], [BIND.PROBLEM.LiftNoPower, 1], [BIND.PROBLEM.LiftNoRiders, 1]], [2], 2, true]);
    eq("T-r191.6 liftNameList joins whole names ('Lift 6, Lift 7', never 'Lift 6, 7')", R.liftNameList(["Lift 6", "Lift 7"]), "Lift 6, Lift 7");
    eq("T-r191.7 DAY_SAMPLE_MIN_RIDES: Busiest lift / Longest line wait for a sample", R.DAY_SAMPLE_MIN_RIDES >= 5, true);
    eq("T-r191.8 buildingsTileShown: null before C#'s first rows, the tile's numbers after",
      [BR.buildingsTileShown([], []), BR.buildingsTileShown(null, []) === null, !!BR.buildingsTileShown([{ kind: 0 }], [])], [null, true, true]);
    const ht = fs.readFileSync(path.join(srcDir, "hub", "hubText.ts"), "utf8");
    const txt = (k) => (ht.match(new RegExp("\\b" + k + ': \\["[^"]+", "([^"]*)"\\]')) || [, null])[1];
    eq("T-r191.9 texts: the reasons row, Limited, the neutral empty line, the easing storm, the evacuation, the sweep start, Open until",
      [txt("todayLiftsRunningTwo"), txt("statusLimited"), txt("todayNoEventsYet"), txt("todayEventStormEasing"), txt("todayEventRidersReleased"),
        txt("todayEventSweepStart"), txt("liftRunsUntil"), txt("todayReasonStorm")],
      ["{RUN} of {ALL} open · {A} · {B}", "Partly open", "No events yet today.", "{NAME} open again: storm easing", "{NAME}: {N} riders evacuated",
        "Evening sweep started: {N} trails", "Open until {TIME}", "{N} closed by a storm"]);
    const read = (f) => fs.readFileSync(path.join(srcDir, "hub", f), "utf8");
    const today = read("TodayCard.tsx"), skier = read("SkierFolds.tsx"), lt = read("LiftTable.tsx"), sb = read("StatusBlock.tsx"), hv = read("HistoryView.tsx");
    eq("T-r191.10 sources: TodayCard words the two new events and gates the busiest lift; SkierFolds splits the summer; LiftTable says Open until; StatusBlock filters idle lifts and says Limited; History keeps its headers with the charts and explains the hatch",
      [/SKI_DAY_EVENT\.RidersReleased/.test(today), /SKI_DAY_EVENT\.PatrolSweepStart/.test(today), /DAY_SAMPLE_MIN_RIDES/.test(today),
        /todaySummer\(l\)/.test(skier) && /WinterFolds/.test(skier), /HUB_FMT\.liftRunsUntil/.test(lt),
        /bandRowsListed\(/.test(sb) && /HUB_LOC\.statusLimited/.test(sb), (hv.match(/styles\.pagerKeepTail/g) || []).length >= 2, /historyGap\), hatch: true/.test(hv)],
      [true, true, true, true, true, true, true, true]);
    eq("T-r191.11 SKI_DAY_EVENT appends RidersReleased 22 and PatrolSweepStart 23 (C# SkiDayEventKind, append-only)",
      [BIND.SKI_DAY_EVENT.RidersReleased, BIND.SKI_DAY_EVENT.PatrolSweepStart], [22, 23]);
  }

  // The night hub: a lift without power that is closed for the night is idle in the Lifts row too, as in the band
  {
    const S = BIND.LIFT_STATUS, W = BIND.LIFT_CLOSED_WHY;
    const L = (i, status) => ({ entity: E(i), status, type: "chair", lastRideMin: 1260 });
    const C = (i, closedWhy, closed = false) => ({ entity: E(i), closed, closedWhy });
    // five lifts closed for the night, two of them also without power (the outage is still on)
    const lifts = [L(1, S.Running), L(2, S.Running), L(3, S.Running), L(4, S.NoPower), L(5, S.NoPower)];
    const counts = [C(1, W.Night), C(2, W.Night), C(3, W.Night), C(4, W.Night), C(5, W.Night)];
    const nightIds = R.nightLiftIds(counts);
    const NP = (i) => ({ sign: E(90), code: BIND.PROBLEM.LiftNoPower, severity: 2, subject: E(i), subjectTop: NUL, name: "Lift " + i });
    const band = R.bandRowsShown([NP(4), NP(5)], R.liftsIdleNow(lifts, nightIds, false));
    const reasons = R.liftReasons(lifts, counts);
    eq("T-r194.1 night: the Lifts row, the status line and the band agree; idle lifts list no power (Closed for the night, no band row, calm, not Limited)",
      [R.todayLifts(lifts, R.closedLiftIds(counts), nightIds), R.areaLifts(lifts, counts), band.length, R.todayStoppedNoPower(lifts, nightIds),
        reasons.parts, R.noEventsWord(reasons, band.length > 0), R.liftsLimited(reasons, R.areaLifts(lifts, counts))],
      [{ kind: "night", stopped: 0 }, { kind: "night", stopped: 0 }, 0, false, [{ kind: "closed", n: 5 }], "calm", false]);
    // in the lift hours the same cut stays a fault everywhere; a lift whose closedWhy is not Night stays stopped
    const day = [C(1, W.None), C(2, W.None), C(3, W.None), C(4, W.None), C(5, W.None)];
    const dayReasons = R.liftReasons(lifts, day);
    eq("T-r194.2 day: no power still stops a lift in the row, the band, Limited; a night area with one lift not idle keeps 'no power: 1'",
      [R.todayLifts(lifts, R.closedLiftIds(day), R.nightLiftIds(day)), dayReasons.parts, R.liftsLimited(dayReasons, R.areaLifts(lifts, day)),
        R.bandRowsShown([NP(4), NP(5)], R.liftsIdleNow(lifts, R.nightLiftIds(day), false)).length,
        R.todayLifts(lifts, R.closedLiftIds(counts.slice(0, 4).concat([C(5, W.None)])), R.nightLiftIds(counts.slice(0, 4).concat([C(5, W.None)]))),
        R.todayStoppedNoPower(lifts, R.nightLiftIds(counts.slice(0, 4).concat([C(5, W.None)]))),
        /todayStoppedNoPower\(lifts, nightIds\)/.test(fs.readFileSync(path.join(srcDir, "hub", "TodayCard.tsx"), "utf8"))],
      [{ kind: "stopped", n: 2 }, [{ kind: "noPower", n: 2 }], true, 2, { kind: "night", stopped: 1 }, true, true]);
  }

  {
    // loose trail ends (code 37) and the snow stake
    const hubRulesCs = fs.readFileSync(path.join(__dirname, "..", "..", "SkiResortMod", "Systems", "HubRules.cs"), "utf8");
    eq("T-r206.1 code 37 TrailLooseEnd: the C# enum value; one hint row with the count, and the trail's own row marks the end",
      [BIND.PROBLEM.TrailLooseEnd, /TrailLooseEnd = (\d+),/.exec(hubRulesCs)?.[1] === "37", R.problemVariant(P(A, 37, 1, { count: 12 })),
        R.problemClick(P(A, 37, 1, { count: 12 })), R.bandRowsOf([P(A, 4, 2, { pct: 50 }), P(A, 37, 1, { count: 12 })], A).map((p) => p.code),
        /p\.joinTop !== null \|\| p\.joinBottom !== null\) && <Glyph src="Media\/Glyphs\/Warning\.svg"/.test(fs.readFileSync(path.join(srcDir, "hub", "RunList.tsx"), "utf8"))],
      [37, true, "trailLooseEnd", "looseTrail", [4, 37], true]);
    const end = (i, top, bottom) => ({ entity: { index: i, version: 1 }, joinTop: { index: top, version: 1 }, joinBottom: { index: bottom, version: 1 } });
    const none = (i) => ({ entity: { index: i, version: 1 }, joinTop: BIND.NULL_ENTITY, joinBottom: BIND.NULL_ENTITY });
    const list = [none(1), end(2, 5, 0), none(3), { ...none(4), joinBottom: { index: 1, version: 1 } }];
    const hop = (last, rows = list) => { const r = R.nextLooseTrail(rows, last); return r && r.entity.index; };
    eq("T-r206.1b nextLooseTrail: the first loose trail, the next one per click, round again; a trail that is connected or gone since; none",
      [hop(""), hop("2:1"), hop("4:1"), hop("2:1", [none(1), none(2), none(3), list[3]]), hop("9:1"), hop("", [none(1)])], [2, 4, 2, 4, 2, null]);
    const st = (d, n, inches) => { const s = R.snowStake(d, n, inches); return s && [Math.round(s.topCm), +s.depthAt.toFixed(3), +s.newFromAt.toFixed(3), s.ticks.length,
      s.ticks.filter((k) => k.label !== null).map((k) => k.label)]; };
    eq("T-r206.2 snowStake: unknown depth none; 0 in, 30 in with 18 cm new, 120 in the short scale; 150 in and 315 in the tall one (the map's top fits)",
      [R.snowStake(-1, 5, true), st(0, 0, true), st(76.2, 18, true), st(304.8, 0, true), st(381, 61, true), st(800, 101, true)],
      [null, [305, 0, 0, 21, [0, 24, 48, 72, 96, 120]], [305, 0.25, 0.191, 21, [0, 24, 48, 72, 96, 120]], [305, 1, 1, 21, [0, 24, 48, 72, 96, 120]],
        [813, 0.469, 0.394, 17, [0, 80, 160, 240, 320]], [813, 0.984, 0.86, 17, [0, 80, 160, 240, 320]]]);
    eq("T-r206.3 snowStake metric: 0-300 cm by 10, labels every 50; over 300 cm the 800 cm scale; new snow never over the depth; no band without new snow",
      [st(162, 21, false), st(450, 500, false), st(100, -1, false)],
      [[300, 0.54, 0.47, 31, [0, 50, 100, 150, 200, 250, 300]], [800, 0.563, 0, 17, [0, 200, 400, 600, 800]], [300, 0.333, 0.333, 31, [0, 50, 100, 150, 200, 250, 300]]]);
  }

  // The Overview (overviewRules.ts): the list Notices, the first steps, the reason of the attraction, the ski months of the chart
  {
    const A = { index: 7, version: 1 }, B = { index: 8, version: 1 }, NUL = { index: 0, version: 0 }, L1 = { index: 31, version: 1 }, P = BIND.PROBLEM, F = BIND.SEASON_FINDING;
    const prob = (code, severity, o) => Object.assign({ sign: A, code, severity, subject: NUL, subjectTop: NUL, name: "", count: 1, pct: 0, factor: "", more: 0, detail: 0, ifFixed: 0, buildItem: "" }, o);
    const band = (p) => ({ row: p, group: [] }), find = (kind, mask, cost, o) => Object.assign({ kind, monthMask: mask, month: 1, guests: 0, cost, worth: 0, lift: NUL }, o);
    const lifts = [{ entity: L1, name: "Lift 1", costMonth: 900 }], live = { attraction: 40, attractionHeld: false, seasonOpen: 10, seasonClose: 3 };
    const look = (o) => OV.lookRows(Object.assign({ band: [], findings: [], lifts, live, missed: 0, guestLossPct: 0, danger: -1, firstSteps: false, card: null, areas: [] }, o));
    const ids = (rows) => rows.map((r) => r.id), worth = (rows) => rows.map((r) => r.worth && [r.worth.kind, r.worth.value]);
    const lodge = band(prob(P.LodgeNotSlopeside, 1)), noLodge = band(prob(P.NoLodge, 3)), idle = band(prob(P.LiftNoRiders, 2, { subject: L1, name: "Lift 1", detail: 1 })), rating = band(prob(P.RunsRating, 1));
    const all = look({ band: [noLodge, idle, lodge, rating], findings: [find(F.LiftNoTrail, 8, 9000, { lift: L1 }), find(F.OpenLater, 1 << 6, 100), find(F.OpenLater, 1 << 10, 70000)], guestLossPct: 8, missed: 3, danger: 3 });
    eq("T-ov.1 the list: faults in C#'s order, then high danger; hints: missed grooming, then by money, then without a number; the rating row and a finding for a closed month are not listed",
      [ids(all.faults).map((x) => x.replace(/^(p\d+)n.*/, "$1")), all.hints.map((r) => r.kind), worth(all.hints)],
      [["p" + P.NoLodge, "p" + P.LiftNoRiders, "danger"], ["grooming", "finding", "finding", "problem"], [["guests", -8], ["season", -70000], ["season", -9000], null]]);
    eq("T-ov.1b the season card stands first of the hints and under every fault; its hint id is the one C# keeps",
      [look({ missed: 3, guestLossPct: 8, card: { season: 2028, guests: 1200 } }).hints.map((r) => [r.kind, r.id]), look({ band: [noLodge], card: { season: 2028, guests: 1200 } }).faults.length],
      [[["card", "seasoncard"], ["grooming", "groom"]], 1]);
    eq("T-ov.2 the worth of a fault: the attraction a repair adds, else the upkeep of a lift that carries nobody, else none; a held attraction gives none",
      [OV.problemWorth(band(prob(P.NoLodge, 3, { ifFixed: 55 })), 40, lifts), OV.problemWorth(idle, 40, lifts), OV.problemWorth(idle, 40, []), OV.problemWorth(lodge, 40, lifts),
        look({ band: [band(prob(P.NoLodge, 3, { ifFixed: 55 }))], live: Object.assign({}, live, { attractionHeld: true }) }).faults[0].worth],
      [{ kind: "attraction", value: 15 }, { kind: "month", value: -900 }, null, null, null]);
    eq("T-ov.3 the first steps name the missing lift, trail and lodge: the list does not repeat them", ids(look({ band: [noLodge, idle], firstSteps: true }).faults).length, 1);
    eq("T-ov.3b an open lift step names the lift that is not ready: its rows leave the list, also of two lifts in one row; a lift of two types stays",
      [ids(look({ band: [band(prob(P.LiftNoPower, 2, { subject: L1 })), { row: prob(P.LiftUnfinished, 2), group: [prob(P.LiftUnfinished, 2), prob(P.LiftUnfinished, 2)] }, band(prob(P.MixedLiftTypes, 2, { subject: L1 }))], firstSteps: true, liftStep: true }).faults),
        look({ band: [band(prob(P.LiftNoPower, 2, { subject: L1 }))], firstSteps: true }).faults.length], [["p" + P.MixedLiftTypes], 1]);
    const row = (id, fault) => ({ id, fault, kind: "finding", worth: null }), lookLodge = () => look({ band: [lodge] }).hints[0];
    const put = (hid) => ({ ids: hid, until: hid.map(() => 24407), counts: hid.map(() => -1) }), none = () => false;
    const lay = (f, h, hid, fresh) => { const r = OV.lookLayout({ faults: f.map((x) => row(x, true)), hints: h.map((x) => row(x, false)) }, hid ? put(hid) : null, fresh || none); return [ids(r.top), ids(r.more), ids(r.hidden)]; };
    eq("T-ov.4 at most three rows; faults push the hints under More; a hidden hint leaves the list, a fault never does",
      [lay([], ["a", "b", "c", "d"]), lay(["x"], ["a", "b"]), lay(["w", "x", "y", "z"], ["a"]), lay(["x"], ["a", "b"], ["a", "x"]), lay([], [], [])],
      [[["a", "b", "c"], ["d"], []], [["x"], ["a", "b"], []], [["w", "x", "y"], ["z", "a"], []], [["x"], ["b"], ["a"]], [[], [], []]]);
    eq("T-ov.4b a fault of another area alone leaves the hints of this one on the list",
      ids(OV.lookLayout({ faults: [{ id: "x", fault: true, kind: "area", worth: null }], hints: [row("a", false), row("b", false), row("c", false)] }, null, none).top), ["x", "a", "b"]);
    eq("T-ov.4c a row put aside just now keeps its place and is not counted yet", lay([], ["a", "b", "c", "d"], ["b", "d"], (id) => id === "b"), [["a", "b", "c"], [], ["d"]]);
    const closed = (n, sev) => look({ band: [band(prob(P.HazardClosed, sev || 1, { count: n }))] }), aside = (r, count, until) => OV.putAside(r, { ids: [r.id], until: [until], counts: [count] });
    eq("T-ov.4d a hint comes back when it counts more and as a fault; one that counts nothing stays away; C#'s ids of the avalanche rows",
      [aside(closed(2).hints[0], 2, -1), aside(closed(1).hints[0], 2, -1), aside(closed(3).hints[0], 2, -1), aside(closed(2, 2).faults[0], 2, -1), aside(look({ missed: 3, guestLossPct: 8 }).hints[0], -1, 24407), OV.putAside(closed(2).hints[0], null),
        closed(2).hints[0].id, OV.hintId("p", P.HazardDebris, ""), OV.forToday(closed(2).hints[0]), OV.forToday(lookLodge())],
      [{ until: -1 }, { until: -1 }, null, null, { until: 24407 }, null, "p33", "p34", true, false]);
    eq("T-ov.4e what a hint counts: trails, lodges, schools; loose ends by their rows; a lift nothing",
      [closed(2).hints[0], lookLodge(), look({ band: [band(prob(P.SchoolsNotLinked, 1))] }).hints[0], look({ band: [{ row: prob(P.TrailLooseEnd, 1), group: [1, 2, 3] }] }).hints[0], look({ band: [band(prob(P.LiftLongLine, 1, { subject: L1 }))] }).hints[0]].map(OV.hintCount),
      [2, 1, 1, 3, -1]);
    eq("T-ov.5 hint ids: letters and digits, at most 16, the same for the same name, not the same for two names",
      [["Lift 1", "Kaiserschmarrn-Panoramasesselbahn", "日本", ""].every((n) => /^[0-9a-z]{1,16}$/.test(OV.hintId("p", 35, n))), OV.hintId("p", 35, "Lift 1") === OV.hintId("p", 35, "Lift 1"), OV.hintId("p", 35, "Lift 1") === OV.hintId("p", 35, "Lift 2"), OV.hintId("p", 15, "")],
      [true, true, false, "p15"]);
    const area = (sign, o) => Object.assign({ sign, kind: 0, name: "x", liftRows: 1, runs: 1, lodges: 1 }, o);
    eq("T-ov.6 the other areas: the worst fault of each; not the shown area, no hints, no missing first steps",
      [OV.otherAreaFaults([area(A), area(B)], [prob(P.NoLodge, 3), prob(P.LiftNoPower, 2, { sign: B, name: "L" }), prob(P.LodgeNotSlopeside, 1, { sign: B })], [], [], area(A)).map((x) => [x.area.sign.index, x.problem.code]),
        OV.otherAreaFaults([area(A), area(B, { runs: 0 })], [prob(P.NoRuns, 2, { sign: B })], [], [], area(A))], [[[8, P.LiftNoPower]], []]);
    eq("T-ov.6b the area list: guests and net add up over the areas; one unknown term makes the sum unknown; an area nobody has numbers for has no sum",
      [OV.areasTotal([area(A), area(B)], [{ sign: A, runsOpen: 2, guestsThisMonth: 200, netMonth: 9000 }, { sign: B, runsOpen: 0, guestsThisMonth: 0, netMonth: -400 }]),
        OV.areasTotal([area(A), area(B)], [{ sign: A, runsOpen: 2, guestsThisMonth: 200, netMonth: 9000 }, { sign: B, runsOpen: -1, guestsThisMonth: -1, netMonth: 0 }]), OV.areasTotal([area(A)], [])],
      [{ guests: 200, net: 8600 }, { guests: -1, net: null }, { guests: -1, net: null }]);
    const item = (id, o) => Object.assign({ id, locked: false }, o);
    const liftOf = (o) => Object.assign({ entity: L1, name: "Lift 1", state: BIND.LIFT_STATE.Running, powered: true }, o), runs1 = [liftOf({})];
    const shop = [item("baseStation", { cost: 100 }), item("topStation", { cost: 50 }), item("lift", { costPerKm: 200 }), item("runGroomed", { pricePerHa: 10 }), item("lodge", { cost: 500 }), item("lodgeHut", { cost: 300 })];
    const lockedLodges = shop.map((i) => (/^lodge/.test(i.id) ? Object.assign({}, i, { locked: true }) : i));
    eq("T-ov.7 the first steps' price: two stations and 500 m of line, 2 ha of trail, the cheapest lodge; done steps cost nothing; 0 while a price is unknown",
      [OV.firstCost(area(A, { liftRows: 0, runs: 0, lodges: 0 }), [], shop), OV.firstCost(area(A, { lodges: 0 }), runs1, shop), OV.firstCost(area(A, { lodges: 0 }), runs1, []), OV.firstCost(area(A, { lodges: 0 }), runs1, lockedLodges), OV.firstLift(shop), OV.stepsMissing(area(A), runs1), OV.stepsMissing(area(A, { lodges: 0 }), runs1)],
      [570, 300, 0, 0, { type: "fixedGrip", price: 250 }, false, true]);
    // a station alone and a lift without power are no lift: C# counts both in liftRows
    {
      const lone = [liftOf({ state: BIND.LIFT_STATE.StationsOnly })], half = [liftOf({ state: BIND.LIFT_STATE.Unfinished })], dark = [liftOf({ powered: false })], still = [liftOf({ state: BIND.LIFT_STATE.Static })];
      eq("T-ov.7b the lift step is done by a complete lift with power alone; a lift that only needs power costs nothing more",
        [[lone, half, dark, still, runs1, [], [...lone, ...runs1]].map(OV.liftDone), [lone, dark, runs1].map((x) => OV.stepsMissing(area(A), x)), [lone, dark, runs1].map((x) => OV.firstCost(area(A), x, shop)),
          OV.areaFault(area(A), [prob(P.NoLift, 3)], lone, null, null), OV.areaFault(area(A), [prob(P.LiftNoPower, 2, { name: "L" })], dark, null, null)?.row.code],
        [[false, false, false, true, true, false, true], [true, true, false], [250, 0, 0], null, P.LiftNoPower]);
      // The opening guide: one next step with its price, the sum of what misses, and the last step only for a city without a skier
      const G = (row, lifts, skier) => { const s = OV.firstSteps(row, lifts, signShop, skier); return [OV.nextStep(s), s.find((x) => x.key === OV.nextStep(s))?.price ?? null, OV.firstCost(row, lifts, signShop), s.length]; };
      const signShop = [item("sign", { cost: 40 }), ...shop], bare = { runs: 0, lodges: 0 };
      eq("T-ov.7d the guide's next step, its price and the total: no sign, sign, lift, trail, all built, and without the guide", [G(null, [], true), G(area(A, bare), [], true), G(area(A, bare), runs1, true), G(area(A, { lodges: 0 }), runs1, true), G(area(A), runs1, true), G(area(A), runs1, false)],
        [["sign", 40, 610, 5], ["lift", 250, 570, 5], ["trail", 20, 320, 5], ["lodge", 300, 300, 5], ["skier", 0, 0, 5], [null, null, 0, 4]]);
      const far = [liftOf({ reaches: false })], near = [liftOf({ reaches: true, runsServed: 0 })], farDark = [liftOf({ reaches: false, powered: false })];
      eq("T-ov.7j a trail that no lift with power reaches is not the trail from the lift top; before the lift has power the trail step stays done",
        [far, near, [...far, ...near], farDark].map((x) => [OV.nextStep(OV.firstSteps(area(A), x, signShop, true)), OV.stepsMissing(area(A), x)]),
        [["trail", true], ["skier", false], ["skier", false], ["lift", true]]);
      const lodgesFor = (reason) => signShop.map((i) => /^lodge/.test(i.id) ? Object.assign({}, i, { locked: true, reason }) : i);
      eq("T-ov.7i before the sign C# locks every lodge for it: the guide still knows the lodge's price and the total; a lodge that a milestone locks has no price",
        ["SkiResort.Hub.REASON[NoSign]", "SkiResort.Hub.REASON[Locked]"].map((r) => { const s = OV.firstSteps(null, [], lodgesFor(r), true); return [s[3].price, OV.firstCost(null, [], lodgesFor(r))]; }), [[300, 610], [-1, 0]]);
      const bs = liftOf({ state: BIND.LIFT_STATE.StationsOnly, type: "fixedGrip", hasBase: true, hasTop: false, lengthM: 0 }), ts = Object.assign({}, bs, { hasBase: false, hasTop: true }), part = liftOf({ state: BIND.LIFT_STATE.Unfinished, type: "fixedGrip", hasBase: true, hasTop: false, lengthM: 400 });
      eq("T-ov.7e a lift that was begun costs what misses of it: the other station and the line, the line alone, the rest of the line; nothing when it stands without power; a type without a price is not known",
        [[bs], [bs, ts], [part], dark, [Object.assign({}, bs, { type: "gondola" })]].map((x) => OV.firstSteps(area(A), x, shop, true)[1].price), [150, 100, 70, 0, -1]);
      const at = (o, m, miss) => OV.skierWait(Object.assign({ summer: true, seasonHint: BIND.SEASON_HINT.None, openSeason: false, lodgeSeason: BIND.LODGE_SEASON.Summer, seasonOwn: false, seasonOver: false, seasonOpen: 11 }, o), m, miss);
      eq("T-ov.7f what the first skier waits for: the month the season opens in, next year's January too; the pump house in an open season without snow; nothing while trails are open or the opening is not known",
        [at({}, 7, "pump"), at({ seasonOpen: 0 }, 11, null), at({ openSeason: true }, 11, "pump"), at({ openSeason: true }, 11, null), at({ summer: false }, 11, "pump"), at({ seasonOpen: -1 }, 7, null), OV.skierWait(null, 7, null)],
        [{ kind: "season", n: 11 }, { kind: "season", n: 0 }, { kind: "pump", n: 0 }, null, null, null, null]);
      const stepsSrc = read(path.join("hub", "FirstSteps.tsx")), reasonSrc = read(path.join("hub", "OverviewReason.tsx"));
      eq("T-ov.7m trails without snow guns: the last step has their price and a way to the button; the reason line does not repeat a status that waits for snow",
        [/wait\?\.kind === "guns" \? guns :/.test(stepsSrc), /wait\?\.kind === "guns" \? \{ label: HUB_LOC\.tileBuildings/.test(stepsSrc), /closedSeasonLine\(l, false\) === "snow"\) return null/.test(reasonSrc)], [true, true, true]);
      const past = [{ sign: A, tourists: [0, 3], residents: [0, 0] }], steps = (g, r, l, h) => OV.stepsShown({ steps: g, lift: NUL }, r, l, h);
      eq("T-ov.7g the guide stays when all is built; without it an area that misses something and never ran shows the steps, one that ran does not; the unlinked row never",
        [steps(true, area(A), runs1, []), steps(false, area(A), runs1, []), steps(false, area(A, { lodges: 0 }), runs1, []), steps(false, area(A, { lodges: 0 }), runs1, past), steps(true, area(A, { kind: 1 }), [], []), steps(true, null, [], [])],
        [true, false, true, false, false, false]);
      eq("T-ov.7h the reason of an open lift step: no power before the others, none once a lift carries people",
        [OV.stepProblem([prob(P.StationsOnly, 1), prob(P.LiftNoPower, 2), prob(P.LiftNoPower, 2, { sign: B })], A, dark)?.code, OV.stepProblem([prob(P.NoLodge, 3), prob(P.StationsOnly, 1)], A, lone)?.code, OV.stepProblem([prob(P.LiftNoPower, 2)], A, runs1)], [P.LiftNoPower, P.StationsOnly, null]);
      const users = fs.readdirSync(path.join(srcDir, "hub")).filter((f) => /\.tsx?$/.test(f) && /\.liftRows\s*(>|<=)\s*0/.test(read(path.join("hub", f))));
      eq("T-ov.7c no other file reads a station as a lift (OverviewPage: only whether the area can have a cost)",
        [users, (read(path.join("hub", "OverviewPage.tsx")).match(/\.liftRows/g) || []).length], [["OverviewPage.tsx"], 1]);
    }
    {
      const LS = BIND.LODGE_SEASON, live1 = (o) => Object.assign({ summer: true, seasonHint: BIND.SEASON_HINT.None, openSeason: false, lodgeSeason: LS.Full, seasonOwn: false, seasonOver: false }, o);
      eq("T-ov.8b a warm week in January closes the trails but is no off-season: the month keeps the guests and the net; July is one",
        [OV.offSeasonNow(live1({ lodgeSeason: LS.Winter })), OV.offSeasonNow(live1({ openSeason: true })), OV.offSeasonNow(live1({ lodgeSeason: LS.Summer })), OV.offSeasonNow(live1({ summer: false })), OV.offSeasonNow(null)],
        [false, false, true, false, false]);
      eq("T-ov.8c the month rows and the reason line ask the same question", ["OverviewPage.tsx", "OverviewReason.tsx"].map((f) => /offSeasonNow\(l\)/.test(read(path.join("hub", f)))), [true, true]);
      eq("T-ov.8d each month row has a key of its own, so a season change never counts from another row's number",
        [...read(path.join("hub", "OverviewPage.tsx")).matchAll(/<MonthRow (key="(\w+)" )?id="(\w+)"/g)].filter((m) => m[3] !== "attraction").map((m) => [m[3], m[2] === m[3]]),
        [["income", true], ["costs", true], ["guests", true], ["net", true]]);
    }
    const l = { attraction: 40, attractionFull: 50, efficiencyPct: 80, runsOpen: 3 };
    eq("T-ov.8 the reason of the attraction, the largest cause first",
      [OV.scoreWhy(area(A, { lodges: 0 }), l, false), OV.scoreWhy(area(A), l, true), OV.scoreWhy(area(A), l, false), OV.scoreWhy(area(A, { runs: 5 }), Object.assign({}, l, { efficiencyPct: 100 }), false),
        OV.scoreWhy(area(A, { runs: 3 }), Object.assign({}, l, { efficiencyPct: 100 }), false), OV.scoreWhy(area(A), null, false),
        OV.scoreWhy(area(A), Object.assign({}, l, { runsOpen: 0 }), false)], ["noLodge", "closed", "efficiency", "trails", "all", null, "closed"]);
    eq("T-ov.9 the ski months of a chart from July: November to April; none while unknown or open all year",
      [OV.skiMonthsOf(live, 6).map((x) => (x ? 1 : 0)).join(""), OV.skiMonthsOf({ seasonOpen: -1, seasonClose: -1 }, 6), OV.skiMonthsOf({ seasonOpen: 5, seasonClose: 4 }, 6)], ["000011111100", null, null]);
    const h = (t, r) => [{ sign: A, tourists: t, residents: r }];
    eq("T-ov.10 an area that had guests is no new area", [OV.everRan(h([0, 0], [0, 4]), A), OV.everRan(h([0], [0]), A), OV.everRan(h([5], [5]), B), OV.everRan([], null)], [true, false, false, false]);
  }

  // The News: which entries, how many are new, under which season
  {
    const N = NW, K = BIND.NEWS, A = { index: 7, version: 1 }, GONE = { index: 8, version: 1 }, areas = [{ sign: A }];
    const e = (kind, month, key, o) => Object.assign({ kind, fresh: false, month, sign: A, subject: A, count: 1, total: 1, key }, o);
    HR.setSeasonFirstMonth0(6);
    const at = (y, m) => y * 12 + m;
    const rows = [e(K.NoPower, at(2033, 0), 2032, { fresh: true }), e(K.Goals, at(2033, 0), 2032, { fresh: true }), e(K.SeasonResult, at(2032, 6), 2031), e(K.Star, at(2032, 5), 3), e(77, at(2032, 5), 0, { fresh: true }), e(K.Danger, at(2031, 1), 2030), e(K.Star, at(2031, 1), 2, { fresh: true, sign: GONE })];
    eq("T-news.1 an entry about a season stands under that season, every other one under the season of its month; the newest season first, a later build's kind and an area that is gone nowhere",
      N.newsSeasons(rows, areas).map((s) => [s.season, s.rows.map((n) => n.kind)]), [[2032, [K.NoPower, K.Goals]], [2031, [K.SeasonResult, K.Star]], [2030, [K.Danger]]]);
    eq("T-news.2 the number counts the new entries that are drawn", [N.freshNews(rows, areas), N.freshNews([], areas), N.knownNews(rows, areas).length, N.freshNews(rows, [])], [2, 0, 5, 0]);
    const city = [e(K.FirstRide, at(2032, 7), 0, { sign: GONE }), e(K.BuildingsNeeded, at(2032, 7), 0), e(K.TrailsLost, at(2032, 7), 0), e(K.Goals, at(2032, 7), 2032), e(K.Star, at(2032, 7), 1)];
    eq("T-news.5 news of the city has no ski area", N.knownNews(city, []).map((n) => n.kind), [K.FirstRide, K.BuildingsNeeded, K.TrailsLost]);
    eq("T-news.6 goals of a coming season stand under the season in which they were reached", [N.newsSeason(e(K.Goals, at(2032, 5), 2032)), N.newsSeason(e(K.Goals, at(2033, 7), 2032))], [2031, 2032]);
    const folds = N.newsSeasons([e(K.Star, at(2033, 0), 3), e(K.Star, at(2032, 0), 2, { fresh: true }), e(K.Star, at(2031, 0), 1)], areas);
    eq("T-news.7 every season with a new entry is open, the others as the player left them",
      [N.withFreshFolds("asideOnly,now", folds), N.withFreshFolds("", folds), N.withFreshFolds("s2030,s2031", folds), N.withFreshFolds("now", [folds[0]]), N.withFreshFolds("", N.newsSeasons([e(K.Star, at(2033, 0), 3, { fresh: true })], areas))],
      ["asideOnly,now,s2031", "s2031", "s2030,s2031", "now", "now"]);
    const head = read(path.join("hub", "WorthALook.tsx")), page = read(path.join("hub", "NewsView.tsx")), tile = read(path.join("hub", "ViewTiles.tsx"));
    const hubCs = fs.readFileSync(path.resolve(__dirname, "..", "..", "SkiResortMod", "Systems", "SkiResortHubUISystem.News.cs"), "utf8");
    eq("T-news.8 the page says that it was seen, and closing the hub ends new only then; the link, the tile and the page count the same areas",
      [page.includes("hubTriggers.newsSeen()"), /if \(!open && m_NewsRead\)\s+SkiNewsSystem\.Current\?\.MarkRead\(\);\s+\}?\s*m_NewsRead = false;/.test(hubCs), head.includes("freshNews(news, areas)"), tile.includes("freshNews(useValue(news$), resorts)"), page.includes("newsSeasons(news, c.areas)")],
      [true, true, true, true, true]);
    const mod = (p) => fs.readFileSync(path.resolve(__dirname, "..", "..", "SkiResortMod", p), "utf8");
    const cs = mod("Systems/SkiNews.cs"), kinds = [...cs.slice(cs.indexOf("enum SkiNewsKind"), cs.indexOf("public struct SkiNews")).matchAll(/^\s+(\w+) = (\d+),/gm)].map((m) => [m[1], Number(m[2])]);
    eq("T-news.3 the kinds are C#'s saved numbers", kinds.filter(([k]) => k !== "None"), Object.entries(K));
    // A chirp is a voice, the News is a fact with its number: no news text stands in a chirp
    const chirps = mod("LocaleEN.Chirps.cs").toLowerCase(), texts = [...read(path.join("hub", "hubText.ts")).matchAll(/^\s*news\w+: \["[^"]+", "([^"]*)"\]/gm)].map((m) => m[1]);
    const words = (x) => x.toLowerCase().split(/\{\w+\}|[:,]/).map((p) => p.trim()).filter((p) => p.split(" ").length >= 4);
    eq("T-news.4 no news text repeats a chirp", [texts.length > 12, texts.filter((x) => words(x).some((p) => chirps.includes(p)))], [true, []]);
  }

  // The records: which rows in what order, the season card's stamp and the news line from the same book
  {
    const K = BIND.RECORD, A = { index: 7, version: 1 }, B = { index: 8, version: 1 }, NONE = { index: 0, version: 0 }, at = (y, m) => y * 12 + m, now = at(2033, 1), noName = { __Type: "names.CustomName", name: "" };
    HR.setSeasonFirstMonth0(6);
    const r = (kind, value, o) => Object.assign({ sign: A, kind, month: at(2032, 0), value, extra: 0, volume: 0, before: 0, name: "", subject: NONE, skier: noName }, o), kinds = (l) => l.map((x) => x.row.kind);
    const all = Object.values(K).map((k) => r(k, 5, { extra: k === K.NoInjury ? now : 0, volume: k === K.CloseCall ? 1 : 0 }));
    const full = RC.recordBook(all, A, now), part = RC.recordBook(all.filter((x) => x.kind !== K.Avalanche && x.kind !== K.Rides), A, now);
    eq("T-record.1 eight rows first, at most three of avalanches, every kind once, a kind without a value gives its place to the next",
      [kinds(full.top), kinds(full.more).length, new Set(kinds(full.top.concat(full.more))).size, kinds(part.top), full.outside],
      [[K.BusiestDay, K.SeasonGuests, K.Rides, K.Depth, K.NoInjury, K.Avalanche, K.AvalanchesDay, K.BuildingsLost], 9, 17,
        [K.BusiestDay, K.SeasonGuests, K.Depth, K.NoInjury, K.AvalanchesDay, K.BuildingsLost, K.SeasonNet, K.Line], []]);
    const slides = Object.values(K).filter(RC.ofAvalanches), few = RC.recordBook(slides.map((k) => r(k, 5, { volume: k === K.CloseCall ? 1 : 0 })), A, now);
    eq("T-record.9 seven kinds are of avalanches, fewer than of skiers and snow, and without the others still three are in sight", [slides.length, few.top.length, few.more.length], [7, 3, 4]);
    const near = (o) => RC.recordBook([r(K.Avalanche, 4, { extra: 500, volume: 9000 }), r(K.CloseCall, 4, Object.assign({ extra: 500, volume: 9000 }, o))], A, now).top.length;
    eq("T-record.12 the close call is left out while it is the largest avalanche itself, already in sight above", [near({}), near({ volume: 8000 }), near({ month: at(2031, 1) })], [1, 2, 2]);
    const snow = (sign, size, volume) => r(K.Avalanche, size, { sign, volume }), top = (...l) => { const x = RC.recordBook(l, null, now).top[0].row; return [x.value, x.volume]; };
    eq("T-record.10 of two areas' avalanches the one with more snow is the record; one of an older book without a volume loses to one of its size or larger; as in C#",
      [top(snow(A, 5, 6000), snow(B, 4, 9000)), top(snow(B, 4, 9000), snow(A, 5, 6000)), top(snow(A, 4, 0), snow(B, 4, 9000)), top(snow(B, 4, 9000), snow(A, 4, 0)), top(snow(A, 5, 0), snow(B, 4, 9000)), top(snow(B, 4, 9000), snow(A, 5, 0)),
        top(snow(A, 4, 6000), snow(B, 5, 6000))], [[4, 9000], [4, 9000], [4, 9000], [4, 9000], [5, 0], [5, 0], [5, 6000]]);
    eq("T-record.11 the snow of an avalanche has three digits that count, in m³ and yd³", [RC.snowVolume(14236, false), RC.snowVolume(14236, true), RC.snowVolume(471, false), RC.snowVolume(54, true), RC.snowVolume(1, false)], [14200, 18600, 471, 71, 1]);
    const run = (o) => RC.recordBook([r(K.NoInjury, 9, o)], A, now).top.map((l) => [l.value, l.now]);
    eq("T-record.2 months without injuries: the run of now when it is the longest, else the one that is over; none in its first month",
      [run({ extra: now - 14 }), run({ extra: now - 9 }), run({ extra: now - 3 }), run({ extra: now, value: 0 })], [[[14, true]], [[9, true]], [[9, false]], []]);
    const two = [r(K.BusiestDay, 5), r(K.BusiestDay, 9, { sign: B }), r(K.Avalanche, 3, { volume: 4000 }), r(K.Avalanche, 3, { sign: B, volume: 5000 }), r(K.Avalanche, 5, { sign: NONE }), r(77, 5)];
    const city = RC.recordBook(two, null, now), own = RC.recordBook(two, A, now);
    eq("T-record.3 the whole city has the best of its areas; an avalanche outside them stands apart in both; a later build's kind nowhere",
      [city.top.map((l) => [l.row.kind, l.value, l.row.sign.index]), own.top.map((l) => [l.row.kind, l.value]), city.outside.length, own.outside.length], [[[K.BusiestDay, 9, 8], [K.Avalanche, 3, 8]], [[K.BusiestDay, 5], [K.Avalanche, 3]], 1, 1]);
    const best = [r(K.SeasonGuests, 600, { before: 500 })];
    eq("T-record.4 the season card's stamp: only the best season of the book, by what it stood above; none in the first season",
      [RC.seasonAhead(best, A, 2031, 600), RC.seasonAhead(best, A, 2030, 500), RC.seasonAhead(best, A, 2032, 640), RC.seasonAhead(best, B, 2031, 600), RC.seasonAhead([r(K.SeasonGuests, 600)], A, 2031, 600)], [100, 0, 40, 0, 0]);
    const mod = (p) => fs.readFileSync(path.resolve(__dirname, "..", "..", "SkiResortMod", p), "utf8"), cs = mod("Systems/SkiRecord.cs");
    const saved = [...cs.slice(cs.indexOf("enum SkiRecordKind"), cs.indexOf("public struct SkiRecord")).matchAll(/^\s+(\w+) = (\d+),/gm)].map((m) => [m[1], Number(m[2])]);
    const tsx = read(path.join("hub", "Records.tsx")), news = RC.recordOfNews({ kind: BIND.NEWS.Record, sign: A, month: 5, key: 2032 * 32 + K.Line, count: 80, total: 0 });
    eq("T-record.5 the kinds are C#'s saved numbers, each with a name; a news line names its record by its key",
      [saved.filter(([k]) => k !== "None"), saved.filter(([k]) => k !== "None" && !tsx.includes("[RECORD." + k + "]: HUB_LOC.")), /\* 32 \+ \(int\)kind/.test(mod("Systems/SkiRecordRules.cs")), [news.kind, news.value]], [Object.entries(K), [], true, [K.Line, 80]]);
    const page = read(path.join("hub", "NewsView.tsx"));
    // The game's label is empty for a trail without a typed name and a prefab name for a lift: only a building or a road may take it
    const hub = fs.readdirSync(path.resolve(__dirname, "..", "..", "SkiResortMod", "Systems")).filter((f) => /^SkiResortHubUISystem.*\.cs$/.test(f));
    const labels = hub.flatMap((f) => [...mod("Systems/" + f).matchAll(/GetRenderedLabelName\(([^)]*)\)/g)].map((m) => f.slice(21, -3) + " " + m[1])).sort();
    const place = mod("Systems/SkiResortHubUISystem.Records.cs");
    eq("T-record.7 the hub names trails and lifts by its own rows, never by the game's label", [labels, /if \(sign == Entity\.Null\)\s+return m_NameSystem\.GetRenderedLabelName/.test(place), /TryLiftOfBase\(r\.m_Subject/.test(place), /TryRunName\(r\.m_Subject/.test(place)],
      [["Bus road", "Merge building", "Records r.m_Subject", "SkiDay road", "SkierCard place"], true, true, true]);
    eq("T-record.8 the trophy is for good news", Object.keys(K).filter((k) => RC.ofAvalanches(K[k])), ["Avalanche", "AvalanchesDay", "BuildingsLost", "TreesLost", "AvalancheCost", "BlastedAvalanche", "CloseCall"]);
    // The name under a record: a click on the skier, the lift or the trail; a row without its subject has none
    const S = { index: 90, version: 3 }, T = { index: 91, version: 1 }, skier = { __Type: "names.FormattedName", nameId: "Assets.CITIZEN_NAME_FORMAT", nameArgs: {} };
    const tallest = r(K.Vertical, 7315, { subject: S, skier }), story = (o) => Object.assign({ kind: BIND.NEWS.Record, sign: A, month: 5, key: 2032 * 32 + K.Vertical, count: 7315, total: 0, subject: S }, o);
    eq("T-record.13 a name is a click for the skier, the lift and a trail of an avalanche; not for a gone one, a place in the city or a kind without a name",
      [tallest, r(K.Vertical, 7315), r(K.Line, 80, { name: "Quad", subject: T }), r(K.Avalanche, 4, { name: "Bowl", subject: T }), r(K.TreesLost, 9, { name: "Bowl", subject: T }), r(K.Line, 80), r(K.Avalanche, 5, { sign: NONE, name: "Riverside", subject: T }), r(K.Rides, 9)].map(RC.recordLink),
      ["skier", "", "lift", "trail", "trail", "", "", ""]);
    eq("T-record.14 the news names the skier while the book has the same one", [story({}), story({ subject: T }), story({ sign: B }), story({ subject: NONE }), story({ key: 2032 * 32 + K.Line })].map((n) => RC.skierOfNews(n, [r(K.Vertical, 7315, { sign: B }), tallest]) === skier),
      [true, false, false, false, false]);
    const riders = mod("Systems/SkiResortHubUISystem.Riders.cs"), act = riders.slice(riders.indexOf("void ApplySelectSkier"), riders.indexOf("bool IsAliveInCity") + 260);
    eq("T-record.15 a click selects the citizen and moves the camera only while it is alive, in the city and somewhere; the row sends it under the same condition; a lift is found by its base and its top",
      [/if \(refused != null\)\s+return;\s+m_SelectedInfo\.SetSelection\(citizen\);\s+m_SelectedInfo\.Focus\(citizen\);/.test(act), /EntityManager\.Live\(citizen\) && EntityManager\.HasComponent<Citizen>\(citizen\) && !CitizenUtils\.IsDead/.test(act),
        /bool skier = r\.Kind == SkiRecordKind\.Vertical && IsAliveInCity\(r\.m_Subject\)/.test(place), /now != m_RecordsSeen \|\| RecordSkierLeft\(\)/.test(place),
        /to === "skier" \? \(\) => hubTriggers\.selectSkier\(r\.subject\)/.test(tsx), tsx.includes("hubTriggers.focusLift(lift.entity, lift.top)")], [true, true, true, true, true, true]);
    eq("T-record.6 only a record's line has an x", [page.includes("n.kind !== NEWS.Record ? <div className={styles.lookClose} />"), (page.match(/closeRecordNews/g) || []).length], [true, 1]);
  }

  // The avalanche morning: which rows the Overview shows, and when the launcher has its mark
  {
    const A = { index: 7, version: 1 }, B = { index: 8, version: 1 }, X = { index: 9, version: 1 }, M = BIND.AVALANCHE_MORNING;
    const row = (sign, o) => Object.assign({ sign, choice: M.None, quiet: false, danger: 3, newCm: 90, trails: 3, openMin: 650, later: false, blastMin: 540, cost: 4500, canPay: true, trail: A }, o);
    const areas = [{ sign: A, kind: 0, name: "a" }, { sign: B, kind: 0, name: "b" }];
    eq("T-morn.1 a morning asks while nobody chose and a blast still helps, also when the city cannot pay; a quiet one never asks",
      [row(A), row(A, { canPay: false }), row(A, { blastMin: -1 }), row(A, { choice: M.Wait }), row(A, { choice: M.Closed }), row(A, { choice: M.Blast, blastMin: -1 }), row(A, { choice: M.NoPatrol, blastMin: -1 }), row(A, { quiet: true })].map(OV.morningAsks),
      [true, true, false, false, false, false, false, false]);
    const of = (rows, sign) => { const r = OV.morningsOf(rows, areas, sign); return [r.own && r.own.choice, r.away.map((x) => x.area.name)]; };
    eq("T-morn.2 the own area's row shows in every state; another area's only while it asks, and never for a sign without a ski area",
      [of([row(A, { choice: M.Closed }), row(B)], A), of([row(A, { choice: M.Closed }), row(B)], B), of([row(X)], A), of([], A)], [[M.Closed, ["b"]], [M.None, []], [null, []], [null, []]]);
  }

  // The snow load: which rows the Overview shows, and when the launcher has its mark
  {
    const A = { index: 7, version: 1 }, B = { index: 8, version: 1 }, L = BIND.SNOW_LOAD, areas = [{ sign: A, kind: 0, name: "a" }, { sign: B, kind: 0, name: "b" }];
    const row = (sign, state, name) => ({ trail: { index: name.length, version: 1 }, sign, name, state, size: 3, buildings: 1, roads: 0, lifts: 0, trails: 0, names: ["x"], cost: 1500, cannon: false, canPay: true });
    const all = [row(A, L.Bare, "bare"), row(A, L.Auto, "auto"), row(A, L.Asks, "asks"), row(A, L.Kept, "kept"), row(A, L.Ordered, "ordered"), row(B, L.Asks, "far"), row(B, L.Asks, "farther"), row(B, L.Kept, "no")];
    const of = (sign) => { const r = OV.loadsOf(all, areas, sign); return [r.own.map((l) => l.name), r.many.map((l) => l.name), r.away.map((x) => [x.l.name, x.n, x.area.name])]; };
    eq("T-load.1 the Overview shows the trail that asks and those that wait for the ordered blast, one row for more than one question, and one for each other area; only an open question marks the launcher",
      [of(A), of(B), all.filter(OV.loadAsks).map((l) => l.name)], [[["asks", "ordered"], [], [["far", 2, "b"]]], [[], ["far", "farther"], [["asks", 1, "a"]]], ["asks", "far", "farther"]]);
    const loadTsx = fs.readFileSync(path.join(srcDir, "hub", "LoadRow.tsx"), "utf8"), many = loadTsx.slice(loadTsx.indexOf("function LoadsRow("), loadTsx.indexOf("function LoadRow(")), card = loadTsx.slice(loadTsx.indexOf("function LoadLine("));
    eq("T-load.3 the row for several questions names up to three trails, each a link to its card; the card shows the size, what lies in the way and the choice made as text, not only in a tooltip",
      [/MOST_LINKS = 3;/.test(loadTsx), many.includes("() => openTrail(l.trail)"), many.includes("HUB_FMT.loadMore"), card.includes("<Facts l={l} t={t} />"), card.includes("HUB_LOC.loadOrdered : HUB_LOC.loadKeepTip)}</div>")],
      [true, true, true, true, true]);
    const bare = (name, o) => Object.assign(row(A, L.Bare, name), o), none = { buildings: 0 };
    const rows = [bare("lodge", {}), bare("lift", { buildings: 0, lifts: 1 }), bare("road", { buildings: 0, roads: 2, trails: 3 }), bare("closed", { state: L.Closed }), bare("b", { sign: B })];
    const look = (loads, danger) => OV.lookRows({ band: [], findings: [], lifts: [], live: null, missed: 3, guestLossPct: 8, danger, firstSteps: false, card: { season: 2028, guests: 1200 }, areas: [], bare: OV.bareLoads(loads, A) });
    eq("T-load.2 one row for the area when a building or a lift lies under a high load that nobody clears; first of the hints, on top also beside a fault, and it can be put aside until there are more",
      [OV.bareLoads(rows, A).map((l) => l.name), look(rows, -1).hints.map((r) => r.kind), look([bare("road", none)], -1).hints.map((r) => r.kind), OV.lookLayout(look(rows, 3), null, () => false).top.map((r) => r.kind),
        [2, 1].map((n) => OV.lookLayout(look(rows, 3), { ids: ["bare"], until: [24406], counts: [n] }, () => false).top.map((r) => r.kind))],
      [["lodge", "lift"], ["bare", "card", "grooming"], ["card", "grooming"], ["danger", "bare"], [["danger"], ["danger", "bare"]]]);
  }

  // T-star: the resort stars and the season card (starRules.ts)
  {
    const A = { index: 7, version: 1 }, N = BIND.STAR_NEED;
    const need = (kind, now, goal, o) => Object.assign({ kind, now, goal, months: 0, monthsNeeded: 0, done: false }, o);
    eq("T-star.1 five marks, and only what is missing; an unknown kind draws nothing",
      [ST.starMarks(3), ST.starMarks(0), ST.starMarks(9), ST.starMarks(NaN), ST.missingNeeds({ sign: A, stars: 1, needs: [need(N.Attraction, 60, 50, { done: true }), need(N.MonthGuests, 80, 100), need(77, 0, 1)] }).map((n) => n.kind), ST.missingNeeds(null)],
      [[true, true, true, false, false], [false, false, false, false, false], [true, true, true, true, true], [false, false, false, false, false], [N.MonthGuests], []]);
    const long = { sign: A, stars: 3, needs: [need(N.Attraction, 108, 150), need(N.MonthGuests, 490, 500), need(N.Trail, 18, 18, { done: true }), need(N.Lift, 1, 5), need(N.MountainLodge, 0, 1), need(N.Hotel, 0, 1), need(N.GoodMonths, 3, 4), need(N.YearProfit, -5, 0, { months: 12, monthsNeeded: 12 })] };
    eq("T-star.6 the nearest condition comes first, one thing to build is near, a loss is far; what is there goes to the tip",
      [ST.missingNeeds(long).map((n) => n.kind), ST.doneNeeds(long).map((n) => n.kind), [need(N.Hotel, 0, 1), need(N.GoodMonths, 3, 4), need(N.YearProfit, 0, 0, { months: 3, monthsNeeded: 12 })].map(ST.isOneThing)],
      [[N.MonthGuests, N.MountainLodge, N.Hotel, N.GoodMonths, N.Attraction, N.Lift, N.YearProfit], [N.Trail], [true, false, false]]);
    const P = BIND.STAR_PART, uses = { sign: A, stars: 2, needs: [need(N.Lift, 2, 3), need(N.Trail, 12, 10, { done: true })], uses: [{ part: P.Lift, need: N.Lift, now: 2, goal: 3, tooShort: 1 }, { part: P.Lights, need: N.Lit, now: 0, goal: 3, tooShort: 0 }, { part: P.Park, need: 77, now: 0, goal: 1, tooShort: 0 }] };
    const use = (area, part) => { const u = ST.starUse(area, part); return u && [u.use.need, u.use.now, u.use.goal, u.star]; };
    eq("T-star.11 what one more of a part does for the next star: its need and that star, the lit trails for the lights; nothing for a need that is met or not known, at five stars or without an area",
      [use(uses, P.Lift), use(uses, P.Lights), use(uses, P.Trail), use(uses, P.Park), use(uses, P.School), use(Object.assign({}, uses, { stars: 5 }), P.Lift), use(null, P.Lift)], [[N.Lift, 2, 3, 3], [N.Lit, 0, 3, 3], null, null, null, null, null]);
    const partCs = fs.readFileSync(path.join(__dirname, "..", "..", "SkiResortMod/Systems/ResortStarRules.cs"), "utf8");
    eq("T-star.12 the parts are the C# ones", Object.entries(P), [...partCs.slice(partCs.indexOf("enum StarPart"), partCs.indexOf("enum StarNeedKind")).matchAll(/^\s+(\w+) = (\d+),/gm)].filter((x) => x[1] !== "None").map((x) => [x[1], Number(x[2])]));
    const m = (guests, open, full, good, fullBy) => ({ month: 0, guests, open, full, fullBy: fullBy || 0, good: !!good });
    eq("T-star.7 a month names what made it fall short: guests first, then the lifts, then the room; nobody watched it: its guests",
      [ST.monthWhy(m(900, 90, 9, true), 5), ST.monthWhy(m(700, 60, 50), 5), ST.monthWhy(m(700, 60, 50), 4), ST.monthWhy(m(900, 90, 50), 5), ST.monthWhy(m(200, -1, 0), 4)], ["good", "guests", "lifts", "full", "guests"]);
    eq("T-star.10 a month without room names what to build; parking fills no area, so it is not named; other reasons come first",
      [1, 2, 3, 4, 9].map((by) => ST.monthWhy(m(1543, 100, 57, false, by), 5)).concat(ST.monthWhy(m(700, 100, 57, false, 1), 5), ST.monthWhy(m(1207, 100, 15, true, 1), 5)),
      ["fullTrails", "fullLodges", "full", "fullLifts", "full", "guests", "good"]);
    const starCs = fs.readFileSync(path.join(__dirname, "..", "..", "SkiResortMod/Systems/ResortStarRules.cs"), "utf8"), walkCs = fs.readFileSync(path.join(__dirname, "..", "..", "SkiResortMod/Systems/SkiDayRules.cs"), "utf8");
    const starKinds = [...starCs.slice(starCs.indexOf("enum StarNeedKind"), starCs.indexOf("internal struct StarNeed")).matchAll(/^\s+(\w+) = (\d+),/gm)].filter((x) => x[1] !== "None").map((x) => [x[1], Number(x[2])]);
    const starTsx = fs.readFileSync(path.join(srcDir, "hub", "StarLine.tsx"), "utf8"), starNum = (n) => Number(starCs.match(new RegExp("\\b" + n + " = ([\\d.]+)f?;"))[1]);
    eq("T-star.8 the kinds and the numbers in the tips are the C# ones, and every kind has a name",
      [Object.entries(N), starKinds.filter(([n]) => !starTsx.includes("[STAR_NEED." + n + "]: HUB_LOC.")), ST.COUNT_FROM_M, ST.LIFT_OPEN_PCT, ST.FULL_MAX_PCT, [0, 0, 0, 0, ...ST.GOOD_GUESTS], ST.GUEST_GOALS, ST.HOTEL_WALK_M],
      [starKinds, [], starNum("CountFromM"), starNum("LiftOpenPct"), starNum("FullMaxPct"), starCs.match(/GoodMonthGuests = \{ ([\d, ]+) \}/)[1].split(",").map(Number), starCs.match(/ GuestGoal = \{ ([\d, ]+) \}/)[1].split(",").map(Number), Number(walkCs.match(/WalkMaxM = ([\d.]+);/)[1])]);
    eq("T-star.13 the guests in one month: the first star that needs more than the best month had; none left, or no such need: no line",
      [[2, 180], [2, 1193], [2, 869], [2, 250], [3, 499], [2, -1]].map(([stars, now]) => { const g = ST.guestGain({ sign: A, stars, needs: [need(N.Attraction, 1, 50), need(N.MonthGuests, now, ST.GUEST_GOALS[stars + 1])] }); return g && [g.star, g.now, g.goal]; }).concat(ST.guestGain({ sign: A, stars: 0, needs: [need(N.FirstGuest, 0, 1)] }), ST.guestGain(null)),
      [[3, 180, 250], null, [5, 869, 1000], [4, 250, 500], [4, 499, 500], [3, -1, 250], null, null]);
    const starText = fs.readFileSync(path.join(srcDir, "hub", "hubText.ts"), "utf8"), night = fs.readFileSync(path.join(__dirname, "..", "..", "SkiResortMod/Systems/SpecialtyRules.cs"), "utf8").match(/NightLit = (\d+)/)[1];
    eq("T-star.9 the tips name the lit trails and the months of a season that count", [starText.includes(`A terrain park, ${night} lit trails`), starText.includes(`At most ${starNum("GoodMonthsASeason")} good months count per ski season`)], [true, true]);
    eq("T-star.2 the bar: the months until all are there, then the value; a loss is empty; never outside 0 to 1",
      [need(N.Attraction, 75, 150), need(N.MonthGuests, -1, 100), need(N.YearProfit, -5000, 0, { months: 9, monthsNeeded: 12 }), need(N.YearProfit, -5000, 0, { months: 12, monthsNeeded: 12 }), need(N.GoodMonths, 2, 8), need(N.Lift, 1, 1, { done: true })].map(ST.needShare), [0.5, 0, 0.75, 0, 0.25, 1]);
    // two seasons from July 2026: guests from December to March, the months between are 0
    const first = 2026 * 12 + 6, zero = Array(24).fill(0), put = (o) => zero.map((_, i) => o[i] || 0);
    const area = { sign: A, firstMonthKey: first, seasonFirstMonth0: 6, flags: zero, tourists: put({ 5: 100, 6: 200, 7: 150, 8: 50, 17: 120, 18: 260, 19: 160, 20: 60 }), residents: zero, skiDays: put({ 5: 1, 6: 1, 7: 1, 8: 1, 17: 1, 18: 1, 19: 1, 20: 1 }), ticketsPaid: zero,
      ticketIncome: put({ 5: 10000, 6: 20000, 7: 15000, 8: 5000, 17: 12000, 18: 26000, 19: 16000, 20: 6000 }), lodgeIncome: zero, passIncome: zero, lessonIncome: zero, liftCost: put({ 5: 6000, 6: 6000, 7: 6000, 8: 6000, 17: 5000, 18: 5000, 19: 5000, 20: 5000 }),
      runCost: zero, buildingsCost: zero, wagesCost: zero, attraction: zero, snowPct: zero, snowDepthCm: zero };
    const w = (key, rides) => ({ key, dayMin: 1, snowMin: 0, stormMin: 0, offMin: 0, rides }), watch = [w(first + 5, 900), w(first + 11, 50), w(first + 12, 40), w(first + 17, 460), w(first + 18, 700)];
    const best = { sign: A, kind: BIND.RECORD.SeasonGuests, month: first + 20, value: 600, extra: 0, before: 500, name: "" };
    const card = ST.seasonCardOf(area, 2027, watch, [best]), old = ST.seasonCardOf(area, 2026, [], [best]);
    eq("T-star.3 the card: the season's guests, net, rides and best month, the season before, the record, the months with guests",
      [card.guests, card.net, card.rides, card.best.key, card.before, card.record, card.noLoss, card.months.map((m) => m.guests)], [600, 40000, 1200, first + 18, { guests: 500, net: 26000, rides: 950 }, 100, true, [120, 260, 160, 60]]);
    eq("T-star.4 the first season has nothing to beat: no record; no month watched: no rides; a loss in its last ski month: the note stays; a season without guests has no card",
      [old.record, old.before, old.rides, old.noLoss, ST.seasonCardOf(Object.assign({}, area, { tourists: zero }), 2027, [], []), ST.seasonCardOf(null, 2027, [], [])], [0, null, -1, true, null, null]);
    // the season before is watched from its second month on: no rides for it. A loss, a missing cost or a gap in a full ski month: no such note
    const over = (key, i, v) => Object.assign({}, area, { [key]: area[key].map((x, j) => (j === i ? v : x)) }), late = ST.seasonCardOf(area, 2027, watch.slice(1), []);
    eq("T-star.4b the rides count only over months watched from the first guest on; the note needs every full ski month, with all its costs; summer and the first ski month do not count",
      [late.rides, late.before.rides, ST.seasonCardOf(area, 2027, watch.slice(4), []).rides, [over("wagesCost", 19, -1), over("buildingsCost", 18, -1), over("flags", 18, BIND.HISTORY_FLAG.Gap), over("liftCost", 18, 90000), over("liftCost", 13, 900), over("liftCost", 17, 90000)].map((a) => ST.seasonCardOf(a, 2027, watch, []).noLoss)],
      [1200, -1, -1, [false, false, false, false, true, true]]);
    const rep = (season, card) => ({ sign: A, season, over: card, card, months: 5, net: 0, findings: [], noPower: [], watch: [] });
    const next = Object.assign({}, area, { tourists: area.tourists.slice(0, 15).map((v, i) => (i === 14 ? 30 : v)), firstMonthKey: first });
    const moneyRules = fs.readFileSync(path.join(__dirname, "..", "..", "SkiResortMod/Systems/SkiMoneyRules.cs"), "utf8"), moneyView = fs.readFileSync(path.join(__dirname, "..", "src/hub/MoneyView.tsx"), "utf8");
    eq("T-ticket.1 the lowest automatic ticket is the C# default; the line names it only while the area follows its attraction and the slider rests",
      [R.TICKET_AUTO_MIN, moneyView.includes("t(auto && !waits && !own && now === price ? HUB_LOC.moneyTicketNameAuto : HUB_LOC.moneyTicketName)"), moneyView.includes("own={!!l && l.ticketOwn} auto={city.ticketAuto}")],
      [Number(moneyRules.match(/TicketPriceDefault = (\d+);/)[1]), true, true]);
    eq("T-star.5 the card of the season that C# names waits, if it had guests; it says when the next season runs already",
      [ST.cardSeason(area, rep(2027, 2027)), ST.cardSeason(area, rep(2027, -1)), ST.cardSeason(next, rep(2027, 2026)), ST.cardSeason(area, rep(2025, 2025)), ST.cardSeason(area, null), ST.cardSeason(null, rep(2027, 2027))],
      [{ season: 2027, guests: 600, running: false }, null, { season: 2026, guests: 500, running: true }, null, null, null]);
  }

  // T-known: what a ski area is known for (SpecialtyRules.cs)
  {
    const cs = fs.readFileSync(path.join(__dirname, "..", "..", "SkiResortMod/Systems/SpecialtyRules.cs"), "utf8"), num = (n) => Number(cs.match(new RegExp("\\b" + n + " = ([\\d.]+)"))[1]);
    eq("T-known.1 the specialties and the numbers in the texts are the C# ones", [Object.entries(BIND.SPECIALTY), ST.SPECIALTY_PCT, ST.EXPERT_VERTICAL_M, ST.BIG_VERTICAL_M, ST.SMALL_VERTICAL_M],
      [[...cs.matchAll(/^\s+(\w+) = (\d+),\s+\/\//gm)].map((m) => [m[1], Number(m[2])]), num("MorePct"), num("ExpertVerticalM"), num("BigVerticalM"), num("SmallVerticalM")]);
    const text = fs.readFileSync(path.join(srcDir, "hub", "hubText.ts"), "utf8"), has = (s) => text.includes(s);
    eq("T-known.2 the tips name what each needs", [has(`a ski school, ${num("FamilyGreens")} green trails and ${num("FamilyLodges")} lodges`), has(`${num("ExpertBlacks")} black trails, a third`), num("ExpertPart"), has(`${num("NightLit")} lit trails, or half`), num("NightPart"), has(`${num("BigLifts")} lifts at least {LENGTH} long`),
      has(`${num("ParkParks")} terrain parks`), has(`${num("LunchLodges")} lodges, ${num("LunchNoRoad")} of them without a road`), has(`${num("SmallTrails")} trails, ${num("SmallLifts")} lifts, and at most`), has(`${num("ApresByRoad")} lodges with a road`)],
      [true, true, 3, true, 2, true, true, true, true, true]);
    const stars = fs.readFileSync(path.join(srcDir, "hub", "ResortStars.tsx"), "utf8");
    eq("T-known.3 every specialty has a name, and an area without one says so, with a line of its own before the first star",
      [Object.keys(BIND.SPECIALTY).filter((n) => !stars.includes("[SPECIALTY." + n + "]: HUB_LOC.")), /area\.stars > 0 \? HUB_LOC\.knownNone : HUB_LOC\.knownNobody/.test(stars)], [[], true]);
  }

  // T-goal: the season goals (goalRules.ts)
  {
    const A = { index: 7, version: 1 }, K = BIND.SEASON_GOAL, g = (kind, now, goal, o) => Object.assign({ kind, now, goal, holds: false, reached: false, atEnd: kind >= K.Profit && kind <= K.Net }, o);
    const cs = fs.readFileSync(path.join(__dirname, "..", "..", "SkiResortMod/Systems/SeasonGoalRules.cs"), "utf8");
    const kinds = [...cs.slice(cs.indexOf("enum SeasonGoalKind"), cs.indexOf("internal struct SeasonGoal")).matchAll(/^\s+(\w+) = (\d+),/gm)].filter((m) => m[1] !== "None").map((m) => [m[1], Number(m[2])]);
    const tsx = fs.readFileSync(path.join(srcDir, "hub", "SeasonGoals.tsx"), "utf8");
    eq("T-goal.1 the kinds and the percent are the C# ones, and every kind has a name", [Object.entries(K), GO.GOAL_PCT, kinds.filter(([n]) => !tsx.includes("[SEASON_GOAL." + n + "]: HUB_LOC.")).length],
      [kinds, Number(cs.match(/PerGoalPct = (\d+);/)[1]), 0]);
    eq("T-goal.2 the bar: a part of the number; a profit or a season without a loss is there or not; not known is empty; never outside 0 to 1",
      [g(K.Guns, 2, 5), g(K.Guests, 0, 800), g(K.Rides, -1, 900), g(K.Profit, -5, 0), g(K.Profit, 5, 0, { holds: true }), g(K.NoLoss, 1, 0), g(K.NoLoss, 0, 0, { holds: true }), g(K.Net, 900, 600), g(K.Lifts, 6, 7, { reached: true })].map(GO.goalShare),
      [0.4, 0, 0, 0, 1, 0, 1, 1, 1]);
    eq("T-goal.2b the money goals show the season's result so far, the running month too, as the season page does; the others and an unknown result stay",
      [GO.goalsWithNet([g(K.Profit, -24321, 0), g(K.Net, 100, 900), g(K.Guests, 106, 200)], -16985).map((x) => [x.now, x.holds]), GO.goalsWithNet([g(K.Net, 100, 900)], 950).map((x) => [x.now, x.holds]),
        GO.goalsWithNet([g(K.Profit, 5, 0, { holds: true })], null).map((x) => [x.now, x.holds])],
      [[[-16985, false], [-16985, false], [106, false]], [[950, true]], [[5, true]]]);
    eq("T-pass the row's number is of the passes its money is from (sold), the heading's of the valid ones",
      [/HUB_FMT\.moneyRowPasses\} args=\{\{ N: numArg\(paid >= 0 \? sold : held, /.test(read(path.join("hub", "MoneyView.tsx"))), /"\{N\} valid"/.test(read(path.join("hub", "hubText.ts")))], [true, true]);
    const area = { sign: A, season: 2027, crowdDue: false, goals: [g(K.Guns, 5, 5, { holds: true, reached: true }), g(K.Guests, 700, 800), g(K.Profit, 9, 0, { holds: true })], last: [g(K.Lifts, 0, 7, { reached: true }), g(K.Guests, 0, 700), g(K.Net, 0, 900)] };
    const brief = (r) => r && [r.done, r.pct, r.final];
    eq("T-goal.3 the card: a season that is not over counts as things stand, the last one is final; any other has none, nor a first season's",
      [brief(GO.cardGoals(area, 2027)), brief(GO.cardGoals(area, 2026)), brief(GO.cardGoals(area, 2025)), brief(GO.cardGoals(Object.assign({}, area, { last: [] }), 2026)), brief(GO.cardGoals(null, 2027))],
      [[[true, false, true], 6, false], [[true, false, false], 3, true], null, null, null]);
    eq("T-goal.4 the line counts what is reached for good; a kind this build does not know draws nothing", [GO.reachedCount(area.goals), GO.knownGoals([g(77, 1, 1), g(K.Park, 0, 1)]).map((x) => x.kind), GO.goalsOf([area], A) === area, GO.goalsOf([area], null)], [1, [K.Park], true, null]);
    eq("T-goal.6 before its season a goal to build counts already, the guests, the rides, the hours and the money do not", Object.entries(K).filter(([, k]) => !GO.buildsNow(g(k, 0, 1))).map(([n]) => n),
      ["Guests", "MonthGuests", "Rides", "Profit", "NoLoss", "LiftHours", "Net", "BusGuests", "Groomed", "Avalanches"]);
    eq("T-goal.7 the bus fills its bar, grooming too; months with avalanches are few enough or not", [g(K.BusGuests, 60, 240), g(K.Groomed, 40, 80), g(K.Groomed, -1, 80), g(K.Avalanches, 1, 2), g(K.Avalanches, 1, 2, { holds: true })].map(GO.goalShare), [0.25, 0.5, 0, 0, 1]);
    HR.setSeasonFirstMonth0(6);
    const first = 2027 * 12 + 6, w = (key, dayMin, snowMin) => ({ key, dayMin, snowMin, stormMin: 0, offMin: 0, rides: 0 });
    eq("T-goal.5 the first month of the season with half of its lift hours or more without snow", [GO.snowShortMonth([w(first - 7, 100, 100), w(first + 5, 100, 50), w(first + 6, 100, 80)], 2027), GO.snowShortMonth([w(first + 5, 100, 49), w(first + 6, 0, 0)], 2027)], [first + 5, -1]);
  }

  // T-side: the side view of the trail being drawn
  {
    const two = SV.sideParts([900, 600, 300, 100, 0], [30, 30, 20, 10], [2, 2, 1, 1], 100, 0);
    eq("T-side.1 neighbors of one color are one part, the parts meet, the top is on the left and highest",
      [two.map((p) => p.color), two[0].line.split(" ").length, two[0].line.split(" ").pop() === two[1].line.split(" ")[0], two[0].line.split(" ")[0], two[1].line.split(" ").pop()],
      [["blue", "green"], 3, true, "0,5", "400,71"]);
    eq("T-side.2 a flat trail stays flat: the height is stretched at most 3 times", SV.sideParts([20, 0], [2], [0], 1000, 0)[0].line, "0,68.6 400,71");
    eq("T-side.3 European grading has its own colors; nothing drawn or a broken row gives no part",
      [SV.sideParts([500, 0], [30], [2], 100, 1)[0].color, SV.sideParts([], [], [], 0, 0), SV.sideParts([5, 0], [1, 2], [1], 100, 0), SV.sideParts([5, 0], [1], [1], -1, 0)], ["red", [], [], []]);
    const scss = fs.readFileSync(path.join(srcDir, "hub", "hub.module.scss"), "utf8");
    eq("T-side.4 every color is the value of its token", [scss.includes(`--hubDiffBlack: ${SV.SIDE_BLACK};`), Object.keys(SV.SIDE_TOKEN).filter((k) => !scss.includes(`${SV.SIDE_TOKEN[k]}: ${SV.SIDE_LINE[k]};`))], [true, []]);
  }

  // T-seen, T-motion: numbers count from what the player saw last, one switch for every motion, one map for the sounds
  {
    const at = (value, month, open) => ({ value, month, open });
    eq("T-seen.1 counts from the seen value once per opening, never across a month, never without a change",
      [SR.countFrom(at(1412, 0, 3), 1581, 0, 4), SR.countFrom(at(1412, 0, 4), 1581, 0, 4), SR.countFrom(at(1412, 11, 3), 40, 0, 4), SR.countFrom(at(1581, 0, 3), 1581, 0, 4), SR.countFrom(null, 1581, 0, 4)],
      [1412, null, null, null, null]);
    eq("T-seen.1b a change after the settle time is no difference to the last look; before it the first other value counts",
      [SR.countStart(at(1412, 0, 3), 1581, 0, 4, 0), SR.countStart(at(1412, 0, 3), 1412, 0, 4, 100), SR.countStart(at(1412, 0, 3), 1581, 0, 4, SR.SETTLE_MS), SR.countStart(at(1412, 0, 3), 1581, 0, 4, SR.SETTLE_MS + 1), SR.countStart(null, 1581, 0, 4, 0)],
      [{ start: 1412, done: true }, { start: null, done: false }, { start: 1412, done: true }, { start: null, done: true }, { start: null, done: true }]);
    const steps = [0, 100, 300, 599, 600, 900].map((ms) => SR.countAt(1412, 1581, ms));
    eq("T-seen.2 starts at the seen value, only rises to the new one, ends exactly there", [steps[0], steps[4], steps[5], steps.every((v, i) => i === 0 || v >= steps[i - 1])], [1412, 1581, 1581, true]);
    eq("T-seen.3 the number stands before the difference goes", [SR.COUNT_MS <= 700, SR.DELTA_MS > SR.COUNT_MS], [true, true]);
    const css = fs.readFileSync(path.join(srcDir, "hub", "hub.module.scss"), "utf8").replace(/\r\n/g, "\n");
    const from = css.indexOf("\n.motion {\n"), to = css.indexOf("\n}\n", from);
    const moves = [...css.matchAll(/^\s*(transition|animation)[a-z-]*:.*$/gm)];
    eq("T-motion.1 every transition and animation of the hub stands under .motion", [from > 0, moves.length > 0, moves.filter((m) => m.index < from || m.index > to).map((m) => m[0].trim())], [true, true, []]);
    eq("T-motion.2 no motion takes longer than 0.7 s, none runs endlessly", moves.filter((m) => /infinite/.test(m[0]) || [...m[0].matchAll(/([\d.]+)(m?s)\b/g)].some((x) => Number(x[1]) * (x[2] === "ms" ? 0.001 : 1) > 0.7)).map((m) => m[0].trim()), []);
    eq("T-motion.4 only the mountain's chairs move longer, and only one file sets a transition itself", fs.readdirSync(path.join(srcDir, "hub")).filter((f) => /\.tsx?$/.test(f) && /style\.transition|transition:\s*[`"']|WebkitTransition/.test(fs.readFileSync(path.join(srcDir, "hub", f), "utf8"))), ["mountainMotion.ts"]);
    const sounds = fs.readFileSync(path.join(srcDir, "hub", "sounds.ts"), "utf8");
    const game = fs.readFileSync(path.join(__dirname, "..", "types", "ui.d.ts"), "utf8");
    const used = [...sounds.matchAll(/(?:: |\[)"([a-z-]+)"/g)].map((m) => m[1]);
    eq("T-motion.3 every sound is one of the game's, and only sounds.ts plays one", [used.length, used.filter((n) => !game.includes(` = "${n}"`)),
      fs.readdirSync(path.join(srcDir, "hub")).filter((f) => /\.tsx?$/.test(f) && f !== "sounds.ts" && /playSound/.test(fs.readFileSync(path.join(srcDir, "hub", f), "utf8")))], [5, [], []]);
  }

  // T-mountain: the painted mountain of the Overview (mountainRules.ts, mountainMotion.ts)
  {
    const pts = [1000, 8000, 1, 2000, 7000, 1, 3000, 6000, 1, 5000, 4000, 0, 7000, 2000, 1, 9000, 1000, 1], r = MT.ropeOf(pts), len = MT.ropeLength(r);
    eq("T-mountain.1 a rope keeps its ends and its bends, not each tower; one point is no rope", [r.x.length < 6, r.x[0], r.y[0], r.x[r.x.length - 1], MT.ropeOf([1, 2, 1])], [true, 44, 192, 396, null]);
    const up = MT.chairAt(r, 0.02), down = MT.chairAt(r, 1.98), hid = MT.chairAt(r, 0.45);
    eq("T-mountain.2 a chair goes up on one side and down on the other, a way repeats after two turns, behind a ridge it is not seen",
      [Math.round(Math.hypot(up.x - down.x, up.y - down.y) * 10) / 10, JSON.stringify(MT.chairAt(r, 2.3)) === JSON.stringify(MT.chairAt(r, 0.3)), up.seen, hid.seen], [4, true, true, false]);
    const sum = (c) => c.reduce((a, b) => a + b, 0), many = MT.chairCounts(Array.from({ length: 30 }, (_, i) => 50 + i * 10), Array(30).fill(false));
    const few = MT.chairCounts([200, 40, 300], [false, false, true]), ten = MT.chairCounts(Array(10).fill(260), Array(10).fill(false));
    eq("T-mountain.3 at most 40 chairs; two on a tram, more on a longer lift, an even number; with too many lifts the shortest ones have none",
      [MT.CHAIRS_MAX, sum(many) <= 40, many[0], many[29] >= 2, few[2], few[0] > few[1], few[1] >= 2, [...many, ...few, ...ten].every((n) => n % 2 === 0), sum(ten) <= 40], [40, true, 0, true, 2, true, true, true, true]);
    eq("T-mountain.4 a chair goes at an eighth of the real ride's time, at least 4 s; a lift without numbers still moves",
      [MT.wayS({ rideTimeS: 400 }), MT.wayS({ rideTimeS: 8 }), MT.wayS({ rideTimeS: 0, lengthM: 1000, speedMps: 2.5 }), MT.wayS(null)], [50, 4, 50, 30]);
    const box = [1, 1.24, 1.25, 1.5].map((s) => [s, MT.mountainBox(s)]);
    eq("T-mountain.5 the picture covers its box at every text size, as wide as the panel; from 1.25 on it is the low strip",
      box.map(([s, b]) => [b.up >= 0 && MT.MOUNTAIN_H * b.zoom - b.up >= b.h, Math.abs(MT.MOUNTAIN_W * b.zoom - MT.mountainWidth(s)) < 1e-6, b.h === MT.STRIP_H]), [[true, true, false], [true, true, false], [true, true, true], [true, true, true]]);
    const tops = [0, 20, 48, 80].flatMap((y) => [1, 1.25, 1.5].map((s) => { const b = MT.mountainBox(s, y), at = y * b.zoom - b.up; return at >= Math.min(16, y * b.zoom) - 1e-6 && at < b.h / 2 && MT.MOUNTAIN_H * b.zoom - b.up >= b.h - 1e-6; }));
    eq("T-mountain.18 the top of the ski area stays in the upper half of the box at every text size, with sky over it", [tops.every((x) => x), MT.skiTop({ lifts: [{ pts: [1, 9000, 1, 2, 2500, 1] }, { pts: [1, 5000, 1] }] }), MT.skiTop({ lifts: [] })], [true, 60, 48]);
    const L = [0, 1, 2, 3, 4, 5].map((s) => MT.mountainLight(s));
    eq("T-mountain.6 the day is clear, the low sun is warm, only the night and the hours beside it are dark and have lamps; an unknown hour is a day",
      [L.map((l) => l.warm > 0), L.map((l) => l.night > 0), L.map((l) => l.lamps), L[5].night > L[4].night, MT.mountainLight(9)],
      [[true, true, false, true, true, false], [true, false, false, false, true, true], [true, false, false, false, true, true], true, { warm: 0, night: 0, lamps: false }]);
    const st = BIND.LIFT_STATUS, why = BIND.LIFT_CLOSED_WHY, f = (status, w) => MT.liftFaulty({ status }, w);
    eq("T-mountain.7 the red lamp: no power, a gap, chairs that stop, debris; not a storm and not a lift without a trail",
      [f(st.NoPower), f(st.SectionMissing), f(st.ChairsStopped), f(st.Running, { closed: true, closedWhy: why.Debris }), f(st.Running, { closed: true, closedWhy: why.Storm }), f(st.Running), MT.liftFaulty(null)],
      [true, true, true, true, false, false, false]);
    eq("T-mountain.8 the picture shows with something built, in summer too", [MT.mountainOn({ snowReport: { summitDepthCm: 5 } }, 1, 0), MT.mountainOn({ snowReport: { summitDepthCm: 0 } }, 1, 1), MT.mountainOn({ snowReport: null }, 0, 1), MT.mountainOn({ snowReport: { summitDepthCm: 5 } }, 0, 0), MT.mountainOn(null, 1, 1)], [true, true, true, false, false]);
    const red = MT.ropeLines(MT.ropeOf([1000, 5000, 1, 3000, 5000, 1, 3000, 1000, 1, 3000, 500, 0]));
    eq("T-mountain.15 the red rope of a fault: a line for each part that is seen, its length and its turn", red.map((l) => [l.x, l.y, Math.round(l.w), Math.round(l.deg)]), [[44, 120, 88, 0], [132, 120, 96, -90]]);
    const printCs = fs.readFileSync(path.join(__dirname, "../../SkiResortMod/Systems/PrintRules.cs"), "utf8"), num = (re) => Number(re.exec(printCs)[1]);
    const px = Math.max(num(/MinPx = ([\d.]+)f/), 480 * num(/HubShare = ([\d.]+)f/)) * num(/LiftPx = px \* ([\d.]+)f/), bent = MT.ropeOf([1000, 9000, 1, 4000, 6300, 1, 5000, 5500, 0, 6000, 4400, 0, 9000, 1000, 1]);
    eq("T-mountain.17 the chairs ride on the painted rope: straight past the same bends as in C# PrintWork.Straighten, hidden stretches kept",
      [Math.abs(MT.ROPE_TOL - num(/LiftStraightEm = ([\d.]+)f/) * px / 2) < 0.01, bent.seen, bent.x.every((x, i) => Math.abs((x - bent.x[0]) * (bent.y[bent.y.length - 1] - bent.y[0]) - (bent.y[i] - bent.y[0]) * (bent.x[bent.x.length - 1] - bent.x[0])) < 0.01)], [true, [true, true, false, false, true], true]);
    const SN = BIND.SNOW_NOW, fl = MT.flakesOf(SN.Heavy);
    eq("T-mountain.16 snow falls only while it snows, 20 to 30 flakes, each from above the picture to below it, the same ones each time",
      [[SN.None, SN.Light, SN.Steady, SN.Heavy].map((n) => MT.flakesOf(n).length), fl.every((f) => MT.flakeAt(f, 0).y < 0 && MT.flakeAt(f, 0.999).y > MT.MOUNTAIN_H && f.x >= 0 && f.x <= 1 && f.s > 5), JSON.stringify(fl) === JSON.stringify(MT.flakesOf(SN.Heavy))], [[0, 20, 24, 30], true, true]);
    eq("T-mountain.9 a lamp at each station that is seen and at each lodge", MT.lampsOf({ lifts: [{ pts: [5000, 5000, 1, 6000, 4000, 1, 7000, 3000, 0] }], lodges: [1000, 5000] }), [{ x: 220, y: 120 }, { x: 44, y: 120 }]);
    const cs = fs.readFileSync(path.join(__dirname, "..", "..", "SkiResortMod", "Systems", "PanoramaSystem.Mountain.cs"), "utf8"), size = /MountainW = (\d+), MountainH = (\d+)/.exec(cs) || [0, 0, 0];
    eq("T-mountain.10 C# paints the picture at twice the size of the box", [Number(size[1]), Number(size[2])], [2 * MT.MOUNTAIN_W, 2 * MT.MOUNTAIN_H]);

    const mtCss = fs.readFileSync(path.join(srcDir, "hub", "hub.module.scss"), "utf8").replace(/\r\n/g, "\n"), tsx = fs.readFileSync(path.join(srcDir, "hub", "Mountain.tsx"), "utf8");
    const mtRule = (n) => (new RegExp("\\n\\." + n + " \\{\\n([^}]*)\\}").exec(mtCss) || ["", ""])[1], edgeTool = fs.readFileSync(path.join(__dirname, "make-mountain-images.js"), "utf8");
    const rem = (r, k) => Number((new RegExp("\\n?  " + k + ": (\\d+)rem;").exec(r) || [0, NaN])[1]);
    eq("T-mountain.14 the words lie over the picture and a dark edge that is longer than the picture is tall, soft only above the first line; no height in %",
      [/position: relative;/.test(mtRule("mtOver")), tsx.indexOf("styles.mtEdge") > 0 && tsx.indexOf("styles.mtEdge") < tsx.indexOf("styles.mtOver"), rem(mtRule("mtEdge"), "height") >= MT.MOUNTAIN_H, /overflow: hidden;/.test(mtRule("mountain")),
        edgeTool.includes(`t * ${rem(mtRule("mtEdge"), "height")} / ${rem(mtRule("mtWords"), "padding-top")})`), [...mtCss.matchAll(/\n\.mt\w+ \{\n([^}]*)\}/g)].filter((m) => /\n  (min-|max-)?height: [\d.]+%/.test("\n" + m[1])).length], [true, true, true, true, true, 0]);
    // The chairs in motion
    {
      const line = MT.ropeOf([0, 10000, 1, 10000, 10000, 1]), els = [0, 1].map(() => ({ style: {} })), xOf = (e) => Number(/translate3d\(([-\d.]+)rem/.exec(e.style.transform)[1]), clocks = new Map();
      const lift = [{ rope: line, wayS: 44, tram: false, chairs: els.map((el, i) => ({ el, turn: i })) }], step = () => { CLOCK.at += 1000; CLOCK.tick(); };
      clocks.set("1:1", { turned: 0.1, runs: false });
      const m = MM.moveChairs(lift, clocks, ["1:1"]), x0 = xOf(els[0]), still = els[0].style.transition;
      step();
      const x1 = xOf(els[0]);
      m.run([true]);
      const x2 = xOf(els[0]);
      step(); step();
      const x3 = xOf(els[0]), other = xOf(els[1]);
      m.run([false]);
      const x4 = xOf(els[0]), held = els[0].style.transition;
      step(); step();
      eq("T-mountain.11 the chairs of a lift that stands do not move; one that runs glides 10 rem a second here, the other side comes down",
        [x0, still, x1, Math.round(x2 - x1), Math.round(x3 - x2), other < 396, xOf(els[0]) === x4], [44, "none", 44, 10, 20, true, true]);
      eq("T-mountain.12 a stop holds the chair where it is seen, behind the place it was on the way to", [held, x4 < x3, x3 - x4 < 20], ["none", true, true]);
      m.stop();
      const again = [{ style: {} }, { style: {} }];
      MM.moveChairs([Object.assign({}, lift[0], { chairs: again.map((el, i) => ({ el, turn: i })) })], clocks, ["1:1"]).stop();
      eq("T-mountain.13 a page that opens again finds the chairs where it left them, and no timer stays", [xOf(again[0]), CLOCK.ended], [x4, 2]);
    }
  }

  const hr = require("./test-history-rules").run(srcDir);
  checks += hr.checks;
  for (const f of hr.failures) failures.push(`test-history-rules ${f}`);
  return { checks, failures };
}

module.exports = { run };
if (require.main === module) {
  const r = run(process.argv[2] || path.join(__dirname, "..", "src"));
  for (const f of r.failures) console.error(`test-hub-rules: FAIL ${f}`);
  console.log(`test-hub-rules: ${r.checks} check(s), failures=${r.failures.length}`);
  process.exit(r.failures.length ? 1 : 0);
}
