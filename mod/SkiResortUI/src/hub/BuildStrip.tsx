/*
 * src/hub/BuildStrip.tsx - the build half, the panel's footer (r25 hubbuild, owner pick 2026-12-07: direction C plus B's labeled options).
 * - The family grid: eight labeled families in a fixed 2 x 4 grid (Chairlift, Detachable, Gondola, Tram / Trails, Lodges, Services,
 *   Hazards; hubRules.BUILD_FAMILIES). A family without tiles is drawn dimmed and inert, so nothing moves. A click opens the build half on
 *   that family; a click on the open family closes it and ends a tool it runs (hubRules.familyClick, closeCancel). The ONE dot shows on the
 *   family holding it while another shows; the family that holds the running tool carries the live bar while another shows.
 * - ONE row under it: the shown family's tiles (stripSlots slots, padded at the end, so a tile has one width in every family, T246), or,
 *   while a tool runs in the shown family, the dock (BuildDock.tsx: the active tile, then the tool's labeled options). Both have the tile
 *   height, so every open state has one height and the views above never re-page when a tool starts (T114).
 * - The status row: the follow notice, the tool's key hints (our tools) or its name and price (a vanilla tool), a locked tile's reason, the
 *   merge legend, or the idle next step; at its end the view toggles (ok panel, every state).
 * A tool that engages (a tile, a key, the Start card) opens the build half on its family with the dock; a tool that ends leaves it open on
 * the family's tiles. The Trails family adds three tool tiles on the ok panel (Bowl, Trees, Planner: buildItems TRAILS_ORDER).
 * The strip dims locked tiles with a Lock glyph, not `disabled`: a click shows the reason and still sends launch(id); C# refuses and logs it.
 * BuildStrip reads only the core `build` binding (plus local values), so it is also the contract-mismatch panel's footer (never collapsed,
 * no dock data, no tool tiles, no view toggles). OkFooter reads the rest and passes it as FooterInfo.dock. Every tile and chip is a cs2/ui
 * Button with focusKey={FOCUS_DISABLED} (rule R15).
 * Engine notes: EngineNotes/BuildStrip.tsx.md
 */
import { useEffect, useRef, useState } from "react";
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import {
  GRADE_SCHEME, build$, catTrackDeleteMode$, catTrackSkiWay$, drawRun$, follow$, glade$, gradeScheme$, hubTriggers, keyHints$, liftLine$,
  mergeOverlay$, problems$, quickRuns$, resortLive$, resorts$, selectedResort$, slopeOverlay$,
} from "../bindings";
import type { BuildItemId } from "../bindings";
import { useT } from "../l10n";
import type { Translate } from "../l10n";
import { BUILD_ITEMS, FAMILY_GLYPH, FAMILY_ICON, TOOL_TILE_GLYPH, TRAILS_ORDER, groupBuildItems } from "./buildItems";
import type { OrderedBuildItem, ToolTileId } from "./buildItems";
import {
  BUILD_FAMILIES, FAMILY_COLUMNS, closeCancel, dockFamily, dockTool, dotFamily, dotItem, effectiveFamily, familiesWithTiles, familyClick,
  familyOfItem, familyOfNext, footerOpen, liveOf, nextVariant, shedTileId, stripSlots, toolKeyHints, visibleIds,
} from "./hubRules";
import type { BuildFamily, DockTool, NextVariant } from "./hubRules";
import { buildOpen$, buildShown$, dockMore$, footerShape$, shedLast$ } from "./hubState";
import { BUILD_FAMILY_NAME, BUILD_LABEL, HUB_FMT, HUB_LOC, NEXT_LINE1, sentKeyEntry } from "./hubText";
import { AssetIcon, LocText, Tip, TipLines, cx, numArg } from "./parts";
import { MergeLegend } from "./MergedFold";
import { currentResort, resortEntries } from "./resortData";
import { Dock, KeyHintsView, ViewToggles, dockCells } from "./BuildDock";
import type { DockInfo } from "./BuildDock";
import { GlyphCard, Line1, TileButton, itemTile, kindOf } from "./buildTiles";
import type { TileView } from "./buildTiles";
import styles from "./hub.module.scss";

/* What the footer needs beyond core `build`. */
export interface FooterInfo {
  /* The one dot (null = none). */
  dot: BuildItemId | null;
  next: NextVariant;
  /* The notice: the shown area's name while the 6 s notice runs, else null. */
  followName: string | null;
  /* collapsible: the build half may close (the ok panel). The mismatch panel's footer is always open. */
  collapsible?: boolean;
  /* The ok panel's non-core state: the dock's tools, the tool tiles, the key hints and the view toggles. Absent on the mismatch panel. */
  dock?: DockInfo;
}

