# SkiWorldPickSystem: a click on a skier, a lift rider or a trail

A plain left click with the default tool picks, only when no vanilla object is under the
cursor. Vanilla selection always wins. Pure rules: `WorldPickRules.cs` (tests/LiftBatch WP-*). Hub side:
`SkiResortHubUISystem.WorldPick.cs`. Reads: `SkiCarrierSystem.Pick.cs` (the slopes), `SkiRiderSystem.Pick.cs` (lines, lifts, decks). Bridge op: `worldpick` (tools/testbridge).

## Why vanilla never hits these

- A rider in custody left the moving search tree (`LeaveWalkPlace`). Vanilla hits moving objects only through that tree
  (Game.Common/RaycastSystem.cs:983-1030) and vehicle passengers only through a `Passenger` buffer (Game.Objects/RaycastJobs.cs:1131-1195).
  Our carriers have none.
- Riders in the tree (500) cost 1.4 ms per tick (SPIKE-RESULTS Problem 4), so the pick is our own, on a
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
- The ray: `ToolRaycastSystem.CalculateRaycastLine` (the tool raycast's own line). Its direction gives the cursor on the screen.
- Terrain: a march in steps of 0.4 x the height over the terrain (2-64 m), 16 bisections, at most 2048 steps.
- A 63 degree ridge is not tunneled (WP-6).
- Skiers on the slopes: `SkiCarrierSystem.SkiersForPick`. At the top of the lift `SkiRiderSystem.HandOff` takes a rider out of its
  table. `VisibleBodies` never has one. The 1.1 versions read only that table: no skier on a slope could be clicked.
- Everyone else in custody: `SkiRiderSystem.VisibleBodies` (on a chair or cabin, held, in line, on a deck seat).
- Hidden ones (Unspawned) and ones the game does not draw (`CullingInfo.m_CullingIndex` 0) are left out.
- The distance counts on the screen, in shares of the view height. At 1080p it is 22 px for a skier on a slope, 12 px for the others.
- The radius shrinks to 5 px while the body is under 6 px tall. So a trail stays clickable from far away.
- A skier counts along its path: from its place 0.35 s ago to its place in 0.1 s, in real time. The move job keeps one place per 0.1 s.
- On the drawn body: the nearest to the camera wins. Else the smallest distance. The sight line to the chest must be free of terrain.
- A building corner in front does not hide a cim beside the cursor. A click on the building itself is vanilla's.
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
