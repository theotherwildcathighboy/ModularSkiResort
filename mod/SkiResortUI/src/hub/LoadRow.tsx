/*
 * src/hub/LoadRow.tsx - a trail whose start zone holds so much snow that a blast starts a large avalanche. It stays closed until the blast, or until enough snow has settled.
 * The row on top of the Overview's list names the trail, the size and what lies in the way, before the player decides (fire, or keep it closed). More
than one question in the area is one row that names the trails (LoadsRow), and the player decides in the trail's card.
 * The card has the same facts and the choice, and it says what was chosen. For a trail without a choice the facts are in the line's tooltip.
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
import { avalancheWord } from "./AvalancheSize";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { openTrail, view$ } from "./hubState";
import { Option } from "./MorningRow";
import { Glyph, InfoLine, LocText, Num, Tip, TipLines, cx, numArg } from "./parts";
import styles from "./hub.module.scss";

/** LoadsRow names this many trails. */
const MOST_LINKS = 3;

const count = (n: number) => numArg(n, Unit.Integer);

/** The names of the buildings in the way, one line each, and how many more there are. */
function named(l: SnowLoad): JSX.Element[] {
  const names = l.names.filter((n) => n !== ""), rest = l.buildings - names.length;
  return names.length === 0 ? [] : [...names.map((n, i) => <div key={`n${i}`}>{n}</div>), ...(rest > 0 ? [<LocText key="nm" entry={HUB_FMT.loadMore} args={{ N: count(rest) }} />] : [])];
}

function Size({ l, t }: { l: SnowLoad; t: Translate }): JSX.Element {
  const N = count(l.size), WORD = avalancheWord(l.size, t);
  return l.state === SNOW_LOAD.Bare ? <LocText entry={HUB_FMT.loadBareSize} args={{ WORD, N }} /> : <LocText entry={HUB_FMT.loadSize} args={{ WORD, N }} />;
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

/** The size and what lies in the way, as text. The buildings' names are in a tooltip. */
function Facts({ l, t }: { l: SnowLoad; t: Translate }): JSX.Element {
  const who = named(l);
  return (
    <>
      <div className={styles.lookDetail}><Size l={l} t={t} /></div>
      <div className={styles.loadPath}>
        {facts(l, t).map((f, i) => f.key === "b" && who.length > 0
          ? <Tip key={i} tip={<TipLines lines={who} />}><div className={styles.loadThing}>{f}</div></Tip>
          : <div key={i} className={styles.loadThing}>{f}</div>)}
      </div>
    </>
  );
}

function Choice({ l, t, card }: { l: SnowLoad; t: Translate; card?: boolean }): JSX.Element {
  const S = SNOW_LOAD;
  return (
    <div className={cx(styles.mornOptions, card && styles.loadCard)}>
      <Option name={t(l.cannon ? HUB_LOC.loadCannon : HUB_LOC.mornBlast)} on={l.state === S.Ordered} disabled={!l.canPay && l.state !== S.Ordered}
        tip={<TipLines lines={[t(l.canPay ? HUB_LOC.loadBlastTip : HUB_LOC.mergeCardNoMoney)]} />}
        value={<Num value={l.cost} unit={Unit.Money} />} onSelect={() => { if (l.state !== S.Ordered) hubTriggers.snowLoad(l.trail, S.Ordered); }} />
      <Option name={t(HUB_LOC.loadKeep)} on={l.state === S.Kept} tip={card && l.state === S.Kept ? "" : t(HUB_LOC.loadKeepTip)} value={null}
        onSelect={() => { if (l.state !== S.Kept) hubTriggers.snowLoad(l.trail, S.Kept); }} />
    </div>
  );
}

/** One row for all the questions of the area. */
export function LoadsRow({ of, t }: { of: readonly SnowLoad[]; t: Translate }): JSX.Element {
  const link = (key: string, name: JSX.Element | string, onSelect: () => void): JSX.Element => (
    <Button key={key} focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.headLink, styles.loadLink) }} onSelect={onSelect}>
      <div className={styles.loadLinkName}>{name}</div>
      <Glyph src="Media/Glyphs/ThickStrokeArrowRight.svg" className={styles.headLinkGlyph} />
    </Button>
  );
  const rest = of.length - MOST_LINKS;
  return (
    <div className={cx(styles.lookRow, styles.mornRow)}>
      <div className={cx(styles.lookMain, styles.mornMain)}>
        <Glyph src="Media/Glyphs/Warning.svg" className={cx(styles.lookIcon, styles.glyphWarnTone)} />
        <div className={styles.lookText}>
          <div className={styles.lookTitle}><LocText entry={HUB_FMT.loadMany} args={{ N: count(of.length) }} /></div>
          <div className={styles.lookDetail}>{t(HUB_LOC.loadManyDetail)}</div>
          <div className={styles.loadLinks}>
            {of.slice(0, MOST_LINKS).map((l) => link(`t${l.trail.index}`, l.name, () => openTrail(l.trail)))}
            {rest > 0 && link("more", <LocText entry={HUB_FMT.loadMore} args={{ N: count(rest) }} />, () => view$.update("runs"))}
          </div>
        </div>
      </div>
    </div>
  );
}

export function LoadRow({ l, t }: { l: SnowLoad; t: Translate }): JSX.Element {
  return (
    <div className={cx(styles.lookRow, styles.mornRow)}>
      <div className={cx(styles.lookMain, styles.mornMain)}>
        <Glyph src="Media/Glyphs/Warning.svg" className={cx(styles.lookIcon, styles.glyphWarnTone)} />
        <div className={styles.lookText}>
          <div className={styles.lookTitle}><LocText entry={HUB_FMT.loadTitle} args={{ TRAIL: l.name }} /></div>
          {l.state === SNOW_LOAD.Ordered ? <div className={styles.lookDetail}>{t(HUB_LOC.loadOrdered)}</div> : <Facts l={l} t={t} />}
        </div>
        <Button focusKey={FOCUS_DISABLED} variant="flat" className={cx(styles.segButton, styles.lookBring)} onSelect={() => hubTriggers.focusRun(l.trail)}>{t(HUB_LOC.areaShow)}</Button>
      </div>
      <Choice l={l} t={t} />
    </div>
  );
}

/** The trail card's line, and under it the facts, what the player chose and the choice. Nothing while the load is not high. */
export function LoadLine({ trail, t }: { trail: Entity; t: Translate }): JSX.Element | null {
  const l = useValue(snowLoads$).find((x) => sameEntity(x.trail, trail));
  if (!l) return null;
  const S = SNOW_LOAD, choice = l.state === S.Asks || l.state === S.Kept || l.state === S.Ordered, why = l.state === S.Bare ? HUB_LOC.loadBare : l.state === S.Closed ? HUB_LOC.loadClosed : l.state === S.Auto ? HUB_LOC.loadAuto : HUB_LOC.loadHeld;
  return (
    <>
      <InfoLine label={t(HUB_LOC.loadLabel)} value={t(HUB_LOC.loadHigh)} tip={<TipLines lines={choice ? [t(why)] : [<Size key="s" l={l} t={t} />, ...facts(l, t, true), t(why)]} />} />
      {choice && (
        <>
          <div className={styles.noteArea}>
            <Facts l={l} t={t} />
            {l.state !== S.Asks && <div className={styles.loadChosen}>{t(l.state === S.Ordered ? HUB_LOC.loadOrdered : HUB_LOC.loadKeepTip)}</div>}
          </div>
          <Choice l={l} t={t} card />
        </>
      )}
    </>
  );
}
