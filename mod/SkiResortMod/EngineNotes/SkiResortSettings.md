# SkiResortSettings: option design, density polling and key-binding plumbing

Options live under Options > Modular Ski Resort. The mod has its own entry in the Options list, with six tabs. Never rename a property name, because the game persists the names (labels may change). The `Default*` constants are the
one copy of each default: `SetDefaults` and every null-settings fallback use them. Each property names its readers. Systems read
through `Mod.Settings?.X ?? DefaultX` (or a clamped `*Of` reader) because `Mod.Settings` is null before `OnLoad` and after
`OnDispose`.

## Shown, advanced, hidden

Decompile 1.7.0f1. tests/ResortBatch SettingsPageTests (OP-1 to OP-5) holds the table of every property. A new property needs a row there.

- Shown: 30 values. Each one is a choice that a normal player makes, or a place where a support answer sends players.
- Advanced (`SettingsUIAdvanced`): 23 values that a hub text names, that work around a problem, or that few players change.
  - The Show Advanced button works on a mod page. `AutomaticSettings.IsAdvanced` (:405-411) reads the attribute of any setting. The UI draws
    the button when a visible option of the open page is advanced, also for a mod (options-screen, `isAdvanced&&e.isVisible`).
  - The button's state is one flag for all pages. The game does not save it.
- Hidden (`SettingsUIHidden`): 4 values with a control in the hub or a tool, and 6 legacy ones. A value that still acts is never hidden
  without such a control. `FillSettingsPage` skips them (:1027). Nothing else reads the attribute, so the
  file still stores and loads them, and the systems still read them.
  - The way back is the reset button, and its text says so.
  - "Copy diagnostics" compares every option with `Mod.DefaultSettings`, so a bug report names a changed hidden value.
- An option that nothing reads can go. The game's loader skips a key without a member of that name (`Colossal.Json.JSON.DecodeObject`,
  `TryGetDecodableMember`), and the writer walks the members of the type only (`DiffUtility.DiffObject`, `DiffWithPersistent`). So an old
  file loads, and the key leaves it at the next save. The list of such keys is `Dropped` in tests/ResortBatch/SettingsPageTests.cs.
- A tab without a visible row is not drawn. Tab order: `SettingsUITabOrder`. Rows of a group follow the declaration order.
- A disable condition refreshes live on a mod page. `WidgetBindings` updates each widget of the open page every frame, and
  `Widget.UpdateBase` (:91-109) calls the condition each time.

## Run outline

`RunOutlineSize` is only the thickness of the overlay `SkiRunOutlineSystem` draws over a run while it is drawn, edited or
bulldozed. The row shows only in a city with a run of version 1.0 (`RunOutlineHidden`). It does not touch `AreaGeometryData.m_SnapDistance`, so snapping (0.75 m) and the minimum corner distance (0.375 m) are
the game's.


## Ski days

The Default / Min / Max constants alias those of `SkiDayRules` (one source). tests/ResortBatch links `SkiDayRules.cs`, not this file.
`SkiDayReachKm` uses unit "integer" with "(km)" in the label (Game.UI/Unit.cs:5) because "length" would read meters.
`SkiDayRules.ClampKnobs` is a second, defensive clamp. Lodge spend constants alias `SkiCatalog.LodgeSpend`.

## Automatic lift ticket (1.2)

`LiftTicketAutomatic` (default on): an area without its own ticket asks `SkiMoneyRules.AutoTicket` of its attraction with everything open.
It is a switch of its own because 0 in `LiftTicketPrice` means "tickets off". The price row shows only while the switch is off.
`Mod.MigrateSettings` sets the switch once, while the hidden flag `LiftTicketMigrated` is false: on at a stored price of 100, off at any
other. An untouched 100 was never in the file, so a 100 set on purpose becomes automatic too.

## Season pass price (1.0.2)

`SeasonPassPrice` is a money slider: 0..3,000, step 20, default 0 = automatic (`SkiMoneyRules.PassPrice*`). It replaced the
`SeasonPassMultiplier` slider (2..10 times the lift ticket). The old property stays, hidden (`SettingsUIHidden`) and never renamed. So
an old options file still reads.

`Mod.MigrateSettings` moves the value once. While the hidden flag `SeasonPassPriceMigrated` is false, it sets `SeasonPassPrice =
PassPriceFromMultiplier(multiplier, LiftTicketPrice)`. With tickets off it uses the default ticket 100. An untouched multiplier (4)
gives 0, the automatic price. Then it sets the flag and saves.

The old default was 400. The options file stores only values that differ from the default (next section). So an untouched 400 was never
stored and reads 0 now. A 400 chosen on purpose was not stored either, so it cannot be told apart. Every other stored price stays.

