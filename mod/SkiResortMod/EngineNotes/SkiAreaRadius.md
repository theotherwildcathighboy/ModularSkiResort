# The ski area radius: the option, the ring and the site survey

**The rule.** A Welcome Sign owns what lies within the ski area radius of it. A run binds to the nearest sign within the radius of its
polygon center when drawn, and keeps that sign (SkiRunOwnershipSystem). Lifts (base station), lodges, the ski school and patrol huts
resolve to the nearest live sign within the radius at every recompute (SkiResortIndex.TryResolve, SchoolLinkRules.Resolve). The bus
depot is the exception: any distance.

**The number.** `SkiRunOwnershipSystem.TetherMeters` is a static property over the option `SkiResortSettings.SkiAreaRadiusKm`
(float slider 2-10 km, step 0.5, default 5), clamped and stepped by `SkiAreaRadiusRules.ClampKm`. It used to be `const 5000f`. Every
caller is main thread (no Burst job reads it). A change in a running city has these effects:
- Bound runs keep their sign.
- Lifts and buildings move or unlink at the next recompute (16-frame cadence).

No save data holds the radius, so loading a city with another
option value re-links lifts and buildings the same way.

**Player text.** Tooltips built in C# carry the live number (the survey line, {RADIUS}). Hub texts are number-free
("out of range of every Welcome Sign", "within its radius"). The hub gets no new binding (contract unchanged). The ring and the
Options page show the number.

**The ring** (`SkiAreaRingOverlaySystem`). 160 projected chords per ring (`SkiAreaRadiusRules.RingSegments`, sag under 2 m at 10 km).
A projected overlay covers the whole terrain height range (`OverlayRenderSystem.GetBuffer` passes `heightScaleOffset.y - 50 ..
heightScaleOffset.x + 100`, OverlayRenderSystem.cs:633 in 1.6.2f1). So a chord drapes over a ridge between its ends, and the ring needs
no terrain sampling. Since r50 the width is the line scale of the piste map (`VanillaOutline`, game 1.7). The bright ring is 5 / 3 of a
district border: 2.25 m at 250 m, 24 m from 4000 m. Before r50 it scaled with zoom up to x10 (50 m at 7500 m). The rings show in these cases:
- Placing a sign: bright ring at the cursor's raycast hit, faint rings at every sign.
- A sign selected (`ToolSystem.selected`): its ring bright.
- Placing a run (area tool, our run prefab).
- The lift tool.
- The object tool with a lodge / school / patrol hut / depot / station prefab (faint rings).

Sign positions come from `SkiRunOwnershipSystem.CollectGatePositions` (managed scan of every building) on activation and every 60
frames. Option `ShowSkiAreaRadius`, default on.

**The parking ring** (second layer of the same system, parking blue, independent of the first). `SkiParkingRules.RadiusM` (600 m)
around a road lodge (`LodgeSupplyRule.IsRoadLodge(row, true)`: A-frame, Chalet, Grand. Never Hut or Summit). Placing one with the
object tool shows two kinds of ring:
- Bright around the ghost (the Temp building of that prefab, its Transform. The cursor's raycast hit when there is no ghost this
  frame).
- Placing it off-road draws no parking ring (r257: the ghost's `Building.m_RoadEdge` is null, no guest arrives there).
- Faint around every lodge of the last parking census (`SkiLodgeParkingSystem.CopyLodgePositions`: road lodges with a row).

A selected lodge with a census row: bright around it (its Transform), faint around the others. The Temp lookup is a main-thread
`ToEntityArray` over Temp buildings, only while a road lodge is being placed (a handful of entities). It uses the same option. Nothing
per frame goes to the log. The ARMED line names both layers. Why 600 m: EngineNotes/SkiLodgeParkingSystem.md "The radius".

**The Ski Bus Stop line** (`DecideDepot`, no ring, not gated by `ShowSkiAreaRadius`). While the object tool holds the depot prefab, one line at the
cursor warns of a wrong place. Wrong is: a lodge is near, or the ski area has no lodge. The ghost is compared with the lodges of the attraction recompute (`CopySigns`, `CopyActiveLodgeInfo`, `CopyInactiveLodgeInfo`).
Lodges closed for the off-season count too. Near = a road lodge of any area within `SkiDayRules.WalkMaxM`. The need for a lodge reads the area of
the ghost's nearest sign. It does not test slope-side (800 m of a trail or lift). In Move, `GetPrefab` is null, but the `prefab` property still
holds the prefab of the building that moves. `SkiParkingRingTooltipSystem` shows it.

**Who lives near the stop** (`SkiBusWalkOverlaySystem`). A turquoise circle of `SkiBusPlanRules.WalkM` (500 m, a straight line), a dot at each home
that counts, and the line with the number of people. The ghost comes from `SkiAreaRingOverlaySystem.Depot`: any prefab of
`SkiPrefabCatalogSystem.DepotPrefabSet`, so a new kind of stop needs only its catalog row. The option hides the circle and the dots, not the line.

- A home counts when no other stop is nearer and no lodge with a road is within 900 m. `SkiBusHomes` holds the search, and `BusHomesJob` of
  the ski days uses the same one. The count is the residents. Hotel guests may ride too, but they do not live there. The homeless do not count.
- `CountJob` (Burst) starts when the ghost moved 8 m, at most 5 times a second, and never while one runs. A ghost that rests is counted every 3 s.
  The job reads game data, so it runs under the system's `Dependency`, and a system that writes renters may wait for it.
- The old number and the old dots stay until the new ones are ready, so nothing flickers.
- A dot lies at the front of the lot, where the game connects a building to its road (`RoadConnectionSystem.cs:78`). A projected circle lies on
  the ground, so a dot in the middle of the lot would be under the house. Far away it grows with the camera zoom, up to four times.
- The time of the ride (R431) becomes the last line in `SkiParkingRingTooltipSystem.ShowDepot`.

**A Ski Bus Station next to a lodge** of its ski area (`SkiBusStationPlan.IsDropOff`, 200 m) gets one line of its own: it will be the drop-off. The lodge
may be one without a road, as in `SkiDaySystem.PublishDepots`. No line there counts people, because nobody starts a ski day at a drop-off.

**The survey:** see EngineNotes/SkiSnowLineOverlaySystem.md, "The cursor lines and the site survey". Tests: ResortBatch AR-1..AR-3.
