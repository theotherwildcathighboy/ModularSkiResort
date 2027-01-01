/*
 * harness/layout-check.js - "never a scrollbar" measured in the harness. harness/index.html loads it. Nothing here ships.
 *
 * URL parameters (read once the bundle is mounted):
 *   ?layout=1   run the whole check and write its JSON into <pre id="layout-result"> (tools/test-hub-layout.js reads it
 *               with a headless browser's --dump-dom). You can also call window.SkiLayout.run() from the console.
 *   ?scenario=<name>&view=<0-6>&fs=<text scale>&tab=<a family: lifts|trails|lodges|services|safety, or runs|buildings>&fold=<n>&foldText=<regex>&allFolds=1&today=1&areas=1&problems=1&page=<n>
 *               set up one state for a screenshot (tools/test-hub-layout.js --shots).
 * Scale: the game's rem rule (html font-size from the window height) and its text scale (index.js applyTextScale sets
 * --fontScale = s and --fontScaleChange = s - 1). The font sizes use both.
 *
 * Asserted per scenario x text scale x view x fold state (each fold opened in turn) x build tab:
 *   - over = content scrollHeight - clientHeight <= 1 px (the vanilla Scrollable shows its bar at scrollHeight - 1 >
 *     offsetHeight, index.js@638418). The check also runs with the ski-area list and the +N popover open.
 *   - The header is one row, and the name never pushes the buttons out.
 *   - Runs / Lifts views are the one exception. Their list (class listAll) draws every row with no pager and may
 *     scroll. The check asserts that no pager row is drawn and records their overflow as "scrolls".
 *   - The tab row and the first tile row keep their place on every build tab (2026-11-07).
 *   - Lodges family: one tile row (r28: the five tiers and the tile "Use as lodge") and no tile label cut at
 *     text scale 1. Lifts tile "built / drawn". The footer opens like the game's toolbar (openTab).
 * The harness panel frame is a stand-in for the game's, so the report also gives each case's slack (rem left).
 * MIN_SLACK_REM is a margin rule for the title bar / padding difference.
 * Every measure follows settle(): a quiet page, at least QUIET_FRAMES drawn frames after the last DOM change (see settle()).
 */
