/*
 * src/hub/BuildDock.tsx - the build half's dock, key hints and view toggle.
 * No binding is read here: BuildStrip.tsx (a panel file) reads them in OkFooter and passes them in, so the contract-mismatch footer (core
 * `build` only) never mounts a non-core subscription.
 * The dock takes the tile row's place and height while a tool runs. Cells past DOCK_ROWS rows go behind "More options (n)", so the dock
 * never grows or scrolls. A second page of facts alone is dropped: the fold always opens an option.
 * Key hints show the player's own chords (C# keyHints); an unbound action has no hint, and the hub never prints a default.
 * Each control is a cs2/ui Button with focusKey={FOCUS_DISABLED} in its own Tip (one focusable child per vanilla Tooltip).
 * Engine notes: EngineNotes/BuildDock.tsx.md
 */
import type { ReactNode } from "react";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import { BAND, GLADE_LEVEL_MAX, GLADE_LEVEL_MIN, PARK_PICKS, REGRADE, STAR_PART, TRAIL_GROUND, TRAIL_KIND, TRAIL_OP, clampGladeLevel, hubTriggers, sameEntity, NULL_ENTITY } from "../bindings";
import type { DrawRun, GladeState, KeyHints, LiftLineState, MergeOverlayState, QuickRunsState, ResortStarsArea, SignToolState } from "../bindings";
import type { LocEntry, Translate } from "../l10n";
import { buildMeta } from "./buildItems";
import type { OrderedBuildItem } from "./buildItems";
import { DOCK_COLUMNS, DOCK_ROWS, GLADE_STOPS, PLANNER_STEPS, RULE_DIST_M, dockLayout, line1Variant, liftTypeChip, liftTypeLocked } from "./hubRules";
import type { DockTool, KeyHint } from "./hubRules";
import { dockMore$ } from "./hubState";
import { BUILD_LABEL, HUB_FMT, HUB_LOC, KEY_WORD, LIFT_TYPE, REGRADE_WHY, bandEntries, gladeLevelEntry, signKindEntry } from "./hubText";
import { BandMarker, CheckBox, Glyph, LocText, Tip, TipLines, cx, numArg, useUnits, volumeArg } from "./parts";
import type { TipLine } from "./parts";
import { IconText } from "./iconText";
import { starTips } from "./StarLine";
import { PARK_GLYPH, SIGN_KIND_ART, TOOL_GLYPH, TRAIL_TOGGLE_GLYPH } from "./hubIcons";
import { STEP_TEXT, STEP_TIP, plannerNow } from "./QuickRunsControls";
import { PumpFeedLine } from "./Operations";
import { PARK_FEATURE_TEXT } from "./RunPropControls";
import { featureTip } from "./RunList";
import { Slider } from "./Slider";
import { TileButton, costFacts, drawFacts, kindOf, labelEntry, stepCost, terrainLine } from "./buildTiles";
import type { TileView } from "./buildTiles";
import styles from "./hub.module.scss";

/** One labeled option of the dock: the label at the left, its control at the right. `wide` spans both columns. */
export interface DockCell {
  key: string;
  label: string;
  wide?: boolean;
  /** A fact cell: its value keeps its whole width and the label gives way (shrinks, then ellipsis). */
  fact?: boolean;
  /** A cell that holds no control (a dim note, a step readout); a fact cell holds none either. A fold page never holds these alone. */
  info?: boolean;
  /** A long name beside a check box: the cell gets more of the row as the text grows. */
  room?: boolean;
  /** The cell is as wide as its control; the others share the rest of the row. */
  fit?: boolean;
  control: JSX.Element;
}

/** What the ok panel passes for the dock, the key hints and the view toggles (BuildStrip OkFooter reads the bindings). */
export interface DockInfo {
  draw: DrawRun;
  keys: KeyHints;
  glade: GladeState;
  quick: QuickRunsState;
  liftLine: LiftLineState;
  slope: boolean;
  /** The European run grading is in use (the Slope colors tip). */
  eu: boolean;
  /** A Welcome Sign exists: the merge overlay can arm (C# refuses without one). The Lodges family's Merge tile. */
  mergeTile: boolean;
  mergeOverlay: MergeOverlayState | null;
  /** The Signs dock (the Safety family's Signs tile). */
  signs: SignToolState;
  /** The stars of the shown ski area: what the lights and a park do for the next one. */
  stars: ResortStarsArea | null;
}

/* ---- controls ------------------------------------------------------------------------------------------------------------------ */

