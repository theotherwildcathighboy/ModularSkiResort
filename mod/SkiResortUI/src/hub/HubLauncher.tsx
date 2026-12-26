/*
 * src/hub/HubLauncher.tsx - the two hub launchers. HubLauncherSquare is appended at "UniversalModMenu". Its root becomes a direct child
 * of the Universal Mod Panel's button grid, so it must stay one square element. HubFloatingButton is appended at "GameTopLeft" (mouse/keyboard
 * layout only), and it is hidden while ShowHubButton is off. Both toggle the hub (hubState.ts) and show `selected` while it is open.
 * The tooltip is an explicit cs2/ui Tooltip (a Button's `tooltipLabel` never shows on an icon button) with the hub's key. The icon is a tinted mask
 * (`tinted` on both: Button does not tint by default). While an avalanche morning or a large blast waits for a choice the icon has an exclamation mark.
 * Engine notes: EngineNotes/HubLauncher.tsx.md
 */
import { useValue } from "cs2/api";
import { Button, FloatingButton, Tooltip } from "cs2/ui";
import { FOCUS_DISABLED } from "cs2/input";
import { avalancheMornings$, keyHints$, showHubButton$, snowLoads$ } from "../bindings";
import { LOC, useT } from "../l10n";
import { toggleHub, useHubConnected, useHubOpen } from "./hubState";
import { loadAsks, morningAsks } from "./overviewRules";
import launcherGlyph from "./SkiLauncherGlyph.svg";
import launcherMarkGlyph from "./SkiLauncherMarkGlyph.svg";

/** coui://ui-mods/SkiResortMod-img/SkiLauncherGlyph.svg (webpack asset/resource). */
export const HUB_GLYPH: string = launcherGlyph;

/** The icon and the tooltip of both launchers, with the player's own key ("" = none: no second line). */
function useLauncherLook(): { src: string; tip: string } {
  const t = useT();
  const morning = useValue(avalancheMornings$).some(morningAsks), asks = useValue(snowLoads$).some(loadAsks) || morning;
  const key = useValue(keyHints$).hub, tip = t(asks ? LOC.launcherMorning : LOC.launcherTooltip);
  return { src: asks ? launcherMarkGlyph : HUB_GLYPH, tip: key === "" ? tip : `${tip} (${key})` };
}

export function HubLauncherSquare(): JSX.Element {
  const look = useLauncherLook();
  const connected = useHubConnected();
  const open = useHubOpen(connected);
  return (
    <Tooltip tooltip={look.tip}>
      <Button
        focusKey={FOCUS_DISABLED}
        variant="floating"
        src={look.src}
        tinted
        selected={open}
        onSelect={() => toggleHub(connected)}
      />
    </Tooltip>
  );
}

export function HubFloatingButton(): JSX.Element | null {
  const look = useLauncherLook();
  const show = useValue(showHubButton$);
  const connected = useHubConnected();
  const open = useHubOpen(connected);
  if (!show) return null;
  return (
    <Tooltip tooltip={look.tip}>
      <FloatingButton
        focusKey={FOCUS_DISABLED}
        src={look.src}
        tinted
        selected={open}
        onSelect={() => toggleHub(connected)}
      />
    </Tooltip>
  );
}