(function () {
  "use strict";
  const MIN_SLACK_REM = 0;   // over must be <= 0. The slack table in the report shows how much room is left
  const SCALES = [1, 1.25];
  const H = () => window.SkiHarness;
  const q = (sel, root) => (root || document).querySelector(sel);
  const qa = (sel, root) => Array.from((root || document).querySelectorAll(sel));
  const cls = (name) => `[class*="sr-${name}_"]`;
  const wait = (ms) => new Promise((r) => setTimeout(r, ms));
  const frames = (n) => new Promise((r) => { let i = 0; const f = () => { if (++i >= n) r(); else requestAnimationFrame(f); }; requestAnimationFrame(f); });

  // settle() = wait until the hub is quiet (2026-11-09; it was 11 frames + 120 ms of fixed waits, about 300 ms a call).
  // Quiet = QUIET_FRAMES drawn frames in a row with no DOM change in the page (the harness side bar excluded). That is more than the
  // two frames the pager (src/hub/fit.tsx markStale) waits before it measures again, so its measure chain has ended. The hub's
  // setInterval polls (the pager's VIEW_PAGER_POLL_MS safety net: the one that re-pages after a text scale change, which no render
  // or mutation announces) run once the change is drawn and again at the quiet point. The settle ends only when that last poll
  // changes nothing. So the measurement waits for the converged state and not for a timer's phase. MAX_FRAMES caps a page that
  // never goes quiet (counted in stats.capped, reported by the test).
  // `SkiLayout.run({ fixedSettle: true })` (test --fixed-settle) restores the old fixed waits, for a cross-check.
  const QUIET_FRAMES = 3, MAX_FRAMES = 60;
  const stats = { settles: 0, frames: 0, capped: 0, lastCapped: "" };
  let fixedSettle = false;
  // The hub's setInterval callbacks, so settle() can run its polls at once. layout-check.js loads before the bundle, so this sees them all.
  const intervals = new Map();
  const nativeSetInterval = window.setInterval.bind(window), nativeClearInterval = window.clearInterval.bind(window);
  window.setInterval = function (fn, ms, ...args) {
    const id = nativeSetInterval(fn, ms, ...args);
    if (typeof fn === "function") intervals.set(id, () => fn(...args));
    return id;
  };
  window.clearInterval = function (id) { intervals.delete(id); return nativeClearInterval(id); };
  function runPolls() { for (const f of Array.from(intervals.values())) { try { f(); } catch (e) { /* a poll's own error is the hub's */ } } }
  // DOM changes anywhere but the harness side bar (its trigger log and status line)
  let changes = 0, lastChange = "";
  const describe = (r) => { const t = r.target.nodeType === 1 ? r.target : r.target.parentElement; return `${r.type}${r.attributeName ? " " + r.attributeName : ""} on ${t ? t.tagName + "." + String(t.className).slice(0, 60) : "?"}`; };
  const outside = (recs) => { const side = document.getElementById("side"); const r = recs.find((x) => !side || !side.contains(x.target)); if (r) lastChange = describe(r); return !!r; };
  const observer = new MutationObserver((recs) => { if (outside(recs)) changes++; });
  let observing = false;
  function observe() {
    if (observing || !document.body) return;
    observer.observe(document.body, { subtree: true, childList: true, attributes: true, characterData: true });
    observer.observe(document.documentElement, { attributes: true });   // the text scale variables
    observing = true;
  }
  function pending() { const recs = observer.takeRecords(); if (outside(recs)) changes++; return changes; }
  async function legacySettle() { await frames(4); await wait(60); await frames(4); await wait(60); await frames(3); }
  async function settle() {
    stats.settles++;
    if (fixedSettle) { await legacySettle(); return; }
    observe();
    let seen = pending(), quiet = 0;
    for (let n = 1; n <= MAX_FRAMES; n++) {
      await frames(1);
      stats.frames++;
      if (n === 1) runPolls();
      const now = pending();
      if (now !== seen) { seen = now; quiet = 0; continue; }
      if (++quiet < QUIET_FRAMES) continue;
      runPolls();   // the last word: a poll that still changes the page means it was not settled
      const after = pending();
      if (after === seen) return;
      seen = after; quiet = 0;
    }
    stats.capped++;
    stats.lastCapped = lastChange;
  }

  function setScale(fs) {
    const r = document.documentElement;
    r.style.setProperty("--fontScale", String(fs));
    r.style.setProperty("--fontScaleChange", String(Math.round((fs - 1) * 1000) / 1000));
  }
  function gameRem() {
    const sel = document.getElementById("scale");
    if (sel && sel.value !== "game") { sel.value = "game"; sel.onchange && sel.onchange(); }
    document.documentElement.style.fontSize = "";
  }
  // r36: the part of "Not linked to a ski area" Gameface drew in the header before its ellipsis (2026-12-09 raw frame u4-start-c). The
  // header's own text (HUB_LOC.unlinkedShort) must be no wider than this at text scale 1 (checkOne).
  const HEADER_SHOWN_IN_GAME = "Not linked to a s";
  function rem() { return parseFloat(getComputedStyle(document.documentElement).fontSize) || 1; }
  function panel() { return q(".h-panel"); }
  function content() { const p = panel(); return p ? q(".h-panel-content", p) : null; }
  function measure() {
    const c = content();
    if (!c) return null;
    const u = rem();
    // The game's chain (cs2-mock Panel): content > Scrollable (clips at the content) > content box > body. The body is over when it
    // reaches past the panel content's inner bottom (the Scrollable clips it there, as the game does).
    const scr = q(".h-pscroll", c);
    const body = scr && scr.firstElementChild ? scr.firstElementChild.firstElementChild : c.firstElementChild;
    const padBottom = parseFloat(getComputedStyle(c).paddingBottom) || 0;
    const limit = c.getBoundingClientRect().bottom - padBottom;
    const bodyBottom = body ? body.getBoundingClientRect().bottom : limit;
    const over = scr ? Math.max(scr.scrollHeight - scr.clientHeight, Math.round(bodyBottom - limit)) : c.scrollHeight - c.clientHeight;
    const header = q(".h-panel-header", panel());
    return {
      overRem: Math.round(over / u * 10) / 10,
      overPx: over,
      slackRem: body ? Math.round((limit - bodyBottom) / u) : null,
      panelRem: Math.round(panel().getBoundingClientRect().height / u),
      headerRem: header ? Math.round(header.getBoundingClientRect().height / u) : null,
      headerFits: header ? header.scrollWidth <= header.clientWidth + 1 : true,
    };
  }
  /** Text the player cannot read whole: an element whose text is cut (scrollWidth past its box) or whose text ends past the panel's edge. */
  function clippedText(where, out) {
    const p = panel();
    if (!p) return;
    const pr = p.getBoundingClientRect(), right = pr.right, left = pr.left;
    for (const e of qa("*", p)) {
      const text = (e.textContent || "").trim();
      if (!text || e.children.length > 0) continue;
      const cut = getComputedStyle(e).overflowX !== "visible" && e.scrollWidth > e.clientWidth + 1;
      const r = e.getBoundingClientRect();
      // a label can leave the panel on either side (the Today stake's "120" at text scale 1.5 stood 3 px past the left edge); a box with no size is not drawn
      const past = r.right > right + 1 || (r.width > 0 && r.height > 0 && r.left < left - 1);
      if (!cut && !past) continue;
      // The nearest classed ancestor clips an unclassed leaf (the <span> that a LocalizedString renders). So that class decides
      // whether the cut is allowed (a player name in a placeholder sentence, 2026-11-02).
      let name = (String(e.className).match(/sr-([A-Za-z0-9]+)_/) || [])[1];
      for (let a = e.parentElement; !name && a && a !== p; a = a.parentElement) name = (String(a.className).match(/sr-([A-Za-z0-9]+)_/) || [])[1];
      name = name || e.tagName;
      const key = `${name}|${text}`;
      if (!out.clipped[key]) out.clipped[key] = { cls: name, text, where, kind: past ? "past the panel" : "cut", over: Math.round(e.scrollWidth - e.clientWidth),
        playerName: scenarioNames.find((n) => text.includes(n)) || null };
    }
  }
  /**
   * What the game's `coh-font-fit-mode: shrink` does and Chrome does not: a text wider than its box gets a smaller font. For screenshots only
   * (the check measures the full size). The classes come from the built stylesheet's text, because Chrome drops the property.
   */
  let shrinkClasses = null;
  async function shrinkTexts() {
    if (!shrinkClasses) {
      const css = await (await fetch(q('link[href$="SkiResortMod.css"]').href)).text();
      shrinkClasses = Array.from(css.matchAll(/([^{}]+)\{[^{}]*coh-font-fit-mode:\s*shrink[^{}]*\}/g), (m) => m[1].trim());
    }
    for (const e of shrinkClasses.length ? qa(shrinkClasses.join(",")) : []) {
      const c = getComputedStyle(e), size = parseFloat(c.fontSize), range = document.createRange();
      range.selectNodeContents(e);
      const wide = () => range.getBoundingClientRect().width > e.getBoundingClientRect().width - parseFloat(c.paddingLeft) - parseFloat(c.paddingRight) + 0.1;
      if (e.clientWidth <= 0 || !wide()) continue;
      e.style.lineHeight = c.lineHeight; e.style.height = c.height;
      for (let s = size - 0.5; s > size / 3 && wide(); s -= 0.5) e.style.fontSize = `${s}px`;
    }
  }
  /**
   * Texts and icons that lie on each other in the panel. A text counts with the part its boxes leave visible, an icon or a check box with
   * its whole box. Two items collide when they share more than 1 px across and 40 % of the lower one's height (line boxes of stacked labels touch). Returns [{ a, b, px }].
   */
  function collisions(root) {
    const p = root || panel();
    if (!p) return [];
    const items = [];
    const clips = new Map();   // element -> the visible box its ancestors leave it
    const clipOf = (e) => {
      if (!e || e === p.parentElement) return { l: -1e9, t: -1e9, r: 1e9, b: 1e9 };
      let c = clips.get(e);
      if (!c) {
        c = clipOf(e.parentElement);
        const s = getComputedStyle(e);
        if (s.overflowX !== "visible" || s.overflowY !== "visible") {
          const x = e.getBoundingClientRect();
          c = { l: Math.max(c.l, x.left), t: Math.max(c.t, x.top), r: Math.min(c.r, x.right), b: Math.min(c.b, x.bottom) };
        }
        clips.set(e, c);
      }
      return c;
    };
    const add = (e, x, name, text) => {
      const c = clipOf(text ? e : e.parentElement), s = getComputedStyle(e);
      const o = { e, name, text, h: x.height, l: Math.max(c.l, x.left), t: Math.max(c.t, x.top), r: Math.min(c.r, x.right), b: Math.min(c.b, x.bottom) };
      if (o.r - o.l > 1 && o.b - o.t > 1 && s.visibility !== "hidden" && s.opacity !== "0") items.push(o);
    };
    for (const e of qa("*", p)) {
      if (e.closest(`${cls("mtStage")}, ${cls("mtEdge")}`)) continue;   // the painted mountain lies under the status block's words (T-mountain.14)
      const texts = Array.from(e.childNodes).filter((n) => n.nodeType === 3 && n.nodeValue.trim());
      for (const n of texts) { const range = document.createRange(); range.selectNodeContents(n); add(e, range.getBoundingClientRect(), n.nodeValue.trim(), true); }
      if (texts.length || e.textContent.trim() || (e.tagName !== "BUTTON" && e.children.length) || (e.tagName !== "svg" && e.closest("svg"))) continue;
      const s = getComputedStyle(e);
      if (!/^(BUTTON|IMG|svg)$/.test(e.tagName) && s.backgroundImage === "none" && (s.maskImage || s.webkitMaskImage || "none") === "none") continue;
      add(e, e.getBoundingClientRect(), `<${(String(e.getAttribute("class")).match(/sr-([A-Za-z0-9]+)_/) || [])[1] || e.tagName.toLowerCase()}>`, false);
    }
    const out = [];
    for (let i = 0; i < items.length; i++) for (let j = i + 1; j < items.length; j++) {
      const a = items[i], b = items[j];
      if ((!a.text && !b.text) || !!a.e.closest(cls("overlayCard")) !== !!b.e.closest(cls("overlayCard"))) continue;   // a list over the panel hides what it covers
      const w = Math.min(a.r, b.r) - Math.max(a.l, b.l), h = Math.min(a.b, b.b) - Math.max(a.t, b.t);
      if (w <= 1 || h <= Math.min(a.h, b.h) * 0.4 || a.e.contains(b.e) || b.e.contains(a.e)) continue;
      out.push({ a: a.name.slice(0, 40), b: b.name.slice(0, 40), px: Math.round(w) });
    }
    return out;
  }
  // The views' ways in: the six tiles, then a stand-in for each view without a tile, so an index is the view's index in HUB_VIEWS (History = 6),
  // as the ?view= parameter and the shot lists use it.
  function tiles() {
    const r = q(cls("tileRow"));
    const t = r ? qa("button", r) : [];
    if (!t.length) return t;
    // the History view (view 6) has no button of its own: the season page's row opens it, else the status line (viewButton)
    const hist = seasonReported() || q(cls("statusButton"), panel()) ? HISTORY_VIEW : NO_VIEW;
    // the season page (view 7) has no button of its own: its row in Finances opens it (viewButton). Only while the shown area has a report.
    // the attraction's page (view 8) neither: its button is in the Overview's Attraction row. Not linked has no such page.
    if (t.length !== 6) return [...t, hist];
    const row = shownRow(), areas = !!row && row.kind === 0;
    return [...t, hist, ...(areas || seasonReported() ? [seasonReported() ? SEASON_VIEW : NO_VIEW] : []), ...(areas ? [SCORE_VIEW, newsKnown() ? NEWS_VIEW : NO_VIEW] : [])];
  }
  const NO_VIEW = { textContent: "", none: true, click() {} };
  const HISTORY_VIEW = { textContent: "", history: true, click() { throw new Error("view 6 opens through viewButton()"); } };
  const SCORE_VIEW = { textContent: "", score: true, click() { throw new Error("view 8 opens through viewButton()"); } };
  const NEWS_VIEW = { textContent: "", news: true, click() { throw new Error("view 9 opens through viewButton()"); } };
  // The News page (view 9): its link stands in the Overview's heading "Notices" while there is news or a hidden hint
  const newsKnown = () => (H().get("news") || []).length > 0 || (H().get("hiddenHints") || []).some((x) => same(x.sign, shownRow().sign));
  const newsShown = () => qa(cls("infoHeader"), panel()).some((e) => /^News(All ski areas)?$/.test(e.textContent.trim()));
  const SEASON_VIEW = { textContent: "", season: true, click() { throw new Error("view 7 opens through viewButton()"); } };
  /** The shown area has a season report with a month in it, so Finances must have the row that opens the season page. */
  const same = (a, b) => !!a && !!b && a.index === b.index && a.version === b.version;
  function shownRow() {
    const resorts = H().get("resorts") || [], sel = H().get("selectedResort");
    return resorts.find((r) => r && same(r.sign, sel)) || resorts[0];
  }
  function seasonReported() {
    const row = shownRow();
    return !!row && row.kind === 0 && (H().get("seasonReport") || []).some((r) => same(r.sign, row.sign) && r.months > 0);
  }
  /** The Overview's row "Attraction" (its fold), null while the page has none. */
  const scoreRow = () => qa(cls("scoreRow"), panel()).find((e) => /^Attraction/.test(e.textContent.trim())) || null;
  /** The element whose click opens view v. For the season page Finances opens first, and its row is there once React has drawn it. For the
   *  attraction's page the Overview opens first, then its Attraction row. null = no such row. */
  async function viewButton(v) {
    const t = tiles();
    if (t[v].score) {
      if (q(cls("backRow"), panel()) && !newsShown()) return t[0].querySelector("*") && { click() {} };   // the page shows already
      t[0].click();
      await settle();
      const row = scoreRow();
      if (row && !/foldRowOpen/.test(row.className)) { foldsTouched.add(0); row.click(); await settle(); }
      return qa(`${cls("scoreWays")} button`, panel()).find((e) => e.textContent.trim() === "Attraction") || null;
    }
    if (t[v].news) {
      t[0].click();
      await settle();
      return qa(cls("headLink"), panel()).find((e) => /^News/.test(e.textContent.trim())) || null;
    }
    if (!t[v].season && !t[v].history) return t[v];
    if (t[v].history && !seasonReported()) {
      t[0].click();   // the status line closes an open History view
      await settle();
      return q(cls("statusButton"), panel());
    }
    t[5].click();
    await settle();
    const season = q(cls("seasonLink"), panel());
    if (!t[v].history || !season) return season;
    season.click();
    await settle();
    // The season card stands in place of the season page until the player closes it
    const close = q(cls("cardWays") + " button", panel());
    if (close) { close.click(); await settle(); }
    const link = qa(cls("seasonLink"), panel()).find((e) => e.textContent.trim() === "History") || null;
    if (!link) return null;
    // "History" opens the charts, never the day; the status line then puts the day before them (view 6 = all of it)
    link.click();
    await settle();
    if (dayShown()) return null;
    return q(cls("statusButton"), panel()) || { click() {} };
  }
  /** The Today card is on the page (its heading is the first row of the History view the status line opens). */
  const dayShown = () => qa(cls("infoHeader"), panel()).some((e) => e.textContent.trim() === "Today on the mountain");
  /** Opens view v. Returns "" or why it does not show: a season page that is not there must fail and never pass as Finances. */
  async function openView(v) {
    const b = await viewButton(v);
    if (b) b.click();
    await settle();
    return viewFault(v, b);
  }
  const viewFault = (v, button) => tiles()[v] && tiles()[v].news ? (newsShown() ? "" : button ? "the News link did not open the News page" : "the Overview has no News link")
    : tiles()[v] && tiles()[v].score ? (q(cls("backRow"), panel()) && !newsShown() ? "" : button ? "the Attraction button did not open the attraction's page" : "the Overview has no row that opens the attraction's page")
    : tiles()[v] && tiles()[v].history ? (button && !q(cls("seasonHead"), panel()) ? "" : "no row opened the History view")
    : (!tiles()[v] || !tiles()[v].season || q(cls("seasonHead"), panel()) || q(cls("cardTop"), panel()) ? ""
    : button ? "the season row in Finances did not open the season page" : "Finances has no row that opens the season page");
  /**
   * r31 tile fit: every tile caption and value shows whole. tileCaption / tileValue shrink to fit in the game (coh-font-fit-mode), so the cut
   * text pass skips them; the harness has no shrink, so a cut here is the width the game would have to shrink away (r30: seven tiles cut
   * "Attraction", "History" and the Finances value at text scale 1.25). The box with overflow hidden is the measured one, so a value drawn
   * in child spans (LocalizedFraction, ShortMoney) counts too. Returns the cut texts.
   */
  function tileCuts() {
    const r = q(cls("tileRow"));
    const out = [];
    if (!r) return out;
    for (const e of qa(`${cls("tileCaption")}, ${cls("tileValue")}`, r)) {
      const text = (e.textContent || "").trim();
      if (text && e.scrollWidth > e.clientWidth + 1) out.push(`${/tileValue/.test(String(e.className)) ? "value" : "caption"} "${text}" +${Math.round(e.scrollWidth - e.clientWidth)}px`);
    }
    return out;
  }
  // r25 hubbuild, r28 families: the build half's families (one fixed row of 5). The enabled family buttons, in grid order (a family without tiles is
  // drawn disabled and is no "tab"). A click on a closed half or another family opens it there; a click on the open family closes it.
  function buildTabs() { const g = q(cls("famGrid")); return g ? qa("[data-family] button", g).filter((b) => !b.disabled) : []; }
  function famOf(b) { const c = b && b.closest("[data-family]"); return c ? c.getAttribute("data-family") : ""; }
  // The old tab names in shot lists map to the family that holds those items now.
  const TAB_FAMILY = { runs: "trails", buildings: "lodges" };
  function familyButton(name) { const f = TAB_FAMILY[name] || name; return buildTabs().find((b) => famOf(b) === f || b.textContent.trim().toLowerCase() === f) || null; }
  // r25: a tool runs (the mock keeps it on): its family carries the live bar, or its dock shows. A close then ends the tool in C#, not here.
  function toolEngaged() { return !!q(cls("famLiveBar")) || !!q("[data-dock]"); }
  function footerOpen() { const f = q(cls("buildFooter")); return !!q(cls("buildRow"), f) || !!q("[data-dock]", f); }
  async function openTab(b) {
    if (!footerOpen() || !/famButtonOn/.test(b.className)) { b.click(); await settle(); }
  }
  // Closing = a click on the open family (it ends a running tool; the harness mock keeps the tool on, so the half then stays open)
  function chev() { return buildTabs().find((b) => /famButtonOn/.test(b.className)) || null; }
  // A fold header only: the lodge rows (car spaces, lodge seats) wear the fold button's class too, but they are rows, not folds. Open
  // folds put their rows between the headers, so the i-th fold must not count them.
  function folds() { const p = panel(); return p ? qa(cls("foldRow"), p).filter((e) => !/lodgeRow|seasonLink/.test(e.className)) : []; }
  function openFolds() { const p = panel(); return p ? qa(cls("foldRowOpen"), p) : []; }
  async function closeFolds() { for (const f of openFolds().reverse()) { f.click(); await settle(); } }   // the inner ones first: a closed fold drops its rows
  // The views whose folds this page has touched: before that a view shows its default folds (hubState FOLD_DEFAULT)
  const foldsTouched = new Set();

  // The player-chosen names of the current scenario (every string "name" field: lifts, runs, areas, problem subjects). A cut line in a
  // class that holds such a name (test-hub-layout.js NAME_LINES) is allowed only when the line holds one of them (round 624).
  let scenarioNames = [];
  function namesOf(o, out, depth) {
    if (!o || typeof o !== "object" || depth > 4) return out;
    for (const [k, v] of Object.entries(o)) {
      if (k === "name" && typeof v === "string" && v.trim()) out.add(v.trim());
      else if (v && typeof v === "object") namesOf(v, out, depth + 1);
    }
    return out;
  }
  /** While a tool runs the panel is a small card, but every state from before the card is about the full panel: the switch in the build half
   *  picks it. The panel keeps the choice between scenarios. Only the "Card, " scenarios want the card. */
  async function cardOf(want) {
    const b = q(cls("cardSwitch"));
    if (b && !!q(cls("panelCard")) !== want) { b.click(); await settle(); }
  }
  /** Text buttons under each other with less than 3 rem between them: rows of buttons that read as one block. Only buttons of one layer:
   *  an open list (the ski areas) lies over the page on purpose. */
  function tightButtons() {
    const layer = (e) => { for (let x = e.parentElement; x && x !== panel(); x = x.parentElement) if (getComputedStyle(x).position === "absolute") return x; return null; };
    const u = rem(), list = qa(cls("segButton"), panel()).map((e) => ({ layer: layer(e), r: e.getBoundingClientRect(), text: (e.textContent || "").trim() })).filter((b) => b.r.width > 0 && b.r.height > 0);
    const found = [];
    for (const a of list) for (const b of list) {
      const gap = b.r.top - a.r.bottom;
      if (a.layer === b.layer && b.r.top > a.r.top + a.r.height / 2 && gap < 3 * u - 0.5 && Math.min(a.r.right, b.r.right) - Math.max(a.r.left, b.r.left) > 1)
        found.push(`"${a.text}" over "${b.text}": ${Math.round(gap / u * 10) / 10} rem`);
    }
    return found;
  }
  /** The cut texts of the panel as it stands. A line may cut a name the player chose. */
  function cutNow(name) {
    const out = { clipped: {} };
    clippedText(name, out);
    return Object.values(out.clipped).filter((c) => !c.playerName || c.kind !== "cut").map((c) => `${c.cls}: ${c.text}`);
  }
  /** The small card: it fits, it is much lower than the panel, and neither the families nor the dock move when it opens or closes. */
  async function toolCardPass(opts) {
    const fails = [], done = [];
    for (const name of Object.keys(window.SkiScenarios).filter((n) => /^Card, /.test(n))) for (const fs of opts.scales || [1, 1.5]) {
      setScale(fs);
      await applyScenario(name);
      const at = () => [cls("famGrid"), "[data-dock]"].map((s) => { const e = q(s, panel()); return e ? Math.round(e.getBoundingClientRect().top) : null; }).join("/");
      const shown = () => qa(":scope > div", panel()).reduce((a, e) => a + e.getBoundingClientRect().height, 0);
      const say = (what) => fails.push(`${name} fs ${fs}: ${what}`);
      if (!q(cls("panelCard"))) { say("no card"); continue; }
      const m = measure(), small = shown(), place = at(), cut = cutNow(name);
      if (m.overPx > 0 && !/planner/.test(name)) say(`over by ${m.overPx} px`);
      if (cut.length) say("cut text " + JSON.stringify(cut.slice(0, 3)));
      await cardOf(false);
      if (q(cls("panelCard"))) say("the switch does not open the panel");
      if (at() !== place) say(`the dock moves: ${place} -> ${at()}`);
      const full = shown();
      if (small >= full * 0.75 && !/planner/.test(name)) say(`the card is ${Math.round(small)} of ${Math.round(full)} px`);
      await cardOf(true);
      if (!q(cls("panelCard")) || at() !== place) say("the switch does not close the panel again in its place");
      done.push(`${name} fs ${fs}: ${Math.round(small)} of ${Math.round(full)} px`);
    }
    return { fails, done };
  }
  /** The rows the view pager sees: the children of the view, and the rows inside the box of a building (fit.tsx pagerRows). */
  function slotRows(slot) { return [].concat(...Array.from(slot.children).map((c) => (/sr-pagerGroup_/.test(String(c.className)) ? Array.from(c.children) : [c]))); }
  /** One way to open a card. In the lists of trails and lifts: the card stands under its own row; a pick from outside opens the group and comes into sight;
   *  the clicked row stays in sight; a close and a delete leave the other rows where they are; the buttons stand in one order. The same pick opens a
   *  folded group again; a trail that changes group stays where it is; the list stands as before, or at a new pick, after the small card of a tool. */
  async function openCardPass(opts) {
    const fails = [], done = [], big = "Big resort, thirty trails with long names";
    const box = () => { const e = q(".h-pscroll-content", panel()); return e && e.scrollHeight - e.offsetHeight > 1 ? e : null; };
    const rowOf = (id) => q(`[data-row="${id}"]`, panel()), open = () => qa("[data-open]", panel());
    const top = (e) => e.getBoundingClientRect().top;
    const calm = async () => { await settle(); await frames(8); await settle(); };
    const pick = async (kind, entity, topOf) => { H().set("worldPick", { seq: ((H().get("worldPick") || {}).seq || 0) + 1, kind, entity, top: topOf || { index: 0, version: 0 } }); await calm(); };
    for (const fs of opts.scales || [1, 1.5]) for (const what of ["trail", "lift"]) {
      const say = (s) => fails.push(`open ${what} fs ${fs}: ${s}`), trail = what === "trail";
      setScale(fs);
      await applyScenario(big);
      qa(cls("tile"), panel())[0].click(); await calm();
      const all = (H().get(trail ? "runs" : "lifts") || []).filter((r) => r.sign.index === (H().get("selectedResort") || {}).index);
      const idOf = (r) => (trail ? `${r.entity.index}:${r.entity.version}` : null);
      const inSight = (e, at) => {
        const b = box(), r = e.getBoundingClientRect();
        if (!b) return;
        const v = b.getBoundingClientRect();
        if (r.top < v.top - 1 || (r.bottom > v.bottom + 1 && r.top > v.top + 1)) say(`${at}: the card is out of sight (${Math.round(r.top)}..${Math.round(r.bottom)} in ${Math.round(v.top)}..${Math.round(v.bottom)})`);
      };
      const one = (at, r) => {
        const o = open();
        if (o.length !== 1) { say(`${at}: ${o.length} open cards`); return null; }
        if (trail && o[0].getAttribute("data-row") !== idOf(r)) say(`${at}: another trail is open`);
        const kids = Array.from(o[0].children);
        if (kids.length !== 2 || Math.abs(kids[0].getBoundingClientRect().bottom - top(kids[1])) > 1) say(`${at}: the card does not stand under its row`);
        inSight(o[0], at);
        return o[0];
      };
      // from the Overview: the last and the first thing of the list, then the last one again from its own page with the list scrolled away
      const picks = [all[all.length - 1], all[0], all[all.length - 2]];
      for (const r of picks) { await pick(trail ? 1 : 2, r.entity, r.top); one(`pick of ${r.name}`, r); }
      const b0 = box();
      if (b0) {
        b0.scrollTop = 0; await calm();
        await pick(trail ? 1 : 2, picks[2].entity, picks[2].top); one("the same pick again", picks[2]);
      }
      // the same pick again while its group is folded
      const heads = qa(cls("foldRow"), panel()).filter((e) => !e.closest("[data-row]") && open()[0] && (e.compareDocumentPosition(open()[0]) & 4));
      if (heads.length) {
        heads.pop().click(); await calm();
        if (open().length) say("the group did not fold");
        await pick(trail ? 1 : 2, picks[2].entity, picks[2].top); one("the same pick with its group folded", picks[2]);
      } else if (trail) say("no group heading above the open trail");
      // the trail goes to another group and back, the second time with only the foot of its card in sight
      const clamped = () => { const b = box(); return !b || b.scrollTop < 1 || b.scrollTop + b.offsetHeight >= b.scrollHeight - 1; };
      if (trail) for (const at of ["to the cat tracks", "back, its row out of sight"]) {
        const r = H().get("runs").find((x) => idOf(x) === idOf(picks[2])), b = box();
        if (at !== "to the cat tracks" && b) { b.scrollTop += top(open()[0]) - top(b) + 60; await calm(); }
        const y = open()[0] && top(open()[0]);
        H().set("runs", H().get("runs").map((x) => (x === r ? Object.assign({}, x, r.trailKind === 3 ? { trailKind: 1, number: 29 } : { trailKind: 3, number: 0 }) : x))); await calm();
        if (open().length !== 1) say(`${at}: ${open().length} open cards`);
        else if (Math.abs(top(open()[0]) - y) > 1 && !clamped()) say(`${at}: the card jumps by ${Math.round(top(open()[0]) - y)} px`);
      }
      // the small card of a tool hides the list
      const tool = async (on) => { H().set("drawRun", Object.assign({}, H().get("drawRun"), { active: on })); await calm(); if (!!q(cls("panelCard")) !== on) say(`the small card is ${on ? "not there" : "still there"}`); };
      await pick(trail ? 1 : 2, picks[2].entity, picks[2].top);
      const stood = box() ? box().scrollTop : 0;
      await tool(true); await tool(false); one("after a tool", picks[2]);
      if (box() && Math.abs(box().scrollTop - stood) > 1) say(`after a tool: the list stands at ${Math.round(box().scrollTop)}, not ${Math.round(stood)}`);
      await tool(true); await pick(trail ? 1 : 2, picks[0].entity, picks[0].top); await tool(false); one("a pick during a tool", picks[0]);
      // the map shows the trail of the card that the mouse is in
      if (trail && open()[0]) {
        const sent = () => { const l = H().log.filter((e) => JSON.stringify(e).includes('"hoverRun"')); return JSON.stringify(l[l.length - 1] || ""); };
        const over = (e) => e.dispatchEvent(new MouseEvent("mouseover", { bubbles: true }));
        const other = qa("[data-row]", panel()).find((e) => !e.hasAttribute("data-open"));
        if (other) over(other.firstElementChild);
        over(open()[0].lastElementChild); await settle();
        if (!sent().includes(`"index":${picks[0].entity.index},`)) say("the mouse in the card: the map shows another trail: " + sent());
      }
      // a click on another row that is in sight: it stays in sight
      const flies = () => qa(trail ? 'button[class*="runFly"]' : 'button[class*="liftFly"]', panel()).filter((e) => { const b = (box() || panel()).getBoundingClientRect(), r = e.getBoundingClientRect(); return r.top >= b.top && r.bottom <= b.bottom && !e.closest("[data-open]"); });
      let next = flies().pop();
      if (!next && box()) { box().scrollTop = box().scrollHeight; await calm(); next = flies().pop(); }   // the card fills the view
      if (next) {
        const id = next.closest("[data-row]").getAttribute("data-row");
        next.click(); await calm();
        const o = open();
        if (o.length !== 1 || o[0].getAttribute("data-row") !== id) say("click: the row that was clicked is not the open one"); else inSight(o[0], "click");
      } else say("no row to click");
      // the buttons
      const words = () => { const r = open()[0] && qa(cls("cardButtons"), open()[0]).pop(); return r ? qa("button", r).map((e) => (q(cls("stableValue"), e) || e).textContent.trim()) : []; };
      const w = words(), want = trail ? ["Close trail", "Edit"] : w.length > 2 ? ["Close lift", "Edit"] : ["Edit"];
      if (w.slice(0, want.length).join() !== want.join() || !/^Delete (trail|lift|cat track)$/.test(w[w.length - 1] || "")) say("buttons: " + w.join(" | "));
      // a second click closes, a delete removes: the row above keeps its place
      for (const act of ["close", "delete"]) {
        if (!open().length) { const f = flies(); if (!f.length) { say("no row to open again"); break; } f[f.length - 1].click(); await calm(); }
        const o = open()[0];
        if (!o) { say(`${act}: nothing is open`); break; }
        const before = qa("[data-row]", panel()).filter((e) => top(e) < top(o) && top(e) >= top(box() || panel())).pop();
        const id = o.getAttribute("data-row"), at = before && top(before), bid = before && before.getAttribute("data-row");
        if (act === "close") q("button", o).click();
        else { const del = qa("button", qa(cls("cardButtons"), o).pop()).pop(), r0 = del.getBoundingClientRect(); del.click(); await settle();
          const again = qa("button", qa(cls("cardButtons"), open()[0]).pop()).pop(), r1 = again.getBoundingClientRect();
          if (["left", "top", "width"].some((k) => Math.abs(r0[k] - r1[k]) > 0.5)) say("delete: the button moves between its two clicks");
          again.click();
        }
        await calm();
        if (open().length) say(`${act}: a card is still open`);
        if (act === "delete" && rowOf(id)) say("delete: the row is still there");
        const b = box(), end = b && b.scrollTop + b.offsetHeight >= b.scrollHeight - 1;   // a shorter list may end above the place
        if (before && rowOf(bid) && !end && b && Math.abs(top(rowOf(bid)) - at) > 1) say(`${act}: the list jumps by ${Math.round(top(rowOf(bid)) - at)} px`);
      }
      done.push(`${what} fs ${fs}`);
    }
    return { fails, done };
  }
  /** Edit of a built trail or of its park: the full panel stays with the trail's own rows, on every page, and there is no switch to the card.
   *  The next new trail has the card again. */
  async function editPass(opts) {
    const fails = [], done = [], name = "Edit, trail and its park, long name";
    // the card has the trail's own Edit in its last row, the park's one in Settings above it
    const act = (own) => { const all = qa("button", panel()).filter((b) => b.textContent.trim() === "Edit"); return own ? all.pop() : all[0]; };
    for (const fs of opts.scales || [1, 1.5]) for (const what of ["trail", "park"]) {
      const say = (s) => fails.push(`edit ${what} fs ${fs}: ${s}`);
      setScale(fs);
      await applyScenario("Card, trail not started");   // the choice of the player is the card
      if (!q(cls("panelCard"))) say("no card before");
      await applyScenario(name);
      qa(cls("tile"), panel())[1].click(); await settle();
      const rowNow = () => qa(cls("runRow"), panel()).find((e) => /Kaiserschmarrn/.test(e.textContent));
      const fly = rowNow() && q('button[class*="runFly"]', rowNow());
      if (!fly) { say("no trail row"); continue; }
      if (!q("[data-open]", panel())) { fly.click(); await settle(); }   // a click on the picked row folds it
      const fold = what === "park" && qa(cls("foldRow"), panel()).find((e) => /^Settings/.test(e.textContent.trim()));   // the park's own Edit is in it
      if (fold && !/foldRowOpen/.test(fold.className)) { fold.click(); await settle(); }
      const edit = act(what === "trail");
      if (!edit) { say("no Edit button"); continue; }
      edit.click(); await settle();
      const full = (at) => {
        if (!H().get("drawRun").active) say(`${at}: the tool is not on`);
        if (q(cls("panelCard")) || q(cls("toolCard")) || !q(cls("viewSlot"), panel()).getClientRects().length) say(`${at}: the card stands in the place of the panel`);
        if (q(cls("cardSwitch"))) say(`${at}: a switch to the card`);
      };
      full("after Edit");
      if (!act(true)) say("the trail's own rows are gone");
      const cut = cutNow(name);
      if (cut.length) say("cut text " + JSON.stringify(cut.slice(0, 3)));
      qa(cls("tile"), panel())[0].click(); await settle();
      full("another page");
      // the tool ends on that page, then a new trail starts
      const draw = H().get("drawRun");
      H().set("drawRun", Object.assign({}, draw, { active: false, park: false })); await settle();
      H().set("drawRun", Object.assign({}, draw, { active: true, park: false })); await settle();
      if (!q(cls("panelCard"))) say("no card for the next trail");
      H().set("drawRun", Object.assign({}, draw, { active: false, park: false })); await settle();
      done.push(`${what} fs ${fs}`);
    }
    return { fails, done };
  }
  /** The motion: with the option on every page ends in the same place as with it off; the numbers count once from what the hub showed last;
   *  the slot, the row and the other rows stand still meanwhile; opening and closing make one sound each. */
  async function motionPass() {
    const fails = [], done = [], say = (what) => fails.push(what);
    const places = () => qa("*", panel()).filter((e) => e.offsetParent && !e.closest(cls("mtStage"))).map((e) => { const r = e.getBoundingClientRect(); return [r.left, r.top, r.width, r.height].map((x) => Math.round(x * 2) / 2).join(","); }).join(" ");
    const still = async (on, view) => {
      H().set("hubMotion", on);
      await applyScenario("Overview, winter day");
      H().set("hubMotion", on);
      const tiles = qa(cls("tile"), panel());
      for (const v of [view, 0, view]) { tiles[v].click(); await settle(); }
      await wait(260);
      return places();
    };
    for (const [view, name] of [[0, "Overview"], [1, "Trails"], [4, "Guests"]]) {
      const off = await still(false, view), on = await still(true, view);
      if (off.length < 1000) say(`${name}: nothing measured`);
      if (off !== on) say(`${name}: the page ends in another place with the motion on`);
      done.push(name);
    }
    for (const on of [true, false]) {
      H().set("hubMotion", on);
      await applyScenario("Overview, winter day");
      H().set("hubMotion", on);
      qa(cls("tile"), panel())[0].click();
      await settle();
      const row = () => qa(cls("scoreRow"), panel())[0], value = () => q(`${cls("scoreNow")} ${cls("stableValue")}`, row()).textContent, delta = () => { const e = q(cls("scoreDelta"), row()); return e ? e.textContent : ""; };
      const box = () => qa(`${cls("scoreRow")}, ${cls("scoreNow")}`, panel()).map((e) => { const r = e.getBoundingClientRect(); return [r.left, r.top, r.width, r.height].map(Math.round).join(","); }).join(" ");
      const num = (s) => Number(s.replace(/[^0-9-]/g, "")), before = num(value());
      const sounds = [], drop = H().onLog((x) => { if (x && x.group === "audio") sounds.push(x.args[0]); });
      H().set("hubOpen", false);
      await settle();
      const live = H().get("resortLive");
      H().set("resortLive", live.map((l) => Object.assign({}, l, { guestsThisMonth: l.guestsThisMonth + 169 })));
      await wait(120);
      H().set("hubOpen", true);
      const seen = [], boxes = new Set(), t0 = performance.now();
      let short = "";
      while (performance.now() - t0 < 900) { await frames(1); if (row()) { seen.push(num(value())); short = short || delta(); if (performance.now() - t0 > 150) boxes.add(box()); } }
      const tag = `motion ${on ? "on" : "off"}`, kinds = new Set(seen).size;
      if (seen[seen.length - 1] !== before + 169) say(`${tag}: the count ends at ${seen[seen.length - 1]}, not ${before + 169}`);
      if (seen.some((v, i) => i > 0 && v < seen[i - 1]) || seen[0] < before) say(`${tag}: the count falls: ${seen.slice(0, 12).join(" ")}`);
      if (on ? kinds < 8 : kinds !== 1) say(`${tag}: ${kinds} different value(s) shown`);
      if (num(short) !== 169) say(`${tag}: the difference reads "${short}"`);
      if (boxes.size !== 1) say(`${tag}: ${boxes.size} different row boxes while it counts`);
      if (sounds.join(" ") !== "close-panel open-panel") say(`${tag}: sounds ${sounds.join(" ") || "none"}`);
      await wait(2300);
      if (delta()) say(`${tag}: the difference stays`);
      seen.length = 0;
      qa(cls("tile"), panel())[1].click(); await settle(); qa(cls("tile"), panel())[0].click(); await settle();
      if (delta() || num(value()) !== before + 169) say(`${tag}: it counts again on the way back to the page`);
      if (typeof drop === "function") drop();
      done.push(`${tag}: ${before} to ${before + 169}, ${kinds} value(s), ${short}`);
    }
    // The trail being drawn: the sign turns once per rating and ends on the last one, the card keeps its height, one sound per Create
    for (const on of [true, false]) {
      const tag = `sign, motion ${on ? "on" : "off"}`, high = () => Math.round(q(cls("toolCard"), panel()).getBoundingClientRect().height);
      H().set("hubMotion", on);
      await applyScenario("Card, trail not started");
      H().set("hubMotion", on);
      const empty = high(), sounds = [], drop = H().onLog((x) => { if (x && x.group === "audio") sounds.push(x.args[0]); });
      const S = window.SkiScenarios, facts = (name, o) => H().set("toolFacts", Object.assign({}, S[name].toolFacts, o));
      const sign = () => q(cls("toolSign"), panel()), mark = () => sign().innerHTML;
      facts("Card, trail drawn");
      await wait(400);
      const black = mark();
      if (high() !== empty) say(`${tag}: the card grows from ${empty} to ${high()} px`);
      facts("Card, trail for experts");
      await wait(30);
      facts("Card, trail green and long");
      let turns = 0, was = false;
      for (const t0 = performance.now(); performance.now() - t0 < 500;) { await frames(1); const out = sign().className.includes("signOut"); if (out && !was) turns++; was = out; }
      const green = mark();
      if (turns > (on ? 1 : 0)) say(`${tag}: ${turns} turns for one stroke`);
      if (green === black || sign().className.includes("signOut")) say(`${tag}: the sign stays on the old rating`);
      if (sounds.length) say(`${tag}: ${sounds.join(" ")} while drawing`);
      facts("Card, trail not started", { built: 1 });
      await wait(200);
      if (sounds.join(" ") !== "purchase") say(`${tag}: sounds ${sounds.join(" ") || "none"} for one Create`);
      if (high() !== empty) say(`${tag}: the card does not go back to its height`);
      if (typeof drop === "function") drop();
      done.push(`${tag}: ${turns} turn(s), ${empty} px, ${sounds.join(" ")}`);
    }
    H().set("hubMotion", false);
    return { fails, done };
  }
  /** "name >card": the scenario with the trail map's card that changes the areas open. */
  async function applyScenario(fullName) {
    const name = fullName.replace(/ >card$/, "");
    const sel = document.getElementById("scenario");
    if (!window.SkiScenarios[name]) throw new Error("no scenario " + name);
    scenarioNames = [...namesOf(window.SkiScenarios[name], new Set(), 0)];
    sel.value = name; sel.onchange();
    H().set("hubOpen", true);
    await settle();
    await cardOf(/^Card, /.test(name));
    const pen = q(`${cls("mapBar")} ${cls("mapIconAct")}`);
    if (pen && !!q(cls("mapAreaCard")) !== (name !== fullName)) { pen.click(); await settle(); }   // the panel keeps its state between scenarios
  }

  // T283 (1.0.4): the pager draws dots, not "N / COUNT": its row carries the position (data-page / data-pages) and its two sides
  // (data-pager="prev" / "next"; Back is absent on page 1, the next arrow is dimmed on the last page)
  function pagerText() { const p = q(cls("pagerRow")); return p ? `${p.getAttribute("data-page")} / ${p.getAttribute("data-pages")}` : ""; }
  function pagerButton(side) { const p = q(cls("pagerRow")); return p ? q(`[data-pager="${side}"] button`, p) : null; }

  /** The pager's own counters (fit.tsx PagerStats, window.__skiPager). {} before the hub's first pass. */
  const PAGER_KEYS = ["passes", "fresh", "repages", "pagesSet", "pageSet", "rowShown", "rowHidden", "flips"];
  function pagerCounts() { const s = window.__skiPager || {}; const o = {}; for (const k of PAGER_KEYS) o[k] = s[k] || 0; return o; }
  function pagerDelta(a, b) { const o = {}; for (const k of PAGER_KEYS) o[k] = b[k] - a[k]; return o; }
  /** STEADY_ROUNDS x (every interval poll, then STEADY_FRAMES drawn frames): more than the fresh pass needs (two frames after a change). */
  const STEADY_ROUNDS = 4, STEADY_FRAMES = 3;
  /**
   * The pager oscillation gate: a settled static view must not re-page. After settle(), the polls and the fresh passes run
   * STEADY_ROUNDS more times with nothing changed. Any page-count change, shown-page change or row display write in that time is the
   * pager feeding on itself (its row in the footer changes the room it measured). Returns
   * the counter delta, or null when the view did not move.
   */
  async function steady() {
    const a = pagerCounts();
    for (let i = 0; i < STEADY_ROUNDS; i++) { runPolls(); await frames(STEADY_FRAMES); }
    const d = pagerDelta(a, pagerCounts());
    return d.pagesSet || d.pageSet || d.repages ? d : null;
  }

  /**
   * What the player sees during one action, sampled on every drawn frame for `ms`: the pager row (page / pages, "-" when not
   * drawn), whether the view slot is hidden (settling), drawn rows / all rows, the content's overflow (px), the footer's top (px: the
   * pager row is in the footer, so its top jumps when the row comes or goes) and the counters the pager kept meanwhile.
   */
  async function traceAction(label, act, ms) {
    const slotOf = () => q(cls("viewSlot"), panel());
    const sample = () => {
      const row = q(cls("pagerRow")), slot = slotOf(), c = content(), foot = q(cls("footerSlot"));
      return { pager: row ? `${row.getAttribute("data-page")}/${row.getAttribute("data-pages")}` : "-", hidden: !!slot && getComputedStyle(slot).visibility === "hidden",
        rows: slot ? `${slotRows(slot).filter((x) => x.style.display !== "none").length}/${slotRows(slot).length}` : "",
        over: c ? Math.round(c.scrollHeight - c.clientHeight) : 0, footer: foot ? Math.round(foot.getBoundingClientRect().top) : 0 };
    };
    const a = pagerCounts(), t0 = performance.now(), seq = [];
    const push = (x) => { const k = JSON.stringify(x); if (!seq.length || seq[seq.length - 1].k !== k) seq.push(Object.assign({ t: Math.round(performance.now() - t0), k }, x)); };
    push(sample());
    act();
    await new Promise((res) => { const f = () => { push(sample()); if (performance.now() - t0 < ms) requestAnimationFrame(f); else res(); }; requestAnimationFrame(f); });
    const d = pagerDelta(a, pagerCounts());
    const dedupe = (xs) => xs.filter((v, i) => i === 0 || v !== xs[i - 1]);
    let hiddenMs = 0;
    for (let i = 0; i < seq.length; i++) if (seq[i].hidden) hiddenMs += (i + 1 < seq.length ? seq[i + 1].t : ms) - seq[i].t;
    const after = await steady();
    return { action: label, pager: dedupe(seq.map((x) => x.pager)).join(">"), footer: dedupe(seq.map((x) => x.footer)).join(">"), hiddenMs: Math.round(hiddenMs),
      rows: dedupe(seq.map((x) => x.rows)).length - 1, maxOver: Math.max(...seq.map((x) => x.over)), ...d, steady: after ? "MOVES " + JSON.stringify(after) : "ok" };
  }

  /**
   * The steady gate's own fault fixture. A poll that grows and shrinks the view's first row by FIXTURE_PX on every call (a pager
   * fed by its own output) must make steady() report a move. Returns the move (null = the gate is blind).
   */
  const FIXTURE_PX = 400;
  async function pagerFixture(o) {
    gameRem();
    await applyScenario(o.scenario);
    setScale(o.fs || 1);
    await settle();
    tiles()[0].click();
    await settle();
    const slot = q(cls("viewSlot"), panel()), row = slot && slot.children[0];
    if (!row) return { blind: true, why: "no view row" };
    let on = false;
    const id = window.setInterval(() => { on = !on; row.style.paddingBottom = on ? FIXTURE_PX + "px" : ""; }, 400);
    await frames(3);
    const moved = await steady();
    window.clearInterval(id);
    row.style.paddingBottom = "";
    await settle();
    return { blind: !moved, moved };
  }

  /**
   * The top row path and its neighbors, traced (tools/test-hub-layout.js --pager-trace): every view from the one before, the
   * status line (the top row: it opens the Today card, the History view's first page) and back, each fold open and shut, the problems list,
   * the build strip open and shut, page 2 and back.
   */
  async function pagerTrace(o) {
    gameRem();
    const name = o.scenario, fs = o.fs || 1, ms = o.ms || 1200, out = [];
    await applyScenario(name);
    setScale(fs);
    await settle();
    const T = async (label, act) => { out.push(await traceAction(label, act, ms)); await settle(); };
    const n = tiles().length, statusBtn = () => q(cls("statusButton"), panel());
    for (let v = 0; v < n; v++) {
      if (tiles()[v].none) continue;
      const vb = await viewButton(v);
      if (vb) await T(`view ${v}`, () => vb.click());
      if (statusBtn()) { await T(`view ${v}: top row -> Today`, () => statusBtn().click()); await T("Today: top row -> back", () => statusBtn().click()); }
      for (let i = 0; i < Math.min(folds().length, o.folds || 3); i++) {
        await T(`view ${v}: fold ${i} open`, () => folds()[i].click());
        const f = openFolds()[0];
        if (f) await T(`view ${v}: fold ${i} shut`, () => f.click());
      }
      if (pagerButton("next")) { await T(`view ${v}: page 2`, () => pagerButton("next").click()); if (pagerButton("prev")) await T(`view ${v}: back to page 1`, () => pagerButton("prev").click()); }
    }
    if (statusBtn()) {
      tiles()[0].click(); await settle();
      await T("Overview: top row -> Today", () => statusBtn().click());
      if (q(cls("problemMoreButton"))) { await T("Today: problems list open", () => q(cls("problemMoreButton")).click()); await T("Today: problems list shut", () => q(cls("problemMoreButton")).click()); }
      const fam = familyButton("lifts") || buildTabs()[0];
      if (fam) { await T("Today: build strip open", () => fam.click()); const on = chev(); if (on) await T("Today: build strip shut", () => on.click()); }
      await T("Today: top row -> back", () => statusBtn().click());
    }
    if (!o.keepScale) setScale(1);
    return { viewport: `${window.innerWidth}x${window.innerHeight}`, scenario: name, fs, trace: out };
  }


  /**
   * r3/ui-history: the History view paged forward and back at several text scales. The game showed page 2 / 3 with the season block's header
   * and its first row alone (the rest on page 3, a page count that went from 2 to 3 after paging): the pager read a box that had shrunk
   * to the shown page as the room. Here every page must show the block whole or not at all (header and last row on the same page), and
   * the page count must read the same on every page, forward and back, at every scale.
   */
  async function historyPaging(name, v, fs0, fail, note) {
    const pageOfPager = () => { const m = /(\d+)\s*\/\s*(\d+)/.exec(pagerText()); return m ? [Number(m[1]), Number(m[2])] : [1, 1]; };
    const shown = (el) => !!el && el.style.display !== "none";
    const goTo = async (p) => {
      for (let i = 0; i < 12; i++) {
        const cur = pageOfPager()[0];
        if (cur === p) return true;
        const b = pagerButton(cur < p ? "next" : "prev");
        if (!b) return false;
        b.click();
        await settle();
      }
      return pageOfPager()[0] === p;
    };

    // Two footer states: open (the build strip, about 280 rem tall) and closed by its chevron (76 rem: the game's photo had it closed).
    // The season block (about 415 rem at text scale 1.35, 475 rem at 1.5) cannot fit a page beside the open strip above 1.25, nor beside the
    // closed one at 1.5: it may split there, but the page count must still hold still. Where it fits, it must be whole on one page.
    for (const closed of [false, true]) {
      if (closed) {
        const tb = buildTabs().find((x) => /famButtonOn/.test(x.className)) || buildTabs()[0];
        if (tb) await openTab(tb);   // a click on the open family closes the half
        const c = chev();
        if (toolEngaged()) { note("history paging, strip closed: NOT checked (a tool runs: the close ends it in C#, the mock keeps it on)"); continue; }
        if (!c || c.disabled || !footerOpen()) { note(`history paging, strip closed: NOT checked (chevron ${c ? (c.disabled ? "disabled" : "found") : "missing"}, strip ${footerOpen() ? "open" : "closed"})`); continue; }
        c.click();
        await settle();
        if (footerOpen()) { fail("history paging: the build strip chevron did not close the strip"); continue; }
        note("history paging, strip closed: checked");
      }
      for (const sc of [1, 1.1, 1.2, 1.25, 1.35, 1.5]) {
        const mustFit = sc <= (closed ? 1.35 : v === 0 ? 1.1 : 1.25);   // the Overview (view 0) shares the panel with the mountain picture
        const tag = `text scale ${sc}, strip ${closed ? "closed" : "open"}`;
        setScale(sc);
        await settle();
        // A text scale change makes the pager re-measure the row heights it cached, page by page (each row is drawn once at the new size).
        // Walk the pages until the count holds still; the count read after that must not move while paging.
        await goTo(1);
        for (let pass = 0; pass < 4; pass++) {
          // Every page of the walk must show the same count: a count that went 3, 4, 3 has left the last page undrawn at this size
          const before = pageOfPager()[1];
          let held = true;
          for (let p = 1; p <= pageOfPager()[1]; p++) { await goTo(p); held = held && pageOfPager()[1] === before; }
          await goTo(1);
          if (held && pageOfPager()[1] === before) break;
        }
        const n0 = pageOfPager()[1];
        const seq = [];
        for (let p = 1; p <= n0; p++) seq.push(p);
        for (let p = n0 - 1; p >= 1; p--) seq.push(p);
        for (const p of seq) {
          if (!(await goTo(p))) { fail(`history paging: cannot reach page ${p} of ${n0} at ${tag}`); break; }
          const [cur, n] = pageOfPager();
          if (n !== n0) { fail(`history paging: the page count went ${n0} -> ${n} on page ${cur} at ${tag}`); break; }
          const rows = Array.from(q(cls("viewSlot")).children);
          // Each keep block (pagerKeepTail row .. the row before the next one, or the last row) is drawn whole or not at all on a page
          const starts = rows.map((r, i) => (String(r.className).includes("pagerKeepTail") ? i : -1)).filter((i) => i >= 0);
          let split = false;
          starts.forEach((from, k) => {
            let li = (k + 1 < starts.length ? starts[k + 1] : rows.length) - 1;
            while (li > from && String(rows[li].className).includes("sr-pagePart_")) li--;   // the next part's name row goes with that part
            const last = rows[li];
            if (mustFit && !split && shown(rows[from]) !== shown(last)) { split = true; fail(`history paging: a keep block is split on page ${cur} / ${n} at ${tag} (block ${k + 1}: header ${shown(rows[from])}, last row ${shown(last)})`); }
          });
          if (split) break;
        }
      }
      if (closed) { const c = chev() || buildTabs()[0]; if (c && !footerOpen()) { c.click(); await settle(); } }
    }

    setScale(fs0);
    await settle();
  }

  /** One scenario at one text scale: every view, every fold, the build tabs, the overlays. */
  async function checkOne(name, fs, out) {
    await applyScenario(name);
    setScale(fs);
    await settle();
    const nViews = tiles().length;
    const touching = new Set();   // each pair of colliding texts once per scenario and scale
    const fail = (what, m) => out.fails.push(Object.assign({ scenario: name, fs, what }, m || {}));
    // An element the game cannot turn into text prints "[name/]" ("about [Pf/]" in the build card, round 39); the mock prints it so too.
    const unprinted = /\S*\s?\[[A-Za-z_$][\w$]*\/\]\S*/.exec(document.body.textContent || "");
    if (unprinted) fail(`the game cannot print this argument: "${unprinted[0]}"`);
    // r36 (docs critic 2026-12-09: the header read "Not linked to a s..."): the header's area name shows text of ours whole at text scale 1.
    // Only a name the player chose may cut there (PLAYER_NAMES: the area list and the tooltip have it whole). At 1.25 a cut is allowed: the
    // area list and the name's tooltip show the whole text. The harness drew the long text whole, Gameface did not (raw frame u4-start-c,
    // 3840 x 2160, room to spare beside it). So the budget is what the game showed: text of ours may be no wider than HEADER_SHOWN_IN_GAME,
    // measured in the same element here. A plain cut in the harness fails too.
    {
      const n = q(cls("areaNameText"), panel());
      if (n) {
        const text = (n.textContent || "").trim();
        const own = !!text && !scenarioNames.some((s) => text.includes(s));
        const over = Math.round(n.scrollWidth - n.clientWidth);
        const widthOf = (t) => {
          const c = n.cloneNode(false);
          c.textContent = t;
          Object.assign(c.style, { position: "absolute", visibility: "hidden", overflow: "visible", maxWidth: "none", width: "auto", whiteSpace: "nowrap" });
          n.parentElement.appendChild(c);
          const w = c.getBoundingClientRect().width;
          c.remove();
          return w;
        };
        const need = Math.round(widthOf(text) * 10) / 10, budget = Math.round(widthOf(HEADER_SHOWN_IN_GAME) * 10) / 10;
        out.areaNames.push({ scenario: name, fs, text, own, over, need, budget });
        if (own && fs === 1 && (over > 1 || need > budget))
          fail(`header area name at text scale 1: "${text}" is ${need} px, the game showed only ${budget} px of text there ("${HEADER_SHOWN_IN_GAME}")${over > 1 ? `, cut +${over} px here` : ""}: text of ours must fit, only a name the player chose may cut`);
      }
    }
    // A dock fact is ONE node. Gameface stacked "150 kW", "·" and "Levels the ground" (a number
    // element and two text nodes) on 3 lines over the Tram chip, where Chrome drew one line. So the harness cannot see the wrap: it fails the
    // shape instead, in every scenario with a dock (the tram base station's among them), at every text scale.
    for (const f of qa(cls("dockFact"), document)) {
      const nodes = [...f.childNodes].filter((c) => c.nodeType === 1 || (c.nodeType === 3 && (c.textContent || "").trim() !== ""));
      if (nodes.length > 1)
        fail(`dock fact "${(f.textContent || "").trim()}" holds ${nodes.length} nodes: Gameface stacks them (r116 D1); make it one text node (one LocText)`);
    }
    const rec = (view, state, m) => {
      // A Runs / Lifts view (its full list carries listAll) may scroll. It must list every row (no pager row).
      const scrolls = !!q(cls("listAll"), panel());
      out.cases.push(Object.assign({ scenario: name, fs, view, state, scrolls }, m));
      clippedText(`${name} x${fs} view ${view} ${state}`, out);
      for (const pair of tightButtons()) if (!touching.has(pair)) { touching.add(pair); fail(`buttons too close, ${pair}: view ${view} ${state}`); }
      for (const c of collisions()) {
        const pair = `${c.a}|${c.b}`;
        if (!touching.has(pair)) { touching.add(pair); fail(`"${c.a}" and "${c.b}" lie on each other (${c.px} px): view ${view} ${state}`); }
      }
      if (scrolls && q(cls("pagerRow"), panel())) fail(`pager drawn on a full-list view: view ${view} ${state}`, m);
      if (!scrolls && (!m || m.overPx > 1 || m.slackRem < MIN_SLACK_REM)) fail(`overflow: view ${view} ${state}`, m);
      if (m && !m.headerFits) fail(`header overflows: view ${view} ${state}`, m);
      // A section heading (an InfoLine header that is not a fold) is never the last drawn row of a page that has a next page: the pager keeps it
      // with its first row (a total line that ends the view is no heading, and neither is a row whose next row opens another part: Tram rides today)
      const slot = q(cls("viewSlot"), panel());
      if (slot && !scrolls) {
        const all = slotRows(slot), kids = all.filter((c) => c.style.display !== "none");
        const last = kids.slice().reverse().find((c) => c.getBoundingClientRect().height > 0);
        const under = last && all[all.indexOf(last) + 1];
        const more = last && all.slice(all.indexOf(last) + 1).some((c) => c.style.display === "none");   // rows on the next page
        const own = under && !/sr-(pagePart|divider)_/.test(String(under.className));   // the row under it is its own
        if (last && more && own && String(last.className).includes("sr-infoHeader_") && !String(last.className).includes("sr-foldRow_"))
          fail(`heading ends the page: "${(last.textContent || "").trim()}" view ${view} ${state}`, m);
        // An open building and its card (pagerHold .. the next fold, heading or marker) share a page when the block would fit on it
        const is = (c, re) => re.test(String(c.className)), high = slot.getBoundingClientRect().height;
        all.forEach((open, at) => {
          if (!is(open, /sr-pagerHold_/)) return;
          let from = at, to = at + 1;
          while (from > 0 && is(all[from - 1], /sr-(infoHeader|divider|pagePart)_/)) from--;
          while (to < all.length && !is(all[to], /sr-(foldRow|infoHeader|divider|pagePart)_/)) to++;
          const block = all.slice(from, to), off = block.filter((c) => c.style.display === "none");
          if (!off.length || off.length === block.length) return;
          off.forEach((c) => { c.style.display = ""; });
          const need = block.reduce((a, c) => { const s = getComputedStyle(c); return a + c.getBoundingClientRect().height + parseFloat(s.marginTop) + parseFloat(s.marginBottom); }, 0);
          off.forEach((c) => { c.style.display = "none"; });
          if (need <= high + 0.5) fail(`the card of "${(open.textContent || "").trim()}" is cut by the page: view ${view} ${state}`, m);
        });
      }
      // T166 (post-release round 1): the planner's plan has no scroll box of its own. An inner box scrolled here but not in game (the
      // wheel moved nothing, lift rows past the fifth were out of reach). The view scrolls as a whole (listAll). The tree controls sit above
      // the plan, so a long plan cannot push them out of view.
      const plan = q(cls("planList"), panel());
      if (plan && ["scroll", "auto"].includes(getComputedStyle(plan).overflowY)) fail(`plan list is an inner scroller (Gameface does not scroll it): view ${view} ${state}`, m);
    };
    // Every page of the shown state must fit. The function returns the pager text of page 1.
    const allPages = async (v, state) => {
      // The settled state must stay still (no re-page with nothing changed: the pager oscillation gate)
      const moved = await steady();
      if (moved) fail(`pager oscillation: view ${v} ${state} re-paged after it settled (${JSON.stringify(moved)}, pager ${pagerText() || "none"})`);
      rec(v, state, measure());
      const pt = pagerText();
      const m = /(\d+)\s*\/\s*(\d+)/.exec(pt);
      const pages = m ? Number(m[2]) : 1;
      for (let p = 1; p < pages; p++) {
        const nb = pagerButton("next");
        if (nb) nb.click();
        await settle();
        rec(v, `${state}, page ${p + 1} / ${pages}`, measure());
      }
      return pt;
    };
    // T298: after a view switch, every drawn frame must show either a hidden slot or a body that fits (before 1.1 the new rows had no
    // measured height for two frames and the pass showed ALL of them: the History tab flashed its other pages). Sampled on every animation
    // frame for 8 frames after the click, so it needs no game: the same two-frame measurement lag is modeled by the harness.
    const switchFrames = (v) => new Promise((resolve) => {
      const bad = [];
      let n = 0;
      const step = () => {
        const slot = q(cls("viewSlot"), panel());
        const m = measure();
        const hidden = slot && getComputedStyle(slot).visibility === "hidden";
        if (m && !hidden && !q(cls("listAll"), panel()) && m.overPx > 1) bad.push({ frame: n, overPx: m.overPx });
        if (++n < 8) requestAnimationFrame(step); else resolve(bad);
      };
      requestAnimationFrame(step);
    });
    for (let v = 0; v < nViews; v++) {
      // go to another view first, so the switch is a real one
      if (tiles()[v].none) continue;
      const from = await openView(v === 0 ? 1 : 0);
      if (from) fail(from);
      const button = await viewButton(v);
      if (button) button.click();
      const flash = await switchFrames(v);
      if (flash.length) fail(`a frame after the switch to view ${v} showed rows past the box (T298): ${JSON.stringify(flash.slice(0, 3))}`);
      await settle();
      const fault = viewFault(v, button);
      if (fault) { fail(fault); continue; }
      if (tiles()[v].season) out.seasonPages = (out.seasonPages || 0) + 1;
      if (!foldsTouched.has(v)) {
        await allPages(v, "first look (default folds)");
        // the open Prices fold must leave the month's result on the first page at the hub's normal size
        if (/Finances/.test(tiles()[v].textContent) && fs === 1 && window.innerWidth === 1920 && window.innerHeight === 1080) {
          tiles()[v].click();
          await settle();
          const net = qa("div", q(cls("viewSlot"), panel())).find((e) => !e.children.length && /^Net so far$/.test(e.textContent.trim()) && e.getClientRects().length);
          if (pagerNow()[0] === 1 && !net) fail("Net so far is not on the first page with the default folds");
        }
        foldsTouched.add(v);
      }
      await closeFolds();
      await settle();
      const pt = await allPages(v, "default");
      for (const c of tileCuts()) fail(`tile text cut (r31 tile fit): view ${v} ${c}`);
      // r3/ui-history (pass 2 of the Corwen playtest): the History season block must stay on one page, and paging must not change the count
      if (fs === 1 && q(cls("pagerKeepTail"))) await historyPaging(name, v, fs, fail, (t) => out.pagers.push({ scenario: name, fs, view: v, pager: t }));
      out.pagers.push({ scenario: name, fs, view: v, pager: pt || "(one page)" });
      const n = folds().length;
      for (let i = 0; i < n; i++) {
        const f = folds()[i];
        const label = f.textContent.trim().slice(0, 24);
        f.click();
        await settle();
        const fp = await allPages(v, `fold ${i} (${label})`);
        if (fp) out.pagers.push({ scenario: name, fs, view: v, pager: `fold ${i}: ${fp}` });
        await closeFolds();
        await settle();
      }
      // T299 (1.1): folds are independent. Open them ALL: each stays open (none closes another), and every page still fits.
      if (n > 1) {
        for (let i = n - 1; i >= 0; i--) { const f = folds()[i]; if (f) { f.click(); await settle(); } }   // from the last: an open fold can hold folds of its own
        const openN = openFolds().length;
        if (openN !== n) fail(`folds closed each other: ${openN} of ${n} open after opening all (view ${v}, T299)`);
        for (const f of folds().filter((x) => !/foldRowOpen/.test(x.className)).reverse()) { f.click(); await settle(); }   // the folds inside them
        const ap = await allPages(v, "all folds open");
        if (ap) out.pagers.push({ scenario: name, fs, view: v, pager: `all folds: ${ap}` });
        await closeFolds();
        await settle();
      }
    }
    // 1.1 hub life (H-C): the Today card. The status line is its button while the area has a day to show. The card is the History view's
    // first page (the status line opens History, a second click returns to the view before), so every page of it must fit like a view's.
    // The view loop above ends on History: the check starts from the first view, so the first click opens History and not the way back.
    const statusBtn = () => q(cls("statusButton"), panel());
    if (statusBtn()) {
      tiles()[0].click();
      await settle();
      statusBtn().click();
      await settle();
      if (!q(cls("todayLead"), panel())) fail("the status line button did not open the Today card");
      else {
        const tp = await allPages("today", "Today card");
        if (tp) out.pagers.push({ scenario: name, fs, view: "today", pager: tp });
      }
      if (statusBtn()) { statusBtn().click(); await settle(); }
      if (q(cls("todayLead"), panel())) fail("the Today card stayed open after a second click on the status line");
    }
    // 1.1 L3 (contract 64): a picked lift draws its context rows (Close lift, Riding / In line / Wait, the rider names). The pick is a
    // module-level focus that outlives the scenario, so the check drops it again by showing another area (HubPanel's area switch drops
    // a focused row the shown area does not list): the Not linked row when an area is shown, else a linked area. A pick that survives
    // the round trip fails the check (it would leak into the next scenario's default states).
    const NULL_SIGN = { index: 0, version: 0 };
    const shown = H().get("selectedResort") || NULL_SIGN;
    const linked = (H().get("resorts") || []).filter((r) => r && r.kind === 0 && r.sign);
    const away = (H().get("resorts") || []).length < 2 ? null : shown.index ? NULL_SIGN : (linked.length > 1 ? linked[linked.length - 1].sign : null);
    for (let v = 0; away && v < nViews; v++) {
      if (tiles()[v].none) continue;
      await openView(v);
      const lift = q('button[class*="liftFly"]', panel());
      if (!lift) continue;
      lift.click();
      await settle();
      await allPages(v, `lift picked (${lift.textContent.trim().slice(0, 24)})`);
      H().set("selectedResort", away); await settle();
      H().set("selectedResort", shown); await settle();
      if (q(cls("riderMore"), panel())) fail(`lift pick survived the area round trip: view ${v}`);
      break;
    }
    // Overlays (on the attraction's page: the Overview has a list in the place of the band): the ski-area list and the +N popover.
    await openView(tiles()[8] ? 8 : 0);
    // r31: each click finds its button again. The Not linked name button is a new element once the list is open (its Tip drops the
    // hint), so a click on the old one was lost: the list stayed open and leaked into every later scenario (it toggled each pass).
    // An overlay still open after its second click fails here, where it happens.
    const overlayOpen = () => !!q(cls("overlayCard"), panel());
    if (q(cls("areaName"))) {
      q(cls("areaName")).click(); await settle(); rec(0, "area list open", measure());
      if (q(cls("areaName"))) { q(cls("areaName")).click(); await settle(); }
      if (overlayOpen()) fail("the area list stayed open after a second click on the area name");
    }
    if (q(cls("problemMoreButton"))) {
      q(cls("problemMoreButton")).click(); await settle(); rec(0, "problems popover open", measure());
      if (q(cls("problemMoreButton"))) { q(cls("problemMoreButton")).click(); await settle(); }
      if (overlayOpen()) fail("the problems popover stayed open after a second click on its button");
    }
    // r25 hubbuild: the build half's families. The footer must not change the content's fit; the family grid and the row under it stay
    // in place across families (2026-11-07: tabs moved them once); every family draws one tile width, one slot count and one footer height
    // (T246); a running tool's dock has the tile row's height (T114: the views never re-page when a tool starts).
    const famBox = q("[data-dock]", q(cls("buildFooter")));
    const engaged = !!famBox || toolEngaged();   // a tool runs (the mock keeps it on): the dock shows in its family
    const tabTops = [];
    const tabShape = [];
    for (const b of buildTabs()) {
      await openTab(b);
      const tabName = b.textContent.trim();
      rec(0, `build family ${tabName}`, measure());
      const foot = q(cls("buildFooter"));
      const grid = q(cls("famGrid"), foot);
      const rowEl = q(cls("buildRow"), foot);
      const dock = q("[data-dock]", foot);
      const firstRow = rowEl || dock;
      if (grid) tabTops.push({ tab: tabName, y: grid.getBoundingClientRect().top, row: firstRow ? firstRow.getBoundingClientRect().top : -1 });
      const realTiles = rowEl ? qa(cls("buildTile"), rowEl) : [];
      const cells = rowEl ? qa(cls("buildCell"), rowEl) : [];
      tabShape.push({ tab: tabName, dock: !!dock, tiles: realTiles.length, slots: cells.length,
        tileW: realTiles.length ? Math.round(realTiles[0].getBoundingClientRect().width * 10) / 10 : -1,
        // spread of the family's own tile widths (px): flex shares round to whole device pixels, so 169.5 px tiles measure 169 and 170
        tileSpread: realTiles.length ? Math.round((Math.max(...realTiles.map((t) => t.getBoundingClientRect().width))
          - Math.min(...realTiles.map((t) => t.getBoundingClientRect().width))) * 10) / 10 : 0,
        rowH: firstRow ? Math.round(firstRow.getBoundingClientRect().height * 10) / 10 : -1,
        stripH: foot ? Math.round(foot.getBoundingClientRect().height * 10) / 10 : -1,
        status: qa(cls("buildStatusLine"), foot).length });
      // The dock: at most two option rows, no row wider than its box (Gameface has no wrap), no cut label at text scale 1
      if (dock) {
        const rows = qa(cls("dockRow"), dock);
        if (rows.length > 2) fail(`the dock draws ${rows.length} option rows (2 at most: the rest goes behind More options)`);
        for (const r of rows) {
          const rr = r.getBoundingClientRect();
          for (const c of Array.from(r.children)) {
            const cr = c.getBoundingClientRect();
            if (cr.right > rr.right + 1) { fail(`a dock row overflows sideways in family ${tabName}: ${(c.textContent || "").trim().slice(0, 40)}`); break; }
          }
        }
        out.liftTool.push({ scenario: name, fs, present: true, rowRem: Math.round(dock.getBoundingClientRect().height / rem()), rows: rows.length });
        // r111 (playtest 2026-12-11 P10: "More options (2)" opened two facts): a fold page holds at least one control (a button in a cell)
        const more = q(cls("dockMore"), dock);
        if (more) {
          more.click(); await settle();
          const page = q("[data-dock]", q(cls("buildFooter")));
          const ctl = page ? qa(`${cls("dockCell")} button`, page).length : 0;
          if (ctl === 0) fail(`the dock's More options page in family ${tabName} holds no control (facts never go behind the fold)`);
          const back = page ? q(cls("dockMore"), page) : null;
          if (back) { back.click(); await settle(); }
        }
      }
      // The check hovers every tile in turn. Its tooltip and the one status line must not cut.
      for (const cell of qa(cls("buildCell"), foot)) {
        cell.dispatchEvent(new MouseEvent("mouseover", { bubbles: true }));
        await frames(2);
        clippedText(`${name} x${fs} family ${tabName} hover`, out);
        for (const line of qa(cls("buildStatusLine"))) {
          const range = document.createRange();
          range.selectNodeContents(line);
          const full = Math.round(range.getBoundingClientRect().width / Math.max(1, line.clientWidth) * 100);
          if (!out.fullest[fs] || full > out.fullest[fs].full) out.fullest[fs] = { full, text: line.textContent.trim() };
        }
        cell.dispatchEvent(new MouseEvent("mouseout", { bubbles: true }));
      }
      await frames(2);
    }
    if (tabTops.length > 1) {
      const dy = Math.max(...tabTops.map((x) => x.y)) - Math.min(...tabTops.map((x) => x.y));
      const drow = Math.max(...tabTops.map((x) => x.row)) - Math.min(...tabTops.map((x) => x.row));
      if (dy > 1 || drow > 1) {
        fail(`Build family grid or the row under it moves when the family changes (${tabTops.map((x) => `${x.tab} ${Math.round(x.y)} / ${Math.round(x.row)}`).join(", ")} px)`, { tabTops });
      }
    }
    out.tabShape.push({ scenario: name, fs, tabs: tabShape });
    if (tabShape.length > 1) {
      const tilesOnly = tabShape.filter((x) => !x.dock);
      const span = (arr, k) => (arr.length ? Math.max(...arr.map((x) => x[k])) - Math.min(...arr.map((x) => x[k])) : 0);
      // T246: every family draws the same tile width and slot count; T114: the footer and the row have one height, dock or tiles
      if (span(tilesOnly, "tileW") > 1 || span(tilesOnly, "slots") > 0 || span(tabShape, "stripH") > 1 || span(tabShape, "rowH") > 1 || tabShape.some((x) => x.tileSpread > 1)) {
        fail(`Build half changes shape across families (${tabShape.map((x) => `${x.tab}: ${x.dock ? "dock" : `tile ${x.tileW} px x ${x.slots} slots`}, row ${x.rowH} px, footer ${x.stripH} px`).join("; ")})`, { tabShape });
      }
    }
    // r25: a click on the open family closes the build half; a click on a family opens it again. With a tool on, the close ends the tool
    // (C# does that; the mock keeps it), so the half stays open: not checked then.
    const onTabBtn = chev();
    if (onTabBtn && !engaged) {
      const famName = famOf(onTabBtn);
      onTabBtn.click(); await settle();
      if (footerOpen()) fail("A click on the open family did not close the build half");
      else rec(0, "build half closed", measure());
      const again = buildTabs().find((b) => famOf(b) === famName);
      if (again) { again.click(); await settle(); }
      if (!footerOpen()) fail("A click on a family did not open the build half again");
    }
    const bTab = familyButton("lodges");
    if (bTab) {
      await openTab(bTab);
      const rowEl = q(cls("buildRow"), q(cls("buildFooter")));
      const tilesN = rowEl ? qa("button", rowEl).length : 0;
      // 2026-11-06: every Lodges tile shows its whole label at text scale 1. The game cut a row of 12 to "A-f...".
      const cut = qa(cls("buildTileLabel"), q(cls("buildFooter"))).filter((l) => l.scrollWidth > l.clientWidth + 1).map((l) => l.textContent.trim());
      out.buildings.push({ scenario: name, fs, tiles: tilesN, rows: qa(cls("buildRow")).length, lodgeChips: 0, cut: cut.join(", "), caption: "" });
      if (qa(cls("buildRow")).length > 1) fail("Lodges family draws more than one tile row", { rows: qa(cls("buildRow")).length });
      if (fs === 1 && cut.length > 0) fail("Lodges family tile labels cut at text scale 1", { cut });
    }
    // The family grid: no family label cut at text scale 1
    const famCut = qa(cls("famLabel"), q(cls("famGrid"))).filter((l) => l.scrollWidth > l.clientWidth + 1).map((l) => l.textContent.trim());
    if (fs === 1 && famCut.length > 0) fail("family labels cut at text scale 1", { famCut });
    // End where prime() starts the next scenario: the Lifts family (else the first with tiles)
    const endTab = familyButton("lifts") || buildTabs()[0];
    if (endTab) await openTab(endTab);
    const liftsTile = tiles()[2];
    out.liftsTile.push({ scenario: name, fs, text: liftsTile ? liftsTile.textContent.trim() : "" });
    const band = q(cls("problems"));
    out.band.push({ scenario: name, fs, text: band ? qa(cls("problemText"), band).map((e) => e.textContent.trim()).filter(Boolean) : [] });
  }

  /**
   * Round 624 tooltip pass, at text scale 1, 1.25 and 1.5 (TIP_SCALES): in the Attraction view, every fold opened in turn, and the six
   * tiles, every row with a tooltip is hovered. Each open tooltip must keep (a) every icon key row inside its box (scrollWidth <=
   * clientWidth + 1 and its right edge inside the key; field/2026-11-09/icons2-pass B4 had 730 px in 720) and (b) every number with its
   * unit (no ASCII space between a digit and a UNIT_WORDS entry; hubRules unitNbsp). (b) also runs over the panel text of each state.
   * `units` is hubRules UNIT_WORDS, read from the source by tools/test-hub-layout.js.
   */
  const TIP_SCALES = [1, 1.25, 1.5];
  function unitGapRe(units) {
    const alt = units.map((u) => u.replace(/[/\\^$*+?.()|[\]{}]/g, "\\$&")).join("|");
    return new RegExp(`\\d[ ]+(?:${alt})(?![A-Za-z0-9²])`);
  }
  function unitSplits(root, re) {
    const bad = [];
    const walk = document.createTreeWalker(root, NodeFilter.SHOW_TEXT);
    // Adjacent text nodes are one run of text in layout ("376" + " m" from two React children), so test their joined text too.
    let n, joined = "", parent = null;
    while ((n = walk.nextNode())) {
      if (n.parentNode !== parent) { if (re.test(joined)) bad.push(joined.trim().slice(0, 80)); joined = ""; parent = n.parentNode; }
      joined += n.nodeValue;
    }
    if (re.test(joined)) bad.push(joined.trim().slice(0, 80));
    return bad;
  }
  async function tipPass(name, fs, out, units) {
    await applyScenario(name);
    setScale(fs);
    await settle();
    const re = unitGapRe(units);
    const fail = (what, m) => out.fails.push(Object.assign({ scenario: name, fs, what }, m || {}));
    const hoverAll = async (state) => {
      for (const bad of unitSplits(panel(), re)) fail(`number split from its unit in the panel (${state}): "${bad}"`);
      const targets = [...qa(`${cls("infoLine")}, ${cls("scoreRow")}, ${cls("lookMain")}`, panel()), ...tiles().filter((e) => e instanceof Element)];
      for (const el of targets) {
        el.dispatchEvent(new MouseEvent("mouseover", { bubbles: true }));
        await frames(3);
        const tip = q(".h-tip");
        if (tip) {
          out.tips.n++;
          const label = (el.textContent || "").trim().slice(0, 30);
          for (const bad of unitSplits(tip, re)) fail(`number split from its unit in the tooltip of "${label}" (${state}): "${bad}"`);
          const key = q(cls("iconKey"), tip);
          if (key) {
            out.tips.keys++;
            const kr = key.getBoundingClientRect();
            const rows = qa(":scope > " + cls("iconLine"), key);
            out.tips.keyRows = Math.max(out.tips.keyRows, rows.length);
            for (const row of rows) {
              const rr = row.getBoundingClientRect();
              const last = row.lastElementChild ? row.lastElementChild.getBoundingClientRect().right : rr.right;
              const over = Math.max(row.scrollWidth - row.clientWidth, last - kr.right);
              if (over > 1) fail(`tooltip key row overflows by ${Math.round(over)} px in the tooltip of "${label}" (${state}): "${row.textContent.trim()}"`);
            }
          }
        }
        el.dispatchEvent(new MouseEvent("mouseout", { bubbles: true }));
        await frames(1);
      }
    };
    for (const v of [0, 8]) {
      if (!tiles()[v]) continue;
      const fault = await openView(v);
      if (fault) { fail(fault); continue; }
      await closeFolds();
      await hoverAll(`view ${v}, folds closed`);
      const nFolds = folds().length;
      for (let i = 0; i < nFolds; i++) {
        await closeFolds();
        const f = folds()[i];
        if (!f) continue;
        f.click();
        await settle();
        await hoverAll(`view ${v}, fold ${i}`);
      }
      await closeFolds();
    }
  }

  /** The page now and the page count, from the pager text ("N / M"), else [1, 1]. */
  function pagerNow() { const m = /(\d+)\s*\/\s*(\d+)/.exec(pagerText()); return m ? [Number(m[1]), Number(m[2])] : [1, 1]; }
  // The pager's forward / back button: its side (data-pager, the T283 pager) when the row marks them, else the last / first button
  function pagerStep(fwd) {
    const r = q(cls("pagerRow"));
    if (!r) return null;
    if (q("[data-pager]", r)) return q(`[data-pager="${fwd ? "next" : "prev"}"] button`, r);
    const bs = qa("button", r);
    return bs.length < 2 ? null : fwd ? bs[bs.length - 1] : bs[0];
  }
  async function goToPage(p) {
    for (let i = 0; i < 12; i++) {
      const cur = pagerNow()[0];
      if (cur === p) return true;
      const b = pagerStep(cur < p);
      if (!b) return false;
      b.click();
      await settle();
    }
    return pagerNow()[0] === p;
  }

  /**
   * T284 price edges (owner harness pass, 2026-11-21: "page jumps around a lot, and the slider acts weird and disappears if I jump to
   * 0"). The Finances view with the Prices and Season pass folds open, on every page that shows a price control, with this season's plan locked and
   * not locked. On each page the pass uses the controls the player sees there, as the player does: each slider dragged to its
   * minimum, its maximum and back, every month chip clicked (one that is on too), both "Use the default" buttons. After each edit:
   *   - the view shows the same page with the same first row (the pager never moves the view under an edit),
   *   - the view has the same rows and each price block the same children (no row appears or disappears under the pointer),
   *   - the edited control did not move (1 px) and is still drawn,
   *   - a slider dragged to an end still has its thumb and takes input (a minimum stays grabbable), and the rise line at 0 says so,
   *   - nothing overflows.
   */
  /**
   * Wave 4 map case (the 2026-12-04 slot: a scroll track on the trail map at 3840 x 2160, content_gqa scrollHeight 1178 vs clientHeight
   * 1176, the legend's second row cut; not seen at 1080). Chrome resolves the vanilla Scrollable's max-height 100% against an auto
   * height as none, so a plain overflow read never sees it. The pass models what Gameface did instead (GF_SNAP below) and also fails on
   * a cut legend or count row. MAP_SCENARIOS run at every size and at text scale 1 and 1.25.
   */
  const MAP_AREA_SCENARIOS = ["whole mountain", "one area", "one area painting", "long names"].map((x) => `Trail map open, panorama, ${x}, areas (runs, lifts, problems)`);
  const MAP_SCENARIOS = ["Trail map open, Ash Flat (runs, lifts, problems)", "Trail map open, European grading, Ash Flat (runs, lifts, problems)",
    // contract 78: the toggle on Panorama (the painted view, then its first build)
    "Trail map open, panorama, Ash Flat (runs, lifts, problems)", "Trail map open, panorama painting, Ash Flat (runs, lifts, problems)",
    // r10 map-fill: the note's lines while a note shows (the panel must still fit and clip nothing)
    "Trail map open, picture saved, Ash Flat (runs, lifts, problems)", "Trail map open, picture failed, Ash Flat (runs, lifts, problems)",
    // 1.1 T355c (critique v1 M5): a terrain park's badge, which no name may cover
    "Trail map open, Ash Flat (runs, lifts, problems), terrain parks",
    // r16 (test slot 10 FAIL 2): the disc check needs key row discs at text scale 1 (the crowded summit) and the panorama number plates
    "Trail map open, crowded summit, Ash Flat (runs, lifts, problems)", "Trail map open, panorama, Corwen roads (runs, lifts, problems)",
    // a resort painted in areas: five view buttons, the painting plate, the longest names
    ...MAP_AREA_SCENARIOS, ...MAP_AREA_SCENARIOS.filter((x) => !/painting/.test(x)).map((x) => x + " >card"),
    // r17 (test slot 11, Plan at text scale 1.5: discs 2 and 4 drawn over each other, disc 6 under a name): seven close parallel trails
    "Trail map open, parallel trails, Ash Flat (runs, lifts, problems)"];
  /**
   * r11 map-fit: deliberate faults for the gate's own fixtures (tools/test-hub-layout.js --map-fixtures, and the end of every full run). Each one
   * rebuilds one of the slot 5 defects in the page, and mapPass must then FAIL with the named message. A gate that passes a fault is blind.
   *   stackEm      the stack's height in em (test slot 5 G2: Gameface resolved that em against the parent's font size, 36 rem too tall at 1.0)
   *   stackTall    the stack 3 text rows taller than its content (the same symptom as the game drew it: the panel ends two rows under Save as picture)
   *   picCentered  side by side: the picture column centers its content in a taller stack (G3: an empty strip above the chips, a band under the picture)
   *   picBand      side by side: the stack 180 px taller than the picture column's content (G3: 135 px empty under the picture at 4K)
   *   labelPast    a Plan label drawn across the picture's right edge (the cut "Lower Chicka")
   */
  /** r12: the game's top-left button row ends this far down (trailMapRules MAP_TOP_BUTTONS_REM; test-hub-rules T-map.10c holds them equal). */
  const TOP_BUTTONS_REM = 50;
  const MAP_FAULTS = {
    // r12 (test slot 7 FAIL 3): the panel's top back at y 0.12 of a tall panel's free height (its top over the game's top-left buttons)
    topOverButtons(p) { p.style.top = "20rem"; p.style.transform = "translate(0, 0)"; },
    stackEm(p) { const st = q(cls("mapStack"), p); if (st) st.style.height = "calc(500rem + 3em)"; },
    stackTall(p) { const st = q(cls("mapStack"), p); if (st) st.style.height = (st.getBoundingClientRect().height + 3 * parseFloat(getComputedStyle(st).fontSize) * 1.7) + "px"; },
    picCentered(p) { const st = q(cls("mapStack"), p), pc = st && st.firstElementChild; if (pc) { st.style.height = (st.getBoundingClientRect().height + 180) + "px"; pc.style.justifyContent = "center"; const lo = q(cls("mapPicLow"), pc); if (lo) lo.style.marginTop = "0px"; } },
    picBand(p) { const st = q(cls("mapStack"), p); if (st) st.style.height = (st.getBoundingClientRect().height + 180) + "px"; },
    labelPast(p) { const l = q(cls("mapLabelSlot"), p); if (l) l.style.left = "97%"; },
    // critique v1 M5 (the 2026-12-06 crop): a trail's name over the park badge
    labelOnPark(p) {
      const b = q(cls("mapParkBadge"), p), l = q(cls("mapLabelSlot"), p), box = l && l.offsetParent;
      if (!b || !l || !box) return;
      const br = b.getBoundingClientRect(), pr = box.getBoundingClientRect();
      l.style.left = ((br.left - pr.left) / pr.width * 100) + "%";
      l.style.top = ((br.top - pr.top) / pr.height * 100) + "%";
    },
    // slot 6 (T353c): the Save as picture note back in the stack's flow (it grew the panel and moved its top over the game's buttons)
    noteInFlow(p) { const n = q(cls("mapExportNote"), p), x = q(cls("mapExportBlock"), p); if (n && x) { n.style.position = "static"; x.appendChild(n); } },
    // r16 (test slot 10 FAIL 2): a key row disc whose width follows its digit again (the in-game oval: no fixed width, the text sets it)
    // r17 (test slot 11): a Plan disc moved onto another disc (discs 2 and 4 at text scale 1.5), and a disc painted under a later name (disc 6)
    discOnDisc(p) {
      const ds = qa(cls("mapLabelSlot"), p).filter((s) => q(cls("mapLabelDisc"), s));
      if (ds.length >= 2) { ds[1].style.left = ds[0].style.left; ds[1].style.top = ds[0].style.top; }
    },
    nameOverDisc(p) {
      const sl = qa(cls("mapLabelSlot"), p);
      const d = sl.findIndex((s, k) => q(cls("mapLabelDisc"), s) && sl.slice(k + 1).some((n) => !q(cls("mapLabelDisc"), n)));
      if (d < 0) return;
      const n = sl.slice(d + 1).find((x) => !q(cls("mapLabelDisc"), x));
      sl[d].style.left = n.style.left; sl[d].style.top = n.style.top;
    },
    discOval(p) { for (const d of qa(cls("mapDiscSwatch"), p)) { d.style.width = "auto"; d.style.paddingLeft = "0.15em"; d.style.paddingRight = "0.15em"; } },
  };
  /** r16: the classes drawn as a disc (a circle for one character) and the aspect band the disc check allows. */
  const DISC_CLASSES = ["mapDiscSwatch", "mapLabelDisc", "bandShape"];
  const DISC_ASPECT = [0.95, 1.05];
  async function mapPass(name, fs, out, fault) {
    const card = / >card$/.test(name);   // the card stands in the place of the facts
    await applyScenario(name);
    setScale(fs);
    await settle();
    if (fault) {
      const pf = qa(".h-panel").find((e) => /sr-mapPanel_/.test(String(e.className)));
      if (!MAP_FAULTS[fault]) throw new Error("unknown map fault " + fault);
      if (pf) MAP_FAULTS[fault](pf);
      await settle();
    }
    const fail = (what, m) => out.fails.push(Object.assign({ scenario: name, fs, what: "trail map: " + what }, m || {}));
    const p = qa(".h-panel").find((e) => /sr-mapPanel_/.test(String(e.className)));
    if (!p) { fail("no trail map panel"); return; }
    const scr = q(".h-pscroll", p);
    const box = scr && scr.firstElementChild;
    if (!box) { fail("no Scrollable in the map panel"); return; }
    const kids = Array.from(box.children).filter((e) => getComputedStyle(e).position !== "absolute");
    const hs = kids.map((e) => e.getBoundingClientRect().height);
    const sum = hs.reduce((x, y) => x + y, 0);
    // The Gameface model, from the slot numbers (old map at 2160, rem 2 px: 1040 + 95.6 + 40.8 = 1176.4 drew clientHeight 1176 and
    // scrollHeight 1178): Gameface snaps each in-flow box under the Scrollable to whole pixels on its own (text that overhangs a box
    // snaps with it), while the height the Scrollable's max-height resolves to keeps the unsnapped sum. So:
    //   (1) one box only: more than one box under the Scrollable can add a pixel each, and Chrome (sub-pixel layout) never shows it;
    //   (2) that box has a fixed height and clips (overflow hidden), so what is inside cannot reach the Scrollable;
    //   (3) GF_SNAP: the sum of the boxes rounded up, minus the unsnapped sum rounded down, at most 1 px (the vanilla bar shows at
    //       scrollHeight - 1 > height, index.js@638418).
    const snapped = hs.reduce((x, h) => x + Math.ceil(h - 0.001), 0);
    const client = Math.floor(sum + 0.001);
    const chromeOver = scr.scrollHeight - scr.clientHeight;
    const gfOver = snapped - client;
    const stack = kids.length === 1 ? kids[0] : null;
    const cs = stack ? getComputedStyle(stack) : null;
    const fixed = !!cs && cs.overflowY === "hidden" && /px$/.test(cs.height) && Math.abs(parseFloat(cs.height) - hs[0]) < 0.6;
    const clip = (stack || box).getBoundingClientRect();
    const rows = qa(`${cls("mapLegendRow")}, ${cls("mapMore")}`, p);
    const cut = [];
    const nameOf = (e) => (String(e.className).match(/sr-([A-Za-z]+)_/) || [])[1];
    for (const r of rows) {
      const rr = r.getBoundingClientRect();
      if (r.scrollHeight > r.clientHeight + 1) cut.push(`${nameOf(r)}: its text is taller than the line (+${r.scrollHeight - r.clientHeight} px)`);
      for (const c of Array.from(r.children)) {
        const cr = c.getBoundingClientRect();
        if (cr.bottom > rr.bottom + 0.5 || cr.top < rr.top - 0.5) cut.push(`${nameOf(r)}: "${c.textContent.trim()}" reaches past its line`);
      }
      if (rr.bottom > clip.bottom + 0.5) cut.push(`${nameOf(r)} ends ${Math.round((rr.bottom - clip.bottom) * 10) / 10} px below the map box (clipped)`);
    }
    const hdr = q(".h-panel-header", p);
    const R2 = (e) => { if (!e) return null; const r = e.getBoundingClientRect(); return [Math.round(r.top), Math.round(r.bottom)].join("-"); };
    const dbg = { p: R2(p), hdr: R2(hdr), scr: R2(scr), stack: R2(stack), fit: R2(q(cls("mapFit"), p)), frame: R2(q(cls("mapFrame"), p)), legend: R2(q(cls("mapLegend"), p)), more: R2(q(cls("mapMore"), p)), exp: R2(q(cls("mapExportButton"), p)) };
    out.maps.push({ scenario: name, fs, xsPx: stack ? parseFloat(getComputedStyle(stack).fontSize) : -1, mPx: hdr ? parseFloat(getComputedStyle(hdr).fontSize) : -1, panelPx: Math.round(p.getBoundingClientRect().height), dbg: JSON.stringify(dbg), kids: hs.map((h) => Math.round(h * 100) / 100), sum: Math.round(sum * 100) / 100, snapped, client, chromeOver, gfOver,
      slack: stack ? Math.round((clip.bottom - Math.max(...rows.map((r) => r.getBoundingClientRect().bottom))) * 10) / 10 : null });
    if (chromeOver > 1) fail(`the Scrollable overflows by ${chromeOver} px (a scroll track)`);
    if (kids.length !== 1) fail(`${kids.length} boxes under the Scrollable (Gameface snaps each one; the 2026-12-04 slot at 2160 drew 1178 px in 1176): wrap them in one fixed-height box`);
    else if (!fixed) fail(`the box under the Scrollable has no fixed height with overflow hidden (height ${cs.height}, overflow-y ${cs.overflowY})`);
    if (gfOver > 1) fail(`Gameface pixel snap: ${snapped} px of content in ${client} px (a scroll track)`);
    for (const c of cut) fail(`cut row: ${c}`);
    // P3a (T348): the view chips sit in their own row(s) above the map box (both views), whole and inside the panel, with the
    // chips' text inside each chip. T347: the panorama's compass sits inside the map box and no printed name lies under it. The
    // panorama view has the click boxes of its printed names, inside the picture, and draws no plan chips.
    const bar = q(cls("mapBar"), p);
    const mapBox = q(cls("mapBox"), p);
    if (!bar || !mapBox) { fail("no view chips row or no map box"); return; }
    const br = bar.getBoundingClientRect(), mb = mapBox.getBoundingClientRect();
    for (const row of qa(cls("mapBar"), p)) if (row.getBoundingClientRect().bottom > mb.top + 0.5) fail("a view chips row overlaps the map box");
    const chips = qa(`${cls("mapBar")} ${cls("mapViewChip")}`, p);
    const wantChips = /, areas \(/.test(name) ? 5 : 2;
    if (chips.length !== wantChips) fail(`${chips.length} view chips (want ${wantChips})`);
    for (const c of chips) {
      const cr = c.getBoundingClientRect(), rr = c.closest(cls("mapBar")).getBoundingClientRect();
      if (cr.top < rr.top - 0.5 || cr.bottom > rr.bottom + 0.5 || cr.right > rr.right + 0.5) fail(`the view chip "${c.textContent.trim()}" reaches past its row`);
      if (c.scrollWidth > c.clientWidth + 1 && !/long names/.test(name)) fail(`the view chip "${c.textContent.trim()}" cuts its word`);
    }
    // the card that changes the areas: every row, line and button inside it, and it takes exactly the facts' place
    if (card) {
      const box = q(cls("mapAreaCard"), p);
      if (!box) fail("the area card did not open");
      else {
        const b = box.getBoundingClientRect();
        for (const e of qa(`${cls("mapAreaRow")}, ${cls("mapAreaLine")}, ${cls("mapAreaButtons")} button`, box)) {
          const r = e.getBoundingClientRect();
          if (r.right > b.right + 0.5 || r.left < b.left - 0.5 || r.bottom > b.bottom + 0.5 || r.top < b.top - 0.5) fail(`the area card cuts "${e.textContent.trim()}"`);
        }
        // the whole mountain's card holds the art styles: three chips, each inside the card with its whole word
        const looks = qa(cls("mapViewChip"), box);
        const wantLooks = /whole mountain/.test(name) ? 3 : 0;
        if (looks.length !== wantLooks) fail(`${looks.length} art style chips (want ${wantLooks})`);
        for (const c of looks) {
          const r = c.getBoundingClientRect();
          if (r.right > b.right + 0.5 || r.bottom > b.bottom + 0.5 || c.scrollWidth > c.clientWidth + 1) fail(`the art style chip "${c.textContent.trim()}" is cut`);
        }
        if (qa(`${cls("mapAreaList")} button`, box).length === 0) fail("the area card lists no lift");
      }
    }
    // P3a: every legend item whole inside its row (a row never wraps, so a long map word pushes the last item out of sight)
    for (const row of qa(cls("mapLegendRow"), p)) {
      const rr = row.getBoundingClientRect();
      for (const it of qa(cls("mapLegendItem"), row)) {
        const ir = it.getBoundingClientRect();
        if (ir.right > rr.right + 0.5) fail(`legend item "${it.textContent.trim()}" reaches past its row (+${Math.round((ir.right - rr.right) * 10) / 10} px)`);
      }
    }
    // r16 (test slot 10 FAIL 2, slot 9 FAIL 3 a second time): every disc keeps its shape. The game drew the key row disc as an oval twice
    // while Chrome drew it round: Gameface did not honor its min-width (the width followed the digit, 22.4-24.4 x 29.9 px at 1080, text
    // scale 1.5). So this models Gameface: each disc is measured with min-width 0 and no transform (a diamond is a rotated square). One
    // character (or none): aspect w / h within DISC_ASPECT; more digits: a capsule, never taller than wide.
    for (const c of DISC_CLASSES) {
      for (const e of qa(cls(c), p)) {
        const keep = [e.style.minWidth, e.style.transform];
        e.style.minWidth = "0px"; e.style.transform = "none";
        const r = e.getBoundingClientRect();
        e.style.minWidth = keep[0]; e.style.transform = keep[1];
        if (r.width === 0 && r.height === 0) continue;
        const txt = e.textContent.trim(), a = r.height > 0 ? r.width / r.height : 0;
        out.discs.push({ scenario: name, fs, cls: c, w: Math.round(r.width * 10) / 10, h: Math.round(r.height * 10) / 10, txt });
        if (txt.length <= 1 ? (a < DISC_ASPECT[0] || a > DISC_ASPECT[1]) : a < DISC_ASPECT[0])
          fail(`disc ${c} "${txt}" is not round: ${Math.round(r.width * 10) / 10} x ${Math.round(r.height * 10) / 10} px (aspect ${Math.round(a * 100) / 100}, want ${DISC_ASPECT.join("-")}; Gameface model: min-width off)`);
      }
    }
    const pano = /panorama, /.test(name) && !/painting/.test(name);
    const compass = q(cls("panoCompass"), p);
    if (pano && !compass) fail("the panorama view has no compass");
    if (compass) {
      const tr = compass.getBoundingClientRect();
      if (tr.left < mb.left - 0.5 || tr.top < mb.top - 0.5 || tr.right > mb.right + 0.5 || tr.bottom > mb.bottom + 0.5) fail("the compass reaches past the map box");
      for (const e of qa(`${cls("mapSpot")}, ${cls("panoSlot")}`, p)) {
        const r = e.getBoundingClientRect();
        if (r.left < tr.right && tr.left < r.right && r.top < tr.bottom && tr.top < r.bottom) fail(`${e.textContent.trim() ? `"${e.textContent.trim()}"` : "a printed name"} lies under the compass`);
      }
    }
    if (pano && qa(cls("panoSlot"), p).length === 0) fail("the panorama view has no name to click");
    for (const e of qa(cls("panoSlot"), p)) {
      const r = e.getBoundingClientRect();
      if (r.right > mb.right + 1 || r.left < mb.left - 1 || r.bottom > mb.bottom + 1 || r.top < mb.top - 1) fail("a printed name's click box reaches past the picture");
    }
    // 1.1 T355c (critique v1 M5): no Plan name covers a terrain park's badge (placeLabels keeps parkBadgeRect free)
    for (const bd of qa(cls("mapParkBadge"), p)) {
      const b = bd.getBoundingClientRect();
      for (const sl of qa(cls("mapLabelSlot"), p)) {
        const r = sl.getBoundingClientRect();
        if (r.left < b.right - 0.5 && b.left < r.right - 0.5 && r.top < b.bottom - 0.5 && b.top < r.bottom - 0.5) fail(`the name "${sl.textContent.trim()}" covers a terrain park badge`);
      }
    }
    // r17 (test slot 11, Plan at text scale 1.5): no Plan disc covers another disc, and no name or spot height painted after a disc covers it
    // (a ringed disc sits over names by design, so it paints last: trailMapRules paintOrder). Rects of the disc plates, 0.5 px slack.
    {
      const plates = qa(`${cls("mapLabelSlot")}, ${cls("mapSpot")}`, p).map((s) => {
        const d = q(cls("mapLabelDisc"), s);
        return { el: d || s, disc: !!d, txt: (d || s).textContent.trim(), r: (d || s).getBoundingClientRect() };
      });
      const hit = (a, b) => a.left < b.right - 0.5 && b.left < a.right - 0.5 && a.top < b.bottom - 0.5 && b.top < a.bottom - 0.5;
      for (let a = 0; a < plates.length; a++) {
        if (!plates[a].disc) continue;
        for (let b = 0; b < plates.length; b++) {
          if (b === a || !hit(plates[a].r, plates[b].r)) continue;
          if (plates[b].disc && b > a) fail(`disc "${plates[b].txt}" covers disc "${plates[a].txt}"`);
          else if (!plates[b].disc && b > a) fail(`the name "${plates[b].txt}" covers disc "${plates[a].txt}" (painted after it)`);
        }
      }
    }
    if (pano && qa(cls("mapLabelSlot"), p).length > 0) fail("the panorama view draws plan chips");
    // 1.1 r9/slot3-map (test slot 3 D, G): (1) the panel fits the screen at every text scale (up to the game's top scale 1.5) and so has no
    // scroll track: the picture shrinks to fit, (2) the export button shows its whole label, (3) the frame's Trails and Lifts cells are the hub's
    // totals (Runs tile, Lifts tile), (4) Summit - Base = Vertical in the frame, and the picture's Summit and Base labels read the frame's numbers.
    const pr = p.getBoundingClientRect();
    if (pr.top < -0.5 || pr.bottom > innerHeight + 0.5) fail(`the panel (${Math.round(pr.top)} .. ${Math.round(pr.bottom)} px) does not fit the screen (${innerHeight} px)`);
    const xb = q(cls("mapExportButton"), p);
    if (xb) {
      const xr = xb.getBoundingClientRect();
      if (xb.scrollWidth > xb.clientWidth + 1) fail(`the Save as picture button cuts its label (${xb.scrollWidth} px of text in ${xb.clientWidth} px)`);
      if (xr.right > pr.right + 0.5 || xr.left < pr.left - 0.5) fail("the Save as picture button reaches past the panel");
      // r10 map-fill (test slot 4 G: the DOM measured the label 4 px wider than its box at every scale): the label sits inside the button with room
      // on both sides, and the button does not shrink below its label
      const g = document.createRange(); g.selectNodeContents(xb);
      const lr = g.getBoundingClientRect(), r4 = parseFloat(getComputedStyle(document.documentElement).fontSize) * 4;
      if (lr.left < xr.left + r4 - 0.5 || lr.right > xr.right - r4 + 0.5) fail(`the Save as picture label (${Math.round(lr.left - xr.left)} px from the left, ${Math.round(xr.right - lr.right)} px from the right edge) has less than 4 rem of room in its button`);
      if (xb.scrollWidth > xb.clientWidth) fail(`the Save as picture button's text is ${xb.scrollWidth - xb.clientWidth} px wider than its box (${xb.scrollWidth} in ${xb.clientWidth})`);
    }
    // r9/slot3-map (lead review of 7bd8c80c, the text scale 1.5 shot): the harness is the gate, never the game's fitText (its shrink is unverified):
    //  (1) no text in the stack (frame, legend, count lines, Save as picture) is clipped by a box that hides overflow, or ellipsized,
    //  (2) the stat cells do not overlap and the texts of neighbors keep a gap of 3 rem,
    //  (3) nothing reaches past the panel (the stack, every text, every row, every button),
    //  (4) the frame and the legend have no empty row and no empty band taller than one row.
    const remPx = parseFloat(getComputedStyle(document.documentElement).fontSize) || 1;
    const stackEl = stack || box;
    const sr = stackEl.getBoundingClientRect();
    const textRect = (e) => { const g = document.createRange(); g.selectNodeContents(e); return g.getBoundingClientRect(); };
    const ownText = (e) => Array.from(e.childNodes).some((n) => n.nodeType === 3 && n.textContent.trim().length > 0);
    const ownTextDeep = (e) => qa("*", e).some(ownText) || ownText(e);
    const inFit = (e) => !!e.closest(cls("mapFit"));
    const where = (e) => (nameOf(e) || e.tagName.toLowerCase());
    // r17 (test slot 11: a key row name past about 33 characters cut at text scale 1.5): a number key row's trail name is a name the player
    // chose, one fixed line with an ellipsis and the whole name in the row's tooltip (DESIGN-SYSTEM 2; test-hub-layout PLAYER_NAMES). Its box,
    // not its text, must stay inside the row (checked below with the rows).
    const NAME_CUT_OK = ["mapMoreDiscName", "mapViewName", "mapAreaText"];
    const nameCut = (e) => NAME_CUT_OK.some((c) => e.matches(cls(c)));
    for (const e of qa(cls("mapMoreDiscName"), stackEl)) {
      const er = e.getBoundingClientRect(), row = e.closest(cls("mapMoreItem")), rr = row ? row.getBoundingClientRect() : er;
      if (er.right > rr.right + 0.6 || er.left < rr.left - 0.6) fail(`the key row name box "${e.textContent.trim()}" reaches past its row`);
      if (getComputedStyle(e).textOverflow !== "ellipsis") fail(`the key row name "${e.textContent.trim()}" has no ellipsis (a long name is cut bare)`);
    }
    const texts = qa("*", stackEl).filter((e) => ownText(e) && !inFit(e) && !nameCut(e));
    let clipped = 0;
    for (const e of texts) {
      const tr = textRect(e), label = `${where(e)} "${e.textContent.trim()}"`;
      if (tr.width < 0.5) continue;
      const cs = getComputedStyle(e);
      if (cs.textOverflow === "ellipsis" && e.scrollWidth > e.clientWidth + 1) { fail(`ellipsized text: ${label}`); clipped++; }
      for (let a = e; a && a !== stackEl.parentElement; a = a.parentElement) {
        const ac = getComputedStyle(a);
        if (ac.overflowX !== "visible" || ac.overflowY !== "visible") {
          const ar = a.getBoundingClientRect();
          if (tr.right > ar.right + 0.6 || tr.left < ar.left - 0.6) { fail(`cut text: ${label} is ${Math.round((tr.right - ar.right) * 10) / 10} px past the right edge of ${where(a)} [em/char ${Math.round(tr.width / parseFloat(cs.fontSize) / e.textContent.trim().length * 100) / 100}]`); clipped++; break; }
        }
        if (a === stackEl) break;
      }
      if (tr.right > pr.right + 0.6 || tr.left < pr.left - 0.6) fail(`text past the panel edge: ${label}`);
    }
    if (sr.bottom > pr.bottom + 0.6 || sr.right > pr.right + 0.6 || sr.left < pr.left - 0.6) fail(`the stack (${Math.round(sr.left)}..${Math.round(sr.right)} x ${Math.round(sr.top)}..${Math.round(sr.bottom)}) reaches past the panel (${Math.round(pr.right)} x ${Math.round(pr.bottom)}): clipped or a scroll track in game`);
    for (const e of qa(`${cls("mapStatRow")}, ${cls("mapLegendRow")}, ${cls("mapMoreItem")}, ${cls("mapExportRow")}, ${cls("mapExportNote")}, ${cls("mapExportButton")}`, stackEl)) {
      const r = e.getBoundingClientRect();
      if (r.right > pr.right + 0.6 || r.bottom > pr.bottom + 0.6 || r.bottom > sr.bottom + 0.6 || r.left < pr.left - 0.6) fail(`${where(e)} reaches past the panel (right ${Math.round(r.right)} of ${Math.round(pr.right)}, bottom ${Math.round(r.bottom)} of ${Math.round(pr.bottom)})`);
    }
    // (2) the stat cells, row by row
    for (const rowEl of qa(cls("mapStatRow"), stackEl)) {
      const cells = qa(cls("mapStat"), rowEl);
      for (let i = 0; i < cells.length; i++) {
        const ci = cells[i].getBoundingClientRect();
        const ti = qa("*", cells[i]).filter(ownText).map(textRect);
        const right = ti.length ? Math.max(...ti.map((r) => r.right)) : ci.left;
        if (ti.length < 2) fail(`a stat cell lacks its value or its label (${cells[i].textContent.trim()})`);
        if (i + 1 < cells.length) {
          const cn = cells[i + 1].getBoundingClientRect();
          if (ci.right > cn.left + 0.5) fail(`stat cells overlap: "${cells[i].textContent.trim()}" and "${cells[i + 1].textContent.trim()}"`);
          const tn = qa("*", cells[i + 1]).filter(ownText).map(textRect);
          const left = tn.length ? Math.min(...tn.map((r) => r.left)) : cn.left;
          if (left - right < remPx * 3 - 0.5) fail(`stat texts too close (${Math.round((left - right) / remPx * 10) / 10} rem): "${cells[i].textContent.trim()}" and "${cells[i + 1].textContent.trim()}"`);
        }
      }
    }
    // (4) empty rows and bands
    const rowH = parseFloat(getComputedStyle(stackEl).fontSize) * 1.7;
    for (const e of qa(`${cls("mapLegendRow")}, ${cls("mapStatRow")}`, stackEl)) if (!ownTextDeep(e)) fail(`an empty ${where(e)}`);
    for (const c of [q(cls("mapFrame"), stackEl), q(cls("mapLegend"), stackEl)]) {
      if (!c) continue;
      const cr = c.getBoundingClientRect();
      const last = Math.max(...qa("*", c).filter(ownText).map((e) => textRect(e).bottom));
      if (cr.bottom - last > rowH + 0.5) fail(`an empty band of ${Math.round(cr.bottom - last)} px under the last text of ${where(c)} (more than one row, ${Math.round(rowH)} px)`);
    }
    // r10 map-fill (test slot 4 G): (a) the picture fills its frame: no letterbox bar at the sides, the frame is as wide as its column, (b) no empty band
    // under the last content of a column (the Save as picture rows, or the picture) taller than one row. A note's reserved lines are not a band.
    const fitEl = q(cls("mapFit"), stackEl);
    if (fitEl) {
      const fr = fitEl.getBoundingClientRect();
      const colEl = fitEl.parentElement.getBoundingClientRect();
      if (Math.abs(fr.width - mb.width) > 1.5) fail(`letterbox bars: the picture is ${Math.round(mb.width)} px wide in a frame of ${Math.round(fr.width)} px`);
      if (Math.abs(fr.height - mb.height) > 1.5) fail(`letterbox bars: the picture is ${Math.round(mb.height)} px tall in a frame of ${Math.round(fr.height)} px`);
      if (Math.abs(fr.width - colEl.width) > 1.5) fail(`the picture's frame (${Math.round(fr.width)} px) is not as wide as its column (${Math.round(colEl.width)} px)`);
    }
    // r10 map-fill review: (a) the content keeps the same inset from the panel's left and right edges (within 2 px, at least 8 rem), so no flush
    // edge and no dark strip on one side, (b) the lowest control keeps 3 rem from the panel's bottom edge (rounded corners), (c) no button box
    // crosses the stack box (not only its text).
    {
      const edge = [fitEl, q(cls("mapFrame"), stackEl), q(cls("mapLegend"), stackEl), q(cls("mapExportRow"), stackEl), q(cls("mapExportButton"), stackEl)].filter(Boolean).map((e) => e.getBoundingClientRect());
      const inL = Math.min(...edge.map((r) => r.left)) - pr.left, inR = pr.right - Math.max(...edge.map((r) => r.right));
      if (Math.abs(inL - inR) > 2) fail(`the content's left inset (${Math.round(inL * 10) / 10} px) and right inset (${Math.round(inR * 10) / 10} px) differ by more than 2 px`);
      if (inL < remPx * 8 - 0.5) fail(`the content sits ${Math.round(inL * 10) / 10} px from the panel's left edge (less than 8 rem)`);
      const low = Math.max(...edge.map((r) => r.bottom));
      if (pr.bottom - low < remPx * 3 - 0.5) fail(`the lowest control ends ${Math.round((pr.bottom - low) * 10) / 10} px above the panel's bottom edge (less than 3 rem)`);
      for (const b of qa(cls("mapExportButton"), stackEl)) {
        const br = b.getBoundingClientRect();
        if (br.bottom > sr.bottom + 0.6 || br.top < sr.top - 0.6 || br.right > sr.right + 0.6 || br.left < sr.left - 0.6) fail(`a button box (${Math.round(br.left)}..${Math.round(br.right)} x ${Math.round(br.top)}..${Math.round(br.bottom)}) crosses the stack box (${Math.round(sr.left)}..${Math.round(sr.right)} x ${Math.round(sr.top)}..${Math.round(sr.bottom)})`);
      }
    }
    const cols = Array.from(stackEl.children);
    const sideBySide = cols.length > 1 && Math.abs(cols[0].getBoundingClientRect().top - cols[1].getBoundingClientRect().top) < 1;
    // r11 map-fit (test slot 5 G2, G3; the gate passed both, see the lesson at the end of this block):
    //  (a) the stack's height has no em unit (Gameface resolved it against the parent's font size: 36 rem too tall at text scale 1.0, a gap of two
    //      rows under Save as picture; Chrome resolves it against the stack's own font, so only this static check and the fixtures see it),
    //  (b) the stack ends within 8 rem of its lowest content, the taller column's (4 rem of slack and the pixel snap; a one-line note under its
    //      two-line box adds a row). The old bound was one text row per column, 20 px at 1080, and the game's two rows slipped under it with the
    //      harness's own error in them,
    //  (c) the view chips start at the stack's top (the picture column does not center: an empty strip above the chips),
    //  (d) side by side: the picture's own band (to the next block in its column, or to the stack's bottom) is at most one text row,
    //  (e) every Plan label sits wholly inside the picture (a name cut at the picture's right edge).
    if (stack && /[0-9.]em\b/.test(stack.style.height)) fail(`the stack's inline height "${stack.style.height}" has an em unit: Gameface resolves it against the parent's font size (test slot 5 G2: 36 rem too tall at text scale 1.0). Use rem only (trailMapRules mapStackHeightCss)`);
    if (br.top - sr.top > remPx + 0.5) fail(`the view chips start ${Math.round(br.top - sr.top)} px under the stack's top (the picture column must start at the top: an empty strip above the chips)`);
    if (sideBySide && fitEl) {
      const fb = fitEl.getBoundingClientRect().bottom, lowEl = q(cls("mapPicLow"), stackEl);
      const below = lowEl ? lowEl.getBoundingClientRect().top : sr.bottom;
      // while a note shows, the Save as picture block grows by the note's two lines in ONE column (placement is decided without a note, so a note never
      // moves a block): the other column may then be that much shorter
      const noteRoom = q(cls("mapExportNote"), stackEl) ? rowH * 2 : 0;
      if (below - fb > rowH + noteRoom + 0.5) fail(`an empty band of ${Math.round(below - fb)} px under the picture (more than one row, ${Math.round(rowH)} px): the two columns are too unequal, move a block under the picture`);
    }
    // r12 (test slot 7 FAIL 3: at 4K, Plan, text scale 1.5 the panel's top, 44 rem, covered the game's third top-left button, our hub button):
    // the panel's top stays under the game's top-left button row (MAP_TOP_BUTTONS_REM; trailMapRules mapInitialY)
    {
      const top = p.getBoundingClientRect().top / remPx;
      if (top < TOP_BUTTONS_REM - 0.05) fail(`top-left buttons: the panel's top is ${Math.round(top * 10) / 10} rem, over the game's top-left button row (it ends ${TOP_BUTTONS_REM} rem down)`);
    }
    // slot 6 (T353c, test slot 6: at 4K, Plan, text scale 1.5 the note covered the game's third top-left button): the note is a plate over
    // the picture, out of the flow: (a) inside the picture's frame, (b) not cut, (c) the panel keeps its box with the note hidden (its height and
    // its top: the note never moves the panel)
    const noteEl = q(cls("mapExportNote"), p);
    if (noteEl) {
      const nr = noteEl.getBoundingClientRect(), fr = (fitEl || mapBox).getBoundingClientRect();
      if (nr.left < fr.left - 0.5 || nr.right > fr.right + 0.5 || nr.top < fr.top - 0.5 || nr.bottom > fr.bottom + 0.5)
        fail(`the Save as picture note (${Math.round(nr.left)}..${Math.round(nr.right)} x ${Math.round(nr.top)}..${Math.round(nr.bottom)}) is not a plate inside the picture (${Math.round(fr.left)}..${Math.round(fr.right)} x ${Math.round(fr.top)}..${Math.round(fr.bottom)})`);
      if (noteEl.scrollHeight > noteEl.clientHeight + 1 || noteEl.scrollWidth > noteEl.clientWidth + 1) fail(`the Save as picture note cuts its text (${noteEl.scrollWidth} x ${noteEl.scrollHeight} px in ${noteEl.clientWidth} x ${noteEl.clientHeight})`);
      const pa = p.getBoundingClientRect(), sa = sr.height;
      const disp = noteEl.style.display;
      noteEl.style.display = "none";
      await settle();
      const pb = p.getBoundingClientRect(), sb = stackEl.getBoundingClientRect().height;
      noteEl.style.display = disp;
      await settle();
      if (Math.abs(pa.height - pb.height) > 0.5 || Math.abs(pa.top - pb.top) > 0.5 || Math.abs(sa - sb) > 0.5)
        fail(`the Save as picture note changes the panel (height ${Math.round(pb.height)} -> ${Math.round(pa.height)} px, top ${Math.round(pb.top)} -> ${Math.round(pa.top)} px): it must not take room in the stack`);
    }
    // T353c: every place badge row (the SVG polygons of the badges) lies inside the picture
    for (const g of qa(`${cls("mapBadges")} polygon`, mapBox)) {
      const r = g.getBoundingClientRect();
      if (r.width > 0 && (r.right > mb.right + 0.5 || r.left < mb.left - 0.5 || r.bottom > mb.bottom + 0.5 || r.top < mb.top - 0.5)) { fail("a place badge reaches past the picture"); break; }
    }
    if (!/panorama, /.test(name) || /painting/.test(name)) {
      for (const slot of qa(cls("mapLabelSlot"), p)) {
        const b = slot.firstElementChild;
        if (!b) continue;
        const r = b.getBoundingClientRect();
        if (r.right > mb.right + 0.5 || r.left < mb.left - 0.5 || r.bottom > mb.bottom + 0.5 || r.top < mb.top - 0.5) {
          fail(`the label "${b.textContent.trim()}" is cut at the picture's edge (${Math.round(r.left - mb.left)}..${Math.round(r.right - mb.left)} of 0..${Math.round(mb.width)} px)`);
        }
      }
    }
    const colBands = [];
    for (const col of sideBySide ? cols : cols.slice(-1)) {
      const cr = col.getBoundingClientRect();
      const bottoms = qa("*", col).filter((e) => (ownText(e) && textRect(e).width > 0.5) || /mapFit_/.test(String(e.className))).map((e) => (/mapFit_/.test(String(e.className)) ? e.getBoundingClientRect() : textRect(e)).bottom);
      if (!bottoms.length) continue;
      const bandPx = sr.bottom - Math.max(...bottoms);
      colBands.push(bandPx);
      const noteShown = !!q(cls("mapExportNote"), stackEl);
      if (bandPx > rowH + 0.5 && !noteShown) fail(`an empty band of ${Math.round(bandPx)} px under the last content of the ${where(col)} column (more than one row, ${Math.round(rowH)} px)`);
      if (cr.height > sr.height + 1) fail(`the ${where(col)} column (${Math.round(cr.height)} px) is taller than the stack (${Math.round(sr.height)} px)`);
    }
    if (colBands.length) {
      const tight = remPx * 8 + (q(cls("mapExportNote"), stackEl) ? rowH : 0);
      if (Math.min(...colBands) > tight + 0.5) fail(`the stack ends ${Math.round(Math.min(...colBands))} px under its lowest content (more than ${Math.round(tight / remPx)} rem: the panel ends rows below Save as picture, test slot 5 G2)`);
    }
    const sel = H().get("selectedResort");
    const row = (H().get("resorts") || []).find((r) => r.sign && sel && r.sign.index === sel.index);
    const lv = (H().get("resortLive") || []).find((l) => l.sign && sel && l.sign.index === sel.index);
    const cellOf = (word) => {
      for (const c of qa(cls("mapStat"), p)) {
        const lab = q(cls("mapStatLabel"), c), val = q(cls("mapStatValue"), c);
        if (lab && val && lab.textContent.trim().toLowerCase() === word) return val.textContent.trim();
      }
      return null;
    };
    const num = (s) => { const m = String(s || "").replace(/,/g, "").match(/-?[0-9]+([.][0-9]+)?/); return m ? parseFloat(m[0]) : NaN; };
    if (!card && row && row.runs > 0) {
      const tr = cellOf("trails"), lf = cellOf("lifts");
      if (tr === null || num(tr) !== row.runs - (row.catTracks | 0)) fail(`the Trails cell reads "${tr}", the hub counts ${row.runs - (row.catTracks | 0)} trails`);
      const lifts = Math.max(row.liftRows | 0, lv && lv.liftsComplete >= 0 ? lv.liftsComplete : 0);
      if (lf === null || num(lf) !== lifts) fail(`the Lifts cell reads "${lf}", the hub's lift total is ${lifts}`);
      const s = num(cellOf("summit")), b = num(cellOf("base")), v = num(cellOf("vertical"));
      if (![s, b, v].every(Number.isFinite)) fail(`the Summit, Base and Vertical cells are not all numbers (${cellOf("summit")}, ${cellOf("base")}, ${cellOf("vertical")})`);
      else {
        if (Math.abs(s - b - v) > 1.5) fail(`Summit ${s} - Base ${b} is not Vertical ${v}`);
      }
    }
  }

  const EDGE_SCENARIOS = ["Ash Flat (runs, lifts, problems)"];
  async function edgePass(name, fs, out) {
    await applyScenario(name);
    setScale(fs);
    await settle();
    const fail = (what, m) => out.fails.push(Object.assign({ scenario: name, fs, what: "price edges: " + what }, m || {}));
    const money = tiles().findIndex((b) => /Finances/.test(b.textContent));
    if (money < 0) { fail("no Finances tile"); return; }
    tiles()[money].click();
    await settle();
    await closeFolds();
    for (const re of [/^Prices/, /^Season pass/]) {
      const f = folds().find((e) => re.test(e.textContent.trim()));
      if (!f) { fail(`no fold ${re}`); return; }
      f.click();
      await settle();
    }
    const sign = H().get("selectedResort");
    const setLive = (patch) => H().set("resortLive", (H().get("resortLive") || []).map((l) => (l.sign && sign && l.sign.index === sign.index ? Object.assign({}, l, patch) : l)));
    const api = window["cs2/api"];
    const slot = () => q(cls("viewSlot"));
    const shownRow = (el) => { const s = slot(); let r = el; while (r && r.parentElement !== s) r = r.parentElement; return r && r.style.display !== "none" ? r : null; };
    const snap = () => {
      const rows = Array.from(slot().children);
      const blocks = qa(cls("priceBlock"), slot());
      return { rows, first: rows.find((r) => r.style.display !== "none") || null, page: pagerNow().join("/"),
        kids: blocks.map((b) => b.children.length).join("/") };
    };
    const label = (el) => (el.textContent || "").trim().slice(0, 30);
    let steps = 0;
    const check = async (what, el, act, after) => {
      const s0 = snap();
      const top0 = el.getBoundingClientRect().top;
      await act();
      await settle();
      steps++;
      const s1 = snap();
      const tag = `${what} (page ${s0.page})`;
      if (s1.page !== s0.page) fail(`the page changed ${s0.page} -> ${s1.page} after ${tag}`);
      else if (s1.first !== s0.first) fail(`the page's first row changed ("${s0.first ? label(s0.first) : "-"}" -> "${s1.first ? label(s1.first) : "-"}") after ${tag}`);
      if (s1.rows.length !== s0.rows.length || s1.rows.some((r, i) => r !== s0.rows[i])) fail(`the view rows changed (${s0.rows.length} -> ${s1.rows.length}) after ${tag}`);
      if (s1.kids !== s0.kids) fail(`a price block changed its rows (${s0.kids} -> ${s1.kids}) after ${tag}`);
      if (!el.isConnected || !shownRow(el)) fail(`the edited control is gone after ${tag}`);
      else if (Math.abs(el.getBoundingClientRect().top - top0) > 1) fail(`the edited control moved ${Math.round(el.getBoundingClientRect().top - top0)} px after ${tag}`);
      const m = measure();
      if (!m || m.overPx > 1) fail(`overflow after ${tag}`, m);
      if (after) after(tag);
    };
    const drag = async (sl, frac) => {
      const hit = q(cls("sliderHit"), sl), tr = q(cls("sliderTrack"), sl).getBoundingClientRect();
      const x = tr.left + frac * tr.width, y = tr.top + tr.height / 2;
      hit.dispatchEvent(new MouseEvent("mousedown", { bubbles: true, cancelable: true, button: 0, clientX: x, clientY: y }));
      await frames(1);
      document.dispatchEvent(new MouseEvent("mouseup", { bubbles: true, button: 0, clientX: x, clientY: y }));
    };
    const live = () => (H().get("resortLive") || []).find((l) => l.sign && sign && l.sign.index === sign.index) || {};
    const grabbable = (sl, tag) => {
      if (/sliderOff_/.test(q(cls("slider"), sl) ? q(cls("slider"), sl).className : sl.className)) fail(`a slider is disabled at its end after ${tag}`);
      if (!q(cls("sliderThumb"), sl)) fail(`a slider lost its thumb after ${tag}`);
    };
    // the controls of the shown page, in screen order: [kind, element]
    const controls = () => {
      const s = slot();
      const sl = qa(cls("sliderHit"), s).map((h) => h.parentElement).filter((e) => shownRow(e));
      const chips = qa(cls("monthChip"), s).filter((e) => shownRow(e));
      const defs = qa(cls("priceDefault"), s).filter((b) => shownRow(b));
      return { sl, chips, defs };
    };
    for (const locked of [true, false]) {
      setLive({ planLocked: locked });
      api.trigger("skiResort", "setAreaUseDefault", sign, 1);
      api.trigger("skiResort", "setAreaUseDefault", sign, 2);
      api.trigger("skiResort", "setAreaUseDefault", sign, 3);
      await settle();
      const pages = pagerNow()[1];
      for (let p = 1; p <= pages; p++) {
        if (!(await goToPage(p))) { fail(`cannot reach page ${p} / ${pages}`); continue; }
        const state = `${locked ? "locked" : "not locked"}, page ${p}`;
        const { sl, chips, defs } = controls();
        if (!sl.length && !chips.length) continue;
        out.edges.push({ scenario: name, fs, state, sliders: sl.length, chips: chips.length, defaults: defs.length });
        // sliders: in screen order (the ticket, the early pass price, the rise, then the lesson price): min, max, then a middle stop
        for (let k = 0; k < sl.length; k++) {
          const el = controls().sl[k];
          if (!el) { fail(`slider ${k + 1} is gone (${state})`); break; }
          for (const [f, what] of [[0, "min"], [1, "max"], [0.3, "middle"]]) {
            await check(`slider ${k + 1} to its ${what} (${state})`, el, () => drag(el, f), (tag) => {
              if (f !== 0.3) grabbable(el, tag);
              const l = live();
              if (k === 2 && f === 0 && l.passNextRisePct === 0 && !/No price rise/.test(slot().textContent)) fail(`a 0 % rise does not say "No price rise" after ${tag}`);
            });
          }
        }
        // the month chips: each one clicked, in strip order (on ones included); then the plan goes back to the default
        for (let k = 0; k < chips.length; k++) {
          const el = controls().chips[k];
          if (!el) { fail(`month chip ${k + 1} is gone (${state})`); break; }
          await check(`month chip ${k + 1} "${label(el)}" (${state})`, el, async () => { el.click(); });
        }
        // the "Use the default" buttons, after an edit made each value the area's own
        api.trigger("skiResort", "setAreaTicket", sign, 85);
        api.trigger("skiResort", "setAreaPassRise", sign, 20);
        api.trigger("skiResort", "setAreaLesson", sign, 100);
        await settle();
        for (let k = 0; k < controls().defs.length; k++) {
          const el = controls().defs[k];
          await check(`"Use the default" ${k + 1} (${state})`, el, async () => { el.click(); });
        }
      }
    }
    setLive({ planLocked: true });
    api.trigger("skiResort", "setAreaUseDefault", sign, 1);
    api.trigger("skiResort", "setAreaUseDefault", sign, 2);
    api.trigger("skiResort", "setAreaUseDefault", sign, 3);
    await settle();
    if (steps === 0) fail("no price control found on any page");
    await closeFolds();
  }

  /** The cards beside the game's selected-info panel (src/hub/SideCard.tsx), with the longest words each one has. */
  const CARD_SCENARIOS = ["Ash Flat, skier card on a lift", "Ash Flat, skier card after a load, long names", "Ash Flat, skier card, little known",
    "Ash Flat, building card, lodge", "Ash Flat, building card, patrol", "Ash Flat, building card, grooming shed", "Ash Flat, building card, ski bus, four buses",
    "Ash Flat, building card, ski bus, full, people left", "Ash Flat, building card, ski bus, no bus 4", "Ash Flat, building card, ski bus, no bus 7", "Ash Flat, skier card, waiting for the ski bus",
   
    "Ash Flat, snow report card", "Ash Flat, building card, cannot pay", "Ash Flat, building card, used as a lodge",
    "Ash Flat, building card, used, too far", "Ash Flat, building card, hotel", "Ash Flat, building card, hotel, outlines on", "Ash Flat, building card, too far"];
  /** The game's panel: alone, with a scroll bar, behind the family list, behind the stops of a transit line, and as tall as it gets. */
  const CARD_PANELS = [["alone", { side: "" }], ["scroll bar", { side: "", scroll: true }], ["family list", { side: "household" }], ["family list, scroll bar", { side: "household", scroll: true }],
    ["line stops", { side: "line" }], ["family list, tall panel", { side: "household", rows: 20 }]];

  /** The game shows no list beside a Welcome Sign: nobody lives there and no line stops there. */
  const cardPanels = (name) => (/snow report/.test(name) ? CARD_PANELS.filter(([, v]) => !v.side) : CARD_PANELS);

  /**
   * No card may cover the game's panel, the list beside it or the hub, and none may cut its own words (a name the player chose may be cut).
   * Then the list goes and comes back with the same person selected, and the card must follow. opts.fault: the card stays at the stylesheet's
   * place, and the pass must fail.
   */
  async function cardPass(opts) {
    const out = { cases: 0, places: [], fails: [] };
    gameRem();
    const names = new Set(opts.playerNames || []);
    const side = document.getElementById("side");
    side.style.display = "none"; document.getElementById("stage").style.left = "0px";
    const fault = document.createElement("style");
    if (opts.fault) { fault.textContent = cls("busCard") + " { left: calc(18rem + 400rem * (0.33333 + var(--fontScale) / 1.5)) !important; top: 60rem !important; }"; document.head.appendChild(fault); }
    for (const name of CARD_SCENARIOS) for (const fs of opts.scales) {
      await applyScenario(name);
      setScale(fs);
      const check = (what) => {
        const u = rem(), fail = (m) => out.fails.push({ scenario: name + ", " + what, fs, what: "side card: " + m });
        out.cases++;
        const card = qa(cls("busCard")).find((e) => e.getBoundingClientRect().width > 0);
        if (!card || getComputedStyle(card).visibility !== "visible") { fail("no card drawn"); return; }
        const c = card.getBoundingClientRect(), game = q(".selected-info-panel_gG8").getBoundingClientRect();
        const over = (r) => Math.min(c.right, r.right) - Math.max(c.left, r.left) > 0.5 && Math.min(c.bottom, r.bottom) - Math.max(c.top, r.top) > 0.5;
        for (const p of qa("#h-selected .panel_YqS")) if (over(p.getBoundingClientRect())) fail(`covers the game's ${p.className.split(" ")[1]}`);
        const hub = panel();
        for (const part of hub ? qa(":scope > div", hub) : []) if (over(part.getBoundingClientRect())) { fail("lies under the hub"); break; }   // the small panel leaves the top free
        const right = Math.abs(c.left - game.right - 6 * u) < 1, under = Math.abs(c.top - game.bottom - 6 * u) < 1 && Math.abs(c.left - game.left) < 1;
        if (!right && !under) fail(`stands neither beside nor under the panel (left ${c.left}, top ${c.top}; panel right ${game.right}, bottom ${game.bottom})`);
        if (c.right > window.innerWidth || c.bottom > window.innerHeight) fail("runs off the screen");
        for (const e of qa("*", card)) {
          const text = (e.textContent || "").trim(), klass = (String(e.className).match(/sr-([A-Za-z0-9]+)_/) || [])[1];
          if (!text || e.children.length > 0 || names.has(klass)) continue;
          const slack = klass === "pickerLabel" ? 0.1 * e.clientWidth : 1;   // the game shrinks a tier's name to its box (coh-font-fit-mode)
          if (getComputedStyle(e).overflowX !== "visible" && e.scrollWidth > e.clientWidth + slack) fail(`cuts "${text}" (+${e.scrollWidth - e.clientWidth} px)`);
          const r = document.createRange(); r.selectNodeContents(e);
          if (r.getBoundingClientRect().right > c.right + 0.5) fail(`"${text}" runs out of the box`);
        }
        out.places.push(`${name.replace("Ash Flat, ", "")}, ${what}, fs ${fs}: ${right ? "beside" : under ? "under" : "?"}, ${Math.round(c.width / u)} rem`);
      };
      for (const [what, v] of cardPanels(name)) {
        H().set("selectedPanel", v);
        await settle(); await frames(8); await settle();
        check(what);
      }
      if (cardPanels(name) !== CARD_PANELS) { H().set("selectedPanel", null); continue; }
      H().set("selectedPanel", { side: "household" });
      await settle(); await frames(8); await settle();
      const list = q("#h-selected .sidebar_fgt"), row = list.parentElement;
      list.remove(); await settle(); check("the list goes");
      row.insertBefore(list, row.firstChild); await settle(); check("the list comes back");
      H().set("selectedPanel", null);
    }
    fault.remove();
    setScale(1);
    side.style.display = ""; document.getElementById("stage").style.left = "";
    return out;
  }

  /** The scenarios the check runs and those the tooltip pass runs, each in report order. */
  function checkScenarios() { return Object.keys(window.SkiScenarios).filter((n) => /Ash Flat \(runs|Big resort|Field case|^r25 dock|season report$|^Guide, (the sign stands|a lift without power|all built, no snow|the first skier)|^Overview, avalanche morning(, no patrol|, quiet)?$|^Overview, snow load|^Overview, (winter day|no mountain picture|long texts|new ski area|three areas|news)/.test(n)); }
  function tipScenarios() { return Object.keys(window.SkiScenarios).filter((n) => /^Ash Flat \(runs|^Ash Flat, no black run open$|^Ash Flat, no ski school$|^Field case/.test(n)); }

  /**
   * opts: scenarios (names, default checkScenarios(), none when `edges` is given), edges (names: the T284 price edge pass, edgePass,
   * at `scales`), scales (default [1, 1.25]), units (hubRules UNIT_WORDS: runs the tooltip pass
   * after the check), tipScenarios (default tipScenarios()), tipScales (default TIP_SCALES), keepScale (leave the last text scale set,
   * as a serial run does between its units), fixedSettle (the old fixed waits). tools/test-hub-layout.js runs one scenario x text scale
   * of the check or of the tooltip pass per call, on several pages at once, and merges the results in this order.
   */
  async function run(opts) {
    const o = opts || {};
    fixedSettle = !!o.fixedSettle;
    gameRem();
    const t0 = performance.now(), s0 = Object.assign({}, stats);
    const out = { viewport: `${window.innerWidth}x${window.innerHeight}`, remPx: 0, cases: [], fails: [], pagers: [], edges: [], maps: [], discs: [], buildings: [], liftsTile: [], band: [], liftTool: [], tabShape: [], areaNames: [], clipped: {}, fullest: {} };
    out.remPx = Math.round(rem() * 1000) / 1000;
    const names = o.scenarios || (o.edges || o.maps ? [] : checkScenarios());
    for (const name of names) for (const fs of o.scales || SCALES) {
      try { await checkOne(name, fs, out); } catch (e) { out.fails.push({ scenario: name, fs, what: "exception: " + (e && e.message || e) }); }
    }
    for (const name of o.edges || []) for (const fs of o.scales || SCALES) {
      try { await edgePass(name, fs, out); } catch (e) { out.fails.push({ scenario: name, fs, what: "price edges exception: " + (e && e.message || e) }); }
    }
    for (const name of o.maps || []) for (const fs of o.scales || SCALES) {
      try { await mapPass(name, fs, out, o.mapFault); } catch (e) { out.fails.push({ scenario: name, fs, what: "trail map exception: " + (e && e.message || e) }); }
    }
    out.tips = { n: 0, keys: 0, keyRows: 0, scenarios: [] };
    if (o.units && o.units.length) {
      const tipNames = o.tipScenarios || tipScenarios();
      out.tips.scenarios = tipNames;
      for (const name of tipNames) for (const fs of o.tipScales || TIP_SCALES) {
        try { await tipPass(name, fs, out, o.units); } catch (e) { out.fails.push({ scenario: name, fs, what: "tooltip pass exception: " + (e && e.message || e) }); }
      }
    }
    if (!o.keepScale) setScale(1);
    out.ok = out.fails.length === 0;
    out.maxOverRem = out.cases.reduce((m, c) => Math.max(m, c.overRem || 0), 0);
    out.minSlackRem = out.cases.reduce((m, c) => Math.min(m, c.slackRem == null ? m : c.slackRem), 1e9);
    out.timing = { ms: Math.round(performance.now() - t0), settles: stats.settles - s0.settles, frames: stats.frames - s0.frames, capped: stats.capped - s0.capped, lastCapped: stats.capped > s0.capped ? stats.lastCapped : "" };
    return out;
  }

  /**
   * The state a finished checkOne leaves the hub in: the Attraction view, the footer open on the Lifts family (else the first family
   * with tiles). In a serial run every scenario but the first starts from it. A sharded run's page that begins mid-list calls this
   * first, so each scenario starts as it would in the serial run.
   */
  async function prime(name, fs) {
    fixedSettle = false;
    gameRem();
    await applyScenario(name);
    if (fs !== undefined) { setScale(fs); await settle(); }
    const t = tiles();
    if (t[0]) { t[0].click(); await settle(); }
    const last = familyButton("lifts") || buildTabs()[0];   // r25: where checkOne ends
    if (last) await openTab(last);
    return true;
  }

  /** One state for a screenshot (see the header). */
  async function shot(p) {
    gameRem();
    if (p.get("scenario")) await applyScenario(p.get("scenario"));
    setScale(Number(p.get("fs") || 1));
    await settle();
    if (p.get("hub") === "0") { H().set("hubOpen", false); await settle(); }   // a card without the hub
    if (p.get("view")) {
      const want = Number(p.get("view")), v = want === 8 && !tiles()[8] ? 0 : want;   // Not linked: its Overview is the old first page
      const why = tiles()[v] && !tiles()[v].none ? await openView(v) : "this scenario has no such view";
      if (why) throw new Error(`view ${v}: ${why}`);
    }
    if (p.get("tab")) { const b = familyButton(p.get("tab")); if (b) await openTab(b); }   // r25: a family (data-family) or an old tab name
    if (p.get("fold")) { const f = folds()[Number(p.get("fold"))]; if (f) { f.click(); await settle(); } }
    // 1.1 hub life: open folds by their text (foldText, a regex; every match; "a;;b" opens a first, then b inside it), or every fold of the view (allFolds), and the Today card.
    for (const part of (p.get("foldText") || "").split(";;").filter(Boolean)) { const re = new RegExp(part, "i"); for (const f of folds().filter((x) => re.test(x.textContent) && !/foldRowOpen/.test(x.className))) { f.click(); await settle(); } }
    if (p.get("allFolds")) { const n = folds().length; for (let i = 0; i < n; i++) { const f = folds()[i]; if (f && !/foldRowOpen/.test(f.className)) { f.click(); await settle(); } } }
    if (p.get("today")) { const b = q(cls("statusButton"), panel()); if (b) { b.click(); await settle(); } }
    if (p.get("page")) { for (let i = 1; i < Number(p.get("page")); i++) { const b = pagerButton("next"); if (b) { b.click(); await settle(); } } }
    if (p.get("areas")) { const b = q(cls("areaName")); if (b) { b.click(); await settle(); } }
    if (p.get("problems")) { const b = q(cls("problemMoreButton")); if (b) { b.click(); await settle(); } }
    if (p.get("mapEdit")) {   // the trail map's area card (the pen); 2 = also the areas of its first lift
      const b = q(cls("mapIconAct")); if (b) { b.click(); await settle(); }
      if (Number(p.get("mapEdit")) > 1) { const l = q(`${cls("mapAreaList")} ${cls("mapAreaPick")}`); if (l) { l.click(); await settle(); } }
    }
    if (p.get("selPanel")) { H().set("selectedPanel", { alone: { side: "" }, tall: { side: "household", rows: 20 } }[p.get("selPanel")] || { side: p.get("selPanel") }); await settle(); await frames(8); await settle(); }
    if (p.get("back")) {   // the player closed the hub and comes back: the numbers rose meanwhile (seenRules.ts)
      H().set("hubOpen", false); await settle();
      const up = { guestsThisMonth: 169, netMonth: 12650, attraction: 2, incomeMonth: 8400, costsMonth: 2100 };
      H().set("resortLive", H().get("resortLive").map((l) => { const o = Object.assign({}, l); for (const k in up) if (o[k] >= 0) o[k] += up[k]; return o; }));
      H().set("hubOpen", true); await settle(); await wait(700);
    }
    if (p.get("free")) {   // debug aid, never in the check: let the panel grow to show what the Scrollable hid
      const pn = panel(); pn.style.maxHeight = "none"; pn.style.height = "auto";
    }
    // Frame the panel: hide the harness side bar so a screenshot shows only the "game viewport".
    if (p.get("clean")) { const s = document.getElementById("side"); if (s) s.style.display = "none"; document.getElementById("stage").style.left = "0px"; await settle(); }
    const m = measure();
    document.body.setAttribute("data-shot-ready", JSON.stringify(m));
  }

  async function boot() {
    const p = new URLSearchParams(location.search);
    try {
      if (p.get("layout")) {
        const res = await run();
        const pre = document.createElement("pre");
        pre.id = "layout-result";
        pre.textContent = JSON.stringify(res);
        document.body.appendChild(pre);
      } else if (p.get("scenario") || p.get("view") || p.get("fs")) {
        await shot(p);
      }
    } catch (e) {
      const pre = document.createElement("pre");
      pre.id = "layout-result";
      pre.textContent = JSON.stringify({ ok: false, fails: [{ what: "exception: " + (e && e.message || e) }] });
      document.body.appendChild(pre);
    }
  }

  window.SkiLayout = { run, cardPass, toolCardPass, openCardPass, editPass, motionPass, prime, pagerTrace, pagerFixture, checkScenarios, tipScenarios, edgeScenarios: () => EDGE_SCENARIOS.slice(), mapScenarios: () => MAP_SCENARIOS.slice(), TIP_SCALES, boot, shot, shrinkTexts, collisions, tileCuts, measure, setScale, stats };
})();
