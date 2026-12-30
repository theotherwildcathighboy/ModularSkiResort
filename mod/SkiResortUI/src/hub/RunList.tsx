/*
 * src/hub/RunList.tsx - one run row of the Runs view (RunLine) and the list header (RunHeader).
 * Row `div.runRow` (fixed 1.9 em): [fly part | toggles | pen]; the toggles and the pen are sibling Buttons, never nested in the fly part.
 * While a row renames, the fly part is a plain div with RenameField (an <input> is never inside a <button>).
 * Every Button passes FOCUS_DISABLED (rule R15). Number columns carry the useNumberSamples widths (no jitter).
 * RunLine is memoized on every prop and every RunRow / RunLive field (hubRules.sameFields).
 * Name room (Overpass advances): 167 / 201 / 224 rem at 100 / 130 / 150 % text; the ellipsis is the net, the full name is tooltip line 1.
 * Engine notes: EngineNotes/RunList.tsx.md
 */
import { memo } from "react";
import { Unit } from "cs2/l10n";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { OPEN_STATE, RUN_END, RUN_GROOM_WHY, RUN_GUN_WHY, RUN_HAZARD, RUN_KIND, RUN_SNOW_GAP, TRAIL_KIND, gradeScheme$, hubTriggers } from "../bindings";
import type { RunLive, RunRow } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry, Translate } from "../l10n";
import { isRunKind } from "./buildItems";
import { DANGER_WORDS, NIGHT_CLOSE_MIN, PATROL_RADIUS_M, TRAIL_SEASON_DONE, hectares, isCatTrackRow, closedWaitsForCheck, nightSnowLineShown, sameFields, snowBarsCm, trailHazardShown, trailStateShown } from "./hubRules";
import { clockText } from "./trailMapRules";
import { sendHoverRun } from "./hubState";
import { HUB_FMT, HUB_LOC, bandEntry, runFeaturesEntry } from "./hubText";
import { BandMarker, ColumnLength, Glyph, HalfDot, InfoLine, LocText, Num, NumCell, Tip, TipLines, areaArg, cx, depthValue, meterArg, numArg, RowShell, slopeArg, useTwelveHour, useUnits } from "./parts";
import { TRAIL_TOGGLE_GLYPH } from "./hubIcons";
import { LoadLine } from "./LoadRow";
import type { DisplayUnits } from "./units";
import type { NumberSamples } from "./parts";
import { RenameField } from "./RenameField";
import { trailLabel } from "./trailMapRules";
import { CLICK_SOUND } from "./sounds";
import styles from "./hub.module.scss";

export interface RunLineProps {
  row: RunRow;
  live: RunLive | undefined;
  /** Name of the lift that serves the run (LiftRow.name by RunRow.servedBy), or undefined. */
  liftName: string | undefined;
  t: Translate;
  samples: NumberSamples;
  focused: boolean;
  renaming: boolean;
  gating: boolean;
  /** the area is off-season (hubRules.todaySummer of its live row): an on toggle reads on-but-idle. */
  offSeason: boolean;
  /** hubRules.trailNightMin: when this trail opens again while it is closed for the night (the trail text leads with that), 0 = it is not. */
  night: number;
  /** out of the season (hubRules.closedTrailsStay): a closed trail reads "Closed: off-season". */
  closedSeason: boolean;
  /** The trail its loose top / bottom stops short of (RunRow.joinTop / joinBottom, named by RunsView), null = that end has none. */
  joinTop: string | null;
  joinBottom: string | null;
  onPick: (row: RunRow) => void;
  /** Toggle the rename field of this row (id = entityId(row.entity)). */
  onPen: (row: RunRow) => void;
  onRename: (row: RunRow, text: string) => void;
  onRenameClose: () => void;
}

