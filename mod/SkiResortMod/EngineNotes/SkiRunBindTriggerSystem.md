# SkiRunBindTriggerSystem: why runs bind at ModificationEnd, and how signs get auto-named

`SkiRunBindTriggerSystem` binds a ski run the frame it is drawn. It also binds waiting runs (unbound runs and paid orphans) the frame a Ski Area
Welcome Sign is placed, paused or not. It owns no binding logic. On a qualifying frame it calls `SkiRunOwnershipSystem.SweepNow`. This is the
same idempotent sweep (`SkiRunBindingRules` table) that the 64-sim-frame cadence runs. It is always on.

## Frame anatomy

Decompile baseline 1.6.0f1. 1.6.2 shifts are noted.

The click that finishes a run runs `ApplyAreasSystem.Create` inside ToolUpdate's ApplyTool phase (ApplyAreasSystem registered at
SystemOrder.cs:717, 1.6.2 :718 and ToolOutputSystem.cs:27-28). The Temp entity is kept, Temp is removed, and Applied + Created + Updated are added
(ApplyAreasSystem.cs:204-208, :272) through the ToolOutputBarrier (:297-299). The barrier plays back inside ToolUpdate (SystemOrder.cs:694-695,
1.6.2 :695-696), i.e. before ModificationSystem in the same MainLoop (SystemOrder.cs:58, 60). GeometrySystem re-triangulates every
Area+Updated at Modification2B (SystemOrder.cs:124 and GeometrySystem.cs:752, 780). So `Geometry.m_CenterPosition`, what the sweep's tether
test reads, is final by ModificationEnd. `Created` lives until Cleanup, after the whole MainLoop (CleanUpSystem.cs:53). The
GameSimulation sweep never sees it. In game mode a freshly drawn area has no Owner (AreaToolSystem.cs:1928, 2108-2111), and our runs never
get one either: the link is `SkiRunBinding`.

## Why ModificationEnd

Registration is in Mod.cs. MainLoop runs paused or not. ModificationSystem runs ModificationEnd last (ModificationSystem.cs:19-26). Mods
register after SystemOrder.Initialize (GameManager.cs:615 CreateSystems -> :2381, then :618 InitializeModManager, 1.6.2 :621/:2396/:624),
and a phase is sorted by add index (UpdateSystem.cs:39-47, 158-161). So a plain `UpdateAt` lands after every vanilla `UpdateAt` of
ModificationEnd (ValidationSystem :264 included) and before its `UpdateAfter` members (ModificationEndBarrier :93, TerrainSystem :303,
1.6.2 :304). Every vanilla Modification system has therefore already processed the frame. `SkiRunBinding` is a structural change that
raises no tag (no Updated/BatchesUpdated), so vanilla systems still see nothing, exactly as with the cadence sweep. There is no update interval:
ModificationSystem calls the non-indexed `UpdateSystem.Update(phase)`, which ignores intervals (UpdateSystem.cs:183-221 vs :223-241).

## Queries

