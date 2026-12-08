/*
 * src/hub/BuildStrip.tsx - the Build strip, the panel's footer, opened like the game's toolbar (DECISIONS 613).
 * Closed, it is the tab row (Lifts | Runs | Buildings), the chevron and the one dot. A tab click opens it on that tab and never
 * closes it. Only the chevron closes it (T246 Design A, 2026-11-17). It stays open while anything it started is engaged (a build
 * tool, the tree tool, the planner, the lift generator, cat track delete, the merge overlay). It closes when that ends
 * (hubRules.footerOpen / tabClick / chevronClick). T262: a chevron click while one is engaged cancels it (hubRules.chevronCancel), and the
 * strip then closes by itself.
 * Open, every tab is the same three rows: a family row (choice chips, then the tools as vanilla-style icon buttons with their name in the
 * tooltip, hubui round 2026-12-04), ONE tile row, ONE status line, on a band of its own (styles.buildFooter). So the tab row and the tiles never
 * move when the tab changes (DECISIONS 612). T246: every tab's tile row has the same slot count and gap count (hubRules.stripSlots,
 * empty slots padded at the end), so a tile has one width on every tab. The layout check asserts it (tile width, slots, strip height). The Buildings tab shows one family at a time (Lodges: the sign and the lodge tiers.
 * Services: bus depot, school, patrol huts) with the Mergeable buildings chip beside them.
 * The status line says what the tooltip cannot: the follow notice, the active tool and its price, a locked tile's reason, the merge
 * legend, the idle fact. A hovered tile changes nothing (its tooltip has the name, price and hint).
 * The strip dims locked tiles with a Lock glyph, not `disabled`. A click shows the reason and still sends launch(id). C# refuses
 * and logs it.
 * The strip reads only the core `build` binding (plus local pick$), so it is also the contract-mismatch panel's footer (never
 * collapsed). The rest arrives as FooterInfo. Every tile and chip is a Button with focusKey={FOCUS_DISABLED} (rule R15).
 * Engine notes: EngineNotes/BuildStrip.tsx.md
 */
