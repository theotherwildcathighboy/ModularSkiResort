/*
 * src/hub/ToolCard.tsx - what the panel shows while a tool runs: a small card over the build half, so the mountain is free.
 * A trail: its difficulty sign, which turns over when the rating changes, the price, the length, the drop and the slope from the side in the
 * rating colors. Cat track and lift line: rows. The planner: its own rows. Every other tool has its facts in the dock.
 * Everything stands from the start with a dash, so the card keeps its height while the player draws.
 * Panel file (gate R11): subscribes toolFacts$, drawRun$, runs$, gradeScheme$, hubMotion$.
 * Engine notes: EngineNotes/HubPanel.tsx.md
 */
import { useEffect, useMemo, useRef, useState } from "react";
import type { ReactNode } from "react";
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import { drawRun$, gradeScheme$, hubMotion$, runs$, sameEntity, toolFacts$ } from "../bindings";
import type { RunRow, ToolFacts } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry } from "../l10n";
import { GLYPH_WARNING } from "./hubRules";
import type { DockTool } from "./hubRules";
import { DRAW_LABEL, HUB_FMT, HUB_LOC, bandEntry } from "./hubText";
import { BandMarker, Glyph, InfoLine, LocText, Num, cx, numArg, slopeArg, useUnits } from "./parts";
import { QuickRunsRows } from "./QuickRunsControls";
import { SIDE_BLACK, SIDE_H, SIDE_LINE, SIDE_W, sideParts } from "./sideRules";
import { mapColorKey } from "./trailMapRules";
import styles from "./hub.module.scss";

/** A key without a text here shows no line: the cursor's own readout names every refusal. */
const WHY: Readonly<Record<string, LocEntry>> = {
  REFUSE_SHORT: HUB_LOC.dockCreateShort, REFUSE_LONG: HUB_LOC.whyLong, REFUSE_SHAPE: HUB_LOC.whyShape, REFUSE_MONEY: HUB_LOC.mergeCardNoMoney,
  REFUSE_HIGHWAY: HUB_LOC.dockCreateHighway, REFUSE_LAND: HUB_LOC.dockCreateLand, NO_SIGN: HUB_LOC.whyNoSign,
  PLAN_LOW: HUB_LOC.whyLow, PLAN_STEEP: HUB_LOC.whySteep, PLAN_HIGH: HUB_LOC.whyHigh, PLAN_BAND: HUB_LOC.whyTBar,
  TBAR_GRADE: HUB_LOC.whySteep, TBAR_BAND: HUB_LOC.whyTBar, TBAR_DOWN: HUB_LOC.whyTBar, TBAR_TILT: HUB_LOC.whyTBar, TBAR_ROAD: HUB_LOC.whyTBar,
  TBAR_WATER: HUB_LOC.whyTBar, TBAR_TOP: HUB_LOC.whyTBar, TBAR_BASE: HUB_LOC.whyTBar,
  PLAN_TRAIN: HUB_LOC.whyTower, PLAN_SADDLE: HUB_LOC.whyTower, PLAN_PITCH: HUB_LOC.whyTower, PLAN_CLEARANCE: HUB_LOC.whyTower,
};

const num = (value: number, unit: Unit): JSX.Element => (value >= 0 ? <Num value={value} unit={unit} /> : <>{"–"}</>);

/** What is wrong, one line; nothing when all is well. */
function Why({ why }: { why: string }): JSX.Element | null {
  const t = useT();
  const text = WHY[why];
  return text ? (
    <div className={styles.toolWhy}>
      <Glyph src={GLYPH_WARNING} className={cx(styles.problemIcon, styles.glyphWarnTone)} />
      <div className={styles.toolWhyText}>{t(text)}</div>
    </div>
  ) : null;
}

/** Half of a turn (ms): the old sign goes, then the new one comes (hub.module.scss .signOut, .signIn). */
const TURN_MS = 120;

/** The trail's difficulty as the sign on the hill. Another rating turns it over; with the motion off it changes at once. */
function DifficultySign({ band, gradePct }: { band: number; gradePct: number }): JSX.Element {
  const scheme = useValue(gradeScheme$);
  const motion = useValue(hubMotion$);
  const key = `${band}|${mapColorKey(band, scheme, gradePct)}`;
  const latest = useRef({ key, band, gradePct });
  latest.current = { key, band, gradePct };
  const [shown, setShown] = useState(latest.current);
  const [turned, setTurned] = useState(false);
  const turning = motion && shown.key !== key;
  useEffect(() => {
    if (shown.key === key) return;
    const swap = (): void => { setShown(latest.current); setTurned(motion); };
    if (!motion) { swap(); return; }
    const timer = setTimeout(swap, TURN_MS);
    return () => clearTimeout(timer);
  }, [key, shown.key, motion]);
  const now = motion ? shown : latest.current;
  return (
    <div className={cx(styles.toolSign, turning ? styles.signOut : turned && styles.signIn)}>
      <BandMarker band={now.band} gradePct={now.gradePct} />
    </div>
  );
}

function CardFact({ label, children }: { label: ReactNode; children: ReactNode }): JSX.Element {
  return (
    <div className={styles.toolFact}>
      <div className={styles.toolFactValue}>{children}</div>
      <div className={styles.toolFactLabel}>{label}</div>
    </div>
  );
}

