/*
 * src/hub/TrailMap.tsx - the trail map (1.1 T6, contract 70, DECISIONS 691): a second draggable panel beside the hub, the shown area's
 * trails and lifts from above, north up. HubPanel's OkPanel renders it, so it exists only while the hub is open. C# owns `open`
 * (trailMap$, trailMapOpen) and builds the map only while it is open (SkiResortHubUISystem.TrailMap.cs).
 * Drawing (SVG, map units 0..TRAIL_MAP_UNITS): the hillshade (runs of equal digits, flat ground left as paper), bowls and old run areas
 * as tinted outlines, trails as their spines in the rating colors of the grading in use (North American or European, A13) at their
 * width, natural trails dashed (separate polylines: dash arrays are not proven in Gameface), thin and icy stretches over the spine, lifts
 * as dark lines with a dot at each station. Names are HTML buttons over the SVG (greedy placement, trailMapRules.placeLabels): a click
 * flies the camera there (focusRun / focusLift). The legend names the colors and the marks.
 * Esc (DECISIONS 483, 745): HubEscape closes the map first, then the hub, only in the plain game view: no tool active, nothing selected
 * in the world, no pause menu or other game screen, no vanilla game panel (those keep the game's own Esc). Panel file (R11): trailMap$,
 * resorts$, selectedResort$.
 */
import { useMemo } from "react";
import { useValue } from "cs2/api";
import { game, selectedInfo, tool } from "cs2/bindings";
import { Button, Panel } from "cs2/ui";
import { FOCUS_DISABLED, InputActionConsumer } from "cs2/input";
import { Unit } from "cs2/l10n";
import { BAND, GRADE_SCHEME, LIFT_STATUS, OPEN_STATE, TRAIL_MAP_UNITS, gradeScheme$, hubTriggers, isNullEntity, resorts$, selectedResort$, trailMap$ } from "../bindings";
import type { TrailMapLift, TrailMapTrail } from "../bindings";
import { useT } from "../l10n";
import type { Translate } from "../l10n";
import { HUB_FMT, HUB_LOC } from "./hubText";
import { BandMarker, LocText, TipLines, cx, numArg } from "./parts";
import { currentResort, resortEntries } from "./resortData";
import {
  LABEL_LINE_U, MAP_COLOR, dashes, isSpine, labelAnchor, mapColorKey, placeLabels, pointsAttr, shadeFill, shadeRuns, strokeWidthU, subPolyline,
} from "./trailMapRules";
import { EU_CLASS } from "./units";
import styles from "./hub.module.scss";

/** Left of the hub, near the top (the hub sits at the right edge). */
export const TRAIL_MAP_INITIAL_POSITION = { x: 0.5, y: 0.12 };

/** A natural trail's dash and gap, map units. */
const DASH_U = 16, GAP_U = 10;

function Spine({ r, color, sizeM }: { r: TrailMapTrail; color: string; sizeM: number }): JSX.Element {
  const w = strokeWidthU(r.widthM, sizeM, 5);
  const natural = r.trailKind === 2;
  const closed = r.openState === OPEN_STATE.Closed;
  const pieces = natural ? dashes(r.pts, DASH_U, GAP_U) : [r.pts];
  return (
    <g opacity={closed ? 0.45 : 1}>
      {pieces.map((p, i) => (
        <polyline key={`e${i}`} points={pointsAttr(p)} fill="none" stroke={MAP_COLOR.edge} strokeWidth={w + 4} strokeLinecap="round" strokeLinejoin="round" />
      ))}
      {pieces.map((p, i) => (
        <polyline key={`c${i}`} points={pointsAttr(p)} fill="none" stroke={color} strokeWidth={w} strokeLinecap="round" strokeLinejoin="round" />
      ))}
      {marks(r.thin, r.pts).map((p, i) => (
        <polyline key={`t${i}`} points={pointsAttr(p)} fill="none" stroke={MAP_COLOR.thin} strokeWidth={Math.max(3, w * 0.45)} strokeLinecap="butt" />
      ))}
      {marks(r.icy, r.pts).map((p, i) => (
        <polyline key={`i${i}`} points={pointsAttr(p)} fill="none" stroke={MAP_COLOR.icy} strokeWidth={Math.max(3, w * 0.45)} strokeLinecap="butt" />
      ))}
    </g>
  );
}

/** The (from, to) permille pairs of a mark as spine pieces. */
function marks(pairs: readonly number[], pts: readonly number[]): number[][] {
  const out: number[][] = [];
  for (let i = 0; i + 1 < pairs.length; i += 2) {
    const p = subPolyline(pts, pairs[i], pairs[i + 1]);
    if (p.length >= 4) out.push(p);
  }
  return out;
}

