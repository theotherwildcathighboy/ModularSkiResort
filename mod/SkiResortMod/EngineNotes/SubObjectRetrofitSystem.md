# SubObjectRetrofitSystem: prefab rows added after a building was built

`SubObjectRetrofitSystem` gives our buildings the prefab rows that were added after they were built. The pure rules live in
`SeasonDressRules` (see EngineNotes/SeasonDressRules.md, "Row retrofit"). Engine citations are `File.cs:line` against the Game.dll
decompile 1.7.0f1.

## Why buildings miss new rows

A building keeps the sub-objects it was built with. The game reconciles them with the prefab rows only when the owner is Updated or a
SubObjectsUpdated event names it (SubObjectSystem.cs:406-417). So the gondola base's back roof light (a RoofLightRandom01 row at
(-5, 2.8, 14.98)) never reaches a station built before the row existed: such a station stands dark at night except for its door light.

## What the pass compares

Once per load, each of our buildings is compared with its prefab's rows (`SeasonDressRules.MissingRows`). The buildings are every lift
station of the census and every top-level resort building whose prefab is ours (`SeasonDressRules.IsOwnPrefab`). A vanilla hotel linked
to the resort is left as the game built it.

A row is missing when the game always places it on that building and no sub-object of its prefab, or of a variant of it, stands at its
place in plan. "Always places" means no requirement and no row Require* flag; for a placeholder row, there must be a variant the game can
place there (trash bins only with a GarbageProducer, `SkiSyncCatalog.VariantPlaceable`). A variant placed by a direct row (the school's
WallLight03 next to its WallLight placeholder rows) answers the direct row. A carrier row (the tram base's cabins and carriages, which
`TramShuttleSystem` moves along the rope) matches by prefab, not by place (`SeasonDressRules.IsMoverPrefab`).

## The rebuild

A building that lacks a row gets one SubObjectsUpdated event, the vanilla idiom of WetnessSystem.cs:91-95. The game then rebuilds that
building's sub-objects from its rows: the existing ones are reused by prefab (SubObjectSystem.cs:1239-1244, :3463-3473), and the missing
ones are created. This system writes no Transform and deletes or creates nothing except the event entity, which the game's event cleanup
removes at the frame end. The pass is idempotent: the next load finds the rows and asks for nothing.

## Scheduling

`UpdateAt<SubObjectRetrofitSystem>(Modification1)` is load-bearing: the event must stand before `SubObjectSystem` (Modification2B) of the
same frame. Game mode only. The building lists fill only once the census and the attraction recompute have run, so the pass repeats every
`CheckEveryFrames` and looks at each building once per load.

A load stops the passes from its preload (`OnGamePreload`) until its `OnGameLoadingComplete`. The game updates the modification phase
while it loads, and a pass there would run on the old load's state and counters: its [rows] line would come before the load's ARMED line
and outside its "this load" count.

## Logs

One ARMED line per load; one [rows] line per pass that asked for a rebuild (building, prefab, missing rows by prefab); a summary line when
a pass saw new buildings; and a one-shot "!!!" catch that turns the system off until the next load. Both kinds of [rows] line carry the
load's totals.
