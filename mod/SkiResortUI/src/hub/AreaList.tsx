/*
 * src/hub/AreaList.tsx - every ski area with its state, its guests and its result of the month. HubPanel draws it over its content while
 * hubState.areaListOpen$ is on. A click on an area selects it, the shown one has Rename and Show, the last row starts the Welcome Sign.
 * An area with a fault says the fault, the others say the status line's sentence. Only the shown area's lifts have their night and close state
 * (liftRiders$), so the sentence of the others reads the counts C# sends for every area (ResortLive.liftsClosed).
 * Panel file (gate R11): subscribes resorts$, resortStars$, selectedResort$, resortLive$, problems$, lifts$, liftRiders$, history$, city$, convert$, build$.
 * Engine notes: EngineNotes/HubHeader.tsx.md
 */
import { useContext, useEffect, useRef } from "react";
import type { ReactNode, RefObject } from "react";
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import {
  build$, city$, convert$, entityId, history$, hubTriggers, liftRiders$, lifts$, problems$, resortLive$, resortStars$, resorts$, sameEntity, selectedResort$,
} from "../bindings";
import type { ResortRow } from "../bindings";
import { useT } from "../l10n";
import type { Translate } from "../l10n";
import { findBuildItem } from "./buildItems";
import { tileTip } from "./buildTiles";
import { FitContext, bodyRoom } from "./fit";
import { areaLifts, convertWaiting, liftReasons, liftsLimited, liveOf, noLiftRuns, resortCountsVariant, resortListCounts, todaySummer } from "./hubRules";
import { areaListOpen$ } from "./hubState";
import { HUB_FMT, HUB_LOC, monthName } from "./hubText";
import { areaFault, areasTotal, everRan, monthKnown, stepsMissing } from "./overviewRules";
import { Act, Glyph, LocText, Num, SignedNum, StableWidth, Tip, cx, numArg, useNumberSamples, useRowRename } from "./parts";
import { RenameField } from "./RenameField";
import { currentResort, entryKey, entrySign, liftsOf, resortEntries } from "./resortData";
import { StarCount, knownText } from "./ResortStars";
import { starsOf } from "./starRules";
import { BandText, StatusMark, StatusSentence } from "./StatusBlock";
import styles from "./hub.module.scss";

const DASH = "–";

/* The Not linked row's "N trails · N lodges": one text node, singular forms by hubRules.resortCountsVariant. */
function ResortCounts({ row, t }: { row: ResortRow; t: Translate }): JSX.Element {
  const { runs, lodges } = resortListCounts(row);
  const RUNS = numArg(runs, Unit.Integer);
  const LODGES = numArg(lodges, Unit.Integer);
  switch (resortCountsVariant(runs, lodges)) {
    case "one": return <>{t(HUB_LOC.resortCountsOne)}</>;
    case "runOne": return <LocText entry={HUB_FMT.resortCountsRunOne} args={{ LODGES }} />;
    case "lodgeOne": return <LocText entry={HUB_FMT.resortCountsLodgeOne} args={{ RUNS }} />;
    default: return <LocText entry={HUB_FMT.resortCounts} args={{ RUNS, LODGES }} />;
  }
}

/** The overlay can be taller than a short page, and the game's box is only as tall as the page: the body grows with the open overlay, never past
 *  the panel. The height is read two frames after a change, when Gameface has drawn it. */
function useBodyHeight(card: RefObject<HTMLDivElement>, key: string): void {
  const body = useContext(FitContext);
  useEffect(() => {
    const read = (): void => {
      const b = body && body.current, c = card.current;
      if (b && c) b.style.minHeight = `${Math.min(c.offsetTop + c.offsetHeight, bodyRoom(b))}px`;
    };
    let frame = window.requestAnimationFrame(() => { frame = window.requestAnimationFrame(read); });
    return () => {
      window.cancelAnimationFrame(frame);
      if (body && body.current) body.current.style.minHeight = "";
    };
  }, [key]);
}

/** The two number columns, the same width in every row and in the heading. */
function Columns({ guests, net, tone, head }: { guests: ReactNode; net: ReactNode; tone?: number; head?: boolean }): JSX.Element {
  const samples = useNumberSamples();
  return (
    <>
      <StableWidth samples={samples.count} align="end" className={cx(styles.areaCell, head && styles.areaCellHead)}>{guests}</StableWidth>
      <StableWidth samples={samples.money} align="end"
        className={cx(styles.areaCell, head && styles.areaCellHead, !!tone && tone > 0 && styles.scoreGood, !!tone && tone < 0 && styles.scoreBad)}>{net}</StableWidth>
    </>
  );
}
const guestsCell = (n: number): ReactNode => (n >= 0 ? <Num value={n} unit={Unit.Integer} /> : DASH);
const netCell = (n: number | null): ReactNode => (n !== null ? <SignedNum value={Math.round(n)} unit={Unit.Money} /> : DASH);

/** The shown area's sign (useRowRename keys rows by idOf, which must be a module function). */
const signId = (r: { entity: ResortRow["sign"] }): string => entityId(r.entity);

