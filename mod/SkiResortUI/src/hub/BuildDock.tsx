/*
 * src/hub/BuildDock.tsx - the build half's dock, key hints and view toggles (r25 hubbuild, owner pick 2026-12-07: direction C plus B's
 * labeled options). No binding is read here: BuildStrip.tsx (a panel file) reads them in OkFooter and passes them in, so the contract-mismatch
 * footer (core `build` only) never mounts a non-core subscription.
 * - The dock takes the tile row's place and height while a tool runs: the active tile at the left (a click stops the tool), a hairline, then
 *   DOCK_ROWS rows of labeled cells (label left, control right; hubRules.dockLayout). Cells past two rows go to a second page behind the
 *   "More options (n)" fold (dockMore$), so the dock never grows and never scrolls (T114).
 * - One cell builder per tool (trail, bowl, park, cat track, trees, planner, lift line, a vanilla tool's facts). Each control is a cs2/ui
 *   Button with focusKey={FOCUS_DISABLED} (rule R15) in its own Tip (one focusable child per vanilla Tooltip).
 * - The key hints: the tool's mouse and keys (hubRules.toolKeyHints) with the player's own chords (C# keyHints, contract 93). An unbound
 *   action has no hint; the hub never prints a default.
 * - The view toggles (Slope colors, Mergeable buildings) at the status row's end, in every state.
 */
import type { ReactNode } from "react";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import { GLADE_LEVEL_MAX, GLADE_LEVEL_MIN, PARK_PICKS, clampGladeLevel, hubTriggers } from "../bindings";
import type { DrawRun, GladeState, KeyHints, LiftLineState, MergeOverlayState, QuickRunsState } from "../bindings";
import type { Translate } from "../l10n";
import { BUILD_ITEMS } from "./buildItems";
import type { OrderedBuildItem } from "./buildItems";
import { DOCK_COLUMNS, DOCK_ROWS, GLADE_STOPS, PLANNER_STEPS, dockLayout } from "./hubRules";
import type { DockTool, KeyHint } from "./hubRules";
import { dockMore$ } from "./hubState";
import { BUILD_LABEL, HUB_FMT, HUB_LOC, KEY_WORD, gladeLevelEntry } from "./hubText";
import { CheckBox, Glyph, LocText, Tip, TipLines, cx, numArg } from "./parts";
import { PARK_GLYPH, TOOL_GLYPH } from "./hubIcons";
import { STEP_TEXT, STEP_TIP, plannerNow } from "./QuickRunsControls";
import { PARK_FEATURE_TEXT } from "./RunPropControls";
import { Slider } from "./Slider";
import { TileButton, costFacts, drawFacts, kindOf, labelEntry, terrainLine } from "./buildTiles";
import type { TileView } from "./buildTiles";
import styles from "./hub.module.scss";

/** One labeled option of the dock: the label at the left, its control at the right. `wide` spans both columns. */
export interface DockCell {
  key: string;
  label: string;
  wide?: boolean;
  /** A fact cell: its value keeps its whole width and the label gives way (shrinks, then ellipsis). */
  fact?: boolean;
  control: JSX.Element;
}

/** What the ok panel passes for the dock, the key hints and the view toggles (BuildStrip OkFooter reads the bindings). */
export interface DockInfo {
  draw: DrawRun;
  keys: KeyHints;
  glade: GladeState;
  quick: QuickRunsState;
  liftLine: LiftLineState;
  catDelete: boolean;
  skiWay: boolean;
  slope: boolean;
  /** The European run grading is in use (the Slope colors tip). */
  eu: boolean;
  /** A Welcome Sign exists: the merge overlay can arm (C# refuses without one). */
  mergeTile: boolean;
  mergeOverlay: MergeOverlayState | null;
}

/* ---- controls ------------------------------------------------------------------------------------------------------------------ */

/** A segmented choice: text chips, the chosen one lit. */
function Seg({ items }: { items: ReadonlyArray<{ key: string; label: string; on: boolean; tip?: ReactNode; disabled?: boolean; onSelect: () => void }> }): JSX.Element {
  return (
    <>
      {items.map((c, i) => (
        <Tip key={c.key} tip={c.tip}>
          <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.dockChip, c.on && styles.dockChipOn, i > 0 && styles.dockChipNext) }}
            selected={c.on} disabled={!!c.disabled} onSelect={c.onSelect}>
            {c.label}
          </Button>
        </Tip>
      ))}
    </>
  );
}

