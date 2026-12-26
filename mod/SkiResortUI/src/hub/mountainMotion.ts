/*
 * src/hub/mountainMotion.ts - the chairs of the Overview's mountain in motion, and the snow that falls over it. The one place of the hub that moves something for longer than
 * 0.7 s (test-hub-rules T-motion): a chair that goes shows a lift that runs. Each second every moving chair gets the place it has a second
 * later and a linear transition to it, so nothing runs per frame and React draws nothing. A lift that stops keeps its chairs where they are, and a
 * page that opens again finds them where it left them.
 */
import { chairAt, chairStyle, flakeAt, sideOf } from "./mountainRules";
import type { Flake, Rope } from "./mountainRules";

const STEP_MS = 1000;
/** The way takes a quarter longer than the step, so a late timer never lets a chair stand. The chair is a quarter step behind the clock. */
const GLIDE_MS = 1250, LAG_MS = GLIDE_MS - STEP_MS;

export interface MovingLift {
  rope: Rope;
  /** seconds for one way */
  wayS: number;
  tram: boolean;
  chairs: { el: HTMLElement | null; turn: number }[];
}

/** One lift's clock: the whole ways its rope has turned. It stands while the lift stands. */
interface Clock { turned: number; runs: boolean }

/** Moves the chairs of `lifts` from now on. `run` tells it which lifts go now, `stop` ends it. */
export function moveChairs(lifts: readonly MovingLift[], clocks: Map<string, Clock>, keys: readonly string[]): { run: (moves: readonly boolean[]) => void; stop: () => void } {
  let at = Date.now();
  const clockOf = (i: number): Clock => {
    let c = clocks.get(keys[i]);
    if (!c) { c = { turned: at / 1000 / lifts[i].wayS % 2, runs: false }; clocks.set(keys[i], c); }
    return c;
  };
  /** The clocks up to now. A lift that starts or stops does it at this moment. */
  const pass = (): void => {
    const now = Date.now(), s = Math.max(0, now - at) / 1000;
    at = now;
    lifts.forEach((l, i) => { const c = clockOf(i); if (c.runs) c.turned = (c.turned + s / l.wayS) % 2; });
  };
  const place = (i: number, aheadMs: number, glide: boolean): void => {
    const l = lifts[i], turned = clockOf(i).turned;
    l.chairs.forEach((c, k) => {
      if (!c.el) return;
      const here = chairAt(l.rope, turned + c.turn, sideOf(l.tram, k));
      const p = aheadMs === 0 ? here : chairAt(l.rope, turned + c.turn + aheadMs / 1000 / l.wayS, sideOf(l.tram, k));
      c.el.style.transition = glide ? `transform ${GLIDE_MS}ms linear` : "none";
      c.el.style.transform = chairStyle(p.x, p.y);
      c.el.style.opacity = here.seen && p.seen ? "1" : "0";
    });
  };
  lifts.forEach((_, i) => place(i, 0, false));
  const timer = window.setInterval(() => {
    pass();
    lifts.forEach((_, i) => { if (clockOf(i).runs) place(i, STEP_MS, true); });
  }, STEP_MS);
  return {
    run: (moves) => {
      pass();
      lifts.forEach((l, i) => {
        const c = clockOf(i), runs = !!moves[i];
        if (c.runs === runs) return;
        c.runs = runs;
        if (!runs) c.turned = (c.turned + 2 - LAG_MS / 1000 / l.wayS) % 2;   // where the chair is seen, not where its clock is
        place(i, runs ? STEP_MS : 0, runs);
      });
    },
    stop: () => { window.clearInterval(timer); pass(); lifts.forEach((_, i) => { clockOf(i).runs = false; }); },
  };
}

/** Lets the flakes fall from now on, one glide of STEP_MS after the other as the chairs. Returns its end. clock keeps the seconds they fell, so a paused game holds them. */
export function fallSnow(flakes: readonly Flake[], els: readonly (HTMLElement | null)[], clock: { s: number }): () => void {
  const from = Date.now() - 1000 * clock.s;
  const place = (): void => {
    const s = (Date.now() - from) / 1000;
    flakes.forEach((f, i) => {
      const el = els[i];
      if (!el) return;
      const here = f.at + s / f.s, next = here + STEP_MS / 1000 / f.s, over = Math.floor(next) > Math.floor(here);
      const p = flakeAt(f, over ? Math.ceil(here) : next);   // a flake at the foot waits at the top for its next way
      el.style.transition = over ? "none" : `transform ${STEP_MS}ms linear`;
      el.style.transform = chairStyle(p.x, p.y);
    });
  };
  flakes.forEach((f, i) => { const el = els[i], p = flakeAt(f, f.at + clock.s / f.s); if (el) { el.style.transition = "none"; el.style.transform = chairStyle(p.x, p.y); } });
  const timer = window.setInterval(place, STEP_MS);
  return () => { window.clearInterval(timer); clock.s = (Date.now() - from) / 1000; };
}
