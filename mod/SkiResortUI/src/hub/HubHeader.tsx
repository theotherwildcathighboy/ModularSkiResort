/*
 * src/hub/HubHeader.tsx - the panel's title bar: the ski-area selector `‹ [name ▾] › [pen] [fly]` and its buttons, or the plain title.
 * The name button toggles hubState.areaListOpen$; HubPanel draws AreaList as an overlay in our body (no Portal).
 * selectResort and rename go to C#, which may refuse: the UI never assumes, it waits for the pushed value.
 * A hidden button keeps its space (visibility hidden), so the row never shifts. Subscribes view$ (a local value) for the History button.
 * Every button stops mousedown (the Panel title bar is a drag handle) and passes focusKey={FOCUS_DISABLED} (rule R15).
 * Engine notes: EngineNotes/HubHeader.tsx.md
 */
import { useContext, useEffect, useRef } from "react";
import type { MouseEvent, ReactNode, RefObject } from "react";
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import { build$, entityId, hubTriggers, isNullEntity, resorts$, selectedResort$ } from "../bindings";
import type { ResortRow } from "../bindings";
import { LOC, useT } from "../l10n";
import type { Translate } from "../l10n";
import { FitContext, bodyRoom } from "./fit";
import { GLYPH_INFO, resortCountsVariant, resortListCounts } from "./hubRules";
import { IconLegend } from "./iconText";
import { areaListOpen$, historyBack$, view$ } from "./hubState";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { Glyph, LocText, Tip, TipLines, cx, numArg, useRowRename } from "./parts";
import { RenameField } from "./RenameField";
import { findBuildItem } from "./buildItems";
import { tileTip } from "./buildTiles";
import { trailMapTip, useTrailMapOpen } from "./TrailMap";
import { currentResort, entryKey, entrySign, resortEntries, stepResort } from "./resortData";
import historyGlyph from "./HistoryGlyph.svg";
import styles from "./hub.module.scss";

/** The History button's glyph: our own flat bars (the game's CityStatistics.svg is isometric and reads as a blob when masked flat at 16 px).
 *  A webpack asset/resource, like SkiLauncherGlyph.svg. */
const HISTORY_GLYPH: string = historyGlyph;

/* The vanilla close button's guard against the title bar's drag (index.js@686490). */
function noDrag(e: MouseEvent): void {
  e.preventDefault();
  e.stopPropagation();
}

/* The contract-mismatch / no-resort title. */
export function PlainTitle(): JSX.Element {
  const t = useT();
  return <span className={styles.plainTitle}>{t(LOC.title)}</span>;
}

export interface HeaderButtonProps {
  src: string;
  tip: ReactNode;
  onSelect: () => void;
  hidden?: boolean;
  /** A view toggle that is on (the History button while its view shows). */
  selected?: boolean;
}

/* An icon button of the title bar: never starts a drag. `hidden` keeps its space. */
function HeaderButton({ src, tip, onSelect, hidden, selected }: HeaderButtonProps): JSX.Element {
  return (
    <Tip tip={hidden ? undefined : tip}>
      <Button
        variant="icon"
        src={src}
        tinted
        focusKey={FOCUS_DISABLED}
        selected={!!selected}
        className={cx(styles.headerButton, selected && styles.headerButtonOn, hidden && styles.hiddenKeepSpace)}
        onMouseDown={noDrag}
        onSelect={() => {
          if (!hidden) onSelect();
        }}
      />
    </Tip>
  );
}

/* An item's "N runs · N lodges": one text node, singular forms by hubRules.resortCountsVariant. */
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


/* The area name as a plain text button with a chevron. A click opens or closes the AreaList overlay. The Tip is always there (`off`
 * while the list is open or the area is linked): a Tip that came and went remounted the button when the list opened. */
