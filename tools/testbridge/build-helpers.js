// Generic build helpers for player-like city building through the bridge `tool` op + real clicks (citybuilder round).
// __place(prefab, x, z, {yaw, tries, step, turn}): one object. __net(prefab, [[x, z, height?], ...], mode): a net, one click per point.
// __line(type, stops, {vehicles}): a transit line with its stops. __zone(prefab, a, b): zones a rectangle. __tiles(points, buy): map tiles, price first.
// They frame the camera from above first, read the game's verdict before every click and click only when it allows the object. They return
// {ok, ...} with the game's own words in `refused` when it does not. They refuse while `pointer hold` is on (__heldRefusal). Refuse,
// not release: a release would drop the held pixel and its deadline that the test chose, and the clicks are real input that needs the
// window focus the hold stands in for.
window.__heldRefusal = async (what) => {
  const p = JSON.parse(await __cmd({ op: "pointer" }));
  return p.held ? what + " refused: pointer hold is on (the net and place clicks are real input and the hold fakes only the cursor); run {op:\"pointer\",hold:false} first, focus the game (focus-game.ps1), then build" : null;
};
// Looks down on the points so that each sits in the middle of the screen, clear of the toolbar, the panels and the edge-scroll band.
// From above the preview also sits where the cursor is: the raycast of a tall object lands beside it at a low tilt (ObjectToolSystem.cs:3190).
// Returns null, or what went wrong.
window.__frame = async (pts, zoom) => {
  const xs = pts.map(p => p[0]), zs = pts.map(p => p[1]);
  const wx = (Math.min(...xs) + Math.max(...xs)) / 2, wz = (Math.min(...zs) + Math.max(...zs)) / 2;
  let far = zoom || Math.max(300, 1.6 * Math.hypot(Math.max(...xs) - Math.min(...xs), Math.max(...zs) - Math.min(...zs))), out = null;
  for (let i = 0; i < 8 && far <= 10000; i++, far *= 1.4) {
    const r = JSON.parse(await __st({ op: "seq", steps: [{ op: "camera", wx, wz, zoom: far, tilt: 88, yaw: 0 }, { op: "settle" }] }));
    if (r.error) return "camera: " + r.error;
    out = null;
    for (const [x, z] of pts) {
      const p = JSON.parse(await __cmd({ op: "project", wx: x, wz: z }));
      if (!p.inFront || p.client[0] < innerWidth * 0.33 || p.client[0] > innerWidth * 0.75 || p.client[1] < innerHeight * 0.12 || p.client[1] > innerHeight * 0.66) out = [x, z];
    }
    if (!out) return null;
  }
  return "point " + out + " does not fit in the middle of the screen: split the job into shorter parts";
};
// The verdict of the active tool at a point: {ok, hit, words}. `canApply` (hover op) is the game's own test and knows no language. A bridge
// without it leaves the tooltip: the game shows the hint "Place" only while a click counts (InputHintsTooltipSystem.cs:75-85).
// Esc, only while a tool is up: with no tool the key opens the pause menu, and everything after it clicks into that menu.
window.__esc = async (times = 1) => {
  for (let i = 0; i < times; i++) {
    const r = JSON.parse(await __st({ op: "seq", steps: [{ op: "hover" }] }));
    if (r.error || !r.results[0].hover.prefab) return;
    await __st({ op: "seq", steps: [{ op: "key", keys: "esc", after: 10 }] });
  }
};
// Closes the pause menu. While it is open no frame op (seq, __clk) answers, so the button gets its click from the page itself.
window.__resume = async () => {
  const find = () => [...document.querySelectorAll("button")].find(b => /^resume game$/i.test(b.textContent.trim()));
  const b = find(); if (!b) return "no pause menu";
  for (const type of ["mousedown", "mouseup", "click"]) b.dispatchEvent(new MouseEvent(type, { bubbles: true, cancelable: true, button: 0 }));
  await new Promise(r => setTimeout(r, 1500));
  return find() ? "still open" : "closed";
};
window.__verdict = async (x, z, frames = 25) => {
  const look = async () => JSON.parse(await __st({ op: "seq", steps: [{ op: "move", wx: x, wz: z, frames: 3 }, { op: "wait", frames }, { op: "hover" }] }));
  let r = await look();
  // The game keeps mouseOverUI until the mouse moves, so after a camera jump it can be left over from before: move away and look again
  for (let k = 1; k <= 3 && !r.error && r.results[0].hover.mouseOverUI; k++) {
    await __st({ op: "seq", steps: [{ op: "move", x: innerWidth * (0.4 + 0.05 * k), y: innerHeight * 0.4, frames: 4 }, { op: "wait", frames: 15 * k }] });
    r = await look();
  }
  if (r.error) return { ok: false, words: [r.error], stop: true };
  const h = r.results[0].hover;
  if (h.mouseOverUI) return { ok: false, words: ["the UI is under the cursor"], stop: true };
  if (!h.prefab) return { ok: false, words: ["no tool is active"], stop: true };
  const words = __tips().split(" | ").map(t => t.split("@")[0]).slice(-8);
  return { ok: !!h.hit && (h.canApply === undefined ? words.includes("Place") : h.canApply), hit: h.hit, words, prefab: h.prefab };
};
window.__ofPrefab = async (prefab, comp) => JSON.parse(await __cmd({ op: "dump", all: [comp], none: ["Game.Common.Deleted", "Game.Tools.Temp"], show: [comp], prefab, limit: 20000 }));
// tries: how many spots, the wanted one first, then rings around it with `step` meters between them (default 1 try, 8 m).
// yaw: degrees; the tool keeps the last rotation, so without yaw the object comes as the last one stood. turn: true tries four rotations
// at each spot. A spot by a road can still turn or move the object: `x`, `z` and `yaw` of the reply are what stands there. `warned`: what the
// tooltip said beside the hints; the game takes a click in spite of a warning ("Not on shoreline", "Wind speed too low").
window.__place = async (prefab, x, z, { yaw = null, tries = 1, step = 8, turn = false, start = null, strict = false } = {}) => {
  let locked = null;
  const refused = await __heldRefusal("__place"); if (refused) return { ok: false, prefab, refused };
  const spots = [[x, z]];
  for (let ring = 1; spots.length < tries; ring++) for (let i = 0; i < 8 * ring && spots.length < tries; i++) {
    const a = i / (8 * ring) * 2 * Math.PI; spots.push([Math.round((x + Math.sin(a) * ring * step) * 10) / 10, Math.round((z + Math.cos(a) * ring * step) * 10) / 10]);
  }
  const yawOf = (t) => { const q = t.m_Rotation.value; return (2 * Math.atan2(q.y, q.w) * 180 / Math.PI + 360) % 360; };
  const said = [];
  const say = (w) => { const s = w.filter(t => t && t !== "Place").join("; "); if (s && !said.includes(s)) said.push(s); };
  const before = await __ofPrefab(prefab, "Game.Objects.Transform"); if (!before.ok) return { ok: false, prefab, refused: before.error };
  const camera = await __frame(spots); if (camera) return { ok: false, prefab, refused: camera };
  // start: a mod's own button instead of the bridge's tool op, a function that arms the tool for this prefab
  if (start) { await start(); await __sleep(600); }
  else { const t = JSON.parse(await __cmd({ op: "tool", prefab })); if (!t.ok) return { ok: false, prefab, refused: t.error }; if (t.locked) locked = "still locked in the toolbar"; }
  // Right drag: 250 pixels are half a turn (ObjectToolSystem.cs:3554)
  const rotate = async (px, at) => {
    const h = JSON.parse(await __cmd({ op: "hover" }));
    const r = JSON.parse(await __st({ op: "seq", steps: [{ op: "down", button: "right" }, { op: "move", x: h.cursor[0] + px, y: h.cursor[1], frames: 8 }, { op: "up", button: "right" }] }));
    return r.error ? { ok: false, words: [r.error], stop: true } : __verdict(at[0], at[1]);
  };
  let tried = 0, clicked = false, warned = null;
  try {
    search: for (const at of spots) {
      let v = await __verdict(at[0], at[1]);
      if (yaw !== null && !v.stop) {
        const d = JSON.parse(await __cmd({ op: "dump", all: ["Game.Objects.Transform", "Game.Tools.Temp"], show: ["Game.Objects.Transform"], prefab, limit: 1 }));
        const turnBy = d.rows && d.rows[0] ? ((yaw - yawOf(d.rows[0].Transform)) % 360 + 540) % 360 - 180 : 0;
        if (Math.abs(turnBy) > 0.7) v = await rotate(Math.round(turnBy / 0.72), at);
      }
      for (let k = 0; ; k++) {
        tried++;
        if (v.ok && strict && v.words.some(w => /not on shoreline/i.test(w))) v = { ok: false, words: v.words };   // the game only warns and takes the money
        if (v.ok) {
          const c = JSON.parse(await __st({ op: "seq", steps: [{ op: "click", after: 20 }] }));
          if (!c.error) { clicked = true; warned = v.words.concat(locked || []).filter(w => /[a-z]{3}/.test(w) && !/^(Place|Rotate|Shift|Precise Rotation|Snapping|Overlays|Anarchy|\+|¢)/.test(w)); break search; }
          v = { ok: false, words: [c.error], stop: true };
        }
        say(v.words);
        if (v.stop) break search;
        if (!turn || yaw !== null || k === 3) break;
        v = await rotate(125, at);
      }
    }
  } finally {
    await __esc(); await __cmd({ op: "tool" });
  }
  if (!clicked) return { ok: false, prefab, tried, refused: said.join(" / ") || "the game gave no reason" };
  const old = new Set(before.rows.map(r => r.entity)), made = (await __ofPrefab(prefab, "Game.Objects.Transform")).rows.filter(r => !old.has(r.entity));
  if (!made.length) return { ok: false, prefab, tried, refused: "clicked, but no new " + prefab + " stands in the city" };
  const p = made[0].Transform.m_Position;
  return { ok: true, prefab, entity: made[0].entity, x: Math.round(p.x * 10) / 10, z: Math.round(p.z * 10) / 10, yaw: Math.round(yawOf(made[0].Transform)), tried, warned };
};
// Sets the height of the net tool above the ground with the panel's own steps. Returns the height it reached.
window.__netHeight = async (height) => {
  let now = await __dbinding("tool", "elevation");
  for (let i = 0; i < 40 && now !== undefined && Math.abs(height - now) > 0.6; i++) {
    const was = now;
    engine.trigger(height > now ? "tool.elevationUp" : "tool.elevationDown"); await __sleep(60);
    now = await __dbinding("tool", "elevation");
    if (now === was || Math.abs(height - now) >= Math.abs(height - was)) break;   // the net's limit, or a step too coarse to get closer
  }
  return now;
};
// A point is [x, z] or [x, z, height above the ground]. `built` counts the new pieces of that prefab (a net that meets a road splits it, so more
// than points - 1 is normal). The game takes the pieces up to a refused point: `stoppedAt` is its index.
window.__net = async (prefab, pts, mode = "Straight") => {
  const refused = await __heldRefusal("__net"); if (refused) return { ok: false, prefab, refused };
  const before = await __ofPrefab(prefab, "Game.Net.Edge"); if (!before.ok) return { ok: false, prefab, refused: before.error };
  const camera = await __frame(pts); if (camera) return { ok: false, prefab, refused: camera };
  const t = JSON.parse(await __cmd({ op: "tool", prefab, mode })); if (!t.ok) return { ok: false, prefab, refused: t.error };
  await __sleep(500);   // for a moment the panel still shows the last tool's height (-10 after a pipe), then the game sets the new one's
  let stop = null; const heights = [], high = pts.some(p => p[2] !== undefined);
  try {
    for (let i = 0; i < pts.length && !stop; i++) {
      const at = await __netHeight(pts[i][2] || 0); if (high) heights.push(at);   // the tool keeps the last height, so a road after a tunnel needs it too
      const v = await __verdict(pts[i][0], pts[i][1], 12);
      // The tooltip's word is another one for a net, so an older bridge gets the click and the count below tells
      const ok = v.ok || (!v.stop && v.hit && JSON.parse(await __cmd({ op: "hover" })).canApply === undefined);
      const c = ok ? JSON.parse(await __st({ op: "seq", steps: [{ op: "click", after: 14 }] })) : null;
      if (!ok || c.error) stop = { stoppedAt: i, refused: ok ? c.error : v.words.join("; ") };
    }
  } finally {
    await __esc(2); await __cmd({ op: "tool" });
  }
  const old = new Set(before.rows.map(r => r.entity)), made = (await __ofPrefab(prefab, "Game.Net.Edge")).rows.filter(r => !old.has(r.entity)), built = made.length;
  // A road that should lie on the ground and does not gets no zones: say so
  const raised = [];
  if (!high) for (const r of made.slice(0, 40)) { const e = (JSON.parse(await __cmd({ op: "entity", id: r.entity })).components || {})["Game.Net.Elevation"]; if (e && Math.max(Math.abs(e.m_Elevation.x), Math.abs(e.m_Elevation.y)) > 1) raised.push(r.entity + " " + Math.round(e.m_Elevation.x) + " m"); }
  // Below ground the game builds another prefab, so a tunnel counts 0 here
  if (!stop && !built && !pts.some(p => p[2] < 0)) stop = { refused: "clicked every point, but no new " + prefab + " stands in the city" };
  return Object.assign({ ok: !stop, prefab, built }, high ? { heights } : {}, raised.length ? { offTheGround: raised } : {}, stop);
};
// Replaces a standing street by another of the same width, with the game's Replace mode: a real drag from a to b along it, both inside the street. The
// drag gives a one-way street its direction, so clicks alone leave it to chance. Houses stay. Check the lanes and `city` (Pathfind Failed) after it.
window.__replace = async (prefab, a, b) => {
  const refused = await __heldRefusal("__replace"); if (refused) return { ok: false, prefab, refused };
  const camera = await __frame([a, b]); if (camera) return { ok: false, prefab, refused: camera };
  const t = JSON.parse(await __cmd({ op: "tool", prefab, mode: "Replace" })); if (!t.ok) return { ok: false, prefab, refused: t.error };
  await __sleep(400);
  const steps = [{ op: "move", wx: a[0], wz: a[1], frames: 4 }, { op: "wait", frames: 14 }, { op: "down" }, { op: "wait", frames: 6 }];
  const n = Math.max(2, Math.ceil(Math.hypot(b[0] - a[0], b[1] - a[1]) / 60));
  for (let i = 1; i <= n; i++) steps.push({ op: "move", wx: a[0] + (b[0] - a[0]) * i / n, wz: a[1] + (b[1] - a[1]) * i / n, frames: 8 });
  steps.push({ op: "wait", frames: 20 }, { op: "up" }, { op: "wait", frames: 20 });
  const r = JSON.parse(await __st({ op: "seq", steps }));
  await __esc(); await __cmd({ op: "tool" });
  return Object.assign({ ok: !r.error, prefab }, r.error ? { refused: r.error } : {});
};
// Takes the traffic lights off crossings (on: true puts them there) with the game's Traffic Lights upgrade: left click adds, right click removes. The game
// adds lights by itself where a medium or large road meets another. nodes: [x, z] of each crossing. Reply: per point what stands there after it.
window.__lights = async (nodes, on = false) => {
  const refused = await __heldRefusal("__lights"); if (refused) return { ok: false, refused };
  const near = async (p) => (JSON.parse(await __cmd({ op: "dump", all: ["Game.Net.TrafficLights", "Game.Net.Node"], none: ["Game.Common.Deleted", "Game.Tools.Temp"], show: ["Game.Net.Node"], limit: 2000 })).rows || [])
    .some(r => Math.hypot(r.Node.m_Position.x - p[0], r.Node.m_Position.z - p[1]) < 14);
  const rows = [];
  try {
    for (const p of nodes) {
      if (await near(p) === on) { rows.push({ at: p, lights: on, changed: false }); continue; }
      const camera = await __frame([p], 120); if (camera) { rows.push({ at: p, refused: camera }); continue; }
      const t = JSON.parse(await __cmd({ op: "tool", prefab: "Traffic Lights" })); if (!t.ok) return { ok: false, refused: t.error, rows };
      await __st({ op: "seq", steps: [{ op: "move", wx: p[0], wz: p[1], frames: 4 }, { op: "wait", frames: 20 }, { op: "click", button: on ? "left" : "right", after: 30 }] });
      const now = await near(p); rows.push({ at: p, lights: now, changed: now === on });
    }
  } finally { await __esc(); await __cmd({ op: "tool" }); }
  return { ok: rows.every(r => r.lights === on), rows };
};
// Zones the free cells of a rectangle, corner to corner, with the vanilla zone tool's marquee and a real drag. The rectangle follows the street under
// the first corner, and it replaces an older zone. Cells under a building refuse the call, since another zone condemns the building: over: true zones anyway. a, b: [x, z], both on cells beside a street. `cells` = the cells that changed to this zone.
window.__zone = async (prefab, a, b, { over = false } = {}) => {
  const refused = await __heldRefusal("__zone"); if (refused) return { ok: false, prefab, refused };
  if (!over) {
    const d = JSON.parse(await __cmd({ op: "dump", all: ["Game.Zones.Cell", "Game.Zones.Block"], none: ["Game.Common.Deleted", "Game.Tools.Temp"], show: ["Game.Zones.Cell", "Game.Zones.Block"], limit: 20000 }));
    const x0 = Math.min(a[0], b[0]) - 4, x1 = Math.max(a[0], b[0]) + 4, z0 = Math.min(a[1], b[1]) - 4, z1 = Math.max(a[1], b[1]) + 4;
    let built = 0;
    for (const r of d.rows || []) {   // ZoneUtils.GetCellPosition; Right(d) = (d.y, -d.x)
      const k = r.Block, w = k.m_Size.x, h = k.m_Size.y;
      r.Cell.elements.forEach((e, i) => {
        if (!e.m_Zone.m_Index || !/Occupied/.test(e.m_State)) return;
        const u = (w - 2 * (i % w) - 1) * 4, v = (h - 2 * Math.floor(i / w) - 1) * 4;
        const x = k.m_Position.x + k.m_Direction.x * v + k.m_Direction.y * u, z = k.m_Position.z + k.m_Direction.y * v - k.m_Direction.x * u;
        if (x > x0 && x < x1 && z > z0 && z < z1) built++;
      });
    }
    if (built) return { ok: false, prefab, cells: 0, refused: built + " cells there stand under buildings, and another zone would condemn them; over: true zones anyway" };
  }
  const count = async () => {
    const d = JSON.parse(await __cmd({ op: "dump", all: ["Game.Zones.Cell"], none: ["Game.Common.Deleted", "Game.Tools.Temp"], show: ["Game.Zones.Cell"], limit: 20000 })), n = {};
    for (const r of d.rows || []) for (const c of r.Cell.elements) if (c.m_Zone.m_Index && /Visible/.test(c.m_State)) n[c.m_Zone.m_Index] = (n[c.m_Zone.m_Index] || 0) + 1;
    return n;
  };
  const before = await count(), camera = await __frame([a, b]); if (camera) return { ok: false, prefab, refused: camera };
  const t = JSON.parse(await __cmd({ op: "tool", prefab })); if (!t.ok) return { ok: false, prefab, refused: t.error };
  engine.trigger("tool.selectToolMode", 1); await __sleep(150);
  const r = JSON.parse(await __st({ op: "seq", steps: [{ op: "move", wx: a[0], wz: a[1], frames: 4 }, { op: "wait", frames: 12 }, { op: "down" }, { op: "wait", frames: 4 },
    { op: "move", wx: (a[0] + b[0]) / 2, wz: (a[1] + b[1]) / 2, frames: 8 }, { op: "move", wx: b[0], wz: b[1], frames: 8 }, { op: "wait", frames: 12 }, { op: "up" }, { op: "wait", frames: 20 }] }));
  await __esc(); await __cmd({ op: "tool" });
  const after = await count(), cells = Math.max(0, ...Object.keys(after).map(k => after[k] - (before[k] || 0)));
  return Object.assign({ ok: !r.error && cells > 0, prefab, cells }, r.error ? { refused: r.error } : cells ? {} : { refused: "no cell took the zone: wrong corners, or the zone is locked" });
};
// Map tiles as a player buys them: opens the map tile view, clicks each point's tile and reads the price. buy: true pays. points: [x, z] inside each tile.
window.__tiles = async (points, buy = false) => {
  const g = (n) => __dbinding("mapTiles", n);
  engine.trigger("mapTiles.setMapTileViewActive", true); await __sleep(1500);
  try {
    const free = await g("expansionPermits"), camera = await __frame(points); if (camera) return { ok: false, refused: camera };
    for (const [x, z] of points) {
      let r;
      for (let k = 0; k < 4; k++) {   // after a camera jump the game still thinks a panel is under the cursor, until the mouse moves
        await __st({ op: "seq", steps: [{ op: "move", x: innerWidth * (0.4 + 0.05 * k), y: innerHeight * 0.4, frames: 4 }, { op: "wait", frames: 15 }] });
        r = JSON.parse(await __st({ op: "seq", steps: [{ op: "move", wx: x, wz: z, frames: 5 }, { op: "wait", frames: 15 }, { op: "click", after: 20 }] }));
        if (!r.error) break;
      }
      if (r.error) return { ok: false, refused: r.error };
    }
    await __sleep(600);
    const o = { ok: true, permits: free, selected: await g("expansionPermitCost"), price: await g("purchasePrice"), upkeepPerMonth: await g("purchaseUpkeep"), flags: await g("purchaseFlags"), bought: false };
    if (o.selected !== points.length) return Object.assign(o, { ok: false, refused: "the game took " + o.selected + " of " + points.length + " tiles: a click on a tile already chosen takes it back" });
    if (buy) { if (o.flags) return Object.assign(o, { ok: false, refused: "purchaseFlags " + o.flags }); engine.trigger("mapTiles.purchaseMapTiles"); await __sleep(800); o.bought = (await g("expansionPermits")) < free; o.ok = o.bought; }
    return o;
  } finally { engine.trigger("mapTiles.setMapTileViewActive", false); await __sleep(500); }
};
// A whole transit line through the game's route tool: finds or places the stops, clicks them in order, closes the round at the first one, sets the
// vehicles and reads the line back. stops: [x, z], a stop's or building's id, or a prefab name. A stop of the type within `reach` meters is used
// again (0 = always a new one). Every click waits for the tool's own paths, because it ignores a click before they are ready. On a refusal no
// line exists; `placed` lists the new stops that stay.
window.__line = async (type, stops, { vehicles = null, reach = 40, prefab, stop, tries = 25 } = {}) => {
  const refused = await __heldRefusal("__line"); if (refused) return { ok: false, type, refused };
  const op = async (o) => JSON.parse(await __cmd(o));
  const planOf = () => op({ op: "line", action: "plan", type, stops, reach, prefab, stop });
  const plan = await planOf(); if (!plan.ok) return { ok: false, type, refused: plan.error };
  const placed = [], at = [];
  const fail = (words, i) => Object.assign({ ok: false, type, refused: words, placed }, i === undefined ? {} : { stoppedAt: i });
  for (const [i, s] of plan.stops.entries()) {
    if (s.entity) { at.push(s); continue; }
    if (!plan.stopPrefab) return fail("no " + type + " stop within " + reach + " m of " + s.wanted + ", and the game has none that stands alone", i);
    const r = await __place(plan.stopPrefab, s.x, s.z, { tries, step: 4 });
    if (!r.ok) return fail("stop at " + s.wanted + ": " + r.refused, i);
    placed.push(r.entity); at.push({ entity: r.entity, x: r.x, z: r.z, wanted: s.wanted });
  }
  const tool = await op({ op: "tool", prefab: plan.linePrefab }); if (!tool.ok) return fail(tool.error);
  // The cursor on the stop itself: a pole is thin, so a few spots around it. Then the paths, and the game's verdict.
  // A platform below the ground: the entrance hides it from above, so the underground view and a camera that looks down along the track.
  const deep = async (s) => {
    if (s.deep === undefined) {
      const c = ((await op({ op: "dump", all: ["Game.Routes.TransportStop", "Game.Objects.Transform"], none: ["Game.Common.Deleted", "Game.Tools.Temp"], show: ["Game.Objects.Transform"], limit: 5000 })).rows || []).find(r => r.entity === s.entity);
      const ground = (await op({ op: "heights", x0: s.x, z0: s.z, x1: s.x + 1, z1: s.z, step: 1 })).min, t = c && c.Transform;
      s.deep = t && ground - t.m_Position.y > 6 ? { y: t.m_Position.y, down: ground - t.m_Position.y, yaw: 2 * Math.atan2(t.m_Rotation.value.y, t.m_Rotation.value.w) * 180 / Math.PI } : null;
    }
    return s.deep;
  };
  const aimDeep = async (s, d) => {
    let seen = "nothing", t = null;
    engine.trigger("tool.setUndergroundMode", true); await __sleep(200);
    for (const turn of [90, 270, 60, 120, 0, 180]) {
      const yaw = (d.yaw + turn + 720) % 360, a = yaw * Math.PI / 180, back = d.down / Math.tan(40 * Math.PI / 180);
      const r = JSON.parse(await __st({ op: "seq", steps: [{ op: "camera", wx: s.x - Math.sin(a) * back, wz: s.z - Math.cos(a) * back, zoom: 160, tilt: 40, yaw }, { op: "settle" }] })); if (r.error) return "camera: " + r.error;
      const p = await op({ op: "project", wx: s.x, wz: s.z, wy: d.y + 0.3 }); if (!p.inFront) continue;
      await __st({ op: "seq", steps: [{ op: "move", x: p.client[0], y: p.client[1], frames: 3 }, { op: "wait", frames: 15 }] });
      t = await op({ op: "line", action: "tool" }); if (!t.ok) return t.error;
      if (!t.last || t.last.stop !== s.entity) { seen = t.last && t.last.stop || "nothing"; continue; }
      for (let k = 0; k < 60 && !(t.pathReady && t.canApply); k++) { await __sleep(250); t = await op({ op: "line", action: "tool" }); }
      if (t.pathReady && t.canApply) return null;
      return (t.pathReady ? __tips().split(" | ").map(w => w.split("@")[0]).slice(-6).join("; ") : "the tool's path search did not end") || "the game gave no reason";
    }
    return "the tool finds " + seen + " instead of the stop " + s.entity + " below " + s.x + "," + s.z;
  };
  const aim = async (s) => {
    const below = await deep(s); if (below) return aimDeep(s, below);
    const camera = await __frame([[s.x, s.z]], 160); if (camera) return camera;
    let words = [], t = null;
    for (const [dx, dz] of [[0, 0], [0.7, 0], [-0.7, 0], [0, 0.7], [0, -0.7], [1.5, 0], [-1.5, 0], [0, 1.5], [0, -1.5], [2.5, 2.5], [-2.5, -2.5], [2.5, -2.5], [-2.5, 2.5]]) {
      const v = await __verdict(s.x + dx, s.z + dz, 8); words = v.words; if (v.stop) return words.join("; ");
      t = await op({ op: "line", action: "tool" }); if (!t.ok) return t.error;
      if (!t.last || t.last.stop !== s.entity) continue;
      for (let k = 0; k < 60 && !(t.pathReady && t.canApply); k++) { await __sleep(250); t = await op({ op: "line", action: "tool" }); }
      if (t.pathReady && t.canApply) return null;
      return (t.pathReady ? __tips().split(" | ").map(w => w.split("@")[0]).slice(-6).join("; ") : "the tool's path search did not end") || "the game gave no reason";
    }
    return "the tool finds no stop " + s.entity + " under the cursor at " + s.x + "," + s.z;
  };
  let made = null;
  try {
    for (let i = 0; i <= at.length; i++) {
      const s = at[i % at.length], last = i === at.length, name = last ? "back to the first stop" : "stop " + (s.wanted || s.entity);
      let done = false, words = "";
      for (let k = 0; k < 3 && !done; k++) {
        const no = await aim(s); if (no) return fail(name + ": " + no, i % at.length);
        if (last && (await op({ op: "line", action: "tool" })).tooltip !== "CompleteRoute") { words = "the tool does not offer to close the line"; continue; }
        const c = JSON.parse(await __st({ op: "seq", steps: [{ op: "click", after: 20 }] })); if (c.error) return fail(name + ": " + c.error, i % at.length);
        const t = await op({ op: "line", action: "tool" });
        if (last) { const now = await planOf(); made = now.ok ? now.lines.find(e => !plan.lines.includes(e)) : null; done = !!made; }
        else done = t.state === "Create" && t.points === i + 2;
        words = "the tool did not take the click (" + t.state + ", " + t.points + " points)";
        if (!done && (last ? t.state !== "Create" : t.points !== Math.max(1, i + 1) || !/^(Default|Create)$/.test(t.state))) break;   // something else happened: a second click could change another line
      }
      if (!done) return fail(name + ": " + words, i % at.length);
    }
  } finally { await __cmd({ op: "tool" }); }
  const warnings = [];
  if (vehicles !== null) {
    let r;
    for (let k = 0; k < 20; k++) { r = await op({ op: "transit", action: "set", line: made, vehicles }); if (r.ok || !/travel time/.test(r.error)) break; await __sleep(500); }
    if (r.ok) warnings.push(...r.warnings); else warnings.push("vehicles not set: " + r.error);
  }
  const read = await op({ op: "transit", line: made }), row = read.ok ? read.lines[0] : null;
  if (!row) warnings.push("the line is there, but transit does not read it: " + read.error);
  else if (row.stopCount !== at.length) warnings.push("the line has " + row.stopCount + " stops, " + at.length + " were asked");
  return { ok: true, type, line: row ? row.line : made, entity: made, stops: at.map(s => ({ entity: s.entity, x: s.x, z: s.z, wanted: s.wanted, new: placed.includes(s.entity) })), placed, target: row && row.target, max: row && row.max, warnings, text: row ? read.text[0] : "" };
};
window.__count = async (comp, match) => { const r = JSON.parse(await __cmd({ op: "dump", all: [comp], limit: 500 })); return (r.rows || []).filter(x => !match || new RegExp(match).test(x.prefab)).map(x => x.prefab + "@" + (x.entity || x.id || "")).join(", ") + " (" + r.count + ")"; };
// Bulldoze the object at (x, z) with the vanilla bulldozer (B), confirming the tooltip's "Yes" when it asks. A point off the screen is framed
// first. Result: "confirmed" or "no confirm", then what stood at the point before and after the click
// (the doze op's dry read): the same text twice = missed.
window.__doze = async (x, z) => {
  await __cmd({ op: "tool" });   // the button and the b key switch: with the bulldozer already in hand they would put it away
  const im = [...document.querySelectorAll("img")].find(i => /Bulldozer\.svg/.test(i.getAttribute("src") || "") && i.getBoundingClientRect().width > 0), b = im && im.getBoundingClientRect();
  const pick = b ? [{ op: "move", x: Math.round(b.x + b.width / 2), y: Math.round(b.y + b.height / 2) }, { op: "click", after: 20, allowUI: true }] : [{ op: "key", keys: "b", after: 10 }];   // the b key fails in some loads
  const there = async () => { const r = JSON.parse(await __cmd({ op: "doze", at: x + "," + z, all: true, dry: true })); return r.error || (r.there || []).map(q => q.text).join("; ") || "nothing (no lines or cables here)"; };
  const act = async first => JSON.parse(await __st({ op: "seq", steps: [...first, { op: "move", wx: x, wz: z, frames: 3 }, { op: "wait", frames: 15 }, { op: "click", after: 30 }] }));
  const before = await there();
  let hit = await act(pick);
  if (/off screen/.test(hit.error || "")) { await __frame([[x, z]]); hit = await act([]); }
  if (hit.error) { await __cmd({ op: "tool" }); return "not clicked: " + hit.error; }
  await new Promise(r => setTimeout(r, 400));
  const y = [...document.querySelectorAll("button")].filter(e => /^Yes$/i.test((e.textContent || "").trim()) && e.getBoundingClientRect().width > 0);
  let res = "no confirm";
  if (y.length) { const r = y[0].getBoundingClientRect(); await __clk(Math.round(r.x + r.width / 2), Math.round(r.y + r.height / 2)); res = "confirmed"; }
  await new Promise(r => setTimeout(r, 400));
  await __esc(); await __cmd({ op: "tool" });
  return res + ": " + before + " -> " + await there();
};
// Hub lift station tile opener for __placeYaw: Lifts tab, the lift type chip, then the tile (Base station / Top station).
window.__stTile = (type, tile) => async () => { const lt = __tile("Lifts", 1000); if (lt) { await __clk(lt[0], lt[1]); await new Promise(r => setTimeout(r, 300)); } const ty = __tile(type); if (ty) { await __clk(ty[0], ty[1]); await new Promise(r => setTimeout(r, 300)); } const t = __tile(tile); if (t) { await __clk(t[0], t[1]); await new Promise(r => setTimeout(r, 500)); } };
window.__bearing = (a, b) => Math.atan2(b[0] - a[0], b[1] - a[1]) * 180 / Math.PI;
// Hub Buildings tab: open it only if the chip row is not showing, pick the chip (Lodges / Services), then place the tile at (x, z).
window.__hubB = async (chip, tile, x, z) => {
  if (!__tile(chip)) { const b = __tile("Buildings", 1000); if (b) { await __clk(b[0], b[1]); await new Promise(r => setTimeout(r, 500)); } }
  const c = __tile(chip); if (!c) return "nf chip " + chip; await __clk(c[0], c[1]); await new Promise(r => setTimeout(r, 400));
  const t = __tile(tile); if (!t) return "nf tile " + tile + " :: " + __all(2800, 1540).slice(0, 300); await __clk(t[0], t[1]); await new Promise(r => setTimeout(r, 400));
  const r = JSON.parse(await __st({ op: "seq", steps: [{ op: "move", wx: x, wz: z, frames: 3 }, { op: "wait", frames: 20 }, { op: "hover" }] }));
  const h = (r.results[0] || {}).hover || {}; const tip = __tips().split(" | ").filter(s => !/Anarchy|Snapping|Megalopolis|Topography/.test(s)).slice(-6).join(" | ");
  if (h.mouseOverUI) return tile + " UI at target";
  const r2 = JSON.parse(await __st({ op: "seq", steps: [{ op: "click", after: 20 }, { op: "key", keys: "esc", after: 10 }] }));
  return tile + " " + h.prefab + " " + (r2.error || "ok") + " :: " + tip;
};
// Cat track (hub Runs tab, "Cat track" tile): a fresh tool, click the points, read the tool's verdict. enter=true builds it on release.
// A cat track: a stroke like a trail, in the Cat track mode of the Trail tool.
window.__track = (pts, enter = false) => __trail(pts, { create: enter, track: true });