/** What a trail's snow guns do now, or why they make no snow. null = it has none, or nothing is known. */
export function gunLineOf(live: RunLive, t: Translate): string | JSX.Element | null {
  switch (live.gunWhy) {
    case RUN_GUN_WHY.Making:
      return live.gunPct > 0 && live.gunPct < 100 ? <LocText key="gp" entry={HUB_FMT.runGunsPart} args={{ PCT: numArg(live.gunPct, Unit.Percentage) }} /> : t(HUB_LOC.runGunsMaking);
    case RUN_GUN_WHY.DepthReached: return t(HUB_LOC.runGunsDepth);
    case RUN_GUN_WHY.TooWarm: return t(HUB_LOC.runGunsWarm);
    case RUN_GUN_WHY.OutOfSeason: return t(HUB_LOC.runGunsSeason);
    case RUN_GUN_WHY.Waiting: return t(HUB_LOC.runGunsWaiting);
    case RUN_GUN_WHY.Held: return t(HUB_LOC.runGunsHeld);
    case RUN_GUN_WHY.NoPump: return <LocText key="gn" entry={HUB_FMT.runGunsNoPump} args={{ N: numArg(live.gunPlace, Unit.Integer) }} />;
    case RUN_GUN_WHY.NoPumpHouse: return t(HUB_LOC.runGunsNoHouse);
    case RUN_GUN_WHY.PumpHouseOff: return t(HUB_LOC.runGunsHouseOff);
    default: return null;
  }
}

/** Why a groomed trail is not groomed, or not all of it. null = it is, or nothing limits it. */
export function groomLineOf(live: RunLive, t: Translate): string | JSX.Element | null {
  switch (live.groomWhy) {
    case RUN_GROOM_WHY.NoShed: return t(HUB_LOC.runGroomNoShed);
    case RUN_GROOM_WHY.ShedOff: return t(HUB_LOC.runGroomShedOff);
    case RUN_GROOM_WHY.NoGroomer: return t(HUB_LOC.runGroomNoGroomer);
    case RUN_GROOM_WHY.Partly: return <LocText key="gr" entry={HUB_FMT.runGroomPart} args={{ PCT: numArg(live.groomPct, Unit.Percentage) }} />;
    default: return null;
  }
}

/** A trail's state and problem lines (the row's tooltip and the picked trail's detail read the same lines). */
interface TrailState {
  open: string | JSX.Element | null;
  lines: Array<string | JSX.Element | false | null>;
  depth: JSX.Element | null;
}

