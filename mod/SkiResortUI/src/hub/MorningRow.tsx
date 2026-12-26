/*
 * src/hub/MorningRow.tsx - the avalanche morning on top of the Overview's list: what the danger is, how many trails wait for the patrol, and the
 * player's choice (blast, wait, stay closed) with the time the trails open. Without a choice they open as "wait" says, so no row has to be answered.
 * After a blast the row says when the trails open and shows them. Dangerous trails without a patrol get a button that places one.
 * A quiet morning: the trails open as usual, and a blast keeps some of them from closing later today.
 * Panel file (gate R11). The rows are C#'s (avalancheMornings$, SkiHazardSystem.Morning.cs); OverviewPage.tsx passes them down.
 */
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import { AVALANCHE_MORNING, hubTriggers } from "../bindings";
import type { AvalancheMorning, ResortRow } from "../bindings";
import type { LocEntry, Translate } from "../l10n";
import { DANGER_WORDS } from "./hubRules";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { Glyph, LocText, Tip, TipLines, cx, numArg, useTwelveHour, useUnits } from "./parts";
import { snowArg } from "./SnowReport";
import { clockText } from "./trailMapRules";
import styles from "./hub.module.scss";

const WARNING = "Media/Glyphs/Warning.svg";

function DangerTitle({ m, t }: { m: AvalancheMorning; t: Translate }): JSX.Element {
  if (m.quiet && m.choice !== AVALANCHE_MORNING.Blast) return <>{t(HUB_LOC.mornQuietTitle)}</>;
  const word = DANGER_WORDS[m.danger];
  return <LocText entry={HUB_FMT.lookDangerWord} args={{ WORD: word ? t(HUB_LOC[word]) : "–" }} />;
}

/** How many trails, and what happens to them. */
function Detail({ m, time, t }: { m: AvalancheMorning; time: string; t: Translate }): JSX.Element {
  const SNOW = snowArg(m.newCm, useUnits().depthImperial), N = numArg(m.trails, Unit.Integer), one = m.trails === 1;
  if (m.choice === AVALANCHE_MORNING.NoPatrol) return one ? <LocText entry={HUB_FMT.mornBareOne} args={{ SNOW }} /> : <LocText entry={HUB_FMT.mornBare} args={{ SNOW, N }} />;
  if (m.choice === AVALANCHE_MORNING.Blast) return one ? <LocText entry={HUB_FMT.mornBlastedOne} args={{ TIME: time }} /> : <LocText entry={HUB_FMT.mornBlasted} args={{ N, TIME: time }} />;
  if (m.quiet) return one ? <>{t(HUB_LOC.mornQuietOne)}</> : <LocText entry={HUB_FMT.mornQuiet} args={{ N }} />;
  return one ? <LocText entry={HUB_FMT.mornWaitingOne} args={{ SNOW }} /> : <LocText entry={HUB_FMT.mornWaiting} args={{ SNOW, N }} />;
}

/** One line of the choice: its name at the left, when the trails open and the price at the right. */
export function Option({ name, value, tip, on, disabled, onSelect }: {
  name: string; value: JSX.Element | string | null; tip: JSX.Element | string; on: boolean; disabled?: boolean; onSelect: () => void;
}): JSX.Element {
  return (
    <Tip tip={tip}>
      <Button focusKey={FOCUS_DISABLED} variant="flat" className={cx(styles.mornOption, on && styles.buttonOn)} disabled={disabled} onSelect={onSelect}>
        <div className={styles.mornName}>{name}</div>
        {value !== null && <div className={styles.mornValue}>{value}</div>}
      </Button>
    </Tip>
  );
}