import { useEffect, useRef, useState } from "react";
import { bindLocalValue, useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import { GRADE_SCHEME, build$, catTrackDeleteMode$, follow$, glade$, gradeScheme$, hubTriggers, liftLine$, mergeOverlay$, problems$, quickRuns$, resortLive$, resorts$, selectedResort$, slopeOverlay$ } from "../bindings";
import type { BuildItem, BuildItemId, MergeOverlayState, RunKind } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import {
  BUILD_ITEMS, BUILD_ITEM_ICON, BUILD_RUN_KIND, BUILD_STEP, BUILDING_DRAW, LUXURY_LODGES, LUXURY_PRICE_TOLERANCE, ROAD_OPTIONAL_LODGES, buildMeta, groupBuildItems, stationRole,
} from "./buildItems";
import type { OrderedBuildItem, TerrainFit } from "./buildItems";
import {
  NO_PICK, buildingFamily, dotItem, dotTarget, drawnTabs, effectiveSelection, effectiveTab, footerOpen, footerState, line1Variant, liveOf,
  chevronCancel, chevronClick, nextVariant, optionOf, pickerSets, priceFullWith, stripSlots, tabClick, tabOfDot, tabOfItem, tabOfNext, visibleIds,
} from "./hubRules";
import type { BuildTab, BuildingFamily, DotTarget, NextVariant, PickerSelection, PickerSet, StripRowShape } from "./hubRules";
import { buildFamily$, buildOpen$, buildTab$, footerShape$, toolHover$, toolHoverProps } from "./hubState";
import {
  ASSET_NAME, BUILD_FAMILY, BUILD_LABEL, BUILD_SHORT_RUN, BUILD_TAB, DRAW_LABEL, HUB_FMT, HUB_LOC, LIFT_TYPE, LODGE_BUILDING, NEXT_LINE1,
  RUN_TYPE, sentKeyEntry,
} from "./hubText";
import { AssetIcon, Glyph, LocText, Tip, TipLines, cx, numArg } from "./parts";
import { TOOL_GLYPH } from "./hubIcons";
import type { ToolGlyphName } from "./hubIcons";
import { IconText } from "./iconText";
import { CatTrackDeleteChip, CatTrackSkiWayChip } from "./CatTrackControls";
import { QuickRunsChip } from "./QuickRunsControls";
import { MergeLegend } from "./MergedFold";
import type { TipLine } from "./parts";
import { currentResort, resortEntries } from "./resortData";
import styles from "./hub.module.scss";

/* What the footer needs beyond core `build`. */
export interface FooterInfo {
  /* The one dot (null = none). */
  dot: BuildItemId | null;
  next: NextVariant;
  /* The notice: the shown area's name while the 6 s notice runs, else null. */
  followName: string | null;
  /*
   * Draw the lift generator toggle. Ok panel only: it reads the non-CORE liftLine binding. The cat track tool has no chip of
   * its own since 2026-10-24: the Cat track tile opens it (C# ApplyLaunch).
   */
  liftTool?: boolean;
  /* Draw the Quick runs chip on the Runs tab. Ok panel only: it reads the non-CORE quickRuns binding. */
  quickRuns?: boolean;
  /* Contract 37: draw the Mergeable buildings toggle under the Buildings rows (ok panel with a Welcome Sign), and the overlay's state for it. */
  mergeTile?: boolean;
  mergeOverlay?: MergeOverlayState | null;
  /* collapsible: the strip may close (the ok panel). The mismatch panel's footer is always open. engaged: a mode it started is on
   * (tree tool, planner, lift generator, cat track delete, merge overlay). The strip stays open while one is. */
  collapsible?: boolean;
  engaged?: boolean;
  /* T262: which of the non-tile modes is on (the ok panel reads them), so the chevron can cancel it. */
  modes?: { tree: boolean; quickRuns: boolean; liftTool: boolean; catDelete: boolean };
}


export const MISMATCH_FOOTER: FooterInfo = { dot: null, next: "done", followName: null };

export const FOLLOW_NOTICE_MS = 6000;
/** T262: after a chevron click that cancels a tool, the next chevron click is ignored for this long (a double click must not reopen it). */
const CANCEL_GUARD_MS = 700;

/* The chevron glyphs: the folds' own (fit.tsx), so open / closed reads as a fold does. */
const GLYPH_STRIP_OPEN = "Media/Glyphs/ThickStrokeArrowDown.svg";
const GLYPH_STRIP_CLOSED = "Media/Glyphs/ThickStrokeArrowUp.svg";   // hubui round 2: the strip opens upward, so the closed chevron points up

/* The Buildings-tab kinds that each draw as their own tile group. */
const SPLIT_KINDS: readonly string[] = ["sign", "lodge", "depot", "school", "patrol", "shed"];

/* The pickers' choice for the UI session (local value: nothing is sent to C#. A UI reload resets it). */
export const pick$ = bindLocalValue<PickerSelection>(NO_PICK);

// Index = RunKind. 3 (natural) is drawn separately (two bars). 4 (cat track) is green.
const KIND_STRIPE = ["stripeGroomed", "stripeSnowmaking", "stripeNight", "stripeNight", "stripeCatTrack"] as const;

function nameEntry(id: BuildItemId): LocEntry {
  if (id === "runGroomed") return BUILD_LABEL.run0; // the Run tile draws every piste (R3)
  const kind = BUILD_RUN_KIND[id];
  if (kind !== undefined) return RUN_TYPE[kind];
  return ASSET_NAME[id] ?? HUB_LOC.locked;
}

/* The C# kind of an item ("" for an id this bundle does not know: line1Variant then reads cost / name). */
function kindOf(id: BuildItemId): string {
  const m = buildMeta(id);
  return m ? m.kind : "";
}

function Line1({ id, item, t }: { id: BuildItemId; item: BuildItem; t: Translate }): JSX.Element {
  const NAME = t(nameEntry(id));
  switch (line1Variant(kindOf(id), item)) {
    case "run": return <LocText entry={HUB_FMT.buildLineRun} args={{ NAME, FEE: numArg(item.price ?? -1, Unit.Money), PERHA: numArg(item.pricePerHa ?? -1, Unit.Money) }} />;
    case "lift": return <LocText entry={HUB_FMT.buildLineLift} args={{ NAME, PERKM: numArg(item.costPerKm ?? -1, Unit.Money) }} />;
    case "cost": return <LocText entry={HUB_FMT.buildLineCost} args={{ NAME, COST: numArg(item.cost ?? -1, Unit.Money) }} />;
    default: return <>{NAME}</>;
  }
}

/*
 * A tile's hint (its tooltip), by kind. Stations and lift lines have none: a hint only says what a player cannot
 * find by trying.
 */
function hintEntry(id: BuildItemId): LocEntry | null {
  const kind = BUILD_RUN_KIND[id];
  if (kind !== undefined) return BUILD_SHORT_RUN[kind];
  switch (kindOf(id)) {
    case "sign": return HUB_LOC.buildHintSign;
    case "fence": return HUB_LOC.buildHintFence;
    case "lodge": return HUB_LOC.buildHintLodge;
    case "depot": return HUB_LOC.buildShortDepot;
    case "school": return HUB_LOC.buildShortSchool;
    case "patrol": return HUB_LOC.buildShortPatrol;
    default: return null;
  }
}

function onceValue(id: BuildItemId, item: BuildItem): JSX.Element | string {
  switch (line1Variant(kindOf(id), item)) {
    case "run": return <LocText entry={HUB_FMT.buildOnceRun} args={{ FEE: numArg(item.price ?? -1, Unit.Money), PERHA: numArg(item.pricePerHa ?? -1, Unit.Money) }} />;
    case "lift": return <LocText entry={HUB_FMT.buildOnceLift} args={{ PERKM: numArg(item.costPerKm ?? -1, Unit.Money) }} />;
    case "cost": return numArg(item.cost ?? -1, Unit.Money);
    default: return "–";
  }
}

function monthValue(id: BuildItemId, item: BuildItem, t: Translate): JSX.Element | string {
  const kind: RunKind | undefined = BUILD_RUN_KIND[id];
  if (kind === 3 || kind === 4) return t(HUB_LOC.buildMonthNone); // natural, cat track (no snow bill)
  if (kind !== undefined) {
    return typeof item.monthlyPerHa === "number" && item.monthlyPerHa >= 0
      ? <LocText entry={HUB_FMT.buildMonthRun} args={{ RATE: numArg(item.monthlyPerHa, Unit.Money) }} /> : "–";
  }
  const k = kindOf(id);
  if (k === "line") {
    return typeof item.monthly === "number" && item.monthly >= 0 && typeof item.monthlyPerKm === "number" && item.monthlyPerKm >= 0
      ? <LocText entry={HUB_FMT.buildMonthLift} args={{ BASE: numArg(item.monthly, Unit.Money), PERKM: numArg(item.monthlyPerKm, Unit.Money) }} /> : "–";
  }
  if (k === "station") return t(HUB_LOC.buildMonthStation);
  return t(HUB_LOC.buildMonthNone); // a building with upkeep draws its Upkeep row instead (drawRows)
}

/* The terrain line of each BUILDING_DRAW terrain state (buildItems.ts TerrainFit). */
const TERRAIN_LINE: Readonly<Record<TerrainFit, LocEntry>> = {
  level: HUB_LOC.terrainLevel,
  cut: HUB_LOC.terrainCut,
  slope: HUB_LOC.terrainSlope,
};

/*
 * A building's draw rows, vanilla's asset-panel rows (each only above 0) plus Workers, then its terrain line. The Upkeep row
 * replaces "Per month" on a building the game bills. A station keeps "Per month" (the lift's running cost covers it).
 */
function drawRows(id: BuildItemId, t: Translate): TipLine[] {
  const d = BUILDING_DRAW[id];
  if (!d) return [];
  return [
    d.power > 0 && { label: t(DRAW_LABEL.electricity), value: numArg(d.power, Unit.Power) },
    d.water > 0 && { label: t(DRAW_LABEL.water), value: numArg(d.water, Unit.VolumePerMonth) },
    d.garbage > 0 && { label: t(DRAW_LABEL.garbage), value: numArg(d.garbage, Unit.WeightPerMonth) },
    d.workers > 0 && { label: t(HUB_LOC.buildTipWorkers), value: numArg(d.workers, Unit.Integer) },
    t(TERRAIN_LINE[d.terrain]),
  ];
}

/* The Run tile's options (R3, DECISIONS 578): Groomed off, then the snow guns and lights steps, each paid once per run. */
function runStepRows(item: BuildItem, t: Translate): TipLine[] {
  const n = (v: number | undefined, unit: Unit) => numArg(v ?? -1, unit);
  if (!((item.naturalPrice ?? -1) >= 0)) return [];
  return [
    { label: t(HUB_LOC.buildTipGroomedOff), value: <LocText entry={HUB_FMT.buildStepNatural} args={{ FEE: n(item.naturalPrice, Unit.Money), PERHA: n(item.naturalPerHa, Unit.Money) }} /> },
    { label: t(HUB_LOC.runPropsGuns), value: <LocText entry={HUB_FMT.buildStepAdd} args={{ FEE: n(item.gunsPrice, Unit.Money), PERHA: n(item.gunsPerHa, Unit.Money), RATE: n(item.gunsMonthlyPerHa, Unit.Money) }} /> },
    { label: t(HUB_LOC.runPropsLights), value: <LocText entry={HUB_FMT.buildStepAdd} args={{ FEE: n(item.lightsPrice, Unit.Money), PERHA: n(item.lightsPerHa, Unit.Money), RATE: n(item.lightsMonthlyPerHa, Unit.Money) }} /> },
    t(HUB_LOC.buildTipStepsOnce),
  ];
}

function tileTip(e: OrderedBuildItem, t: Translate): JSX.Element {
  const run = BUILD_RUN_KIND[e.id] !== undefined;
  const k = kindOf(e.id);
  const draw = BUILDING_DRAW[e.id];
  const billed = !!draw && draw.upkeep > 0 && k !== "station";
  const hint = hintEntry(e.id);
  return (
    <TipLines
      lines={[
        t(nameEntry(e.id)),
        { label: t(HUB_LOC.buildTipOnce), value: onceValue(e.id, e.item) },
        billed && draw ? { label: t(DRAW_LABEL.upkeep), value: numArg(draw.upkeep, Unit.MoneyPerMonth) }
          : { label: t(HUB_LOC.buildTipMonth), value: monthValue(e.id, e.item, t) },
        ...drawRows(e.id, t),
        e.item.active ? t(HUB_LOC.buildActive) : hint && t(hint),
        run && t(HUB_LOC.buildTipReshape),
        ...runStepRows(e.item, t),
        ROAD_OPTIONAL_LODGES.has(e.id) && t(HUB_LOC.buildTipRoadOptional), // the cat track chain instead of city utilities
        LUXURY_LODGES.has(e.id) && <LocText key="lux" entry={HUB_FMT.buildTipLuxury} args={{ FULL: numArg(priceFullWith(LUXURY_PRICE_TOLERANCE), Unit.Money) }} />, // the luxury label and its price tolerance
        k === "depot" && t(HUB_LOC.buildTipDepot),
        k === "school" && <IconText key="school" entry={HUB_LOC.buildTipSchool} />,
        k === "patrol" && <IconText key="patrol" entry={HUB_LOC.buildTipPatrol} />,
        e.item.locked && t(sentKeyEntry(e.item.reason, HUB_LOC.locked)),
      ]}
    />
  );
}

function chipLabel(set: PickerSet, value: string, t: Translate): string {
  const e = set === "lift" ? LIFT_TYPE[value] : LODGE_BUILDING[value as BuildItemId];
  return e ? t(e) : value;
}

/* One segmented control (a set with >= 2 options). Chips are cs2/ui Buttons with FOCUS_DISABLED (R15). */
function PickerSetView({ set, options, chosen, dot, t, onPick }: {
  set: PickerSet; options: readonly string[]; chosen: string; dot: DotTarget; t: Translate;
  onPick: (set: PickerSet, value: string) => void;
}): JSX.Element {
  return (
    <div className={styles.pickerSet} style={{ flexGrow: options.length }}>
      {options.map((value, i) => {
        const label = chipLabel(set, value, t);
        const on = value === chosen;
        const dotHere = !!dot && dot.kind === "chip" && dot.set === set && dot.value === value;
        return (
          <div key={value} className={cx(styles.pickerCell, i > 0 && styles.pickerCellNext)}>
            <Button
              focusKey={FOCUS_DISABLED}
              theme={{ button: cx(styles.pickerChip, on && styles.pickerChipOn) }}
              selected={on}
              onSelect={() => onPick(set, value)}
            >
              <div className={styles.pickerLabel}>{label}</div>
              {dotHere && <div className={styles.buildHintDot} />}
            </Button>
          </div>
        );
      })}
    </div>
  );
}

/* A tile's visible label (hubText BUILD_LABEL): by role for stations / lines, by kind or id for the rest, by run kind for runs. */
function labelEntry(id: BuildItemId): LocEntry {
  const rk = BUILD_RUN_KIND[id];
  if (rk !== undefined) return BUILD_LABEL["run" + rk] ?? nameEntry(id);
  switch (kindOf(id)) {
    case "station": return BUILD_LABEL[stationRole(id) === "top" ? "top" : "base"];
    case "line": return BUILD_LABEL.line;
    case "fence": return BUILD_LABEL.fence;
    case "sign": return BUILD_LABEL.sign;
    case "lodge": return LODGE_BUILDING[id] ?? BUILD_LABEL.lodge;
    case "depot": return BUILD_LABEL.depot;
    case "school": return BUILD_LABEL.school;
    case "patrol": return id === "patrolHQ" ? BUILD_LABEL.patrolHQ : BUILD_LABEL.patrolHut;
    case "shed": return BUILD_LABEL[id] ?? nameEntry(id);
    default: return nameEntry(id);
  }
}

/*
 * The tab row. Buttons are cs2/ui Buttons with FOCUS_DISABLED (R15). The ONE dot shows on the tab holding it when that tab is
 * not the one shown. hubui round 2 (critique item 6): the tab that holds the engaged tool, while another tab is shown, carries an
 * accent bar at its foot (liveTab), so the status line's tool name has a visible home. An absolute bar, so the tab's box model stays
 * the chevron's (T300).
 */
function TabBarView({ tabs, tab, dotTab, liveTab, t, onTab, chevron }: {
  tabs: readonly BuildTab[]; tab: string; dotTab: BuildTab | null; liveTab: BuildTab | null; t: Translate; onTab: (id: BuildTab) => void;
  /* T246: the strip's own open / close control at the end of the row (collapsible footers only). */
  chevron?: { open: boolean; onClick: () => void };
}): JSX.Element {
  return (
    <div className={styles.tabRow}>
      {tabs.map((id, i) => {
        const label = t(BUILD_TAB[id]);
        const on = id === tab;
        return (
          <div key={id} className={cx(styles.pickerCell, i > 0 && styles.pickerCellNext)}>
            <Button
              focusKey={FOCUS_DISABLED}
              theme={{ button: cx(styles.tabButton, on && styles.tabButtonOn) }}
              selected={on}
              onSelect={() => onTab(id)}
            >
              <div className={styles.tabLabel}>{label}</div>
              {dotTab === id && !on && <div className={styles.buildHintDot} />}
              {liveTab === id && !on && <div className={styles.tabLiveBar} />}
            </Button>
          </div>
        );
      })}
      {chevron && (
        <div className={styles.tabChevronCell}>
          <Button
            focusKey={FOCUS_DISABLED}
            theme={{ button: styles.tabChevron }}
            onSelect={chevron.onClick}
          >
            <Glyph src={chevron.open ? GLYPH_STRIP_OPEN : GLYPH_STRIP_CLOSED} className={styles.tabChevronGlyph} />
          </Button>
        </div>
      )}
    </div>
  );
}

/* The Buildings tab's family chips (one tile row on every tab): the ONE dot shows on the family holding it when it is not the one shown. */
function FamilySetView({ family, dotFamily, t, onFamily }: {
  family: BuildingFamily; dotFamily: BuildingFamily | null; t: Translate; onFamily: (f: BuildingFamily) => void;
}): JSX.Element {
  const fams: readonly BuildingFamily[] = ["lodges", "services"];
  return (
    <div className={styles.pickerSet} style={{ flexGrow: 2 }}>
      {fams.map((f, i) => {
        const on = f === family;
        return (
          <div key={f} className={cx(styles.pickerCell, i > 0 && styles.pickerCellNext)}>
            <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.pickerChip, on && styles.pickerChipOn) }} selected={on} onSelect={() => onFamily(f)}>
              <div className={styles.pickerLabel}>{t(BUILD_FAMILY[f])}</div>
              {dotFamily === f && !on && <div className={styles.buildHintDot} />}
            </Button>
          </div>
        );
      })}
    </div>
  );
}