function trailState(row: RunRow, live: RunLive | undefined, gating: boolean, t: Translate, units: DisplayUnits, twelve: boolean, night: number, closedSeason = false): TrailState {
  const imperial = units.depthImperial;   // snow depth in cm or inches (Options > Weather)
  let openLine: string | JSX.Element | null = null;
  // A trail a hazard keeps shut never reads "Open": its snow line says "Snow", and the hazard line below says why.
  // So does a trail the player closed (RunRow.closed), with the Closed line below
  const shut = (!!live && live.hazard !== RUN_HAZARD.None) || !!row.closed;
  if (!row.bound) openLine = t(HUB_LOC.runOpenNone);
  else if (!gating) openLine = t(HUB_LOC.runOpenGating);
  else if (live && live.snowEstimated) {
    // Nothing was read: the state alone, no share
    openLine = live.openState === 2 ? (shut ? null : t(HUB_LOC.runOpenEstOpen))
      : live.openState === 1 ? t(HUB_LOC.runOpenEstPartly)
        : live.openState === 0 ? t(HUB_LOC.runOpenEstClosed) : null;
  } else if (live && live.snowPct >= 0) {
    // The share is counted at the run's bar: the open bar while closed, the keep bar once open (RunSnowRules.MeasuredShare), each
    // the trail's own (snowBarsCm: 50 / 16 cm for a trail, 91 / 30 cm for a 1.0.x run area). A patchy run can be
    // either (opening or closing), so its line names no depth. An open trail reads "Open · 100 %".
    const PCT = numArg(live.snowPct, Unit.Percentage);
    const bars = snowBarsCm(row);
    const depthArg = (cm: number) => imperial
      ? <LocText entry={HUB_FMT.snowDepthIn} args={{ DEPTH: numArg(depthValue(cm, true), Unit.Integer) }} />
      : <LocText entry={HUB_FMT.snowDepth} args={{ DEPTH: numArg(cm, Unit.Integer) }} />;
    openLine = live.openState === 0 && closedSeason ? t(HUB_LOC.runOpenSeason)
      : live.openState === 2
      ? (shut ? <LocText key="o" entry={HUB_FMT.runOpenSnow} args={{ PCT, KEEP: depthArg(bars.keep) }} />
        : <LocText key="o" entry={HUB_FMT.runOpenOpen} args={{ PCT }} />)
      : live.openState === 1 ? <LocText key="o" entry={HUB_FMT.runOpenPartly} args={{ PCT }} />
        : live.openState === 0
          // While the top-to-bottom rule keeps it shut, "It opens at 60 %" would be false: the gap line below says why
          ? (live.snowGap
            ? <LocText key="o" entry={HUB_FMT.runOpenClosedGap} args={{ PCT, OPEN: depthArg(bars.open) }} />
            // the snow already reaches the opening share: the morning check holds it, so "It opens at 60%" would contradict the numbers
            : closedWaitsForCheck(live)
              ? <LocText key="o" entry={HUB_FMT.runOpenClosedCheck} args={{ PCT, OPEN: depthArg(bars.open) }} />
              : <LocText key="o" entry={HUB_FMT.runOpenClosed} args={{ PCT, OPEN: depthArg(bars.open) }} />)
          : null;
  }
  // Where the snow is too thin for the run to open (the top-to-bottom rule), measured runs only
  const gapLine = !row.bound || !gating || !live ? null
    : live.snowGap === RUN_SNOW_GAP.Bottom ? t(HUB_LOC.runGapBottom)
      : live.snowGap === RUN_SNOW_GAP.Partway ? t(HUB_LOC.runGapPartway) : null;
  // A trail's stretches too thin to ski while some of it has snow, and its icy meters (TrailSnowModel segments)
  const thinLine = !live || !(live.thinM > 0) ? null
    : live.thinCount === 1 ? <LocText key="th" entry={HUB_FMT.runThinOne} args={{ M: numArg(live.thinM, Unit.Length) }} />
      : <LocText key="th" entry={HUB_FMT.runThin} args={{ M: numArg(live.thinM, Unit.Length), N: numArg(live.thinCount, Unit.Integer) }} />;
  const icyLine = live && live.icyM > 0 ? <LocText key="ic" entry={HUB_FMT.runIcy} args={{ M: numArg(live.icyM, Unit.Length) }} /> : null;
  // The measured mean depth (the detail's Snow depth row) and, on a gun run, what its snow guns do now
  const depth = row.bound && gating && live && live.snowDepthCm >= 0
    ? (imperial
      ? <LocText key="d" entry={HUB_FMT.snowDepthIn} args={{ DEPTH: numArg(depthValue(live.snowDepthCm, true), Unit.Integer) }} />
      : <LocText key="d" entry={HUB_FMT.snowDepth} args={{ DEPTH: numArg(live.snowDepthCm, Unit.Integer) }} />)
    : null;
  const gunLine = live ? gunLineOf(live, t) : null;
  // Why a trail takes no skiers for a hazard now, and its own danger word while it is Moderate or worse
  const hz = trailHazardShown(live, night);
  const until = live ? clockText(live.hazardUntilMin, twelve) : null;
  // At night the trail reads the night first (the status line's words); its snow line follows only when the snow would still keep it
  // shut in the morning (hubRules.nightSnowLineShown). A control still named then lasts past the next opening, so the night line goes
  const nightLine = hz === RUN_HAZARD.Control ? null : night === TRAIL_SEASON_DONE ? t(HUB_LOC.runOpenSeason) : night < 0 ? t(HUB_LOC.runOpenNoDaylight)
    : night ? <LocText key="nt" entry={HUB_FMT.statusLineNight} args={{ TIME: clockText(night, twelve) ?? "–" }} /> : null;
  const snowAtNight = night && night !== TRAIL_SEASON_DONE && openLine && nightSnowLineShown(live) ? openLine : null;
  return {
    open: night ? nightLine : openLine,
    depth,
    lines: [
      snowAtNight,
      hz === RUN_HAZARD.Control && (until ? <LocText key="hc" entry={HUB_FMT.runHazardControl} args={{ TIME: until }} /> : t(HUB_LOC.runHazardControlNoTime)),
      hz === RUN_HAZARD.Danger && t(HUB_LOC.runHazardDanger),
      hz === RUN_HAZARD.Danger && <LocText key="hl" entry={HUB_FMT.runHazardLever} args={{ DIST: numArg(PATROL_RADIUS_M, Unit.Length) }} />,
      hz === RUN_HAZARD.Debris && (until ? <LocText key="hd" entry={HUB_FMT.runHazardDebrisTime} args={{ TIME: until }} /> : t(HUB_LOC.runHazardDebris)),
      !!live && live.hazardLevel >= 1 && live.hazardLevel < DANGER_WORDS.length
        && <LocText key="hv" entry={HUB_FMT.runHazardLevel} args={{ LEVEL: t(HUB_LOC[DANGER_WORDS[live.hazardLevel]]) }} />,
      row.climbM > 0 && <LocText key="cl" entry={HUB_FMT.runClimb} args={{ M: meterArg(row.climbM, Unit.Height, units.lengthImperial) }} />,
      gapLine,
      thinLine,
      icyLine,
      gunLine,
      live ? groomLineOf(live, t) : null,
      // A served run whose end reaches no lift (directly, by a run-out or through other runs) sends its skiers home there
      row.served && !!live && live.runEnd === RUN_END.Nowhere && t(HUB_LOC.runEndNowhere),
      // The lever line alone. A natural trail counts less (SkiResortScore.TypeFactorOf: natural green 0.5, blue 0.75); groomed
      // it counts 1. A bowl cannot be groomed, a cat track always rates green (its own rule): neither gets the line.
      leverShown(row) && t(HUB_LOC.runTypeNote),
    ],
  };
}

