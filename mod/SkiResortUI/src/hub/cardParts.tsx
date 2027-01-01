/*
 * src/hub/cardParts.tsx - the parts that the short cards share, in the hub and on the building card: a meter with a symbol, a problem with its
 * sentence, what helps, the row that buys one more, the line of the next star, and the fold "All figures".
 * One look: cyan is an amount, gold only a star, yellow only a problem, with a triangle or stripes beside the color.
 * No binding is read here: the building card is always mounted.
 */
import { useState } from "react";
import type { ReactNode } from "react";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import { Button } from "cs2/ui";
import { STAR_NEED } from "../bindings";
import { useT } from "../l10n";
import { Fold } from "./fit";
import { PIC_GLYPH } from "./hubIcons";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { textScale } from "./iconKey";
import { Glyph, LocText, Tip, TipLines, cx, numArg, useResetAfter } from "./parts";
import { LengthTip, NEED_NAME, StarLine } from "./StarLine";
import { hasCount } from "./starRules";
import type { StarGain } from "./starRules";
import styles from "./hub.module.scss";

const pct = (share: number): string => `${Math.max(0, Math.min(1, Number.isFinite(share) ? share : 0)) * 100}%`;

/** A piece of a meter's track. share: of the whole track. */
export function MeterFill({ share, className }: { share: number; className?: string }): JSX.Element {
  return <div className={cx(styles.meterFill, className)} style={{ width: pct(share) }} />;
}

/** The piece that does not fit: yellow stripes behind the line where the room ends. whole: the amount itself is the problem. */
export function MeterOver({ share, whole }: { share: number; whole?: boolean }): JSX.Element {
  let d = "";
  for (let x = -16; x < 400; x += 8) d += `M${x} 16L${x + 16} 0`;
  return (
    <div className={cx(styles.meterOver, whole && styles.meterOverWhole)} style={{ width: pct(share) }}>
      <svg className={styles.meterStripes} viewBox="0 0 400 16"><path d={d} fill="none" stroke={STRIPE_COLOR} strokeWidth={3} /></svg>
    </div>
  );
}

/** --hubCaution's value on the dark ground (--hubOnDarkCaution): an SVG attribute reads no variable. test-hub-rules compares them. */
export const STRIPE_COLOR = "rgb(255, 203, 0)";

/** A mark over the track (a peak, a limit). */
export function MeterMark({ share }: { share: number }): JSX.Element {
  return <div className={styles.meterMark} style={{ left: pct(share) }} />;
}

/** A symbol (or a trail mark), a bar and its value. */
export function Meter({ glyph, warn, value, tip, sub, tall, children }: {
  glyph: string | JSX.Element; warn?: boolean; value?: ReactNode; tip?: ReactNode; sub?: boolean; tall?: boolean; children?: ReactNode;
}): JSX.Element {
  return (
    <Tip tip={tip}>
      <div className={cx(styles.meter, sub && styles.meterSub)}>
        {typeof glyph === "string" ? <Glyph src={warn ? PIC_GLYPH.warning : glyph} className={cx(styles.picIcon, warn && styles.glyphWarnTone)} /> : <div className={styles.picMark}>{glyph}</div>}
        <div className={cx(styles.meterTrack, tall && styles.meterTall)}>{children}</div>
        {value !== undefined && <div className={styles.meterValue}>{value}</div>}
      </div>
    </Tip>
  );
}

/** What is wrong, in a full sentence. */
export function Problem({ sub, tip, children }: { sub?: boolean; tip?: ReactNode; children: ReactNode }): JSX.Element {
  return (
    <Tip tip={tip}>
      <div className={cx(styles.problem, sub && styles.meterSub)}>
        <Glyph src={PIC_GLYPH.warning} className={cx(styles.picIcon, styles.glyphWarnTone)} />
        <div className={styles.cardProblemText}>{children}</div>
      </div>
    </Tip>
  );
}

/** What the player can do about it. */
export function Lever({ sub, children }: { sub?: boolean; children: ReactNode }): JSX.Element {
  return <div className={cx(styles.lever, sub && styles.leverSub)}>{children}</div>;
}

