/*
 * src/hub/hubState.ts - hub open state and the C# connection state, shared by the launchers, HubRoot and the panel.
 * C# owns "is the hub open" (binding hubOpen). While its bindings are absent (contract$ == CONTRACT_ABSENT), a click must still visibly do
 * something (silence must be impossible). So the launchers toggle a LOCAL open flag, and the panel shows "not connected".
 * HubRoot relays "connected" through a local value (linkLocal$), because the launchers live in other React trees.
 * Panel view state is module-level bindLocalValue values that outlive the panel. cs2/ui PanelFoldout is uncontrolled
 * (index.js@726855, @730976), so foldouts read these values once, as initialExpanded.
 * sendHoverRun sends only on a change. resetHoverRun (panel mount) forgets the last value without sending, because C# resets its hover at every load.
 * applyWorldPick: HubRoot calls it for a new worldPick seq. C# has already switched the shown area and opened the hub.
 */
import { useEffect } from "react";
import { reportUiError } from "./report";
import { toggledFolds } from "./hubRules";
import type { DockTool } from "./hubRules";
import { bindLocalValue, useValue } from "cs2/api";
import type { Entity } from "cs2/utils";
import {
  BUNDLE_STAMP, CONTRACT_ABSENT, HUB_CONTRACT, NULL_ENTITY, STANDALONE_STAMP_PREFIX, WORLD_PICK_KIND,
  buildStamp$, contract$, hubOpen$, hubTriggers, sameEntity,
} from "../bindings";
import type { WorldPick } from "../bindings";


/** The trail whose Edit opened the trail tool (Entity.Null = none). While the tool is on (drawRun$.active) and
 *  this trail is the picked one, the Runs view keeps the trail's own rows (Edit lit) instead of the draw rows. The footer clears it when the
 *  tool closes, RunsView on every pick. C# gets editTrail; this local only picks which rows show. */
export const reshapeRun$ = bindLocalValue<Entity>(NULL_ENTITY);

/** The lift row (LiftTable liftId, "entity/top") whose Edit opened the lift tool ("" = none). While the tool is on
 *  (liftLine$.active), that lift's Edit is lit and a click closes the tool (liftLineToggle). LiftsView clears it when the tool closes. C# gets
 *  editLift; this local only lights the button. */
export const editLift$ = bindLocalValue<string>("");

/** The views under the tiles. Buildings joins the object views (Trails, Lifts, Buildings), before the
 *  metric ones. */
export type HubView = "overview" | "runs" | "lifts" | "buildings" | "guests" | "money" | "history" | "season" | "attraction" | "news";

export const HUB_VIEWS: readonly HubView[] = ["overview", "runs", "lifts", "buildings", "guests", "money", "history", "season", "attraction", "news"];

/** The views with a tile, in tile order. History left the row (seven tiles cut their captions at text scale 1.25): the
 *  header's History button (HubHeader.tsx) opens it. The season page opens from its row (SeasonLink.tsx), the attraction's page and
 *  the news from the Overview. These stand last, so a view's index is the same in both lists. */
export const HUB_TILES: readonly HubView[] = HUB_VIEWS.filter((v) => v !== "history" && v !== "season" && v !== "attraction" && v !== "news");

/** The view the History button left. A second click on the lit button goes back there. Local only. */
export const historyBack$ = bindLocalValue<HubView>("overview");

/** The History view starts with the day (the status row opens it) or, false, with the charts (the season page and the news open it). Local only. */
export const historyToday$ = bindLocalValue<boolean>(true);

/** The season page's season (the year of its first month). -1 = the one C# names first (SeasonReportArea.season). Local only. */
export const seasonPick$ = bindLocalValue<number>(-1);

/** The season whose card the season page shows in place of its sections (SeasonCard.tsx). -1 = none asked for. Local only. */
export const seasonCard$ = bindLocalValue<number>(-1);

/** The selected view. It is "overview" at UI load. It survives closing the hub. A UI reload resets it */
export const view$ = bindLocalValue<HubView>("overview");

/** The height in rem the view pager (fit.tsx) has for a page's rows, from its last measurement (0 = none yet). It does not depend on the rows,
 *  so a view may size a chart from it. */
