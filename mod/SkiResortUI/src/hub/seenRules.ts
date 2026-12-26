/*
 * src/hub/seenRules.ts - what a number read when the player last closed the hub, so the Overview can count from there.
 * Memory only: nothing is saved, and a new city starts empty (HubRoot forgets on unmount). No React, no binding: test-hub-rules T-seen.
 */

/** open: the hub opening the number was last shown in. A number counts once per opening, not at every change of the page. */
export interface Seen {
  value: number;
  month: number;
  open: number;
}

/** The count, and how long the difference stays beside the number (ms). */
export const COUNT_MS = 600;
export const DELTA_MS = 2500;
/** The first values after opening can be the ones from before: a change within this time still counts from the seen value (ms). */
export const SETTLE_MS = 700;

const seen = new Map<string, Seen>();
let opening = 0;

export const openingNow = (): number => opening;
export function hubClosed(): void {
  opening++;
}
export function forgetSeen(): void {
  seen.clear();
}
export const seenOf = (key: string): Seen | null => seen.get(key) ?? null;
export function remember(key: string, s: Seen): void {
  seen.set(key, s);
}

/** The value to count from, or null. Not across a month: this month's number starts at 0 again. month -1 = a value without a month. */
export function countFrom(prev: Seen | null, value: number, month: number, open: number): number | null {
  return prev && prev.month === month && prev.open !== open && prev.value !== value ? prev.value : null;
}

/** The value to count from `ms` after the first value of this opening, and whether that is settled. After SETTLE_MS a change is this month's
 *  own news and no difference to the last look. */
export function countStart(prev: Seen | null, value: number, month: number, open: number, ms: number): { start: number | null; done: boolean } {
  if (!prev || ms > SETTLE_MS) return { start: null, done: true };
  const start = countFrom(prev, value, month, open);
  return { start, done: start !== null };
}

/** The number shown `ms` after the start: fast first, slow at the end, whole steps. */
export function countAt(from: number, to: number, ms: number): number {
  if (ms >= COUNT_MS) return to;
  const left = 1 - Math.max(0, ms) / COUNT_MS;
  return Math.round(to + (from - to) * left * left * left);
}
