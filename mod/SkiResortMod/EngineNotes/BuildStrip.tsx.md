# BuildStrip.tsx: the Build strip as the Panel footer, its fixed layout, locked tiles and the focus-key rule

The Build strip is the footer of the hub panel.

## The footer's parts, top to bottom

The footer grows upward. So a build tool that opens never makes the bottom bar jump. From top to bottom, it holds these parts:

1. The "Build" lead on a hairline. It names the half, because its family words repeat the words of the view tiles.
2. The tile row or the dock, only while the half is open. The tile row holds the tiles of the shown family in `stripSlots` slots.
   Empty slots go at the end, so a tile has one width in every family. While a tool runs in the shown family, the dock
   (BuildDock.tsx) takes the place of the tile row. The dock holds the active tile, then the labeled options of the tool. Both rows
   have the tile height. So every open state has one height, and the views above never re-page when a tool opens.
3. The status row. It holds the follow notice, the key hints of our tool, or the name and price of a vanilla tool. Else it holds
   the reason of a locked tile, the merge legend, or the idle next step. On the ok panel, the view toggle (Slope colors) ends the
   row in every state.
4. The family row: five labeled families in one fixed row (`hubRules.BUILD_FAMILIES`). The families are Lifts, Trails, Lodges,
   Services and Safety. The row sits last, at the bottom edge of the panel. So a tool that opens, closes or ends never moves the
   families or the status row.

A family without tiles is drawn dimmed and inert, so nothing moves. A click opens the build half on that family. A click on the open
family closes the half and ends a tool that it runs (`hubRules.familyClick`, `closeCancel`). The one dot shows on the family that
holds it while another family shows. The family that holds the running tool carries the live bar while another family shows.

A tool that engages opens the build half on its family with the dock. A tile, a key or the Start card can engage a tool. A tool
that ends leaves the half open on the tiles of the family.

## Tool tiles and the lift type

The ok panel adds the tool tiles. Trees and Planner are in Trails (`buildItems` `TRAILS_ORDER`). Merge is in Lodges, because the
merge overlay is a tool. Signs is in Safety. It opens the game's object tool with one of our sign props, and its dock picks the kind.
Bowl is a Mode chip of the trail tool and has no tile. The sign has no tile either. The "New ski area" row of the area list and the
Start card place it.

The Lifts family draws Base, Top and Lift line of one lift type (`hubRules.liftTileType`). This type is the lit type. Else it is the
type that the player used last, else the first complete type. The Type row of the dock switches it. The row is locked while a line
is drawn.

The contract-mismatch footer is never collapsed and has no dock data, no tool tiles and no view toggles.

## r28 (1.1): five families in one row (DECISIONS 820, 821)

r28/families replaced the eight r25 families. The r25 section below still holds for the dock, the status line and the focus rule.

- `hubRules.BUILD_FAMILIES`: Lifts, Trails, Lodges, Services, Safety, in ONE row of 5. `stripSlots` stays 6 (Lodges:
  five tiers and Merge).
- Lifts: Base, Top and Lift line of ONE lift type (`hubRules.liftTileType`). The order is: the type of the lit lift item, then the type
  the player started last (`hubState.liftTypeLast$`, UI-local), then the first complete type.
- The dock's Type row (`BuildDock.typeCell`) has one chip per complete type. A chip starts the same role (base, top or line) in that type
  (`hubRules.liftItemOfType`). The lit chip does nothing. A start of the active item stops its tool.
- While the lift tool has a base (`hubRules.liftTypeLocked`: PickTop, Edit and the build steps), the other chips are disabled.
  `LiftLineToolSystem.TryActivate` with another type drops the line in progress.
