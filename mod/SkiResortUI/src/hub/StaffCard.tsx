/*
 * src/hub/StaffCard.tsx - the staff card beside the game's selected-info panel, for a selected lodge that carries jobs of its ski area
 * (the lifts, the patrol and the buildings without a road have no workplaces of their own). The game's panel shows one staff number, the card
 * says how many of the jobs are the ski area's.
 * It is always mounted at the "Game" hook, so it reads only staffCard$, never a panel binding. Facts only: it never takes a click.
 * Engine notes: EngineNotes/SkiResortHubUISystem.md, Near HubContract, 108.
 */
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import { staffCard$ } from "../bindings";
import { useT } from "../l10n";
import styles from "./hub.module.scss";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { InfoLine, LocText, numArg } from "./parts";
import { SideCard } from "./SideCard";

/** "{N} of {TOTAL}": the people employed of the jobs ("–" while the staff are not known). */
export function staffOf(r: { staff: number; jobs: number }): JSX.Element {
  return <LocText entry={HUB_FMT.todayOfTotal} args={{ N: r.staff >= 0 ? numArg(r.staff, Unit.Integer) : "–", TOTAL: numArg(r.jobs, Unit.Integer) }} />;
}

export function StaffCard(): JSX.Element | null {
  const t = useT();
  const card = useValue(staffCard$);
  if (!card.shown) return null;
  return (
    <SideCard minRem={[300, 120]}>
      <div className={styles.busCardTitle}>{t(HUB_LOC.signRowStaff)}</div>
      <InfoLine label={t(HUB_LOC.staffCardFilled)} value={staffOf(card)} />
      <InfoLine label={t(HUB_LOC.staffCardOwn)} value={numArg(Math.max(0, card.jobs - card.carried), Unit.Integer)} />
      <InfoLine label={t(HUB_LOC.staffCardArea)} value={numArg(card.carried, Unit.Integer)} />
      <div className={styles.snowCardNote}>{t(HUB_LOC.staffCardNote)}</div>
    </SideCard>
  );
}