export const MISMATCH_FOOTER: FooterInfo = { dot: null, next: "done", followName: null };

export const FOLLOW_NOTICE_MS = 6000;
/** T262: after a click that cancels a tool, the next family click is ignored for this long (a double click must not reopen it). */
const CANCEL_GUARD_MS = 700;

const TOOL_TILES: readonly string[] = ["bowl", "trees", "planner"];
const isToolTile = (x: string): x is ToolTileId => TOOL_TILES.indexOf(x) >= 0;
/** Our tools: the status line shows their key hints (a vanilla tool shows its name and price). */
const OUR_TOOLS: readonly DockTool[] = ["trail", "bowl", "park", "catTrack", "trees", "planner", "liftLine"];

type Tile = OrderedBuildItem | ToolTileId;

/* The family grid. A family is a cs2/ui Button (R15): its card (or glyph card), its name, the dot, the live bar. */
function FamilyGrid({ has, shown, dotFam, liveFam, t, onFamily }: {
  has: ReadonlySet<BuildFamily>; shown: string; dotFam: BuildFamily | null; liveFam: BuildFamily | null; t: Translate; onFamily: (f: BuildFamily) => void;
}): JSX.Element {
  const rows = [BUILD_FAMILIES.slice(0, FAMILY_COLUMNS), BUILD_FAMILIES.slice(FAMILY_COLUMNS)];
  return (
    <div className={styles.famGrid}>
      {rows.map((row, ri) => (
        <div key={ri} className={cx(styles.famRow, ri > 0 && styles.famRowNext)}>
          {row.map((f, i) => {
            const on = f === shown;
            const empty = !has.has(f);
            const glyph = FAMILY_GLYPH[f];
            return (
              <div key={f} className={cx(styles.famCell, i > 0 && styles.famCellNext)} data-family={f}>
                <Tip tip={empty ? t(HUB_LOC.dockFamilyEmpty) : undefined}>
                  <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.famButton, on && styles.famButtonOn, empty && styles.famButtonEmpty) }}
                    selected={on} disabled={empty} onSelect={() => onFamily(f)}>
                    {glyph ? <GlyphCard glyph={glyph} className={styles.famIcon} /> : <AssetIcon src={FAMILY_ICON[f] ?? ""} className={styles.famIcon} />}
                    <div className={styles.famLabel}>{t(BUILD_FAMILY_NAME[f])}</div>
                    {dotFam === f && !on && <div className={styles.buildHintDot} />}
                    {liveFam === f && <div className={styles.famLiveBar} />}
                  </Button>
                </Tip>
              </div>
            );
          })}
        </div>
      ))}
    </div>
  );
}

/* A tool tile's tooltip: its name, why it cannot start (or its fact), and the player's key ("" = unbound: no line). */
function toolTip(t: Translate, name: string, fact: string | null, key: string): JSX.Element {
  return <TipLines lines={[name, fact, key !== "" && <LocText key="key" entry={HUB_FMT.dockKey} args={{ KEY: key }} />]} />;
}