## Lodge spend per guest (1.1.1)

The default went from 30 to 80 and the tier multipliers from 1 / 1.5 / 3 to 1 / 1.25 / 1.75. The options file stores only values that differ
from the defaults (next section). So a player who never moved the slider reads 80 without any move. A value the player had set gets +50
once (`SkiMoneyRules.LodgeSpendFromOldScale`, hidden flag `LodgeSpendMigrated`). A stored 80 stays 80: it equals the new default.
Up to an old value of 70 no lodge tier earns less than before. Above it a summit or grand lodge earns a little less (100: 300 to 263).

## Deleting a property

A property may be deleted, for example a dead developer switch. An options file that still holds its key loads:
- The game's settings load writes the file into the object with `JSON.WriteInto`. A try / catch wraps each fragment
  (Colossal.IO.AssetDatabase/AssetDatabase.cs:613-641, 1.6.2f1 Colossal decompile).
- The decoder skips a key with no field or writable property of that name (Colossal.Json/JSON.cs:624-645 and
  `TryGetDecodableMember` :655-683, Colossal.Core.dll 1.7.0f1).
- The file is saved as a diff against the defaults (`DiffUtility.DiffWithPersistent`, SettingAsset.cs:223). So a switch left at its
  default was never written.

A renamed property loses its value the same way. That is why names never change.

- `SetDefaults` sets the flag false. The constructor calls it before the file loads, so a file without the key migrates.
- The Reset button sets the flag true after `SetDefaults`. A reset already holds the new default. With a false flag, the next start
  would overwrite a pass price set after the reset with 4 x the ticket.
- The save holds no multiplier and no pass price setting. `SkiSeasonPass` stores the season key, the price paid and the flags. So
  saves are unaffected.

## Key bindings

Key bindings are plain `ModSetting` members (no `UIInputActionCollection`, no reflection).

- `ModSetting` discovers only public get+set properties typed `ProxyBinding` (ModSetting.cs:32-34). Its constructor generates each
  default binding from the `[SettingsUIKeyboardBinding]` attribute (ModSetting.cs:43, 56-64, action name =
  `attribute.actionName ?? property name`, :78, SettingsUIKeyboardBindingAttribute.cs:41, 119-136, ctor :153-160). So `SetDefaults`
  must not assign them, because that would replace the generated binding with an empty `default(ProxyBinding)`.
- The class-level `[SettingsUIKeyboardAction(name)]` gives the keyboard composite of each action the default usages
  (SettingsUIKeyboardActionAttribute.cs:9, SettingsUIInputActionAttribute.cs:41-51, read by `RegisterKeyBindings` at
  ModSetting.cs:150-153, 183-192). Without it the composite carries no usages (ModSetting.cs:195-197) and the options row never
  shows a conflict warning.
- The actions only exist once `Mod.OnLoad` has called `RegisterKeyBindings()` (ModSetting.cs:141-231). Before that, `GetAction`
  returns null (:289-292). Mod actions start disabled (ProxyAction.cs:322-349). `SkiGladeHotkeySystem` enables them per mode.
- The Options conflict triangle and the runtime conflict pass use different rules:
  - The triangle: same key and at least one shared usage bit. Code: ProxyBinding.cs:414-455 and :694 (checkUsage true), Usages.TestAny.
  - The runtime pass: same key only. Usages do not count (InputManager.cs:760, checkUsage false).
  - With the default usages, Enter (BuildLiftLine) showed the triangle in the owner's playset. Enter still worked in our tools, because no
    enabled action on Enter competes while they are open. Fix (2026-11-07): BuildLiftLine carries its own usage, SkiResortSettings.BuildUsage.
    The triangle goes, and the key stays Enter. A custom name gets its own bit (Usages.AddOrGetUsage). The other actions keep the
    default usages, so a real clash on a global toggle still shows the triangle.
- A mod action always loses to an enabled vanilla system/UI action and is silently disabled (InputConflictResolution.cs:118-190,
  mods are never built-in, ModSetting.cs:181). Defaults therefore avoid camera keys. Whether vanilla binds Ctrl/Shift/Alt+G is
  input-asset data, not code (unverified). The conflict triangle of the options row answers it in the field.

### Default chords

- Glade toggle is Ctrl+Shift+G (plain Ctrl+G showed a conflict marker: Move It `Key_TB_TerrainHeight` and Merts ToolBox
  `OpenGridTool` both default to Ctrl+G, T214 audit). A saved rebind survives.