/** An on / off option: the check box alone (the cell's label names it). `on` null = the option does not apply: disabled, unchecked. */
function Check({ on, tip, onSet }: { on: boolean | null; tip?: ReactNode; onSet: (on: boolean) => void }): JSX.Element {
  return (
    <Tip tip={tip}>
      <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.dockCheck }} selected={on === true} disabled={on === null}
        onSelect={() => onSet(on !== true)}>
        <CheckBox on={on === true} />
      </Button>
    </Tip>
  );
}

function Fact({ children, dim }: { children: ReactNode; dim?: boolean }): JSX.Element {
  return <div className={cx(styles.dockFact, dim && styles.dockFactDim)}>{children}</div>;
}

/** A step readout: the steps before the current one dimmed, the current one bold (no click: text, not chips). */
function Steps({ steps, now }: { steps: ReadonlyArray<{ key: string; label: string; tip?: string }>; now: number }): JSX.Element {
  return (
    <>
      {steps.map((s, i) => {
        const el = <div className={cx(styles.dockStep, i > 0 && styles.dockStepNext, i === now && styles.dockStepNow)}>{s.label}</div>;
        return s.tip ? <Tip key={s.key} tip={s.tip}>{el}</Tip> : <div key={s.key}>{el}</div>;
      })}
    </>
  );
}

/* ---- the cells of each tool ---------------------------------------------------------------------------------------------------- */

/** The trail tool's Mode chips (Trail | Bowl | Park): one tool, three modes. */
function modeCell(draw: DrawRun, t: Translate): DockCell {
  const mode = draw.park ? "park" : draw.bowl ? "bowl" : "trail";
  return {
    key: "mode",
    label: t(HUB_LOC.dockMode),
    control: (
      <Seg items={[
        { key: "trail", label: t(HUB_LOC.drawShapeTrail), on: mode === "trail", tip: t(HUB_LOC.drawShapeTrailTip),
          onSelect: () => (draw.park ? hubTriggers.setDrawRun("park", 0) : hubTriggers.setDrawRun("bowl", 0)) },
        { key: "bowl", label: t(HUB_LOC.drawShapeBowl), on: mode === "bowl", tip: t(HUB_LOC.trailBowlNote),
          onSelect: () => hubTriggers.setDrawRun("bowl", 1) },
        { key: "park", label: t(HUB_LOC.dockPark), on: mode === "park", tip: t(HUB_LOC.dockParkTip),
          onSelect: () => hubTriggers.setDrawRun("park", 1) },
      ]} />
    ),
  };
}

/* A trail feature's tooltip: what it does and what Off saves (RunPropControls' words, so both places read the same). */
function featureTip(t: Translate, what: "guns" | "lights"): string {
  const lines = what === "guns" ? [t(HUB_LOC.runPropsGunsOff)] : [t(HUB_LOC.runPropsLightsEvening), t(HUB_LOC.runPropsLightsOff)];
  return [...lines, t(HUB_LOC.trailPropsSpacing)].join(" ");
}

function trailCells(draw: DrawRun, t: Translate): DockCell[] {
  const needs = t(HUB_LOC.trailPropsNeedsGroomed);
  return [
    modeCell(draw, t),
    { key: "groomed", label: t(HUB_LOC.runPropsGroomed), control: <Check on={draw.groomed} tip={t(HUB_LOC.trailPropsGroomedTip)} onSet={(on) => hubTriggers.setDrawRun("groomed", on ? 1 : 0)} /> },
    { key: "guns", label: t(HUB_LOC.runPropsGuns), control: <Check on={draw.groomed ? draw.guns : null} tip={draw.groomed ? featureTip(t, "guns") : needs} onSet={(on) => hubTriggers.setDrawRun("guns", on ? 1 : 0)} /> },
    { key: "lights", label: t(HUB_LOC.runPropsLights), control: <Check on={draw.groomed ? draw.lights : null} tip={draw.groomed ? featureTip(t, "lights") : needs} onSet={(on) => hubTriggers.setDrawRun("lights", on ? 1 : 0)} /> },
    { key: "signs", label: t(HUB_LOC.trailSigns), control: <Check on={draw.signs} tip={t(HUB_LOC.dockSigns)} onSet={(on) => hubTriggers.setDrawRun("signs", on ? 1 : 0)} /> },
  ];
}