/*
 * The Buildings tab's Mergeable buildings tool: it arms the merge overlay (contract 37). While it is on, the status line carries the legend.
 * hubui (2026-12-04): an icon button at the row's end like every strip tool (styles.toolButton); its name leads the tooltip.
 */
function MergeChip({ on, overlay, t }: { on: boolean; overlay: MergeOverlayState | null | undefined; t: Translate }): JSX.Element {
  const noGeometry = on && overlay?.geometry === false;
  return (
    <div className={styles.toolSet}>
      <div className={styles.toolCell} data-tool="merge" {...toolHoverProps("merge")}>
        <Tip tip={<TipLines lines={[t(HUB_LOC.mergeOverlay), t(HUB_LOC.mergeTileFact), on && !noGeometry && t(HUB_LOC.mergeTileArmed),
          noGeometry && <LocText entry={HUB_FMT.mergeWarnNoGeometry} args={{ M: numArg(overlay?.reachM ?? 0, Unit.Length) }} />]} />} up>
          <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.toolButton, on && styles.toolButtonOn) }} selected={on}
            onSelect={() => hubTriggers.armMergeOverlay(!on)}>
            <Glyph src={TOOL_GLYPH.merge} className={styles.toolGlyph} />
          </Button>
        </Tip>
      </div>
    </div>
  );
}

