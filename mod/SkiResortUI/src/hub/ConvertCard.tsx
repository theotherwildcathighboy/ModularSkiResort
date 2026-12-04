/*
 * src/hub/ConvertCard.tsx - the old-run conversion (contract 66, 1.1 PLAN-1.1 T5; DECISIONS 712 Q4 (a), critique W6).
 * A save from an older version holds painted runs. C# (TrailConvertSystem) plans each one as trails or a bowl, writes a backup save on
 * Convert, then keeps the old runs out of service until Keep trails or Undo conversion. This file only shows C#'s state (convert$):
 * - ConvertCard: in place of the panel body while convert$.open. Its phases: Preparing (progress), Offer (the totals, the runs that need
 *   the player's eye, Convert), Saving (the backup), Review (Keep trails, Undo conversion). Decide later hides it.
 * - ConvertLine: one notice line at the top of the body while the card is hidden and a choice is due (W6: a persistent notice), or,
 *   with no choice due, the trails-lost notice (trails a load by an older version took away) with its Dismiss. After a refused
 *   bulldozer click on an old run (convert$.refused, a few seconds), the line and the card show the refusal notice.
 * While the card shows in Offer, C# draws every planned trail on the map. The card decides nothing. The look reuses the Sync card's
 * classes (the same card shape). Panel file: HubPanel subscribes convert$ and passes it down.
 */
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import { CONVERT_PHASE, CONVERT_ROW, hubTriggers } from "../bindings";
import type { ConvertRow, ConvertState } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry } from "../l10n";
import { BAND_NAME, HUB_FMT, HUB_LOC } from "./hubText";
import { LocText, Tip, cx, numArg } from "./parts";
import styles from "./hub.module.scss";

/** A choice is due: the card or its notice line shows. */
export function convertDue(state: ConvertState | null | undefined): boolean {
  return !!state && state.phase !== CONVERT_PHASE.None;
}

/** The notice line shows: a choice is due with the card hidden, or trails were lost. */
export function convertLineShown(state: ConvertState | null | undefined): boolean {
  return !!state && ((convertDue(state) && !state.open) || (!convertDue(state) && state.trailsLost > 0));
}

function ActionButton({ label, tip, disabled, onSelect }: { label: string; tip?: string; disabled?: boolean; onSelect: () => void }): JSX.Element {
  const button = (
    <Button focusKey={FOCUS_DISABLED} variant="flat" className={cx(styles.actionButton, styles.fitText)} disabled={!!disabled} onSelect={onSelect}>
      {label}
    </Button>
  );
  return tip ? <Tip tip={tip}>{button}</Tip> : button;
}

function bandName(band: number): LocEntry {
  return BAND_NAME[band >= 0 && band < BAND_NAME.length ? band : 0];
}

function RowLine({ row }: { row: ConvertRow }): JSX.Element {
  const t = useT();
  const NAME = row.name;
  switch (row.what) {
    case CONVERT_ROW.Lost:
      return <LocText entry={HUB_FMT.convertRowLost} args={{ NAME, MONEY: numArg(row.refund, Unit.Money) }} />;
    case CONVERT_ROW.BowlFeatures:
      return <LocText entry={HUB_FMT.convertRowBowlFeatures} args={{ NAME }} />;
    case CONVERT_ROW.Band:
      return <LocText entry={HUB_FMT.convertRowBand} args={{ NAME, BAND: t(bandName(row.band)), SHAPE: t(bandName(row.shapeBand)) }} />;
    default:
      return <LocText entry={HUB_FMT.convertRowBowl} args={{ NAME }} />;
  }
}

