# SkiDepotPartsSystem: the Ski Bus Depot as a bus depot of the base game

Citations: `tools/decompile/1.7.0f1/`. The rules are in `SkiDepotRules` (pure, ResortBatch "bus depot").

The Ski Bus Depot supplies 6 buses for the city's bus lines. It is no ski-day target. Guests ride a line that stops near a lodge.
`SkiDepotRules.DepotTakesGuests` is the one switch. While it is off:
- `SkiDaySystem` puts no depot into its lodge range. So no claim, trust, ticket, presale, coach or coach bill comes from a depot.
- `SkiGuestCounterSystem` counts nobody at a depot.
- `OffSeasonStaffSystem` never closes a depot. A closed one has no efficiency, and the lines would lose its buses. A depot that the resort
  closed in an older save opens again at the first poll. A depot that the player closed stays closed.
- The bus card stays away. The game's own panel shows the depot and its buses.
- The depot still counts as a power and water root for lodges without a road (`LodgeSupplyRule`).

## What the system writes

It runs once per load, in Deserialize after `RequiredComponentSystem`. The prefab file has none of these parts.

| Where | Part | Why |
| --- | --- | --- |
| Prefab entity | `TransportDepotData`: Bus, Fuel, Large, 6 vehicles, maintenance 0.01 | `TransportDepotAISystem` reads the numbers from the prefab at every tick |
| Prefab entity | Four types in `ObjectData.m_Archetype` | A depot that the player builds now has the parts |
| Prefab entity | `UnlockOnBuildData` to the requirement "Bus Depot Built Req" | A standing depot opens bus stops and bus lines, as `BusDepot01` does |
| Standing depots | `TransportDepot`, `ServiceDispatch`, `OwnedVehicle`, `Efficiency`, each only when it is missing | An older save has the building without them |

- The numbers are those of `BusDepot01`, except the 6 vehicles (it has 25). Its class is not set in the file, and the game then takes Large for a bus.
- The requirement is found by its name. The code also asks for `ObjectBuiltRequirementData` and `UnlockRequirementData` on it.
  `ObjectBuiltRequirementSystem` reads both on every linked entity without a check.
- That system counts the standing buildings once after a load, in ModificationEnd. The link is there by then.
- A second load finds the prefab parts, because prefab entities outlive a load. It finds the parts of the buildings in the save. So it adds nothing.
- The log has one line per load: `BusDepot [parts]` with the number of standing depots and how many got parts.

## Saves

- The four parts on a building are components of the base game, and the save holds them.
- Without the mod, or with an older version of it, the prefab has no `TransportDepotData`. `TransportDepotAISystem` checks for it.
  The capacity is then 0. The depot then sends nobody and its parked buses go away. Nothing throws.
- Coaches in an older save go away: `SkiCoachSystem` sees an empty depot list and deletes them. It takes only buses with `DummyTraffic`
  that a Ski Bus Depot owns. The bus of a line stays.
- A line never gets a `SkiCoachBus`. Its prefab has `m_Purposes` 0, and `TransportVehicleSelectData.GetRandomVehicle` skips a bus without the
  purpose of a transport line. The model list of the line panel uses the same check.
- Guests who are on the way to a depot when an older save loads are no longer followed. They finish their trip as visitors.

## The hub row

`DepotNoLine` (39): a working depot stands and its area has a lodge at a road. No line stops within 300 m of any lodge of the area.
- The lodge may be open or closed. The stops come from `LineStopJob`, the check that the ski-day trust uses. It takes every passenger line.
- A tram or train line at a lodge keeps the row away. The guests have their line then, and the depot supplies the bus lines of the city.
  So the row says "no bus line" only where no line stops at all.
- The row waits for 40 passes without a line, about 15 game minutes. The job looks every 16 passes, so one missed look shows no row.
- It clears at the first pass with a line. `SkiDays [depot]` logs each change.

## Not verified in the game

Six buses leave and return. The unlock in a new city. The parts on the depots of an old save. A depot that is bulldozed while its buses are out.
