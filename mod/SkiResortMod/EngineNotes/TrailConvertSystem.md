# TrailConvertSystem: the old-run conversion

A save from 1.0.x holds painted area runs. At the first 1.1 load this system offers to turn them into spine trails and bowls
(`TrailConvertRules`). The offer has a preview, a backup save and a way back. The hub card (`SkiResortHubUISystem.Convert.cs`) shows the
phases. The hub opens at load while an offer is due.

## Phases

- **Preparing**: one old run is planned per frame (the fit takes milliseconds). It starts after the catalog rated the run (its band is
  pinned) or after `BandWaitFrames`.
- **Offer**: the plan's totals. The overlay (`TrailConvertOverlaySystem`) draws every planned trail and every lost run while the card is
  open. Until the player chooses, the old runs are frozen: no score, no snow, no upkeep (`TrailSystem.IsOutOfService`). Cat tracks are
  not frozen (`TrailConvertRules.Freezes`). They keep supplying their lodges off the road.
- **Saving**: Convert writes a backup save first (`TrailConvertSystem.Backup.cs`, the AutoSaveSystem recipe). A failed save returns to
  Offer with the failure named. A second press then runs Convert without a backup.
- **Review**: the trails stand and the old areas carry `SkiConverted` (saved). `SkiConverted` is the only truth for "converted". Every
  consumer asks `TrailSystem.IsShadowedArea`, never `Hidden`. `Game.Tools.Hidden` is cosmetic here. No render, raycast or search system
  reads it on an area. It only hides the name and the area overlap check. Vanilla drops it after a tool hover
  (`ToolClearSystem.cs:93-106`), so the guard puts it back every frame. The surface still draws and the bulldozer can still pick the
  area. The guard refuses a bulldozer delete of a converted area in the same frame.
  - "Keep trails" deletes the old areas (lost runs are refunded in full) and makes the trails the player's (`m_Source` cleared).
  - "Undo conversion" deletes the trails and books the signed money difference per area (`TrailConvertRules.UndoBooking`). It also puts
    the glade trees back and shows the old areas again.
  - Both choices are flags from the hub (UIUpdate). This system applies them in PostTool (gate UIPHASEDEL).

## Needs migration

A live run area of ours without `SkiConverted` and without `SkiRulesLevel.FlagTrailEra` on its stamp. The test looks at the old areas,
not at a flag. An area painted in 1.1 carries the trail-era bit from `SkiRulesStampSystem` and is never offered.

## Load pass

This pass runs before anything is offered. Each step is idempotent, so a load in any state, or a save taken between two frames, resumes.

1. Husks (`SkiRunBinding`, neither Area nor `SkiTrail`: a 1.1 trail through 1.0.x) are deleted. Their glade trees move to the old area
   that holds them, if any.
2. A trail whose `m_Source` is a live run area of ours without `SkiConverted` is a stale half of a conversion. A 1.0.x round trip undid
   the other half. The trail is deleted (no refund), so the area is never converted twice. A trail whose `m_Source` is gone, or is not
   a run area of ours, gets the link cleared.
3. Every `SkiConverted` area is hidden again (cosmetic, see Review).

## The guard

The guard runs every frame, before the phases. PostTool sees the bulldozer's `Deleted` tag before `ModificationSystem`
(`ApplyAreasSystem.cs:194-201`).

- A bulldozer delete (`TempFlags.Delete`) of a converted area is refused. The `Deleted` tag comes off the original, so no search tree,
  glade cleanup or prop cascade ever sees it. Undo can therefore always restore every converted area. The click gives no sign by itself.
  So the hub shows a short notice (`RefusalNotice`) and opens itself, at most once per `TrailConvertRules.RefusalOpenGapS`.
  A click that deleted a trail on the old run (`TrailBulldozeSystem.JustDeleted`) gives no notice. The run stays all the same.
- A converted area deleted any other way (Delete all, an area-tool replace) releases its trails (`m_Source` cleared). They are the
  player's from then on, like Keep trails for that run.

## Apply

Apply takes one frame. It is atomic: a save sees all of a run's trails with `SkiConverted` on its area, or none. The system never
deletes a 1.0.x entity until the player decides (Keep trails, the vanilla bulldozer, or Delete all).

PostTool runs before `SubElementDeleteSystem` (`Mod.cs`), like `TrailSystem`. The `Deleted` tags it sets reach `SkiGladeCleanupSystem`
(Modification2) and the prop placer in the same frame.

## Preview overlay cache (r239)

`PlansRevision` moves on every change of the plans: a clear, a plan set, the loose-end joins.
TrailConvertOverlaySystem builds its segments once per move. Each frame, it draws from that cache.
Before, the open card cost about 13 ms per frame on a 73-trail save (DECISIONS 1036 F1).
The overlay still asks the piste map's DrawsPlanOf each frame.