/** The conversion card, in place of the panel body. */
export function ConvertCard({ state }: { state: ConvertState }): JSX.Element {
  const t = useT();
  const later = (): void => hubTriggers.convertCard(false);
  const n = (v: number): JSX.Element | string => numArg(v, Unit.Integer);
  const review = state.phase === CONVERT_PHASE.Review;
  const preparing = state.phase === CONVERT_PHASE.Preparing;
  const saving = state.phase === CONVERT_PHASE.Saving;
  return (
    <div className={styles.syncCard}>
      <Tip tip={t(HUB_LOC.convertTip)}>
        <div className={styles.syncTitle}>{t(HUB_LOC.convertTitle)}</div>
      </Tip>
      {preparing && (
        <div className={styles.syncNote}>
          <LocText entry={HUB_FMT.convertPreparing} args={{ DONE: n(state.done), TOTAL: n(state.total) }} />
        </div>
      )}
      {state.refused && <div className={styles.syncNote}>{t(HUB_LOC.convertRefused)}</div>}
      {!review && state.undone && <div className={styles.syncNote}>{t(HUB_LOC.convertUndone)}</div>}
      {!preparing && !review && (
        <div className={styles.syncNote}>
          <LocText entry={HUB_FMT.convertIntro} args={{ N: n(state.runs) }} />
        </div>
      )}
      {review && (
        <>
          <div className={styles.syncNote}>{t(HUB_LOC.convertReview)}</div>
          <div className={styles.syncNote}>
            <LocText entry={HUB_FMT.convertReviewRuns} args={{ N: n(state.runs), T: n(state.trails) }} />
          </div>
        </>
      )}
      {!preparing && (
        <div className={styles.syncNote}>
          {state.corridors > 0 && <div><LocText entry={HUB_FMT.convertCorridors} args={{ N: n(state.corridors) }} /></div>}
          {state.networks > 0 && <div><LocText entry={HUB_FMT.convertNetworks} args={{ N: n(state.networks), T: n(Math.max(0, state.trails - state.corridors - state.bowls)) }} /></div>}
          {state.bowls > 0 && <div><LocText entry={HUB_FMT.convertBowls} args={{ N: n(state.bowls) }} /></div>}
          {state.lost > 0 && <div><LocText entry={HUB_FMT.convertLost} args={{ N: n(state.lost), MONEY: numArg(state.refund, Unit.Money) }} /></div>}
          {state.bandsKept > 0 && <div><LocText entry={HUB_FMT.convertBands} args={{ N: n(state.bandsKept) }} /></div>}
        </div>
      )}
      {state.rows.length > 0 && (
        <div className={styles.syncNote}>
          {state.rows.map((r, i) => <div key={`${i}:${r.name}`}><RowLine row={r} /></div>)}
          {state.more > 0 && <div><LocText entry={HUB_FMT.convertMore} args={{ N: n(state.more) }} /></div>}
        </div>
      )}
      {!preparing && !review && <div className={styles.syncNote}>{t(HUB_LOC.convertCarry)}</div>}
      {!review && <div className={styles.syncNote}>{t(HUB_LOC.convertFrozen)}</div>}
      {state.phase === CONVERT_PHASE.Offer && !state.backupFailed && <div className={styles.syncNote}>{t(HUB_LOC.convertMap)}</div>}
      {state.phase === CONVERT_PHASE.Offer && (
        <div className={styles.syncNote}>{t(state.backupFailed ? HUB_LOC.convertBackupFailed : HUB_LOC.convertBackup)}</div>
      )}
      {saving && <div className={styles.syncNote}>{t(HUB_LOC.convertSaving)}</div>}
      {review && state.backupName !== "" && (
        <div className={styles.syncNote}>
          <LocText entry={HUB_FMT.convertBackupName} args={{ NAME: state.backupName }} />
        </div>
      )}
      <div className={styles.syncActions}>
        {state.phase === CONVERT_PHASE.Offer && (
          <ActionButton label={t(state.backupFailed ? HUB_LOC.convertRunNoBackup : HUB_LOC.convertRun)} onSelect={() => hubTriggers.convertRun()} />
        )}
        {review && <ActionButton label={t(HUB_LOC.convertKeep)} tip={t(HUB_LOC.convertKeepTip)} onSelect={() => hubTriggers.convertKeep()} />}
        {review && (
          <div className={styles.syncGap}>
            <ActionButton label={t(HUB_LOC.convertUndo)} tip={t(HUB_LOC.convertUndoTip)} onSelect={() => hubTriggers.convertUndo()} />
          </div>
        )}
        <div className={styles.syncGap}>
          <ActionButton label={t(HUB_LOC.convertLater)} disabled={saving} onSelect={later} />
        </div>
      </div>
    </div>
  );
}

/** The notice line while the card is hidden and a choice is due; else the trails-lost notice. */
export function ConvertLine({ state }: { state: ConvertState }): JSX.Element | null {
  const t = useT();
  if (!convertLineShown(state)) return null;
  if (!convertDue(state)) {
    return (
      <div className={styles.syncLine}>
        <LocText entry={HUB_FMT.convertTrailsLost} args={{ N: numArg(state.trailsLost, Unit.Integer) }} />
        <div className={styles.syncGap}>
          <Button focusKey={FOCUS_DISABLED} variant="flat" className={cx(styles.actionButton, styles.fitText)} onSelect={() => hubTriggers.convertCard(false)}>
            {t(HUB_LOC.convertLineDismiss)}
          </Button>
        </div>
      </div>
    );
  }
  const text = state.refused ? HUB_LOC.convertRefused : state.phase === CONVERT_PHASE.Review ? HUB_LOC.convertLineReview : HUB_LOC.convertLineOffer;
  return (
    <div className={styles.syncLine}>
      <Tip tip={t(HUB_LOC.convertFrozen)}>
        <Button focusKey={FOCUS_DISABLED} variant="flat" className={cx(styles.actionButton, styles.fitText)} onSelect={() => hubTriggers.convertCard(true)}>
          {`${t(text)}: ${t(HUB_LOC.convertLineOpen)}`}
        </Button>
      </Tip>
    </div>
  );
}
