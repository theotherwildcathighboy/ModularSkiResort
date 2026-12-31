/*
 * src/hub/buildTiles.tsx - the build half's tiles and their texts (split out of BuildStrip.tsx, which keeps the grid, the
 * row, the status line and OkFooter; BuildDock.tsx draws the dock). No binding is read here: the callers pass the items and the state.
 * A tile is a cs2/ui Button with focusKey={FOCUS_DISABLED} (rule R15): icon (a card, or the glyph card for a tile without art), short label,
 * the run kind stripe, the lift step number, the ONE dot, the lock glyph. Its tooltip has the name, the prices, the facts and the hint.
 */
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import { STAR_PART } from "../bindings";
import type { BuildItem, BuildItemId, ResortStarsArea, RunKind } from "../bindings";
import type { LocEntry, Translate } from "../l10n";
import {
  BUILD_ITEM_ICON, BUILD_RUN_KIND, BUILDING_DRAW, LUXURY_LODGES, LUXURY_PRICE_TOLERANCE, ROAD_OPTIONAL_LODGES, buildMeta, stationRole,
} from "./buildItems";
import type { OrderedBuildItem, TerrainFit } from "./buildItems";
import { CANNON_GAS, RULE_DIST_M, SLOPESIDE_M, line1Variant, priceFullWith } from "./hubRules";
import { ASSET_NAME, BUILD_LABEL, BUILD_SHORT_RUN, DRAW_LABEL, HUB_FMT, HUB_LOC, LODGE_BUILDING, RUN_TYPE, sentKeyEntry } from "./hubText";
import { AssetIcon, Glyph, LocText, Tip, TipLines, cx, numArg } from "./parts";
import type { TipLine } from "./parts";
import { TOOL_GLYPH } from "./hubIcons";
import type { ToolGlyphName } from "./hubIcons";
import { IconText } from "./iconText";
import { starTips } from "./StarLine";
import styles from "./hub.module.scss";

// Index = RunKind. 3 (natural) is drawn separately (two bars). 4 (cat track) is green.
const KIND_STRIPE = ["stripeGroomed", "stripeSnowmaking", "stripeNight", "stripeNight", "stripeCatTrack"] as const;

export function nameEntry(id: BuildItemId): LocEntry {
  if (id === "runGroomed") return BUILD_LABEL.run0; // the Run tile draws every piste
  const kind = BUILD_RUN_KIND[id];
  if (kind !== undefined) return RUN_TYPE[kind];
  return ASSET_NAME[id] ?? HUB_LOC.locked;
}

/* The C# kind of an item ("" for an id this bundle does not know: line1Variant then reads cost / name). */
export function kindOf(id: BuildItemId): string {
  const m = buildMeta(id);
  return m ? m.kind : "";
}

export function Line1({ id, item, t }: { id: BuildItemId; item: BuildItem; t: Translate }): JSX.Element {
  const NAME = t(nameEntry(id));
  switch (line1Variant(kindOf(id), item)) {
    case "run": return <LocText entry={HUB_FMT.buildLineRun} args={{ NAME, FEE: numArg(item.price ?? -1, Unit.Money), PERHA: numArg(item.pricePerHa ?? -1, Unit.Money) }} />;
    case "lift": return <LocText entry={HUB_FMT.buildLineLift} args={{ NAME, PERKM: numArg(item.costPerKm ?? -1, Unit.Money) }} />;
    case "cost": return <LocText entry={HUB_FMT.buildLineCost} args={{ NAME, COST: numArg(item.cost ?? -1, Unit.Money) }} />;
    default: return <>{NAME}</>;
  }
}

/*
 * A tile's hint (its tooltip), by kind. Stations and lift lines have none but the T-bar's: a hint only says what a player
 * cannot find by trying.
 */
export function hintEntry(id: BuildItemId): LocEntry | null {
  const kind = BUILD_RUN_KIND[id];
  if (kind !== undefined) return BUILD_SHORT_RUN[kind];
  switch (kindOf(id)) {
    case "sign": return HUB_LOC.buildHintSign;
    case "fence": return HUB_LOC.buildHintFence;
    case "depot": return id === "busStation" ? HUB_LOC.buildShortBusStation : HUB_LOC.buildShortDepot;
    case "shed": return HUB_LOC.buildShortShed;
    case "school": return HUB_LOC.buildShortSchool;
    case "patrol": return HUB_LOC.buildShortPatrol;
    case "operations": return id === "pumpHouse" ? HUB_LOC.buildShortPumpHouse : HUB_LOC.buildShortGroomingShed;
    case "cannon": return HUB_LOC.buildShortCannon;
    case "station": case "line": return buildMeta(id)?.liftType === "tbar" ? HUB_LOC.buildShortTBar : null;
    default: return null;
  }
}

