# HubPanel.tsx: panel frame, link states, and the Panel / Scrollable layout quirks it works around

## Subscriptions and link states

- `HubRoot` mounts the panel only while the hub is open, inside its own `ErrorBoundary`. So every `useValue()` unsubscribes when
  the hub closes, and C# stops computing panel data. `HubRoot` routes `props.onClose` (the X button and Escape: `cs2/ui` Panel binds it
  to its close button and the Close/Back input action) to C# `setHubOpen(false)`.
- Link states, from `useHubConnection` (`hubState.ts`):
  - absent (contract 0) -> the "not connected" notice only (no subscription).
  - mismatch (!= `HUB_CONTRACT`) -> plain title, the `CONTRACT_MISMATCH_CORE` line + the Trees foldout, and the Build strip with
    `MISMATCH_FOOTER`. The panel reads only core bindings (build, glade). The reasons: C# never gates triggers on the contract, and
    `LocalizedString` fills {UI}/{DLL} in the English fallback even when an old DLL lacks the key (`index.js@435324`).
  - ok -> header = the ski-area switcher. Content = the start card while the city has no live sign (even when unlinked runs or lifts
    exist). Otherwise content = the status line + problems band (`StatusBlock`), the six tiles (`ViewTiles`) and the selected view.
    Footer = `OkFooter` -> `BuildStrip`.

  Each part sits in its own `ErrorBoundary`: a crash in one leaves the others usable. The boundary of the view is keyed by the view,
  so a crashed view recovers on a switch.
- Render cost: `OkPanel` subscribes only the slow bindings (`resorts$`, `selectedResort$`, `runs$`, `lifts$`) and the local `view$`. So
  a snow, guest or money push (`resortLive$`, `runLive$`, `problems$`) never re-renders the frame, the header or the difficulty bar.
  The leaf components that show those numbers subscribe them.
- The body is the anchor (`.bodyAnchor`, position relative) of two overlays. The code draws them over the top of the content: the ski-area
  list of the header (`AreaList`) and the +N popover of the problems band (`StatusBlock` `ProblemsPopover`). One dimming backdrop
  (`OverlayBackdrop`) closes either. Both close on panel mount and on an area switch. The content of the panel must fit without the bar
  of the Scrollable (`harness/layout-check.js`).

## Sounds

`sounds.ts` is the only file that plays a sound. It maps an event (the hub opens, the hub closes, a trail is built) to a sound of the game and its
volume. `trigger("audio", "playSound", name, volume)` follows the interface volume of the player. The buttons of `cs2/ui` play their own hover and click
sounds, so nothing is added to them. `BuiltSound` listens to `toolFacts.built`. The first number it hears makes no sound.

## Near the layout: fixed panel height

`cs2/ui` Panel renders header, content and footer as three divs, the content div holding the Scrollable (`index.js@684600`, Panel
wrapper `uS` `@733600`). So the footer never scrolls. `DraggablePanel` places itself at top = y * (viewport - panel height) (`Gj`,
`index.js@720659`). So a content-sized panel moves its header, X and footer whenever its content changes height. Fix:
`.panelFixed { height: 72vh; max-height: 780rem }` while a live sign, a run row or a lift row exists. Otherwise `max-height: 72vh` (the
start card and the mismatch state are short panels, and their one change of height happens at a state change).

## The small card while a tool runs

- `BuildStrip` sets `toolOn$` to the tool that runs. Then `OkPanel` hides the body (`display: none`, still mounted) and draws `ToolCard`.
- The card stands at the foot of the panel's box, so the top of the box is above the title bar.
- The game's drag moves the top of the panel to the top of the title bar (`index.js@752891`). So each click on the title bar moved the card down.
  `panelDrag.ts` reports the place of the box for the title bar.
- The body stays mounted for two reasons. An unmount of the Lifts view drops the picked lift. The mounted views notice the end of a tool
  (`useFalling`). The pager is off meanwhile, and its settle key names the card, so the view comes back paged.
- The panel's box keeps `.panelFixed` and the parts stand at its foot. A shorter box would move: top = y * (viewport - panel height).
  At the foot, the dock and the families do not move under the mouse.
- The game's panel box has no background: only its header, content and footer have one (`index.css@56622`). With `pointer-events: none` on
  the box, a click above the card goes to the map [not tested in the game].
