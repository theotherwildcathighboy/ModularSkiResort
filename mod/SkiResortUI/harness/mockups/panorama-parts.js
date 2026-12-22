/*
 * harness/mockups/panorama-parts.js - a mock-up of the trail map's view buttons for a resort in parts: "Whole mountain" and one button per
 * part beside "Plan". The page loads it with ?parts=<name>: harness/dumps/parts-<name>.json and its pictures, which
 * tests/PanoramaBatch --parts --harness writes (the game's own painting and overlay). &part=<k> opens view k (0 = the whole mountain).
 * The buttons are copies of the panel's own chips, so the look is the panel's; nothing here is in the shipped bundle.
 */
"use strict";
(function () {
  const BASE = "Trail map open, panorama, Ash Flat (runs, lifts, problems)", NAME = "Trail map open, panorama in parts (mock-up)";
  let views = [], shown = 0, chipOff = "", chipOn = "", stackBase = "", stackSet = "";

  const bar = () => document.querySelector('[class*="mapBar"]');

  function stateOf(k) {
    const v = views[k];
    return { view: 1, pano: `/harness/dumps/${v.image}`, panoState: 2, panoAzDeg: v.azDeg, panoLines: v.panoLines, panoSpots: v.panoSpots,
      panoPlaces: v.panoPlaces, numbersOn: true };
  }

  /** The buttons take a second row where one is too narrow for the words (text scale 1.5); the panel grows by it. */
  function rows(b) {
    const chips = [...b.children].filter((c) => c.style.display !== "none"), stack = document.querySelector('[class*="mapStack"]');
    const one = chips[0].offsetHeight;
    b.style.flexWrap = "wrap";
    b.style.height = "auto";
    chips.forEach((c) => { c.style.flexShrink = "0"; c.style.marginBottom = "4rem"; });
    b.style.marginBottom = "2rem";
    if (stack.style.height !== stackSet) stackBase = stack.style.height;
    stackSet = `calc(${stackBase} + ${b.offsetHeight - one}px)`;
    if (stack.style.height !== stackSet) stack.style.height = stackSet;
    stackSet = stack.style.height;
  }

  function paint() {
    const b = bar();
    if (!b || b.children.length < 2) return;
    const own = [...b.children].filter((c) => !c.hasAttribute("data-part"));
    if (!chipOff) {
      const plan = own[0].className.split(" "), pano = own[1].className.split(" ");
      const extra = pano.filter((c) => !plan.includes(c)), on = extra.filter((c) => /pickerChipOn/.test(c));
      chipOn = pano.join(" ");
      chipOff = pano.filter((c) => !on.includes(c)).join(" ");
    }
    own.slice(1).forEach((c) => { c.style.display = "none"; });
    views.forEach((v, k) => {
      let c = b.querySelector(`[data-part="${k}"]`);
      if (!c) {
        c = own[1].cloneNode(true);
        c.style.display = "";
        c.setAttribute("data-part", String(k));
        c.querySelector('[class*="pickerLabel"]').textContent = v.name;
        c.addEventListener("click", () => { shown = k; window.SkiHarness.set("trailMap", Object.assign({}, window.SkiHarness.get("trailMap"), stateOf(k))); paint(); });
        b.appendChild(c);
      }
      const want = k === shown ? chipOn : chipOff;
      if (c.className !== want) c.className = want;
    });
    rows(b);
  }

  window.SkiPanoramaParts = {
    NAME,
    async load(name, part) {
      const j = await (await fetch(`/harness/dumps/parts-${name}.json`)).json();
      views = j.views;
      shown = Math.max(0, Math.min(views.length - 1, part | 0));
      const base = window.SkiScenarios[BASE];
      const resorts = base.resorts.map((r, i) => (i === 0 ? Object.assign({}, r, { name: "Old Tappan", runs: j.trails, liftRows: j.lifts }) : r));
      window.SkiScenarios[NAME] = Object.assign({}, base, { resorts, trailMap: Object.assign({}, base.trailMap, { trails: [], more: 0 }, stateOf(shown)) });
      const sel = document.getElementById("scenario"), o = document.createElement("option");
      o.value = o.textContent = NAME;   // the page lists the scenarios before this one exists
      sel.appendChild(o);
      new MutationObserver(paint).observe(document.body, { childList: true, subtree: true });
    },
  };
})();
