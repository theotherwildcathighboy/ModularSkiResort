/*
 * src/hub/LessonPrice.tsx - the ski area's lesson price in the Finances view, under the lift ticket and the season pass: one line with the
 * price in money and its demand in words, and the slider under it (trigger setAreaLesson, on release). Without a price of its own the area
 * follows its lift ticket (`normal`, C# SkiMoneyRules.LessonPrice). Demand is judged against that price (hubRules.lessonFactor), and the
 * slider ends at hubRules.lessonPriceMax of it. 0 = no lessons (tickets off, or the Options share is 0): the slider is dead.
 */
import { useCallback, useMemo, useState } from "react";
import type { ReactNode } from "react";
import { Unit } from "cs2/l10n";
import type { Entity } from "cs2/utils";
import { hubTriggers } from "../bindings";
import type { Translate } from "../l10n";
import { DEMAND_EXAMPLE_BELOW, demandHeat, demandWord, fewerPct, lessonFactor, lessonFactorPct, lessonPriceStops } from "./hubRules";
import { HUB_FMT, HUB_LOC, demandWordEntry } from "./hubText";
import { LocText, Tip, TipLines, numArg } from "./parts";
import { Slider } from "./Slider";
import styles from "./hub.module.scss";

const DASH = "–";

/** `price` = ResortLive.areaLesson (-1 unknown), `normal` = ResortLive.lessonDefault, `children` = the "Use the default" button. */
export function LessonPrice({ sign, own, price, normal, children, t }: {
  sign: Entity; own: boolean; price: number; normal: number; children: ReactNode; t: Translate;
}): JSX.Element {
  const stops = useMemo(() => lessonPriceStops(normal), [normal]);
  // The slider's shown value, tied to the price it was shown against (as in MoneyView's PriceLine)
  const [sh, setSh] = useState({ v: price, base: price });
  const onShown = useCallback((v: number) => setSh((p) => (p.v === v && p.base === price ? p : { v, base: price })), [price]);
  const now = price > 0 && sh.base === price ? sh.v : price;
  const pct = lessonFactorPct(now, normal);
  const band = demandWord(pct);
  const word = pct > 100 ? t(HUB_LOC.moneyLessonMore) : band ? t(demandWordEntry(band, "buyers")) : DASH;
  const tip = <TipLines lines={price === 0 ? [t(HUB_LOC.moneyLessonTipOff)] : [
    pct >= 0 && pct < DEMAND_EXAMPLE_BELOW && <LocText key="e" entry={HUB_FMT.moneyLessonTipExample} args={{
      PRICE: numArg(now, Unit.Money), PCT: numArg(fewerPct(lessonFactor(now, normal)), Unit.Percentage), FULL: numArg(normal, Unit.Money),
    }} />,
    t(own ? HUB_LOC.moneyLessonTipOwn : HUB_LOC.moneyLessonTipDefault),
  ]} />;
  return (
    <div className={styles.priceBlock}>
      <Tip tip={tip}>
        <div className={styles.priceRowText}>
          {price === 0 ? t(HUB_LOC.moneyLessonLineOff) : <LocText entry={HUB_FMT.moneyLessonLine} args={{ PRICE: numArg(now, Unit.Money), WORD: word }} />}
        </div>
      </Tip>
      <Slider wide stops={stops} value={price} heat={(v) => demandHeat(lessonFactorPct(v, normal))} format={(v) => numArg(v, Unit.Money)} samples={[]}
        disabled={!(price > 0)} onShown={onShown} onCommit={(v) => hubTriggers.setAreaLesson(sign, v)} />
      {children}
    </div>
  );
}
