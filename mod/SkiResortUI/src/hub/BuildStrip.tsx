/*
 * src/hub/BuildStrip.tsx - the build half, the panel's footer: the family row, the tile row or tool dock, and the status row.
 * The footer grows upward and keeps one shape: the family row sits last, at the panel's bottom edge, and the tile row and the dock share
 * one height, so opening, closing or starting a tool never moves the families or the status row under the mouse.
 * Locked tiles are dimmed with a Lock glyph, never `disabled`: a click shows the reason and still sends launch(id); C# refuses and logs it.
 * BuildStrip reads only the core `build` binding (plus local values), so it is also the contract-mismatch panel's footer. OkFooter (a
 * panel file) reads the rest and passes it as FooterInfo.dock.
 * Every tile and chip is a cs2/ui Button with focusKey={FOCUS_DISABLED} (rule R15).
 * Engine notes: EngineNotes/BuildStrip.tsx.md
 */
import { useEffect, useRef, useState } from "react";
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import {
  GRADE_SCHEME, LIFT_TYPE_IDS, NULL_ENTITY, build$, drawRun$, follow$, glade$, gradeScheme$, hubTriggers, isNullEntity, keyHints$, liftLine$,
  mergeOverlay$, problems$, quickRuns$, resortLive$, resortStars$, resorts$, selectedResort$, signTool$, slopeOverlay$,
} from "../bindings";
import type { BuildItemId } from "../bindings";
import { useT } from "../l10n";
import type { Translate } from "../l10n";
import { BUILD_ITEMS, FAMILY_GLYPH, FAMILY_ICON, TOOL_TILE_GLYPH, TRAILS_ORDER, buildMeta, groupBuildItems, stationRole } from "./buildItems";
import type { OrderedBuildItem, ToolTileId } from "./buildItems";
import {
  BUILD_FAMILIES, closeCancel, dockFamily, dockTool, dotFamily, dotItem, effectiveFamily, familiesWithTiles, familyClick,
  familyOfItem, familyOfNext, footerOpen, liftItemOfType, liftTileType, liftTiles, liveOf, nextVariant, shedTileId, fenceTileId, stripSlots, toolKeyHints, visibleIds,
  SLOPESIDE_M,
} from "./hubRules";
import type { BuildFamily, DockTool, KeyHint, NextVariant } from "./hubRules";
import { buildOpen$, buildShown$, cardOff$, dockMore$, fenceLast$, footerShape$, liftParts$, liftTypeLast$, reshapeRun$, shedLast$, signLast$, toolOn$ } from "./hubState";
import { BUILD_FAMILY_NAME, BUILD_LABEL, HUB_FMT, HUB_LOC, NEXT_LINE1, sentKeyEntry } from "./hubText";
import { AssetIcon, GLYPH_LESS, GLYPH_MORE, Glyph, LocText, Tip, TipLines, cx, numArg, useResetAfter } from "./parts";
import { MergeLegend } from "./BuildingCard";
import { starsOf } from "./starRules";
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
  /* The panel may shrink to a card while a tool runs (a ski area exists and no conversion waits). */
  cardMay?: boolean;
  /* A family the build half turns to when this value arrives, while it has tiles (the conversion card: Trails, the family the old runs
     become). A family click after that works as always. */
  family?: BuildFamily;
  /* The ok panel's non-core state: the dock's tools, the tool tiles, the key hints and the view toggles. Absent on the mismatch panel. */
  dock?: DockInfo;
}

export const MISMATCH_FOOTER: FooterInfo = { dot: null, next: "done", followName: null };

export const FOLLOW_NOTICE_MS = 6000;
/** after a click that cancels a tool, the next family click is ignored for this long (a double click must not reopen it). */
const CANCEL_GUARD_MS = 700;

const TOOL_TILES: readonly string[] = ["trees", "planner", "merge", "signs", "liftParts"];
const isToolTile = (x: string): x is ToolTileId => TOOL_TILES.indexOf(x) >= 0;
/** Tools whose status line is key hints. A vanilla building tool keeps its name and price, with its one hint (Esc) beside it. Signs: the
 *  object tool places them (cost in the sign tooltips). */
const OUR_TOOLS: readonly DockTool[] = ["trail", "bowl", "park", "catTrack", "trees", "planner", "liftLine", "signs"];