/** A segmented choice: text chips, the chosen one lit. A chip that is off is no button: a disabled button takes no hover, so its tooltip would not show. */
function Seg({ items }: { items: ReadonlyArray<{ key: string; label: string; on: boolean; tip?: ReactNode; disabled?: boolean; onSelect: () => void }> }): JSX.Element {
  return (
    <>
      {items.map((c, i) => (
        <Tip key={c.key} tip={c.tip}>
          {c.disabled ? <div className={cx(styles.dockChip, styles.dockChipOff, i > 0 && styles.dockChipNext)}>{c.label}</div>
            : <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.dockChip, c.on && styles.dockChipOn, i > 0 && styles.dockChipNext) }}
              selected={c.on} onSelect={c.onSelect}>
              {c.label}
            </Button>}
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

/** What the next trail is: a trail on the ground as it is, a graded road, one that only digs, or a bowl. One tool draws them all. */
function shapeCell(draw: DrawRun, t: Translate): DockCell {
  const mode = draw.bowl ? "bowl" : draw.catTrack ? (draw.skiWay ? "dig" : "road") : "trail";
  const ground = (key: string, text: LocEntry, tip: LocEntry, id: number) =>
    ({ key, label: t(text), on: mode === key, tip: t(tip), onSelect: () => hubTriggers.setDrawRun("ground", id) });
  return {
    key: "shape",
    label: t(HUB_LOC.dockShape),
    wide: true,
    control: (
      <Seg items={[
        ground("trail", HUB_LOC.drawShapeTrail, HUB_LOC.drawShapeTrailTip, TRAIL_GROUND.AsIs),
        ground("road", HUB_LOC.dockRoad, HUB_LOC.dockRoadTip, TRAIL_GROUND.Graded),
        ground("dig", HUB_LOC.catTrackSkiWay, HUB_LOC.catTrackSkiWayTip, TRAIL_GROUND.DigOnly),
        { key: "bowl", label: t(HUB_LOC.drawShapeBowl), on: mode === "bowl", tip: t(HUB_LOC.trailBowlNote),
          onSelect: () => hubTriggers.setDrawRun("bowl", 1) },
      ]} />
    ),
  };
}

/** A trail's name with one act beside it, and what stands between the two. */
function nameCell(name: string, act: { label: string; tip?: ReactNode; onSelect: () => void }, extra?: ReactNode): DockCell {
  return {
    key: "name", label: "", wide: true,
    control: (
      <>
        <Fact>{name}</Fact>
        {extra}
        <Tip tip={act.tip}>
          <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.dockChip, styles.dockChipKeep) }} onSelect={act.onSelect}>{act.label}</Button>
        </Tip>
      </>
    ),
  };
}

/** One act of the picked trail's name row. Off, it is no button: a disabled button takes no hover, so its tooltip (why it is off) would not show. */
function NameAct({ tip, off, onSelect, children }: { tip?: ReactNode; off?: boolean; onSelect: () => void; children: ReactNode }): JSX.Element {
  const look = cx(styles.dockChip, styles.dockChipKeep, off && styles.dockChipOff);
  return (
    <Tip tip={tip}>
      {off ? <div className={look}>{children}</div>
        : <Button focusKey={FOCUS_DISABLED} theme={{ button: look }} onSelect={onSelect}>{children}</Button>}
    </Tip>
  );
}

const regradeAct = (value: number) => () => hubTriggers.setDrawRun("regrade", value);

/** The picked trail's offer of an easier rating. Off when it cannot be done: the tooltip says why. */
function regradeChip(draw: DrawRun, t: Translate): JSX.Element {
  const tip = draw.regradeWhy !== "DEEP" ? t(REGRADE_WHY[draw.regradeWhy] ?? HUB_LOC.dockRegradeTip)
    : <LocText entry={HUB_FMT.regradeDeep} args={{ DEPTH: numArg(draw.regradeDepth, Unit.Length), MAX: numArg(RULE_DIST_M.regradeDepth, Unit.Length) }} />;
  return (
    <NameAct tip={tip} off={draw.regrade !== REGRADE.Ready} onSelect={regradeAct(1)}>
      {t(HUB_LOC.dockRegrade)}
      <BandMarker band={draw.regradeTo} />
    </NameAct>
  );
}

/** What the regrade that waits costs, the earth it moves and how deep it goes. */
function RegradePlan({ draw }: { draw: DrawRun }): JSX.Element {
  const feet = useUnits().lengthImperial;
  return <LocText entry={HUB_FMT.dockRegradePlan}
    args={{ MONEY: numArg(draw.regradeCost, Unit.Money), VOL: volumeArg(draw.regradeEarth, feet), DEPTH: numArg(draw.regradeDepth, Unit.Length) }} />;
}