- The lift tool opened by its key has no preset type (`PresetType` null, no lit tile). r31 (contract 95): the `liftLine` binding sends
  `type` (`LiftLineTypeRule.ShownTypeId`: the base station's type once a line starts, else the preset, else ""). `hubRules.liftTypeChip`
  lights that chip, and the Lifts tiles show that type. Before the first station no chip is lit. The tool then takes any station.
- Safety (was Hazards): Patrol hut, Patrol HQ, the ONE snow shed tile, Fence. Its card is the Patrol HQ card (`FAMILY_GLYPH` is empty).
- Trails: Trail, Cat track, Trees, Planner. There is no Bowl tile. Bowl is a Mode chip of the trail tool, like Park. The Trail tile is lit
  in every mode. It is the dock's tile in the bowl mode.
- Lodges: the five tiers and the Merge tool tile. Merge arms the merge overlay (`armMergeOverlay`). It is a tool (`dockTool` "merge",
  last in priority, `dockFamily` lodges, an empty dock). The status line shows the legend while the overlay is armed.
- These disarm Merge: `closeCancel`, a tile or tool tile that starts another tool, the family click, Escape and (r31) a right click in
  the world. Escape and the right click are C# (SkiMergeOverlaySystem, MergeRules.RightClickDisarms). A right drag turns the camera and
  keeps the overlay. Arming Merge ends the running tool.
- The sign has no tile (`familyOfKind("sign")` null). The area list's "New ski area" row (HubHeader.tsx AreaList) and the Start card
  start it. `dotItem` returns null without a sign.
- `ViewToggles` holds Slope colors only.

## r25 (1.1): families and the tool dock

r25 hubbuild (contract 93, design docs/research/1.1/R25-HUBDESIGN.md, local) replaced the three tabs with a fixed 2x4 family grid.
The families are `hubRules.BUILD_FAMILIES`: Chairlift, Detachable, Gondola, Tram / Trails, Lodges, Services, Hazards. Some sections
below name tabs, chips or the chevron. Those parts describe the tab strip of 1.0. The focus rule, the footer and the locked tiles still hold.

- `FamilyGrid` (BuildStrip.tsx): a family with no tile is drawn disabled (`famButtonEmpty`). A click on the open family closes the strip
  (`familyClick`). With a tool on, `closeCancel` ends the tool first. The lift type is the family. `pick$` and the type chips are gone.
- Trails holds `TRAILS_ORDER`: the build items plus three tool tiles (Bowl, Trees, Planner, `ToolTileId`). Each tool tile maps to an
  existing trigger (setDrawRun bowl 1 + launch, gladeToggle, quickRunsToggle). They are drawn on the ok panel only.
- A running tool (`dockTool`) shows `Dock` (BuildDock.tsx) in its family in place of the tile row. The dock holds the tool's tile, then
  labeled rows (`dockCells`). `dockLayout` keeps at most two rows. The rest goes behind More options. The dock has the tile row's height
  (T300.3, harness r25 dock scenarios). So the views above never re-fit when a tool opens. BuildDock reads no binding.
- The status line priority: empty, follow notice, key hints of the running tool, hovered tile, locked reason, merge legend, next step.
  The key hints come from the `keyHints` binding. C# KeyHintRules reads the live binding of each ProxyAction, so a rebind shows.
  The line ends in `ViewToggles` (Slope colors, Mergeable buildings) in every state on the ok panel.
- Park mode: `setDrawRun("park", 1)` arms ParkPick in TrailStrokeToolSystem. A click on a groomed trail picks it (`parkTrail`).
  The Park chip in the trail rows of the Trails view stays as a second way in.
- The safety fence is hub-only. Its UIObject has no group, and the UIObjectOverrideGroup is gone. Name and CID are unchanged.
- The three snow sheds of r24 (kind `shed`) are one tile in Hazards. `hubRules.shedTileId` picks the id it launches: the running shed, then
  the last shed started (`hubState.shedLast$`), then 16 m. The dock's Width row has one chip for each shed that C# sends. A chip click
  launches that shed. A shed is a net, so C# sends no cost and the dock and tooltip show no cost rows.

## Why a footer

`cs2/ui` Panel renders `footer` in its own div outside the content Scrollable (`index.js@684600`, `@733600`). So the strip never
scrolls away. Its tiles never move under the mouse.

## Tabs and tiles

- The last tab used is the local value `hubState.buildTab$` (default: the tab the idle NEXT line points at). The tab follows the active
  tool. A tab shows only its own groups:
  - Lifts: stations + lines.
  - Runs: the four runs.
  - Buildings: the sign, every sent lodge tier as its own tile, the school and the patrol huts.

  Tabs only filter what is drawn, so every launch id, binding and trigger is unchanged. The one dot also shows on the tab that holds its
  tile.
- The family row under the tabs holds:
  - Lifts: the lift-type chips and the LIFT_TOOL toggle (`hubTriggers.liftLineToggle` -> `LiftLineToolSystem.TryActivate("hub")`).
  - Runs: the tree tool. Since 2026-10-24 there is no grading chip: the Cat track tile opens `CatTrackGradeToolSystem` through
    ApplyLaunch, contract 16. With quick runs, the row ends in Resort Planner, Delete cat tracks, Ski way and Slope colors. Slope
    colors is contract 59 (T253): `setSlopeOverlay` -> `SkiSlopeOverlaySystem.RequestSet`, the saved option of the toggle key (unbound by default).
  - Buildings: the group captions.

  The row is always drawn at one fixed height, so a tab switch never moves the tabs under the mouse. The toggles are ok-panel only
  (`FooterInfo.liftTool`). On a contract mismatch the strip reads core only.
- Tiles: ONE nowrap row. The tiles use `flex: 1 1 0; min-width: 0`. The flex-grow of each group = its drawn tile count, so all tiles are
  equal at any panel width and text scale (no text in tiles). A group none of whose items C# sent is not drawn. The lift types are
  alternatives (`hubRules.pickerSets`): the strip draws the three tiles of the chosen type. The choice is session state (`pick$`, a
  module-level local value, reset by a UI reload).
- Locked tiles are dimmed with a Lock glyph, not `disabled` (whether a disabled `<button>` gets mouse events in Gameface is unverified).
  A click shows the reason in line 2 and still sends `launch(id)`. C# refuses and logs "refused - locked" (`SkiResortHubUISystem`
  `ApplyLaunch`), so the click is never silent. The lodge tiers lock for Missing / Locked / NoSign.

