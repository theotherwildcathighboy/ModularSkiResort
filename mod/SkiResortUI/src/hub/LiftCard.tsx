/*
 * src/hub/LiftCard.tsx - the open part of a picked lift in the Lifts view: why it takes nobody, the way of its skiers around the mountain as a picture,
 * the wait beside the ride, and every figure behind a fold. LiftRiders.tsx has the riders and the buttons.
 * C# owns every value. Nothing here subscribes a binding: LiftsView passes them in.
 * Engine notes: EngineNotes/LiftCard.tsx.md
 */
import type { ReactNode } from "react";
import { Unit } from "cs2/l10n";
import { LIFT_STATUS, LIFT_TOP_END, LIFT_WAIT } from "../bindings";
import type { LiftRiderCount, LiftRow } from "../bindings";
import type { Translate } from "../l10n";
import { Lever, Meter, MeterFill, MeterOver, Problem } from "./cardParts";
import { PIC_COLOR, liftTimes } from "./cardRules";
import { PIC_GLYPH } from "./hubIcons";
import { liftClock, liftClosedLine, liftCostFullClosed, liftLine2Shown, liftLineRowOn, liftRidersSightseeing, liftRowShown, liftStillOnWay, liftStillRiding } from "./hubRules";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { ClockText, Line2Text, liftFigures, liftTypeWord } from "./LiftTable";
import type { LiftInfo } from "./LiftTable";
import { Glyph, InfoLine, LocText, Num, StableWidth, Tip, TipLines, cx, isPair, numArg, useTwelveHour, useUnits } from "./parts";
import { ProblemText } from "./StatusBlock";
import { clockText } from "./trailMapRules";
import styles from "./hub.module.scss";

const CHAIRS: readonly number[] = [0.2, 0.4, 0.6, 0.8];
const int = (v: number): JSX.Element => <Num value={v} unit={Unit.Integer} />;

/** Its state in words, where the plain row says less than everything: a problem with its triangle, or the hours of a closed lift. */
export function LiftState({ row, info, c, t }: { row: LiftRow; info: LiftInfo; c: LiftRiderCount | undefined; t: Translate }): JSX.Element {
  const twelve = useTwelveHour();
  const line = liftLine2Shown(row, info.partner, info.feed, info.why, info.summer);
  const clock = liftClock(row, info.why, info.rodeToday, info.areaNight, info.unlitOpenMin, info.seasonDone);
  const clockTime = clock ? clockText(clock.min, twelve) : null;
  const closed = line === "state" ? liftClosedLine(row.status, info.why, !!clockTime, info.areaOpen, info.seasonDone) : "";
  const noTrail = closed === "noTrail" || (line !== "state" && c?.topEnd === LIFT_TOP_END.Nowhere && !info.summer);
  const running = line === "detail" || line === "detailOne" || line === "detailNone" || line === "sightseeing";
  const calm = closed === "season" || closed === "night" || closed === "player" || closed === "reopens" || closed === "control" || closed === "";
  const text = <Line2Text row={row} partner={info.partner} feed={info.feed} why={info.why} summer={info.summer} opensAt={clockText(info.opensMin, twelve)} clock={!!clockTime}
    areaOpen={info.areaOpen} season={info.seasonDone} full t={t} />;
  return (
    <>
      {!running && line !== "state" && <Problem>{text}</Problem>}
      {line === "state" && closed !== "" && !calm && !noTrail && <Problem>{text}</Problem>}
      {line === "state" && calm && (closed !== "" || clockTime) && (
        <div className={styles.cardIconLine}>
          <Glyph src={PIC_GLYPH.clock} className={styles.picIcon} />
          <div className={styles.iconLineLabel}>{closed !== "" ? text : clock && clockTime && <ClockText kind={clock.kind} time={clockTime} />}</div>
          {closed !== "" && clock && clockTime && <div className={styles.meterValue}><ClockText kind={clock.kind} time={clockTime} /></div>}
        </div>
      )}
      {noTrail && <Problem>{t(HUB_LOC.liftClosedNoTrail)}</Problem>}
      {noTrail && row.runsServed === 0 && <Lever>{t(HUB_LOC.liftTrailLever)}</Lever>}
      {(info.facts ?? []).map((p, i) => <Problem key={`f${i}`}><ProblemText p={p} t={t} /></Problem>)}
    </>
  );
}