/** The regrade that waits: the trail's name with Back and Build, then the plan. Back stands where Regrade was clicked: a double click pays nothing. */
function regradeCells(draw: DrawRun, t: Translate): DockCell[] {
  const poor = draw.regradeWhy === "MONEY";
  return [
    { key: "name", label: "", wide: true,
      control: (
        <>
          <Fact>{draw.pickedName}</Fact>
          <NameAct onSelect={regradeAct(0)}>{t(HUB_LOC.pageBack)}</NameAct>
          <NameAct tip={poor ? t(HUB_LOC.mergeCardNoMoney) : undefined} off={poor} onSelect={regradeAct(2)}>{t(HUB_LOC.buildLead)}<BandMarker band={draw.regradeTo} /></NameAct>
        </>
      ) },
    { key: "regrade", label: "", wide: true, fact: true,
      control: <Fact><RegradePlan draw={draw} /></Fact> },
  ];
}

/** The picked trail's or bowl's name with its Delete. */
function pickedNameCell(draw: DrawRun, t: Translate, extra?: ReactNode): DockCell {
  const back = <LocText entry={HUB_FMT.trailRefund} args={{ MONEY: numArg(draw.pickedRefund, Unit.Money) }} />;
  return nameCell(draw.pickedName,
    { label: t(HUB_LOC.dockDelete), tip: draw.pickedKind === TRAIL_KIND.CatTrack ? <TipLines lines={[back, t(HUB_LOC.trailDeleteGround)]} /> : back,
      onSelect: () => hubTriggers.setDrawRun("deletePicked", 1) },
    extra);
}

/** The picked trail: its name and what can be done to it. It takes the whole dock until a click on the ground. */
function pickedCells(draw: DrawRun, t: Translate, stars: ResortStarsArea | null): DockCell[] {
  if (draw.regrade === REGRADE.Open) return regradeCells(draw, t);
  const bowl = draw.pickedKind === TRAIL_KIND.Bowl;
  // no tooltip: the lit act says beside the cursor what to click
  const op = (key: string, text: LocEntry, id: number) =>
    ({ key, label: t(text), on: draw.op === id, disabled: bowl, onSelect: () => hubTriggers.setDrawRun("op", id) });
  return [pickedNameCell(draw, t, draw.regradeTo > 0 && regradeChip(draw, t)), {
    key: "picked",
    label: "",
    wide: true,
    control: (
      <Seg items={[
        op("split", HUB_LOC.dockSplit, TRAIL_OP.Split),
        op("cut", HUB_LOC.dockCut, TRAIL_OP.Cut),
        op("point", HUB_LOC.dockPoint, TRAIL_OP.Point),
        { key: "park", label: t(HUB_LOC.dockPark), on: false, tip: <TipLines lines={[t(HUB_LOC.dockParkTip), ...starTips(stars, STAR_PART.Park)]} />, disabled: draw.pickedKind !== TRAIL_KIND.Groomed,
          onSelect: () => hubTriggers.setDrawRun("park", 1) },
        { key: "trees", label: t(HUB_LOC.sectionTrees), on: false, tip: t(HUB_LOC.treesApplyTo), onSelect: () => hubTriggers.gladeToggle() },
      ]} />
    ),
  }];
}

/** The first row while drawing: what waits, else the shapes. */
function headCells(draw: DrawRun, t: Translate, buildKey: string): DockCell[] {
  return draw.pending && !draw.direct ? pendingCells(draw, buildKey, t) : [shapeCell(draw, t)];
}

/** Build on release: off, strokes wait for Create. */
function directCell(draw: DrawRun, t: Translate): DockCell {
  return { key: "direct", label: t(HUB_LOC.dockDirect), room: true,
    control: <Check on={draw.pending && !draw.direct ? null : draw.direct} tip={t(HUB_LOC.dockDirectTip)} onSet={(on) => hubTriggers.setDrawRun("direct", on ? 1 : 0)} /> };
}

/* A drawn trail waits for Create. Create and Cancel take the Shape cell's place (a mode change would drop the trail);
 * each button carries its key as the vanilla key cap: the player's Build key (keys.build, no cap when unbound) and Esc (the frontend's Back
 * closes the tool, which discards the trail). A blocked Create is off and its tooltip says why (C# pendingBlock: too short, no money; a
 * stroke too long or not finite, which a brush stroke hardly makes, has no tip: the cursor tooltip names every refusal). */
