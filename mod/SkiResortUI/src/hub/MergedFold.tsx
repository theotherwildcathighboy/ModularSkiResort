/*
 * src/hub/MergedFold.tsx - the merge overlay's legend (contract 36 / 37) in the Build strip's status line.
 * r30 buildings (contract 95): the Overview's "Merged buildings" fold left this file. Merged buildings are rows of the Buildings view now
 * (BuildingsView.tsx, one list of own and merged buildings: the name, the state word, a fold with the tier, the status and the fee).
 * The file keeps its name so the Build strip's import (r28 files) does not move.
 * Engine notes: EngineNotes/SkiMergeSystem.md
 */
import { Unit } from "cs2/l10n";
import type { MergeOverlayState } from "../bindings";
import type { Translate } from "../l10n";
import styles from "./hub.module.scss";
import { HUB_LOC } from "./hubText";
import { Num, cx } from "./parts";

/** The overlay's legend: a green and a gray swatch with their words, each with its count of outlined buildings while the overlay is on.
 *  Host divs only (no Tip inside): it sits in the Build strip's status line. */
export function MergeLegend({ overlay, t }: { overlay: MergeOverlayState | null | undefined; t: Translate }): JSX.Element {
  const on = !!overlay?.armed;
  const item = (swatch: string, n: number, label: string, next: boolean): JSX.Element => (
    <div className={cx(styles.mergeLegendItem, next && styles.mergeLegendItemNext)}>
      <div className={cx(styles.mergeSwatch, swatch)} />
      {on && <div className={styles.mergeLegendCount}><Num value={n} unit={Unit.Integer} /></div>}
      <div className={styles.mergeLegendLabel}>{label}</div>
    </div>
  );
  return (
    <div className={styles.mergeLegend}>
      {item(styles.mergeSwatchFits, overlay?.allowed ?? 0, t(HUB_LOC.mergeLegendFits), false)}
      {item(styles.mergeSwatchTooSmall, overlay?.tooSmall ?? 0, t(HUB_LOC.mergeLegendTooSmall), true)}
    </div>
  );
}