// Money. __budget("Police & Administration", 75): a service's budget in percent, by the name in the economy panel. No arguments: every service with
// its money a month. __tax("Residential", 12): a tax rate in percent (Residential, Commercial, Industrial, Office).
window.__budget = async (name, percent) => {
  const services = await new Promise((done, fail) => {
    const h = engine.on("serviceBudget.services.update", v => { h.clear(); engine.trigger("serviceBudget.services.unsubscribe"); done(v); });
    engine.trigger("serviceBudget.services.subscribe");
    setTimeout(() => fail(new Error("the game sent no services")), 5000);
  });
  if (!name) return services.filter(s => !s.locked).map(s => s.name + " " + s.budget).join(", ");
  const one = services.find(s => s.name === name);
  if (!one) throw new Error("no service '" + name + "': " + services.map(s => s.name).join(", "));
  if (one.locked) return { ok: false, refused: name + " is still locked" };
  engine.trigger("serviceBudget.setServiceBudget", one.entity, percent);
  return { ok: true, name, percent, before: one.budget };
};
window.__tax = (area, rate) => {
  const i = ["Residential", "Commercial", "Industrial", "Office"].indexOf(area);
  if (i < 0) throw new Error("no tax area '" + area + "'");
  engine.trigger("taxation.setAreaTaxRate", i + 1, rate);
  return { ok: true, area, rate };
};