const CREATE_BLOCK: Readonly<Record<string, LocEntry>> = {
  REFUSE_SHORT: HUB_LOC.dockCreateShort, REFUSE_MONEY: HUB_LOC.mergeCardNoMoney, REFUSE_HIGHWAY: HUB_LOC.dockCreateHighway,
  REFUSE_LAND: HUB_LOC.dockCreateLand,
};
function pendingCells(draw: DrawRun, buildKey: string, t: Translate): DockCell[] {
  const block = draw.pendingBlock;
  const reason = CREATE_BLOCK[block];
  const why = reason ? t(reason) : undefined;
  const button = (key: string, cap: string, word: string, disabled: boolean, tip: string | undefined, onSelect: () => void): DockCell => ({
    key, label: "",
    control: (
      <Tip tip={tip}>
        {disabled ? <div className={cx(styles.dockChip, styles.dockChipOff)}>{cap !== "" && <div className={styles.keyCap}>{cap}</div>}{word}</div>
          : <Button focusKey={FOCUS_DISABLED} theme={{ button: styles.dockChip }} onSelect={onSelect}>
            {cap !== "" && <div className={styles.keyCap}>{cap}</div>}
            {word}
          </Button>}
      </Tip>
    ),
  });
  return [
    button("create", buildKey, t(HUB_LOC.dockCreate), block !== "", why, () => hubTriggers.setDrawRun("create", 1)),
    button("cancel", "Esc", t(HUB_LOC.dockCancel), false, undefined, () => hubTriggers.setDrawRun("cancel", 1)),
  ];
}

/** Keep to: the hardest rating a new trail may get, in the symbols of the run grading. An offer: it blocks no stroke. */
function keepCell(draw: DrawRun, t: Translate, eu: boolean): DockCell {
  return {
    key: "keep", label: t(HUB_LOC.dockKeepTo), fit: true,
    control: (
      <>
        <Seg items={[{ key: "any", label: t(HUB_LOC.dockKeepAny), on: draw.target === 0, onSelect: () => hubTriggers.setDrawRun("target", 0) }]} />
        {[BAND.Green, BAND.Blue, BAND.Black].map((band) => {
          const on = draw.target === band;
          return (
            <Tip key={band} tip={<TipLines lines={bandEntries(band, eu).map((e) => t(e))} />}>
              <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.dockGlyphButton, styles.dockChipNext, on && styles.dockRatingOn) }}
                selected={on} onSelect={() => hubTriggers.setDrawRun("target", band)}>
                <BandMarker band={band} />
              </Button>
            </Tip>
          );
        })}
      </>
    ),
  };
}

/** The options every line has, one state for a trail and a graded road (kept for the session). */
function snapCell(draw: DrawRun, t: Translate): DockCell {
  return { key: "snap", label: t(HUB_LOC.dockSnapping),
    control: <Check on={draw.snap} tip={t(HUB_LOC.dockSnappingTip)} onSet={(on) => hubTriggers.setDrawRun("snap", on ? 1 : 0)} /> };
}

function lightsCell(draw: DrawRun, t: Translate, tip: ReactNode): DockCell {
  return { key: "lights", label: t(HUB_LOC.runPropsLights),
    control: <Check on={draw.lights} tip={tip} onSet={(on) => hubTriggers.setDrawRun("lights", on ? 1 : 0)} /> };
}

function signsCell(draw: DrawRun, t: Translate): DockCell {
  return { key: "signs", label: t(HUB_LOC.trailSigns),
    control: <Check on={draw.signs} tip={t(HUB_LOC.dockSigns)} onSet={(on) => hubTriggers.setDrawRun("signs", on ? 1 : 0)} /> };
}

/** Why the Snowmaking check stands as it does, and what the snow guns ask of the pump house. */
function gunsLines(draw: DrawRun, t: Translate): TipLine[] {
  return [
    t(HUB_LOC.dockGunsWhy),
    draw.gunTrails > 0 && draw.gunTrails < draw.drawn
      && <LocText key="some" entry={HUB_FMT.dockGunsSome} args={{ N: numArg(draw.gunTrails, Unit.Integer), MAX: numArg(draw.drawn, Unit.Integer) }} />,
    draw.gunsHa >= 0 && <PumpFeedLine key="feed" feed={draw} />,
  ];
}

/** A trail: its shape, its hardest rating, grooming and snowmaking; the rest is behind the fold. Two options share a cell, or the dock's
 *  two pages would not hold them all. */
