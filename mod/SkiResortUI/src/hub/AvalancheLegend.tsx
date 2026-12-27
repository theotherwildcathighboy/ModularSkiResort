/*
 * src/hub/AvalancheLegend.tsx - the legend of the avalanche areas, beside the game's Disaster Control panel (option "Avalanches across the
 * whole map"). It looks like that panel: its header, its width, the rows of its Map Legend.
 * It is always mounted at the "Game" hook, so it reads only avalancheLegend$. The game's own bindings are read only while the legend shows.
 * The card stands beside the panel, not under it: the panel's height changes, its width is a formula. It never takes a click.
 * Engine notes: EngineNotes/SkiAvalancheMapSystem.md, The legend.
 */
import { useValue } from "cs2/api";
import { game, infoview, selectedInfo, toolbar } from "cs2/bindings";
import { avalancheLegend$, isNullEntity } from "../bindings";
import type { AvalancheLegendState } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry } from "../l10n";
import styles from "./hub.module.scss";
import { infoviewMenuRem, infoviewPanelSpot } from "./hubRules";
import { AVALANCHE_SIZE, HUB_LOC } from "./hubText";
import { cx } from "./parts";

/** One row, as the game's Map Legend rows: the color and its name. */
function LegendRow({ color, name }: { color: string; name: LocEntry }): JSX.Element {
  const t = useT();
  return (
    <div className={styles.avaRow}>
      <div className={styles.avaSwatch} style={{ backgroundColor: color }} />
      <div className={styles.avaRowName}>{t(name)}</div>
    </div>
  );
}

/** The empty box as wide as the game's info view menu. */
function MenuSpace(): JSX.Element {
  const infoviews = useValue(infoview.infoviews$);
  return <div className={styles.avaMenuSpace} style={{ width: `${infoviewMenuRem(infoviews)}rem` }} />;
}

function LegendCard({ legend }: { legend: AvalancheLegendState }): JSX.Element | null {
  const t = useT();
  const panel = useValue(game.activeGamePanel$);
  const blocking = useValue(game.blockingPanelActive$);
  const selected = useValue(selectedInfo.selectedEntity$);
  const assetMenu = useValue(toolbar.selectedAssetMenu$);   // an open build menu closes the object's panel, and the view's panel is back
  const spot = infoviewPanelSpot(panel ? panel.__Type : null, blocking, !isNullEntity(selected) && isNullEntity(assetMenu));
  if (spot === "none") return null;
  const width = cx(styles.avaWidth, spot === "menu" && styles.avaWidthMenu);
  return (
    <div className={styles.avaPlace}>
      {spot === "menu" && <MenuSpace />}
      <div className={cx(styles.avaPanelSpace, width)} />
      <div className={width}>
        <div className={styles.avaHead}>{t(HUB_LOC.avaLegendTitle)}</div>
        <div className={styles.avaBody}>
          <div className={styles.avaText}>{t(HUB_LOC.avaLegendAreas)}</div>
          <div className={styles.avaCaption}>{t(HUB_LOC.avaLegendLargest)}</div>
          <LegendRow color={legend.small} name={AVALANCHE_SIZE[1]} />
          <LegendRow color={legend.large} name={AVALANCHE_SIZE[2]} />
          <LegendRow color={legend.veryLarge} name={HUB_LOC.avaLegendMost} />
          {legend.computing && <div className={styles.avaNote}>{t(HUB_LOC.avaLegendComputing)}</div>}
        </div>
      </div>
    </div>
  );
}

export function AvalancheLegend(): JSX.Element | null {
  const legend = useValue(avalancheLegend$);
  return legend.shown ? <LegendCard legend={legend} /> : null;
}
