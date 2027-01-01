/*
 * src/hub/CardRow.tsx - the one way a list opens a card: in place, under the row of its thing, one background for both and the fold arrow on the row.
 * CardButtons is the last row of such a card. Trails, lifts and buildings all use them.
 * useOpenCard keeps the list still in the two views that scroll: a picked card comes into sight, a closed one leaves the rows where they are.
 * Engine notes: EngineNotes/CardRow.tsx.md
 */
import { useLayoutEffect, useRef, useState } from "react";
import type { ReactNode, RefObject } from "react";
import { useT } from "../l10n";
import { GLYPH_FOLD_CLOSED, GLYPH_FOLD_OPEN } from "./fit";
import styles from "./hub.module.scss";
import { scrollAfterClose, scrollToCard } from "./hubRules";
import { HUB_LOC } from "./hubText";
import { Act, DeleteButton, Glyph, ToggleAct, cx } from "./parts";
import type { TipLine } from "./parts";

/** The arrow at the start of a row that opens a card. */
export function CardMark({ open }: { open: boolean }): JSX.Element {
  return <Glyph src={open ? GLYPH_FOLD_OPEN : GLYPH_FOLD_CLOSED} className={styles.foldMark} />;
}

/** A row of a list and, while it is open, its card. `onEnter`: the mouse comes onto the row or its card. */
export function CardRow({ id, row, onEnter, children }: { id: string; row: JSX.Element; onEnter?: () => void; children?: ReactNode }): JSX.Element {
  return (
    <div className={children ? styles.cardOpen : styles.cardShut} data-row={id} data-open={children ? "1" : undefined} onMouseEnter={onEnter}>
      {row}
      {children && <div className={styles.cardInside}>{children}</div>}
    </div>
  );
}

/** The last row of a card: the Close check box, Edit, what only this card has, Delete. Each stands there only if the thing has it. */
export function CardButtons({ close, edit, del, children }: {
  close?: { label: string; tip: ReactNode; on: boolean; onSelect: () => void };
  /** No tooltip: Edit explains itself, and the tool shows what the change costs. */
  edit?: { on: boolean; onSelect: () => void };
  /** The second click within 4 s does it. `again`: what the first one turns the label into. */
  del?: { label: string; again?: string; lines: readonly TipLine[]; onDelete: () => void };
  children?: ReactNode;
}): JSX.Element {
  const t = useT();
  const [armed, setArmed] = useState(false);
  return (
    <div className={cx(styles.quickRow, styles.cardButtons)}>
      {close && <ToggleAct label={close.label} tip={close.tip} on={close.on} onSelect={close.onSelect} />}
      {edit && <Act label={t(HUB_LOC.trailEdit)} on={edit.on} next={!!close} onSelect={edit.onSelect} />}
      {children}
      {del && (
        <div className={cx(!!(close || edit || children) && styles.cardDelete)}>
          <DeleteButton labels={[del.label, del.again ?? t(HUB_LOC.deleteAgain)]} lines={del.lines} armed={armed} setArmed={setArmed} onDelete={del.onDelete} />
        </div>
      )}
    </div>
  );
}

interface Sight { box: HTMLElement | null; scroll: number; row: DOMRect | null; open: DOMRect | null; inside: number }

/** What the list shows now: the box that scrolls it, the row of `id`, the open card. Gameface answers with the last frame it drew. */
function sightOf(list: HTMLElement | null, id: string): Sight | null {
  if (!list) return null;
  // The one with the most out of sight: a box between may be a px or two higher than its place.
  let box: HTMLElement | null = null, most = 1;
  for (let e = list.parentElement; e && e.className.indexOf("sr-panelFixed_") < 0; e = e.parentElement) {
    const out = e.scrollHeight - e.offsetHeight;
    if (out > most) { box = e; most = out; }
  }
  const row = id ? list.querySelector(`[data-row="${id}"]`) : null, open = list.querySelector("[data-open]");
  return { box, scroll: box ? box.scrollTop : 0, row: row ? row.getBoundingClientRect() : null, open: open ? open.getBoundingClientRect() : null,
    inside: open && open.lastElementChild ? open.lastElementChild.getBoundingClientRect().height : 0 };
}

const SETTLED_FRAMES = 3;   // a change is measured in the second frame after it
const WAIT_FRAMES = 40;     // the page is still opening, or the group of the trail

/** What the hook was last called with, the list before that change, and what the change is. */
interface OpenCard {
  id: string; pick: unknown; group: string; shown: boolean;
  before: Sight | null;
  /** The open card went to another group. */
  moved: boolean;
  /** The list is there again after a tool, and `scroll` is where it stood. */
  back: boolean; scroll: number;
}

/** `id`: the row whose card is open, "" = none. `pick`: the pick that opened it. The same row picked again on the map comes back into sight.
 *  `group`: the fold of the row. `shown`: false while the small card of a tool hides the list. */
export function useOpenCard(listRef: RefObject<HTMLElement>, id: string, pick: unknown, group: string, shown: boolean): void {
  const last = useRef<OpenCard>({ id: "", pick, group, shown, before: null, moved: false, back: false, scroll: 0 });
  const l = last.current;
  if (l.id !== id || l.pick !== pick || l.group !== group || l.shown !== shown) {
    const before = l.shown ? sightOf(listRef.current, id) : null;   // here the old list is still the one that is drawn
    last.current = { id, pick, group, shown, before, moved: l.shown && shown && l.id === id && l.pick === pick, back: shown && !l.shown,
      scroll: l.shown && !shown && before ? before.scroll : l.scroll };
  }
  useLayoutEffect(() => {
    const { before: was, moved, back, scroll: kept } = last.current;
    if (!shown) return undefined;
    if (!moved && was && was.box && was.open) {
      const top = was.open.top - was.box.getBoundingClientRect().top + was.scroll;
      if (id === "") was.box.scrollTop = scrollAfterClose(was.scroll, top);
      else if (was.row && was.open.top < was.row.top) was.box.scrollTop = was.scroll - was.inside;   // the card above is gone: the row stays under the mouse
    }
    if (id === "" && !back) return undefined;
    let frames = 0, there = 0, raf = 0, put = !back;
    const step = (): void => {
      const now = sightOf(listRef.current, id);
      there = now && now.row && now.open && now.open.top === now.row.top ? there + 1 : 0;
      if (!put && now && now.box) {
        now.box.scrollTop = kept;
        put = true;
        there = 0;
      }
      if (id === "" && put) return;
      if (there < SETTLED_FRAMES) {
        if (++frames < WAIT_FRAMES) raf = window.requestAnimationFrame(step);
        return;
      }
      if (!now || !now.box || !now.open) return;
      const view = now.box.getBoundingClientRect();
      if (moved) {   // the button that moved it may stand at the foot of a card whose row is out of sight
        if (was && was.open && was.open.bottom > view.top && was.open.top < view.bottom) now.box.scrollTop = Math.max(0, now.scroll + now.open.top - was.open.top);
        return;
      }
      const seen = !!was && !!was.row && was.row.bottom > view.top && was.row.top < view.bottom;
      const scroll = now.scroll + (seen && was && was.row ? now.open.top - was.row.top : 0);
      const want = scrollToCard(scroll, view.height, now.open.top - view.top + now.scroll, now.open.height);
      if (Math.abs(want - now.scroll) >= 1) now.box.scrollTop = want;
    };
    raf = window.requestAnimationFrame(step);
    return () => window.cancelAnimationFrame(raf);
  }, [id, pick, group, shown]);
}