export const viewRoom$ = bindLocalValue<number>(0);

/** The Trees foldout of the contract-mismatch panel only. It is expanded by default and remembered */
export const treesOpen$ = bindLocalValue<boolean>(true);

/** The active tool key (hubRules.activeToolKey) the tab follow last saw. It resets when the panel unmounts, so the next open with a tool
 *  active (started while the hub was closed, or kept open meanwhile) selects its view once. */
export const runToolSeen = { value: "" };

/** The build half's family (hubRules.BuildFamily) the player last opened. It replaces the tab and the Buildings family of the
 *  old strip (both merged into this one value). "" = none yet: the build half then opens on the family the idle NEXT line points at. It
 *  survives closing the hub. A UI reload resets it. Local only, nothing saved. */
export const buildShown$ = bindLocalValue<string>("");

/** The build half is open (the player clicked a family, hubRules.footerOpen). It is closed by default. A click on the open family closes
 *  it; a tool that ends leaves it open on its family's tiles (the tool's start stored open). It survives closing the hub. A UI reload resets it. */
export const buildOpen$ = bindLocalValue<boolean>(false);

/** The dock's "More options" fold is open (hubRules.dockLayout): its second page shows. A new tool closes it. Local only. */
export const dockMore$ = bindLocalValue<boolean>(false);
/** The snow shed width started last (the Safety family's ONE shed tile stands for it; hubRules.shedTileId). "" = none yet. */
export const shedLast$ = bindLocalValue<string>("");
/** The fence drawn last, the safety net or the rope line (the ONE fence tile stands for it; hubRules.fenceTileId). "" = none yet. */
export const fenceLast$ = bindLocalValue<string>("");
/** the sign kind placed last (the Safety family's Signs tile starts it again; bindings.ts SignToolState.kinds). "" = none yet: the
 *  first kind offered. Local only; a UI reload resets it. */
export const signLast$ = bindLocalValue<string>("");
/** The lift type (LiftTypeDef.Id) started last. The Lifts tiles stand for it (hubRules.liftTileType); "" = none yet: the
 *  first complete type. Local only, nothing saved; a UI reload resets it. */
export const liftTypeLast$ = bindLocalValue<string>("");
/** The Lifts family's Parts tile is open: the single stations show beside the lift. Local only. */
export const liftParts$ = bindLocalValue<boolean>(false);

/** The tool that runs (hubRules.DockTool, set by BuildStrip), "" = none. While one runs the panel is a small card (HubPanel). */
export const toolOn$ = bindLocalValue<DockTool | "">("");
/** The player wants the full panel while a tool runs. The choice stays until the player changes it or the UI reloads. */
export const cardOff$ = bindLocalValue<boolean>(false);

/** The footer's shape ("1" open, "0" closed, set by BuildStrip). When it changes, the view pager re-fits at once, not on its next poll. */
export const footerShape$ = bindLocalValue<string>("");

/** The History view's controls (local values, nothing sent). They survive closing the hub. A UI reload resets them. Scope
 *  "area" = the shown ski area, "city" = every live area summed. Range: historyRules.HistoryRange. Both charts and the
 *  attraction strip always draw. */
export const historyScope$ = bindLocalValue<"area" | "city">("area");
export const historyRange$ = bindLocalValue<string>("months12");

/** "Never a scrollbar" local values (nothing sent to C#):
 *  - folds$: per view, the open folds (parts.tsx Fold), their ids joined by "," in the order they were opened. A fold
 *    stays open until the player closes it (opening one does not close the other). The pager pages a view that
 *    grows taller. A view absent from the map shows FOLD_DEFAULT. "" = all closed by the player. It survives closing
 *    the hub. A UI reload resets it.
 *  - foldLast$: "view|id" of the fold the player toggled last. Its header carries the pager's focus class (fit.tsx useViewPager).
 *  - areaListOpen$: the header's ski-area list (HubHeader AreaList, drawn over the top of the content, not in a portal).
 *  - problemsOpen$: the problems band's +N popover (StatusBlock). Both close when the panel mounts and on an area switch. */
