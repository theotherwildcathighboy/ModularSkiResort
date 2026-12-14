# RackSeasonRules: how the loaded ski racks swap for empty ones out of season through the game's own snow requirement

`RackSeasonRules` holds the pure rules of the season ski racks (tests/BuildingBatch RackSeasonTests, RS1-RS6). The lodges and the
stations carry dressing-kit ski racks loaded with skis and boards (SkiDressSkiRack*_<Color>, kit B). Out of season a rack full of skis
reads wrong. Engine citations are `File.cs:line` against the Game.dll decompile baseline 1.7.0f1.

## The mechanism

The racks follow the game's own snow rule, the one that puts the parasols away (`SeasonDressRules`). At each game load
`SkiSeasonDressSystem` does three things:

- It gives every loaded rack prefab a "requires snow" requirement row.
- It gives each empty rack prefab a "forbids snow" row.
- It adds to each building prefab an empty rack row of the same frame at the place of each loaded rack row (the twin).

The game then places exactly one of the two by the building's Snow flag (`CheckRequirements`, SubObjectSystem.cs:2094-2143), and the flag
follows the resort's season (the held roof snow). The empty racks are rigid copies of the loaded frames (dress_kit.py EMPTY_PROPS), so
the frame does not move by a millimeter.

`Hidden` could not do it: `SubObjectHiddenSystem` strips `Hidden` from every owned object whose owner is not hidden
(SubObjectHiddenSystem.cs:133-166).

## The rules

- `KindOf`: the frame of a loaded rack prefab by its name (A-frame or wall rack). The empty racks themselves and every other name give
  None.
- `EmptyPrefab`: the empty rack prefab of a kind.
- `TwinsToAdd`: the loaded rack rows of a building prefab that have no empty twin of their frame at their place. A second pass finds none.