// Draws a trail with our trail tool: one drag along the points, top first. item: runGroomed, runNatural, ... It is built when the button comes
// up. create: false turns Build on release off first, so the stroke waits for Create.
window.__trail = async (pts, { item = "runGroomed", create = true, track = false } = {}) => {
  const count = async () => JSON.parse(await __cmd({ op: "dump", all: ["SkiResortMod.Systems.SkiTrail"], none: ["Game.Common.Deleted", "Game.Tools.Temp"], limit: 500 })).count;
  const was = await count();
  await __cmd({ op: "tool" }); engine.trigger("skiResort.setHubOpen", true); await __sleep(400);   // the hub button of an open tool closes it
  engine.trigger("skiResort.launch", item); await __sleep(900);
  engine.trigger("skiResort.setDrawRun", "ground", track === "dig" ? 2 : track ? 1 : 0); await __sleep(400);   // the hub keeps the last mode
  engine.trigger("skiResort.setDrawRun", "direct", create ? 1 : 0); await __sleep(200);
  const camera = await __frame(pts); if (camera) return { ok: false, refused: camera };
  const steps = [{ op: "move", wx: pts[0][0], wz: pts[0][1], frames: 4 }, { op: "wait", frames: 20 }, { op: "down" }, { op: "wait", frames: 4 }];
  for (const p of pts.slice(1)) steps.push({ op: "move", wx: p[0], wz: p[1], frames: 12 });
  steps.push({ op: "wait", frames: 10 }, { op: "up" }, { op: "wait", frames: 40 });
  const r = JSON.parse(await __st({ op: "seq", steps })); await __sleep(600);
  const said = __tips().split(" | ").filter(t => /[a-z]{3}/.test(t) && !/^(Shift|Width|Here )/.test(t)).slice(-7);
  if (r.error || !create) return { ok: !r.error, said, refused: r.error };
  let now = await count();
  for (let i = 0; i < (track ? 20 : 5) && now <= was; i++) { await __sleep(500); now = await count(); }   // a cat track is graded first
  const after = __tips().split(" | ").filter(t => /[a-z]{3}/.test(t)).slice(-4);
  await __esc(); await __cmd({ op: "tool" });
  return { ok: now > was, said, trails: now, refused: now > was ? undefined : after };
};
// __skiLift(base, top, item): the line of a lift between two standing stations, a click on each and Enter. item: lift, liftDetachable, liftGondola,
// liftTram. The reply says how many ski line pieces were added and what the tool said last.
window.__skiLift = async (base, top, item = "liftDetachable") => {
  const count = async () => JSON.parse(await __cmd({ op: "dump", all: ["Game.Net.Edge", "Game.Net.ElectricityConnection"], none: ["Game.Common.Deleted", "Game.Tools.Temp"], limit: 1 })).count;
  const was = await count();
  await __cmd({ op: "tool" }); engine.trigger("skiResort.setHubOpen", true); await __sleep(400);
  engine.trigger("skiResort.launch", item); await __sleep(900);
  const camera = await __frame([base, top]); if (camera) return { ok: false, refused: camera };
  const verdicts = [];
  for (const [x, z] of [base, top]) {
    verdicts.push(await __verdict(x, z, 30));
    await __st({ op: "seq", steps: [{ op: "click", after: 40 }] });
  }
  await __sleep(1500);
  const said = __tips().split(" | ").filter(t => /[a-z]{3}/.test(t)).slice(-6);
  await __st({ op: "seq", steps: [{ op: "key", keys: "enter", after: 60 }] }); await __sleep(1500);
  const added = (await count()) - was;
  await __cmd({ op: "tool" });
  return { ok: added > 0, added, said, verdicts: added > 0 ? undefined : verdicts };
};