- A changed default reaches players who never rebound the key. The settings file keeps only the fields that differ from a fresh
  defaults object (AssetDatabase.cs:613-666, Setting.cs:151-155, DiffUtility, GameManager.cs:83 cleanupSettings, 1.6.2f1 decompile).
  Exception 1: a binding once written stays in the file with its full value, also after a reset to default. Exception 2: a partial
  rebind stores only the changed field. A key-only rebind thus keeps the modifiers of the new default. So a new default stays in the
  same modifier family.
- `DumpDiagnostics` is Ctrl+Alt+G. Every live probe logged ctrl/shift/alt+G all live, so no vanilla binding on G disallows
  modifiers (`PathEquals` uses the path-only comparer when either side disallows them, ProxyBinding.cs:822-825, and the runtime pass,
  InputConflictResolution.cs:148-182, disables the losing mod action).
- Ctrl+Alt+G vs our Alt+G: an Allow-modifiers composite gets a prohibition processor for every supported modifier the binding does
  not use (InputManager.cs:2104-2112). So Alt+G should not fire on Ctrl+Alt+G (Unity-side behavior unverified).
- Ctrl+Shift+D was rejected: D is vanilla's camera-right key and a press would pan the camera off the run being dumped.
- Ski way (`CatTrackSkiWay`) was Ctrl+Shift+J (T214). r247 dropped it with Ctrl+Shift+K and D. The Ski way is a check of the Cat track mode. 1.0.0 shipped Ctrl+Shift+N. In the field (2026-11-15) that chord opened
  Node Controller, and the installed Node Controller declares Ctrl+N. So a mod key can fire on a chord with one more modifier, against
  what the prohibition processors suggest. A default must therefore avoid its letter in every modifier family. J is the only letter
  with no binding among vanilla and the audited mods (docs/research/post-release-round1/T214-keys.md, private).
  Ctrl+Shift+W showed the triangle in the integration build: Write Everywhere (BelzontWE) `EnableTool` defaults to Ctrl+Shift+W.
- Hub (`ToggleHub`) is Ctrl+Shift+J since 1.2. City Stats holds Ctrl+Shift+S. J is free since the Ski way key is gone. Game 1.7.0f1 still binds no J.
- Trail tool (`ToggleTrailTool`) is Ctrl+Shift+T since r25 (1.1, owner pick 2026-12-07). Before r25 it had no default key. Vanilla binds T
  only as the plain camera tilt (Rotate Up, a with-modifiers composite, 1.7.0f1). So the exact-chord match does not flag it. It breaks the
  strict letter rule above: Traffic and Toggleable Overlays use Ctrl+T, Network Tools Shift+T. Watch the field for a cross-fire like the
  Node Controller one. The fallback is a rebind. The hub's key hints show the key the player bound (KeyHintRules).

### Default-chord audit (2026-11-14, game 1.6.4f1)

- Vanilla keyboard defaults come from the `Input/InputActions` asset (InputManager.cs:1315) in `Cities2_Data/resources.assets`.
  Read the binding strings there (`<Keyboard>/...` paths with their part and action names). Vanilla keyboard chords:
  - Shift+W/A/S/D: Move Fast.
  - Shift+Q/E: fast rotate.
  - Ctrl+R/D/E/L/F/A: the selected-object actions (Relocate, Delete, Emptying, Lot Edit, Follow Citizen, Active).
  - Everything else is a plain key.
- Every visible vanilla keyboard composite allows modifiers. The ones that disallow modifiers are hidden and carry usage 0, and the only
  visible ones are the mouse buttons. So a vanilla triangle needs the exact same chord (PathEquals, ProxyBinding.cs:822-825). Plain W
  or Shift+W does not flag Ctrl+Shift+W. Every Ski Resort default is free of vanilla.
- The installed code mods' defaults were read from their `[SettingsUIKeyboardBinding]` blobs (Cecil, 25 mods). There is no clash with
  Ctrl+Shift+G/L/K/D/N/Q, Shift+G, Alt+G or Ctrl+Alt+G. Taken chords to avoid:
  - Write Everywhere: Ctrl+Shift+W.
  - City Stats: Ctrl+Shift+S.
  - Move It: Ctrl+Shift+Z.
  - Placemaker: Ctrl+Shift+A and Ctrl+Shift+Z.
  - Parking Lot Tool and Platter: Ctrl+Shift+P.
  - Enter is shared with Network Tools and Placemaker. BuildLiftLine's own usage keeps its row clean.

`QuickRunsEnabled` (Building tab, default ON since T193 / DECISIONS 659; OFF from 443 to then, `DefaultQuickRunsEnabled`) controls the Resort Planner tool (code name Quick runs). When it is off, the tool cannot open, its hotkey is inert, and the hub chip is grayed with the reason (QuickRunsToolSystem.OptionOn). The key binding is ToggleQuickRunsTool, default Ctrl+Shift+Q.
