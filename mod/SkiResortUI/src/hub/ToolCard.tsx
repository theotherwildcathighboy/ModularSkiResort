/*
 * src/hub/ToolCard.tsx - what the panel shows while a tool runs: a small card over the build half, so the mountain is free.
 * Trail, cat track and lift line: the price, the length, the height and what is wrong. The planner: its own rows. Every other tool has its
 * facts in the dock, so the card is the header and the dock.
 * The rows stand from the start with a dash, so the card keeps its height while the player draws.
 * Panel file (gate R11): subscribes toolFacts$.
 * Engine notes: EngineNotes/HubPanel.tsx.md
 */
import { useValue } from "cs2/api";
import { Unit } from "cs2/l10n";
import { toolFacts$ } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry } from "../l10n";
import { GLYPH_WARNING } from "./hubRules";
import type { DockTool } from "./hubRules";
import { DRAW_LABEL, HUB_LOC } from "./hubText";
import { Glyph, InfoLine, Num, cx } from "./parts";
import { QuickRunsRows } from "./QuickRunsControls";
import styles from "./hub.module.scss";

/** A key without a text here shows no line: the cursor's own readout names every refusal. */
const WHY: Readonly<Record<string, LocEntry>> = {
  REFUSE_SHORT: HUB_LOC.dockCreateShort, REFUSE_LONG: HUB_LOC.whyLong, REFUSE_SHAPE: HUB_LOC.whyShape, REFUSE_MONEY: HUB_LOC.mergeCardNoMoney,
  REFUSE_HIGHWAY: HUB_LOC.dockCreateHighway, REFUSE_LAND: HUB_LOC.dockCreateLand, NO_SIGN: HUB_LOC.whyNoSign,
  PLAN_LOW: HUB_LOC.whyLow, PLAN_STEEP: HUB_LOC.whySteep, PLAN_HIGH: HUB_LOC.whyHigh, PLAN_BAND: HUB_LOC.whyBand,
  PLAN_TRAIN: HUB_LOC.whyTower, PLAN_SADDLE: HUB_LOC.whyTower, PLAN_PITCH: HUB_LOC.whyTower, PLAN_CLEARANCE: HUB_LOC.whyTower,
};

function DrawnFacts({ lift }: { lift: boolean }): JSX.Element {
  const t = useT();
  const f = useValue(toolFacts$);
  const num = (value: number, unit: Unit): JSX.Element => (value >= 0 ? <Num value={value} unit={unit} /> : <>{"–"}</>);
  const why = WHY[f.why];
  return (
    <div className={styles.toolCard}>
      {!lift && <InfoLine label={t(DRAW_LABEL.cost)} value={num(f.cost, Unit.Money)} total />}
      <InfoLine label={t(HUB_LOC.colLength)} value={num(f.lengthM, Unit.Length)} />
      <InfoLine label={t(lift ? HUB_LOC.liftRise : HUB_LOC.colDrop)} value={num(f.heightM, Unit.Height)} />
      {lift && <InfoLine label={t(HUB_LOC.liftTowers)} value={num(f.towers, Unit.Integer)} />}
      {why && (
        <div className={styles.toolWhy}>
          <Glyph src={GLYPH_WARNING} className={cx(styles.problemIcon, styles.glyphWarnTone)} />
          <div className={styles.toolWhyText}>{t(why)}</div>
        </div>
      )}
    </div>
  );
}

export function ToolCard({ tool }: { tool: DockTool }): JSX.Element | null {
  if (tool === "planner") return <div className={cx(styles.body, styles.bodyScrolls)}><QuickRunsRows /></div>;   // it may scroll at large text
  if (tool === "trail" || tool === "catTrack") return <DrawnFacts lift={false} />;
  return tool === "liftLine" ? <DrawnFacts lift /> : null;
}