/** The "groom it" lever line: a counted natural trail (or 1.0.x natural run area) whose type keeps it under its full value. */
export function leverShown(row: RunRow): boolean {
  return row.member && row.typeFactor < 1 && row.kind === RUN_KIND.Natural && row.trailKind !== TRAIL_KIND.Bowl;
}

/** A run's shown name: "12 Falcon Plunge" (the list row's label; the kind's name when it has none). */
export function runTitle(row: RunRow, t: Translate): string {
  const typeName = isRunKind(row.kind) ? t(runFeaturesEntry(row.kind, row.gunSpacingM, row.lightSpacingM)) : "";
  return trailLabel(row.number, row.name || typeName);
}

/** The row's tooltip is the name, the state and the problems. The stats live in the picked trail's detail
 *  (TrailStats). */
function runTip(p: RunLineProps, name: string, units: DisplayUnits, twelve: boolean): JSX.Element {
  const s = trailState(p.row, p.live, p.gating, p.t, units, twelve, p.night, p.closedSeason);
  return (
    <TipLines
      lines={[
        name, s.open, !!p.row.closed && p.t(HUB_LOC.trailClosed), ...s.lines,
        p.joinTop !== null && <LocText key="jt" entry={HUB_FMT.trailJoinEndTop} args={{ NAME: p.joinTop }} />,
        p.joinBottom !== null && <LocText key="jb" entry={HUB_FMT.trailJoinEndBottom} args={{ NAME: p.joinBottom }} />,
      ]}
    />
  );
}

/** The picked trail's stats at the top of its detail (RunPropControls): type and band, the open / snow state
 *  and its problems (icy, thin, hazards, guns), snow depth, the lift that serves it, the pitches, area, upkeep. */