function Outline({ r, color }: { r: TrailMapTrail; color: string }): JSX.Element {
  const closed = r.openState === OPEN_STATE.Closed;
  return (
    <polygon points={pointsAttr(r.pts)} fill={color} fillOpacity={closed ? 0.12 : 0.28} stroke={color} strokeWidth={3}
      strokeOpacity={closed ? 0.5 : 1} />
  );
}

function Lift({ l }: { l: TrailMapLift }): JSX.Element {
  const dim = l.status === LIFT_STATUS.Closed || l.status === LIFT_STATUS.Unfinished;
  return (
    <g opacity={dim ? 0.5 : 1}>
      <line x1={l.x0} y1={l.y0} x2={l.x1} y2={l.y1} stroke={MAP_COLOR.edge} strokeWidth={8} strokeLinecap="round" />
      <line x1={l.x0} y1={l.y0} x2={l.x1} y2={l.y1} stroke={MAP_COLOR.lift} strokeWidth={4} strokeLinecap="round" />
      <circle cx={l.x0} cy={l.y0} r={8} fill={MAP_COLOR.lift} stroke={MAP_COLOR.edge} strokeWidth={2} />
      <circle cx={l.x1} cy={l.y1} r={8} fill={MAP_COLOR.lift} stroke={MAP_COLOR.edge} strokeWidth={2} />
    </g>
  );
}

/** The legend: the rating marks of the grading in use, then the map's own marks. */
function Legend({ t, scheme }: { t: Translate; scheme: number }): JSX.Element {
  const eu = scheme === GRADE_SCHEME.European;
  const classes = eu ? [EU_CLASS.Green, EU_CLASS.Blue, EU_CLASS.Red, EU_CLASS.Black, EU_CLASS.Route] : [];
  const bands = eu ? [] : [BAND.Green, BAND.Blue, BAND.Black, BAND.DoubleBlack];
  return (
    <div className={styles.mapLegend}>
      {bands.map((b) => <BandMarker key={`b${b}`} band={b} gradePct={0} />)}
      {classes.map((c) => <BandMarker key={`c${c}`} band={BAND.Green} euClass={c} />)}
      <div className={cx(styles.mapSwatch, styles.mapSwatchLift)} />
      <div className={styles.mapLegendText}>{t(HUB_LOC.mapLegendLift)}</div>
      <div className={cx(styles.mapSwatch, styles.mapSwatchThin)} />
      <div className={styles.mapLegendText}>{t(HUB_LOC.mapLegendThin)}</div>
      <div className={cx(styles.mapSwatch, styles.mapSwatchIcy)} />
      <div className={styles.mapLegendText}>{t(HUB_LOC.mapLegendIcy)}</div>
    </div>
  );
}

