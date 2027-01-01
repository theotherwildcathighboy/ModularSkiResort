# AttractionView.tsx: the attraction's page, its receipt and the Mountain fact sheet

## The bar

AttractionCard.tsx draws the open part. Its bar (`AttractionBar`) also stands in the Attraction row of the Overview. The bar ends at the points of the next star (`cardRules.attractionBar`), so it grows toward it.
`hubRules.SCORE_TICKS` has the points of the stars 2 to 5. From 200 points on, the bar ends at 300, the highest attraction.

Each part of the ski area is one piece: lodges, trails, lifts, ski school, terrain parks. The model adds up all parts but the lodges and
takes the square root. So no part has points of its own, and `HubRules.AttractionParts` splits the shown points by the values of the
parts. The pieces are whole points and add up to the attraction. A piece under 6% of the bar has no symbol. The tooltip lists them all.

While `attractionHeld` the game keeps the saved score, so the bar is empty and its value is "…".

Below the bar stands what would raise the attraction. First come the problems with their sentence, then the bonus for a trail of every
level (`hubRules.varietyMissing`). A missing level has a dashed ring. Nothing stands there while the area has the bonus.

## The receipt

The fold "All figures" holds the whole calculation as one running sum. It starts with the trails, lifts, ski school and terrain parks.
Then follow variety, vertical and the diminishing returns, then the lodges and the efficiency. The receipt multiplies nothing. Every number is a
ResortLive field of C#'s model Result, and -1 or a missing live row renders "–" (`numArg`). The tooltip of "Trails, lifts and school"
spells out the equation (SkiResortScore.cs, S) and `HubRules.Terrain` = K × sqrt(S). The operators sit in fixed cells, because "√" is
not on the Gameface font safe list.

The view does not read `ResortLive.luxuryIgnored`. That field is always 0 and stays on the wire only for the contract.

## The Mountain section

The Mountain section is the fact sheet of the area. It holds the numbers that the web page of a resort gives
(`hubRules.mountainFacts` over the rows of the area). These are the rating counts, the skiable area, the runs and cat tracks, and the longest run. Then follow the
complete lifts by type, the capacity of the running lifts (`LiftTable.CapacityLine`, the Lifts view's line), the snowmaking share and the lit runs.

Merged buildings are listed in the Buildings view, in one list with the area's own buildings, not here.