/*
 * The Lifts tab's lift generator toggle (the tree tool's pattern): on / off. C# refuses it when the tool is not armed.
 * hubui (2026-12-04): an icon button at the row's end, after a divider; the lift type chips take the rest of the row.
 */
function LiftToolSet({ t }: { t: Translate }): JSX.Element {
  const g = useValue(liftLine$);
  const available = !!g?.available;
  const active = !!g?.active;
  const fact = active ? null : !available ? t(HUB_LOC.liftToolUnavailable) : t(HUB_LOC.liftToolTip);
  return (
    <div className={styles.toolSet}>
      <div className={styles.toolCell} data-tool="liftTool" {...toolHoverProps("lift")}>
        <Tip tip={<TipLines lines={[t(HUB_LOC.liftTool), fact]} />} up>
          <Button
            focusKey={FOCUS_DISABLED}
            disabled={!available && !active}
            theme={{ button: cx(styles.toolButton, active && styles.toolButtonOn, !available && !active && styles.toolButtonOff) }}
            selected={active}
            onSelect={() => hubTriggers.liftLineToggle()}
          >
            <Glyph src={TOOL_GLYPH.lift} className={styles.toolGlyph} />
          </Button>
        </Tip>
      </div>
    </div>
  );
}

/*
 * The Runs tab's family row: the glade (tree) tool's on / off, and on the ok panel the Quick runs and Delete cat tracks chips beside
 * it. The row reads the CORE glade binding only. The Runs view shows its rows while the tool is on.
 */