export function TrailMapPanel(): JSX.Element | null {
  const t = useT();
  const map = useValue(trailMap$);
  const scheme = useValue(gradeScheme$);
  const resorts = useValue(resorts$);
  const selected = useValue(selectedResort$);

  const shade = useMemo(() => shadeRuns(map.shade, map.grid), [map.shade, map.grid]);
  const labels = useMemo(() => {
    const cands = [
      ...map.trails.map((r) => {
        const [x, y] = labelAnchor(r.pts, r.loop);
        return { x, y, chars: r.name.length, prio: r.pts.length };
      }),
      ...map.lifts.map((l) => ({ x: (l.x0 + l.x1) / 2, y: (l.y0 + l.y1) / 2 - LABEL_LINE_U, chars: l.name.length, prio: 1000 })),
    ];
    return placeLabels(cands);
  }, [map.trails, map.lifts]);

  if (!map.open) return null;

  const e = resortEntries(resorts);
  const cur = currentResort(e, selected);
  const area = cur.row ? (cur.isUnlinked ? t(HUB_LOC.unlinkedEntry) : cur.row.name) : "";
  const cell = TRAIL_MAP_UNITS / Math.max(1, map.grid);
  const empty = map.ready && map.trails.length === 0 && map.lifts.length === 0;
  const nTrails = map.trails.length;

  return (
    <Panel
      draggable
      header={<div className={styles.mapTitle}><LocText entry={HUB_FMT.mapTitle} args={{ NAME: area }} /></div>}
      onClose={() => hubTriggers.trailMapOpen(false)}
      initialPosition={TRAIL_MAP_INITIAL_POSITION}
      className={styles.mapPanel}
      contentClassName={styles.mapContent}
    >
      <div className={styles.mapBox}>
        <svg viewBox={`0 0 ${TRAIL_MAP_UNITS} ${TRAIL_MAP_UNITS}`} className={styles.mapSvg}>
          <rect x={0} y={0} width={TRAIL_MAP_UNITS} height={TRAIL_MAP_UNITS} fill={MAP_COLOR.paper} />
          {shade.map((s, i) => (
            <rect key={`s${i}`} x={s.c0 * cell} y={s.r * cell} width={(s.c1 - s.c0) * cell + 0.5} height={cell + 0.5} fill={shadeFill(s.d)} />
          ))}
          {map.trails.map((r, i) => (!isSpine(r.trailKind, r.loop) && r.pts.length >= 6
            ? <Outline key={`o${i}`} r={r} color={MAP_COLOR[mapColorKey(r.band, scheme, r.gradePct)]} /> : null))}
          {map.trails.map((r, i) => (isSpine(r.trailKind, r.loop) && r.pts.length >= 4
            ? <Spine key={`p${i}`} r={r} color={MAP_COLOR[mapColorKey(r.band, scheme, r.gradePct)]} sizeM={map.sizeM} /> : null))}
          {map.lifts.map((l, i) => <Lift key={`l${i}`} l={l} />)}
        </svg>
        {labels.map((k) => {
          const isLift = k.i >= nTrails;
          const name = isLift ? map.lifts[k.i - nTrails].name : map.trails[k.i].name;
          if (!name) return null;
          const style = { left: `${k.x / 10}%`, top: `${k.y / 10}%` };
          return (
            <div key={`n${k.i}`} className={styles.mapLabelSlot} style={style}>
              <Button focusKey={FOCUS_DISABLED} theme={{ button: cx(styles.mapLabel, isLift && styles.mapLabelLift) }}
                onSelect={() => {
                  if (isLift) {
                    const l = map.lifts[k.i - nTrails];
                    hubTriggers.focusLift(l.entity, l.top);
                  } else if (!isNullEntity(map.trails[k.i].entity)) {
                    hubTriggers.focusRun(map.trails[k.i].entity);
                  }
                }}>
                {name}
              </Button>
            </div>
          );
        })}
        {!map.ready && <div className={styles.mapNote}>{t(HUB_LOC.mapLoading)}</div>}
        {empty && <div className={styles.mapNote}>{t(HUB_LOC.mapEmpty)}</div>}
      </div>
      <Legend t={t} scheme={scheme} />
      {map.more > 0 && <div className={styles.mapMore}><LocText entry={HUB_FMT.mapMore} args={{ N: numArg(map.more, Unit.Integer) }} /></div>}
    </Panel>
  );
}

/** The map toggle's tooltip (the header button and the Runs tab chip). */
export function trailMapTip(t: Translate): JSX.Element {
  return <TipLines lines={[t(HUB_LOC.mapOpen), t(HUB_LOC.mapOpenTip)]} />;
}

/** The map's open state for the toggles (header button, Runs tab chip): a panel-file read of trailMap$. */
export function useTrailMapOpen(): boolean {
  return !!useValue(trailMap$).open;
}

/** game.activeGameScreen$ in the plain game view: GameScreen.main (0). GameScreenUISystem.cs:54 (1.7.0f1) binds "game.activeScreen"; the
 *  pause menu (10), Save (11), New game (12), Load (13), Options (14) and the free camera (1) are other screens. A number, not
 *  game.GameScreen.main: the enum is a declaration, not proven at run time. */
const GAME_SCREEN_MAIN = 0;

/** Esc (DECISIONS 483, 745): the open map first, then the hub, like a vanilla panel. It acts only in the plain game view: the game's
 *  default tool active, nothing selected in the world, the main game screen (no pause menu, Options, Save, Load, free camera) and no
 *  vanilla game panel open (game.activeGamePanel$, GamePanelUISystem.cs:94 (1.7.0f1) "game.activePanel": Economy, City info, Statistics, the
 *  infoview menu, ...). Each of those keeps the game's own Esc (wave-2 slot: with the pause menu open, Esc closed our map and hub behind
 *  it). The handler answers false when it passes the key on. */
export function HubEscape({ onCloseHub }: { onCloseHub: () => void }): JSX.Element {
  const open = !!useValue(trailMap$).open;
  const active = useValue(tool.activeTool$);
  const picked = useValue(selectedInfo.selectedEntity$);
  const screen = useValue(game.activeGameScreen$);
  const panel = useValue(game.activeGamePanel$);
  const toolOn = !!active && active.id !== tool.DEFAULT_TOOL;
  const passOn = toolOn || !isNullEntity(picked) || screen !== GAME_SCREEN_MAIN || panel != null;
  return (
    <InputActionConsumer
      ignoreFocusState
      disabled={passOn}
      actions={{
        Back: () => {
          if (passOn) return false;
          if (open) hubTriggers.trailMapOpen(false);
          else onCloseHub();
          return true;
        },
      }}
    />
  );
}

