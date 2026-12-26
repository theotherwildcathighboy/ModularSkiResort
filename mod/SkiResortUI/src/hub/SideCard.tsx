/*
 * src/hub/SideCard.tsx - the box of every card beside the game's selected-info panel (skier, Ski Bus, merge, staff, snow report).
 * The game puts a second panel left of its own for a household or a transit line and moves its own to the right, and a scroll bar makes
 * it wider. So the box stands where that panel really ends (hubRules.sideCardPlace), not where it should.
 * Measured on the first frames after the card appears or the selection changes, then every POLL_MS while a card is up. Never every frame.
 */
import { useValue } from "cs2/api";
import { selectedInfo } from "cs2/bindings";
import { useLayoutEffect, useRef, useState } from "react";
import type { CSSProperties, ReactNode } from "react";
import { lengthPx } from "./fit";
import styles from "./hub.module.scss";
import { sideCardPlace, type SideBox, type SidePlace } from "./hubRules";
import { fontScale } from "./layoutReport";
import { cx } from "./parts";

const FIRST_FRAMES = 6;   // the game's panel may be drawn a frame or two after the card
const POLL_MS = 250;      // a relative clicked, a scroll bar, a text scale, the hub dragged
// By the start of the class name: the hash behind it changes with a game update. The row around both panels has the same start.
const GAME_PANEL = "[class*=\"selected-info-panel_\"]";
const HUB_PANEL = "[class*=\"sr-panel_\"]";

function drawnBoxes(selector: string): SideBox[] {
  const out: SideBox[] = [];
  const all = document.querySelectorAll(selector);
  for (let i = 0; i < all.length; i++) {
    const r = all[i].getBoundingClientRect();
    if (r.width > 0 && r.height > 0) out.push({ left: r.left, top: r.top, right: r.right, bottom: r.bottom });
  }
  return out;
}

/** The game's panel: the last match (the row comes before the panel inside it), its right edge the farthest of all. */
function gamePanel(): SideBox | null {
  const all = drawnBoxes(GAME_PANEL);
  if (all.length === 0) return null;
  const last = all[all.length - 1];
  return { left: last.left, top: last.top, right: Math.max(...all.map((b) => b.right)), bottom: last.bottom };
}

/** The hub as it is drawn: while a tool runs its box stays full height and only the header, the numbers and the build half show at its foot. */
function hubPanel(): SideBox | null {
  const parts = drawnBoxes(`${HUB_PANEL} > div`);
  if (parts.length === 0) return null;
  return { left: Math.min(...parts.map((b) => b.left)), top: Math.min(...parts.map((b) => b.top)),
    right: Math.max(...parts.map((b) => b.right)), bottom: Math.max(...parts.map((b) => b.bottom)) };
}

function same(a: SidePlace | null | undefined, b: SidePlace): boolean {
  const near = (x: number | null, y: number | null): boolean => x === y || (x !== null && y !== null && Math.abs(x - y) < 0.5);
  return !!a && near(a.left, b.left) && near(a.top, b.top) && near(a.maxWidth, b.maxWidth);
}

/** `minRem`: the narrowest box in which the card's own words fit, at text scale 1 and what each + 1 of scale adds. */
export function SideCard({ className, minRem, children }: { className?: string; minRem: readonly [number, number]; children: ReactNode }): JSX.Element {
  const ref = useRef<HTMLDivElement>(null);
  const selected = useValue(selectedInfo.selectedEntity$);
  // undefined: not measured yet (hidden); null: no panel found, the stylesheet's place
  const [place, setPlace] = useState<SidePlace | null | undefined>(undefined);
  const key = `${selected?.index}:${selected?.version}`;
  const [minBase, minGrow] = minRem;
  useLayoutEffect(() => {
    let frame = 0, raf = 0;
    const measure = (last: boolean): void => {
      let next: SidePlace | null = null;
      try {
        const el = ref.current;
        const root = el?.parentElement?.getBoundingClientRect();
        const panel = gamePanel();
        if (el && root && panel) {
          const rem = lengthPx("1rem");
          const scale = parseFloat(fontScale()) || 1;
          next = sideCardPlace(panel, hubPanel(), { left: root.left, top: root.top, right: root.right, bottom: root.bottom },
            el.getBoundingClientRect().height, (minBase + minGrow * (scale - 1)) * rem, rem);
        }
      } catch { /* not measured: the stylesheet's place */ }
      const found = next;
      if (found) setPlace((was) => (same(was, found) ? was : found));
      else if (last) setPlace((was) => (was === undefined ? null : was));
    };
    const step = (): void => {
      frame++;
      measure(frame >= FIRST_FRAMES);
      if (frame < FIRST_FRAMES) raf = window.requestAnimationFrame(step);
    };
    step();
    const poll = window.setInterval(() => measure(true), POLL_MS);
    return () => { window.cancelAnimationFrame(raf); window.clearInterval(poll); };
  }, [key, minBase, minGrow]);
  const style: CSSProperties = {};
  if (place === undefined) style.visibility = "hidden";
  else if (place) {
    style.left = `${place.left}px`;
    if (place.top !== null) style.top = `${place.top}px`;
    if (place.maxWidth !== null) style.maxWidth = `${place.maxWidth}px`;
  }
  return <div ref={ref} className={cx(styles.busCard, className)} style={style}>{children}</div>;
}