- `m_NewRuns`: All{Area, Geometry, PrefabRef, Created} None{Temp, Deleted, Owner, SkiRunBinding}. Edits never re-create a run
  (ApplyAreasSystem.cs:123-131, 167-202: Node copy + Updated on the original, which keeps its binding), so an edit never fires this.
  Owner stays in None. It keeps vanilla owned lots (every new building's lot is a Created area with Owner) out of a query that would
  otherwise match on most building-growth frames.
- `m_ChangedGates`: All{Building, Transform, PrefabRef, Created} None{Temp, Deleted}: Created only. A placed sign is the former Temp
  entity with Applied/Created/Updated (ApplyObjectsSystem.cs:670-686). An Any{Created, Updated} arm would fire SweepNow on nearly every
  frame of a sign relocate (>= 128 full scans of every building and run in ~1.5 s). Which vanilla writer stamps Updated every frame is
  unverified. Cost of not having it: unbound runs (and paid orphans) brought into tether by a relocated sign bind on the next unpaused
  64-frame sweep instead of at once.

Both match vanilla entities too. `m_NewRuns` matches any new un-owned area, e.g. a vanilla surface the player draws. `m_ChangedGates` matches every new
building. So the code filters the result in managed code against our prefab sets. `IsEmptyIgnoreFilter` keeps idle frames free of any job
sync.

## Safety

SweepNow writes from the main thread. EntityManager structural changes and Get/SetComponentData complete running jobs (Entities
semantics, unverified here). The sweep completes both of its queries' dependencies first. Double charge is impossible: BindCharge is
decided only for a run without a binding, and the sweep adds the binding synchronously right before the one Charge call. So the cadence
sweep and this trigger can never charge the same run twice. Charging while paused matches vanilla (ToolApplySystem charges PlayerMoney
from an ApplyTool job in MainLoop, ToolApplySystem.cs:68-72, scheduled :135).

## A run prefab in the area tool

The base game never puts a run prefab in the area tool: the prefabs have no `UIObject` group, so no menu lists them. The mod Find It does
(read in its version 77240_62):

- `SurfacePrefabCategoryProcessor` indexes every prefab with `AreaData`. A run prefab has neither `FindItProperties` nor an
  `EditorAssetCategoryOverride` that excludes it, so it is listed under Props, Surfaces.
- `PickerToolSystem` activates the prefab of the area under the cursor, listed or not. So hiding the prefabs from the list is not enough.

`SwitchToTrailTool` runs each frame. When the area tool has a run prefab in hand, it opens the trail tool. For the cat track
prefab it opens as a graded road. A 1.0 run drawn there would charge a fee that no text shows. So a Find It click on a run opens the
trail tool, from its list or on the map. The old run keeps its shape and its binding.

Should the trail tool not open (it is off after an exception), the area tool stays, and Replace mode is locked.
The area tool keeps its mode across prefabs, and Replace is allowed for every rendered surface (AreaToolSystem.cs:2741-2762, :2819,
1.7.0f1). With a run prefab in hand, Replace makes a new run from the hovered one (GenerateAreasSystem.cs:179-201). The old
binding, name and paid fee are lost, and the new run pays again. So the mode goes back to Edit. In Edit the old run keeps its
entity. A vanilla surface that replaces a run is the player's own choice: the run is deleted like a bulldozed one.

## Load-pass retry

See the `SkiRunOwnershipSystem` header, load-pass failure. After a load pass that threw, ownership keeps its sweep running in a
no-charge mode and raises `LoadPassRetryPending`. This system is the only ownership caller that ticks on the first frame after a load,
paused or not. It then calls SweepNow once ("load-pass retry"). So runs still carrying Owner(sign) lose
the one-run-bulldoze trap on that frame instead of at the first unpaused 64-frame sweep. Any sweep clears the request. The system does one bool read per
frame.

## Sign auto-name

This system already sees placed signs (`m_ChangedGates`, Created only), so it also names them. A Welcome Sign gets the name "Ski area N" when all of these hold:

- It is Created and non-Temp.
- It has no custom name.
- The game is in Game mode, after the load is complete.

The name text is `SkiResort.Hub.RESORT_DEFAULT` from the active dictionary, or English "Ski area {N}" when the key is missing
(vanilla precedent NameSystem.cs:250). N is the smallest integer >= 1 such that no live
sign's current custom name equals that text.

The write is `NameSystem.SetCustomName` (Game.UI/NameSystem.cs:214-241, same in 1.6.2). It stores the name in NameSystem's dictionary at
once. It adds CustomName + BatchesUpdated through NameSystem's own EndFrameBarrier command buffer (the vanilla title field's call,
TitleSection.cs:40, :48-52). So the vanilla panel and the hub show one name, the game saves it with the city (:549-575), and it stays a plain
string after an uninstall. Names are stored already localized (a later language change does not rename them). One line per name:
`Resort [name] new Welcome Sign 124274:35 named 'Ski area 1'`. Naming is not binding. Cost: on
a frame where a building is Created, the PrefabRef scan `AnyGatePrefab` already does. Only a new sign among them reads the current sign names.
They come from SkiRunOwnershipSystem's sign cache (`CopyGates`). The placed sign made that cache invalid in this frame.
So this read walks the city once, and the bind sweep of the same frame uses the same walk.
A hub rename to "" reads the valid cache: O(signs).