/** A symbol, a label and a value in one line. */
export function IconLine({ glyph, label, value, tip, sub }: { glyph: readonly string[]; label: ReactNode; value?: ReactNode; tip?: ReactNode; sub?: boolean }): JSX.Element {
  return (
    <Tip tip={tip}>
      <div className={cx(styles.cardIconLine, sub && styles.meterSub)}>
        {glyph.map((g) => <Glyph key={g} src={g} className={styles.picIcon} />)}
        <div className={styles.iconLineLabel}>{label}</div>
        {value !== undefined && <div className={styles.meterValue}>{value}</div>}
      </div>
    </Tip>
  );
}

/** A star with its number, as close as one sign: "the third star" or "two stars", never a number of the word behind it. */
export function StarNumber({ n, className }: { n: number; className?: string }): JSX.Element {
  return (
    <div className={cx(styles.starNumber, className)}>
      <Glyph src={PIC_GLYPH.star} className={cx(styles.starNumberMark, styles.glyphGoldTone)} />
      <div>{String(n)}</div>
    </div>
  );
}

/** What this kind of thing does for the next star: the star's number, the need, and how far the ski area is. Nothing without an open need. */
export function StarRow({ gain, sub }: { gain: StarGain | null | undefined; sub?: boolean }): JSX.Element | null {
  const t = useT();
  if (!gain || !NEED_NAME[gain.kind]) return null;
  const count = hasCount(gain.kind, gain.goal);
  return (
    <Tip tip={<TipLines lines={[
      <StarLine key="star" kind={gain.kind} now={gain.now} goal={gain.goal} star={gain.star} />,
      (gain.kind === STAR_NEED.Lift || gain.kind === STAR_NEED.Trail) && <LengthTip key="long" lift={gain.kind === STAR_NEED.Lift} />,
      gain.kind === STAR_NEED.MonthGuests && t(HUB_LOC.starTipMonth),
    ]} />}>
      <div className={cx(styles.starRow, sub && styles.meterSub)}>
        <StarNumber n={gain.star} className={styles.starRowNumber} />
        <div className={styles.starRowName}>{t(NEED_NAME[gain.kind])}</div>
        {count && textScale() < 1.4 && <div className={styles.starRowTrack}><MeterFill share={gain.now / gain.goal} className={styles.starRowFill} /></div>}
        <div className={styles.meterValue}>
          {count ? <LocText entry={HUB_FMT.starNow} args={{ N: numArg(gain.now, Unit.Integer), GOAL: numArg(gain.goal, Unit.Integer) }} /> : t(HUB_LOC.starNone)}
        </div>
      </div>
    </Tip>
  );
}

/** What one more bus, groomer or pump brings, and its price. The first click arms it, the second one buys. lead: what stands in the column of the hours. */
export function BuyRow({ what, price, tip, off, lead, onBuy }: { what: ReactNode; price: JSX.Element | string; tip: ReactNode; off: boolean; lead?: ReactNode; onBuy: () => void }): JSX.Element {
  const [armed, setArmed] = useState(false);
  useResetAfter(armed, () => setArmed(false), 4000);
  return (
    <Tip tip={tip}>
      <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.boardRow, styles.boardBuy, armed && styles.boardBuyArmed) }} disabled={off}
        onSelect={() => {
          setArmed(!armed);
          if (armed) onBuy();
        }}>
        {lead}
        <div className={styles.boardText}>{armed ? <LocText entry={HUB_FMT.opsConfirm} args={{ COST: price }} /> : what}</div>
        {!armed && <div className={styles.meterValue}>{price}</div>}
      </Button>
    </Tip>
  );
}

/** The fold with every figure of the thing. Its heading has the upkeep, or another number when nothing is paid. */
export function FiguresFold({ view, id, value, tip, sub, children }: { view: string; id: string; value: ReactNode; tip?: ReactNode; sub?: boolean; children: ReactNode }): JSX.Element {
  const t = useT();
  return <Fold view={view} id={id} label={t(HUB_LOC.figures)} value={value} tip={tip} sub={sub}>{children}</Fold>;
}