/** A number of the picture with its symbol. */
function Spot({ at, glyph, warn, children }: { at: string; glyph: string; warn?: boolean; children?: ReactNode }): JSX.Element {
  return (
    <div className={cx(styles.mtSpot, at)}>
      <Glyph src={warn ? PIC_GLYPH.warning : glyph} className={cx(styles.mtIcon, warn && styles.glyphWarnTone)} />
      {children}
    </div>
  );
}

/** Up with the lift, down on skis, back to the line: how many people are where. */
export function LiftPicture({ row, c, summer, t }: { row: LiftRow; c: LiftRiderCount; summer: boolean; t: Translate }): JSX.Element {
  const sights = liftRidersSightseeing(summer, row), line = liftLineRowOn(c), nowhere = c.topEnd === LIFT_TOP_END.Nowhere && !sights;
  const long = c.wait === LIFT_WAIT.Long;
  return (
    <Tip tip={<TipLines lines={[
      line && { label: t(HUB_LOC.liftRidersLine), value: int(c.line) },
      { label: t(liftStillRiding(c) ? HUB_LOC.liftRidersStillRiding : HUB_LOC.liftRidersRiding), value: int(c.chair) },
      !sights && { label: t(HUB_LOC.liftRidersSkiing), value: int(c.skiing) },
      { label: t(liftStillOnWay(c) ? HUB_LOC.liftRidersStillWay : HUB_LOC.liftRidersWay), value: int(c.way) },
    ]} />}>
      <div className={styles.mtRow}>
        <div className={styles.mt}>
          <svg className={styles.mtSvg} viewBox="0 0 380 160">
            <path d="M68 136 L190 14 L312 136 Z" fill={PIC_COLOR.hill} />
            <path d="M190 14 L222 46 L204 40 L190 54 L176 40 L158 46 Z" fill={PIC_COLOR.snow} />
            <path d="M54 136 L184 6" fill="none" stroke={PIC_COLOR.text} strokeWidth={2.5} />
            {CHAIRS.map((k) => (
              <path key={k} d={`M${54 + 130 * k} ${136 - 130 * k} v8 M${49 + 130 * k} ${144 - 130 * k} h10 v7 h-10 z`} stroke={PIC_COLOR.text} strokeWidth={2} fill={c.chair > 0 ? PIC_COLOR.accent : "none"} />
            ))}
            {nowhere ? <path d="M196 6 C224 30 216 50 246 64 S276 100 318 130" fill="none" stroke={PIC_COLOR.warn} strokeWidth={3} strokeDasharray="7 7" />
              : !sights && <path d="M196 6 C224 30 216 50 246 64 S276 100 318 130" fill="none" stroke={PIC_COLOR.accent} strokeWidth={6} strokeLinecap="round" />}
            {!nowhere && !sights && <path d="M306 116 L321 133 L300 131 Z" fill={PIC_COLOR.accent} />}
            <path d="M306 150 H242 M152 150 H92" fill="none" stroke={PIC_COLOR.way} strokeWidth={2.5} strokeDasharray="3 6" />
            <path d="M94 145 L84 150 L94 155 Z" fill={PIC_COLOR.way} />
          </svg>
          <Spot at={styles.mtUp} glyph={PIC_GLYPH.lift}>{int(c.chair)}</Spot>
          {!sights && <Spot at={styles.mtDown} glyph={PIC_GLYPH.skier} warn={nowhere}>{!nowhere && int(c.skiing)}</Spot>}
          {line && <Spot at={styles.mtLine} glyph={PIC_GLYPH.wait} warn={long}>{int(c.line)}</Spot>}
          <Spot at={styles.mtWay} glyph={PIC_GLYPH.guests}>{int(c.way)}</Spot>
        </div>
      </div>
    </Tip>
  );
}

