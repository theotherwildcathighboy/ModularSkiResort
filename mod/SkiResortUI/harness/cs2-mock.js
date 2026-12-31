/*
* harness/cs2-mock.js - browser stand-ins for the game's window modules, so build/SkiResortMod.mjs can mount in a plain
* browser (no game).
*
* The bundle is an ES module with window externals (webpack.config.js). It reads window.React, window["cs2/api"],
* window["cs2/ui"], window["cs2/l10n"], window["cs2/input"]. This file defines those names before the bundle is imported
* (index.html loads it after the React UMD scripts).
*
* Faithful: bindValue / useValue / bindLocalValue / trigger semantics (cs2/api typings in types/api.d.ts), LocalizedString
* placeholder substitution, LocalizedNumber unit formats as the hub expects them (src/hub/parts.tsx header), and the props of
* Panel / PanelFoldout / Button / FloatingButton / Tooltip that the hub uses.
* Not faithful: the game's own component styling (vanilla panel chrome, fonts, sounds, focus / gamepad), its full number
* localization, and anything C# computes. The harness only answers the triggers that a C# HubSystem would answer trivially
* (toggleHub, setHubOpen, selectResort, setPisteMap, glade*, rename). It logs everything else.
*
* Harness API (window.SkiHarness): bindings (name -> LocalValueBinding), set(name, value), get(name), log (trigger log array),
* onLog(fn), dict (locale id -> text, empty = fallbacks).
*/
(function () {
  "use strict";
  const React = window.React;
  if (!React) throw new Error("cs2-mock.js: window.React must be loaded first");
  const h = React.createElement;

  // ---- cs2/api --------------------------------------------------------------------------------
  class LocalValueBinding {
    constructor(initialValue) {
      this._value = initialValue;
      this.listeners = new Set();
      this.disposed = false;
    }
    get registered() { return true; }
    get value() { return this._value; }
    subscribe(listener) {
      const self = this;
      let current = listener;
      if (current) self.listeners.add(current);
      return {
        get value() { return self._value; },
        setChangeListener(next) {
          if (current) self.listeners.delete(current);
          current = next;
          if (current) self.listeners.add(current);
        },
        dispose() { if (current) self.listeners.delete(current); current = undefined; },
      };
    }
    dispose() { this.listeners.clear(); this.disposed = true; }
    update(newValue) {
      if (Object.is(newValue, this._value)) return;
      this._value = newValue;
      for (const l of Array.from(this.listeners)) { try { l(newValue); } catch (e) { console.error(e); } }
    }
  }

  const bindings = new Map();        // "group.name" -> LocalValueBinding
  const log = [];
  const logListeners = new Set();
  function pushLog(entry) {
    log.push(entry);
    if (log.length > 400) log.shift();
    for (const f of logListeners) { try { f(entry); } catch (e) { console.error(e); } }
  }
  function key(group, name) { return group + "." + name; }
  function bindValue(group, name, fallbackValue) {
    const k = key(group, name);
    let b = bindings.get(k);
    if (!b) { b = new LocalValueBinding(fallbackValue); bindings.set(k, b); }
    return b;
  }
  function bindLocalValue(initialValue) { return new LocalValueBinding(initialValue); }
  function useValue(binding) {
    const [v, setV] = React.useState(binding.value);
    React.useEffect(() => {
      const s = binding.subscribe(setV);
      setV(binding.value);
      return () => s.dispose();
    }, [binding]);
    return v;
  }
  function useValueRef(binding) {
    const ref = React.useRef(binding.value);
    React.useEffect(() => {
      const s = binding.subscribe((v) => { ref.current = v; });
      return () => s.dispose();
    }, [binding]);
    return ref;
  }
  function useValueOnChange(binding, onChange) {
    const v = useValue(binding);
    const prev = React.useRef(v);
    React.useEffect(() => { if (!Object.is(prev.current, v)) { onChange(v, prev.current); prev.current = v; } }, [v, onChange]);
    return v;
  }
  function get(name) { const b = bindings.get(key("skiResort", name)); return b ? b.value : undefined; }
  function set(name, value) { if (name === "infoviewPanel") { setInfoviewPanel(value); return; } if (name === "selectedPanel") { setSelectedPanel(value); return; } if (name === "lightingState" || name === "simulationPaused") { window["cs2/bindings"].time[name + "$"].update(value); return; } bindValue("skiResort", name, value).update(value); }
  function withoutHint(x, id) { const rest = (l) => l.filter((_, i) => x.ids[i] !== id); return { sign: x.sign, ids: rest(x.ids), until: rest(x.until), counts: rest(x.counts) }; }
  function sameEntity(a, b) { return (a ? a.index : 0) === (b ? b.index : 0) && (a ? a.version : 0) === (b ? b.version : 0); }
  function showArea(id) {
    const g = get("trailMap");
    if (g && g.panoState !== 3 && window.SkiPanoramaView) set("trailMap", Object.assign({}, g, window.SkiPanoramaView((g.panoAreas || []).length > 0 ? "large" : "ashflat", id || 0)));
  }
  function editArea(id, change) {
    const g = get("trailMap");
    if (g) set("trailMap", Object.assign({}, g, { panoEdited: true, panoAreas: g.panoAreas.map((a) => { const b = Object.assign({}, a); if (b.id === id) change(b); return b; }) }));
  }
  // contract 62 (T284): edit one area's live row
  function editLive(sign, f) { set("resortLive", (get("resortLive") || []).map((l) => (sameEntity(l.sign, sign) ? Object.assign({}, l, f(l)) : l))); }
  // the next plan takes the edit; while the season is not locked, the plan in force follows it
  function nextPlan(l, patch, own = true) {
    const n = Object.assign({}, l, { planOwnEarly: own && l.planOwnEarly }, patch, { planOwn: own });
    if (!l.planLocked) Object.assign(n, { passEarly: n.passNextEarly, passRisePct: n.passNextRisePct, passSaleMask: n.passNextSaleMask, passRiseMask: n.passNextRiseMask, planOnDefault: !own });
    return n;
  }

  // The C# HubSystem's trivial answers. Everything else is only logged.
  const answers = {
    toggleHub: () => set("hubOpen", !get("hubOpen")),
    setHubOpen: (open) => set("hubOpen", !!open),
    selectResort: (sign) => set("selectedResort", sign || { index: 0, version: 0 }),
    setPisteMap: (on) => set("pisteMap", !!on),
    // contract 64 (1.1 L3): the open lift gets its name list (the sample's names stand for any lift); Close lift flips the pushed value and
    // the service as C# SkiLiftDayRules.ServiceOf does (closed: Closing while skiers ride, else Closed; open: Open)
    ridersOpen: (lift) => { const g = get("liftRiders"); if (g) set("liftRiders", Object.assign({}, g, { open: lift || { index: 0, version: 0 } })); },
    setLiftClosed: (lift, closed) => { const g = get("liftRiders"); if (g) set("liftRiders", Object.assign({}, g, { lifts: (g.lifts || []).map((c) =>
      (c.entity && lift && c.entity.index === lift.index ? Object.assign({}, c, { closed: !!closed, service: closed ? (c.chair > 0 ? 1 : 2) : 0 }) : c)) })); },
    setLiftSummer: (lift, open) => { const g = get("lifts"); if (g) set("lifts", g.map((l) =>
      (l.entity && lift && l.entity.index === lift.index ? Object.assign({}, l, { summer: open ? 1 : 0 }) : l))); },
    liftMidStation: (way) => { const g = get("liftLine"); if (g && g.midStation) set("liftLine", Object.assign({}, g, { midStation: way })); },
    liftLineToggle: () => { const g = get("liftLine"); if (g) set("liftLine", Object.assign({}, g, { active: !g.active, state: "PickBase", type: "" })); },
    // contract 94 (r29): a lift's Edit opens the lift tool (its first step, PickBase: the section redo); C# also flies the camera there
    deleteLift: (lift) => { set("lifts", (get("lifts") || []).filter((l) => !(l.entity.index === lift.index && l.entity.version === lift.version))); },
    editLift: () => { const g = get("liftLine"); if (g) set("liftLine", Object.assign({}, g, { active: true, state: "PickBase", type: "" })); },
    // contract 94 (r29): a trail's Closed check (C# pushes RunRow.closed; its map line draws closed, as C# sends openState 0)
    setTrailClosed: (run, closed) => {
      const k = (e) => e && run && e.index === run.index;
      set("runs", (get("runs") || []).map((r) => (k(r.entity) ? Object.assign({}, r, { closed: !!closed }) : r)));
    },
    // contract 100 (r114): the Signs dock arms the object tool with a kind; the active kind again or "" stops
    placeSign: (id) => { const g = get("signTool"); if (g) set("signTool", Object.assign({}, g, { active: !id || id === g.active || !(g.kinds || []).includes(id) ? "" : id })); },
    quickRunsToggle: () => { const g = get("quickRuns"); if (g && (g.available || g.active)) set("quickRuns", Object.assign({}, g, { active: !g.active })); },
    setRunGunSpacing: (run, m) => set("runs", (get("runs") || []).map((r) => (r.entity && run && r.entity.index === run.index ? Object.assign({}, r, { gunSpacingM: m }) : r))),
    setRunLightSpacing: (run, m) => set("runs", (get("runs") || []).map((r) => (r.entity && run && r.entity.index === run.index ? Object.assign({}, r, { lightSpacingM: m }) : r))),
    // run types R3: a natural run carries no sliders (-1). A groomed one gets them back at Off, and the Groomed step is paid once
    setRunGroomed: (run, on) => set("runs", (get("runs") || []).map((r) => (r.entity && run && r.entity.index === run.index && r.kind !== 4
      ? Object.assign({}, r, { kind: on ? 0 : 3, gunSpacingM: on ? 0 : -1, lightSpacingM: on ? 0 : -1, paidSteps: on ? (r.paidSteps | 4) : r.paidSteps }) : r))),
    // contract 70 (1.1 T6): the Trail tile's option rows, each 0 / 1
    setDrawRun: (k, v) => { const g = get("drawRun"); if (g && (k === "create" || k === "cancel")) set("drawRun", Object.assign({}, g, { pending: false, pendingBlock: "" })); else if (g && k === "regrade") set("drawRun", Object.assign({}, g, { regrade: v === 1 ? 4 : 2, regradeEarth: 8400, regradeDepth: 3.4, regradeCost: 8400, regradeWhy: "" })); else if (g && (k === "parkPick" || k === "target")) set("drawRun", Object.assign({}, g, { [k]: v })); else if (g && k === "ground") set("drawRun", Object.assign({}, g, { catTrack: v > 0, skiWay: v === 2, bowl: false, park: false })); else if (g && k === "bowl") set("drawRun", Object.assign({}, g, { bowl: !!v, catTrack: v ? false : g.catTrack })); else if (g && (k === "evenSlope" || k === "smoothRolls")) set("drawRun", Object.assign({}, g, v ? { evenSlope: false, smoothRolls: false } : {}, { [k]: !!v })); else if (g && ["groomed", "guns", "lights", "signs", "direct", "trackGuns", "snap"].includes(k)) set("drawRun", Object.assign({}, g, { [k]: !!v })); },
    // contract 70: a trail's features On / Off (the spacing in use is C#'s; the mock shows 90 m), delete, edit (the tool toggles), the map
    setTrailGuns: (run, on) => set("runs", (get("runs") || []).map((r) => (r.entity && run && r.entity.index === run.index ? Object.assign({}, r, { gunSpacingM: on ? 90 : 0 }) : r))),
    setTrailSigns: (run, on) => set("runs", (get("runs") || []).map((r) => (r.entity && run && r.entity.index === run.index ? Object.assign({}, r, { signsOff: !on }) : r))),
    setTrailLights: (run, on) => set("runs", (get("runs") || []).map((r) => (r.entity && run && r.entity.index === run.index ? Object.assign({}, r, { lightSpacingM: on ? 90 : 0 }) : r))),
    deleteTrail: (run) => { const k = (e) => e && run && e.index === run.index && e.version === run.version; set("runs", (get("runs") || []).filter((r) => !k(r.entity))); set("runLive", (get("runLive") || []).filter((r) => !k(r.entity))); },
    editTrail: () => { const d = get("drawRun"); if (d) set("drawRun", Object.assign({}, d, { active: d.park || !d.active, park: false })); },
    // contract 90 (1.1 T355c): the terrain park rows. The mock flips the flag and the tool's park mode; Auto line and Remove all set the counts
    setTrailPark: (run, on) => set("runs", (get("runs") || []).map((r) => (r.entity && run && r.entity.index === run.index ? Object.assign({}, r, { park: !!on }, on ? {} : { parkSize: 0, parkFeatures: 0, parkStanding: 0, parkUpkeep: 0 }) : r))),
    editParkFeatures: () => { const d = get("drawRun"); if (d) set("drawRun", Object.assign({}, d, { active: !(d.active && d.park), park: !(d.active && d.park) })); },
    parkAutoLine: (run) => set("runs", (get("runs") || []).map((r) => (r.entity && run && r.entity.index === run.index ? Object.assign({}, r, { park: true, parkSize: Math.max(r.parkSize, 2), parkFeatures: r.parkFeatures + 4, parkStanding: r.parkStanding + 4, parkUpkeep: r.parkUpkeep + 280 }) : r))),
    parkClear: (run) => set("runs", (get("runs") || []).map((r) => (r.entity && run && r.entity.index === run.index ? Object.assign({}, r, { parkSize: 0, parkFeatures: 0, parkStanding: 0, parkUpkeep: 0 }) : r))),
    // contract 113: a groomer or a pump more or less (the price stays C#'s), a trail moved in the snowmaking order, the notice closed
    operationsUnits: (b, buy) => set("buildings", (get("buildings") || []).map((r) => (r.building.index === b.index ? Object.assign({}, r, { units: Math.min(4, Math.max(1, r.units + (buy ? 1 : -1))) }) : r))),
    // A bus more or less; the prices stay C#'s
    busUnits: (stop, buy) => set("busStops", (get("busStops") || []).map((s) => { if (s.stop.index !== stop.index) return s;
      const buses = Math.min(s.maxBuses, Math.max(1, s.buses + (buy ? 1 : -1))); return Object.assign({}, s, { buses, canBuy: buses < s.maxBuses, canSell: buses > 1, busesMonthly: buses * s.oneBusMonthly }); })),
    busRoute: (stop, home) => set("busStops", (get("busStops") || []).map((s) => (s.stop.index === stop.index ? Object.assign({}, s, { home, buses: home.index ? -1 : 1, onBoard: -1, busesMonthly: home.index ? 0 : s.oneBusMonthly }) : s))),
    snowOrderMove: (trail, step) => { const o = get("operations"); if (o) set("operations", Object.assign({}, o, { areas: o.areas.map((a) => {
      const i = a.order.findIndex((e) => e.index === trail.index), j = step === 0 ? 0 : i + step;
      if (i < 0 || j < 0 || j >= a.order.length) return a;
      const order = a.order.slice(); order.splice(j, 0, order.splice(i, 1)[0]);
      return Object.assign({}, a, { order });
    }) })); },
    // C#: avalanche rows (p33, p34) for today = -1, the others until the next opening, here Dec 2033
    hideHint: (sign, id, count) => { const all = get("hiddenHints") || [], o = withoutHint(all.find((x) => x.sign.index === sign.index) || { sign, ids: [], until: [], counts: [] }, id);
      set("hiddenHints", all.filter((x) => x.sign.index !== sign.index).concat([{ sign, ids: o.ids.concat([id]), until: o.until.concat([id === "p33" || id === "p34" ? -1 : 24407]), counts: o.counts.concat([count]) }])); },
    // The choice of an avalanche morning. Closed keeps the time the trails would open
    avalancheMorning: (sign, choice) => set("avalancheMornings", (get("avalancheMornings") || []).map((m) => (m.sign.index === sign.index
      ? Object.assign({}, m, { choice }, choice === 1 ? { openMin: m.blastMin, blastMin: -1 } : {}) : m))),
    snowLoad: (trail, state) => set("snowLoads", (get("snowLoads") || []).map((l) => (l.trail.index === trail.index ? Object.assign({}, l, { state }) : l))),
    closeRecordNews: (sign, key) => set("news", (get("news") || []).filter((x) => !(x.kind === 10 && x.sign.index === sign.index && x.key === key))),
    showHint: (sign, id) => set("hiddenHints", (get("hiddenHints") || []).map((x) => (x.sign.index === sign.index ? withoutHint(x, id) : x)).filter((x) => x.ids.length > 0)),
    addAreaGuns: (sign) => { const o = get("operations"); if (o) set("operations", Object.assign({}, o, { areas: o.areas.map((a) => (a.sign.index === sign.index ? Object.assign({}, a, { gunsCost: -1, canBuyGuns: false }) : a)) })); },
    operationsNoticeClose: () => { const o = get("operations"); if (o) set("operations", Object.assign({}, o, { notice: false })); },
    trailMapOpen: (open) => { const g = get("trailMap"); if (g) set("trailMap", Object.assign({}, g, { open: !!open })); },
    // The painted view of the harness (scenarios.js SkiPanoramaView): the large resort for a map with areas, else Ash Flat. A failed image turns
    // the painted view off for the session, as C# does.
    trailMapView: (view) => { const g = get("trailMap"); if (g) (view === 1 ? showArea(g.panoWanted) : set("trailMap", Object.assign({}, g, { view: 0, pano: "" }))); },
    trailMapArea: (id) => showArea(id),
    trailMapAreaName: (id, name) => editArea(id, (a) => { a.name = name || `Area ${id}`; }),
    trailMapAreaPoster: (id, on) => editArea(id, (a) => { a.poster = !!on; }),
    trailMapAreaTurn: (id, right) => editArea(id, (a) => { a.view = (a.view + (right ? 1 : 23)) % 24; }),
    trailMapAreaLift: (lift, id) => { const g = get("trailMap"); if (g) set("trailMap", Object.assign({}, g, { panoEdited: true, lifts: g.lifts.map((l) => (l.entity.index === lift.index ? Object.assign({}, l, { area: id, areaTop: id }) : l)) })); },
    trailMapStyle: (style) => { const g = get("trailMap"); if (g) set("trailMap", Object.assign({}, g, { panoStyle: style })); },
    trailMapAreaReset: () => { const g = get("trailMap"), p = window.SkiPanorama.large; if (g) set("trailMap", Object.assign({}, g, { panoEdited: false, panoAreas: p.areas, lifts: g.lifts.map((l, i) => Object.assign({}, l, { area: p.lifts[i].area, areaTop: p.lifts[i].areaTop })) })); },
    // contract 81 (1.1 T346): Save as picture: saving, then saved after a short wait (the harness writes no file)
    trailMapExport: (size, labels) => {
      const g = get("trailMap"); if (!g || g.exportState === 1) return;
      set("trailMap", Object.assign({}, g, { exportState: 1, exportFile: "", exportFail: 0 }));
      setTimeout(() => { const h = get("trailMap"); if (h) set("trailMap", Object.assign({}, h, { exportState: 2,
        exportFile: `Ash Flat trail map 2026-12-05${size === 1 ? "" : " (2)"}${labels ? "" : " (3)"}.png` })); }, 1500);
    },
    trailMapPanoFailed: () => { const g = get("trailMap"); if (g) set("trailMap", Object.assign({}, g, { view: 0, pano: "", panoState: 3 })); },
    quickRunsSet: (k, v) => { const g = get("quickRuns"); if (g && ["plan", "trees", "group", "species", "level"].includes(k)) set("quickRuns", Object.assign({}, g, k === "plan" ? { choiceEdited: false, choices: (g.choices || []).map((c) => Object.assign({}, c, { picked: c.size === v })) } : { [k === "level" ? "treeLevel" : k]: k === "trees" ? !!v : v })); },
    deleteCatTrack: (run) => { const k = (e) => e && run && e.index === run.index && e.version === run.version; set("runs", (get("runs") || []).filter((r) => !k(r.entity))); set("runLive", (get("runLive") || []).filter((r) => !k(r.entity))); },
    gladeToggle: () => { const g = get("glade"); if (g) set("glade", Object.assign({}, g, { active: !g.active })); },
    gladeSetLevel: (level) => { const g = get("glade"); if (g) set("glade", Object.assign({}, g, { level })); },
    gladeSetTreeLine: (treeLine) => { const g = get("glade"); if (g) set("glade", Object.assign({}, g, { treeLine: !!treeLine })); },
    // contract 56 (r3/sliders, DECISIONS 677): the season pass slider (C# SkiMoneyRules.ClampPassSetting: 20..3,000 step 20, 0 = automatic)
    setPassPrice: (n) => { const c = get("city"); if (c) set("city", Object.assign({}, c, { passPrice: n <= 0 ? 0 : Math.min(3000, Math.max(20, Math.round(n / 20) * 20)) })); },
    setTicketPrice: (price) => { const c = get("city"); if (c) set("city", Object.assign({}, c, price < 0 ? { ticketAuto: true } : { ticketAuto: false, ticketPrice: Math.min(500, Math.max(0, Math.round(price / 5) * 5)) })); },
    // contract 62 (T284): the area's own prices on its live row (C# sanitizes the plan; the mock keeps the run unbroken roughly). A locked
    // season keeps its plan in force; the next plan takes the edit.
    setAreaTicket: (sign, price) => editLive(sign, (l) => {
      const areaTicket = Math.min(400, Math.max(0, Math.round(price / 5) * 5));
      return { areaTicket, ticketOwn: true, lessonDefault: Math.round(1.5 * areaTicket),
        areaLesson: l.lessonOwn && areaTicket > 0 ? Math.min(2 * Math.round(1.5 * areaTicket), l.areaLesson || 5) : Math.round(1.5 * areaTicket) };
    }),
    // the lesson price: its own, or 1.5 tickets (C# SkiMoneyRules.AreaLessonPrice)
    setAreaLesson: (sign, n) => editLive(sign, (l) => ({ areaLesson: Math.min(Math.floor(2 * l.lessonDefault / 5) * 5, Math.max(5, Math.round(n / 5) * 5)), lessonOwn: true })),
    setAreaPassEarly: (sign, n) => editLive(sign, (l) => nextPlan(l, { passNextEarly: Math.min(3000, Math.max(20, Math.round(n / 20) * 20)), planOwnEarly: true })),
    setAreaPassRise: (sign, n) => editLive(sign, (l) => nextPlan(l, { passNextRisePct: Math.min(50, Math.max(0, Math.round(n / 5) * 5)) })),
    setAreaPassMonths: (sign, v) => editLive(sign, (l) => nextPlan(l, { passNextSaleMask: v & 0xfff, passNextRiseMask: (v >> 12) & 0xfff })),
    setAreaSeason: (sign, n) => editLive(sign, () => ({ seasonOwn: n !== (10 | (4 << 4)), seasonOpen: n & 15, seasonClose: (n >> 4) & 15 })),
    setAreaUseDefault: (sign, part) => editLive(sign, (l) => {
      const c = get("city") || {};
      if (part === 1) return { ticketOwn: false, areaTicket: c.ticketAuto ? Math.max(100, Math.floor(l.dayWorthPct / 5) * 5) : c.ticketPrice };
      if (part === 3) return { lessonOwn: false, areaLesson: l.lessonDefault };
      return nextPlan(l, { passNextEarly: c.passPrice > 0 ? c.passPrice : Math.min(1200, Math.round(l.seasonPassTicket * 6 / 20) * 20), passNextRisePct: 15, passNextSaleMask: 0x1e, passNextRiseMask: 0x8 }, false);
    }),
    launch: (id) => {
      const items = get("build") || [];
      set("build", items.map((it) => Object.assign({}, it, { active: it.id === id ? !it.active : false })));
      const d = get("drawRun"), now = (get("build") || []).some((it) => it.id === "runGroomed" && it.active);
      if (d) set("drawRun", Object.assign({}, d, { active: now }));
    },
    rename: (entity, name) => {
      const nm = String(name || "").trim().slice(0, 64);
      for (const [list, field] of [["resorts", "sign"], ["runs", "entity"], ["lifts", "entity"]]) {
        const rows = get(list) || [];
        if (rows.some((r) => sameEntity(r[field], entity))) {
          set(list, rows.map((r) => sameEntity(r[field], entity)
            ? Object.assign({}, r, { name: nm || (r.defaultName || r.name), customName: !!nm }) : r));
        }
      }
    },
  };
  function trigger(group, name, ...args) {
    pushLog({ t: Date.now(), group, name, args });
    const a = answers[name];
    if (group === "skiResort" && a) { try { a(...args); } catch (e) { console.error("harness answer failed", name, e); } }
  }
  function call(group, name, ...args) { pushLog({ t: Date.now(), group, name: "call:" + name, args }); return Promise.resolve(undefined); }
  function bindMap() { return { getValue: () => undefined, subscribe: () => ({ value: undefined, setChangeListener() {}, dispose() {} }), dispose() {} }; }
  function bindEvent() { return { subscribe: () => ({ dispose() {} }), dispose() {} }; }
  function bindTrigger(group, name) { return () => trigger(group, name); }
  function bindTriggerWithArgs(group, name) { return (...args) => trigger(group, name, ...args); }

  window["cs2/api"] = {
    bindValue, bindLocalValue, bindMap, bindEvent, bindTrigger, bindTriggerWithArgs, trigger, call,
    useValue, useValueRef, useValueOnChange, LocalValueBinding,
    useReducedValue: (binding, reducer, initial) => { const v = useValue(binding); const [acc, setAcc] = React.useState(initial); React.useEffect(() => setAcc((c) => reducer(c, v)), [v]); return acc; },
    useMapValue: () => undefined, useMapValues: () => [], useMapValueOnChange: () => undefined,
  };

  // ---- cs2/l10n -------------------------------------------------------------------------------
  const Unit = {
    Integer: "integer", IntegerRounded: "integerRounded", IntegerPerMonth: "integerPerMonth", IntegerPerHour: "integerPerHour",
    FloatSingleFraction: "floatSingleFraction", FloatTwoFractions: "floatTwoFractions", FloatThreeFractions: "floatThreeFractions",
    Percentage: "percentage", PercentageSingleFraction: "percentageSingleFraction", PercentagePrecise: "percentagePrecise",
    Angle: "angle", Length: "length", Area: "area", Volume: "volume", VolumePerMonth: "volumePerMonth", Weight: "weight",
    WeightPerCell: "weightPerCell", WeightPerMonth: "weightPerMonth", Power: "power", Energy: "energy", DataRate: "dataRate",
    DataBytes: "dataBytes", DataMegabytes: "dataMegabytes", Money: "money", MoneyPerCell: "moneyPerCell",
    MoneyPerMonth: "moneyPerMonth", MoneyPerHour: "moneyPerHour", MoneyPerDistance: "moneyPerDistance",
    MoneyPerDistancePerMonth: "moneyPerDistancePerMonth", BodiesPerMonth: "bodiesPerMonth", XP: "xp", Temperature: "temperature",
    NetElevation: "netElevation", ScreenFrequency: "screenFrequency", Height: "height", Custom: "custom",
  };
  // Vanilla's own money wrapper (en-US), for parts.tsx shortMoneyText: the hub's source holds no cent mark (check-bundle glyph list).
  const dict = { "Common.VALUE_MONEY": "{SIGN}¢{VALUE}" };
  const thousands = (n) => Math.round(n).toLocaleString("en-US");
  // Vanilla zc with Common.VALUE_MONEY "{SIGN}¢{VALUE}": the minus stands before the currency sign ("-¢34,155")
  const money = (v, plus) => (Math.round(v) < 0 ? "-" : plus) + "¢" + thousands(Math.abs(v));
  const dec1 = (n) => { const s = (Math.round(n * 10) / 10).toFixed(1); return s.endsWith(".0") ? s.slice(0, -2) : s; };
  // Vanilla Xc (installed index.js): under 100 one decimal (a trailing .0 dropped), else whole, with thousands separators. The km / mi / ac / km² and
  // the rounded integers use it, so "2,483 km" and "173k" read as in the game (the old dec1 wrote "2483 km").
  const xc1 = (n) => { const a = Math.abs(n); const t = a < 100 ? dec1(a) : String(Math.round(a)); return (n < 0 ? "-" : "") + t.replace(/\B(?=(\d{3})+(?!\d))/g, ","); };
  // As vanilla (installed index.js@503140): U+00A0 only between two digits. The number-unit space stays ASCII ("376 m"): the hub's
  // own unitNbsp (hubRules.ts) must glue it, and the layout test's number-unit scan proves it does (round 624).
  const nbsp = (s) => s.replace(/(\d) (\d)/, "$1 $2");
  // Lengths, heights, areas and temperatures read loc.unitSettings like vanilla (installed index.js unit table): the hub hands a copy
  // with the mod's unit choices (parts.tsx unitLoc), so the imperial scenario renders yd / mi / ft / ft² / acres and °F.
  function renderNumber(loc, props) {
    const v = Number(props.value);
    const sign = props.signed && v > 0 ? "+" : "";
    const us = (loc && loc.unitSettings) || localization.unitSettings;
    const imp = us.unitSystem === 1;
    switch (props.unit) {
      case Unit.Length:
        if (imp) return nbsp(sign + (Math.abs(v) < 1609 ? thousands(v / 0.9144) + " yd" : xc1(v / 1609.344) + " mi"));
        return nbsp(sign + (Math.abs(v) < 1000 ? thousands(v) + " m" : xc1(v / 1000) + " km"));
      case Unit.Height: return nbsp(sign + (imp ? thousands(v * 3.28084) + " ft" : thousands(v) + " m"));
      case Unit.Area:
        if (imp) return nbsp(sign + (Math.abs(v / 0.092903) < 100000 ? thousands(v / 0.092903) + " ft²" : xc1(v / 4046.873) + " ac"));
        return nbsp(sign + (Math.abs(v) < 100000 ? thousands(v) + " m²" : xc1(v / 1e6) + " km²"));
      case Unit.Angle: return sign + dec1(v) + "°";
      case Unit.Percentage: return sign + thousands(v) + "%";
      case Unit.PercentageSingleFraction: return sign + dec1(v) + "%";
      case Unit.Money: return money(v, sign);
      case Unit.MoneyPerMonth: return money(v, sign) + "/month";
      case Unit.MoneyPerHour: return money(v, sign) + "/h";
      case Unit.IntegerPerMonth: return sign + thousands(v) + "/month";
      case Unit.IntegerPerHour: return sign + thousands(v) + "/h";
      case Unit.FloatSingleFraction: return sign + dec1(v);
      case Unit.FloatTwoFractions: return sign + v.toFixed(2);
      case Unit.Temperature:
        return us.temperatureUnit === 1 ? sign + thousands(v * 9 / 5 + 32) + "°F" : us.temperatureUnit === 2 ? sign + thousands(v + 273.16) + " K" : sign + thousands(v) + "°C";
      case Unit.IntegerRounded: return Math.abs(v) < 1e3 ? sign + thousands(v) : Math.abs(v) < 1e6 ? sign + xc1(v / 1e3) + "k" : sign + xc1(v / 1e6) + "M";
      case Unit.Integer: default: return sign + thousands(v);
    }
  }
  const localization = {
    translate: (id, fallback) => (id != null && Object.prototype.hasOwnProperty.call(dict, id)) ? dict[id] : (fallback === undefined ? null : fallback),
    unitSettings: { timeFormat: 0, temperatureUnit: 0, unitSystem: 0 },
  };
  function useLocalization() { return localization; }
  function locComponent(renderString) {
    const C = React.memo(function Loc(props) { return h("span", null, renderString(localization, props)); });
    C.renderString = renderString;
    return C;
  }
  const LocalizedNumber = locComponent(renderNumber);
  const LocalizedFraction = locComponent((loc, p) => renderNumber(loc, { value: p.value, unit: p.unit }) + " / " + renderNumber(loc, { value: p.total, unit: p.unit }));
  const LocalizedBounds = locComponent((loc, p) => renderNumber(loc, { value: p.min, unit: p.unit }) + " – " + renderNumber(loc, { value: p.max, unit: p.unit }));
  function renderArg(arg, loc) {
    if (arg == null) return "";
    if (typeof arg === "string" || typeof arg === "number") return String(arg);
    if (React.isValidElement(arg) && arg.type && typeof arg.type.renderString === "function") return arg.type.renderString(loc || localization, arg.props);
    if (React.isValidElement(arg)) return "[" + (typeof arg.type === "string" ? arg.type : (arg.type && arg.type.name) || "") + "/]"; // the game prints any other element so
    return arg;
  }
  const LocalizedString = React.memo(function LocalizedString(props) {
    const text = localization.translate(props.id, props.fallback == null ? (props.showIdOnFail ? props.id : "") : props.fallback) || "";
    const args = props.args || {};
    const parts = text.split(/(\{[A-Za-z0-9_]+(?::[A-Za-z]+)?\})/g);
    const out = parts.map((p, i) => {
      const m = /^\{([A-Za-z0-9_]+)(?::[A-Za-z]+)?\}$/.exec(p);
      if (!m) return p;
      const a = renderArg(args[m[1]]);
      return typeof a === "string" ? a : h(React.Fragment, { key: i }, a);
    });
    return h("span", null, ...out);
  });
  LocalizedString.renderString = (loc, props) => {
    const text = loc.translate(props.id, props.fallback) || "";
    return text.replace(/\{([A-Za-z0-9_]+)(?::[A-Za-z]+)?\}/g, (_, k) => { const a = renderArg((props.args || {})[k], loc); return typeof a === "string" ? a : "?"; });
  };
  window["cs2/l10n"] = {
    Unit, UnitSystem: { Metric: 0, Freedom: 1 }, useLocalization, useCachedLocalization: useLocalization,
    LocalizedNumber, LocalizedString, LocalizedFraction, LocalizedBounds,
    LocalizedPercentage: locComponent((loc, p) => thousands(100 * p.value / (p.max || 1)) + "%"),
    LocalizedEntityName: locComponent((loc, p) => String(p.value && p.value.name || "")),
    LocalizedNumber$1: LocalizedNumber, LocalizedString$1: LocalizedString, LocalizedFraction$1: LocalizedFraction, LocalizedBounds$1: LocalizedBounds,
  };

  // ---- cs2/input / cs2/utils / cs2/bindings / cs2/modding ------------------------------------
  // 1.1 T6: InputActionConsumer (HubEscape) draws nothing; the harness has no game input.
  window["cs2/input"] = { FOCUS_DISABLED: "FOCUS_DISABLED", FOCUS_AUTO: "FOCUS_AUTO", useUniqueFocusKey: () => "focus",
    InputActionConsumer: (props) => (props && props.children) || null };
  window["cs2/utils"] = { entityEquals: sameEntity, Entity: { Null: { index: 0, version: 0 } } };
  // 1.1 T6 + wave 3: the vanilla values HubEscape reads (the default tool, nothing selected, the main game screen, no game panel).
  window["cs2/bindings"] = {
    tool: { DEFAULT_TOOL: "Default Tool", activeTool$: bindLocalValue({ id: "Default Tool" }) },
    selectedInfo: { selectedEntity$: bindLocalValue({ index: 0, version: 0 }) },
    game: { activeGameScreen$: bindLocalValue(0), activeGamePanel$: bindLocalValue(null), blockingPanelActive$: bindLocalValue(false) },
    toolbar: { selectedAssetMenu$: bindLocalValue({ index: 0, version: 0 }) },
    infoview: { infoviews$: bindLocalValue([]) },
    // the scenario keys `lightingState` (LightingState: 2 = day) and `simulationPaused`
    time: { lightingState$: bindLocalValue(2), simulationPaused$: bindLocalValue(false) },
  };
  // A stand-in for the game's Disaster Control panel, in the game's own markup and classes (index.js ActiveInfoviewPanel, InfoviewMenu), so
  // index.css gives it its real place, width and height. The scenario key `infoviewPanel`: null, or { menu: the info view menu is open,
  // folded: only the header, selected: an object is selected (the game hides the panel) }. Not a binding of ours.
  const MENU_GROUPS = [6, 7, 5, 6, 4];
  const legendRow = (name, type, color, gradient) => '<div class="infomode-item_K8b active_m64"><div class="header_dAd"><div class="title_tX0">' +
    (color ? '<div class="symbol_aAH color_Q5Z" style="background-color:' + color + '"></div>' : "") + '<div class="title-text_uCA">' + name + '</div></div><div class="type_puL"><div>' + type +
    '</div><div class="checkbox_JWP" style="border:1px solid rgba(255,255,255,.5);border-radius:3rem"></div></div></div>' +
    (gradient ? '<div class="legend_K3N"><div class="label_oSR">' + gradient[0] + '</div><div style="flex:1;height:5rem;margin:0 6rem;background:' + gradient[2] + '"></div><div class="label_oSR">' + gradient[1] + '</div></div>' : "") + "</div>";
  const textRow = (l, r, cls) => '<div class="labels_L7Q row_S2v ' + cls + '"><div class="left_Lgw row_S2v">' + l + '</div>' + (r === undefined ? "" : '<div class="right_k3O row_S2v">' + r + "</div>") + "</div>";
  function setInfoviewPanel(v) {
    const g = window["cs2/bindings"];
    g.game.activeGamePanel$.update(v && v.menu ? { __Type: "Game.UI.InGame.InfoviewMenu" } : null);
    g.selectedInfo.selectedEntity$.update(v && v.selected ? { index: 7, version: 1 } : { index: 0, version: 0 });
    g.infoview.infoviews$.update(MENU_GROUPS.flatMap((n, i) => Array.from({ length: n }, (_, k) => ({ id: i + "-" + k, group: i }))));
    let el = document.getElementById("h-infoview");
    if (el) el.remove();
    const stage = document.getElementById("stage");
    if (!v || !stage || v.selected) return;
    el = document.createElement("div");
    el.id = "h-infoview";
    el.className = "info-layout_BVk";
    const body = '<div class="content_XD5 content_AD7"><div style="padding:10rem 16rem">' + textRow("Shelter Availability", "0 %", "uppercase_RJI") +
      '<div style="height:8rem;margin:6rem 0 10rem;background:linear-gradient(90deg,#d43a1a,#e0a020,#3f9b30)"></div>' + textRow("Sheltered Citizens", "0", "small_ExK") + textRow("Shelter Capacity", "0", "small_ExK") + "</div>" +
      '<div class="infomodes-panel_B0O">' + textRow("Map Legend", undefined, "uppercase_RJI") + '<div class="space_uKL"></div>' +
      legendRow("Disaster Prevention Facilities", "Building color", "#28a068") + legendRow("Emergency Shelters", "Building color", "#2d87c3") + legendRow("Evacuation Buses", "Object color", "#4caf32") +
      legendRow("Emergency Shelter Coverage", "Network color", null, ["Bad", "Good", "linear-gradient(90deg,#c8143c,#e0a020,#28e650)"]) + legendRow("Destroyed Buildings", "Object color", "#14100f") +
      legendRow("Building Damage", "Object color", null, ["Low", "High", "linear-gradient(90deg,#c8c8c8,#e07820,#a01010)"]) + "</div></div>";
    const panel = '<div class="panel_YqS active-infoview-panel_aTq infoview-menu_VQI"><div class="header_H_U header_Bpo"><div class="title-bar_PF4"><div class="icon-space_h_f"></div>' +
      '<div class="title_SVH title_zQN">Disaster Control</div><div class="icon-space_h_f"></div></div></div>' + (v.folded ? "" : body) + "</div>";
    const menu = '<div class="panel_YqS menu_O_M"><div class="content_XD5 content_AD7 content_Hzl">' + MENU_GROUPS.map((n) => '<div class="row_B8G">' +
      '<div class="container_Mil"><div class="button_FBo item_IYJ" style="background:rgba(255,255,255,.2)"></div></div>'.repeat(n) + "</div>").join("") + "</div></div>";
    el.innerHTML = v.menu ? '<div class="infoview-menu_LhU">' + menu + "<div>" + panel + "</div></div>" : panel;
    if (v.menu) el.querySelector(".active-infoview-panel_aTq").style.maxWidth = "440rem";   // .menu_O_M+div reaches the panel itself in the game
    stage.insertBefore(el, stage.firstChild);
  }
  // A stand-in for the game's selected-info panel, in the game's own markup and classes (index.js SelectedInfoPanel), so index.css gives it
  // its real place and width. The scenario key `selectedPanel`: null, or { side: "household" (the family list), "line" (the stops of a
  // transit line) or "", scroll: the panel has a scroll bar, 12rem wider }.
  let selections = 7;
  function setSelectedPanel(v) {
    const old = document.getElementById("h-selected");
    if (old) old.remove();
    const stage = document.getElementById("stage");
    if (!v || !stage) return;
    window["cs2/bindings"].selectedInfo.selectedEntity$.update({ index: ++selections, version: 1 });
    const el = document.createElement("div");
    el.id = "h-selected";
    el.className = "info-layout_BVk";
    const head = (t) => '<div class="header_H_U header_Bpo"><div class="title-bar_PF4"><div class="icon-space_h_f"></div><div class="title_SVH title_zQN">' + t + '</div><div class="icon-space_h_f"></div></div></div>';
    const rows = (n) => '<div class="content_XD5 content_AD7" style="padding:10rem 16rem;font-size:var(--fontSizeS);color:#fff">' + ('<div style="padding:5rem 0">Row</div>').repeat(n) + "</div>";
    const side = v.side === "household" ? '<div class="panel_YqS household-sidebar-section_Pp8 sidebar_fgt">' + head("The Castiel Family") + rows(8) + "</div>"
      : v.side === "line" ? '<div class="panel_YqS line-visualizer-section_MKT sidebar_fgt">' + head("Line") + rows(12) + "</div>" : "";
    el.innerHTML = '<div class="wrapper_SgH"><div class="row_OqM container_Ty2 selected-info-panel_iIe">' + side +
      '<div class="panel_YqS selected-info-panel_gG8' + (v.scroll ? " scrollbar-visible_MOy" : "") + '">' + head("Sasha Castiel") + rows(v.rows || 11) + "</div></div></div>";
    stage.insertBefore(el, stage.firstChild);
  }
  window["cs2/modding"] = {};

  // ---- cs2/ui ---------------------------------------------------------------------------------
  const cx = (...xs) => xs.filter(Boolean).join(" ");
  const imgSrc = (src) => typeof src === "string" ? src.replace(/^coui:\/\/ui-mods\/SkiResortMod-img\//, "../build/SkiResortMod-img/")
    .replace(/^assetdb:\/\/global\//, "/assetdb/") : src;
  // Our own <img> tags (AssetIcon) carry assetdb://global/<id> too: serve.js streams the mirrored PNG. React does not set
  // src through Element.prototype.setAttribute, so a MutationObserver rewrites it (in a microtask, before the load error fires).
  // The hub icons (hubIcons.ts, DECISIONS 620) are bundled SVGs at coui://ui-mods/SkiResortMod-img/<name>.svg: same rewrite.
  const fixImg = (i) => { const s = i.getAttribute("src"); if (s && (s.startsWith("assetdb:") || s.startsWith("coui://ui-mods/"))) i.setAttribute("src", imgSrc(s)); };
  // hubui (2026-12-04): a mask of our own glyph (parts.tsx Glyph: the History tile, the strip's tool glyphs) carries the coui:// URL in its
  // inline style. The game resolves it; the browser does not, so the same rewrite (the History tile drew no glyph here before).
  const fixMask = (e) => { const v = e.style && e.style.maskImage; if (v && v.indexOf("coui://ui-mods/") >= 0) e.style.maskImage = v.split("coui://ui-mods/SkiResortMod-img/").join("../build/SkiResortMod-img/"); };
  new MutationObserver((ms) => {
    for (const m of ms) {
      if (m.type === "attributes") { if (m.target.tagName === "IMG") fixImg(m.target); else fixMask(m.target); continue; }
      for (const n of m.addedNodes) if (n.nodeType === 1) {
        if (n.tagName === "IMG") fixImg(n); else fixMask(n);
        n.querySelectorAll("img").forEach(fixImg);
        n.querySelectorAll("[style]").forEach(fixMask);
      }
    }
  }).observe(document.documentElement, { childList: true, subtree: true, attributes: true, attributeFilter: ["src", "style"] });
  // variant="icon" buttons draw their src like the game: a mask in the text color when tinted, else the image.
  const iconOf = (props) => props.tinted
    ? h("span", { className: "h-btn-icon", style: { maskImage: `url(${imgSrc(props.src)})`, WebkitMaskImage: `url(${imgSrc(props.src)})` } })
    : h("img", { src: imgSrc(props.src), alt: "", className: "h-btn-icon" });
  const DROP = new Set(["focusKey", "debugName", "sounds", "selectAction", "selectSound", "disableHint", "hintAction", "actionContext", "theme", "selected", "onSelect", "as", "tooltipLabel", "tinted", "draggable", "initialPosition", "transition", "transitionSounds", "allowFocusExit", "hintClassName", "showCloseHint", "unfocusedHintAction", "footerHintAsTooltip", "backActionOverride", "contentClassName", "header", "footer", "onClose", "initialExpanded", "onToggleExpanded", "disableFocus", "expandFromContent", "tooltip", "delayTime", "forceVisible", "hideOnInteraction", "direction", "alignment", "balloonUiTarget", "anchorElRef"]);
  const rest = (props) => { const o = {}; for (const k in props) if (!DROP.has(k) && k !== "children" && k !== "className") o[k] = props[k]; return o; };

  function Button(props) {
    const Tag = props.as === "div" ? "div" : "button";
    const theme = props.theme || {};
    return h(Tag, Object.assign(rest(props), {
      // the game REPLACES the button theme when theme.button is set: no stand-in padding on themed buttons (tiles, chips)
      // variant="icon" is the game's IconButton (icon-button.module.scss): no box, 24 rem, the icon in --iconColor (round 2)
      className: cx(theme.button || props.variant === "icon" ? null : "h-btn", props.variant === "icon" && "h-iconbtn", theme.button, props.selected && "h-selected", props.className),
      onClick: (e) => { if (props.onSelect) props.onSelect(); if (props.onClick) props.onClick(e); },
      title: typeof props.tooltipLabel === "string" ? props.tooltipLabel : undefined,
    }), props.src && props.variant === "icon" ? iconOf(props) : props.children);
  }
  function FloatingButton(props) {
    return h("button", Object.assign(rest(props), {
      className: cx("h-floating", props.selected && "h-selected", props.className),
      onClick: () => { if (props.onSelect) props.onSelect(); },
    }), props.src ? h("img", { src: imgSrc(props.src), alt: "", className: "h-floating-img" }) : props.children);
  }
  // Like the game's Tooltip (it attaches its listeners to its one child, with no wrapper element), this stand-in puts the listeners
  // on the child itself. The tip renders in a portal on <body>, fixed under the child, wrapping at 420 rem. An inline wrapper span would
  // shrink-wrap every row with a tooltip (ragged value columns) and collapse tipped flex bars.
  function Tooltip(props) {
    const [at, setAt] = React.useState(null);
    const tip = props.tooltip;
    const child = React.Children.only(props.children);
    const cp = child.props || {};
    // direction "up" (round 2): the balloon's bottom sits at the child's top
    const enter = (e) => { const r = e.currentTarget.getBoundingClientRect(); setAt({ left: r.left, top: props.direction === "up" ? r.top : r.bottom }); if (cp.onMouseEnter) cp.onMouseEnter(e); };
    const leave = (e) => { setAt(null); if (cp.onMouseLeave) cp.onMouseLeave(e); };
    const shown = at && tip != null && !props.disabled;
    return h(React.Fragment, null,
      React.cloneElement(child, { onMouseEnter: enter, onMouseLeave: leave }),
      shown ? ReactDOM.createPortal(h("span", {
        className: cx("h-tip", props.direction && "h-tip-" + props.direction),
        style: { position: "fixed", left: at.left + "px", top: at.top + "px", maxWidth: "420rem", whiteSpace: "normal", zIndex: 10000,
          transform: props.direction === "up" ? "translateY(-100%)" : undefined, marginTop: props.direction === "up" ? "-6rem" : undefined },
      }, tip), document.body) : null);
  }
  function Panel(props) {
    const theme = props.theme || {};
    // initialPosition {x, y}: the game puts the panel's left edge at x * (viewport width - panel width) and its top at y * (height - panel
    // height) (measured on the 2026-12-04 game shots: the hub x 0.98 / y 0.15, the trail map x 0.5 / y 0.12). Without one, the harness centers it.
    // r12 (test slot 7 FAIL 3): the game keeps the position of the panel's mount (index.js DraggablePanel: useState(initialPosition)); so does this.
    const [ip] = React.useState(props.initialPosition);
    const place = ip && Number.isFinite(ip.x) && Number.isFinite(ip.y)
      ? { left: (ip.x * 100) + "%", top: (ip.y * 100) + "%", transform: "translate(" + (-ip.x * 100) + "%, " + (-ip.y * 100) + "%)" } : null;
    return h("div", Object.assign(rest(props), { className: cx("h-panel", theme.panel, props.className) }, place ? { style: Object.assign({}, props.style, place) } : null),
      props.header != null || props.onClose ? h("div", { className: cx("h-panel-header", theme.header) },
        h("div", { className: "h-panel-title" }, props.header),
        props.onClose ? h("button", { className: "h-panel-close", onClick: props.onClose, title: "Close" }, "×") : null) : null,
      // The game's chain (live DOM, 2026-11-18): the panel content (flex 1 1 auto) holds the vanilla Scrollable (block, flex 0 0 auto,
      // height auto, max-height 100%), which holds a block content box (same) around the children. So the box under the body is only as
      // tall as the shown page, and the free height sits inside the panel content, below the Scrollable.
      h("div", { className: cx("h-panel-content", theme.content, props.contentClassName) },
        h("div", { className: "h-pscroll" }, h("div", { className: "h-pscroll-content" }, props.children))),
      props.footer != null ? h("div", { className: cx("h-panel-footer", theme.footer) }, props.footer) : null);
  }
  function PanelFoldout(props) {
    const [open, setOpen] = React.useState(props.initialExpanded !== false);
    return h("div", Object.assign(rest(props), { className: cx("h-foldout", open && "h-open", props.className) }),
      h("div", { className: "h-foldout-header", onClick: () => { const v = !open; setOpen(v); if (props.onToggleExpanded) props.onToggleExpanded(v); } },
        h("span", { className: "h-foldout-arrow" }, open ? "▾" : "▸"), props.header),
      open ? h("div", { className: "h-foldout-content" }, props.children) : null);
  }
  const simple = (tag, cls) => (props) => h(tag, Object.assign(rest(props), { className: cx(cls, props.className) }), props.children);
  // Dropdown / DropdownToggle / DropdownItem follow the game's dropdown.tsx (installed 1.6.2f1 index.js@716237, @717950,
  // @719062). They use a context with visible / toggle / hide. The children (the toggle) render in place. While open, the list
  // renders in a portal on <body> under the toggle (at least its width, AnchoredPopup minWidth: true, @713812) above a full-screen
  // barrier whose click closes it (PointerBarrier, @621027). Portals bubble React events along the React tree, as in game, so the hub's
  // mousedown guard around the Dropdown is exercised too. An item fires onChange only when it is not selected, then closes the
  // list. Not faithful: the vanilla chrome, flipping up, focus / gamepad navigation, sounds.
  const DropdownContext = React.createContext({ visible: false, toggle: () => {}, hide: () => {} });
  function Dropdown(props) {
    const [open, setOpen] = React.useState(false);
    const [at, setAt] = React.useState(null);
    const anchor = React.useRef(null);
    const set = (v) => {
      if (v && anchor.current) {
        const el = anchor.current.firstElementChild || anchor.current;
        const r = el.getBoundingClientRect();
        setAt({ left: r.left, top: r.bottom, width: r.width });
      }
      setOpen(v);
      if (props.onToggle) props.onToggle(v);
    };
    const ctx = { visible: open, toggle: () => set(!open), hide: () => set(false) };
    return h(DropdownContext.Provider, { value: ctx },
      h("span", { ref: anchor, className: "h-ddanchor" }, props.children),
      open ? ReactDOM.createPortal(h("div", { className: "h-ddbarrier", onClick: () => set(false) }), document.body) : null,
      open && at ? ReactDOM.createPortal(h("div", { className: "h-ddpopup", style: { left: at.left + "px", top: at.top + "px", minWidth: at.width + "px" },
        onClick: (e) => e.stopPropagation() }, props.content), document.body) : null);
  }
  function DropdownToggle(props) {
    const ctx = React.useContext(DropdownContext);
    return h("button", Object.assign(rest(props), { className: cx("h-ddtoggle", ctx.visible && "active", props.className), onClick: (e) => { e.stopPropagation(); ctx.toggle(); } }),
      h("div", { className: "h-ddlabel" }, props.children), h("span", { className: "h-ddindicator" }, ctx.visible ? "▴" : "▾"));
  }
  function DropdownItem(props) {
    const ctx = React.useContext(DropdownContext);
    return h("div", { className: cx("h-dditem", props.selected && "h-selected", props.className), onClick: () => {
      if (props.onChange && !props.selected) props.onChange(props.value); else if (props.onToggleSelected && props.selected) props.onToggleSelected(props.value);
      if (props.closeOnSelect !== false) ctx.hide();
    } }, props.children);
  }
  (function addDropdownCss() {
    const css = ".h-ddanchor{display:flex;flex:1 1 0;min-width:0}" +
      ".h-ddtoggle{display:flex;align-items:center;flex:1 1 0;min-width:0;background:rgba(255,255,255,0.08);color:inherit;border:1px solid rgba(255,255,255,0.18);border-radius:4rem;padding:2rem 8rem;cursor:pointer;font:inherit}" +
      ".h-ddtoggle:hover,.h-ddtoggle.active{background:var(--hoverColorNormal)}" +
      ".h-ddlabel{flex:1 1 0;min-width:0;overflow:hidden;white-space:nowrap;text-overflow:ellipsis;text-align:left}.h-ddindicator{margin-left:6rem;opacity:0.7}" +
      ".h-ddbarrier{position:fixed;left:0;top:0;right:0;bottom:0;z-index:9998}" +
      ".h-ddpopup{position:fixed;z-index:9999;background:rgba(20,26,38,0.98);border:1px solid rgba(255,255,255,0.15);border-radius:4rem;padding:4rem 0;color:var(--normalTextColor);box-shadow:0 6rem 18rem rgba(0,0,0,0.5)}" +
      ".h-ddpopup .h-dditem{display:flex;padding:6rem 12rem}.h-ddpopup .h-dditem:hover{background:var(--hoverColorNormal)}" +
      // :where() keeps these at zero specificity, so the hub's own class (e.g. .headerButton) sizes the button as in game
      ":where(.h-iconbtn){position:relative;width:24rem;height:24rem;display:flex;justify-content:center;align-items:center;background:none;border:0;padding:0;margin:0;cursor:pointer;color:var(--iconColor)}" +
      ":where(.h-iconbtn) .h-btn-icon{width:var(--iconWidth,100%);height:var(--iconHeight,100%);background-color:var(--iconColor,currentColor)}" +
      ".h-btn-icon{display:block;width:100%;height:100%;object-fit:contain;mask-size:contain;mask-position:center;mask-repeat:no-repeat;background-color:currentColor}";
    const el = document.createElement("style"); el.textContent = css; document.head.appendChild(el);
  })();
  window["cs2/ui"] = {
    Button, FloatingButton, Tooltip, Panel, PanelFoldout, DropdownItem, Dropdown, DropdownToggle,
    Icon: (props) => h("img", { src: imgSrc(props.src), className: cx("h-icon", props.className), alt: "" }),
    MenuButton: Button, PanelSection: simple("div", "h-section"), PanelSectionRow: simple("div", "h-row"),
    Scrollable: simple("div", "h-scrollable"), Portal: (props) => props.children,
    FormattedText: simple("span", ""), FormattedParagraphs: simple("div", ""), MarkdownRenderer: simple("div", ""), MarkupRenderer: simple("div", ""),
    ConfirmationDialog: simple("div", "h-panel"), DialogContext: React.createContext(null), DialogRenderer: () => null, DialogStack: simple("div", ""),
  };

  // ---- harness API ----------------------------------------------------------------------------
  window.SkiHarness = { bindings, set, get, log, onLog: (f) => { logListeners.add(f); return () => logListeners.delete(f); }, dict, sameEntity };
})();
