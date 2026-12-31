# SkiRoofSnowSystem: the roofs of our buildings follow the ground's snow

The system writes the snow of our buildings' roofs from the snow on the ground beside them. The rules are pure (`RoofSnowRules.cs`,
tests/BuildingBatch RW1 to RW12). Engine citations are `File.cs:line` against the Game.dll decompile 1.7.0f1.

## What the game does

A building draws its snow from its own `Game.Objects.Surface` (`BatchDataHelpers.GetWetness`, BatchDataHelpers.cs:100-105). Two of its bytes
are snow: `m_SnowAmount` and `m_AccumulatedSnow`. The second one also sets the building's Snow flag from 15 (SubObjectSystem.cs:3382).
Parts of a building without their own `Surface` take the building's.

`WetnessSystem` is the only writer in the game. It runs once every 256 simulation steps, over every building at once. It knows only the
city's temperature and precipitation:

- Above 0 degrees C, `m_SnowAmount` loses up to 1 % per degree in each run, and `m_AccumulatedSnow` 0.1 % per degree.
- At 0 degrees C or below, both rise, but only while it snows. Nothing takes snow off. Snow that is there stays until the city thaws.

Altitude, the snow map and snow guns do not count.

## One write per game write

The renderer reads the values again only after `WetnessSystem` ran (`LastSystemVersion`, BatchDataSystem.cs:2590-2628). So the system runs
right after it, at the same interval of 256 (`UpdateAfter`, UpdateSystem inherits the offset only at the same interval). The write job
depends on the game's job. The game's step is thus never drawn, and between two runs nobody changes the value.

## Whose snow is it

The value on our roof holds the game's snow and ours in one number. The higher of the two must win. Ours must also melt
while the city is below 0 degrees C, where the game never lowers a value. So the system needs the game's own value alone. It reads it from buildings that are
not ours, one from each of the first 15 chunks of the building query. It takes the median (`WriteJob`). The game treats all buildings
the same, so this is what our roof would show without us. A share above that value is our own snow (`RoofSnowRules.Own`).

A city without another building gives no sample. Then the last known value stays. Before the first sample the value is -1, and
`CityFor` lets a roof sink by one step per pass at most.

Our own cover per building stays in memory. At a load each roof takes the cover of its ground at once. The save holds one number and does
not tell our share. When the ground or the city value is not known at that time, old snow of ours sinks one step per pass (`RoofWrite.Slow`).
A building that is placed later starts bare.

## The cover

`SkiSnowInjectionSystem.TrySampleLotDepthM` gives the ground's depth: the snow map with altitude and snow guns. A texel is about 14 m. The
mean takes the texels with their center on the building's lot (`OnLot`). A small lot takes the one texel under the building. So a trail with
snow guns beside a lodge does not whiten its roof. `Cover` starts at 2 cm and is full at 0.5 m of snow as it fell. The roof moves one step of 255 per pass, about 6 hours of the game's
day from bare to white. 

The depth can be unknown: the system measures only while there is a trail, a bowl or a run. The roof keeps its cover for 32 passes
(`HoldPasses`). After that it goes bare step by step, and the game's own value takes over.

## The Snow flag

A change of the Snow flag rebuilds the building's props. `Accumulated` keeps the second value away from 15: at least 30 on a snowy roof, at
most 10 on a bare one. A roof counts as snowy from a cover of 30 and as bare again under 15. In season the season dress holds the building
snowy, and this system follows it (`SkiSeasonDressSystem.DressOf`). The season dress asks for the rebuild when the flag changed.

## The plowed ground of the Ski Bus Station

The islands, curbs, paint and asphalt of the station are an object of their own, `SkiBusStationGround`. It is a sub-object of the building. Without a
`Surface` it would take the snow of the building (BatchDataSystem.cs:795-817). With its own one it does not.

`FindPlowed` puts `Surface` into the archetype in the `ObjectData` of that prefab, once per load. The game makes every sub-object from that archetype
(SubObjectSystem.cs:2949-2956). So the station on the cursor, a new one, and the part that a rebuild adds all have it from their first frame. A new `Surface`
is bare. The component goes with the object, so a move, an upgrade and a removal leave nothing behind. A part in a save without a `Surface` gets one at
the load.

`PlowJob` clears both snow bytes in the same pass as the roofs, right after the game's own write. It takes the list of the same pass, so a new station
never shows the game's first step. The two wetness bytes stay the game's, so rain darkens the asphalt. The job looks only at the sub-objects of Ski Bus
Stations. All other buildings are left alone.

The object is a plain static one, so two rules of the game need the component `CollisionVolume` on its prefab (a test holds it to that):

- The game hides an `Overridable` object that touches a road, a building or another object (OverrideSystem.cs:1575-1810). The slab reaches the edge of the
  lot. So its volume ends at least 0.5 m inside.
- People walk around a solid object, here a circle of 20 m (CreatureCollisionIterator.cs:283-303). Vehicles do so off the road
  (VehicleCollisionIterator.cs:194-214). The volume has both avoidance switches off.

A station that stood before the object existed gets it from `SubObjectRetrofitSystem`. The same rebuild removes the sub-objects whose row is gone
(SubObjectSystem.cs:1283-1330). It does not touch painted lines (sub-lanes). Those go at the next update of the building, as in a move (LaneSystem.cs:754-803). The driving lanes of such
a station keep their old height until it is built anew.

## Cost

One pass every 256 simulation steps. The main thread reads the texels of each lot of ours, about 1 to 20. The scan of the city's buildings and the write
are Burst jobs. A pass reads the scan of the pass before, so it waits for nothing. The first pass of a load waits for its own scan. The
[cost] line gives the measured time.

## Saves

Nothing new is saved. On the plowed ground, `Surface` is saved with the object. `Surface` is the game's own saved component. Without the mod the game lowers the value as soon as the city is above
0 degrees C.