function AreaNameButton({ name, unlinked, t }: { name: string; unlinked: boolean; t: Translate }): JSX.Element {
  const open = useValue(areaListOpen$);
  return (
    <Tip tip={<TipLines lines={[t(HUB_LOC.unlinkedEntry), t(HUB_LOC.unlinkedHint)]} />} off={open || !unlinked}>
      <Button
        focusKey={FOCUS_DISABLED}
        theme={{ button: cx(styles.areaName, open && styles.areaNameOpen) }}
        onMouseDown={noDrag}
        onSelect={() => areaListOpen$.update(!areaListOpen$.value)}
      >
        <div className={cx(styles.areaNameText, unlinked && styles.warnText)}>{name}</div>
        <Glyph src={open ? "Media/Glyphs/StrokeArrowUp.svg" : "Media/Glyphs/StrokeArrowDown.svg"} className={styles.areaChevron} />
      </Button>
    </Tip>
  );
}

/** The overlay can be taller than a short page, and the game's box is only as tall as the page: the body grows with the open overlay, never past
 *  the panel. The height is read two frames after a change, when Gameface has drawn it. */
function useBodyHeight(card: RefObject<HTMLDivElement>, key: string): void {
  const body = useContext(FitContext);
  useEffect(() => {
    let frame = 0;
    const read = (): void => {
      const b = body && body.current, c = card.current;
      if (b && c) b.style.minHeight = `${Math.min(c.offsetTop + c.offsetHeight, bodyRoom(b))}px`;
    };
    frame = window.requestAnimationFrame(() => { frame = window.requestAnimationFrame(read); });
    return () => {
      window.cancelAnimationFrame(frame);
      if (body && body.current) body.current.style.minHeight = "";
    };
  }, [key]);
}

/*
 * The ski-area list, drawn by HubPanel at the top of its content while areaListOpen$ is on (a panel file: resorts$,
 * selectedResort$, build$). It has the same entries and order as the arrows. Picking one sends selectResort and closes the list.
 * The backdrop closes the list too. The last row, "New ski area", starts the Welcome Sign (its tooltip is the sign tile's: name, cost,
 * what it covers, a lock reason). Drawn while C# sends the sign item; lit while its tool runs (a click then stops it, as a tile).
 */
export function AreaList(): JSX.Element | null {
  const t = useT();
  const open = useValue(areaListOpen$);
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const build = useValue(build$);
  const card = useRef<HTMLDivElement>(null);
  useBodyHeight(card, `${open}|${resorts.length}`);
  if (!open) return null;
  const sign = findBuildItem(build, "sign");
  const e = resortEntries(resorts);
  const cur = currentResort(e, selected);
  const curKey = cur.row ? entryKey(cur.row) : "";
  const close = (): void => areaListOpen$.update(false);
  return (
    <>
      <div ref={card} className={cx(styles.overlayCard, styles.overlayTop)}>
        <div className={styles.overlayTitle}>{t(HUB_LOC.resortCaption)}</div>
        {e.entries.map((r) => {
          const key = entryKey(r);
          const isUnlinked = r.kind === 1;
          const on = key === curKey;
          return (
            <Button focusKey={FOCUS_DISABLED} key={key} theme={{ button: cx(styles.overlayItem, on && styles.overlayItemOn) }} selected={on}
              onSelect={() => {
                close();
                if (!on) hubTriggers.selectResort(entrySign(r));
              }}>
              <div className={cx(styles.overlayItemName, isUnlinked && styles.warnText)}>
                {isUnlinked ? t(HUB_LOC.unlinkedEntry) : r.name}
              </div>
              <div className={cx(styles.overlayItemCounts, isUnlinked && styles.warnText)}>
                <ResortCounts row={r} t={t} />
              </div>
            </Button>
          );
        })}
        {sign && (
          <Tip tip={tileTip({ id: "sign", item: sign }, t)}>
            <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.overlayItem, styles.areaNew, sign.active && styles.overlayItemOn) }}
              selected={sign.active} onSelect={() => { close(); hubTriggers.launch("sign"); }}>
              <div className={styles.overlayItemName}>{t(HUB_LOC.resortNew)}</div>
              {sign.locked && <Glyph src="Media/Glyphs/Lock.svg" className={styles.areaNewLock} />}
            </Button>
          </Tip>
        )}
      </div>
    </>
  );
}