function TreeToolSet({ t, quick }: { t: Translate; quick: boolean }): JSX.Element {
  const g = useValue(glade$);
  const available = !!g?.available;
  const active = !!g?.active;
  const fact = active ? null
    : !available ? t(sentKeyEntry(g?.reason, HUB_LOC.treesUnavailable))
      : t(HUB_LOC.treeToolTip);
  // hubui (2026-12-04): icon buttons like vanilla's tool options (the text chips cut "Resort ...", "Delete ...", "Slope c..."). Round 2: the
  // row has the other tabs' grammar (choices left, tools at the row's end): the tools that build or shape, a divider, then the one view
  // (slope colors). The Trail map button left the strip: the header's map button is the same toggle, and its diamond read as the black rating.
  return (
    <>
      <div className={styles.toolSpacer} />
      <div className={styles.toolSet}>
        <div className={styles.toolCell} data-tool="tree" {...toolHoverProps("tree")}>
          <Tip tip={<TipLines lines={[t(HUB_LOC.treeTool), fact]} />} up>
            <Button
              focusKey={FOCUS_DISABLED}
              disabled={!available && !active}
              theme={{ button: cx(styles.toolButton, active && styles.toolButtonOn, !available && !active && styles.toolButtonOff) }}
              selected={active}
              onSelect={() => hubTriggers.gladeToggle()}
            >
              <Glyph src={TOOL_GLYPH.tree} className={styles.toolGlyph} />
            </Button>
          </Tip>
        </div>
        {quick && <QuickRunsChip t={t} />}
        {quick && <CatTrackDeleteChip t={t} />}
        {quick && <CatTrackSkiWayChip t={t} />}
      </div>
      {quick && <div className={styles.toolSep} />}
      {quick && (
        <div className={styles.toolSet}>
          <SlopeOverlayChip t={t} />
        </div>
      )}
    </>
  );
}

/*
 * Contract 60 (T253): the Runs tab's Slope colors chip, the last of the row. It shows the ShowSlopeOverlay option (slopeOverlay$, C# owns it:
 * the toggle key (unbound by default) and the Options page change it too, and it is saved). The tip gives the band limits of the run grading in use.
 * Always drawn on the ok panel; focusKey={FOCUS_DISABLED} (R15).
 */
function SlopeOverlayChip({ t }: { t: Translate }): JSX.Element {
  const on = !!useValue(slopeOverlay$);
  const eu = useValue(gradeScheme$) === GRADE_SCHEME.European;
  return (
    <div className={styles.toolCell} data-tool="slope" {...toolHoverProps("slope")}>
      <Tip tip={<TipLines lines={[t(HUB_LOC.slopeOverlay), t(eu ? HUB_LOC.slopeOverlayTipEu : HUB_LOC.slopeOverlayTip)]} />} up>
        <Button
          focusKey={FOCUS_DISABLED}
          theme={{ button: cx(styles.toolButton, on && styles.toolButtonOn) }}
          selected={on}
          onSelect={() => hubTriggers.setSlopeOverlay(!on)}
        >
          <Glyph src={TOOL_GLYPH.slope} className={styles.toolGlyph} />
        </Button>
      </Tip>
    </div>
  );
}