function bowlCells(draw: DrawRun, t: Translate): DockCell[] {
  return [modeCell(draw, t), { key: "note", label: "", wide: true, control: <Fact dim>{t(HUB_LOC.trailBowlNote)}</Fact> }];
}

function parkCells(draw: DrawRun, t: Translate): DockCell[] {
  const picking = draw.parkPicking || draw.parkTrailName === "";
  return [
    modeCell(draw, t),
    { key: "trail", label: t(HUB_LOC.dockTrail), control: <Fact dim={picking}>{picking ? t(HUB_LOC.dockNoTrail) : draw.parkTrailName}</Fact> },
    {
      key: "feature", label: t(HUB_LOC.dockFeature), wide: true,
      control: (
        <>
          {PARK_PICKS.map((p, i) => {
            const on = draw.parkPick === i;
            return (
              <Tip key={p} tip={t(PARK_FEATURE_TEXT[p])}>
                <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.dockGlyphButton, on && styles.dockGlyphButtonOn, i > 0 && styles.dockChipNext) }}
                  selected={on} disabled={picking} onSelect={() => hubTriggers.setDrawRun("parkPick", i)}>
                  <Glyph src={PARK_GLYPH[i]} className={styles.dockGlyph} />
                </Button>
              </Tip>
            );
          })}
        </>
      ),
    },
  ];
}

function catTrackCells(catDelete: boolean, skiWay: boolean, t: Translate): DockCell[] {
  const mode = catDelete ? "delete" : skiWay ? "skiWay" : "draw";
  return [{
    key: "mode", label: t(HUB_LOC.dockMode), wide: true,
    control: (
      <Seg items={[
        { key: "draw", label: t(HUB_LOC.dockDraw), on: mode === "draw",
          onSelect: () => { if (catDelete) hubTriggers.setCatTrackDeleteMode(false); if (skiWay) hubTriggers.setCatTrackSkiWay(false); } },
        { key: "skiWay", label: t(HUB_LOC.catTrackSkiWay), on: mode === "skiWay", tip: t(HUB_LOC.catTrackSkiWayTip),
          onSelect: () => hubTriggers.setCatTrackSkiWay(true) },
        { key: "delete", label: t(HUB_LOC.dockDelete), on: mode === "delete", tip: t(HUB_LOC.catTrackDeleteTip),
          onSelect: () => hubTriggers.setCatTrackDeleteMode(true) },
      ]} />
    ),
  }];
}

function treeCells(g: GladeState, t: Translate): DockCell[] {
  const level = clampGladeLevel(g.level);
  const label = (l: number): string => `${l} · ${t(gladeLevelEntry(l))}`;
  const samples: string[] = [];
  for (let l = GLADE_LEVEL_MIN; l <= GLADE_LEVEL_MAX; l++) samples.push(label(l));
  const off = !g.available;
  return [
    { key: "density", label: t(HUB_LOC.quickTreeDensity), wide: true,
      control: <Slider ticks stops={GLADE_STOPS} value={level} disabled={off} format={label} samples={samples} onCommit={(v) => hubTriggers.gladeSetLevel(v)} /> },
    { key: "target", label: t(HUB_LOC.dockTarget), wide: true,
      control: (
        <Seg items={[
          { key: "interior", label: t(HUB_LOC.gladeTargetInterior), on: !g.treeLine, tip: t(HUB_LOC.treesApplyTo), disabled: off, onSelect: () => hubTriggers.gladeSetTreeLine(false) },
          { key: "treeLine", label: t(HUB_LOC.gladeTargetTreeLine), on: g.treeLine, tip: t(HUB_LOC.treesApplyTo), disabled: off, onSelect: () => hubTriggers.gladeSetTreeLine(true) },
        ]} />
      ) },
  ];
}

function plannerCells(q: QuickRunsState, t: Translate): DockCell[] {
  const steps = PLANNER_STEPS.map((s) => ({ key: s, label: t(STEP_TEXT[s]), tip: STEP_TIP[s] ? t(STEP_TIP[s]!) : undefined }));
  return [{ key: "step", label: t(HUB_LOC.dockStep), wide: true, control: <Steps steps={steps} now={plannerNow(q)} /> }];
}

/** The lift tool's step: PickBase 0, PickTop 1, then the towers (Edit, Emitted, Applying). */
export function liftStepIndex(state: string): number {
  return state === "PickBase" || state === "" ? 0 : state === "PickTop" ? 1 : 2;
}