export const folds$ = bindLocalValue<Readonly<Record<string, string>>>({});
// The Attraction view opens on its receipt fold ("Trails, lifts and school"), the state the fixed panel
// height was sized for, so the first look is a full panel and not eleven rows over a void. Finances opens on its prices, Guests on the
// two folds that say why guests stayed away (the trips, the price), the News on its newest season, a short trail list with every rating
// (hubRules.trailGroups; the long list, view "trailsMany", starts closed); so do the lifts and the buildings. Every other view starts closed.
export const FOLD_DEFAULT: Readonly<Record<string, string>> = { attraction: "terrain", money: "prices", guests: "sent,tickets", news: "asideOnly,now", trails: "r0,r1,r2,r3,r4,r5,r7,r8,r9", lifts: "unfinished,fixedGrip,detachable,gondola,tram,tbar", bldFamilies: "lodges,services,safety" };
export const areaListOpen$ = bindLocalValue<boolean>(false);
export const problemsOpen$ = bindLocalValue<boolean>(false);
/** The Overview shows the Sync card instead of its sections (SyncCard.tsx). An area switch or a view switch closes it. */
export const syncCardOpen$ = bindLocalValue<boolean>(false);

export const foldLast$ = bindLocalValue<string>("");

/** The view's open folds as one string (ids joined by ","; "" = none). Also the pager's reset key. */
export function openFold(folds: Readonly<Record<string, string>> | null | undefined, view: string): string {
  const v = folds ? folds[view] : undefined;
  return typeof v === "string" ? v : FOLD_DEFAULT[view] ?? "";
}

/** True while fold `id` of `view` is open. */
export function isFoldOpen(folds: Readonly<Record<string, string>> | null | undefined, view: string, id: string): boolean {
  const s = openFold(folds, view);
  return s !== "" && s.split(",").indexOf(id) >= 0;
}

/** Open a fold that is closed (a trail picked on the ground shows its row). */
export function showFold(view: string, id: string): void {
  if (!isFoldOpen(folds$.value, view, id)) toggleFold(view, id);
}

/** The Buildings page with the sheds and pump houses in view, also where a long list starts with its families closed. */
export function openServices(): void {
  for (const v of ["bldFamilies", "bldFamiliesMany"]) showFold(v, "services");
  view$.update("buildings");
}

export function toggleFold(view: string, id: string): void {
  const cur = folds$.value ?? {};
  foldLast$.update(view + "|" + id);
  folds$.update(Object.assign({}, cur, { [view]: toggledFolds(openFold(cur, view), id) }));
}


let lastHoverSent: Entity = NULL_ENTITY;

/** Send hoverRun only when it differs from the last one sent (no per-move traffic) */
export function sendHoverRun(run: Entity): void {
  if (sameEntity(run, lastHoverSent)) return;
  lastHoverSent = { index: run.index, version: run.version };
  hubTriggers.hoverRun(run);
}

/** Panel mount: forget the last value without sending (C# resets its own at every load) */
export function resetHoverRun(): void {
  lastHoverSent = NULL_ENTITY;
}

export interface FocusedRow {
  kind: "run" | "lift" | "none";
  entity: Entity;
  top: Entity;
}

export const NO_FOCUS: FocusedRow = { kind: "none", entity: NULL_ENTITY, top: NULL_ENTITY };

export const focused$ = bindLocalValue<FocusedRow>(NO_FOCUS);

/** A trail or a lift picked outside the hub (WorldPick). The Trails or Lifts view with it picked, as a click on its row picks it, but the
 *  camera stays (no focusRun, no focusLift). The cards that take the place of the view close. HubPanel keeps a picked row that runs$ or
 *  lifts$ does not hold yet (the lists are pushed only while the panel is open). */