export function onceValue(id: BuildItemId, item: BuildItem): JSX.Element | string {
  switch (line1Variant(kindOf(id), item)) {
    case "run": return <LocText entry={HUB_FMT.buildOnceRun} args={{ FEE: numArg(item.price ?? -1, Unit.Money), PERHA: numArg(item.pricePerHa ?? -1, Unit.Money) }} />;
    case "lift": return <LocText entry={HUB_FMT.buildOnceLift} args={{ PERKM: numArg(item.costPerKm ?? -1, Unit.Money) }} />;
    case "cost": return numArg(item.cost ?? -1, Unit.Money);
    default: return "–";
  }
}

export function monthValue(id: BuildItemId, item: BuildItem, t: Translate): JSX.Element | string {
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
export const TERRAIN_LINE: Readonly<Record<TerrainFit, LocEntry>> = {
  level: HUB_LOC.terrainLevel,
  cut: HUB_LOC.terrainCut,
  slope: HUB_LOC.terrainSlope,
};

/* One fact of a building: a label and its value (the dock's cells, the tooltip's rows). */
export interface BuildFact { label: string; value: JSX.Element | string }

/*
 * A building's draw rows, vanilla's asset-panel rows (each only above 0) plus Workers. The Upkeep row replaces "Per month" on a building
 * the game bills. A station keeps "Per month" (the lift's running cost covers it). The terrain line is separate (terrainLine).
 */
/* `short`: the dock's short labels (one word each), the tooltip keeps the game's own words. */
export function drawFacts(id: BuildItemId, t: Translate, short = false): BuildFact[] {
  const d = BUILDING_DRAW[id];
  if (!d) return [];
  const out: BuildFact[] = [];
  if (d.power > 0) out.push({ label: t(short ? HUB_LOC.dockPower : DRAW_LABEL.electricity), value: numArg(d.power, Unit.Power) });
  if (d.water > 0) out.push({ label: t(short ? HUB_LOC.dockWater : DRAW_LABEL.water), value: numArg(d.water, Unit.VolumePerMonth) });
  if (d.garbage > 0) out.push({ label: t(short ? HUB_LOC.dockGarbage : DRAW_LABEL.garbage), value: numArg(d.garbage, Unit.WeightPerMonth) });
  if (d.workers > 0) out.push({ label: t(HUB_LOC.buildTipWorkers), value: numArg(d.workers, Unit.Integer) });
  return out;
}

export function terrainLine(id: BuildItemId): LocEntry | null {
  const d = BUILDING_DRAW[id];
  return d ? TERRAIN_LINE[d.terrain] : null;
}

/*
 * A net's cost rows (the safety fence), the way vanilla's asset panel gives a road's: "Cost" and "Upkeep", each only above 0
 * (PrefabUISystem.cs:805 PlaceableNetCostBinder, omitZero, and :1925 Properties.UPKEEP, decompile 1.7.0f1), per length.
 * C# sends the net's prices per km in costPerKm / monthlyPerKm (SkiResortHubUISystem ReadItemValues, case Fence). A free net
 * (the fence is today) draws no row. The drawn total at the cursor is vanilla's own (TempCostTooltipSystem).
 */
function netFacts(item: BuildItem, t: Translate): BuildFact[] {
  const out: BuildFact[] = [];
  if ((item.costPerKm ?? -1) > 0) out.push({ label: t(DRAW_LABEL.cost), value: <LocText entry={HUB_FMT.buildNetCost} args={{ PERKM: numArg(item.costPerKm ?? -1, Unit.Money) }} /> });
  if ((item.monthlyPerKm ?? -1) > 0) out.push({ label: t(DRAW_LABEL.upkeep), value: <LocText entry={HUB_FMT.buildNetUpkeep} args={{ PERKM: numArg(item.monthlyPerKm ?? -1, Unit.Money) }} /> });
  return out;
}

/* The cost facts of an item: one-time, then upkeep (a billed building) or per month. */
export function costFacts(e: OrderedBuildItem, t: Translate): BuildFact[] {
  const k = kindOf(e.id);
  if (k === "fence" || k === "shed") return netFacts(e.item, t);   // nets: a price per km, the total at the cursor is the game's
  const draw = BUILDING_DRAW[e.id];
  const billed = !!draw && draw.upkeep > 0 && k !== "station";
  return [
    { label: t(HUB_LOC.buildTipOnce), value: onceValue(e.id, e.item) },
    billed && draw ? { label: t(DRAW_LABEL.upkeep), value: numArg(draw.upkeep, Unit.MoneyPerMonth) }
      : { label: t(HUB_LOC.buildTipMonth), value: monthValue(e.id, e.item, t) },
  ];
}

/** What a trail's feature costs, for its check in the dock: once and per month. null when C# sends no price. */
export function stepCost(item: BuildItem | undefined, what: "guns" | "lights"): TipLine | null {
  const [fee, perHa, rate] = what === "guns" ? [item?.gunsPrice, item?.gunsPerHa, item?.gunsMonthlyPerHa] : [item?.lightsPrice, item?.lightsPerHa, item?.lightsMonthlyPerHa];
  if (!((fee ?? -1) >= 0)) return null;
  const n = (v: number | undefined) => numArg(v ?? -1, Unit.Money);
  return <LocText key="cost" entry={HUB_FMT.buildStepAdd} args={{ FEE: n(fee), PERHA: n(perHa), RATE: n(rate) }} />;
}

/* The Run tile's options: Groomed off, then the snowmaking and lights steps, each paid once per run. */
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

/* The parts of a ski area that a tile builds (STAR_PART), none where no star asks for it. A Ski Bus Stop has data (STAR_PART.BusStop) and no line yet. */
export function starPartsOf(id: BuildItemId): number[] {
  if (id === "runGroomed") return [STAR_PART.Trail];
  switch (kindOf(id)) {
    case "lodge": return [STAR_PART.Lodge, STAR_PART.RoadFreeLodge];   // each lodge can stand without a road (SkiCatalog.Lodges)
    case "station": case "line": return [STAR_PART.Lift];
    case "school": return [STAR_PART.School];
    case "patrol": return [STAR_PART.Patrol];
    default: return [];
  }
}

/* A tile's tooltip: the name, the costs, the facts, the hint, what it does for the next star (`stars`), and the player's key for the tool it starts ("" = unbound: no line). */
export function tileTip(e: OrderedBuildItem, t: Translate, key = "", stars: ResortStarsArea | null = null): JSX.Element {
  const run = BUILD_RUN_KIND[e.id] !== undefined;
  const k = kindOf(e.id);
  const hint = hintEntry(e.id);
  const terrain = terrainLine(e.id);
  return (
    <TipLines
      lines={[
        t(nameEntry(e.id)),
        ...costFacts(e, t),
        ...drawFacts(e.id, t),
        terrain && t(terrain),
        e.item.active ? t(HUB_LOC.buildActive)
          : k === "lodge" ? <LocText key="hint" entry={HUB_FMT.buildHintLodge} args={{ DIST: numArg(SLOPESIDE_M, Unit.Length) }} /> // the reach in the player's unit
            : hint && t(hint),
        run && t(HUB_LOC.buildTipReshape),
        ...starTips(stars, ...starPartsOf(e.id)),
        ...runStepRows(e.item, t),
        ROAD_OPTIONAL_LODGES.has(e.id) && <LocText key="road" entry={HUB_FMT.buildTipRoadOptional} args={{ DIST: numArg(RULE_DIST_M.catTrackLink, Unit.Length) }} />, // the cat track chain instead of city utilities
        LUXURY_LODGES.has(e.id) && <LocText key="lux" entry={HUB_FMT.buildTipLuxury} args={{ FULL: numArg(priceFullWith(LUXURY_PRICE_TOLERANCE), Unit.Money) }} />, // the luxury label and its price tolerance
        k === "depot" && <LocText key="depot" entry={HUB_FMT.buildTipDepot} args={{ DIST: numArg(RULE_DIST_M.busWalk, Unit.Length) }} />,
        k === "school" && <IconText key="school" entry={HUB_LOC.buildTipSchool} />,
        k === "patrol" && <IconText key="patrol" entry={HUB_FMT.buildTipPatrol} args={{ DIST: numArg(RULE_DIST_M.patrol, Unit.Length) }} />,
        k === "cannon" && <LocText key="cannon" entry={HUB_FMT.buildTipCannon} args={{ DIST: numArg(RULE_DIST_M.cannon, Unit.Length), COST: numArg(CANNON_GAS, Unit.Money) }} />,
        key !== "" && <LocText key="key" entry={HUB_FMT.dockKey} args={{ KEY: key }} />,
        e.item.locked && t(sentKeyEntry(e.item.reason, HUB_LOC.locked)),
      ]}
    />
  );
}

/* A tile's visible label (hubText BUILD_LABEL): by role for stations / lines, by kind or id for the rest, by run kind for runs. */
export function labelEntry(id: BuildItemId): LocEntry {
  const rk = BUILD_RUN_KIND[id];
  if (rk !== undefined) return BUILD_LABEL["run" + rk] ?? nameEntry(id);
  switch (kindOf(id)) {
    case "station": return BUILD_LABEL[stationRole(id) === "top" ? "top" : "base"];
    case "line": return BUILD_LABEL.line;
    case "fence": return BUILD_LABEL.fence;
    case "lodge": return LODGE_BUILDING[id] ?? BUILD_LABEL.lodge;
    case "depot": return id === "busStation" ? BUILD_LABEL.busStation : BUILD_LABEL.depot;
    case "school": return BUILD_LABEL.school;
    case "patrol": return id === "patrolHQ" ? BUILD_LABEL.patrolHQ : BUILD_LABEL.patrolHut;
    case "cannon": return BUILD_LABEL.cannon;
    case "operations": return id === "pumpHouse" ? BUILD_LABEL.pumpHouse : BUILD_LABEL.groomingShed;
    case "shed": return BUILD_LABEL.shed;   // ONE tile for the three widths (the dock's Width row names them)
    default: return nameEntry(id);
  }
}

/* The glyph card: the cards' blue with a white glyph, for a tile or a family without card art yet. */
export function GlyphCard({ glyph, className }: { glyph: ToolGlyphName; className: string }): JSX.Element {
  return (
    <div className={cx(styles.glyphCard, className)}>
      <Glyph src={TOOL_GLYPH[glyph]} className={styles.glyphCardGlyph} />
    </div>
  );
}

/* What a tile draws (a build item or a tool tile). */
export interface TileView {
  key: string;
  /** The build item, or null for a tool tile. */
  id: BuildItemId | null;
  label: string;
  /** A card (assetdb://), else the glyph card of `glyph`. */
  icon: string;
  glyph: ToolGlyphName | null;
  active: boolean;
  locked: boolean;
  /** The tool cannot start now (not available): the icon dims, the click does nothing. */
  off: boolean;
  dot: boolean;
  tip: JSX.Element | string | null;
  onClick: () => void;
}

/* The view of a build item's tile. */
export function itemTile(e: OrderedBuildItem, t: Translate, dot: boolean, onClick: () => void, key = "", stars: ResortStarsArea | null = null): TileView {
  return {
    key: e.id, id: e.id, label: t(labelEntry(e.id)), icon: BUILD_ITEM_ICON[e.id] ?? "", glyph: null, active: e.item.active,
    locked: e.item.locked, off: false, dot, tip: tileTip(e, t, key, stars), onClick,
  };
}

/* One tile in its cell. The tile is the Tip's ONE child (a cs2/ui Button). */
export function TileButton({ v }: { v: TileView }): JSX.Element {
  const kind = v.id ? BUILD_RUN_KIND[v.id] : undefined;
  return (
    <Tip tip={v.tip ?? undefined}>
      <Button
        focusKey={FOCUS_DISABLED}
        theme={{ button: cx(styles.buildTile, v.active && styles.buildTileActive, (v.locked || v.off) && styles.buildTileLocked) }}
        selected={v.active}
        onSelect={v.onClick}
      >
        {v.glyph ? <GlyphCard glyph={v.glyph} className={styles.buildIcon} /> : <AssetIcon src={v.icon} className={styles.buildIcon} />}
        <div className={styles.buildTileLabel}>{v.label}</div>
        {kind === 3 && (
          <div className={cx(styles.buildStripe, styles.stripeNatural)}>
            <div className={styles.stripeNaturalPart} />
            <div className={cx(styles.stripeNaturalPart, styles.stripeNaturalPartNext)} />
          </div>
        )}
        {kind !== undefined && kind !== 3 && <div className={cx(styles.buildStripe, styles[KIND_STRIPE[kind]])} />}
        {v.dot && !v.locked && <div className={styles.buildHintDot} />}
        {v.locked && <Glyph src="Media/Glyphs/Lock.svg" className={styles.buildLock} />}
      </Button>
    </Tip>
  );
}
