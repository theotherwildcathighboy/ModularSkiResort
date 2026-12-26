/*
 * src/hub/SheetNext.tsx - what comes after the Resort Planner's lifts are built: one line, and a jump to each base station without power.
 * A station with power leaves it, the last one takes the line along (hubRules.sheetParts). Mounts only with the plan sheet's block in the
 * Trails and Lifts views (QuickRunsControls LiftSheetBlock), so it may read the lift rows (rule R11).
 */
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import { SHEET_NEED, hubTriggers, lifts$, sameEntity } from "../bindings";
import type { QuickRunsSheetRow } from "../bindings";
import type { Translate } from "../l10n";
import { NEXT_JUMPS_MAX } from "./hubRules";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { Act, LocText, numArg } from "./parts";
import styles from "./hub.module.scss";

export function SheetNext({ rows, t }: { rows: readonly QuickRunsSheetRow[]; t: Translate }): JSX.Element {
  const lifts = useValue(lifts$);
  return (
    <>
      <div className={styles.quickLine}>
        {rows.length === 1 ? t(HUB_LOC.quickLiftsNextOne) : <LocText entry={HUB_FMT.quickLiftsNext} args={{ N: numArg(rows.length, Unit.Integer) }} />}
      </div>
      <div className={styles.sheetNext}>
        {rows.slice(0, NEXT_JUMPS_MAX).map((r) => (
          <Act key={"n" + r.key} label={(lifts ?? []).find((l) => sameEntity(l.entity, r.station))?.name ?? r.name}
            tip={t(r.need === SHEET_NEED.Power ? HUB_LOC.quickLiftNeedPower : HUB_LOC.quickLiftNeedSupply)}
            onSelect={() => hubTriggers.focusBuilding(r.station)} />
        ))}
      </div>
    </>
  );
}
