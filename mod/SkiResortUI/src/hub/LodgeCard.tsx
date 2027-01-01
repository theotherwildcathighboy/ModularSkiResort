/*
 * src/hub/LodgeCard.tsx - a lodge in short, under its row in the Buildings view and on the building card: a bar of its seats with who sits there
 * and the fullest moment of today, what is wrong, the parking spaces, the next star, and the fold with every other figure.
 * No binding is read here (the building card is always mounted): the facts and the other figures come from the caller.
 */
import type { ReactNode } from "react";
import { Unit } from "cs2/l10n";
import { useT } from "../l10n";
import { FiguresFold, IconLine, Lever, Meter, MeterFill, MeterMark, MeterOver, Problem, StarRow } from "./cardParts";
import { lodgeBar } from "./cardRules";
import type { LodgeFacts } from "./cardRules";
import { PIC_GLYPH } from "./hubIcons";
import { RULE_DIST_M } from "./hubRules";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { ofText } from "./LodgeSeats";
import { Glyph, InfoLine, LocText, cx, numArg, useTwelveHour } from "./parts";
import type { StarGain } from "./starRules";
import { clockText } from "./trailMapRules";
import styles from "./hub.module.scss";

const DASH = "–";
const int = (n: number): JSX.Element | string => numArg(n, Unit.Integer);
const meters = (n: number): JSX.Element | string => numArg(n, Unit.Length);

/** The seats with their key: a symbol and a number for each piece of the bar, so no color stands alone. */
function SeatBar({ f, tip, sub }: { f: LodgeFacts; tip?: ReactNode; sub: boolean }): JSX.Element | null {
  const twelve = useTwelveHour(), bar = lodgeBar(f);
  if (!(f.seats > 0)) return null;
  const others = f.skiers >= 0 ? Math.max(0, f.inside - f.skiers) : -1;
  return (
    <>
      <Meter tall glyph={PIC_GLYPH.seat} sub={sub} tip={tip} value={ofText(f.inside, f.seats)}>
        {bar && bar.skiers > 0 && <MeterFill share={bar.skiers} />}
        {bar && bar.others > 0 && <MeterFill share={bar.others} className={f.skiers >= 0 ? styles.meterOther : undefined} />}
        {bar && bar.over > 0 && <MeterOver share={bar.over} />}
        {bar && bar.peak >= 0 && <MeterMark share={bar.peak} />}
      </Meter>
      {bar && (f.inside > 0 && others >= 0 || bar.peak >= 0) && (
        <div className={cx(styles.meterKey, sub && styles.meterKeySub)}>
          {f.inside > 0 && others >= 0 && <div className={styles.meterKeyItem}><Glyph src={PIC_GLYPH.skier} className={cx(styles.meterKeyIcon, styles.glyphTitleTone)} /><LocText entry={HUB_FMT.lodgeAtLunch} args={{ N: int(f.skiers) }} /></div>}
          {f.inside > 0 && others >= 0 && <div className={styles.meterKeyItem}><Glyph src={PIC_GLYPH.guests} className={cx(styles.meterKeyIcon, styles.glyphOtherTone)} /><LocText entry={HUB_FMT.lodgeOthers} args={{ N: int(others) }} /></div>}
          {bar.peak >= 0 && <div className={styles.meterKeyItem}><div className={styles.meterKeyMark} /><LocText entry={HUB_FMT.lodgePeak} args={{ TIME: clockText(f.fullestMin, twelve) ?? DASH }} /></div>}
        </div>
      )}
    </>
  );
}

/** What is wrong with the lodge, each with what helps. */
function LodgeProblems({ f, sub }: { f: LodgeFacts; sub: boolean }): JSX.Element {
  const t = useT(), twelve = useTwelveHour(), bar = lodgeBar(f);
  return (
    <>
      {bar?.full && <Problem sub={sub}>{t(HUB_LOC.seatsTipOverFull)}</Problem>}
      {bar?.wasFull && <Problem sub={sub}><LocText entry={HUB_FMT.lodgeWasFull} args={{ TIME: clockText(f.fullestMin, twelve) ?? DASH }} /></Problem>}
      {(bar?.full || bar?.wasFull) && <Lever sub={sub}>{t(HUB_LOC.seatsTipLever)}</Lever>}
      {f.noLinkM >= 0 && <Problem sub={sub}><LocText entry={HUB_FMT.seatsNoLink} args={{ DIST: meters(f.noLinkM) }} /></Problem>}
      {f.noLinkM >= 0 && <Lever sub={sub}><LocText entry={HUB_FMT.seatsLunchLever} args={{ DIST: meters(f.noLinkM) }} /></Lever>}
      {f.cars === 0 && <Problem sub={sub}>{t(HUB_LOC.lodgeNoParking)}</Problem>}
      {f.cars === 0 && <Lever sub={sub}>{t(HUB_LOC.lodgeParkingLever)}</Lever>}
    </>
  );
}

export function LodgeCard({ id, f, place, state, gain, tip, cost, children }: {
  /** The building's key, for its fold. */
  id: string;
  f: LodgeFacts; place: "hub" | "card";
  /** Why it does not work (the building card has no state word beside the name). */
  state?: ReactNode;
  gain: StarGain | null;
  /** The tooltip of the seats. */
  tip?: ReactNode;
  /** The upkeep for the heading of the fold. */
  cost?: ReactNode;
  /** The figures that only the caller has. */
  children?: ReactNode;
}): JSX.Element {
  const t = useT(), twelve = useTwelveHour(), sub = place === "hub";
  return (
    <>
      {state && <Problem sub={sub}>{state}</Problem>}
      <SeatBar f={f} tip={tip} sub={sub} />
      <LodgeProblems f={f} sub={sub} />
      {f.cars > 0 && (
        <IconLine sub={sub} glyph={[PIC_GLYPH.parking]} label={t(HUB_LOC.lodgeCars)} value={int(f.cars)}
          tip={<LocText entry={HUB_FMT.guestsTipCarSpaces} args={{ DIST: numArg(RULE_DIST_M.parking, Unit.Length) }} />} />
      )}
      <StarRow gain={gain} sub={sub} />
      <FiguresFold sub={sub} view={sub ? "figures" : "cardFigures"} id={id} value={cost ?? ""}>
        {f.fullest >= 0 && f.fullestMin >= 0 && <InfoLine sub label={t(HUB_LOC.lodgeFullest)} value={<LocText entry={HUB_FMT.lodgeAt} args={{ N: int(f.fullest), TIME: clockText(f.fullestMin, twelve) ?? DASH }} />} />}
        {f.perMonth >= 0 && <InfoLine sub label={t(HUB_LOC.lodgePerMonth)} value={int(f.perMonth)} />}
        {children}
      </FiguresFold>
    </>
  );
}