export function BuildStrip({ info }: { info: FooterInfo }): JSX.Element {
  const t = useT();
  const items = useValue(build$);
  const sel = useValue(pick$);
  const storedTab = useValue(buildTab$);
  const storedOpen = useValue(buildOpen$);
  const storedFamily = useValue(buildFamily$);
  const [lockedClick, setLockedClick] = useState<BuildItemId | null>(null);
  const mergeTile = !!info.mergeTile;
  const mergeOn = mergeTile && !!info.mergeOverlay?.armed;

  const sets = pickerSets(items, BUILD_ITEMS);
  const eff = effectiveSelection(sets, sel);
  const visible = visibleIds(items, BUILD_ITEMS, sel);
  const all = groupBuildItems(items);
  const tabs = drawnTabs(visible, BUILD_ITEMS);
  const tab = effectiveTab(tabs, storedTab, info.next);
  const dot = dotTarget(info.dot, items, BUILD_ITEMS, sel);
  const dotTab = tabOfDot(dot, BUILD_ITEMS);
  const dotFamily: BuildingFamily | null = dot && dot.kind === "tile" && dotTab === "buildings" ? buildingFamily(kindOf(dot.id as BuildItemId)) : null;

  let activeEntry: OrderedBuildItem | null = null;
  let lockedEntry: OrderedBuildItem | null = null;
  // The strip looks up the active item among ALL sent items: a lodge tier placed from the sign's own upgrade menu may not be the
  // chosen one yet (the effect below chooses it).
  for (const g of all) {
    for (const e of g) {
      if (e.item.active && !activeEntry) activeEntry = e;
      if (e.id === lockedClick && e.item.locked && visible.has(e.id) && tabOfItem(e.id, BUILD_ITEMS) === tab) lockedEntry = e;
    }
  }
  const activeId = activeEntry ? activeEntry.id : null;
  const engaged = !!activeEntry || !!info.engaged || mergeOn;
  const open = tabs.length > 0 && footerOpen(storedOpen, engaged, !!info.collapsible);

  // The Buildings tab's family: the chosen one, unless only the other has tiles
  const famHas = (f: BuildingFamily): boolean => all.some((g) => g.some((e) => visible.has(e.id)
    && tabOfItem(e.id, BUILD_ITEMS) === "buildings" && buildingFamily(kindOf(e.id)) === f));
  const bothFamilies = famHas("lodges") && famHas("services");
  const family: BuildingFamily = bothFamilies ? (storedFamily === "services" ? "services" : "lodges") : famHas("services") ? "services" : "lodges";

  // A tab's tile groups (BUILD_GROUPS keeps its shape. The split is drawing only: the sign and each building kind on its own)
  const splitKey = (id: BuildItemId): string => { const k = kindOf(id); return SPLIT_KINDS.indexOf(k) >= 0 ? k : "rest"; };
  const groupsOf = (tb: string, fam: BuildingFamily): OrderedBuildItem[][] => {
    const out: OrderedBuildItem[][] = [];
    for (const g of all) {
      let cur: OrderedBuildItem[] = [];
      for (const e of g) {
        if (!visible.has(e.id) || tabOfItem(e.id, BUILD_ITEMS) !== tb) continue;
        if (tb === "buildings" && buildingFamily(kindOf(e.id)) !== fam) continue;
        if (cur.length > 0 && splitKey(cur[0].id) !== splitKey(e.id)) { out.push(cur); cur = []; }
        cur.push(e);
      }
      if (cur.length > 0) out.push(cur);
    }
    return out;
  };
  const groups = groupsOf(tab, family);
  // T246: one slot count and one gap count for every tab and family, so the tiles keep their width when the tab changes
  const rowShapes: StripRowShape[] = [];
  for (const tb of tabs) {
    const fams: readonly BuildingFamily[] = tb === "buildings" ? ["lodges", "services"] : ["lodges"];
    for (const fam of fams) {
      const gs = groupsOf(tb, fam);
      if (gs.length > 0) rowShapes.push({ tiles: gs.reduce((n, g) => n + g.length, 0), groups: gs.length });
    }
  }
  const strip = stripSlots(rowShapes);
  const shownTiles = groups.reduce((n, g) => n + g.length, 0);
  const padSlots = Math.max(0, strip.slots - shownTiles);
  const padGaps = Math.max(0, strip.gaps - Math.max(0, groups.length - 1));

  // When an item becomes the active tool, the effect chooses its option (an item of another tier or type) and its family.
  useEffect(() => {
    const opt = optionOf(activeId, BUILD_ITEMS);
    if (opt) {
      const cur = pick$.value ?? NO_PICK;
      if (opt.set === "lodge" && cur.lodge !== opt.value) pick$.update({ lodge: opt.value, lift: cur.lift });
      else if (opt.set === "lift" && cur.lift !== opt.value) pick$.update({ lodge: cur.lodge, lift: opt.value });
    }
    if (activeId && tabOfItem(activeId, BUILD_ITEMS) === "buildings") {
      const f = buildingFamily(kindOf(activeId));
      if (buildFamily$.value !== f) buildFamily$.update(f);
    }
  }, [activeId]);

  // The tab follows the active tool (a tool started elsewhere, e.g. the Start card's button) and the idle NEXT step when it
  // changes. It does not follow at mount, so the remembered tab survives closing and reopening the hub.
  useEffect(() => {
    const at = tabOfItem(activeId, BUILD_ITEMS);
    if (at && buildTab$.value !== at) buildTab$.update(at);
  }, [activeId]);
  const prevNext = useRef(info.next);
  useEffect(() => {
    if (prevNext.current === info.next) return;
    prevNext.current = info.next;
    const nt = tabOfNext(info.next);
    if (nt) buildTab$.update(nt);
  }, [info.next]);

  // Like the game's toolbar: when what the strip started ends, it closes
  const wasEngaged = useRef(engaged);
  useEffect(() => {
    if (wasEngaged.current && !engaged && info.collapsible) buildOpen$.update(false);
    wasEngaged.current = engaged;
  }, [engaged]);

  // The view pager re-fits on a new footer shape (HubPanel). T246: open / closed only. Every tab has one shape, so a tab change
  // no longer re-fits the view above.
  const shape = open ? "1" : "0";
  useEffect(() => { if (footerShape$.value !== shape) footerShape$.update(shape); }, [shape]);

  const state = footerState(tabs.length > 0, info.followName !== null, !!activeEntry, !!lockedEntry);
  // hubui round 2: the tool names come from the tooltips' own first lines (no new strings). A hovered name counts only while its tab
  // shows it. The engaged tool's tab: a build tile's tab, else the mode's.
  const hovered = useValue(toolHover$);
  const hoverName = open && (TAB_TOOLS[tab] ?? []).indexOf(hovered as ToolGlyphName) >= 0 ? TOOL_NAME[hovered as ToolGlyphName] : null;
  const modeTool = engagedTool(info.modes);
  const liveTabOf: BuildTab | null = activeId ? tabOfItem(activeId, BUILD_ITEMS) : modeTool ? TOOL_TAB[modeTool] : mergeOn ? "buildings" : null;
  const liveTab = open && liveTabOf !== tab ? liveTabOf : null;

  let line: JSX.Element;
  let lineCls = styles.buildLineNormal;
  if (state === "empty") {
    line = <>{t(HUB_LOC.buildEmpty)}</>;
  } else if (state === "follow") {
    line = <LocText entry={HUB_FMT.follow} args={{ NAME: info.followName ?? "" }} />;
  } else if (hoverName) {
    line = <>{t(hoverName)}</>; lineCls = styles.buildLineName;
  } else if (state === "active" && activeEntry) {
    line = <Line1 id={activeEntry.id} item={activeEntry.item} t={t} />; lineCls = styles.buildLineName;
  } else if (state === "locked" && lockedEntry) {
    line = <>{t(sentKeyEntry(lockedEntry.item.reason, HUB_LOC.locked))}</>; lineCls = styles.buildLineLocked;
  } else if (modeTool) {
    line = <>{t(TOOL_NAME[modeTool])}</>; lineCls = styles.buildLineName;
  } else if (mergeOn && info.mergeOverlay?.geometry === false) {
    line = <LocText entry={HUB_FMT.mergeWarnNoGeometry} args={{ M: numArg(info.mergeOverlay.reachM, Unit.Length) }} />; lineCls = styles.buildLineWarn;
  } else if (mergeOn) {
    line = <MergeLegend overlay={info.mergeOverlay} t={t} />;
  } else {
    const next1 = NEXT_LINE1[info.next];
    line = <>{next1 ? t(next1) : ""}</>;
  }

  const click = (e: OrderedBuildItem): void => {
    setLockedClick(e.item.locked ? e.id : null);
    hubTriggers.launch(e.id); // also when locked: C# refuses and logs it
  };
  const onPick = (set: PickerSet, value: string): void => {
    const cur = pick$.value ?? NO_PICK;
    pick$.update(set === "lodge" ? { lodge: value, lift: cur.lift } : { lodge: cur.lodge, lift: value });
  };
  const onTab = (id: BuildTab): void => {
    setLockedClick(null);
    const next = tabClick(id);
    buildTab$.update(next.tab);
    buildOpen$.update(next.open);
  };
  // A cancel is a toggle on C#'s side and the bindings lag a frame or two: a second click inside this window would open the tool again
  const lastCancel = useRef(0);
  const onChevron = (): void => {
    setLockedClick(null);
    if (engaged) {
      const at = Date.now();
      if (at - lastCancel.current < CANCEL_GUARD_MS) return;
      lastCancel.current = at;
      // T262: cancel what is engaged, then close. The effect above closes it too once the bindings say it ended; this closes it now.
      const modes = info.modes;
      for (const act of chevronCancel({ activeId, tree: !!modes?.tree, quickRuns: !!modes?.quickRuns, liftTool: !!modes?.liftTool,
        catDelete: !!modes?.catDelete, merge: mergeOn })) {
        if (act === "launch" && activeId) hubTriggers.launch(activeId);
        else if (act === "tree") hubTriggers.gladeToggle();
        else if (act === "quickRuns") hubTriggers.quickRunsToggle();
        else if (act === "liftTool") hubTriggers.liftLineToggle();
        else if (act === "catDelete") hubTriggers.setCatTrackDeleteMode(false);
        else if (act === "merge") hubTriggers.armMergeOverlay(false);
      }
    }
    buildOpen$.update(chevronClick(open, engaged));
  };
  const onFamily = (f: BuildingFamily): void => {
    setLockedClick(null);
    buildFamily$.update(f);
  };

  return (
    <div className={styles.buildFooter}>
      {tabs.length > 0 && (
        <TabBarView tabs={tabs} tab={open ? tab : ""} dotTab={dotTab} liveTab={liveTab} t={t} onTab={onTab}
          chevron={info.collapsible ? { open, onClick: onChevron } : undefined} />
      )}
      {open && (
        <div className={styles.pickerRow}>
          {tab === "lifts" && sets.lift.length > 0 && <PickerSetView set="lift" options={sets.lift} chosen={eff.lift} dot={dot} t={t} onPick={onPick} />}
          {tab === "lifts" && (sets.lift.length < 2 || !info.liftTool) && <div className={styles.toolSpacer} />}
          {tab === "lifts" && sets.lift.length > 1 && info.liftTool && <div className={styles.toolSep} />}
          {tab === "lifts" && info.liftTool && <LiftToolSet t={t} />}
          {tab === "buildings" && bothFamilies && <FamilySetView family={family} dotFamily={dotFamily} t={t} onFamily={onFamily} />}
          {tab === "buildings" && !bothFamilies && <div className={styles.toolSpacer} />}
          {tab === "buildings" && bothFamilies && mergeTile && <div className={styles.toolSep} />}
          {tab === "buildings" && mergeTile && <MergeChip on={mergeOn} overlay={info.mergeOverlay} t={t} />}
          {tab === "runs" && <TreeToolSet t={t} quick={!!info.quickRuns} />}
        </div>
      )}
      {open && (
        <div className={styles.buildRow}>
          {groups.map((g, gi) => (
            <div key={gi} className={cx(styles.buildGroup, gi > 0 && styles.buildGroupNext)}
              style={{ flexGrow: g.length + (gi === groups.length - 1 ? padSlots : 0) }}>
              {g.map((e) => {
                const kind = BUILD_RUN_KIND[e.id];
                const step = BUILD_STEP[e.id];
                return (
                  <div key={e.id} className={styles.buildCell}>
                    <Tip tip={tileTip(e, t)}>
                      <Button
                        focusKey={FOCUS_DISABLED}
                        theme={{ button: cx(styles.buildTile, e.item.active && styles.buildTileActive, e.item.locked && styles.buildTileLocked) }}
                        selected={e.item.active}
                        onSelect={() => click(e)}
                      >
                        <AssetIcon src={BUILD_ITEM_ICON[e.id]} className={styles.buildIcon} />
                        <div className={styles.buildTileLabel}>{t(labelEntry(e.id))}</div>
                        {kind === 3 && (
                          <div className={cx(styles.buildStripe, styles.stripeNatural)}>
                            <div className={styles.stripeNaturalPart} />
                            <div className={cx(styles.stripeNaturalPart, styles.stripeNaturalPartNext)} />
                          </div>
                        )}
                        {kind !== undefined && kind !== 3 && <div className={cx(styles.buildStripe, styles[KIND_STRIPE[kind]])} />}
                        {step && <div className={styles.buildStep}>{step}</div>}
                        {!!dot && dot.kind === "tile" && dot.id === e.id && !e.item.locked && <div className={styles.buildHintDot} />}
                        {e.item.locked && <Glyph src="Media/Glyphs/Lock.svg" className={styles.buildLock} />}
                      </Button>
                    </Tip>
                  </div>
                );
              })}
              {gi === groups.length - 1 && Array.from({ length: padSlots }, (_, k) => <div key={`pad${k}`} className={styles.buildCell} />)}
            </div>
          ))}
          {groups.length === 0 && <div className={styles.buildGroup} style={{ flexGrow: strip.slots }} />}
          {Array.from({ length: padGaps }, (_, k) => <div key={`gap${k}`} className={styles.buildGap} />)}
        </div>
      )}
      {(open || tabs.length === 0) && <div className={cx(styles.buildStatusLine, lineCls)}>{line}</div>}
    </div>
  );
}