export function TrailStats({ row, live, liftName, gating, night, closedSeason = false }: { row: RunRow; live: RunLive | undefined; liftName: string | undefined; gating: boolean; night: number; closedSeason?: boolean }): JSX.Element {
  const t = useT();
  const units = useUnits();
  const twelve = useTwelveHour();
  const s = trailState(row, live, gating, t, units, twelve, night, closedSeason);
  const typeName = isRunKind(row.kind) ? t(runFeaturesEntry(row.kind, row.gunSpacingM, row.lightSpacingM)) : "";
  const rated = row.band >= 0;
  const notes = [s.open, ...s.lines].filter((l): l is string | JSX.Element => !!l);
  return (
    <>
      <LoadLine trail={row.entity} t={t} />{/* first: it may ask for a decision */}
      <InfoLine label={typeName} value={t(bandEntry(row.band, gradeScheme$.value, row.gradePct))} />
      {notes.length > 0 && (
        <div className={styles.noteArea}>
          {notes.map((l, i) => <div key={i} className={styles.note1}>{l}</div>)}
        </div>
      )}
      {s.depth && <InfoLine label={t(HUB_LOC.mountainRunSnowDepth)} value={s.depth} />}
      {row.served && liftName && <InfoLine label={t(HUB_LOC.colLift)} value={<div className={styles.infoValueName}>{liftName}</div>} tip={liftName} />}
      {(row.served && !liftName) || (!row.served && row.member) ? (
        <div className={styles.noteArea}>
          <div className={styles.note1}>
            {row.served ? t(HUB_LOC.runServedAnon)
              : <LocText entry={HUB_FMT.runNotServed} args={{ PCT: numArg(Math.round(row.servedFactor * 100), Unit.Percentage) }} />}
          </div>
        </div>
      ) : null}
      {/* A cat track's green is the tool's (graded under 25 %), not the rater's: no pitch rows (GradeBatch GR-20). Degrees; the data stays percent. */}
      {rated && row.kind !== RUN_KIND.CatTrack && row.gradePct >= 0 && <InfoLine label={t(HUB_LOC.cruxPitch)} value={slopeArg(row.gradePct, units)} />}
      {rated && row.easier && <div className={styles.noteArea}><div className={styles.note1}>{t(HUB_LOC.runEasier)}</div></div>}
      {rated && row.kind !== RUN_KIND.CatTrack && row.steepestPct > row.gradePct && <InfoLine label={t(HUB_LOC.steepestPatch)} value={slopeArg(row.steepestPct, units)} />}
      <InfoLine label={t(HUB_LOC.colArea)} value={areaArg(hectares(row.areaM2), units.lengthImperial)} />
      {row.kind !== RUN_KIND.Natural && row.bound && (
        <InfoLine label={t(HUB_LOC.runCost)} value={live && live.costMonth >= 0 ? <Num value={live.costMonth} unit={Unit.MoneyPerMonth} /> : "–"} />
      )}
    </>
  );
}

/** When a lit trail closes, in the game's time format. */
export function LitTrailTip(): JSX.Element {
  return <LocText entry={HUB_FMT.runPropsLightsEvening} args={{ TIME: clockText(NIGHT_CLOSE_MIN, useTwelveHour()) ?? "–" }} />;
}

/* A trail feature's tooltip: what it does and what Off saves (the build dock shows it too, catTrack false). A cat track's own lines. */
export function featureTip(t: Translate, what: "guns" | "lights", catTrack: boolean): Array<string | JSX.Element> {
  const lines = what === "guns"
    ? catTrack ? [t(HUB_LOC.runPropsGunsCatTrack), t(HUB_LOC.runPropsGunsOffCatTrack)] : [t(HUB_LOC.runPropsGunsOff)]
    : catTrack ? [t(HUB_LOC.runPropsLightsCatTrack), t(HUB_LOC.runPropsLightsOff)] : [t(HUB_LOC.runPropsLightsOff)];
  const text = [...lines, t(HUB_LOC.trailPropsSpacing)].join(" ");
  return what === "lights" && !catTrack ? [<LitTrailTip key="lit" />, text] : [text];
}