function trailCells(draw: DrawRun, t: Translate, buildKey: string, active: OrderedBuildItem | null, eu: boolean, stars: ResortStarsArea | null): DockCell[] {
  const needs = t(HUB_LOC.trailPropsNeedsGroomed);
  const tip = (what: "guns" | "lights"): JSX.Element => <TipLines lines={[...featureTip(t, what, false), stepCost(active?.item, what), ...(what === "guns" ? gunsLines(draw, t) : starTips(stars, STAR_PART.Lights))]} />;
  const toggle = (key: "lights" | "signs", text: LocEntry, on: boolean, tipOf: ReactNode, disabled?: boolean) =>
    ({ key, label: t(text), on, tip: tipOf, disabled, onSelect: () => hubTriggers.setDrawRun(key, on ? 0 : 1) });
  // the signs of the trail list's toggles: two words would not fit beside Keep to
  const glyph = (key: "groomed" | "guns", text: LocEntry, on: boolean, disabled: boolean, more: TipLine): JSX.Element => (
    <Tip tip={<TipLines lines={[t(text), more]} />}>
      {disabled ? (
        // not a button: a disabled button takes no hover, so the reason would never show
        <div className={cx(styles.dockGlyphButton, styles.dockGlyphButtonOff, styles.dockChipNext)}>
          <Glyph src={TRAIL_TOGGLE_GLYPH[key]} className={cx(styles.dockToggleGlyph, styles.dockToggleGlyphOff)} />
        </div>
      ) : <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.dockGlyphButton, styles.dockChipNext, on && styles.dockGlyphButtonOn) }}
        selected={on} onSelect={() => hubTriggers.setDrawRun(key, on ? 0 : 1)}>
        <Glyph src={TRAIL_TOGGLE_GLYPH[key]} className={styles.dockToggleGlyph} />
      </Button>}
    </Tip>
  );
  return [
    ...headCells(draw, t, buildKey),
    keepCell(draw, t, eu),
    { key: "care", label: "", fit: true, control: (
      <>
        {glyph("groomed", HUB_LOC.runPropsGroomed, draw.groomed, false, needs)}
        {glyph("guns", HUB_LOC.runPropsGuns, draw.groomed && draw.guns, !draw.groomed, draw.groomed ? tip("guns") : needs)}
      </>
    ) },
    { key: "extras", label: "", control: (
      <Seg items={[
        toggle("lights", HUB_LOC.runPropsLights, draw.groomed && draw.lights, draw.groomed ? tip("lights") : needs, !draw.groomed),
        toggle("signs", HUB_LOC.trailSigns, draw.signs, t(HUB_LOC.dockSigns)),
      ]} />
    ) },
    snapCell(draw, t),
    directCell(draw, t),
  ];
}

/** The bowl brush. A bowl that the hub's Edit opened has its name and Delete in the note's place, until the brush works on another one. */
function bowlCells(draw: DrawRun, t: Translate): DockCell[] {
  if (!sameEntity(draw.picked, NULL_ENTITY)) return [pickedNameCell(draw, t), shapeCell(draw, t)];
  return [shapeCell(draw, t), { key: "note", label: "", wide: true, info: true, control: <Fact dim>{t(HUB_LOC.trailBowlNote)}</Fact> }];
}