/** The wait beside the ride. A wait longer than the ride is the problem that a player can solve. */
export function LiftTimesBars({ row, c, t }: { row: LiftRow; c: LiftRiderCount; t: Translate }): JSX.Element | null {
  const times = liftLineRowOn(c) && c.topEnd !== LIFT_TOP_END.Nowhere && row.status === LIFT_STATUS.Running ? liftTimes(c.line, row.capacityPerHour, row.rideTimeS) : null;
  if (!times) return null;
  const long = c.wait === LIFT_WAIT.Long;
  const wait = <LocText entry={HUB_FMT.liftWaitBar} args={{ MIN: numArg(times.waitMin, Unit.Integer) }} />;
  const ride = <LocText entry={HUB_FMT.liftRideBar} args={{ MIN: numArg(times.rideMin, Unit.Integer) }} />;
  return (
    <>
      <Meter glyph={PIC_GLYPH.wait} tip={t(HUB_LOC.liftWaitTip)} value={<StableWidth samples={[wait, ride]} align="end">{wait}</StableWidth>}>
        {long ? <MeterOver share={times.waitShare} whole /> : <MeterFill share={times.waitShare} />}
      </Meter>
      <Meter glyph={PIC_GLYPH.lift} value={<StableWidth samples={[wait, ride]} align="end">{ride}</StableWidth>}>
        <MeterFill share={times.rideShare} />
      </Meter>
      {long && <Problem>{t(HUB_LOC.liftLineLong)}</Problem>}
      {long && <Lever>{t(HUB_LOC.liftLineLever)}</Lever>}
    </>
  );
}

/** Every figure of the lift: its day in words, then the numbers of its tooltip. */
export function LiftFigures({ row, info, c, t }: { row: LiftRow; info: LiftInfo; c: LiftRiderCount | undefined; t: Translate }): JSX.Element {
  const imperial = useUnits().lengthImperial, twelve = useTwelveHour();
  const sights = liftRidersSightseeing(info.summer, row), type = liftTypeWord(row, t);
  const clock = liftClock(row, info.why, info.rodeToday, info.areaNight, info.unlitOpenMin, info.seasonDone), clockTime = clock ? clockText(clock.min, twelve) : null;
  return (
    <>
      {clock && clockTime && <div className={styles.dimLine}><ClockText kind={clock.kind} time={clockTime} /></div>}
      {c && (
        <>
          <InfoLine label={t(liftStillRiding(c) ? HUB_LOC.liftRidersStillRiding : HUB_LOC.liftRidersRiding)} value={int(c.chair)}
            tip={t(liftStillRiding(c) ? HUB_LOC.liftRidersStillRidingTip : HUB_LOC.liftRidersRidingTip)} />
          {!sights && <InfoLine label={t(HUB_LOC.liftRidersSkiing)} value={int(c.skiing)}
            tip={<TipLines lines={[t(HUB_LOC.liftRidersSkiingTip), c.topEnd === LIFT_TOP_END.Nowhere && t(HUB_LOC.liftTopNowhere)]} />} />}
          {/* no In line on a lift closed for good today: its line turns back (hubRules.liftLineRowOn) */}
          {liftLineRowOn(c) && <InfoLine label={t(HUB_LOC.liftRidersLine)} value={int(c.line)} flag={c.wait === LIFT_WAIT.Long ? t(HUB_LOC.liftWaitLong) : undefined}
            tip={<TipLines lines={[
              t(HUB_LOC.liftRidersLineTip),
              c.held > 0 && <LocText key="held" entry={HUB_FMT.liftRidersHeldTip} args={{ N: numArg(c.held, Unit.Integer) }} />,
            ]} />} />}
          <InfoLine label={t(liftStillOnWay(c) ? HUB_LOC.liftRidersStillWay : HUB_LOC.liftRidersWay)} value={int(c.way)}
            tip={t(liftStillOnWay(c) ? HUB_LOC.liftRidersStillWayTip : sights ? HUB_LOC.liftRidersWayTipSightseeing : HUB_LOC.liftRidersWayTip)} />
        </>
      )}
      {type && <InfoLine label={t(HUB_LOC.liftTypeLabel)} value={type} />}
      {liftFigures(row, t, imperial, info.summer, liftCostFullClosed(row, info.why, info.service, info.areaNight), twelve).map((l, i) => (!l ? null
        : isPair(l) ? <InfoLine key={i} label={l.label} value={l.value} /> : <div key={i} className={styles.dimLine}>{l}</div>))}
    </>
  );
}

/** Is there anything to draw: a lift that takes riders, or one with people still around. */
export function liftPictureShown(row: LiftRow, c: LiftRiderCount, why: number): boolean {
  return liftRowShown(row.status, why).status === LIFT_STATUS.Running || c.chair + c.line + c.way + c.skiing > 0;
}
