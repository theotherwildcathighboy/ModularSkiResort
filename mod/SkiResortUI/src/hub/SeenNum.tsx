/*
 * src/hub/SeenNum.tsx - a number that counts from what the player saw last (seenRules.ts), and the difference beside it.
 * useSeen() decides once per opening of the hub; SeenValue is the only part that renders per frame, for 0.6 s and never after.
 * With the option "Animations in the hub" off the new number stands at once, with the same difference beside it.
 * Panel file (gate R11): subscribes hubMotion$.
 */
import { useEffect, useLayoutEffect, useRef, useState } from "react";
import { useValue } from "cs2/api";
import type { Unit } from "cs2/l10n";
import { hubMotion$ } from "../bindings";
import { COUNT_MS, DELTA_MS, SETTLE_MS, countAt, countFrom, openingNow, remember, seenOf } from "./seenRules";
import { Num, SignedNum, cx } from "./parts";
import styles from "./hub.module.scss";

/** The value the player saw last while its difference shows, else null. value null = not known yet. `id` never changes while mounted. */
export function useSeen(id: string, value: number | null, month: number): number | null {
  const [from, setFrom] = useState<number | null>(null);
  const now = useRef(value);
  now.current = value;
  const state = useRef({ open: openingNow(), at: 0, done: false });
  useLayoutEffect(() => {
    const s = state.current;
    if (value === null || s.done) return;
    if (s.at === 0) s.at = Date.now();
    const prev = seenOf(id);
    const start = countFrom(prev, value, month, s.open);
    s.done = !prev || start !== null || Date.now() - s.at > SETTLE_MS;
    if (start !== null) setFrom(start);
  }, [value]);
  useEffect(() => {
    if (from === null) return;
    const timer = setTimeout(() => setFrom(null), DELTA_MS);
    return () => clearTimeout(timer);
  }, [from]);
  const monthNow = useRef(month);
  monthNow.current = month;
  useEffect(() => () => {
    if (now.current !== null) remember(id, { value: now.current, month: monthNow.current, open: state.current.open });
  }, []);
  return from;
}

/** The number itself. It stands in a slot of fixed width, so the count moves nothing. */
export function SeenValue({ from, value, unit, signed }: { from: number | null; value: number; unit: Unit; signed?: boolean }): JSX.Element {
  const motion = useValue(hubMotion$);
  const [shown, setShown] = useState<number | null>(null);
  const to = useRef(value);
  to.current = value;
  useLayoutEffect(() => {
    if (from === null || !motion) return;
    const start = Date.now();
    let frame = 0;
    const step = (): void => {
      const ms = Date.now() - start;
      setShown(ms >= COUNT_MS ? null : countAt(from, to.current, ms));
      if (ms < COUNT_MS) frame = requestAnimationFrame(step);
    };
    step();
    return () => {
      cancelAnimationFrame(frame);
      setShown(null);
    };
  }, [from, motion]);
  const v = shown ?? value;
  return signed ? <SignedNum value={v} unit={unit} /> : <Num value={v} unit={unit} />;
}

/** "+169". good: 1 = more is better, -1 = less is better, 0 = neither. */
export function SeenDelta({ from, value, unit, good }: { from: number | null; value: number; unit: Unit; good: number }): JSX.Element | null {
  const d = from === null ? 0 : value - from;
  if (d === 0) return null;
  const tone = Math.sign(d) * good;
  return <div className={cx(styles.scoreDelta, tone > 0 && styles.scoreGood, tone < 0 && styles.scoreBad)}><SignedNum value={d} unit={unit} /></div>;
}
