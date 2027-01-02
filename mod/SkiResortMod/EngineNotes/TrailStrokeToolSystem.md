# TrailStrokeToolSystem: what the trail tool does

The trail tool draws a trail with a brush stroke. It then edits the trail section by section with handles. It is our own prefab-less `ToolBaseSystem`. It never writes the terrain (gate TRAILTERRAIN).

## Why the tool cannot write the terrain

The tool follows the skeleton of `LiftLineToolSystem`: a terrain raycast for the cursor, our own samples and
our own overlay. Nothing in its path can write the terrain. It has no terrain tool and no terraforming prefab or data. It has no brush
entity and no creation definition (preflight TRAILTERRAIN). A guard around the vanilla terrain tool would depend on vanilla defaults and
initialization order, so that path does not exist.

## Input and effects

- **Draw.** While the left button is down, each frame's move of the terrain hit is sampled every width x 0.25 m (`TrailRules.AddSegment`: x, z, width). On release the samples become a shape (`TrailRules.Smooth`). It is built in the same update (`TrailStrokeToolSystem.Direct.cs`, EngineNotes/TrailStrokeToolSystem.Direct.md). With "Build on release" off it becomes the pending trail.
- **Pending trail** (`TrailStrokeToolSystem.Pending.cs`, pure part `TrailPendingRules.cs`), with "Build on release" off. The pending trail has the handles of a built trail and the same edit rules (`TrailEditRules`). A split or a section cut can make two pieces. Each edit is one Ctrl+Z step. Ctrl+Z with no step left discards the stroke. The next Ctrl+Z undoes built trails. A stroke that meets an end of a pending piece joins it (`TrailStrokeJoinRules`). Else it is one more piece. One Ctrl+Z takes back one stroke. A click that draws nothing keeps it. A right click takes one stroke or edit back. Create is the dock's cell or the Build key (Enter by default). It sends each piece to `TrailSystem.RequestCreate`. That system handles the fee, the money, the trees, the sign link and the name. Create is off while a piece is refused or the city cannot pay the total (`TrailPending.Blocker`). Cancel, Esc (the frontend's Back closes the tool) and any close discard it. It is never saved.
- **Snapping** (`TrailEditRules`). The start snaps to a lift top station. The end snaps to a lift bottom station. Either end can snap to another trail where the corridors touch (both half widths + 12 m, the gap the run graph counts as a branch). Its spine gives a junction. Its start or end gives a chain. The stroke bends onto the snap. The snap target shows as a ring while drawing.
- **Snap cost (r252).** The tool passes plan boxes (`TrailBox.Of`) to the snap calls. They are cached on `TrailSystem.Version` and the pending revision. Trails out of reach are skipped with the same answer. A spine hit takes its point from `DistanceToSpine`, with no arc table. With Measurement diagnostics on, the `[cost]` overlay line adds the snap calls and ms.
- **Handles.** A click picks a trail. On the picked trail, a dot shows on each control node and on both walls at each node. The dots and their pick reach grow with the camera's zoom (`HandleScale`), so they stay easy to see and to grab from far away. A grabbed handle keeps its distance from the cursor and moves only after the mouse has moved (`Grab`), so a click on a handle changes nothing. Drag an inner node: it moves and the two sections next to it follow. A plain press on an end starts a stroke that goes on from it. Alt + drag moves an end, and it re-snaps. Drag a wall: the width changes by the drag and the point moves by half, so the other wall holds. At a snapped end only the width changes. Alt + drag on the trail adds a node there and drags it. The edit applies on release (`TrailSystem.RequestEdit`: the fee delta, the pinned band cleared).
- **Sections** of the picked trail. Shift + click on a node splits the trail there. Shift + click on an end node that meets another trail's start or end joins the two. Shift + right click on a trail cuts out the section under the cursor, between its two nodes. Its share is refunded.
- **Width.** Ctrl + mouse wheel scales the width (`TrailRules.MinWidthM` to `MaxWidthM`), also during a drag. While Ctrl is held, a vanilla `InputBarrier` blocks "Camera / Zoom" (`InputManager.CreateActionBarrier`, `InputBarrier.cs:27-40`). So the wheel does not also zoom.
- **Snapping check.** `Snapping` (the dock, on at start, kept across loads) gates `SnapFor`, the one place that snaps an end. Off: no lift station and no built trail takes an end, and `PendingJoins` is empty, so Create bends no built trail. Pending strokes still join (`TrailStrokeJoinRules`). An end inside a pending piece's corridor still branches off it. Skiers still change between trails whose corridors touch: that is the run graph, not a join.
- **The game's bulldozer** (`TrailBulldozeSystem`). It cannot pick a trail: in game mode its raycast knows static objects, nets, lots and surfaces (BulldozeToolSystem.cs:1458-1507). So our system takes the trail at the terrain point while the bulldozer has nothing of its own there. A converted old run (`SkiConverted`) does not count: its trails lie on it, and the guard of `TrailConvertSystem` keeps the run. A click that starts and ends on one trail deletes it (`TrailBulldozeClick`). Ctrl+Z goes no further back than the moment when the player picked up the bulldozer.
- **Cat track stations.** In Cat track mode, and on a built cat track's end handle, either end snaps to a top or a bottom station, the nearest one. A trail keeps its roles.
- **Right click** (`TrailRightClick`, pure). It takes back at most one step, wherever the cursor is. It undoes a trail built since the tool opened, and never touches an older one. While drawing it drops the stroke. While dragging a handle it drops the drag. Else it is one pending step back (`PendingUndo`, as Ctrl+Z), else the undo of the last step built since the tool opened. Shift + right click cuts a section, but never the whole of a built trail. A click is 6 px, or a tap under 0.3 s while the left hand draws. If the left button comes up between the press and the release, the click still means that stroke. The hub's Delete deletes trails, bowls and cat tracks (`deleteTrail`, refunded, undoable). The Delete key cancels a drawn trail that waits for Create, and a picked trail stays. With nothing waiting it deletes the picked trail or bowl. In park mode it does nothing (`TrailPressRules.DeleteKey`).
- **Undo.** Ctrl+Z while the tool is open, also with the mouse over the hub. Ctrl+Z and Delete do nothing while the game's Tool input is closed (pause menu, dialogs, photo mode: `SkiWorldPickSystem.ToolInputOpen`). It is raw keyboard input like Ctrl + wheel. Vanilla 1.7.0f1 has no undo action to clash with. The pending trail's steps come first. Then every create, delete and edit is one step.
- **Raw input.** Shift, Alt, right click, Ctrl+Z, Delete and Ctrl + wheel are read raw. No vanilla action covers them.