/** The slope from the side. An empty box before the first stroke, so the card has its height from the start. */
function SideView({ f }: { f: ToolFacts }): JSX.Element {
  const scheme = useValue(gradeScheme$);
  const parts = useMemo(() => sideParts(f.ground, f.grades, f.bands, f.lengthM, scheme), [f.ground, f.grades, f.bands, f.lengthM, scheme]);
  return (
    <div className={styles.toolSide}>
      {parts.length > 0 && (
        <svg className={styles.toolSideSvg} viewBox={`0 0 ${SIDE_W} ${SIDE_H}`} preserveAspectRatio="none">
          {parts.map((p, i) => <polygon key={`f${i}`} points={p.fill} fill={p.color === "black" ? SIDE_BLACK : SIDE_LINE[p.color]} fillOpacity={p.color === "black" ? 0.9 : 0.35} />)}
          {parts.map((p, i) => <polyline key={`l${i}`} points={p.line} fill="none" stroke={SIDE_LINE[p.color]} strokeWidth={2.5} />)}
        </svg>
      )}
    </div>
  );
}

/** The price is for every drawn trail together: with more than one it says of how many. */
function CostLabel({ pieces, tracks }: { pieces: number; tracks?: boolean }): JSX.Element {
  const t = useT();
  const N = numArg(pieces, Unit.Integer);
  if (pieces <= 1) return <>{t(DRAW_LABEL.cost)}</>;
  return tracks ? <LocText entry={HUB_FMT.toolCostTracks} args={{ N }} /> : <LocText entry={HUB_FMT.toolCostTrails} args={{ N }} />;
}

/** A trail the player clicked, until a new line is drawn: its name, rating, length and drop from the trail list. */
function PickedCard({ row }: { row: RunRow }): JSX.Element {
  const t = useT();
  const scheme = useValue(gradeScheme$);
  return (
    <div className={styles.toolCard}>
      <div className={styles.toolHead}>
        <DifficultySign band={row.band} gradePct={row.gradePct} />
        <div className={styles.lookText}>
          <div className={styles.toolTitle}>{row.name}</div>
          <div className={styles.lookDetail}>{row.band >= 0 ? t(bandEntry(row.band, scheme, row.gradePct)) : "–"}</div>
        </div>
      </div>
      <div className={styles.toolFactRow}>
        <CardFact label={t(HUB_LOC.colLength)}>{num(row.lengthM, Unit.Length)}</CardFact>
        <CardFact label={t(HUB_LOC.colDrop)}>{num(row.dropM, Unit.Height)}</CardFact>
      </div>
    </div>
  );
}

function TrailCard(): JSX.Element {
  const t = useT();
  const f = useValue(toolFacts$);
  const draw = useValue(drawRun$);
  const runs = useValue(runs$);
  const scheme = useValue(gradeScheme$);
  const units = useUnits();
  const rated = f.band >= 0;
  const picked = f.lengthM < 0 && draw.pickedName !== "" ? runs.find((row) => sameEntity(row.entity, draw.picked)) : undefined;
  if (picked) return <PickedCard row={picked} />;
  return (
    <div className={styles.toolCard}>
      <div className={styles.toolHead}>
        <DifficultySign band={f.band} gradePct={f.gradePct} />
        <div className={styles.lookText}>
          <div className={styles.toolTitle}>{t(rated ? bandEntry(f.band, scheme, f.gradePct) : HUB_LOC.dockTrail)}</div>
          <div className={styles.lookDetail}>
            {!rated ? "–" : f.about ? <LocText entry={HUB_FMT.toolSteepestAbout} args={{ SLOPE: slopeArg(f.gradePct, units) }} />
              : <LocText entry={HUB_FMT.toolSteepest} args={{ SLOPE: slopeArg(f.gradePct, units) }} />}
          </div>
        </div>
      </div>
      <div className={styles.toolFactRow}>
        <CardFact label={<CostLabel pieces={f.pieces} />}>{num(f.cost, Unit.Money)}</CardFact>
        <CardFact label={t(HUB_LOC.colLength)}>{num(f.lengthM, Unit.Length)}</CardFact>
        <CardFact label={t(HUB_LOC.colDrop)}>{num(f.heightM, Unit.Height)}</CardFact>
      </div>
      <SideView f={f} />
      <Why why={f.why} />
    </div>
  );
}

function DrawnFacts({ lift }: { lift: boolean }): JSX.Element {
  const t = useT();
  const f = useValue(toolFacts$);
  return (
    <div className={styles.toolCard}>
      {lift ? <InfoLine label={t(DRAW_LABEL.cost)} value={f.cost >= 0 ? <LocText entry={HUB_FMT.toolAbout} args={{ COST: numArg(f.cost, Unit.Money) }} /> : "–"} total />
        : <InfoLine label={<CostLabel pieces={f.pieces} tracks />} value={num(f.cost, Unit.Money)} total />}
      <InfoLine label={t(HUB_LOC.colLength)} value={num(f.lengthM, Unit.Length)} />
      <InfoLine label={t(lift ? HUB_LOC.liftRise : HUB_LOC.colDrop)} value={num(f.heightM, Unit.Height)} />
      {lift && <InfoLine label={t(HUB_LOC.liftCapacity)} value={f.perHour >= 0 ? <LocText entry={HUB_FMT.capacityValue} args={{ CAP: numArg(f.perHour, Unit.Integer) }} /> : "–"} />}
      {lift && <InfoLine label={t(HUB_LOC.liftTowers)} value={num(f.towers, Unit.Integer)} />}
      <Why why={f.why} />
    </div>
  );
}

export function ToolCard({ tool }: { tool: DockTool }): JSX.Element | null {
  if (tool === "planner") return <div className={cx(styles.body, styles.bodyScrolls)}><QuickRunsRows /></div>;   // it may scroll at large text
  if (tool === "trail") return <TrailCard />;
  if (tool === "catTrack") return <DrawnFacts lift={false} />;
  return tool === "liftLine" ? <DrawnFacts lift /> : null;
}