/** One toggle of a trail row: `on` null = it does not apply here (the disabled look; the tooltip says why). `idle`: on, but it does
 *  nothing in this season (the on-but-idle look; the tooltip's last line says why). */
interface RowToggle { key: "groomed" | "guns" | "lights"; on: boolean | null; idle: boolean; lines: Array<string | JSX.Element>; onSet: (on: boolean) => void }

/** The three toggles of a row (pure on the row: hubRules-free so it reads RunRow directly). A trail: Groomed on a groomed or
 *  natural trail, Snowmaking and Night lights on a groomed trail or a cat track. A 1.0.x run area: Groomed (not a cat track); its snow gun and
 *  light spacings are the detail's sliders, so those two show their state and do not click here. */
export function rowToggles(row: RunRow, t: Translate, offSeason = false, gunWhy: number = RUN_GUN_WHY.None): RowToggle[] {
  const kind = row.trailKind;
  const name = { groomed: t(HUB_LOC.runPropsGroomed), guns: t(HUB_LOC.runPropsGuns), lights: t(HUB_LOC.runPropsLights) };
  if (kind === TRAIL_KIND.Area) {
    const cat = row.kind === RUN_KIND.CatTrack;
    return [
      { key: "groomed", on: cat ? null : row.kind !== RUN_KIND.Natural, idle: false, lines: [name.groomed, t(HUB_LOC.runPropsGroomedTip)], onSet: (on) => hubTriggers.setRunGroomed(row.entity, on) },
      { key: "guns", on: null, idle: false, lines: [name.guns, t(row.gunSpacingM > 0 ? HUB_LOC.runPropsOn : HUB_LOC.runPropsOff)], onSet: () => {} },
      { key: "lights", on: null, idle: false, lines: [name.lights, t(row.lightSpacingM > 0 ? HUB_LOC.runPropsOn : HUB_LOC.runPropsOff)], onSet: () => {} },
    ];
  }
  const bowl = kind === TRAIL_KIND.Bowl;
  const catTrack = kind === TRAIL_KIND.CatTrack;
  const groomable = kind === TRAIL_KIND.Groomed || kind === TRAIL_KIND.Natural;
  const carries = kind === TRAIL_KIND.Groomed || catTrack;
  const needs = bowl ? t(HUB_LOC.trailBowlNote) : t(HUB_LOC.trailPropsNeedsGroomed);
  // An on toggle that does nothing now (August) is on-but-idle, its why last. Groomed and lights rest off-season; the
  // guns also by their own gate (RunLive.gunWhy OutOfSeason, the shoulder months too).
  const groomedOn = groomable ? kind === TRAIL_KIND.Groomed : null;
  const gunsOn = carries ? row.gunSpacingM > 0 : null;
  const lightsOn = carries ? row.lightSpacingM > 0 : null;
  const groomedIdle = !!groomedOn && offSeason;
  const gunsIdle = !!gunsOn && (offSeason || gunWhy === RUN_GUN_WHY.OutOfSeason);
  const lightsIdle = !!lightsOn && offSeason;
  return [
    { key: "groomed", on: groomedOn, idle: groomedIdle,
      lines: [name.groomed, groomable ? t(HUB_LOC.runPropsGroomedTip) : bowl ? t(HUB_LOC.trailBowlNote) : t(HUB_LOC.trailRowGroomedCatTrack),
        ...(groomedIdle ? [t(HUB_LOC.runGroomedSeason)] : [])],
      onSet: (on) => hubTriggers.setRunGroomed(row.entity, on) },
    { key: "guns", on: gunsOn, idle: gunsIdle, lines: [name.guns, ...(carries ? featureTip(t, "guns", catTrack) : [needs]), ...(gunsIdle ? [t(HUB_LOC.runGunsSeason)] : [])],
      onSet: (on) => hubTriggers.setTrailGuns(row.entity, on) },
    { key: "lights", on: lightsOn, idle: lightsIdle, lines: [name.lights, ...(carries ? featureTip(t, "lights", catTrack) : [needs]), ...(lightsIdle ? [t(HUB_LOC.runLightsSeason)] : [])],
      onSet: (on) => hubTriggers.setTrailLights(row.entity, on) },
  ];
}

