# SubObjectRetrofitSystem: prefab rows added after a building was built

`SubObjectRetrofitSystem` gives our buildings the prefab rows that were added after they were built. The pure rules live in
`SeasonDressRules` (see EngineNotes/SeasonDressRules.md, "Row retrofit"). Engine citations are `File.cs:line` against the Game.dll
decompile 1.7.0f1.

## Why buildings miss new rows

A building keeps the sub-objects it was built with. The game reconciles them with the prefab rows only in two cases: the owner is
Updated, or a SubObjectsUpdated event names it (SubObjectSystem.cs:406-417). An example is the gondola base's back roof light, a
RoofLightRandom01 row at (-5, 2.8, 14.98). It never reaches a station built before the row existed. Such a station stands dark at night
except for its door light.

## What the pass compares

Once per load, each of our buildings is compared with its prefab's rows (`SeasonDressRules.MissingRows`). The buildings are every lift
station of the census and every top-level resort building whose prefab is ours (`SeasonDressRules.IsOwnPrefab`). A vanilla hotel linked
to the resort stays as the game built it.

A row is missing when two things hold. The game always places it on that building. And no sub-object of its prefab, or of a variant of
it, stands at its place in plan. "Always places" means no requirement and no row Require* flag. A placeholder row needs a variant that the
game can place there. For example, trash bins go only on a building with a GarbageProducer (`SkiSyncCatalog.VariantPlaceable`).

A variant placed by a direct row answers the direct row. An example is the school's WallLight03 next to its WallLight placeholder rows. A
carrier row matches by prefab, not by place (`SeasonDressRules.IsMoverPrefab`). Carrier rows are the tram base's cabins and carriages.
`TramShuttleSystem` moves them along the rope.

## The rebuild

A building that lacks a row gets one SubObjectsUpdated event. This is the vanilla idiom of WetnessSystem.cs:91-95. The game then rebuilds
that building's sub-objects from its rows. It reuses the existing ones by prefab (SubObjectSystem.cs:1239-1244, :3463-3473) and creates
the missing ones. This system writes no Transform. It creates and deletes nothing except the event entity. The game's event cleanup
deletes that entity at the frame end. The pass is idempotent: the next load finds the rows and asks for nothing.

## Scheduling

`UpdateAt<SubObjectRetrofitSystem>(Modification1)` is load-bearing. The event must stand before `SubObjectSystem` (Modification2B) of the
same frame. The system runs in game mode only. The building lists fill only after the census and the attraction recompute have run. So
the pass repeats every `CheckEveryFrames` and looks at each building once per load.

A load stops the passes from its preload (`OnGamePreload`) until its `OnGameLoadingComplete`. The game updates the modification phase
while it loads. A pass there would run on the old load's state and counters. Its [rows] line would come before the load's ARMED line and
outside its "this load" count.

## Logs

- One ARMED line per load.
- One [rows] line per pass that asked for a rebuild, with the building, the prefab and the missing rows by prefab.
- A summary line when a pass saw new buildings.
- A one-shot "!!!" catch that turns the system off until the next load.

Both kinds of [rows] line carry the load's totals.
