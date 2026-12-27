/*
 * src/hub/AvalancheSize.tsx - the words of the five avalanche sizes (hubText.ts AVALANCHE_SIZE, the one table). Every size that the player reads has
 * its word: "Large (size 4)", and inside a sentence "a large avalanche (size 4)".
 */
import { Unit } from "cs2/l10n";
import type { Translate } from "../l10n";
import { AVALANCHE_SIZE, HUB_FMT } from "./hubText";
import { LocText, numArg } from "./parts";

const word = (size: number, t: Translate): string => t(AVALANCHE_SIZE[Math.min(AVALANCHE_SIZE.length, Math.max(1, Math.round(size) || 1)) - 1]);

/** The word inside a sentence. */
export const avalancheWord = (size: number, t: Translate): string => word(size, t).toLowerCase();

export function AvalancheSize({ size, t }: { size: number; t: Translate }): JSX.Element {
  return <LocText entry={HUB_FMT.avalancheSize} args={{ WORD: word(size, t), N: numArg(size, Unit.Integer) }} />;
}
