# BuildingsView.tsx: the building list, its rows and folds

## Order and rows

The list holds every building of the shown ski area, or of no area in the Not linked view. C# sends the order: our lodges, merged
lodges, the school, patrol huts and HQs, the bus depot, grooming sheds and pump houses (`BuildingRow`, buildings$).

A row shows the building's card (a merged building has the merge glyph card), its name and one state word in a fixed-width cell. The
name is the player's name, else the building word, numbered while the area has two of that building. A merged building keeps its own
name, cut with an ellipsis like every player name. The state word comes from `buildingRules.buildingWord`: Open, Full, Closed,
Deactivated, Destroyed or Not counted. A click flies to the building (`focusBuilding`).

## Folds

A row with facts is a fold (folds$ "buildings", one id per building, independent like every fold). The click that opens it also flies.

- Own lodge: its short card (`LodgeCard`, the same one as beside the game's info panel). The bar of the seats parts the people inside into
  skiers at lunch and others, with a mark at the fullest moment of the day. Under it stand the problems, the parking spaces and the star
  line. The fold "All figures" has the rest, with the upkeep (`BuildingRow.monthly`) in its heading. The seats (`LodgeSeatRow`) and the
  parking (`LodgeParkingRow`) show while C# lists the lodge there. The Guests view keeps only the area's totals.
- Merged building: Size, Status (MERGE_STATE) and Monthly cost.
- Hotels (`HotelsFold`, hotels$): one closed line for the hotels on foot of the area, with their taken rooms. A row flies to its hotel.
- School, patrol and depot: no fold. Their numbers are in vanilla's info panel. The area's patrol share is on the Attraction view's
  Mountain fold.
- Grooming shed and pump house (Operations.tsx `OperationsFold`): the fold is the building's panel. How many groomers or pumps it has, one more
  with its price, its work, its upkeep. The last row sells one. The work lines are the ski area's, because its buildings of one kind work
  together. With two or more the tooltip says so. During the free season the work lines give way to "Needed from <month>". A destroyed
  building has no fold.

The row of a building and its card stand in one box (`.cardOpen`), as in the Trails and Lifts views. The pager still pages the rows in the box
(fit.tsx `pagerRows` reads through a `.pagerGroup`). An open building's row and its card stay on one page, down to the next fold (`pagerHold`, `hubRules.holdBlocks`). When they do not fit under the
rows above, the page ends before the open row. "All figures" can go to the next page. Only a card higher than a page splits.

While open groomed trails or cat tracks of the area have no snow guns (`gunless`), `GunlessLine` stands under the first pump house, also with the fold closed.
Its button adds them to those trails. The price is on the button (`gunsCost`), without a number when it is 0. The first click arms it for 4 s and
the second one buys, because Ctrl+Z works only while the trail tool is open. The purchase is one charge and one undo step
(`TrailSystem.AddSnowGuns`). The button is off when the city cannot pay the sum. A cat track gets its guns for nothing. Trails that the player has closed stay
out, and the tooltip counts them (`gunlessClosed`). `PumpFeedLine` compares the area with snow guns to the area that the pumps feed.

During the free season the panel shows its notice line above the Attraction, Trails and Buildings views (HubPanel `noticeShown`).

## The snowmaking order

The last fold (`SnowOrderFold`) lists the trails with snow guns of the ski area in the player's order. Each has one word for its guns now
and two buttons that move it. The fold shows while the area has a pump house (on or off) and two or more such trails. Its rows are flat, so the
view pager splits a long list. The whole reason is in the row's tooltip, the same line as in the Trails view (`RunList.gunLineOf`).