## New trails and snow guns

`TrailStrokeToolSystem.Guns.cs`. `PieceFlags` (a pending trail) and `StrokeFlags` (the stroke being drawn) say whether a new trail gets snow guns.
The fee, its label, the skiers line and Create read them.

- **The player's switch wins.** `GunsChoice` is null until the player sets the check. A load sets it back.
- **Else the pump house decides.** Guns are on when a pump house stands in the ski area the trail will belong to. A pump house counts while it is
  switched off or rests off-season. A destroyed one does not (`SkiOperationsSystem.HasPumpHouse`).
- **The ski area** is the one of the trail's middle, as in `TrailSystem`. Before the stroke it is the one under the cursor, and before that the
  one the hub shows. Each pending stroke has its own answer. The check is on when one of them
  gets snow guns. The fee label and the check's tooltip then say how many.
- **Cat tracks** get guns from the start, with or without a pump house (`CatGuns`). They cost nothing to build. The planner's cat
  tracks (`PlannerTrailRules.FlagsOf`) and a trail that becomes a graded road (`TrailSystem.GradeToRoad`) get them too.
- The Resort Planner has a snowmaking check of its own with the same default (EngineNotes/QuickRunsToolSystem.md, Hub). Conversions, splits, joins and cuts keep what a trail had. Natural trails and bowls
  carry no guns.
- Built trails never change by themselves. Without a pump house their guns stand still and cost no upkeep.

The answers are worked out every `GunsEveryFrames`, and at once when a pending piece changed. The pump houses and trails are read again when the
tool opens and when a trail changed, because the simulation may be paused.

- **Undo and money.** The Resort Planner's Undo deletes trails without a step here and pays back all they paid. A step whose trails are all gone is
  dropped (`TrailRules.UndoIsVoid`). A purchase for several trails pays back only the living ones (`UndoStep.Costs`, `TrailRules.LiveCharged`).