export function MorningRow({ m, hut, t }: { m: AvalancheMorning; hut: boolean; t: Translate }): JSX.Element {
  const twelve = useTwelveHour();
  const time = (min: number): string => clockText(min, twelve) ?? "–";
  const C = AVALANCHE_MORNING;
  const bare = m.choice === C.NoPatrol, blasted = m.choice === C.Blast, closed = m.choice === C.Closed;
  const late = m.openMin === -1, wait: [LocEntry, LocEntry] = m.quiet ? [HUB_LOC.mornUsual, HUB_LOC.mornUsualTip] : late ? [HUB_LOC.mornOpen, HUB_LOC.mornOpenTip] : [HUB_LOC.mornWait, HUB_LOC.mornWaitTip];
  const choose = (choice: number) => (): void => { if (m.choice !== choice) hubTriggers.avalancheMorning(m.sign, choice); };
  const act = (entry: LocEntry, onSelect: () => void): JSX.Element => (
    <Button focusKey={FOCUS_DISABLED} variant="flat" className={cx(styles.segButton, styles.lookBring)} onSelect={onSelect}>{t(entry)}</Button>
  );
  return (
    <div className={cx(styles.lookRow, styles.mornRow, bare && styles.lookFault)}>
      <div className={cx(styles.lookMain, styles.mornMain)}>
        <Glyph src={WARNING} className={cx(styles.lookIcon, !m.quiet && styles.glyphWarnTone)} />
        <div className={styles.lookText}>
          <div className={styles.lookTitle}><DangerTitle m={m} t={t} /></div>
          <div className={styles.lookDetail}><Detail m={m} time={time(m.openMin)} t={t} /></div>
        </div>
        {blasted && act(HUB_LOC.mornWatch, () => hubTriggers.focusRun(m.trail))}
        {bare && hut && act(HUB_LOC.mornHut, () => hubTriggers.launch("patrolHut"))}
      </div>
      {!bare && !blasted && (
        <div className={styles.mornOptions}>
          {m.blastMin >= 0 && (
            <Option name={t(HUB_LOC.mornBlast)} on={false} disabled={!m.canPay} onSelect={choose(C.Blast)}
              tip={<TipLines lines={[t(!m.canPay ? HUB_LOC.mergeCardNoMoney : m.quiet ? HUB_LOC.mornBlastQuietTip : HUB_LOC.mornBlastTip),
                m.blastTrails !== m.trails && <LocText entry={HUB_FMT.mornBlastCount} args={{ N: numArg(m.blastTrails, Unit.Integer) }} />]} />}
              value={<LocText entry={HUB_FMT.mornOpensCost} args={{ TIME: time(m.blastMin), COST: numArg(m.cost, Unit.Money) }} />} />
          )}
          <Option name={t(wait[0])} on={!closed} onSelect={choose(C.Wait)}
            tip={<TipLines lines={[t(wait[1]), !m.quiet && (m.later || m.openMin < -1) && t(HUB_LOC.mornLaterTip)]} />}
            value={m.openMin >= 0 ? <LocText entry={HUB_FMT.mornOpens} args={{ TIME: time(m.openMin) }} /> : m.openMin < -1 && !m.quiet ? t(HUB_LOC.mornNotToday) : null} />
          {!m.quiet && <Option name={t(HUB_LOC.mornClosed)} on={closed} onSelect={choose(C.Closed)} tip={t(HUB_LOC.mornClosedTip)} value={null} />}
        </div>
      )}
    </div>
  );
}

/** Another ski area with a choice to make. A click shows it. `head`: of its large blast, or null for its avalanche morning. */
export function MorningAway({ m, head, area, t }: { m: AvalancheMorning | null; head?: JSX.Element; area: ResortRow; t: Translate }): JSX.Element {
  return (
    <div className={styles.lookRow}>
      <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.lookMain }} onSelect={() => hubTriggers.selectResort(area.sign)}>
        <Glyph src={WARNING} className={cx(styles.lookIcon, styles.glyphWarnTone)} />
        <div className={styles.lookText}>
          <div className={styles.lookTitle}>{m ? <DangerTitle m={m} t={t} /> : head}</div>
          <div className={styles.lookDetail}><LocText entry={HUB_FMT.lookOtherArea} args={{ AREA: area.name }} /></div>
        </div>
        <div className={styles.lookGo}><Glyph src="Media/Glyphs/ThickStrokeArrowRight.svg" className={styles.lookGoGlyph} /></div>
      </Button>
      <div className={styles.lookClose} />
    </div>
  );
}
