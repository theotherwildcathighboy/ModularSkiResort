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

## Families, the lift type and Merge

- `hubRules.BUILD_FAMILIES`: Lifts, Trails, Lodges, Services, Safety, in ONE row of 5. `stripSlots` is the most tiles of any family,
  at least 6 (Lodges: five tiers and Merge).
- Lifts: Base, Top and Lift line of ONE lift type (`hubRules.liftTileType`). The order is: the type of the lit lift item, then the type
  the player started last (`hubState.liftTypeLast$`, UI-local), then the first complete type.
- The dock's Type row (`BuildDock.typeCell`) has one chip per complete type. A chip starts the same role (base, top or line) in that type
  (`hubRules.liftItemOfType`). The lit chip does nothing. A start of the active item stops its tool.
- While the lift tool has a base (`hubRules.liftTypeLocked`: PickTop, Edit and the build steps), the other chips are disabled.
  `LiftLineToolSystem.TryActivate` with another type drops the line in progress.
- The lift tool opened by its key has no preset type (`PresetType` null, no lit tile). The `liftLine` binding sends `type`
  (`LiftLineTypeRule.ShownTypeId`: the base station's type once a line starts, else the preset, else ""). `hubRules.liftTypeChip`
  lights that chip, and the Lifts tiles show that type. Before the first station no chip is lit. The tool then takes any station.
- Safety: Patrol hut, Patrol HQ, the ONE snow shed tile, Fence, Signs. Its card is the Patrol HQ card (`FAMILY_GLYPH` is empty).
- Trails: Trail, Cat track, Trees, Planner. There is no Bowl tile. Bowl is a Mode chip of the trail tool, like Park. The Trail tile is lit
  in every mode. It is the dock's tile in the bowl mode.
- Lodges: the five tiers and the Merge tool tile. Merge arms the merge overlay (`armMergeOverlay`). It is a tool (`dockTool` "merge",
  last in priority, `dockFamily` lodges, an empty dock). The status line shows the legend while the overlay is armed.
- These disarm Merge: `closeCancel`, a tile or tool tile that starts another tool, the family click, Escape and a right click in
  the world. Escape and the right click are C# (SkiMergeOverlaySystem, MergeRules.RightClickDisarms). A right drag turns the camera and
  keeps the overlay. Arming Merge ends the running tool.
- The sign has no tile (`familyOfKind("sign")` null). The area list's "New ski area" row (HubHeader.tsx AreaList) and the Start card
  start it. `dotItem` returns null without a sign.
- `ViewToggles` holds Slope colors only.

## The tool dock and the status row

- `FamilyGrid` (BuildStrip.tsx): a family with no tile is drawn disabled (`famButtonEmpty`). A click on the open family closes the
  build half (`familyClick`). With a tool on, `closeCancel` ends the tool first.
- The tool tiles map to existing triggers (gladeToggle, quickRunsToggle, armMergeOverlay, the sign tool). They are drawn on the ok panel
  only.
- A running tool (`dockTool`) shows `Dock` (BuildDock.tsx) in its family in place of the tile row. The dock holds the tile of the tool,
  then labeled rows (`dockCells`). `dockLayout` keeps at most two rows. The rest goes behind More options. The dock has the height of
  the tile row (harness dock scenarios). So the views above never re-fit when a tool opens. BuildDock reads no binding.
- The status line priority: empty, follow notice, key hints of the running tool, hovered tile, locked reason, merge legend, next step.
  The key hints come from the `keyHints` binding. C# KeyHintRules reads the live binding of each ProxyAction, so a rebind shows.
  The line ends in `ViewToggles` in every state on the ok panel.
- Park mode: `setDrawRun("park", 1)` arms ParkPick in TrailStrokeToolSystem. A click on a groomed trail picks it (`parkTrail`).
  The Park chip in the trail rows of the Trails view stays as a second way in.
- The safety fence is hub-only. Its UIObject has no group, and it has no UIObjectOverrideGroup. Name and CID are the shipped ones.
- The three snow sheds (kind `shed`) are one tile in Safety. `hubRules.shedTileId` picks the id it launches: the running shed, then
  the last shed started (`hubState.shedLast$`), then 16 m. The dock's Width row has one chip for each shed that C# sends. A chip click
  launches that shed. A shed is a net, so C# sends no cost and the dock and tooltip show no cost rows.

## Why a footer

`cs2/ui` Panel renders `footer` in its own div outside the content Scrollable (`index.js@684600`, `@733600`). So the strip never
scrolls away. Its tiles never move under the mouse.

## Locked tiles

Locked tiles are dimmed with a Lock glyph, not `disabled` (whether a disabled `<button>` gets mouse events in Gameface is unverified).
A click shows the reason in the status row and still sends `launch(id)`. C# refuses and logs "refused - locked" (`SkiResortHubUISystem`
`ApplyLaunch`), so the click is never silent. The lodge tiers lock for Missing / Locked / NoSign.

## The follow notice and the mismatch footer

"Now showing" notice: `OkFooter` remembers the `follow` value seen at mount. When C# moves it (an automatic area switch), "Now showing
<area>." holds the status row for `FOLLOW_NOTICE_MS`. A second follow restarts the timer. Unmount clears it. Nothing runs per frame.

`BuildStrip` reads only the core `build` binding (and local values), so it is also the footer of the contract-mismatch panel
(`MISMATCH_FOOTER`: no dot, idle "done": an empty footer). Everything else comes in through `info` (`FooterInfo`), built by `OkFooter` (a panel
file: `resorts$`, `selectedResort$`, `resortLive$`, `problems$`, `follow$`).

## Focus: every tile and chip is a Button with `focusKey={FOCUS_DISABLED}`

The Panel wraps its footer in a `FocusKeyOverride` whose `KeyFocusController` hosts ONE child (`index.js@684800`). `bp.registerChild`
`@578500` logs "Cannot register second focus key ... KeyFocusControllers can only host a single child". A Button registers itself by
default (`FOCUS_AUTO`, button.tsx `@629600`). `FOCUS_DISABLED` is what the vanilla close button passes (`focusKey:Ug`,
`index.js@686490`). `tools/check-bundle.js` rule R15 fails a focusable `cs2/ui` Button rendered into a Panel header or footer without it.

## One shape

- Every family pads its tile row to `hubRules.stripSlots` slots. Empty slots go at the end, so a tile has one width in every family.
- The status line carries its top margin itself, so every tone has the same height.
- `footerShape$` is only open or closed. A family change does not re-fit the view above.

`harness/layout-check.js` measures the tile width, the slot count and the strip height. It fails when they differ.