type Tile = OrderedBuildItem | ToolTileId;

/* The family grid. A family is a cs2/ui Button (rule R15): its card (or glyph card), its name, the dot, the live bar. */
function FamilyGrid({ has, shown, dotFam, liveFam, t, onFamily }: {
  has: ReadonlySet<BuildFamily>; shown: string; dotFam: BuildFamily | null; liveFam: BuildFamily | null; t: Translate; onFamily: (f: BuildFamily) => void;
}): JSX.Element {
  return (
    <div className={styles.famGrid}>
      {[BUILD_FAMILIES].map((row, ri) => (
        <div key={ri} className={styles.famRow}>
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
                    {on && <div className={styles.famOnBar} />}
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
  const fenceLast = useValue(fenceLast$);
  const liftLast = useValue(liftTypeLast$);
  const signLast = useValue(signLast$);
  const partsOpen = useValue(liftParts$);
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
  const merge = d?.mergeOverlay ?? null;
  const mergeOn = !!merge?.armed;
  const signs = d?.signs ?? null;
  const signOn = !!signs?.active;
  const signTile = !!signs && (signs.kinds.length > 0 || signOn);   // the Safety family's Signs tile (ok panel, a kind offered)

  // the complete lift types (their items are drawn) and the ONE type the Lifts tiles stand for
  const liftTypeOf = (id: BuildItemId): string => buildMeta(id)?.liftType ?? "";
  const isLiftItem = (id: BuildItemId): boolean => kindOf(id) === "station" || kindOf(id) === "line";
  const liftTypes = LIFT_TYPE_IDS.filter((ty) => entries.some((e) => isLiftItem(e.id) && liftTypeOf(e.id) === ty));
  // the key-opened lift tool has no lit item; once its base is picked, C# sends the line's type (liftLine.type), and the tiles follow it
  const activeLiftType = activeEntry && isLiftItem(activeEntry.id) ? liftTypeOf(activeEntry.id) : d?.liftLine.active && d.liftLine.type ? d.liftLine.type : null;
  const liftType = liftTileType(liftTypes, activeLiftType, liftLast);
  // The same lift role in each complete type (the dock's Type row): "base" / "top" for a station, else the line
  const liftRoleItems = (role: "base" | "top" | "line"): OrderedBuildItem[] => {
    const out: OrderedBuildItem[] = [];
    for (const ty of liftTypes) {
      const id = liftItemOfType(BUILD_ITEMS, role, ty);
      const e = id ? entries.find((x) => x.id === id) : undefined;
      if (e) out.push(e);
    }
    return out;
  };

  // Each family's tiles: build items in build order (the snow sheds as ONE tile, the fences as one: hubRules.shedTileId, fenceTileId); Trails in TRAILS_ORDER with the
  // tool tiles (ok panel, with the Trail tile)
  const shedIds = entries.filter((e) => kindOf(e.id) === "shed").map((e) => e.id);
  const shedTile = shedTileId(shedIds, activeId, shedLast);
  const fenceTile = fenceTileId(entries.filter((e) => kindOf(e.id) === "fence").map((e) => e.id), activeId, fenceLast);
  const tilesOf = (f: BuildFamily): Tile[] => {
    const mine = entries.filter((e) => familyOfItem(e.id, BUILD_ITEMS) === f && (kindOf(e.id) !== "shed" || e.id === shedTile) &&
      (kindOf(e.id) !== "fence" || e.id === fenceTile) &&
      (!isLiftItem(e.id) || liftTypeOf(e.id) === liftType));
    if (f === "lodges") return d && (d.mergeTile || mergeOn) ? [...mine, "merge"] : mine;   // the Merge tool tile (ok panel, a sign exists)
    if (f === "lifts") return liftTiles(mine.map((e) => e.id), partsOpen).map((id): Tile => (isToolTile(id) ? id : mine.find((e) => e.id === id)!));
    if (f === "safety") return signTile ? [...mine, "signs"] : mine;   // the Signs tool tile
    if (f !== "trails") return mine;
    const out: Tile[] = [];
    for (const id of TRAILS_ORDER) {
      if (isToolTile(id)) {
        if (d) out.push(id);
        continue;
      }
      const e = mine.find((x) => x.id === id);
      if (e) out.push(e);
    }
    for (const e of mine) if ((TRAILS_ORDER as readonly string[]).indexOf(e.id) < 0) out.push(e);
    return out;
  };
  const lists = BUILD_FAMILIES.map(tilesOf);
  const has = familiesWithTiles(visible, BUILD_ITEMS, d ? (signTile ? ["trails", "safety"] : ["trails"]) : []);
  const slots = stripSlots(lists.map((l) => l.length));

  const tool = dockTool({
    activeId, activeKind: activeEntry ? kindOf(activeEntry.id) : "",
    trail: { active: !!draw?.active, bowl: !!draw?.bowl, park: !!draw?.park, catTrack: !!draw?.catTrack },
    tree: !!d?.glade.active, quickRuns: !!d?.quick.active, liftTool: !!d?.liftLine.active, merge: mergeOn, sign: signOn,
  });
  const engaged = tool !== null;
  const toolFam = dockFamily(tool, activeId, BUILD_ITEMS, has);
  const shown = effectiveFamily(storedShown, info.next, has);
  const open = has.size > 0 && footerOpen(storedOpen, engaged, !!info.collapsible);
  const dockOn = open && tool !== null && toolFam !== null && shown === toolFam;

  // A tool that engages opens the build half on its family with the dock (also at mount: the hub opened on a running tool).
  const toolKey = tool ? `${tool}|${activeId ?? ""}|${signs?.active ?? ""}` : "";
  useEffect(() => {
    if (!tool) return;
    if (toolFam && buildShown$.value !== toolFam) buildShown$.update(toolFam);
    if (info.collapsible && !buildOpen$.value) buildOpen$.update(true);
    if (dockMore$.value) dockMore$.update(false);
    if (activeId && kindOf(activeId) === "shed" && shedLast$.value !== activeId) shedLast$.update(activeId);
    if (activeId && kindOf(activeId) === "fence" && fenceLast$.value !== activeId) fenceLast$.update(activeId);
    if (activeLiftType && liftTypeLast$.value !== activeLiftType) liftTypeLast$.update(activeLiftType);   // the remembered lift type
    if (signs?.active && signLast$.value !== signs.active) signLast$.update(signs.active);   // the remembered sign kind
  }, [toolKey]);
  // The shown family follows the idle NEXT step when it changes (not at mount: the remembered family survives closing the hub).
  const prevNext = useRef(info.next);
  useEffect(() => {
    if (prevNext.current === info.next) return;
    prevNext.current = info.next;
    const nf = familyOfNext(info.next, has);
    if (nf) buildShown$.update(nf);
  }, [info.next]);
  // The family the panel asks for (the conversion card's Trails) once, when it arrives (a family click after that works as always)
  useEffect(() => {
    if (info.family && has.has(info.family) && buildShown$.value !== info.family) buildShown$.update(info.family);
  }, [info.family, !!info.family && has.has(info.family)]);
  // The view pager re-fits on a new footer shape (HubPanel): open / closed only, every open state has one height.
  const shape = open ? "1" : "0";
  useEffect(() => { if (footerShape$.value !== shape) footerShape$.update(shape); }, [shape]);
  // The panel is a small card while a tool runs (HubPanel). The switch is in the lead row, at one place in both sizes.
  const cardOff = useValue(cardOff$);
  const running = info.collapsible && tool ? tool : "";
  useEffect(() => { if (toolOn$.value !== running) toolOn$.update(running); }, [running]);
  useEffect(() => () => toolOn$.update(""), []);   // the hub closed: a tool may end before it opens again

  // the merge overlay is a tool: another tool that starts from a tile disarms it (one tool at a time, as vanilla's)
  const endMerge = (): void => { if (mergeOn) hubTriggers.armMergeOverlay(false); };
  const launch = (e: OrderedBuildItem): void => {
    setLockedClick(e.item.locked ? e.id : null);
    endMerge();
    if (!draw?.active) reshapeRun$.update(NULL_ENTITY);
    hubTriggers.launch(e.id); // also when locked: C# refuses and logs it
  };
  // The Trail tile: a click while the trail mode draws stops the tool; from the bowl or park mode it switches back to the trail mode.
  // no Bowl tile; the Mode chips (BuildDock modeCell) switch Trail / Bowl / Park while the tool runs.
  const trailClick = (e: OrderedBuildItem): void => {
    if (!draw) { launch(e); return; }
    if (draw.active && draw.park) hubTriggers.setDrawRun("park", 0);
    else if (draw.active && draw.bowl) hubTriggers.setDrawRun("bowl", 0);
    else {
      if (!draw.active) hubTriggers.setDrawRun("bowl", 0);
      launch(e);
    }
  };
  // The tile "Use as lodge": arms the merge overlay (ending the tool that runs: one tool at a time), a click while armed disarms it.
  const mergeClick = (): void => {
    if (!d) return;
    if (mergeOn) { hubTriggers.armMergeOverlay(false); return; }
    if (!d.mergeTile) return;
    cancelEngaged(false);
    hubTriggers.armMergeOverlay(true);
  };

  const keyOf = (e: OrderedBuildItem): string => {
    if (!d) return "";
    if (e.id === "runGroomed") return d.keys.trail;
    return kindOf(e.id) === "line" ? d.keys.liftLine : "";
  };
  const viewOf = (tile: Tile): TileView => {
    if (typeof tile !== "string") {
      // The shed tile carries the dot of any shed width (the widths share ONE tile)
      const dotHere = info.dot === tile.id || (kindOf(tile.id) === "shed" && !!info.dot && kindOf(info.dot) === "shed");
      const v = itemTile(tile, t, dotHere, () => (tile.id === "runGroomed" ? trailClick(tile) : launch(tile)), keyOf(tile), d?.stars ?? null);
      if (tile.id === "runGroomed" && draw) v.active = draw.active;   // lit in every mode (Trail, Bowl, Park)
      return v;
    }
    const g = d?.glade;
    const q = d?.quick;
    const base = { key: tile, id: null, icon: "", glyph: TOOL_TILE_GLYPH[tile], locked: false, dot: false };
    if (tile === "signs") {
      // The Signs tile: starts the kind placed last (else the first offered) in the game's object tool; a click while one places stops it.
      return { ...base, label: t(BUILD_LABEL.signs), active: signOn, off: false,
        tip: toolTip(t, t(HUB_LOC.signsTool), t(HUB_LOC.signsTileFact), ""),
        onClick: () => {
          if (!signs) return;
          if (signOn) { hubTriggers.placeSign(""); return; }
          const id = signs.kinds.indexOf(signLast) >= 0 ? signLast : signs.kinds[0];
          if (!id) return;
          endMerge();
          hubTriggers.placeSign(id);
        } };
    }
    if (tile === "liftParts") {
      // Parts shows the single stations. Closed, it carries a station's dot.
      const dot = !partsOpen && !!info.dot && kindOf(info.dot) === "station";
      return { ...base, label: t(BUILD_LABEL.liftParts), active: partsOpen, off: false, dot,
        tip: toolTip(t, t(BUILD_LABEL.liftParts), t(HUB_LOC.liftPartsFact), ""), onClick: () => liftParts$.update(!partsOpen) };
    }
    if (tile === "merge") {
      const noGeometry = mergeOn && merge?.geometry === false;
      const off = !d?.mergeTile && !mergeOn;
      return { ...base, label: t(BUILD_LABEL.merge), active: mergeOn, off,
        tip: <TipLines lines={[t(HUB_LOC.mergeOverlay), t(HUB_LOC.mergeTileFact), mergeOn && !noGeometry && t(HUB_LOC.mergeTileArmed),
          noGeometry && <LocText key="warn" entry={HUB_FMT.mergeWarnNoGeometry} args={{ M: numArg(merge?.reachM ?? 0, Unit.Length) }} />]} />,
        onClick: mergeClick };
    }
    if (tile === "trees") {
      const on = !!g?.active;
      const off = !g?.available && !on;
      return { ...base, label: t(BUILD_LABEL.trees), active: on, off,
        tip: toolTip(t, t(HUB_LOC.treeTool), on ? null : off ? t(sentKeyEntry(g?.reason, HUB_LOC.treesUnavailable)) : t(HUB_LOC.treeToolTip), d?.keys.glade ?? ""),
        onClick: () => { if (!off) { if (!on) endMerge(); hubTriggers.gladeToggle(); } } };
    }
    const on = !!q?.active;
    const off = !q?.available && !on;
    return { ...base, label: t(BUILD_LABEL.planner), active: on, off,
      tip: toolTip(t, t(HUB_LOC.quickTool), on ? null : off ? t(sentKeyEntry(q?.reason, HUB_LOC.quickUnavailable)) : t(HUB_LOC.quickToolTip), d?.keys.planner ?? ""),
      onClick: () => { if (!off) { if (!on) endMerge(); hubTriggers.quickRunsToggle(); } } };
  };

  // The dock's tile: the tool's own tile (the lift tool without a lit tile: a lift tool glyph tile that stops it)
  const dockTile = (): TileView | null => {
    switch (tool) {
      case "trail": case "bowl": case "park": return trailEntry ? viewOf(trailEntry) : null;   // Bowl is a mode, no tile of its own
      case "trees": return viewOf("trees");
      case "merge": return viewOf("merge");
      case "signs": return viewOf("signs");
      case "planner": return viewOf("planner");
      case "liftLine":
        if (activeEntry) return viewOf(activeEntry);
        return { key: "liftTool", id: null, label: t(HUB_LOC.liftTool), icon: "", glyph: "lift", active: true, locked: false, off: false, dot: false,
          tip: toolTip(t, t(HUB_LOC.liftTool), null, d?.keys.liftLine ?? ""), onClick: () => hubTriggers.liftLineToggle() };
      default: return activeEntry ? viewOf(activeEntry) : null;
    }
  };

  const lastCancel = useRef(0);
  // End every engaged tool (hubRules.closeCancel); `merge` false keeps the merge overlay (the Merge tile arms it after this).
  function cancelEngaged(withMerge: boolean): void {
    for (const act of closeCancel({ activeId, tree: !!d?.glade.active, quickRuns: !!d?.quick.active, liftTool: !!d?.liftLine.active,
      merge: withMerge && mergeOn, sign: signOn })) {
      if (act === "launch" && activeId) hubTriggers.launch(activeId);
      else if (act === "tree") hubTriggers.gladeToggle();
      else if (act === "quickRuns") hubTriggers.quickRunsToggle();
      else if (act === "liftTool") hubTriggers.liftLineToggle();
      else if (act === "merge") hubTriggers.armMergeOverlay(false);
      else if (act === "sign") hubTriggers.placeSign("");
    }
  }
  const onFamily = (f: BuildFamily): void => {
    setLockedClick(null);
    const r = familyClick(f, open, shown);
    if (r.cancel && engaged && info.collapsible) {
      const at = Date.now();
      if (at - lastCancel.current < CANCEL_GUARD_MS) return;
      lastCancel.current = at;
      cancelEngaged(true);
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
  const hints = d && tool && OUR_TOOLS.indexOf(tool) >= 0
    ? toolKeyHints(tool, d.keys, { liftStep: d.liftLine.state, picked: !isNullEntity(d.draw.picked) && !(d.draw.pending && !d.draw.direct) }) : [];   // while a drawn trail waits, Del cancels that one
  const backHint = d && tool === "vanilla" ? toolKeyHints(tool, d.keys) : [];
  let sideHints: readonly KeyHint[] = [];
  let line: JSX.Element | null = null;
  let lineCls = styles.buildLineNormal;
  if (has.size === 0) {
    line = <>{t(HUB_LOC.buildEmpty)}</>;
  } else if (info.followName !== null) {
    line = <LocText entry={HUB_FMT.follow} args={{ NAME: info.followName }} />;
  } else if (hints.length > 0) {
    line = null;
  } else if (tool && activeEntry) {
    line = <Line1 id={activeEntry.id} item={activeEntry.item} t={t} />; lineCls = styles.buildLineName; sideHints = backHint;
  } else if (lockedEntry) {
    line = <>{t(sentKeyEntry(lockedEntry.item.reason, HUB_LOC.locked))}</>; lineCls = styles.buildLineLocked;
  } else if (mergeOn && merge?.geometry === false) {
    line = <LocText entry={HUB_FMT.mergeWarnNoGeometry} args={{ M: numArg(merge.reachM, Unit.Length) }} />; lineCls = styles.buildLineWarn;
  } else if (mergeOn) {
    line = <MergeLegend overlay={merge} t={t} />;
  } else if (info.next === "lodge") {
    // the lodge reach in the player's length unit (m, or yd / mi under imperial), not a fixed "800 m"
    line = <LocText entry={HUB_FMT.nextLodge} args={{ DIST: numArg(SLOPESIDE_M, Unit.Length) }} />;
  } else {
    const next1 = NEXT_LINE1[info.next];
    line = <>{next1 ? t(next1) : ""}</>;
  }

  let row: JSX.Element | null = null;
  if (open && dockOn && tool) {
    // The active item's alternatives: the shed widths (the Width row) or the fences (the Type row), from every sent item, not the ONE drawn tile; a lift item's role
    // in each complete lift type (the Type row), the line of each type for the lift tool without a lit tile
    const siblings = tool === "liftLine" && !activeEntry ? liftRoleItems("line")
      : activeEntry && isLiftItem(activeEntry.id) ? liftRoleItems(kindOf(activeEntry.id) === "line" ? "line" : stationRole(activeEntry.id) === "top" ? "top" : "base")
      : activeEntry ? entries.filter((x) => familyOfItem(x.id, BUILD_ITEMS) === shown && kindOf(x.id) === kindOf(activeEntry!.id)) : [];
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
      {/* the BUILD lead heads the tiles or the dock; with the drawer closed (no row) a lead over nothing read as broken */}
      {row && (
        <div className={styles.buildLead}>
          <div className={styles.buildLeadText}>{t(HUB_LOC.buildLead)}</div>
          <div className={styles.buildLeadLine} />
          {running !== "" && info.cardMay && (
            <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.cardSwitch }} onSelect={() => cardOff$.update(!cardOff)}>
              {t(cardOff ? HUB_LOC.cardSmall : HUB_LOC.cardFull)}
              <Glyph src={cardOff ? GLYPH_MORE : GLYPH_LESS} className={styles.cardSwitchGlyph} />
            </Button>
          )}
        </div>
      )}
      {row}
      <div className={styles.buildStatusRow}>
        {line === null ? <KeyHintsView hints={hints} t={t} /> : <div className={cx(styles.buildStatusLine, lineCls)}>{line}</div>}
        {sideHints.length > 0 && <KeyHintsView hints={sideHints} side t={t} />}
        {d && <ViewToggles d={d} t={t} />}
      </div>
      {has.size > 0 && <FamilyGrid has={has} shown={open ? shown : ""} dotFam={dotFam} liveFam={liveFam} t={t} onFamily={onFamily} />}
    </div>
  );
}

/* The ok panel's footer. It computes FooterInfo from the non-CORE bindings (panel file). */
export function OkFooter({ family, cardMay }: { family?: BuildFamily; cardMay: boolean }): JSX.Element {
  const t = useT();
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const live = useValue(resortLive$);
  const problems = useValue(problems$);
  const follow = useValue(follow$);
  const mergeOverlay = useValue(mergeOverlay$);   // the merge toggle's on state and the legend's counts
  const glade = useValue(glade$);
  const quick = useValue(quickRuns$);
  const liftLine = useValue(liftLine$);
  const draw = useValue(drawRun$);
  const keys = useValue(keyHints$);
  const slope = useValue(slopeOverlay$);
  const eu = useValue(gradeScheme$) === GRADE_SCHEME.European;
  const signs = useValue(signTool$);   // the Signs tile and dock
  const stars = useValue(resortStars$);   // what a tile does for the next star
  // The trail tool closed, also while the hub was closed or on another page: no trail edit any more. A refused Edit ends with the next
  // pick or tile.
  useEffect(() => { if (!draw.active) reshapeRun$.update(NULL_ENTITY); }, [draw.active]);
  const [noticeOn, setNoticeOn] = useState(false);
  const baseline = useRef(follow);

  useEffect(() => {
    if (follow === baseline.current) return;
    baseline.current = follow;
    setNoticeOn(true);
  }, [follow]);
  useResetAfter(noticeOn, () => setNoticeOn(false), FOLLOW_NOTICE_MS, [follow]);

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
    cardMay,
    family,
    dock: {
      draw, keys, glade, quick, liftLine, slope: !!slope, eu,
      mergeTile: hasSign, mergeOverlay,   // the Lodges family's Merge tile
      signs,   // the Safety family's Signs tile
      stars: starsOf(stars, sign),
    },
  };
  return <BuildStrip info={info} />;
}