## Status lines

The strip has TWO fixed lines (`div.buildStatusLine`, each ONE text node, 1.3 em of XS, nowrap + ellipsis). Each line has a fixed height,
never min-height, or the footer would grow and move the tiles under the mouse. The priority is: empty > hovered
tile > the "Now showing" notice > the active tile > the last locked click > idle (NEXT / NEXT2 by `ResortLive.nextStep`). Line 1 of a
tile is ONE `<LocText>` by `hubRules.line1Variant` on the kind of the item. Line 2: the locked reason, else the hint key from C#, else
the short hint.

"Now showing" notice: `OkFooter` remembers the `follow` value seen at mount. When C# moves it (an automatic area switch), "Now showing
<area>." holds line 1 for `FOLLOW_NOTICE_MS`. A second follow restarts the timer. Unmount clears it. Nothing runs per frame.

`BuildStrip` reads only the core `build` binding (and its own `pick$`), so it is also the footer of the contract-mismatch panel
(`MISMATCH_FOOTER`: no dot, idle "done": an empty footer). Everything else comes in through `info` (`FooterInfo`), built by `OkFooter` (a panel
file: `resorts$`, `selectedResort$`, `resortLive$`, `problems$`, `follow$`).

## Focus: every tile and picker chip is a Button with `focusKey={FOCUS_DISABLED}`

The Panel wraps its footer in a `FocusKeyOverride` whose `KeyFocusController` hosts ONE child (`index.js@684800`). `bp.registerChild`
`@578500` logs "Cannot register second focus key ... KeyFocusControllers can only host a single child". A Button registers itself by
default (`FOCUS_AUTO`, button.tsx `@629600`). `FOCUS_DISABLED` is what the vanilla close button passes (`focusKey:Ug`,
`index.js@686490`). `tools/check-bundle.js` rule R15 fails a focusable `cs2/ui` Button rendered into a Panel header or footer without it.

## Buildings tab rows and the merge toggle (contract 37, 2026-11-06)

The Buildings tab draws two tile rows. Each row has its caption row and is stretched over the strip. The first row holds the sign and the
five lodges. The second row holds the services (`BUILDING_ROW2_KINDS`: bus depot, school, patrol). One row of 12 (with the depot and a merge tile) cut the labels to
"A-f..." in game. On a six-column grid "Bus depot" was still cut, so the services row keeps its own, wider tiles. `harness/layout-check.js`
fails any Buildings tile label cut at text scale 1. Cost: the footer of the Buildings tab is about 117 rem taller than the footers of the other tabs at 1080.
So the content area is that much shorter there, and the tab row sits higher on that tab.

Under the rows, a full-width "Mergeable buildings" toggle fires `armMergeOverlay(!armed)`. The toggle is on the ok panel while the city
has a Welcome Sign (`FooterInfo.mergeTile`). It is not a C# build item and not a tile: it is a mode. Armed, it takes the selected look and carries the green / gray
legend with the outlined counts (`MergedFold.MergeLegend`). Its icon is the game's `Media/Game/Icons/BuildingUpgrade.svg` (rule R10).
Hovered, the status lines name it and say what can be merged. On the Lifts and Runs tabs the status lines carry the legend while armed and
nothing else is hovered or active.

## One strip shape on every tab (T246, 1.0.2)

The Corwen playtest found that the tabs "jump around". There were three causes. A click on the open tab closed the strip, and the view above
re-fitted. The tile width followed the tile count (Lifts 3 tiles of 129 px, Runs 2 of 196 px, Buildings 6 of 61 px at 1080). A locked
tile's reason line had no top margin, so the strip lost 5 rem.

The fix (Design A):

- A tab click shows that tab and never closes the strip (`hubRules.tabClick`). A chevron at the end of the tab row opens and closes it
  (`chevronClick`). It uses the fold glyphs. While a strip mode is engaged, a chevron click cancels it. Then the strip closes.
  `chevronCancel` picks the actions (T262): the lit tile's launch, or the tree, Quick runs or lift tool toggle. The merge overlay goes off.
  Before T262 the chevron was disabled then.
- Every tab pads its tile row to one slot count and one gap count (`hubRules.stripSlots`). The counts are the most tiles and the most
  group gaps of any tab or Buildings family. Empty slots go at the end of the last group. Missing gaps go at the row end as `.buildGap` (8 rem, the
  `.buildGroupNext` margin). So every tab spends the same rem on gaps, and a tile has one width (60 px at 1080, text scale 1).
- The status line carries the 5 rem top margin itself, so every tone has the same height.
- `footerShape$` is only open or closed. A tab change no longer re-fits the view above.

`harness/layout-check.js` measures the tile width, the slot count and the strip height on each tab. It fails when they differ. It also
fails when a click on the open tab closes the strip, or when the chevron does not close and reopen it.
