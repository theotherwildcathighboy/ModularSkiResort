# LiftRespaceSystem: why a saved lift keeps its old carriers and how one event per section makes the engine place them again

Engine citations are `File.cs:line` against the Game.dll decompile baseline 1.7.0f1.

## Why a load keeps the old carriers

A saved lift keeps the carriers its sections got when they were placed. A load does not place net sub-objects again.
`Game.Serialization.SubObjectSystem` (SubObjectSystem.cs:36-60) only refills each owner's SubObject buffer from the saved Owner
components. `Game.Objects.SubObjectSystem` places an owner's sub-objects again only in two cases. The owner is Updated or Deleted, or an
{Event, SubObjectsUpdated} entity names it (query :4116-4131).

A mod version can change a carrier spacing, for example from a fixed-grip row spacing of 8 m to the current 11 m. Then every section of
an older save keeps its old, denser chairs until the player redoes that section. A half-redone line would ride dense and sparse stretches
around its loop.

## The compare

Once per load (Game mode), the system compares each lift section's carriers with what its line prefab places now. That number is the
sum over the prefab's EvenSpacing rows of `SkiCatalog.EvenSpacingCount(plan length, row spacing)`. Vanilla places n = (int)(L_xz / max(1,
s) - 0.5) per row (SubObjectSystem.cs:1798-1812). NetInitializeSystem.cs:1110-1119 puts `m_Spacing` into the row's `m_Position.z`.

## The new placement

A section that differs (`LiftPitchRules.NeedsRespace`) gets one {Event, SubObjectsUpdated} entity. `LiftParkSystem` uses the same path.
`SubObjectSystem` then does four steps:

- It collects the section's old sub-objects by prefab (`FillOldSubObjectsBuffer` :1224-1246).
- It places the rows again.
- It uses old carriers again by align index (`FindOldSubObject` :3478-3520).
- It deletes the carriers left over (`RemoveUnusedOldSubObjects` :1282-1300).

So there is no doubled and no orphan carrier: it is the engine's own reconcile. Riders on a deleted carrier take the CarrierDeleted
custody row, as at a section edit. The chair mover rebuilds and spaces every loop evenly. The next load finds every section matching and
tags nothing. So the fix runs one time without a saved field. The census (`LiftCensusSystem`) asks `Explains`. So it does not report the
deleted carriers as the work of another tool.

## Scheduling

The scheduling is load-bearing, as in `LiftParkSystem`. The system runs at UIUpdate, where `EndFrameBarrier.CreateCommandBuffer` is
allowed (SafeCommandBufferSystem.cs:16-23). `SubObjectSystem` consumes the events at the next Modification2B. The system has no anchor
to a vanilla system.