function parkCells(draw: DrawRun, t: Translate): DockCell[] {
  return [
    nameCell(draw.parkTrailName, { label: t(HUB_LOC.mapAreaDone), onSelect: () => hubTriggers.setDrawRun("park", 0) }),
    {
      key: "feature", label: t(HUB_LOC.dockFeature), wide: true,
      control: (
        <>
          {PARK_PICKS.map((p, i) => {
            const on = draw.parkPick === i;
            return (
              <Tip key={p} tip={t(PARK_FEATURE_TEXT[p])}>
                <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.dockGlyphButton, on && styles.dockGlyphButtonOn, i > 0 && styles.dockChipNext) }}
                  selected={on} onSelect={() => hubTriggers.setDrawRun("parkPick", i)}>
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

/** The Signs dock. Two rows: the difficulty markers of the grading in use (their rating icons in color) and the
 *  hazard signs (mask glyphs). A click arms that kind in the game's object tool; the lit one does nothing (the tile stops the tool). C#
 *  sends only the kinds it can place (signTool.kinds). */
function signCells(s: SignToolState, t: Translate): DockCell[] {
  const marker = (id: string): boolean => SIGN_KIND_ART[id]?.mask === false;
  const costOf = (id: string): number => { const k = (s.kinds ?? []).indexOf(id); return k >= 0 ? s.costs?.[k] ?? -1 : -1; };   // what the object tool charges for one
  const row = (key: string, label: string, ids: readonly string[]): DockCell | null => ids.length === 0 ? null : {
    key, label, wide: true,
    control: (
      <>
        {ids.map((id, i) => {
          const on = s.active === id;
          const art = SIGN_KIND_ART[id];
          return (
            <Tip key={id} tip={<LocText entry={HUB_FMT.buildLineCost} args={{ NAME: t(signKindEntry(id)), COST: numArg(costOf(id), Unit.Money) }} />}>
              <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.dockGlyphButton, on && styles.dockGlyphButtonOn, i > 0 && styles.dockChipNext) }}
                selected={on} onSelect={() => { if (!on) hubTriggers.placeSign(id); }}>
                {!art ? t(signKindEntry(id))
                  : art.mask ? <Glyph src={art.src} className={styles.dockGlyph} />
                  : <img src={art.src} className={cx(styles.dockSignIcon, art.wide && styles.dockSignIconWide)} />}
              </Button>
            </Tip>
          );
        })}
      </>
    ),
  };
  const kinds = s.kinds ?? [];
  return [row("difficulty", t(HUB_LOC.dockDifficulty), kinds.filter(marker)), row("hazard", t(HUB_LOC.dockHazard), kinds.filter((id) => !marker(id)))]
    .filter((c): c is DockCell => c !== null);
}

/** A graded road: the same options as a trail, without Groomed (its snow guns groom it) and with Smooth rolls and Even slope. */
function roadCells(draw: DrawRun, t: Translate, buildKey: string): DockCell[] {
  return [
    ...headCells(draw, t, buildKey),
    { key: "trackGuns", label: t(HUB_LOC.runPropsGuns), room: true,
      control: <Check on={draw.trackGuns} tip={featureTip(t, "guns", true)[0]} onSet={(on) => hubTriggers.setDrawRun("trackGuns", on ? 1 : 0)} /> },
    signsCell(draw, t),
    // One cell for the two: a graded road has as many cells as the dock's two pages hold. A lit chip turns off again, and C# never has both on
    { key: "slope", label: "", room: true,
      control: (
        <Seg items={[
          { key: "smoothRolls", label: t(HUB_LOC.catTrackSmoothRolls), on: draw.smoothRolls, tip: t(HUB_LOC.catTrackSmoothRollsTip),
            onSelect: () => hubTriggers.setDrawRun("smoothRolls", draw.smoothRolls ? 0 : 1) },
          { key: "evenSlope", label: t(HUB_LOC.catTrackEvenSlope), on: draw.evenSlope, tip: t(HUB_LOC.catTrackEvenSlopeTip),
            onSelect: () => hubTriggers.setDrawRun("evenSlope", draw.evenSlope ? 0 : 1) },
        ]} />
      ) },
    snapCell(draw, t),
    lightsCell(draw, t, featureTip(t, "lights", true)[0]),
    directCell(draw, t),
  ];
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
  return [{ key: "step", label: t(HUB_LOC.dockStep), wide: true, info: true, control: <Steps steps={steps} now={plannerNow(q)} /> }];
}

/** The lift tool's step: PickBase 0, PickTop 1, then the towers (Edit, Emitted, Applying). */
export function liftStepIndex(state: string): number {
  return state === "PickBase" || state === "" ? 0 : state === "PickTop" ? 1 : 2;
}

/** The Type row of a lift station or line. `types` = the same role (base, top or line) in each complete lift type, in
 *  LIFT_TYPE_IDS order (BuildStrip). A chip starts that type's item; the lit one does nothing (a launch of the active item would stop the
 *  tool). Locked while a line is drawn: the type follows the base station, and a change would drop the line. The lift tool opened by its key
 *  (no lit tile) lights the chip of liftLine.type: none before the first station, the base's type after it. */
function typeCell(types: readonly OrderedBuildItem[], activeId: string | null, locked: boolean, t: Translate): DockCell | null {
  if (types.length < 2) return null;
  return {
    key: "type", label: t(HUB_LOC.dockType), wide: true,
    control: (
      <Seg items={types.map((s) => {
        const type = buildMeta(s.id)?.liftType ?? "";
        const on = s.id === activeId;
        return { key: s.id, label: LIFT_TYPE[type] ? t(LIFT_TYPE[type]) : type, on, disabled: locked && !on,
          tip: type === "tbar" ? t(HUB_LOC.buildShortTBar) : undefined,
          onSelect: () => { if (!on) hubTriggers.launch(s.id); } };
      })} />
    ),
  };
}

function liftCells(line: LiftLineState, active: OrderedBuildItem | null, types: readonly OrderedBuildItem[], t: Translate): DockCell[] {
  const steps = [
    { key: "base", label: t(BUILD_LABEL.base) }, { key: "top", label: t(BUILD_LABEL.top) }, { key: "towers", label: t(HUB_LOC.dockTowers) },
  ];
  const cells: DockCell[] = [];
  const lit = liftTypeChip(active ? active.id : null, types.map((s) => [s.id, buildMeta(s.id)?.liftType ?? ""] as const), line.active ? line.type : "");
  const type = typeCell(types, lit, liftTypeLocked(line.active, line.typeFree), t);
  if (type) cells.push(type);
  cells.push({ key: "step", label: t(HUB_LOC.dockStep), wide: true, info: true, control: <Steps steps={steps} now={liftStepIndex(line.state)} /> });
  // The lift costs read "<money> per km of line": one cell each over the whole row.
  if (active) for (const f of costFacts(active, t)) cells.push({ key: "f" + cells.length, label: f.label, wide: true, fact: true, control: <Fact>{f.value}</Fact> });
  return cells;
}

/** A vanilla tool (a station, a building, the fence, a shed): the dock shows what vanilla's own panel cannot, the asset's facts. A snow
 *  shed adds the Width row, a fence the Type row: its siblings in the family, one chip each (a click starts that one). */
const MID_WAYS = [["straight", HUB_LOC.midStraight], ["left", HUB_LOC.midLeft], ["right", HUB_LOC.midRight]] as const;

function vanillaCells(active: OrderedBuildItem, siblings: readonly OrderedBuildItem[], t: Translate, midStation = ""): DockCell[] {
  const cells: DockCell[] = [];
  // A lift station's siblings are its role in the other lift types (BuildStrip): the Type row
  if (kindOf(active.id) === "station") {
    const type = typeCell(siblings, active.id, false, t);
    if (type) cells.push(type);
    if (midStation !== "") cells.push({ key: "mid", label: t(HUB_LOC.liftMidStation), wide: true, control: (
      <Seg items={MID_WAYS.map(([way, text]) => ({ key: way, label: t(text), on: way === midStation, onSelect: () => hubTriggers.liftMidStation(way) }))} />
    ) });
  }
  const kind = kindOf(active.id);
  if (siblings.length > 1 && (kind === "shed" || kind === "fence")) {
    const shed = kind === "shed";
    cells.push({ key: shed ? "width" : "type", label: t(shed ? HUB_LOC.dockWidth : HUB_LOC.dockType), wide: true, control: (
      <Seg items={siblings.map((s) => ({ key: s.id, label: t(BUILD_LABEL[s.id] ?? labelEntry(s.id)), on: s.id === active.id, onSelect: () => hubTriggers.launch(s.id) }))} />
    ) });
  }
  const terrain = terrainLine(active.id);
  // A fold never opens facts alone. The status line names the one-time cost ("<name> · <cost>",
  // Line1), so the dock does not repeat it. A station: its power and terrain as ONE fact line under the Type row (its monthly fact is a
  // sentence, the whole lift is billed by length: the tile's tooltip carries it). Every fact past the first page drops (dockLayout), never
  // behind the fold: the tile's tooltip has them all, so the terrain line comes before the draws.
  if (kind === "station") {
    const power = drawFacts(active.id, t, true)[0];
    if (power || terrain) {
      cells.push({ key: "facts", label: power ? power.label : "", wide: true, fact: true, control: (
        <Fact dim={!power}>{power && terrain ? <LocText entry={HUB_FMT.dockStationFacts} args={{ POWER: power.value, TERRAIN: t(terrain) }} />
          : power ? power.value : t(terrain!)}</Fact>
      ) });
    }
    return cells;
  }
  const costs = costFacts(active, t);
  const shown = line1Variant(kind, active.item) === "cost" ? costs.filter((f) => f.label !== t(HUB_LOC.buildTipOnce)) : costs;
  const lift = kind === "line";   // lift costs read "<money> per km of line": whole row
  for (const f of shown) cells.push({ key: "c" + cells.length, label: f.label, wide: lift || kind === "fence", fact: true, control: <Fact>{f.value}</Fact> });
  if (terrain) cells.push({ key: "terrain", label: "", fact: true, control: <Fact dim>{t(terrain)}</Fact> });
  for (const f of drawFacts(active.id, t, true)) cells.push({ key: "d" + cells.length, label: f.label, fact: true, control: <Fact>{f.value}</Fact> });
  return cells;
}

/** The cells of the engaged tool. `active` = the lit build tile (null for the tree tool and the planner), `siblings` = its alternatives:
 *  the shed widths, or a lift item's role in each complete lift type (the lift tool without a lit tile: the line of each type). */
export function dockCells(tool: DockTool, d: DockInfo | null, active: OrderedBuildItem | null, siblings: readonly OrderedBuildItem[], t: Translate): DockCell[] {
  const draw = d && (tool === "trail" || tool === "catTrack") ? d.draw : null;
  if (draw && !(draw.pending && !draw.direct) && !sameEntity(draw.picked, NULL_ENTITY)) return pickedCells(draw, t, d ? d.stars : null);
  switch (tool) {
    case "trail": return d ? trailCells(d.draw, t, d.keys.build, active, d.eu, d.stars) : [];
    case "bowl": return d ? bowlCells(d.draw, t) : [];
    case "park": return d ? parkCells(d.draw, t) : [];
    case "catTrack": return d ? roadCells(d.draw, t, d.keys.build) : [];
    case "trees": return d ? treeCells(d.glade, t) : [];
    case "planner": return d ? plannerCells(d.quick, t) : [];
    case "liftLine": return d ? liftCells(d.liftLine, active, siblings, t) : active ? vanillaCells(active, [], t) : [];
    case "merge": return [];   // The status line carries the overlay's legend, the Merge tile's tooltip its facts
    case "signs": return d ? signCells(d.signs, t) : [];
    default: return active ? vanillaCells(active, siblings, t, d?.liftLine.midStation) : [];
  }
}

/* ---- the dock ------------------------------------------------------------------------------------------------------------------ */

export function Dock({ tile, cells, more, t }: { tile: TileView | null; cells: readonly DockCell[]; more: boolean; t: Translate }): JSX.Element {
  const layout = dockLayout(cells.map((c) => (c.wide ? DOCK_COLUMNS : 1)), more, cells.map((c) => !c.fact && !c.info));
  // The fold page holds fewer rows than DOCK_ROWS: the fold button gets a row of its own, so a long fact keeps its row (the lift line's
  // monthly cost would run under the button).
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
                <div key={c.key} className={cx(styles.dockCell, c.wide && styles.dockCellWide, c.room && styles.dockCellRoom, c.fit && styles.dockCellFit, k > 0 && styles.dockCellNext)} data-cell={c.key}>
                  {c.label !== "" && <div className={styles.dockLabel}>{c.label}</div>}
                  <div className={cx(styles.dockControl, c.fact && styles.dockControlFact)}>{c.control}</div>
                </div>
              );
            })}
            {row.length > 0 && row.every((ci) => cells[ci].fit) && <div className={styles.dockCell} />}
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

