/*
 * Start card: the panel content while the city has no live Welcome Sign, even when unlinked runs or
 * lifts exist. It has four numbered steps in fixed-height rows. Step 1 holds the "Place Welcome Sign" button.
 * No note under the steps (hub redesign 2026-11-07: the Welcome Sign tile's tooltip says what a sign covers).
 * A locked sign still launches (C# refuses and logs it). Its lock reason comes last.
 * Panel file: subscribes build$ (CORE).
 */
import { useValue } from "cs2/api";
import { Button } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { Unit } from "cs2/l10n";
import { build$, hubTriggers } from "../bindings";
import { useT } from "../l10n";
import type { LocEntry } from "../l10n";
import { findBuildItem } from "./buildItems";
import { SLOPESIDE_M } from "./hubRules";
import { HUB_FMT, HUB_LOC, sentKeyEntry } from "./hubText";
import { InfoLine, LocText, cx, numArg } from "./parts";
import styles from "./hub.module.scss";

/* r34: step 4 states the lodge reach in the player's length unit (hubRules SLOPESIDE_M), so it is drawn through LocText. */
const STEPS: ReadonlyArray<LocEntry | "lodge"> = [
  HUB_LOC.startStep1, HUB_LOC.startStep2, HUB_LOC.startStep3, "lodge",
];

export function StartCard(): JSX.Element {
  const t = useT();
  const build = useValue(build$);
  const sign = findBuildItem(build, "sign");
  return (
    <div className={styles.startCard}>
      <InfoLine header label={t(HUB_LOC.startTitle)} />
      {STEPS.map((step, i) => (
        <div key={i} className={styles.startStep}>
          <div className={styles.startNum}>{String(i + 1)}</div>
          <div className={styles.startText}>
            {step === "lodge" ? <LocText entry={HUB_FMT.startStep4} args={{ DIST: numArg(SLOPESIDE_M, Unit.Length) }} /> : t(step)}
          </div>
          {i === 0 && (
            <Button
              focusKey={FOCUS_DISABLED}
              variant="flat"
              className={cx(styles.actionButton, styles.startButton, styles.fitText, sign?.active && styles.buttonOn)}
              onSelect={() => hubTriggers.launch("sign")}
            >
              {t(HUB_LOC.placeSign)}
            </Button>
          )}
        </div>
      ))}
      {sign?.locked && <div className={styles.reasonLine}>{t(sentKeyEntry(sign.reason, HUB_LOC.locked))}</div>}
    </div>
  );
}