export function BuildStrip({ info }: { info: FooterInfo }): JSX.Element {
  const t = useT();
  const items = useValue(build$);
  const storedShown = useValue(buildShown$);
  const storedOpen = useValue(buildOpen$);
  const more = useValue(dockMore$);
  const shedLast = useValue(shedLast$);
  const [lockedClick, setLockedClick] = useState<BuildItemId | null>(null);
  const d = info.dock ?? null;
  const draw = d ? d.draw : null;

  const visible = visibleIds(items, BUILD_ITEMS);
  const entries: OrderedBuildItem[] = [];
  let activeEntry: OrderedBuildItem | null = null;
  // The active item among ALL sent items (a lodge tier placed from the sign's own upgrade menu counts too)
  for (const g of groupBuildItems(items)) {
    for (const e of g) {
      if (e.item.active && !activeEntry) activeEntry = e;
      if (visible.has(e.id)) entries.push(e);
    }
  }
  const activeId = activeEntry ? activeEntry.id : null;
  const trailEntry = entries.find((e) => e.id === "runGroomed") ?? null;

  // Each family's tiles: build items in build order (the snow sheds as ONE tile: hubRules.shedTileId); Trails in TRAILS_ORDER with the
  // tool tiles (ok panel, with the Trail tile)
  const shedIds = entries.filter((e) => kindOf(e.id) === "shed").map((e) => e.id);
  const shedTile = shedTileId(shedIds, activeId, shedLast);
  const tilesOf = (f: BuildFamily): Tile[] => {
    const mine = entries.filter((e) => familyOfItem(e.id, BUILD_ITEMS) === f && (kindOf(e.id) !== "shed" || e.id === shedTile));
    if (f !== "trails") return mine;
    const out: Tile[] = [];
    for (const id of TRAILS_ORDER) {
      if (isToolTile(id)) {
        if (d && (id !== "bowl" || trailEntry)) out.push(id);
        continue;
      }
      const e = mine.find((x) => x.id === id);
      if (e) out.push(e);
    }
    for (const e of mine) if ((TRAILS_ORDER as readonly string[]).indexOf(e.id) < 0) out.push(e);
    return out;
  };
  const lists = BUILD_FAMILIES.map(tilesOf);
  const has = familiesWithTiles(visible, BUILD_ITEMS, d ? ["trails"] : []);
  const slots = stripSlots(lists.map((l) => l.length));

  const tool = dockTool({
    activeId, activeKind: activeEntry ? kindOf(activeEntry.id) : "",
    trail: { active: !!draw?.active, bowl: !!draw?.bowl, park: !!draw?.park },
    catDelete: !!d?.catDelete, tree: !!d?.glade.active, quickRuns: !!d?.quick.active, liftTool: !!d?.liftLine.active,
  });
  const engaged = tool !== null;
  const toolFam = dockFamily(tool, activeId, BUILD_ITEMS, has);
  const shown = effectiveFamily(storedShown, info.next, has);
  const open = has.size > 0 && footerOpen(storedOpen, engaged, !!info.collapsible);
  const dockOn = open && tool !== null && toolFam !== null && shown === toolFam;

  // A tool that engages opens the build half on its family with the dock (also at mount: the hub opened on a running tool).
  const toolKey = tool ? `${tool}|${activeId ?? ""}` : "";
  useEffect(() => {
    if (!tool) return;
    if (toolFam && buildShown$.value !== toolFam) buildShown$.update(toolFam);
    if (info.collapsible && !buildOpen$.value) buildOpen$.update(true);
    if (dockMore$.value) dockMore$.update(false);
    if (activeId && kindOf(activeId) === "shed" && shedLast$.value !== activeId) shedLast$.update(activeId);
  }, [toolKey]);
  // The shown family follows the idle NEXT step when it changes (not at mount: the remembered family survives closing the hub).
  const prevNext = useRef(info.next);
  useEffect(() => {
    if (prevNext.current === info.next) return;
    prevNext.current = info.next;
    const nf = familyOfNext(info.next, has);
    if (nf) buildShown$.update(nf);
  }, [info.next]);
  // The view pager re-fits on a new footer shape (HubPanel): open / closed only, every open state has one height.
  const shape = open ? "1" : "0";
  useEffect(() => { if (footerShape$.value !== shape) footerShape$.update(shape); }, [shape]);

  const launch = (e: OrderedBuildItem): void => {
    setLockedClick(e.item.locked ? e.id : null);
    hubTriggers.launch(e.id); // also when locked: C# refuses and logs it
  };
  // The Trail tile: a click while the trail mode draws stops the tool; from the bowl or park mode it switches back to the trail mode.
  const trailClick = (e: OrderedBuildItem): void => {
    if (!draw) { launch(e); return; }
    if (draw.active && draw.park) hubTriggers.setDrawRun("park", 0);
    else if (draw.active && draw.bowl) hubTriggers.setDrawRun("bowl", 0);
    else {
      if (!draw.active) hubTriggers.setDrawRun("bowl", 0);
      launch(e);
    }
  };
  const bowlClick = (): void => {
    if (!draw || !trailEntry) return;
    if (draw.active && draw.bowl) { launch(trailEntry); return; }
    hubTriggers.setDrawRun("bowl", 1);
    if (!draw.active) launch(trailEntry);
  };

  const keyOf = (e: OrderedBuildItem): string => {
    if (!d) return "";
    if (e.id === "runGroomed") return d.keys.trail;
    if (e.id === "runCatTrack") return d.keys.catTrack;
    return kindOf(e.id) === "line" ? d.keys.liftLine : "";
  };
  const viewOf = (tile: Tile): TileView => {
    if (typeof tile !== "string") {
      // The shed tile carries the dot of any shed width (the widths share ONE tile)
      const dotHere = info.dot === tile.id || (kindOf(tile.id) === "shed" && !!info.dot && kindOf(info.dot) === "shed");
      const v = itemTile(tile, t, dotHere, () => (tile.id === "runGroomed" ? trailClick(tile) : launch(tile)), keyOf(tile));
      if (tile.id === "runGroomed" && draw) v.active = draw.active && !draw.bowl;
      return v;
    }
    const g = d?.glade;
    const q = d?.quick;
    const base = { key: tile, id: null, icon: "", glyph: TOOL_TILE_GLYPH[tile], locked: false, dot: false };
    if (tile === "bowl") {
      return { ...base, label: t(BUILD_LABEL.bowl), active: !!draw?.active && !!draw.bowl, locked: !!trailEntry?.item.locked, off: false,
        tip: toolTip(t, t(BUILD_LABEL.bowl), t(HUB_LOC.trailBowlNote), d?.keys.trail ?? ""), onClick: bowlClick };
    }
    if (tile === "trees") {
      const on = !!g?.active;
      const off = !g?.available && !on;
      return { ...base, label: t(BUILD_LABEL.trees), active: on, off,
        tip: toolTip(t, t(HUB_LOC.treeTool), on ? null : off ? t(sentKeyEntry(g?.reason, HUB_LOC.treesUnavailable)) : t(HUB_LOC.treeToolTip), d?.keys.glade ?? ""),
        onClick: () => { if (!off) hubTriggers.gladeToggle(); } };
    }
    const on = !!q?.active;
    const off = !q?.available && !on;
    return { ...base, label: t(BUILD_LABEL.planner), active: on, off,
      tip: toolTip(t, t(HUB_LOC.quickTool), on ? null : off ? t(sentKeyEntry(q?.reason, HUB_LOC.quickUnavailable)) : t(HUB_LOC.quickToolTip), d?.keys.planner ?? ""),
      onClick: () => { if (!off) hubTriggers.quickRunsToggle(); } };
  };

  // The dock's tile: the tool's own tile (the lift tool without a lit tile: a lift tool glyph tile that stops it)
  const dockTile = (): TileView | null => {
    switch (tool) {
      case "trail": case "park": return trailEntry ? viewOf(trailEntry) : null;
      case "bowl": return viewOf("bowl");
      case "trees": return viewOf("trees");
      case "planner": return viewOf("planner");
      case "liftLine":
        if (activeEntry) return viewOf(activeEntry);
        return { key: "liftTool", id: null, label: t(HUB_LOC.liftTool), icon: "", glyph: "lift", active: true, locked: false, off: false, dot: false,
          tip: toolTip(t, t(HUB_LOC.liftTool), null, d?.keys.liftLine ?? ""), onClick: () => hubTriggers.liftLineToggle() };
      default: return activeEntry ? viewOf(activeEntry) : null;
    }
  };

  const lastCancel = useRef(0);
  const onFamily = (f: BuildFamily): void => {
    setLockedClick(null);
    const r = familyClick(f, open, shown);
    if (r.cancel && engaged && info.collapsible) {
      const at = Date.now();
      if (at - lastCancel.current < CANCEL_GUARD_MS) return;
      lastCancel.current = at;
      for (const act of closeCancel({ activeId, tree: !!d?.glade.active, quickRuns: !!d?.quick.active, liftTool: !!d?.liftLine.active, catDelete: !!d?.catDelete })) {
        if (act === "launch" && activeId) hubTriggers.launch(activeId);
        else if (act === "tree") hubTriggers.gladeToggle();
        else if (act === "quickRuns") hubTriggers.quickRunsToggle();
        else if (act === "liftTool") hubTriggers.liftLineToggle();
        else if (act === "catDelete") hubTriggers.setCatTrackDeleteMode(false);
      }
    }
    buildShown$.update(r.family);
    buildOpen$.update(r.open);
  };

  const shownIdx = BUILD_FAMILIES.indexOf(shown as BuildFamily);
  const shownTiles = shownIdx >= 0 ? lists[shownIdx] : [];
  const lockedEntry = entries.find((e) => e.id === lockedClick && e.item.locked && familyOfItem(e.id, BUILD_ITEMS) === shown) ?? null;
  const dotFam = dotFamily(info.dot, visible, BUILD_ITEMS);
  const liveFam = open && toolFam && toolFam !== shown ? toolFam : null;

  // The status row
  const merge = d?.mergeOverlay ?? null;
  const mergeOn = !!merge?.armed;
  const hints = d && tool && OUR_TOOLS.indexOf(tool) >= 0
    ? toolKeyHints(tool, d.keys, { liftStep: d.liftLine.state, parkPicking: !!draw?.parkPicking, catDelete: d.catDelete }) : [];
  let line: JSX.Element | null = null;
  let lineCls = styles.buildLineNormal;
  if (has.size === 0) {
    line = <>{t(HUB_LOC.buildEmpty)}</>;
  } else if (info.followName !== null) {
    line = <LocText entry={HUB_FMT.follow} args={{ NAME: info.followName }} />;
  } else if (hints.length > 0) {
    line = null;
  } else if (tool && activeEntry) {
    line = <Line1 id={activeEntry.id} item={activeEntry.item} t={t} />; lineCls = styles.buildLineName;
  } else if (lockedEntry) {
    line = <>{t(sentKeyEntry(lockedEntry.item.reason, HUB_LOC.locked))}</>; lineCls = styles.buildLineLocked;
  } else if (mergeOn && merge?.geometry === false) {
    line = <LocText entry={HUB_FMT.mergeWarnNoGeometry} args={{ M: numArg(merge.reachM, Unit.Length) }} />; lineCls = styles.buildLineWarn;
  } else if (mergeOn) {
    line = <MergeLegend overlay={merge} t={t} />;
  } else {
    const next1 = NEXT_LINE1[info.next];
    line = <>{next1 ? t(next1) : ""}</>;
  }

  let row: JSX.Element | null = null;
  if (open && dockOn && tool) {
    // The active item's same-kind items in its family (the shed widths: the Width row), from every sent item, not the ONE drawn tile
    const siblings = activeEntry ? entries.filter((x) => familyOfItem(x.id, BUILD_ITEMS) === shown && kindOf(x.id) === kindOf(activeEntry!.id)) : [];
    row = <Dock tile={dockTile()} cells={dockCells(tool, d, activeEntry, siblings, t)} more={more} t={t} />;
  } else if (open) {
    const pad = Math.max(0, slots - shownTiles.length);
    row = (
      <div className={styles.buildRow}>
        <div className={styles.buildGroup} style={{ flexGrow: slots }}>
          {shownTiles.map((tile) => {
            const v = viewOf(tile);
            return <div key={v.key} className={styles.buildCell} data-tile={v.key}><TileButton v={v} /></div>;
          })}
          {Array.from({ length: pad }, (_, k) => <div key={`pad${k}`} className={styles.buildCell} />)}
        </div>
      </div>
    );
  }

  return (
    <div className={styles.buildFooter}>
      {has.size > 0 && <FamilyGrid has={has} shown={open ? shown : ""} dotFam={dotFam} liveFam={liveFam} t={t} onFamily={onFamily} />}
      {row}
      <div className={styles.buildStatusRow}>
        {line === null ? <KeyHintsView hints={hints} t={t} /> : <div className={cx(styles.buildStatusLine, lineCls)}>{line}</div>}
        {d && <ViewToggles d={d} t={t} />}
      </div>
    </div>
  );
}

