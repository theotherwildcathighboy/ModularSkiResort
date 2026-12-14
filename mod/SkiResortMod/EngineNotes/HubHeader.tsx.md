# HubHeader.tsx: how the hub's title bar sits in the cs2/ui Panel (drag handle, title styles, focus keys)

The header is the title bar of the panel: the ski-area selector, or the plain title "Ski Resort" when there is no resort entry.

## The row's buttons

- The row is `‹ [name ▾] › [pen] [fly]`. It has no "N / COUNT", because that would read like the pager's page count, and the list
  shows every area anyway.
- The area list ends with "New ski area", which places a Welcome Sign (`launch("sign")`). The sign has no build tile. The Start card
  keeps its own button.
- The Not linked entry has no sign, so its pen and fly buttons keep their space with `visibility: hidden`. The arrows also keep their
  space when there is only one area.
- The map button (the game's MapTile glyph) opens and closes the trail map of the shown area (`trailMapOpen`, TrailMap.tsx).
- The History button (our HistoryGlyph.svg, three bars on a baseline) opens the History view. The History view has no view tile,
  because seven tiles cut their captions at text scale 1.25. The button is lit while the view shows (`.headerButtonOn`, the look of the
  shown tile). A click on the lit button goes back to the view that it left (`historyBack$`). It closes the Today card like a tile does.
- The row ends with the icon legend: an Info glyph that looks and hovers like the header buttons. Its tooltip is the symbol table
  "Symbols" (iconText.tsx `IconLegend`). Every tooltip with icon images also carries its own key (iconKey.tsx).

## Design

- The name is a `cs2/ui` Button styled as the bold text of the panel (`.areaName`, no box until hover) between two arrows. A click
  toggles `hubState.areaListOpen$`, and the list is `AreaList`. `HubPanel` draws it as an overlay at the top of the content. The overlay uses position
  absolute inside our body: no Portal, nothing for the title bar to clip, no drag guard needed. We dropped the vanilla Dropdown: its
  toggle drew a light box in the dark title bar with the light text of the panel on it.
- Arrows cycle the entries (`src/hub/resortData.ts`), wrapping. With one entry they are inactive (dimmed), never hidden. A click sends
  `selectResort(sign | Null)`. C# answers by pushing `selectedResort` (it may refuse, so the UI never assumes).
- The list shows the same entries in the same order (signs in the order of C#, Not linked last and only when it holds anything). Each
  entry shows "name" + "N runs · N lodges" (`hubRules.resortCountsVariant` / `resortListCounts`). Picking sends
  `selectResort(entrySign(r))` and closes the list. The backdrop closes it. The last row, "New ski area", starts the Welcome Sign tool.
  Its tooltip is the tooltip of the sign tile. The row shows while C# sends the sign item, and it is lit while that tool runs.
- Rename: pen -> `RenameField` in the place of the selector. Commit -> `rename(sign, text)` (C# trims, cuts to 64, writes
  `NameSystem.SetCustomName`). Switching resort while typing commits first (the field unmounts).
- The header is mounted only while the panel is open and the link is OK. It subscribes `resorts$` and `selectedResort$` (on a mismatch
  only core bindings are read, and the panel renders `PlainTitle`).

## Where this renders (installed 1.6.2f1 `index.js` / `index.css`)

- `cs2/ui` Panel (`uS`, `index.js@733600`) wraps `header` in `PanelTitleBar` (`IE`, `@686490`): `div.titleBar > [div.iconSpace]
  [div.title > OUR ROOT] [close IconButton]`. A draggable panel clones the whole title bar with a drag `onMouseDown` (`Bj`, `@719900`).
  So every button here stops mousedown like the vanilla close button (`@686490`). The caption and "N / COUNT" do not stop it: the panel
  still drags from them.
- `.title` (`index.css@57050` / `@55900`): flex:1, centered, uppercase, max-height 2.4em with `coh-font-fit-mode: shrink`. Our root
  therefore sets `text-transform: none`, `flex: 1 1 0; min-width: 0` and its own fixed row height (`hub.module.scss` `.switcher`), so the
  fit-shrink has nothing to shrink.
- `Button variant="icon"` + `src` renders the vanilla IconButton (`$b`, variant table `@712900`, IconButton `@633990`), the same
  component that the close button uses. `tinted` draws the glyph as a mask in `--iconColor` (TintedIcon `@633525`).
- Focus: every button passes `focusKey={FOCUS_DISABLED}`, like the close button (`$b` with `focusKey:Ug`, `@686490`). The Panel wraps
  its header in a `FocusKeyOverride` whose `KeyFocusController` hosts one child (`@684800` `Tp`, `registerChild` `@578500`). A Button
  registers itself by default (`FOCUS_AUTO`, `@629600`). Without `FOCUS_DISABLED`, the buttons logged "Cannot register second focus
  key" errors to UI.log on every open and close. Mouse clicks are untouched. Keyboard / gamepad focus on these buttons is lost.
  `tools/check-bundle.js` rule R15 enforces it.
