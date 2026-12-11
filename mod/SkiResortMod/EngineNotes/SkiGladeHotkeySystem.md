# SkiGladeHotkeySystem: why a separate polling system, how mod key actions are registered, and how conflicts drop them

Decompile baseline `Game.dll` 1.6.0f1.

## Why a separate system

The tool cannot poll its own toggle. `ToolBaseSystem.OnCreate` sets `Enabled = false` (`ToolBaseSystem.cs:310`), and
`ToolSystem.ToolUpdate` enables ONLY the active tool (`ToolSystem.cs:312-327`), so an inactive tool never ticks. This system runs at
`SystemUpdatePhase.UIUpdate`, driven by `UIUpdateSystem` in MainLoop (`SystemOrder.cs:67`, `UIUpdateSystem.cs:19`). It runs every frame,
paused or not (GameSimulation would stop while paused).

## Key bindings and actions

The keys are `ModSetting` `ProxyBinding`s (`Settings/SkiResortSettings.cs`). They become input actions in our own map only when
`Mod.OnLoad` calls `RegisterKeyBindings` (`ModSetting.cs:141-231`). `GetAction(name)` is `FindAction(id, name)` and returns null before
that (`ModSetting.cs:289-292`, `InputManager.cs:570-573`), so the system retries resolution at every load. Mod actions start DISABLED:
`shouldBeEnabled` reads a lazily created activator (`ProxyAction.cs:322-349`). A mod action is never built-in (`ModSetting.cs:181`),
so the setter does not throw. We enable each resolved action per game mode in `OnGameLoadingComplete`. The action is live in a loaded city. It is off in
the main menu and the editor, which UIUpdate also ticks. `WasPressedThisFrame` is the Unity source action's (`ProxyAction.cs:494-497`)
and is false while the action is disabled.

What each key does:

- toggle (default Ctrl+Shift+G): `tool.IsActive ? tool.Deactivate() : tool.TryActivate("hotkey")`.
- `GladeNextMode` (Alt+G): `tool.ToggleTarget` (run interior / tree line).
- `GladeNextVariant` (Shift+G): `tool.StepLevel` (tree density 1..8, wrap). The persisted action names are unchanged.
- The system forwards `GladeNextMode` and `GladeNextVariant` ONLY while the tool is active (never polled inside the tool: one press
  must not toggle twice). The tool writes the one log line per press.
- dump (default Ctrl+Alt+G): the system polls it BEFORE the toggle and the tool-active gate, in any tool:
  - area tool active -> `SkiRunDrawFeedbackSystem.DumpToLog()`.
  - glade tool active -> `SkiGladeToolSystem.DumpToLog()`.
  - otherwise both.

  UIUpdate precedes Rendering in MainLoop (`SystemOrder.cs:67-68`). So the feedback dump reads the PREVIOUS frame's readout with the cursor
  still on the map. A dev-tab button press loses the Temp.

Resolution is per action: the three glade actions arm together (they only make sense together) and the dump action arms on its own.
The ARMED line names each.

## Conflicts

A mod action always loses a key conflict to an enabled vanilla system/UI action. The game then disables the mod action
(`InputConflictResolution.cs:138-198`: system -> UI and mod, UI -> mod). Each pair goes through `InputManager.HasConflicts`, which calls
`ProxyBinding.ConflictsWith(x, y, checkUsage: false)` (`InputManager.cs:732-769`), and only for actions ENABLED at that moment. The
`State.enabled` -> `Apply` -> `ProxyAction.ApplyState` path (`InputConflictResolution.cs:14-24`, 37-40, `ProxyAction.cs:577-599`) flips the
source action's `enabled` (`ProxyAction.cs:303-307`). The game also masks keyboard mod actions while a text field has focus or an overlay
is up (`InputManager.GetMaskForControlScheme`, `InputManager.cs:644-652`, feeding the pre-resolved mask in `ProxyAction.UpdateState`,
`ProxyAction.cs:524-575`). The game never resolves two mods on the same key against each other, so both fire.

## Probe

The one-shot probe `ProbeDelayFrames` (120) after arming WARNs when an armed action is not live (`!action.enabled`, the runtime
truth), as QuickRunsHotkeySystem does. It runs under whatever tool is active then (normally the default tool) and refreshes the dev-tab
`StatusLine` with each action's state. A text field with focus or an overlay masks every keyboard mod action while it lasts
(`InputManager.cs:644-652`). So a WARN can also mean a masked keyboard at probe time.

Whether vanilla binds Ctrl/Shift/Alt+G anywhere is input-asset data: unverified (every live probe so far showed the G family live).

## Defensive contract

House pattern (`SkiRunOwnershipSystem`):
- "created" line.
- ARMED line per load.
- `m_Armed` / `m_Disabled` / `m_ErrorLogged` reset in `OnGameLoadingComplete`.
- One-shot "!!!" catch that disables the hotkeys until the next game load.
- Game mode only.
- `GameManager.isGameLoading` guard (`GameManager.cs:262-272`): UIUpdate keeps ticking while a save loads and the tool is mid-reset
  (`ToolSystem.PreDeserialize` forces the default tool, `ToolSystem.cs:610-614`).
- No per-frame allocation: strings are built only when a line is logged.
