# PlacedSignRules: the kinds, names, color pick and cost of the hand-placed trail signs

`PlacedSignRules` holds the pure rules of the hand-placed trail signs. `PlacedSignSystem.md` covers the engine side (the object tool,
the load-time prefab write, the color stamp and the interplay with the automatic signs). Tests: tests/TrailBatch (PlacedSigns.cs,
PS-1..PS-9).

## Saves

The game saves a placed sign like any prop: it is Static and in the search tree, so bulldoze and Move It work. A save names each sign by
its prefab (StaticObjectPrefab + name), so the prefab names in this file are save data. Never rename one.

## Kinds

The kinds are the difficulty markers of the grading in use and the scheme-free hazard signs. North American markers are the green
circle, blue square, black diamond and double black. The European marker is the disc in five class colors. The hazard signs are the
caution cross, the slow banner, the merge diamond and the 12 m rope. The hub does not offer the rope any more (`Retired`): the rope line is
drawn as a net (`SkiCatalog.Names.RopeLine`). Its kind and prefab stay, for the ropes that stand in saves. Each kind has one prefab, except the European disc: it is ONE prefab
whose class color is a color variation (`TrailSignRules.EuDiscColors`).

## The disc's color

The hub picks the row through the object tool's own color pick (`ObjectToolSystem.colorVariationNumber` = row + 1, `ColorNumberOf`).
Vanilla passes that pick to the placed object only in the Editor (ObjectToolBaseSystem.cs:1197-1200), so in Game mode
`PlacedSignSystem` stamps it on the tool's preview as `MeshColorVariation` (`StampColor`). The placed object keeps it and vanilla saves
it, so a load paints the same color.

## No trail name on a marker

A hand-placed marker shows its symbol only. None of these prefabs carries a Write Everywhere layout: assets/we/junction/K45_WE/layouts
holds only the blades, the lift board and the trailhead name strip. So no trail name and no digits stand on a hand-placed sign.

## Cost

Vanilla's small placeable street objects cost 50 (the `PlaceableObject` `m_ConstructionCost` of EU_BusStop01 and EU_TaxiStop01 in the
1.7.0f1 prefab dump). A sign costs the same, and the 12 m rope costs twice that. `PlacedSignSystem` writes the cost into the
prefab's `PlaceableObjectData` at each load. It is prefab data and never saved.