export function applyWorldPick(pick: WorldPick): void {
  const lift = pick.kind === WORLD_PICK_KIND.Lift;
  if ((!lift && pick.kind !== WORLD_PICK_KIND.Trail) || sameEntity(pick.entity, NULL_ENTITY)) return;
  syncCardOpen$.update(false);
  areaListOpen$.update(false);
  problemsOpen$.update(false);
  reshapeRun$.update(NULL_ENTITY);
  const view = lift ? "lifts" : "runs";
  if (view$.value !== view) view$.update(view);
  focused$.update({
    kind: lift ? "lift" : "run", entity: { index: pick.entity.index, version: pick.entity.version },
    top: lift ? { index: pick.top.index, version: pick.top.version } : NULL_ENTITY,
  });
}

/** A trail named in another view: its card in the Trails view, and the camera flies to it. */
export function openTrail(trail: Entity): void {
  applyWorldPick({ seq: 0, kind: WORLD_PICK_KIND.Trail, entity: trail, top: NULL_ENTITY });
  hubTriggers.focusRun(trail);
}

/** Open flag used only while C# is absent */
const localOpen$ = bindLocalValue<boolean>(false);

/** HubRoot's view of the C# link, relayed to the launchers (local value: no C# observer) */
const linkLocal$ = bindLocalValue<boolean>(false);

/**
 * HubRoot only. It returns true once C# registers the hub bindings (any contract number, matching or not). It subscribes
 * contract$ and relays the result to useHubConnected(). It resets the relayed value on unmount. C# pushes CONTRACT_ABSENT after its
 * one-shot exception, and pushes the contract again at the next load. So "connected" can go true -> false -> true within one mount.
 * On reconnecting, the hook clears the local open flag (used only while absent). Then a "not connected" notice that stayed open
 * does not pop up again at the next disconnect.
 */
export function useHubConnectedRoot(): boolean {
  const connected = useValue(contract$) !== CONTRACT_ABSENT;
  useEffect(() => {
    if (linkLocal$.value !== connected) linkLocal$.update(connected);
    if (connected && localOpen$.value) localOpen$.update(false);
  }, [connected]);
  useEffect(() => () => linkLocal$.update(false), []);
  return connected;
}

/** Launchers: the C# link as relayed by HubRoot (subscribes no C# binding) */
export function useHubConnected(): boolean {
  return useValue(linkLocal$);
}

/** Is the hub panel open: C#'s hubOpen when connected, else the local flag */
export function useHubOpen(connected: boolean): boolean {
  const remote = useValue(hubOpen$);
  const local = useValue(localOpen$);
  return connected ? remote : local;
}

/** Is HubRoot mounted (set by HubRoot's mount effect, cleared on unmount)? */
let rootMounted = false;

export function setRootMounted(mounted: boolean): void {
  rootMounted = mounted;
}

/** Launcher click. Without a mounted HubRoot nothing can open, so the click is reported. toggleHub still fires. */
export function toggleHub(connected: boolean): void {
  if (!rootMounted) {
    reportUiError("launcher", "the hub root (the Game hook's HubRoot) is not mounted, so the panel cannot open",
      connected ? "toggleHub sent" : "C# not connected either");
  }
  if (connected) hubTriggers.toggleHub();
  else localOpen$.update(!localOpen$.value);
}

export function closeHub(connected: boolean): void {
  if (connected) hubTriggers.setHubOpen(false);
  else localOpen$.update(false);
}

export type HubLinkState = "absent" | "mismatch" | "ok";

export interface HubConnection {
  state: HubLinkState;
  dllContract: number;
  /** HUB_CONTRACT, for display */
  uiContract: number;
  dllStamp: string;
  bundleStamp: string;
  stampMatches: boolean;
  standaloneBundle: boolean;
}

export function useHubConnection(): HubConnection {
  const dllContract = useValue(contract$);
  const dllStamp = useValue(buildStamp$);
  const state: HubLinkState =
    dllContract === CONTRACT_ABSENT ? "absent" : dllContract === HUB_CONTRACT ? "ok" : "mismatch";
  return {
    state,
    dllContract,
    uiContract: HUB_CONTRACT,
    dllStamp,
    bundleStamp: BUNDLE_STAMP,
    stampMatches: dllStamp === BUNDLE_STAMP,
    standaloneBundle: BUNDLE_STAMP.startsWith(STANDALONE_STAMP_PREFIX),
  };
}