function liftCells(line: LiftLineState, active: OrderedBuildItem | null, t: Translate): DockCell[] {
  const steps = [
    { key: "base", label: t(BUILD_LABEL.base) }, { key: "top", label: t(BUILD_LABEL.top) }, { key: "towers", label: t(HUB_LOC.dockTowers) },
  ];
  const cells: DockCell[] = [{ key: "step", label: t(HUB_LOC.dockStep), wide: true, control: <Steps steps={steps} now={liftStepIndex(line.state)} /> }];
  // The lift costs read "<money> per km of line": one cell each over the whole row.
  if (active) for (const f of costFacts(active, t)) cells.push({ key: "f" + cells.length, label: f.label, wide: true, fact: true, control: <Fact>{f.value}</Fact> });
  return cells;
}

/** A vanilla tool (a station, a building, the fence, a shed): the dock shows what vanilla's own panel cannot, the asset's facts. A snow
 *  shed adds the width choice: its siblings in the family, one chip each (a click starts that shed). */
function vanillaCells(active: OrderedBuildItem, siblings: readonly OrderedBuildItem[], t: Translate): DockCell[] {
  const cells: DockCell[] = [];
  const shed = siblings.length > 1 && BUILD_ITEMS.some((m) => m.id === active.id && m.kind === "shed");
  if (shed) {
    cells.push({ key: "width", label: t(HUB_LOC.dockWidth), wide: true, control: (
      <Seg items={siblings.map((s) => ({ key: s.id, label: t(BUILD_LABEL[s.id] ?? labelEntry(s.id)), on: s.id === active.id, onSelect: () => hubTriggers.launch(s.id) }))} />
    ) });
  }
  const station = kindOf(active.id) === "station";
  const lift = station || kindOf(active.id) === "line";   // lift costs read "<money> per km of line": whole row
  // A station's monthly fact is a sentence (the whole lift is billed by length): the tile's tooltip carries it, the dock does not
  // (bridge pass 2026-12-08: it ran under More options).
  const costs = costFacts(active, t);
  for (const f of station ? costs.slice(0, 1) : costs) cells.push({ key: "c" + cells.length, label: f.label, wide: lift || kindOf(active.id) === "fence", fact: true, control: <Fact>{f.value}</Fact> });
  for (const f of drawFacts(active.id, t, true)) cells.push({ key: "d" + cells.length, label: f.label, fact: true, control: <Fact>{f.value}</Fact> });
  const terrain = terrainLine(active.id);
  if (terrain) cells.push({ key: "terrain", label: "", wide: true, control: <Fact dim>{t(terrain)}</Fact> });
  return cells;
}

/** The cells of the engaged tool. `active` = the lit build tile (null for the tree tool and the planner), `siblings` = its family's tiles
 *  of the same kind (the shed widths). */
export function dockCells(tool: DockTool, d: DockInfo | null, active: OrderedBuildItem | null, siblings: readonly OrderedBuildItem[], t: Translate): DockCell[] {
  switch (tool) {
    case "trail": return d ? trailCells(d.draw, t) : [];
    case "bowl": return d ? bowlCells(d.draw, t) : [];
    case "park": return d ? parkCells(d.draw, t) : [];
    case "catTrack": return d ? catTrackCells(d.catDelete, d.skiWay, t) : [];
    case "trees": return d ? treeCells(d.glade, t) : [];
    case "planner": return d ? plannerCells(d.quick, t) : [];
    case "liftLine": return d ? liftCells(d.liftLine, active, t) : active ? vanillaCells(active, [], t) : [];
    default: return active ? vanillaCells(active, siblings, t) : [];
  }
}

/* ---- the dock ------------------------------------------------------------------------------------------------------------------ */

