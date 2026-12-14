# SeasonDressRules: season dress and row retrofit of our buildings

`SeasonDressRules` holds the pure rules of two building passes. They are the season dress (`SkiSeasonDressSystem`) and the row retrofit
(`SubObjectRetrofitSystem`). The rules are linked into tests/BuildingBatch (`SeasonDressTests`). Engine citations are `File.cs:line`
against the Game.dll decompile 1.7.0f1.

## How the game dresses a building for snow

`SubObjectSystem` sets `ObjectRequirementFlags.Snow` for a building whose own `Surface.m_AccumulatedSnow` is at least 15
(SubObjectSystem.cs:3382-3385). Some sub-object rows have a prefab that forbids snow (`WeatherObject.m_ForbidSnow`). Examples are the
lodges' parasols and deck chairs. Other rows require snow (`m_RequireSnow`), for example the gas heaters. The flag decides which of these
rows the game places (CheckRequirements, SubObjectSystem.cs:2094-2143). `WetnessSystem` moves the roof snow toward the weather every 256
frames. It asks for the rebuild when the value crosses 15 (WetnessSystem.cs:66-96).

That is the roof's weather, not the resort's season. A warm spring afternoon with every trail open brings the parasols back. So while a
building's ski area is in season, the mod holds the building's roof snow at `HoldSnow` or above. The game's own rule then reads "snowy"
and dresses the building for winter, with nothing to fight. Deleting the props in season does not work: the game re-creates them on every
pass. Out of season the weather decides again.

## The season dress rules

- `HoldWinterDress` decides the season of one building. Its ski area decides once that area's season is known (`OffSeasonStaffSystem`).
  A building in no area follows the whole resort. It is held while any known area is in season. When nothing is known, the weather
  decides. That is the shipped look.
- `Held` gives the held roof snow. It never lowers the value. It also says whether the game's Snow flag turns on with it. In that case a
  rebuild is asked.
- `SnowGate` says what a prop does with snow, from its `ObjectRequirementElement` rows. The prop requires snow, forbids it, or neither.
- `Mismatch` finds a sub-object that the current flag would not place. That is a forbidden prop with snow, or a snow-only prop without
  snow. The building is asked for one rebuild per flag state (`AskAgain`). So a prop that the game keeps placing for another reason never
  loops.

## Patio furniture all year

Patio furniture stays out all year on purpose. The guests eat lunch on the decks in winter, and a deck without chairs and parasols looks
dead. The vanilla snow-forbidding props on our buildings stay out in every season. These are the parasols, deck chairs and outdoor sofas,
but not the empty rack twins.

The game's own requirement groups do it. Each of our building prefabs that hosts such a prop gets a SelectOnly requirement row. That row
names the building itself. SubObjectSystem.cs:3386-3416 puts the picked requirement entity into the building's placeholder requirements.
The prop prefab gets a row that names that building, in the group of its forbid-snow row. In CheckRequirements
(SubObjectSystem.cs:2094-2143), the rows of one group are ORed. A requirement entity that is in the set passes. A vanilla building never
names our prefab. So the prop's group still fails there with snow, and vanilla keeps its look.

`AllYear` picks the props, and `GroupEnd` places the row. `RowsPass` models the game's check, and the tests prove both sides.
`PatioRestore` asks for one rebuild per load of a building whose patio furniture the snow took. That happens in an old save.

## Row retrofit

A building keeps the sub-objects it was built with. A prefab row added later reaches an existing building only when the game rebuilds its
sub-objects. An example is the gondola base's back roof light. A rebuild comes from an Updated owner or a SubObjectsUpdated event. Once per
load, each of our buildings is compared with its prefab rows. Some rows are rows that the game always places. When such a row has no
sub-object of its prefab (or a variant of it) at its place, the game rebuilds that building's sub-objects once.

- `IsOwnPrefab` accepts only our buildings: every shipped prefab name starts with "Ski". A vanilla hotel linked to the resort is not ours.
- `MissingRows` returns the rows a building lacks, in plan (x, z in the building's frame). A row counts only when the game always places
  it. That means probability 100, no random group, and the building's own frame (parent mesh 0 or the lot). It also means no
  requirement: no weather, no wealth, and no row Require* flag, where the game may rightly leave the row out. A placeholder row needs a
  variant that the game can place on this building. `RowGate` is an example: a trash bin shows garbage. It stands only on a building with a
  GarbageProducer (`SkiSyncCatalog.VariantPlaceable`).
- A sub-object matches a row when its prefab is the row's prefab, and it stands within `MatchToleranceM` in plan. The prefab can also be a
  variant of that placeholder row. A variant placed by a direct row matches the direct row. An example is the school's WallLight03 beside
  its WallLight placeholder rows.
- A carrier row matches by prefab alone. A tram base hosts its two cabins and their carriages as rows, and `TramShuttleSystem` moves them
  along the rope. Matched by place, a running tram would read as 4 rows missing on every load.