/** The header's rename row: the shown area's sign (useRowRename keys rows by idOf, which must be a module function). */
const signId = (r: { entity: ResortRow["sign"] }): string => entityId(r.entity);

export function HubHeader(): JSX.Element {
  const t = useT();
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const { renaming, onPen, onRename, onRenameClose } = useRowRename(signId);
  const mapOpen = useTrailMapOpen();
  const view = useValue(view$);

  const e = resortEntries(resorts);
  const cur = currentResort(e, selected);
  const row = cur.row;
  if (!row || (cur.index < 0 && e.entries.length === 0)) return <PlainTitle />;

  const unlinked = cur.isUnlinked;
  const count = e.entries.length;
  const single = count < 2;
  const sign = { entity: row.sign };
  const isRenaming = !unlinked && renaming === signId(sign);
  const name = unlinked ? t(HUB_LOC.unlinkedShort) : row.name;   // The short form fits the header at text scale 1 (layout-check.js checkOne)

  const go = (step: number): void => {
    const to = stepResort(e, cur, step);
    if (to) hubTriggers.selectResort(to);
  };

  // The pager is one centered group (both arrows hug the name, flexible spaces on both sides), then the
  // action group (pen, fly-to, map), then the legend glyph a little apart: a mark with a tooltip, not a button, so no hover fill.
  return (
    <div className={styles.switcher}>
      <div className={styles.switcherSpace} />
      <HeaderButton src="Media/Glyphs/ThickStrokeArrowLeft.svg" tip={t(HUB_LOC.resortPrev)} hidden={single} onSelect={() => go(-1)} />
      {isRenaming ? (
        <div className={styles.switcherName}>
          <RenameField
            key={signId(sign)}
            initial={row.name}
            className={styles.renameInputHeader}
            onCommit={(text) => (isNullEntity(row.sign) ? onRenameClose() : onRename(sign, text))}
            onClose={onRenameClose}
          />
        </div>
      ) : (
        <AreaNameButton name={name} unlinked={unlinked} t={t} />
      )}
      <HeaderButton src="Media/Glyphs/ThickStrokeArrowRight.svg" tip={t(HUB_LOC.resortNext)} hidden={single} onSelect={() => go(1)} />
      <div className={styles.switcherSpace} />
      <HeaderButton
        src="Media/Glyphs/Pen.svg"
        tip={<TipLines lines={[t(HUB_LOC.rename), t(HUB_LOC.renameTip)]} />}
        hidden={unlinked}
        onSelect={() => { areaListOpen$.update(false); onPen(sign); }}
      />
      <HeaderButton
        src="Media/Game/Icons/MapMarker.svg"
        tip={t(HUB_LOC.resortFly)}
        hidden={unlinked}
        onSelect={() => {
          if (!isNullEntity(row.sign)) hubTriggers.focusBuilding(row.sign);
        }}
      />
      {/* Lit while the trail map is open (trailMap.open, which C# owns): the button, the hotkey and the map's own close all follow it. */}
      <HeaderButton src="Media/Game/Icons/MapTile.svg" tip={trailMapTip(t)} selected={mapOpen} onSelect={() => hubTriggers.trailMapOpen(!mapOpen)} />
      <HeaderButton
        src={HISTORY_GLYPH}
        tip={<TipLines lines={[t(HUB_LOC.tileHistory), t(HUB_LOC.tileTipHistory)]} />}
        selected={view === "history" || view === "season"}
        onSelect={() => {
          if (view === "history") view$.update(historyBack$.value);
          else { if (view !== "season") historyBack$.update(view); view$.update("history"); }
        }}
      />
      {/* The icon legend (icon scheme): an Info glyph styled as a header button, whose tooltip is the symbol table. Hover only. */}
      <Tip tip={<IconLegend t={t} />}>
        <div className={styles.legendInfoBox}>
          <Glyph src={GLYPH_INFO} className={styles.legendInfoGlyph} />
        </div>
      </Tip>
    </div>
  );
}
