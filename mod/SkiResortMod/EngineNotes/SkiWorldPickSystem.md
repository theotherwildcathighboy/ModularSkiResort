# SkiWorldPickSystem: a click on a skiing cim or a trail

A plain left click with the default tool picks, only when no vanilla object is under the
cursor. Vanilla selection always wins. Pure rules: `WorldPickRules.cs` (tests/LiftBatch WP-1..WP-10). Hub side:
`SkiResortHubUISystem.WorldPick.cs`. Rider read: `SkiRiderSystem.Pick.cs`. Bridge op: `worldpick` (tools/testbridge).

## Why vanilla never hits these

- A rider in custody left the moving search tree (`LeaveWalkPlace`). Vanilla hits moving objects only through that tree
  (Game.Common/RaycastSystem.cs:983-1030) and vehicle passengers only through a `Passenger` buffer (Game.Objects/RaycastJobs.cs:1131-1195).
  Our carriers have none. Keeping 500 riders in the tree cost 1.4 ms per tick (SPIKE-RESULTS Problem 4), so the pick is our own, on a
  click only.
- A trail is a prefab-less entity without Area or geometry (SkiTrail.cs), and the ribbon is a GameObject. The default tool does not ask
  for the terrain either (DefaultToolSystem.InitializeRaycast, 1.7.0f1:798-822: Terrain only with debugLandValue).

## Order in the frame (decompile 1.7.0f1)

- MainLoop: `ToolSystem` (PreTool, ToolUpdate, PostTool, ToolSystem.cs:251-257) runs before `UIUpdateSystem` (SystemOrder.cs:58, :67).
- `DefaultToolSystem.OnUpdate` (ToolUpdate): in State.Default a press calls `Apply` -> `SelectTempEntity` (DefaultToolSystem.cs:905,
  :946-956). With no Temp (nothing hovered), it sets `ToolSystem.selected = Null` (:1104-1108). With a hovered object, it sets that object.
- The job is completed on the spot (`jobHandle.Complete()`), so the answer stands when ToolUpdate ends. It selects on the PRESS.
- This system runs at PostTool. `ToolSystem.selected != Null` means vanilla selected something, and we do nothing.
- A cim written with `SelectedInfoUISystem.SetSelection` (= `ToolSystem.selected`, :519-525) reaches `SelectedInfoUISystem.OnUpdate`
  (UIUpdate, SystemOrder.cs:1023) the same frame. Nothing clears it: the default tool clears only on a press.
- `SelectedInfoUISystem.selectedEntity` read at PostTool is the panel of the previous frame: what the player saw before the click.

## The click

- The click is `Mouse.current.leftButton.wasPressedThisFrame`. The default tool's apply is the "Mouse Apply" action while nothing is
  hovered (DefaultToolSystem.cs:741).
- Its binding lives in the input asset, not the decompile. UNVERIFIED that it can be rebound. The left button is read directly (the
  SkiMergeOverlaySystem idiom). No gamepad pick.
- Gate: the default tool is active, and `ToolRaycastSystem.raycastFlags` has no DebugDisable or UIDisable (the default tool's own gate,
  :903). UIDisable mirrors `InputManager.controlOverWorld` (ToolRaycastSystem.cs:105-112). Game mode only.
- Photo mode: the game closes its "Tool" action map there (PhotoModeUISystem.cs:115, :158) and behind every blocking panel
  (GamePanelUISystem.cs:93). Its own tool gets no click then. We read the mouse directly, so `ToolInputOpen` asks for that map on a press.
- Without that check a click on a skier closes photo mode: GamePanelUISystem closes its panel on any selection (NeedsClear).
- FreeCameraDisable (photo mode with the interface hidden, PhotoModeUISystem.cs:171, :192) counts as "not over the world" too.
- The ray: `ToolRaycastSystem.CalculateRaycastLine` (the tool raycast's own line), tan(fov / 2) as RaycastSystem.PerformRaycast.
- Terrain: a march in steps of 0.4 x the height over the terrain (2-64 m), 16 bisections, at most 2048 steps.
- A 63 degree ridge is not tunneled (WP-6). The terrain hit + 1.5 m limits the cim pick (never a cim behind a hill).
- Cims: `SkiRiderSystem.VisibleBodies` gives every custody rider whose body lives without Unspawned. That is skiing, on a chair or
  cabin, held, in line, or on a deck seat. A hidden one on the way or inside is left out.
- The pose is `SkiRiderSystem.Compose` (vehicle Transform x Relative). A 1.8 x 0.4 m capsule goes up the pose.
- Far away, the capsule grows to 1 % of the half view height (vanilla's lane pick share), about 5 px.
- A ray through a capsule: the nearest wins. Else, in tolerance: the smallest miss wins.
- Trails: every catalog row's outline (trails, cat tracks, bowls, 1.0.x run areas), the smallest area holding the terrain point.
- Priority (`WorldPickRules.Decide`): vanilla, cim, trail. An empty click while an info panel was open only closes it (vanilla): no hub.
- Cim: `SetSelection(body)`, `selectedIndex = -1`, the vanilla citizen sound (`CitizenUtils.GetCitizenSelectedSound`, as
  DefaultToolSystem.PlaySelectedSound :880-897). The citizen panel and its follow button work as for the hub's rider-name click.
- Trail: `SkiResortHubUISystem.QueueWorldPick`, applied at UIUpdate the same frame. It selects the run's gate as a user selection,
  opens the hub and adds 1 to the `worldPick` seq.
- HubRoot -> hubState.applyWorldPick: Trails view, that trail focused, the Today / Sync cards and the overlays closed. No focusRun, so
  the camera stays.
- HubPanel keeps a focus whose run runs$ does not hold yet (runs$ is pushed only while the panel is open).

## Hover

- No hover highlight on a cim. Vanilla's hover is a Temp copy made by CreateDefinitionsJob. On a custody rider it would be a creature
  the custody core does not know.
- A trail: while `SkiResortHubUISystem.PisteMapVisible` (hub open, piste map on) and the default tool is active over the world, the
  shown area's trail under the cursor becomes `SetWorldHover`.
- `HoveredRun` gives it to the piste map after a hub row hover. The piste map draws it twice as wide (its own hover emphasis).
- It is tested again only when the camera ray or the catalog revision moved.

## After the click

- The selection is the creature. `SelectedInfoUISystem.FilterSelection` shows its citizen, resident or tourist alike.
- The rider keeps the same creature on the slope, in line, on the lift and at a lodge. The panel and the follow camera stay.
- When the creature is removed (at home, or out of the city), `Game.Tools.SelectedUpdateSystem` selects its citizen.
- PostTool runs in a paused game too. The pose is the one of the last drawn frame.

## Cost and logs

- Per frame with no click and no piste map: two bool reads, a flags test and a mouse read.
- A click: one terrain march (tens to a few hundred height samples), one pass over the riders (composed poses), one over the outlines.
- `Pick [slow]` once per load over 2 ms. Counters: `StateText` (bridge `worldpick state`).
- Lines: ARMED per load. `Pick [cim]` per cim pick. `Hub [pick]` per trail pick.
- Also the first empty click of a load (`Pick [none]`, why) and the first world hover (`Pick [hover]`).
- An EXCEPTION disables the system for the load.