## Readout and overlay

- **Readout** (`TrailTooltipSystem`). While drawing, it shows the live shape every `LiveEveryFrames`. It covers the stretch that decides the rating and where it lies. It also covers the length, the drop, the width, the fee, the skiers a day, the winter snow shares, a missing sign and the snaps. On a hovered trail it shows the rating from the ring rater (the hub's band), the refund and the name. While a handle is dragged, it shows the new width and the fee delta.
- **Overlay.** The pending trail shows the vanilla preview tint (`RenderingSettingsData.m_HoveredColor`, the color of a Temp area border) as a translucent corridor with dashed walls. While Create is off it shows `m_ErrorColor`. Its spine shows the grade band colors. A built trail has solid white walls and no fill. The cursor ring shows the width. Every trail shows its spine colored by the local grade band, with two edge lines. The hovered trail is brighter. The picked trail shows its handles. The overlay also shows the junctions, the stroke or the dragged preview, the snap target and the steepest window.
- **Overlay cost (r245).** Each overlay line costs about 1.65 us of the main thread (2.6 us with two terrain samples). So the overlay draws as few lines as show the same picture (`TrailOverlayRules`):
  - The raw stroke draws only past the live shape. The live shape ends on the raw sample the raw line goes on from (`TrailRules.Smooth` keeps the ends).
  - The live, pending, dragged and park shapes sample the ground once per shape object (`ShapeLines`). They sample it again when `BuildDrawn` runs again: on a trail change, every `RedrawEveryFrames` and on a grading scheme change.
  - A built trail's spine and walls are thinned in plan at a tenth of the line width (0.25 m spine, 0.08 m walls). Every grade-band color change stays a point. A projected line drapes by projection, so only the plan error can show. `ThinWidthShare = 0` turns the thinning off.
  - One `Trail tool [cost] overlay` line per open. It gives the lines per frame (built trails, raw stroke, shapes) and the max. It names the
    writer: `job Burst`, `job managed` or `main thread (layout guard)`. It gives the main thread's draw time per frame and the buffer +
    schedule part of it. The dev trigger's `tool` status shows the last frame's lines.
- **Overlay draw job (r246).** One Burst job per frame writes the overlay buffer, as vanilla's AreaBorderRenderSystem does: `GetBuffer(out deps)`,
  the job on `deps`, `AddBufferWriter(handle)` (OverlayRenderSystem.cs:603-639). OverlayRenderSystem completes it in its own update (:738-741).
  - The built trails come from flat NativeArrays (`TrailOverlayFlat`, copied when `BuildDrawn` runs). `TrailOverlayKernel.DrawBuilt` draws them,
    with the hovered trail brighter and the dragged trail left out (TrailBatch TB-OV7: its lines equal the managed loop's).
  - Every other overlay call of the tool goes into a queue on the main thread (`TrailOverlayQueue`, the Buffer's own signatures). These are the
    junctions, bowls, the cursor ring, pending pieces, the stroke, the live shape, handles, snaps and the stretch that decides the rating. The job replays the queue
    after the built trails. A translucent line blends in buffer order, so the order stays the one the main thread drew. No draw code of the tool writes the
    buffer itself (TB-OV7 source guard).
  - `Draw` completes last frame's job before it clears the queue or rebuilds the arrays. Nothing allocates per frame.
  - The layout guard sizes the Buffer and its list elements (CurveData, CustomMeshdData, TextMeshData, BoundsData). A game patch can resize one.
    Then `GameLayoutGuardSystem.BurstOk(nameof(TrailOverlayBurst))` is false. The tool completes the writers and runs the same `Execute` on the
    main thread (managed code reads the live layout).
  - The hovered trail's shape and control nodes are decoded once per trail and `TrailSystem.Version` (`HoverShapeOf`, `ControlsOf`), not every frame.

## Entry

The hub opens the tool and sets its `Kind` and `Flags` (`SkiResortHubUISystem.DrawRun.cs`). The `ToggleTrailTool` key also opens the tool (Options, no default key). `TrailHotkeySystem` reads the key, because an inactive tool never ticks. The dev trigger is `TrailDevUISystem`.

The tool runs in the ToolUpdate phase (`Mod.cs`: `ToolSystem` runs only the active tool). It runs in game mode only. An exception disables the tool until the next load and writes one "!!!" line.

## Major roads (r117)

- Owner decision on CRITIC #13. These are refused across a highway or a major road: a new trail, a pending piece, and an edit that adds
  a crossing. The key is `REFUSE_HIGHWAY` (`TrailRules.Refusal(shape, roads, old)`). The cursor tooltip, the dock's Create button and the
  notice show it.
- Major: `RoadFlags.UseHighwayRules`, or `RoadData.m_SpeedLimit` from `TrailRules.MajorRoadMps` (30 m/s). Medium roads read 27.78 m/s
  and small roads 22.22 (the test slot 7 capture). Large roads are not measured. The game check reads them.
- `TrailSystem.Roads.cs` reads the at-grade edges as polylines. Tunnels and bridges raised at both ends do not count
  (`PlanGeometry.RailAtGrade`). The cache lives 30 rendered frames. Create and Edit read fresh. One `Trail [roads]` line when the count
  changes.
- A crossing is the spine crossing the road's center line. An edit is refused only when it crosses more road edges than before. So a trail
  that a save holds across a highway stays, and it stays editable. Nothing runs at load.
- The Cat track mode checks the same rule before it grades (`TrailSystem.ApplyCatTracks`, nothing graded on a refusal). The planner, the legacy run convert
  and the bowl brush use the shape-only `Refusal`. `TrailSystem.Create` refuses a planned trail across a major road.

## City limits

- Vanilla refuses buildings, nets and areas on a map tile the city does not own (`ErrorType.ExceedsCityLimits`,
  Game.Areas/ValidationHelpers.cs). Our trails, bowls and terrain writes never pass that validation, so `CityLand` (pure) checks them.
- An unowned tile is `MapTile` + `Native`. `TrailSystem.Land()` caches the tiles by their count, so a purchase counts at once. It is null
  when the city owns every tile, and then nothing is checked.
- The trail tool reads the tiles again when it starts (`ForgetLand`). This covers a change that keeps the count. `LandRevision` rises only
  when the tiles differ (`CityLand.SameTiles`), so the hub's Connect reason stays when the tool opens.
- The corridor is sampled wall to wall, every 2 m or closer. Ground within `SlackM` (2 m) of an owned tile counts as inside.
- A new trail is refused for any sample outside. An edit is refused for a sample outside that the old corridor did not cover. So a trail that
  a save holds there stays, and it can be renamed, deleted, given features and edited. A sideways move there covers new land and is refused.
  Undo and the conversion of old runs never ask.
- The old corridor is the circles along its spine, with the half width as the radius (`CityLand.Beyond`). A narrowing moves the spine by
  half of what the width loses, so its circles lie inside the old ones. A narrowing is never refused, at any bend.
- `TrailEditRules` resamples the two sections beside the node to 10 m, which cuts the inside of a bend. So the old corridor also counts the
  chord over each point. Without the chord the cut reads up to 1.8 m, with it 0.3 m.
- `NewLandM` (0.5 m) covers that rest and the 1 cm rounding of the saved points. It counts per edit, so 20 edits can creep 10 m. On the
  inside of a bend one edit can also gain the chord's height (50 / radius, in meters).
- Past the end of the old trail the circles do not count when the edit moves that end outward. An end that stays or turns in place can cover
  the half circle around it, once.
- A join compares with both old trails. Ends within `SlackM` join at any widths. A wider gap outside the city is new land.
- Only the changed sections are sampled, so a handle drag stays cheap on a long trail.
- The keys are `REFUSE_LAND` and `REFUSE_BOWL_LAND`. The readout, the red look, the dock's Create button and the notice show them while
  the player draws or drags. A handle drag of a built trail shows `DragRefusal`, the verdict that `TrailSystem.Edit` will give.
- A loose end that would bend out of the city is not joined on Create (`TrailSystem.JoinsOnto`) or by Connect. The trail's other end still
  joins. The hub's row shows why Connect left an end loose (`TrailSystem.JoinRefusal`).
- The planner snaps its trail ends onto lifts and trails. An end keeps its place when the snap would leave the city or cross a major road
  (`PlannerTrailRules.SnapEnds`), because the build would refuse that trail.
