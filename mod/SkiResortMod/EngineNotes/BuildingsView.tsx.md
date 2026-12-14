# BuildingsView.tsx: the building list, its rows and folds

## Order and rows

The list holds every building of the shown ski area, or of no area in the Not linked view. C# sends the order: our lodges, merged
lodges, the school, patrol huts and HQs, and the bus depot (`BuildingRow`, buildings$).

A row shows the building's card (a merged building has the merge glyph card), its name and one state word in a fixed-width cell. The
name is the player's name, else the building word, numbered while the area has two of that building. A merged building keeps its own
name, cut with an ellipsis like every player name. The state word comes from `buildingRules.buildingWord`: Open, Full, Closed,
Deactivated, Destroyed or Not counted. A click flies to the building (`focusBuilding`).

## Folds

A row with facts is a fold (folds$ "buildings", one id per building, independent like every fold). The click that opens it also flies.

- Own lodge: Seats (LodgeSeats.tsx `SeatLine` over its `LodgeSeatRow`) and Car spaces (its `LodgeParkingRow`), each while C# lists that
  lodge there. The Guests view keeps only the area's totals.
- Merged building: Lodge tier, Status (MERGE_STATE) and Monthly fee.
- School, patrol and depot: no fold. Their numbers are in vanilla's info panel. The area's patrol share is on the Attraction view's
  Mountain fold.