/** The row's toggle cell: three small glyph buttons with the vanilla toggle look (the dock's glyph button: lit = the highlight gradient),
 *  each a cs2/ui Button in its own Tip. A toggle that does not apply is disabled and dim. */
function TrailToggles({ row, t, offSeason, gunWhy }: { row: RunRow; t: Translate; offSeason: boolean; gunWhy: number }): JSX.Element {
  return (
    <div className={styles.rowToggles} data-toggles="1">
      {rowToggles(row, t, offSeason, gunWhy).map((g) => (
        <Tip key={g.key} tip={<TipLines lines={g.lines} />}>
          {g.on === null ? (
            // Not a button: a disabled button takes no hover, so its tooltip (why it does not apply) would never show
            <div className={cx(styles.rowToggle, styles.rowToggleOff)}>
              <Glyph src={TRAIL_TOGGLE_GLYPH[g.key]} className={styles.rowToggleGlyph} />
            </div>
          ) : (
            <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.rowToggle, g.on && (g.idle ? styles.rowToggleIdle : styles.rowToggleOn)) }}
              selected={g.on} selectSound={CLICK_SOUND.toggle} onSelect={() => g.onSet(!g.on)}>
              <Glyph src={TRAIL_TOGGLE_GLYPH[g.key]} className={styles.rowToggleGlyph} />
            </Button>
          )}
        </Tip>
      ))}
    </div>
  );
}

/** The run's state as a mark only where it says something. Open = no mark (eleven identical white dots carry no
*  information; open is the normal state, the row reads at full strength). Partly open (patchy) = half-filled in the caution color (icon
*  scheme: the patchy icon of hub text, shape and color). Closed = a ring (the row dims too). Not linked = an empty slot of the same width.
*  The word is tooltip line 3. */
function RunDot({ state, hazard }: { state: number; hazard: number }): JSX.Element {
  // A trail the hazards keep shut (control, danger, debris) is a caution ring: closed, and not for want of snow
  if (hazard !== RUN_HAZARD.None) return <div className={cx(styles.liftDot, styles.liftDotRing, styles.liftRingWarn)} />;
  if (state === OPEN_STATE.Partly) return <HalfDot />;
  const cls = state === OPEN_STATE.Closed ? cx(styles.liftDotRing, styles.liftRingDim) : styles.liftDotNone;
  return <div className={cx(styles.liftDot, cls)} />;
}

/** The key to the rows' toggle columns (no unlabeled icon columns), in their order: each glyph with the dock's word. */
export function ToggleLegend({ t }: { t: Translate }): JSX.Element {
  const items: ReadonlyArray<["groomed" | "guns" | "lights", LocEntry]> =
    [["groomed", HUB_LOC.runPropsGroomed], ["guns", HUB_LOC.runPropsGuns], ["lights", HUB_LOC.runPropsLights]];
  return (
    <div className={styles.toggleLegend}>
      {items.map(([k, word]) => (
        <div key={k} className={styles.toggleLegendItem}>
          <Glyph src={TRAIL_TOGGLE_GLYPH[k]} className={styles.toggleLegendGlyph} />
          <div className={styles.toggleLegendWord}>{t(word)}</div>
        </div>
      ))}
    </div>
  );
}

