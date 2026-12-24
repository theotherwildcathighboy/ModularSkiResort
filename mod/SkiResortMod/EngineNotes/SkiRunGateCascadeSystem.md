# SkiRunGateCascadeSystem: why a deleted Welcome Sign takes its runs with it, and why at Modification2

When a sign (a `Building`) is deleted, our own code deletes the ski runs bound to it.

Its runs whose lifts join another sign do not go: they move there first (below).

## Runs that move with their lifts

A second sign placed by mistake takes the trails of its lifts. So its bulldoze must give them back.

* `MoveWithLifts` runs before the delete, in the same frame. It asks `SkiResortAttractivenessSystem.RunsThatStay` and binds the runs with `TrailSystem.MoveToSign`.
  The cascade then finds only the rest.
* Lifts link live to the nearest sign. So the question is: which sign is nearest to each lift's base station once this one is gone, within the tether?
  `LiftServedRule.AreasWithoutSign` then gives each run the sign of the lift that serves it. If that split would cut a run from its lift, its linked runs
  go to one sign together. A run that no such lift serves is deleted.
* Runs, bindings and lifts are read at the event (`SkiRunCatalogSystem.TryGetRunFacts`, `LiftCensusSystem.CopyServeLifts`), not from the last recompute.
* A run that cannot be judged goes to the nearest sign left within the tether. Examples: drawn while paused, or the first moments after a load.
  Old areas that wait for the conversion are judged like any run. Only a judged run without a lift is deleted.
* A hidden old area goes with its trails. The dialog does not count it.
* The last sign of the city, or a sign with no other sign near its lifts: every run is deleted, as before.
* Delete all tags the runs and every sign `Deleted` in PostTool. No sign is left at Modification2, so nothing moves.
* A relocated sign keeps its entity and is never `Deleted`. A sign placed in the same frame as the delete is not in the sign list yet and takes nothing.
* Undo steps of a trail read the sign the trail has now, so an undo does not bring back a sign that is gone.
* An exception here disables the cascade like any other: the runs stay as paid orphans.

## Why our own cascade

Runs carry no `Owner` and the sign carries no `SubArea` buffer, so every vanilla cascade ignores the relation:
- `SubAreaReferencesSystem` is Owner-gated (SubAreaReferencesSystem.cs:122-134).
- `SubElementDeleteSystem` and the bulldozer's own walk read the sign's SubArea buffer (SubElementDeleteSystem.cs:66-82 and BulldozeToolSystem.cs:907-935).

The link is `SkiRunBinding.m_Gate`, so this system walks it.

## Why Modification2

Mod.cs: `UpdateBefore<SkiRunGateCascadeSystem, SkiGladeCleanupSystem>(Modification2)`.

* Bulldozed: `ApplyObjectsSystem.Delete` adds `Deleted` at ApplyTool inside ToolUpdate (ApplyObjectsSystem.cs:484-488).
* Collapsed: `CollapsedBuildingSystem` adds `Deleted` through the EndFrameBarrier (CollapsedBuildingSystem.cs:150-175, :261, :318). The barrier
  plays back at the start of MainLoop (SystemOrder.cs:49).
* Both are visible at Modification2. MainLoop runs ToolSystem, then ModificationSystem (SystemOrder.cs:58, 60). ModificationSystem runs
  Modification1 -> ... -> ModificationEnd in order (ModificationSystem.cs:19-26). Modification1/2 hold no vanilla area-delete consumer
  (SystemOrder.cs:94-121). `Deleted` lives one frame. `PrepareCleanUpSystem` and `CleanUpSystem` (SystemOrder.cs:50, :54) destroy the
  sign, its runs and their trees in the same Cleanup.
* The system is anchored BEFORE `SkiGladeCleanupSystem`. So the glade cleanup sees the runs deleted here in the same frame, and their member trees go
  with them. `UpdateBefore` on a mod system registers into the anchor's reference list (UpdateSystem.cs:168-176, :278-292).
* The runs' border props are Secondary sub-objects. For a `Deleted` owner, `SecondaryObjectSystem` deletes them at Modification4B
  (SecondaryObjectSystem.cs:728-740 and SystemOrder.cs:183), not `SubObjectSystem`.
* Not on `Destroyed`: a disaster keeps the sign entity, so its runs stay bound. Only `Deleted` is a delete.

## Shape of the delete

Copied from `SkiGladeCleanupSystem.DeleteLikeOwnerCascade` (mirrors SubElementDeleteSystem.cs:78-79): strip Applied/Created/Updated
where present, then add `Deleted`. No refund (vanilla never refunds areas, ApplyAreasSystem.cs:158-165).

## Queries and guards

* `m_DeletedGates` = All{Building, Deleted, PrefabRef} None{Temp}. Temp excludes the bulldozer's preview copy and an applied Temp,
  which also end `Deleted`.
* `m_BoundRuns` = All{SkiRunBinding, Area} None{Deleted, Temp}.
* Guards per frame:
  - `m_Disabled || !m_Armed`
  - `GameManager.isGameLoading`
  - `ownership.PrefabSetsReady`, not `ownership.IsArmed`. An exception in the sweep or the load pass must not switch the cascade off
    (degraded mode stays "runs go with their sign").

## Cost

- One `IsEmptyIgnoreFilter` per frame.
- When any building is deleted: a managed scan of the deleted buildings' `PrefabRef` (`ToComponentDataArray` completes only PrefabRef's writers).
- Only when one of them is a sign of ours: one copy of the bound runs' bindings (main-thread EntityManager batch calls, a sync point on that rare frame).

## Failure mode and logging

A one-shot "!!!" disables the cascade until the next load. The cascade does NOT delete runs whose sign is deleted meanwhile. The ownership sweep
reports them as paid orphans ("[orphan]" WARN). The system never deletes them on an inferred event.

Logging:
- Game mode only.
- A "created" line.
- An ARMED line per load that lists every constant.
- `m_Armed`/`m_Disabled` reset in `OnGameLoadingComplete`.
- One log line per deleted sign (zero runs included), so silence is impossible.

## The warning before a bulldoze (SkiRunGateCascadeSystem.Confirm.cs)

Vanilla already prompts for any non-spawnable building (`ConfirmationNeeded`, BulldozeToolSystem.cs:1594-1608). So a sign gets the generic
"Common.DIALOG_MESSAGE[Bulldozer]" line (ToolUISystem.cs:447-450), which says nothing about its runs.

* `BulldozeToolSystem.EventConfirmationRequested` is a public `Action` and `ConfirmAction` is public, so no Harmony and no reflection is needed.
  The chain moves into `m_VanillaConfirm` and our handler takes the field. As a result, the delegate removal in `ToolUISystem.OnDestroy` misses. This is harmless,
  because it only happens at world shutdown.
* The dialog counts with the same question as the cascade. When some runs move, `CONFIRM_SOME` names how many of all are deleted.
* A sign with no run to delete, or a preview with no sign, goes to the vanilla chain. So it is one prompt either way.
* The tool sits in `State.Waiting` until `ConfirmAction` (BulldozeToolSystem.cs:1567-1573, 1610-1616). Every path must end in a dialog. Any
  exception falls back to the vanilla prompt.
* The bulldozer is the only player route to a deleted sign. `ActionsSection.deletable` holds only for a District, a ServiceUpgrade or a
  transport line (ActionsSection.cs:306), and the sign is a top-level building.
