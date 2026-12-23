/*
 * src/hub/LessonPrice.tsx - the ski area's lesson price in the Finances view, under the lift ticket and the season pass: one line with the
 * price in money and the slider under it (trigger setAreaLesson, on release). Without a price of its own the area follows its lift ticket
 * (C# SkiMoneyRules.LessonPrice). The slider ends at hubRules.lessonPriceMax of the ticket. 0 = no lessons (tickets off, or the Options
 * share is 0): the line says so and the slider is dead.
 */
import { useCallback, useMemo, useState } from "react";
import type { ReactNode } from "react";
import { Unit } from "cs2/l10n";
import type { Entity } from "cs2/utils";
import { hubTriggers } from "../bindings";
import type { Translate } from "../l10n";
import { lessonPriceMax, lessonPriceStops } from "./hubRules";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { LocText, Tip, TipLines, numArg } from "./parts";
import { Slider } from "./Slider";
import styles from "./hub.module.scss";

/** `price` = ResortLive.areaLesson (-1 unknown), `ticket` = the area's lift ticket, `children` = the "Use the default" button. */
export function LessonPrice({ sign, own, price, ticket, children, t }: {
  sign: Entity; own: boolean; price: number; ticket: number; children: ReactNode; t: Translate;
}): JSX.Element {
  const stops = useMemo(() => lessonPriceStops(ticket), [ticket]);
  // The slider's shown value, tied to the price it was shown against (as in MoneyView's PriceLine)
  const [sh, setSh] = useState({ v: price, base: price });
  const onShown = useCallback((v: number) => setSh((p) => (p.v === v && p.base === price ? p : { v, base: price })), [price]);
  const now = price > 0 && sh.base === price ? sh.v : price;
  const tip = <TipLines lines={price === 0 ? [t(HUB_LOC.moneyLessonTipOff)] : [
    t(HUB_LOC.moneyLessonTipPays),
    <LocText key="m" entry={HUB_FMT.moneyLessonTipMax} args={{ PRICE: numArg(lessonPriceMax(ticket), Unit.Money) }} />,
    t(own ? HUB_LOC.moneyLessonTipOwn : HUB_LOC.moneyLessonTipDefault),
  ]} />;
  return (
    <div className={styles.priceBlock}>
      <Tip tip={tip}>
        <div className={styles.priceRowText}>
          {price === 0 ? t(HUB_LOC.moneyLessonLineOff) : <LocText entry={HUB_FMT.moneyLessonLine} args={{ PRICE: numArg(now, Unit.Money) }} />}
        </div>
      </Tip>
      <Slider wide stops={stops} value={price} format={(v) => numArg(v, Unit.Money)} samples={[]} disabled={!(price > 0)}
        onShown={onShown} onCommit={(v) => hubTriggers.setAreaLesson(sign, v)} />
      {children}
    </div>
  );
}