function AreaRows({ t }: { t: Translate }): JSX.Element {
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const live = useValue(resortLive$);
  const problems = useValue(problems$);
  const allLifts = useValue(lifts$);
  const riders = useValue(liftRiders$);
  const history = useValue(history$);
  const city = useValue(city$);
  const stars = useValue(resortStars$);
  const waiting = convertWaiting(useValue(convert$));
  const { renaming, onPen, onRename, onRenameClose } = useRowRename(signId);
  const e = resortEntries(resorts);
  const cur = currentResort(e, selected);
  const curKey = cur.row ? entryKey(cur.row) : "";
  const total = areasTotal(e.signs, live);

  const oneRow = (r: ResortRow): JSX.Element => {
    const key = entryKey(r), on = key === curKey, unlinked = r.kind === 1;
    const l = liveOf(live, unlinked ? null : r.sign);
    const lifts = unlinked ? [] : liftsOf(allLifts, r.sign);
    const counts = riders && riders.ready && sameEntity(riders.sign, r.sign) ? riders.lifts : null;
    // without the night and close state of its lifts, an area whose lifts are all closed says so by C#'s count
    const state = counts || !l || !(l.liftsComplete > 0) || l.liftsClosed < l.liftsComplete ? areaLifts(lifts, counts) : { kind: "closed" as const, stopped: 0 };
    const fault = unlinked ? null : areaFault(r, problems, lifts, l, counts);
    const fresh = stepsMissing(r, lifts) && !everRan(history, r.sign);
    const known = !!l && (unlinked || monthKnown(l)), specialties = unlinked ? "" : knownText(starsOf(stars, r.sign), t);
    return (
      <div key={key} className={cx(styles.areaItem, on && styles.areaItemOn)}>
        <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.areaMain }} selected={on}
          onSelect={() => {
            areaListOpen$.update(false);
            if (!on) hubTriggers.selectResort(entrySign(r));
          }}>
          <div className={styles.areaMark}>
            {fault || unlinked ? <Glyph src="Media/Glyphs/Warning.svg" className={cx(styles.areaWarn, styles.glyphWarnTone)} /> : <StatusMark row={r} live={l} liftsOff={noLiftRuns(state)} />}
          </div>
          <div className={styles.lookText}>
            <div className={styles.areaItemHead}>
              <div className={cx(styles.areaItemName, on && styles.areaNameOn)}>{unlinked ? t(HUB_LOC.unlinkedEntry) : r.name}</div>
              {!unlinked && <StarCount sign={r.sign} />}
            </div>
            <div className={styles.lookDetail}>
              {unlinked ? <ResortCounts row={r} t={t} /> : fault ? <BandText b={fault} t={t} /> : fresh ? t(HUB_LOC.areaNotOpen)
                : <StatusSentence row={r} live={l} lifts={state} limited={!todaySummer(l) && liftsLimited(liftReasons(lifts, counts), state)} waiting={waiting} t={t} />}
            </div>
            {specialties !== "" && <div className={styles.lookDetail}><LocText entry={HUB_FMT.areaKnown} args={{ LIST: specialties }} /></div>}
          </div>
          <Columns guests={guestsCell(l ? l.guestsThisMonth : -1)} net={netCell(known && l ? l.netMonth : null)} tone={known && l ? Math.sign(l.netMonth) : 0} />
        </Button>
        {on && !unlinked && (
          <div className={styles.areaActs}>
            {renaming === signId({ entity: r.sign }) ? (
              <RenameField key={signId({ entity: r.sign })} initial={r.name} className={styles.renameInput}
                onCommit={(text) => onRename({ entity: r.sign }, text)} onClose={onRenameClose} />
            ) : (
              <>
                <Act label={t(HUB_LOC.rename)} tip={t(HUB_LOC.renameTip)} onSelect={() => onPen({ entity: r.sign })} />
                <Act next label={t(HUB_LOC.areaShow)} tip={t(HUB_LOC.resortFly)} onSelect={() => hubTriggers.focusBuilding(r.sign)} />
              </>
            )}
          </div>
        )}
      </div>
    );
  };
  return (
    <>
      <div className={styles.areaHead}>
        <div className={styles.areaHeadName}>{t(HUB_LOC.resortCaption)}</div>
        <Columns head guests={t(HUB_LOC.historyGuests)} net={monthName(city.month, t)} />
      </div>
      {e.signs.map(oneRow)}
      {e.signs.length > 1 && (
        <div className={cx(styles.areaItem, styles.areaTotal)}>
          <div className={styles.areaHeadName}>{t(HUB_LOC.areaAll)}</div>
          <Columns guests={guestsCell(total.guests)} net={netCell(total.net)} tone={total.net !== null ? Math.sign(total.net) : 0} />
        </div>
      )}
      {e.entries.filter((r) => r.kind === 1).map(oneRow)}
    </>
  );
}

function OpenAreaList(): JSX.Element {
  const t = useT();
  const areas = useValue(resorts$).length;
  const sign = findBuildItem(useValue(build$), "sign");
  const card = useRef<HTMLDivElement>(null);
  useBodyHeight(card, String(areas));
  const close = (): void => areaListOpen$.update(false);
  return (
    <div ref={card} className={cx(styles.overlayCard, styles.overlayTop, styles.areaCard)}>
      <AreaRows t={t} />
      {sign && (
        <Tip tip={tileTip({ id: "sign", item: sign }, t)}>
          <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.overlayItem, styles.areaNew, sign.active && styles.overlayItemOn) }}
            selected={sign.active} onSelect={() => { close(); hubTriggers.launch("sign"); }}>
            <div className={styles.areaMark}><Glyph src="Media/Glyphs/Plus.svg" className={styles.areaPlus} /></div>
            <div className={styles.overlayItemName}>{t(HUB_LOC.resortNew)}</div>
            {sign.locked && <Glyph src="Media/Glyphs/Lock.svg" className={styles.areaNewLock} />}
          </Button>
        </Tip>
      )}
    </div>
  );
}

export function AreaList(): JSX.Element | null {
  return useValue(areaListOpen$) ? <OpenAreaList /> : null;
}