- The switch "Full panel" / "Small panel" is in the build half's lead row (`cardOff$`). The header's area list opens the full panel.
- Edit of a built trail or its park (`reshapeRun# HubPanel.tsx: panel frame, link states, and the Panel / Scrollable layout quirks it works around

## Subscriptions and link states

- `HubRoot` mounts the panel only while the hub is open, inside its own `ErrorBoundary`. So every `useValue()` unsubscribes when
  the hub closes, and C# stops computing panel data. `HubRoot` routes `props.onClose` (the X button and Escape: `cs2/ui` Panel binds it
  to its close button and the Close/Back input action) to C# `setHubOpen(false)`.
- Link states, from `useHubConnection` (`hubState.ts`):
  - absent (contract 0) -> the "not connected" notice only (no subscription).
  - mismatch (!= `HUB_CONTRACT`) -> plain title, the `CONTRACT_MISMATCH_CORE` line + the Trees foldout, and the Build strip with
    `MISMATCH_FOOTER`. The panel reads only core bindings (build, glade). The reasons: C# never gates triggers on the contract, and
    `LocalizedString` fills {UI}/{DLL} in the English fallback even when an old DLL lacks the key (`index.js@435324`).
  - ok -> header = the ski-area switcher. Content = the start card while the city has no live sign (even when unlinked runs or lifts
    exist). Otherwise content = the status line + problems band (`StatusBlock`), the six tiles (`ViewTiles`) and the selected view.
    Footer = `OkFooter` -> `BuildStrip`.

  Each part sits in its own `ErrorBoundary`: a crash in one leaves the others usable. The boundary of the view is keyed by the view,
  so a crashed view recovers on a switch.
- Render cost: `OkPanel` subscribes only the slow bindings (`resorts$`, `selectedResort$`, `runs$`, `lifts$`) and the local `view$`. So
  a snow, guest or money push (`resortLive$`, `runLive$`, `problems$`) never re-renders the frame, the header or the difficulty bar.
  The leaf components that show those numbers subscribe them.
- The body is the anchor (`.bodyAnchor`, position relative) of two overlays. The code draws them over the top of the content: the ski-area
  list of the header (`AreaList`) and the +N popover of the problems band (`StatusBlock` `ProblemsPopover`). One dimming backdrop
  (`OverlayBackdrop`) closes either. Both close on panel mount and on an area switch. The content of the panel must fit without the bar
  of the Scrollable (`harness/layout-check.js`).

## Sounds

`sounds.ts` is the only file that plays a sound. It maps an event (the hub opens, the hub closes, a trail is built) to a sound of the game and its
volume. `trigger("audio", "playSound", name, volume)` follows the interface volume of the player. The buttons of `cs2/ui` play their own hover and click
sounds, so nothing is added to them. `BuiltSound` listens to `toolFacts.built`. The first number it hears makes no sound.

## Near the layout: fixed panel height

`cs2/ui` Panel renders header, content and footer as three divs, the content div holding the Scrollable (`index.js@684600`, Panel
wrapper `uS` `@733600`). So the footer never scrolls. `DraggablePanel` places itself at top = y * (viewport - panel height) (`Gj`,
`index.js@720659`). So a content-sized panel moves its header, X and footer whenever its content changes height. Fix:
`.panelFixed { height: 72vh; max-height: 780rem }` while a live sign, a run row or a lift row exists. Otherwise `max-height: 72vh` (the
start card and the mismatch state are short panels, and their one change of height happens at a state change).

## The small card while a tool runs

- `BuildStrip` sets `toolOn$` to the tool that runs. Then `OkPanel` hides the body (`display: none`, still mounted) and draws `ToolCard`.
- The body stays mounted for two reasons. An unmount of the Lifts view drops the picked lift. The mounted views notice the end of a tool
  (`useFalling`). The pager is off meanwhile, and its settle key names the card, so the view comes back paged.
- The panel's box keeps `.panelFixed` and the parts stand at its foot. A shorter box would move: top = y * (viewport - panel height).
  At the foot, the dock and the families do not move under the mouse.
- The game's panel box has no background: only its header, content and footer have one (`index.css@56622`). With `pointer-events: none` on
  the box, a click above the card goes to the map [not tested in the game].
- The switch "Full panel" / "Small panel" is in the build half's lead row (`cardOff$`). ) keeps the full panel and hides the switch: the trail's own rows stand there. The footer
  clears it when the tool ends, on any page.

## Near the Scrollable gutter

The Scrollable reserves a 16rem gutter when its content overflows (`index.css@29300`
`.scrollable_DXr.track-visible-y_RCA .content_gqa{padding-right: var(--scrollbarPadding)}`, `--scrollbarPadding` = `--scrollbarSize`
16rem `@28600`). This reflows every row the moment the list grows past the panel. `hub.module.scss` sets `--scrollbarPadding: 0rem`
on the Scrollable, as vanilla does on its own (`index.css@133050`, `@255350`), and keeps a constant right padding of its own [likely:
that the Scrollable is the content div's direct child].

## Placement and hover

- Placement: draggable, opening on the right (`initialPosition {0.98, 0.15}`). A dragged position resets when the panel remounts
  (`index.js@720659`). `uiLayout` (`src/hub/layoutReport.ts`) holds refs on the header, content, footer, the rem probe (out of flow,
  never drawn), the status row, the problems band, the tile row, the view slot and the shown list.
- `RunsTabFollow` (R1-f): a change of the active tool to a lift tool selects the Lifts view. It does not while the lift build queue
  runs (`quickRuns.sheet.running`).
  - The queue opens the lift tool for each line itself. The lift block with its progress line and Stop is in the Runs view.
  - So the follow would hide the block (pass r1e note 2).
  - The held change is not remembered. When the queue ends with the lift tool still open (a line waits), the follow runs then.
  - A lift tool the player opens is not held (`hubRules.toolTabFollow`, test-hub-rules T17.6e).
- `hoverRun`: mount forgets the last hover without sending. Unmount sends Null. An area switch drops a focused row of the old area and
  sends Null. The view is kept across an area switch.