export function Dock({ tile, cells, more, t }: { tile: TileView | null; cells: readonly DockCell[]; more: boolean; t: Translate }): JSX.Element {
  const layout = dockLayout(cells.map((c) => (c.wide ? DOCK_COLUMNS : 1)), more);
  // The fold page holds fewer rows than DOCK_ROWS: the fold button gets a row of its own, so a long fact keeps its row (bridge pass
  // 2026-12-08: the lift line's monthly cost ran under the button).
  const rows: readonly (readonly number[])[] = layout.fold && layout.rows.length < DOCK_ROWS ? [...layout.rows, []] : layout.rows;
  const last = rows.length - 1;
  return (
    <div className={styles.dock} data-dock="1">
      <div className={cx(styles.buildCell, styles.dockTile)}>{tile && <TileButton v={tile} />}</div>
      <div className={styles.dockSep} />
      <div className={styles.dockOpts}>
        {rows.map((row, ri) => (
          <div key={ri} className={styles.dockRow}>
            {row.length === 0 && <div className={styles.dockCell} />}
            {row.map((ci, k) => {
              const c = cells[ci];
              return (
                <div key={c.key} className={cx(styles.dockCell, c.wide && styles.dockCellWide, k > 0 && styles.dockCellNext)} data-cell={c.key}>
                  {c.label !== "" && <div className={styles.dockLabel}>{c.label}</div>}
                  <div className={cx(styles.dockControl, c.fact && styles.dockControlFact)}>{c.control}</div>
                </div>
              );
            })}
            {layout.fold && ri === last && (
              <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.dockMore, more && styles.dockMoreOn) }} selected={more}
                onSelect={() => dockMore$.update(!more)}>
                <LocText entry={HUB_FMT.dockMore} args={{ N: numArg(layout.hidden, Unit.Integer) }} />
              </Button>
            )}
          </div>
        ))}
      </div>
    </div>
  );
}

/* ---- the key hints ------------------------------------------------------------------------------------------------------------- */

const MOUSE_SRC: Readonly<Record<string, string>> = {
  LMB: "Media/Mouse/LMB.svg", RMB: "Media/Mouse/RMB.svg", wheel: "Media/Mouse/Scrollwheel.svg",
};

export function KeyHintsView({ hints, t }: { hints: readonly KeyHint[]; t: Translate }): JSX.Element {
  return (
    <div className={cx(styles.buildStatusLine, styles.keyHints)} data-keyhints={hints.length}>
      {hints.map((h, i) => (
        <div key={h.word} className={cx(styles.keyHint, i > 0 && styles.keyHintNext)}>
          {h.cap !== "" && <div className={styles.keyCap}>{h.cap}</div>}
          {h.mouse !== "" && <img src={MOUSE_SRC[h.mouse]} className={styles.keyMouse} />}
          <div>{t(KEY_WORD[h.word] ?? ["", h.word])}</div>
        </div>
      ))}
    </div>
  );
}

/* ---- the view toggles ---------------------------------------------------------------------------------------------------------- */

/** Slope colors (contract 60: C# owns the option; its key and the Options page change it too) and Mergeable buildings (contract 37: arms
 *  the merge overlay; C# refuses without a Welcome Sign). Views, not tools: a family close leaves them as they are. */
export function ViewToggles({ d, t }: { d: DockInfo; t: Translate }): JSX.Element {
  const merge = !!d.mergeOverlay?.armed;
  const noGeometry = merge && d.mergeOverlay?.geometry === false;
  return (
    <div className={styles.viewToggles}>
      <div className={styles.toolCell} data-tool="slope">
        <Tip tip={<TipLines lines={[t(HUB_LOC.slopeOverlay), t(d.eu ? HUB_LOC.slopeOverlayTipEu : HUB_LOC.slopeOverlayTip),
          d.keys.slope !== "" && <LocText key="key" entry={HUB_FMT.dockKey} args={{ KEY: d.keys.slope }} />]} />} up>
          <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.toolButton, d.slope && styles.toolButtonOn) }} selected={d.slope}
            onSelect={() => hubTriggers.setSlopeOverlay(!d.slope)}>
            <Glyph src={TOOL_GLYPH.slope} className={styles.toolGlyph} />
          </Button>
        </Tip>
      </div>
      <div className={cx(styles.toolCell, styles.viewToggleNext)} data-tool="merge">
        <Tip tip={<TipLines lines={[t(HUB_LOC.mergeOverlay), t(HUB_LOC.mergeTileFact), merge && !noGeometry && t(HUB_LOC.mergeTileArmed),
          noGeometry && <LocText key="warn" entry={HUB_FMT.mergeWarnNoGeometry} args={{ M: numArg(d.mergeOverlay?.reachM ?? 0, Unit.Length) }} />]} />} up>
          <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.toolButton, merge && styles.toolButtonOn, !d.mergeTile && !merge && styles.toolButtonOff) }}
            selected={merge} disabled={!d.mergeTile && !merge} onSelect={() => hubTriggers.armMergeOverlay(!merge)}>
            <Glyph src={TOOL_GLYPH.merge} className={styles.toolGlyph} />
          </Button>
        </Tip>
      </div>
    </div>
  );
}