### The name of a bulldozed sign

SkiRunGateCascadeSystem calls `SignGone` in Modification2, before anything drops the name. A name the player gave is kept with its place. The next
new sign within 1,500 m takes it instead of "Ski area N", if no live sign has it. The list is not saved: it is empty after a load.

### Written at UIUpdate, not here

`SetCustomName` calls `EndFrameBarrier.CreateCommandBuffer` (NameSystem.cs:237), and that throws at ModificationEnd.
`SafeCommandBufferSystem.CreateCommandBuffer` refuses while `m_IsAllowed` is false (Game/SafeCommandBufferSystem.cs:16-23). EndFrameBarrier
clears it in its own OnUpdate (:25-30) as the first MainLoop system (Game.Common/SystemOrder.cs:49). Only
`AllowBarrier<EndFrameBarrier>` (:62) re-allows it, after ModificationSystem (:60), which runs ModificationEnd. The order is the same in 1.6.2
(`LiftParkSystem` hits the same trap). So this system only picks the name and queues it. `SkiSignNameSystem` runs in UIUpdate after :62
(UIUpdateSystem :67) and calls SetCustomName the same frame. A queue still full at the next ModificationEnd means the writer is not running:
one "!!!" line per load.

### The pick is shared

`SkiResortAggregate.SmallestFreeOrdinal` (pure, tested in tests/ResortBatch) picks N here and in `PickSignName`. The hub calls `PickSignName` when
the player renames a sign to "". The hub then writes a fresh "Ski area N" instead of removing the name, so the vanilla panel and the hub
keep showing one name. Removing the name made the panel show the vanilla default while the hub showed a positional label, and that label could
equal another sign's auto-name.

The pick counts the shown names of all live signs. An unnamed sign shows the label of `FallbackOrdinals`, so that number is taken too.

### Two areas with one default name

A new sign never takes a used number. Two signs could still have the same one. The player can type "Ski area 1" for the second, in the hub
or in the sign's own panel. A save can already have the pair.

- The hub gives the next free number when the typed name is a default name that another area shows (`FreeForTyped`).
- Once per load `RenameRepeatedDefaults` looks for the pair. The sign with the lower entity index keeps the name. That is the order
  of the save, not the age of the signs, which no save holds. The other sign gets the next free number, with one log line. This also covers a name typed in the vanilla panel, at the next load.
- A name of the player's own stays, also when two areas have it.

### The trails of a new sign's lifts

A sign placed after the load guard also goes to `SkiResortAttractivenessSystem.NotePlacedSign`. At the next recompute the trails on the lifts it
took move to it, once ([`LiftServedRule.md`](LiftServedRule.md), Two ski areas). A sign of the load is never noted.

### Load guard

Whether loaded entities still carry Created on the first frames after a load is unverified. A sign Created within
`AutoNameLoadGuardFrames` updates after the load completes is not named (one line says so). A player cannot place a sign that fast, and an
old unnamed sign keeps the hub's display-only fallback label instead of being renamed by a load.

## Defensive contract

House pattern (`SkiRunOwnershipSystem`): "created" line, ARMED line per load, `m_Armed` / `m_Disabled` reset in
OnGameLoadingComplete, one-shot "!!!" catch that disables the trigger until the next game load (the cadence sweep keeps binding). Game
mode only. `GameManager.isGameLoading` guard (GameManager.cs:262-272, 1.6.2 :264-274).

## Near SkiSignNameSystem

Registration (Mod.cs): `UpdateAt<SkiSignNameSystem>(SystemUpdatePhase.UIUpdate)`, added before `SkiRunCatalogSystem` /
`SkiResortStatsSystem`. The reasons are in the comment on the class. Its house rules: "created" line, one ARM line per load, Game mode
only, one-shot "!!!" catch that disables the writer until the next load (the bind trigger then reports the stalled queue once). Per
frame: one int read, nothing allocated.
