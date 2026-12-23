/*
 * harness/mockups/panorama-edit.js - a mock-up of the trail map's area edits: the pen beside the view buttons opens a card in the place of the
 * facts, with the area's name, its picture, its view and its lifts. The page loads it with ?parts=<name>&print=1 (parts-<name>-print.json, which
 * tests/PanoramaBatch --parts --print --harness writes); &edit=1 opens the card, &edit=2 also the area list of the first lift.
 * The controls wear the hub's own classes; nothing here is in the shipped bundle.
 */
"use strict";
(function () {
  const q = new URLSearchParams(location.search);
  let j = null, open = Number(q.get("edit")) || 0, listAt = open > 1 ? 0 : -1, card = null, cardOf = "", drop = null;
  const names = {}, off = {}, lifts = [];

  /** The built class of a name in hub.module.scss. */
  const found = {};
  function cls(...list) {
    return list.map((n) => {
      if (!(n in found)) {
        found[n] = "";
        for (const s of document.styleSheets) {
          let rules = [];
          try { rules = [...s.cssRules]; } catch { continue; }
          for (const r of rules) {
            const m = r.selectorText && r.selectorText.match(new RegExp(`\\.((?:sr-)?${n}_[\\w-]+)`));
            if (m) { found[n] = m[1]; break; }
          }
          if (found[n]) break;
        }
      }
      return found[n];
    }).join(" ");
  }

  function el(tag, className, style, ...kids) {
    const e = document.createElement(tag);
    e.className = className || "";
    Object.assign(e.style, style || {});
    kids.forEach((k) => e.append(k));
    return e;
  }

  const glyph = (src, size) => el("div", "", { width: size, height: size, flexShrink: "0", backgroundColor: "currentColor", webkitMaskImage: `url(${src})`, webkitMaskSize: "contain", webkitMaskRepeat: "no-repeat", webkitMaskPosition: "center" });
  const row = (label, ...kids) => el("div", "", { display: "flex", alignItems: "center", minHeight: "calc(28rem * var(--fontScale))" },
    el("div", "", { width: "calc(50rem * var(--fontScale))", flexShrink: "0", color: "var(--hubTextDim)" }, label), ...kids);
  function button(text, onClick) {
    const save = [...document.querySelectorAll("button")].find((b) => b.textContent === "Save as picture");
    const b = el("button", save ? save.className : "", {}, text);
    b.addEventListener("click", onClick);
    return b;
  }
  function arrow(src) {
    const b = el("button", cls("headerButton"), { display: "flex", alignItems: "center", justifyContent: "center", padding: "0", border: "0", background: "none", color: "var(--accentColorNormal)" });
    b.append(glyph(src, "calc(14rem * var(--fontScale))"));
    return b;
  }

  const DIRS = ["North", "Northeast", "East", "Southeast", "South", "Southwest", "West", "Northwest"];
  const areaName = (k) => names[k] || j.views[k + 1].name;
  const again = () => { cardOf = ""; window.SkiPanoramaParts.repaint(); };

  function build(part) {
    const wide = !document.querySelector('[class*="mapStackSbs"]');   // side by side with the picture the card is one column, else two
    const c = el("div", "", { position: "absolute", left: "0", right: "0", top: "0", boxSizing: "border-box", display: "flex", flexDirection: wide ? "row" : "column", padding: "6rem 8rem 8rem 8rem", backgroundColor: "var(--hubShade)", color: "var(--normalTextColor)", fontSize: "var(--fontSizeXS)" });
    const own = el("div", "", { display: "flex", flexDirection: "column", flexShrink: "0", width: wide ? "218rem" : "100%", marginRight: wide ? "14rem" : "0" }), theirs = el("div", "", { display: "flex", flexDirection: "column", flexGrow: "1", minWidth: "0" });
    c.append(own, theirs);
    const input = el("input", cls("renameInput"), { flexGrow: "1" });
    input.value = areaName(part);
    input.addEventListener("change", () => { names[part] = input.value.trim(); again(); });
    input.style.minWidth = "0";
    own.append(row("Name", input));

    own.append(row("View", arrow("/Media/Glyphs/ThickStrokeArrowLeft.svg"),
      el("div", "", { width: "calc(74rem * var(--fontScale))", textAlign: "center" }, DIRS[Math.round(j.views[part + 1].azDeg / 45) % 8]), arrow("/Media/Glyphs/ThickStrokeArrowRight.svg")));

    const box = el("div", cls("checkBox") + (off[part] ? "" : " " + cls("checkBoxOn")), {});
    if (!off[part]) box.append(glyph("/Media/Glyphs/Checkmark.svg", "0.8em"));
    const check = el("button", cls("toggleAct"), { border: "0" }, box, el("div", cls("toggleLabel"), {}, "Picture"));
    check.addEventListener("click", () => { off[part] = !off[part]; again(); });
    own.append(row("Poster", check));

    theirs.append(el("div", "", { marginTop: wide ? "0" : "4rem", paddingRight: "6rem", minHeight: "calc(22rem * var(--fontScale))", alignItems: "center", color: "var(--hubTextDim)", display: "flex", justifyContent: "space-between" }, el("div", "", {}, "Lift"), el("div", "", {}, "Area")));
    const list = el("div", "", { display: "flex", flexDirection: "column", overflowY: "auto", maxHeight: `calc(22rem * var(--fontScale) * ${wide ? 7 : 5.5})` });
    lifts.filter((l) => l.at === part || l.to === part).forEach((l, i) => {
      const both = l.at !== l.to, pick = el("button", cls("toggleAct"), { border: "0", marginRight: "0", flexShrink: "1", minWidth: "0" }, el("div", "", { overflow: "hidden", textOverflow: "ellipsis" }, both ? `${areaName(l.at)}, ${areaName(l.to)}` : areaName(l.at)), glyph("/Media/Glyphs/StrokeArrowDown.svg", "0.9em"));
      pick.lastChild.style.marginLeft = "4rem";
      pick.addEventListener("click", () => { listAt = listAt === i ? -1 : i; again(); });
      list.append(el("div", "", { display: "flex", alignItems: "center", justifyContent: "space-between", whiteSpace: "nowrap", minHeight: "calc(22rem * var(--fontScale))", flexShrink: "0" }, el("div", "", { flexShrink: "0", marginRight: "8rem" }, l.name), pick));
      if (listAt !== i) return;
      const menu = el("div", "", { position: "absolute", right: "8rem", display: "flex", flexDirection: "column", padding: "4rem", zIndex: "5", borderRadius: "3rem", backgroundColor: "rgb(24, 33, 45)", border: "1rem solid var(--hubTextDim)" });
      j.views.slice(1).forEach((v, k) => {
        const on = !both && l.at === k, o = el("button", cls("toggleAct"), { border: "0", marginRight: "0", backgroundColor: on ? "var(--selectedColor)" : "" }, areaName(k));
        o.addEventListener("click", () => { l.at = l.to = k; listAt = -1; again(); });
        menu.append(o);
      });
      c.append(menu);
      drop = () => { menu.style.top = `${pick.getBoundingClientRect().bottom - c.getBoundingClientRect().top + 2}px`; };
    });
    theirs.append(list);
    const reset = button("Reset all areas", () => { Object.keys(names).forEach((k) => delete names[k]); Object.keys(off).forEach((k) => delete off[k]); lifts.length = 0; lifts.push(...j.lifts.map((l) => ({ ...l }))); listAt = -1; again(); });
    const done = button("Done", () => { open = 0; again(); });
    (wide ? own : c).append(el("div", "", { display: "flex", justifyContent: "space-between", marginTop: wide ? "auto" : "8rem" }, reset, done));
    return c;
  }

  /** The split by difficulty under the color bar, and the captured area's own figures. */
  function percents() {
    const bar = document.querySelector('[class*="mapShare_"]');
    if (!bar) return;
    const cells = [...document.querySelectorAll('[class*="mapStatValue"]')];
    j.stats.forEach((v, i) => { if (v && cells[i] && cells[i].textContent !== v) cells[i].textContent = v; });
    const segs = [...bar.children], shown = j.percents.map((p, i) => ({ p, s: j.shapes[i] })).filter((x) => x.p > 0);
    const color = ["#4caf50", "#3a78dc", "#101014", "#101014"];
    if (segs.length === shown.length && segs.every((s, i) => s.style.flexGrow === String(shown[i].p) && s.textContent === "")) return void 0;
    if (document.querySelector("[data-pct]")) return void 0;
    const mine = el("div", bar.className, {}, ...shown.map((x, i) => el("div", segs[0].className, { flexGrow: String(x.p), flexBasis: "0", backgroundColor: color[i] })));
    const text = el("div", "", { display: "flex", marginTop: "2rem" }, ...shown.map((x, i) => el("div", "", { flexGrow: String(x.p), flexBasis: "0", display: "flex", alignItems: "center", justifyContent: "center", whiteSpace: "nowrap", fontWeight: "bold" },
      ...Array.from({ length: i === 3 ? 2 : 1 }, () => el("div", "", { width: "0.65em", height: "0.65em", marginRight: "0.3em", flexShrink: "0", backgroundColor: color[i], borderRadius: i === 0 ? "50%" : "0", transform: i > 1 ? "rotate(45deg) scale(0.85)" : "" })), `${x.p}%`)));
    mine.setAttribute("data-pct", "1");
    bar.style.display = "none";
    bar.after(mine, text);
  }

  window.SkiPanoramaEdit = {
    /** What the percent row adds to the panel's height (side by side the facts have room). */
    extra() { const p = document.querySelector("[data-pct]"), s = document.querySelector('[class*="mapStackSbs"]'); return p && !s ? p.nextSibling.offsetHeight + 2 : 0; },
    facts(json) { j = json; lifts.push(...json.lifts.map((l) => ({ ...l }))); },
    paint(bar, shown, chip) {
      if (!j) return;
      percents();
      bar.querySelectorAll("[data-part]").forEach((c) => {
        const k = Number(c.getAttribute("data-part")), l = c.querySelector('[class*="pickerLabel"]');
        if (k > 0 && l.textContent !== areaName(k - 1)) l.textContent = areaName(k - 1);
      });
      let pen = bar.querySelector("[data-pen]");
      if (!pen) {
        pen = arrow("/Media/Glyphs/Pen.svg");
        pen.setAttribute("data-pen", "1");
        pen.style.marginLeft = "auto";
        pen.addEventListener("click", () => { open = open ? 0 : 1; again(); });
        bar.append(pen);
      }
      if (pen !== bar.lastChild) bar.append(pen);
      pen.style.visibility = shown > 0 ? "" : "hidden";
      const col = document.querySelector('[class*="mapFactsCol"]'), facts = col && [...col.children].filter((c) => c !== card && !c.textContent.includes("Save as picture")), want = open && shown > 0 ? `${shown}` : "";
      if (!facts || !facts.length) return;
      if (cardOf === want && (!want || card.isConnected)) return;
      if (card) card.remove();
      card = null;
      cardOf = want;
      facts.forEach((f) => { f.style.visibility = want ? "hidden" : ""; });   // the facts keep their room, so the panel keeps its size
      if (want) {
        card = build(shown - 1);
        card.style.minHeight = `${facts.reduce((h, f) => h + f.offsetHeight, 0)}px`;
        col.style.position = "relative";
        col.append(card);
        if (drop) drop();
        drop = null;
      }
    },
  };
})();
