/*
 * Start card: the panel content while the city has no live Welcome Sign, even when unlinked runs or lifts exist. In a city without a skier so far
 * it is the opening guide (FirstSteps.tsx) with its total price, else the Welcome Sign alone.
 * A locked sign still launches (C# refuses and logs it). Its lock reason comes last.
 * Panel file: subscribes build$ (CORE), guide$, lifts$.
 */
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import { build$, guide$, hubTriggers, lifts$ } from "../bindings";
import { useT } from "../l10n";
import { findBuildItem } from "./buildItems";
import { FirstSteps } from "./FirstSteps";
import { HUB_FMT, HUB_LOC, sentKeyEntry } from "./hubText";
import { firstCost } from "./overviewRules";
import { Act, InfoLine, LocText, numArg } from "./parts";
import styles from "./hub.module.scss";

export function StartCard(): JSX.Element {
  const t = useT();
  const build = useValue(build$);
  const lifts = useValue(lifts$);
  const guide = useValue(guide$);
  const sign = findBuildItem(build, "sign");
  const cost = guide.steps ? firstCost(null, lifts, build) : 0;
  return (
    <div className={styles.startCard}>
      <InfoLine header label={t(HUB_LOC.startTitle)} />
      {cost > 0 && <div className={styles.startCost}><LocText entry={HUB_FMT.ovFirstCost} args={{ MONEY: numArg(Math.round(cost), Unit.Money) }} /></div>}
      {guide.steps ? <FirstSteps row={null} lifts={lifts} build={build} skier problem={null} wait={null} guns={-1} t={t} />
        : <div className={styles.startAct}><Act on={sign?.active} label={t(HUB_LOC.placeSign)} onSelect={() => hubTriggers.launch("sign")} /></div>}
      {sign?.locked && <div className={styles.reasonLine}>{t(sentKeyEntry(sign.reason, HUB_LOC.locked))}</div>}
    </div>
  );
}