/* The ok panel's footer. It computes FooterInfo from the non-CORE bindings (panel file). */
export function OkFooter(): JSX.Element {
  const t = useT();
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const live = useValue(resortLive$);
  const problems = useValue(problems$);
  const follow = useValue(follow$);
  const mergeOverlay = useValue(mergeOverlay$);   // contract 37: the merge toggle's on state and the legend's counts
  const glade = useValue(glade$);
  const quick = useValue(quickRuns$);
  const liftLine = useValue(liftLine$);
  const catDelete = useValue(catTrackDeleteMode$);
  const skiWay = useValue(catTrackSkiWay$);
  const draw = useValue(drawRun$);
  const keys = useValue(keyHints$);
  const slope = useValue(slopeOverlay$);
  const eu = useValue(gradeScheme$) === GRADE_SCHEME.European;
  const [noticeOn, setNoticeOn] = useState(false);
  const baseline = useRef(follow);

  useEffect(() => {
    if (follow === baseline.current) return undefined;
    baseline.current = follow;
    setNoticeOn(true);
    const id = window.setTimeout(() => setNoticeOn(false), FOLLOW_NOTICE_MS);
    return () => window.clearTimeout(id);
  }, [follow]);

  const e = resortEntries(resorts);
  const cur = currentResort(e, selected);
  const hasSign = e.signs.length > 0;
  const shown = cur.row;
  const unlinked = !!shown && cur.isUnlinked;
  const sign = shown && !unlinked ? shown.sign : null;
  const l = shown ? liveOf(live, sign) : null;
  const info: FooterInfo = {
    dot: dotItem(problems, sign, hasSign),
    next: nextVariant(hasSign, unlinked, l),
    followName: noticeOn && shown ? (unlinked ? t(HUB_LOC.unlinkedEntry) : shown.name) : null,
    collapsible: true,
    dock: {
      draw, keys, glade, quick, liftLine, catDelete: !!catDelete, skiWay: !!skiWay, slope: !!slope, eu,
      mergeTile: hasSign, mergeOverlay,
    },
  };
  return <BuildStrip info={info} />;
}