/** The status row's key hints. `side`: beside a line of text that keeps the free width. */
export function KeyHintsView({ hints, side, t }: { hints: readonly KeyHint[]; side?: boolean; t: Translate }): JSX.Element {
  return (
    <div className={cx(styles.buildStatusLine, styles.keyHints, side && styles.keyHintsSide)} data-keyhints={hints.length}>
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

/** Slope colors (C# owns the option; its key and the Options page change it too). A view, not a tool: a family close leaves it as
 *  it is. The Lodges family's Merge tile arms the merge overlay (BuildStrip). */
export function ViewToggles({ d, t }: { d: DockInfo; t: Translate }): JSX.Element {
  return (
    <div className={styles.viewToggles}>
      <div className={styles.toolCell} data-tool="slope">
        <Tip tip={<TipLines lines={[t(HUB_LOC.slopeOverlay), d.eu
          ? <LocText key="bands" entry={HUB_FMT.slopeOverlayTipEu} args={{ DIST: numArg(RULE_DIST_M.slopeOverlay, Unit.Length) }} />
          : <IconText key="bands" entry={HUB_FMT.slopeOverlayTip} args={{ DIST: numArg(RULE_DIST_M.slopeOverlay, Unit.Length) }} />,
          d.keys.slope !== "" && <LocText key="key" entry={HUB_FMT.dockKey} args={{ KEY: d.keys.slope }} />]} />} up>
          <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.toolButton, d.slope && styles.toolButtonOn) }} selected={d.slope}
            onSelect={() => hubTriggers.setSlopeOverlay(!d.slope)}>
            <Glyph src={TOOL_GLYPH.slope} className={styles.toolGlyph} />
          </Button>
        </Tip>
      </div>
    </div>
  );
}