function RunLineImpl(p: RunLineProps): JSX.Element {
  const { row, live, t, samples, focused, renaming, offSeason, onPick, onPen, onRename, onRenameClose } = p;
  const typeName = isRunKind(row.kind) ? t(runFeaturesEntry(row.kind, row.gunSpacingM, row.lightSpacingM)) : "";
  const name = trailLabel(row.number, row.name || typeName);   // "12 Falcon Plunge" (number 0 = the name alone)
  const units = useUnits();   // the tooltip's area, slopes and snow depth (Options > Lengths and elevation, Slope, Weather)
  // A trail the player closed, or one closed for the night, reads Closed (the ring, the row dimmed) whatever its snow says
  const state = trailStateShown(live ? live.openState : OPEN_STATE.None, !!row.closed, p.night);
  const hazard = trailHazardShown(live, p.night);
  const twelve = useTwelveHour();
  const inner = (
    <>
      <RunDot state={state} hazard={hazard} />
      <BandMarker band={row.band} gradePct={row.gradePct} catTrack={isCatTrackRow(row)} />
      <div className={styles.rowName}>
        {renaming ? (
          <RenameField key="rename" initial={row.name} onCommit={(text) => onRename(row, text)} onClose={onRenameClose} />
        ) : name}
      </div>
      {/* A loose end (its tooltip names the trail it stops short of): the caution Warning glyph, drawn only on such rows. The name column
          gives up its width, the number columns stay where they are. */}
      {(p.joinTop !== null || p.joinBottom !== null) && <Glyph src="Media/Glyphs/Warning.svg" className={cx(styles.rowLooseMark, styles.glyphWarnTone)} />}
      <div className={styles.liftMarkSlot}>{row.served ? "↑" : ""}</div>
      <NumCell samples={samples} kind="length" fallbackClass={styles.numLength} className={cx(row.approx && styles.numApprox)}>
        <ColumnLength m={row.lengthM} />
      </NumCell>
      <NumCell samples={samples} kind="height" fallbackClass={styles.numDrop} className={cx(row.approx && styles.numApprox)}>
        <Num value={row.dropM} unit={Unit.Height} />
      </NumCell>
    </>
  );
  return (
    <div
      className={cx(styles.runRow, focused && styles.runRowFocused, !row.bound && styles.listRowUnbound,
        (state === OPEN_STATE.Closed || hazard !== RUN_HAZARD.None) && !renaming && styles.runRowClosed, state === OPEN_STATE.Partly && styles.runRowPatchy)}
      onMouseEnter={() => sendHoverRun(row.entity)}
    >
      <RowShell renaming={renaming} flyClass={styles.runFly} tip={renaming ? null : runTip(p, name, units, twelve)} onPick={() => onPick(row)}
        penLines={[t(HUB_LOC.rename), t(HUB_LOC.renameTip)]} onPen={() => onPen(row)} extra={<TrailToggles row={row} t={t} offSeason={offSeason} gunWhy={live ? live.gunWhy : RUN_GUN_WHY.None} />}>
        {inner}
      </RowShell>
    </div>
  );
}

/** Re-render a row only when a prop or a field of its RunRow / RunLive changed (hubRules.sameFields). */
export const RunLine = memo(RunLineImpl, (a, b) => sameFields(a, b, ["row", "live"]));

/** The list header: the name column's free cell (the piste-map toggle has its own row above), then the Lift /
*  Length / Drop column labels and the pen column's spacer. It aligns with RunLine's cells (same padding, same NumCell blinds). */
export function RunHeader({ t, samples }: { t: Translate; samples: NumberSamples }): JSX.Element {
  return (
    <div className={styles.listHeader}>
      <div className={styles.listHeaderName} />
      <Tip tip={t(HUB_LOC.colLiftTip)}>
        <div className={styles.liftMarkSlot}>{t(HUB_LOC.colLift)}</div>
      </Tip>
      <Tip tip={t(HUB_LOC.colLengthTip)}>
        <div className={styles.headerCell}>
          <NumCell samples={samples} kind="length" fallbackClass={styles.numLength}>
            <span className={styles.colLabel}>{t(HUB_LOC.colLength)}</span>
          </NumCell>
        </div>
      </Tip>
      <Tip tip={t(HUB_LOC.colDropTip)}>
        <div className={styles.headerCell}>
          <NumCell samples={samples} kind="height" fallbackClass={styles.numDrop}>
            <span className={styles.colLabel}>{t(HUB_LOC.colDrop)}</span>
          </NumCell>
        </div>
      </Tip>
      <div className={styles.rowTogglesSpacer} />
      <div className={styles.penSpacer} />
    </div>
  );
}
