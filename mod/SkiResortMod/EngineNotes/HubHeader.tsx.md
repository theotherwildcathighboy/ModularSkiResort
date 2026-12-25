# HubHeader.tsx: how the hub's title bar sits in the cs2/ui Panel (drag handle, title styles, focus keys)

The header is the title bar of the panel: the ski-area selector, or the plain title "Ski Resort" when there is no resort entry.

## The row

- The row is `‹ [name ▾] ›` and the words "Trail map". It has no "N / COUNT", because that would read like the pager's page count, and the list
  shows every area anyway. With one entry the arrows keep their space with `visibility: hidden`.
- "Trail map" opens and closes the trail map of the shown area (`trailMapOpen`, TrailMap.tsx). It is lit while the map is open.
- What the glyph buttons did: the pen is Rename and the pin is Show, both under the shown area in the list. The History view opens from the
  status line and from a row on the season page. The table of symbols is gone, because every tooltip with icon images carries its own key
  (iconKey.tsx).

## Design

- The name is a `cs2/ui` Button styled as the bold text of the panel (`.areaName`, no box until hover) between two arrows. A click
  toggles `hubState.areaListOpen$`, and the list is `AreaList` (AreaList.tsx). `HubPanel` draws it as an overlay at the top of the content. The
  overlay uses position absolute inside our body: no Portal, nothing for the title bar to clip, no drag guard needed. We dropped the vanilla
  Dropdown: its toggle drew a light box in the dark title bar with the light text of the panel on it.
- Arrows cycle the entries (`src/hub/resortData.ts`), wrapping. A click sends `selectResort(sign | Null)`. C# answers by pushing
  `selectedResort` (it may refuse, so the UI never assumes).
- The header is mounted only while the panel is open and the link is OK. On a mismatch only core bindings are read, and the panel renders
  `PlainTitle`.

## The list of ski areas (AreaList.tsx)

- The entries and their order are the arrows' (signs in the order of C#, Not linked last and only when it holds anything). A click on an entry
  sends `selectResort(entrySign(r))` and closes the list. The backdrop closes it too.
- Each area has its mark, its name, one sentence, its guests of the month and its net of the month. From two areas on, a line adds them up.
- The sentence is the worst fault (`overviewRules.areaFault`), else the status line's sentence. An area that misses a lift, a trail or a lodge
  and never had a guest says "Not open yet". `SkiResortStatsSystem` computes `ResortLive` for every sign in the same pass, so the numbers of an area that is
  not selected are as fresh as the selected one's. `liftRiders$` holds only the selected area. So for the others the list reads `liftsClosed` against
  `liftsComplete` to say Closed, and `ResortLive` for the night.
- Not linked: its trails and lodges, no guests, and its net (its upkeep).
- Rename opens `RenameField` in the row. Commit -> `rename(sign, text)` (C# trims, cuts to 64, writes `NameSystem.SetCustomName`). Closing the list
  while typing commits first (the field unmounts).
- The last row, "New ski area", starts the Welcome Sign tool (`launch("sign")`). The sign has no build tile. Its tooltip is the tooltip of the
  sign tile. The row shows while C# sends the sign item, and it is lit while that tool runs.
- The game's box is only as tall as the page under the overlay. So the body gets the height of the open list (`useBodyHeight`), at most the
  height the panel has (`fit.tsx bodyRoom`). Otherwise a short page draws a scroll bar beside the list.

## Where the header renders (installed 1.6.2f1 `index.js` / `index.css`)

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
