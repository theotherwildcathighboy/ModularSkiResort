/*
 * src/hub/sounds.ts - the hub's sounds: one map from what happened to a sound of the base game.
 * Every cs2/ui Button plays the game's own hover and select sound by itself. So a Button takes its other sound as `selectSound`, which
 * replaces the select sound, and only an event without a click goes through playEvent().
 * The game's trigger plays them at the player's interface volume.
 */
import { trigger } from "cs2/api";

/** The `selectSound` of a Button that does more than select. */
export const CLICK_SOUND = { fold: "expand-panel", toggle: "select-toggle" } as const;

/** What happens without a click, or beside one: the game's sound and its volume (1 = as loud as in the game's own panels). */
const EVENT_SOUND = {
  hubOpen: ["open-panel", 0.7],
  hubClose: ["close-panel", 0.7],
  trailBuilt: ["purchase", 0.8],
} as const;
export type HubEvent = keyof typeof EVENT_SOUND;

/** Two events closer than this make one sound (the first). */
const GAP_MS = 80;
let last = -Infinity;

export function playEvent(event: HubEvent): void {
  const now = Date.now();
  if (now - last < GAP_MS) return;
  last = now;
  try {
    trigger("audio", "playSound", EVENT_SOUND[event][0], EVENT_SOUND[event][1]);
  } catch {
    // a missing sound never breaks the panel
  }
}
