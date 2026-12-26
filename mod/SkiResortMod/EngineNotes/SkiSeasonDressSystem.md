# SkiSeasonDressSystem: how our buildings dress for the season with the game's own snow rule

`SkiSeasonDressSystem` makes the resort's buildings show their winter or summer props by the resort's season, not by the weather. The
props are tables, gas heaters, and loaded or empty ski racks. The system uses the game's own snow rule. It never deletes or hides props.
The pure rules are in `SeasonDressRules.cs` and `RackSeasonRules.cs`. Engine citations are `File.cs:line` against the Game.dll decompile
1.7.0f1.

## The input: the building's Snow flag

`SubObjectSystem` places a building's snow-gated props by the building's Snow flag. The game sets this flag when
`Surface.m_AccumulatedSnow >= 15` (SubObjectSystem.cs:3382-3385, :2094-2143). These props use the `WeatherObject` idiom. The parasols
and deck chairs forbid snow. The gas heaters require it.

While the building's ski area is in season, this system holds that roof snow at `SeasonDressRules.HoldSnow` or above. The game then
dresses the building for winter by itself (tables, heaters, loaded racks). It never re-creates what it would not place. Out of season the
weather decides again. `WetnessSystem` moves the roof snow and asks for the rebuild when it crosses 15 (WetnessSystem.cs:66-96). This
works because the building prefab's `m_SubObjectMask` names Snow. The rack patch below adds it.

`SkiRoofSnowSystem` also writes this value, from the ground snow at the building. It reads this system's decision with `DressOf`: held, waiting
for the season, or free. In season it writes at least `HoldSnow`. So the two systems never move the value against each other. Out of season,
deep snow at the building also dresses it for winter (`RoofSnowRules.Accumulated`).

Deleting the props in season does not work: the game re-creates them on every pass. Hiding a rack does not work either.
`SubObjectHiddenSystem` strips Hidden from every owned object whose owner is not hidden (SubObjectHiddenSystem.cs:133-166). So both racks
draw.

## Racks

At each game load, every loaded ski rack prefab gets a "requires snow" requirement row. Each empty rack prefab gets a "forbids snow" row.
This is the `WeatherObject` idiom (WeatherObject.cs:28-41). Each building prefab gets an empty rack row at the place of each loaded rack
row (`RackSeasonRules.TwinsToAdd`). The game then places exactly one of the two.

A load in the Editor or the menu takes the patch back, because the Editor places every row. Nothing of the patch is saved. A save holds
the sub-objects that the game placed. A save that holds a rack from before the patch keeps it until the first rebuild below.

## Patio furniture stays out all year

Parasols, deck chairs and outdoor sofas on our buildings stay out in winter on purpose. Guests eat lunch on the decks in winter, and an
empty deck looks dead. This is the intended look, not a defect.

At each game load, the system patches every snow-forbidding prop on one of our building prefabs. `SeasonDressRules.AllYear` names these
props: parasols, deck chairs and outdoor sofas, but not the empty rack twins. Each such prop gets a requirement row that names that
building prefab. The row goes in the group of the prop's forbid-snow row. The building prefab gets a SelectOnly row that names itself.
The game's own check then passes the prop on our buildings with snow. It still fails the prop on every vanilla building
(SubObjectSystem.cs:3386-3416 and :2094-2143, `SeasonDressRules.RowsPass`).

A building that lost its patio props to the snow gets one rebuild per load (`SeasonDressRules.PatioRestore`). An Editor or menu load
takes these rows back together with the rack patch. The SelectOnly pick draws one number from the building's sub-object random. So a
rebuild may roll other variants once.

## Which buildings, and which season

The system dresses two kinds of buildings of our prefabs whose prefab has a snow-gated row. These are the resort's top-level buildings
(`SkiResortAttractivenessSystem.CopyTopLevelLinks`) and the lift stations (`CopyLiftViews`). A vanilla hotel linked to the resort keeps
the weather.

The season is the season of the building's ski area. In `OffSeasonStaffSystem`, an area is in season once it is observed with an open
run. A building in no area follows the whole resort (`SeasonDressRules.HoldWinterDress`).

At a load nothing is decided until the season of the building's area is known (`SeasonDressRules.Decides`). There is no hold and no
rebuild before that. Deciding earlier would dress buildings for summer and back again on each load. An area that is still unknown after
`SeasonWaitPasses` simulated passes follows the weather. A pause does not count as a pass (`SeasonDressRules.WaitPassCounts`).

## Rebuild

A building gets one `SubObjectsUpdated` event when its Snow flag turns on with the hold. It also gets one when it has a sub-object that
the current flag would not place. Examples are a loaded rack in summer, or a parasol from a warm day. The event uses the idiom of
WetnessSystem.cs:91-95. The system sends it once per flag state (`SeasonDressRules.AskAgain`), so it cannot loop.

The event is a ModificationBarrier1 command. Never use EndFrameBarrier here. EndFrameBarrier refuses a buffer from the start of the
MainLoop until AllowBarrier<EndFrameBarrier>, which runs after ModificationSystem (SystemOrder.cs:49, :60, :62, 1.7.0f1). The call throws
"Trying to create EntityCommandBuffer when it's not allowed!" (field test 2026-12-19). The gate check-barrier-phase.js catches it.

ModificationBarrier1 is open in Modification1: AllowBarrier<ModificationBarrier1> runs before the phase (SystemOrder.cs:78). It plays back
after the phase (SystemOrder.cs:86), before Modification2B. So SubObjectSystem (SystemOrder.cs:132) takes the event in the same frame,
as with the old EntityManager.CreateEntity. The event lives until the cleanup at the end of that frame (SystemOrder.cs:50, :54). No
simulation step runs between the pass and the rebuild. So the roof still holds the snow that the pass wrote.

## Cost (r240)

The pass runs on the main thread in Modification1, every frame of the MainLoop, while the last simulation step's jobs may still run. Its
EntityManager reads and writes of Surface, PrefabRef and SubObject wait for every job on those types. Before r240 the event was made with
EntityManager.CreateEntity. That is a structural change, and it waits for every job in the world. In the r239 self-report one update took
54.3 ms, right after a load, when 2 buildings got their rebuild.

The barrier playback is a structural change too. On a frame with a rebuild event it can wait for the running jobs at the end of
Modification1. The wait moves out of the pass, but it still occurs. A rebuild comes once per Snow flag change of a building.

- The pass is due every 32 frames. From frame 24 on it starts on the first quiet frame: the jobs on its types are done
  (`Dependency.IsCompleted`, no wait, `PerfScaleRules.QuietPassNow`). At frame 32 it runs anyway. The longest gap stays 32 frames, so
  `HoldSnow` keeps its bound.
- The [season] line counts the passes on a quiet frame and on a busy one.

## Logs

Each load writes two [prefab] lines (the rack patch and the patio patch) and one ARMED line. A [season] line follows when a pass asked for a
rebuild, or when the held count or the leftover count changed. A one-shot "!!!" catch takes the rack patch back. It then turns the system
off until the next load.