/* hubui round 2: each strip tool's name (its tooltip's first line) and the tab that draws it. */
const TOOL_NAME: Readonly<Record<ToolGlyphName, LocEntry>> = {
  tree: HUB_LOC.treeTool,
  planner: HUB_LOC.quickTool,
  catDelete: HUB_LOC.catTrackDelete,
  skiWay: HUB_LOC.catTrackSkiWay,
  slope: HUB_LOC.slopeOverlay,
  lift: HUB_LOC.liftTool,
  merge: HUB_LOC.mergeOverlay,
};
const TOOL_TAB: Readonly<Record<ToolGlyphName, BuildTab>> = {
  tree: "runs", planner: "runs", catDelete: "runs", skiWay: "runs", slope: "runs", lift: "lifts", merge: "buildings",
};
const TAB_TOOLS: Readonly<Record<string, readonly ToolGlyphName[]>> = {
  runs: ["tree", "planner", "catDelete", "skiWay", "slope"],
  lifts: ["lift"],
  buildings: ["merge"],
};

/* The engaged mode tool, if any (a build tile's tool is the strip's activeEntry instead). The merge overlay has its legend line. */
function engagedTool(modes: FooterInfo["modes"]): ToolGlyphName | null {
  if (!modes) return null;
  if (modes.quickRuns) return "planner";
  if (modes.tree) return "tree";
  if (modes.liftTool) return "lift";
  if (modes.catDelete) return "catDelete";
  return null;
}

/* The ok panel's footer. It computes FooterInfo from the non-CORE bindings (panel file). */
export function OkFooter(): JSX.Element {
  const t = useT();
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);
  const live = useValue(resortLive$);
  const problems = useValue(problems$);
  const follow = useValue(follow$);
  const mergeOverlay = useValue(mergeOverlay$);   // contract 37: the merge chip's on state and the legend's counts
  const glade = useValue(glade$);
  const quick = useValue(quickRuns$);
  const liftLine = useValue(liftLine$);
  const catDelete = useValue(catTrackDeleteMode$);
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
    liftTool: true, // the ok panel draws the lift generator toggle
    quickRuns: true, // and the Quick runs chip
    mergeTile: hasSign, // and, with a Welcome Sign, the merge chip (C# refuses to arm without one)
    mergeOverlay,
    collapsible: true,
    engaged: !!glade?.active || !!quick?.active || !!liftLine?.active || !!catDelete,
    modes: { tree: !!glade?.active, quickRuns: !!quick?.active, liftTool: !!liftLine?.active, catDelete: !!catDelete },
  };
  return <BuildStrip info={info} />;
}
