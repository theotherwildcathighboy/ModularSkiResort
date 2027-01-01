/*
 * src/hub/cardRules.ts - the numbers behind the short cards' pictures (pure, no React): the colors of an SVG, and the two bars of a lift.
 * An SVG attribute reads no variable, so each color is a copy of a token of hub.module.scss (test-hub-rules T-cards.1 compares them).
 */

/** accent = --accentColorNormal, text = --normalTextColor, warn = --hubOnDarkCaution; the rest are the text color in parts. */
export const PIC_COLOR = {
  accent: "rgb(75, 195, 241)", text: "rgb(240, 251, 255)", warn: "rgb(255, 203, 0)",
  hill: "rgba(240, 251, 255, 0.1)", snow: "rgba(240, 251, 255, 0.5)", way: "rgba(240, 251, 255, 0.45)",
} as const;

/** Both bars of a lift end here, or at the longer of the two times. */
const BAR_MIN = 10;

export interface LiftTimes { waitMin: number; rideMin: number; waitShare: number; rideShare: number }

/** The wait for the last skier in line and the ride, whole minutes and shares of one scale. Null: the ride or the capacity is not known. */
export function liftTimes(line: number, capacityPerHour: number, rideTimeS: number): LiftTimes | null {
  if (!(capacityPerHour > 0) || !(rideTimeS > 0) || !Number.isFinite(rideTimeS)) return null;
  const wait = Math.max(0, line) * 60 / capacityPerHour, ride = rideTimeS / 60, scale = Math.max(BAR_MIN, wait, ride);
  return { waitMin: Math.ceil(wait - 0.05) || 0, rideMin: Math.max(1, Math.round(ride)), waitShare: wait / scale, rideShare: ride / scale };
}
