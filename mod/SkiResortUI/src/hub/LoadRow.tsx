/*
 * src/hub/LoadRow.tsx - a trail whose start zone holds so much snow that a blast starts a large avalanche. It stays closed until the blast.
 * The row on top of the Overview's list names the trail, the size and what lies in the way, before the player decides (fire, or keep it closed). More
 * than one question in the area is one row that opens the Trails list (LoadsRow).
 * The trail's card has one line for it, with the same facts in its tooltip, and the choice for a trail that the player keeps closed.
 * Panel file (gate R11). The rows are C#'s (snowLoads$, SkiHazardSystem.Load.cs).
 */
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import type { Entity } from "cs2/utils";
import { SNOW_LOAD, hubTriggers, sameEntity, snowLoads$ } from "../bindings";
import type { SnowLoad } from "../bindings";
import type { Translate } from "../l10n";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { view$ } from "./hubState";
import { Option } from "./MorningRow";
import { Glyph, InfoLine, LocText, Num, Tip, TipLines, cx, numArg } from "./parts";
import styles from "./hub.module.scss";

const count = (n: number) => numArg(n, Unit.Integer);

/** The names of the buildings in the way, one line each, and how many more there are. */
function named(l: SnowLoad): JSX.Element[] {
  const names = l.names.filter((n) => n !== ""), rest = l.buildings - names.length;
  return names.length === 0 ? [] : [...names.map((n, i) => <div key={`n${i}`}>{n}</div>), ...(rest > 0 ? [<LocText key="nm" entry={HUB_FMT.loadMore} args={{ N: count(rest) }} />] : [])];
}

function Size({ l }: { l: SnowLoad }): JSX.Element {
  const N = count(l.size);
  return l.state === SNOW_LOAD.Bare ? <LocText entry={HUB_FMT.loadBareSize} args={{ N }} /> : <LocText entry={HUB_FMT.loadSize} args={{ N }} />;
}

/** Each kind of thing in the way with its number, under one heading; none while nothing is in the way. `names`: the buildings' names follow their number. */
function facts(l: SnowLoad, t: Translate, names?: boolean): JSX.Element[] {
  if (l.buildings + l.roads + l.lifts + l.trails <= 0) return [];
  const out = [<div key="p">{t(HUB_LOC.loadPath)}</div>];
  if (l.buildings > 0) out.push(<LocText key="b" entry={HUB_FMT.loadBuildings} args={{ N: count(l.buildings) }} />, ...(names ? named(l) : []));
  if (l.roads > 0) out.push(<LocText key="r" entry={HUB_FMT.loadRoads} args={{ N: count(l.roads) }} />);
  if (l.lifts > 0) out.push(<LocText key="l" entry={HUB_FMT.loadLifts} args={{ N: count(l.lifts) }} />);
  if (l.trails > 0) out.push(<LocText key="t" entry={HUB_FMT.loadTrails} args={{ N: count(l.trails) }} />);
  return out;
}

function Choice({ l, t }: { l: SnowLoad; t: Translate }): JSX.Element {
  const S = SNOW_LOAD;
  return (
    <div className={styles.mornOptions}>
      <Option name={t(l.cannon ? HUB_LOC.loadCannon : HUB_LOC.mornBlast)} on={l.state === S.Ordered} disabled={!l.canPay && l.state !== S.Ordered}
        tip={<TipLines lines={[t(l.canPay ? HUB_LOC.loadBlastTip : HUB_LOC.mergeCardNoMoney)]} />}
        value={<Num value={l.cost} unit={Unit.Money} />} onSelect={() => { if (l.state !== S.Ordered) hubTriggers.snowLoad(l.trail, S.Ordered); }} />
      <Option name={t(HUB_LOC.loadKeep)} on={l.state === S.Kept} tip={t(HUB_LOC.loadKeepTip)} value={null}
        onSelect={() => { if (l.state !== S.Kept) hubTriggers.snowLoad(l.trail, S.Kept); }} />
    </div>
  );
}

/** One row for all the questions of the area. */
export function LoadsRow({ n, t }: { n: number; t: Translate }): JSX.Element {
  return (
    <div className={cx(styles.lookRow, styles.mornRow)}>
      <div className={cx(styles.lookMain, styles.mornMain)}>
        <Glyph src="Media/Glyphs/Warning.svg" className={cx(styles.lookIcon, styles.glyphWarnTone)} />
        <div className={styles.lookText}>
          <div className={styles.lookTitle}><LocText entry={HUB_FMT.loadMany} args={{ N: count(n) }} /></div>
          <div className={styles.lookDetail}>{t(HUB_LOC.loadManyDetail)}</div>
        </div>
        <Button focusKey={FOCUS_DISABLED} variant="flat" className={cx(styles.segButton, styles.lookBring)} onSelect={() => view$.update("runs")}>{t(HUB_LOC.areaShow)}</Button>
      </div>
    </div>
  );
}

export function LoadRow({ l, t }: { l: SnowLoad; t: Translate }): JSX.Element {
  const who = named(l);
  return (
    <div className={cx(styles.lookRow, styles.mornRow)}>
      <div className={cx(styles.lookMain, styles.mornMain)}>
        <Glyph src="Media/Glyphs/Warning.svg" className={cx(styles.lookIcon, styles.glyphWarnTone)} />
        <div className={styles.lookText}>
          <div className={styles.lookTitle}><LocText entry={HUB_FMT.loadTitle} args={{ TRAIL: l.name }} /></div>
          {l.state === SNOW_LOAD.Ordered ? <div className={styles.lookDetail}>{t(HUB_LOC.loadOrdered)}</div>
            : <>
              <div className={styles.lookDetail}><Size l={l} /></div>
              <div className={styles.loadPath}>
                {facts(l, t).map((f, i) => f.key === "b" && who.length > 0
                  ? <Tip key={i} tip={<TipLines lines={who} />}><div className={styles.loadThing}>{f}</div></Tip>
                  : <div key={i} className={styles.loadThing}>{f}</div>)}
              </div>
            </>}
        </div>
        <Button focusKey={FOCUS_DISABLED} variant="flat" className={cx(styles.segButton, styles.lookBring)} onSelect={() => hubTriggers.focusRun(l.trail)}>{t(HUB_LOC.areaShow)}</Button>
      </div>
      <Choice l={l} t={t} />
    </div>
  );
}

/** The trail card's line. Nothing while the load is not high. */
export function LoadLine({ trail, t }: { trail: Entity; t: Translate }): JSX.Element | null {
  const l = useValue(snowLoads$).find((x) => sameEntity(x.trail, trail));
  if (!l) return null;
  const S = SNOW_LOAD, why = l.state === S.Bare ? HUB_LOC.loadBare : l.state === S.Closed ? HUB_LOC.loadClosed : l.state === S.Auto ? HUB_LOC.loadAuto : l.state === S.Ordered ? HUB_LOC.loadOrdered : HUB_LOC.loadHeld;
  return (
    <>
      <InfoLine label={t(HUB_LOC.loadLabel)} value={t(HUB_LOC.loadHigh)} tip={<TipLines lines={[<Size key="s" l={l} />, ...facts(l, t, true), t(why)]} />} />
      {(l.state === S.Asks || l.state === S.Kept || l.state === S.Ordered) && <Choice l={l} t={t} />}
    </>
  );
}
