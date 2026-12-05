/*
 * src/hub/CatTrackControls.tsx - the Runs tab's Delete cat tracks chip (contract 19, field test 2026-10-26b) and Ski way chip (contract 45).
 * BuildStrip draws it beside the Quick runs chip, on the ok panel only (it reads the non-CORE catTrackDeleteMode binding).
 * Turning the chip on opens the cat track tool in its Delete mode. C# answers through catTrackDeleteMode$, which follows the tool:
 * closing it or picking another tool shows it off. Turning the chip off leaves the mode.
 * The chip is always drawn, so nothing moves under the mouse.
 * It is a Button with focusKey={FOCUS_DISABLED} (rule R15).
 */
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { catTrackDeleteMode$, catTrackSkiWay$, hubTriggers } from "../bindings";
import type { Translate } from "../l10n";
import { HUB_LOC } from "./hubText";
import { Glyph, Tip, TipLines, cx } from "./parts";
import { toolHoverProps } from "./hubState";
import { TOOL_GLYPH } from "./hubIcons";
import styles from "./hub.module.scss";

export function CatTrackDeleteChip({ t }: { t: Translate }): JSX.Element {
  const on = !!useValue(catTrackDeleteMode$);
  return (
    <div className={cx(styles.toolCell, styles.toolCellNext)} data-tool="catDelete" {...toolHoverProps("catDelete")}>
      <Tip tip={<TipLines lines={[t(HUB_LOC.catTrackDelete), !on && t(HUB_LOC.catTrackDeleteTip)]} />} up>
        <Button
          focusKey={FOCUS_DISABLED}
          theme={{ button: cx(styles.toolButton, on && styles.toolButtonOn) }}
          selected={on}
          onSelect={() => hubTriggers.setCatTrackDeleteMode(!on)}
        >
          <Glyph src={TOOL_GLYPH.catDelete} className={styles.toolGlyph} />
        </Button>
      </Tip>
    </div>
  );
}

/**
 * The Runs tab's Ski way chip (contract 45, T194), beside Delete cat tracks. It shows the cat track tool's profile (catTrackSkiWay$,
 * C# owns it: it stays on across closing the tool until switched off or the next load). On switches to the Ski way and opens the tool
 * out of Delete mode. Off goes back to the standard track and leaves the tool as it is. Always drawn; focusKey={FOCUS_DISABLED} (R15).
 */
export function CatTrackSkiWayChip({ t }: { t: Translate }): JSX.Element {
  const on = !!useValue(catTrackSkiWay$);
  return (
    <div className={cx(styles.toolCell, styles.toolCellNext)} data-tool="skiWay" {...toolHoverProps("skiWay")}>
      <Tip tip={<TipLines lines={[t(HUB_LOC.catTrackSkiWay), t(HUB_LOC.catTrackSkiWayTip)]} />} up>
        <Button
          focusKey={FOCUS_DISABLED}
          theme={{ button: cx(styles.toolButton, on && styles.toolButtonOn) }}
          selected={on}
          onSelect={() => hubTriggers.setCatTrackSkiWay(!on)}
        >
          <Glyph src={TOOL_GLYPH.skiWay} className={styles.toolGlyph} />
        </Button>
      </Tip>
    </div>
  );
}
