# AttractionView.tsx: the score receipt's layers and the Mountain fact sheet

## The receipt

The receipt multiplies nothing. Every number is a ResortLive field of C#'s model Result, and -1 or a missing live row renders "–"
(`numArg`). The total's tooltip spells out the equation "(runs + lifts [+ school] [+ terrain parks]) × variety × vertical"
(SkiResortScore.cs:468, S) and `HubRules.Terrain` = K × sqrt(S). The operators sit in fixed cells, because "√" is not on the Gameface
font safe list.

The view does not read `ResortLive.luxuryIgnored`. That field is always 0 and stays on the wire only for the contract.

## Layers

The view shows the receipt's terms and the result. A term's breakdown is its fold. A formula is in the tooltip of the number it
explains. The score shows once, in the result row. The tile above names it. The snow pair shows once, in the status line.

## The Mountain section

The Mountain section is the fact sheet of the area. It holds the numbers that the web page of a resort gives
(`hubRules.mountainFacts` over the rows of the area). These are the rating counts, the skiable area, the runs and cat tracks, and the longest run. Then follow the
complete lifts by type, the capacity of the running lifts (`LiftTable.CapacityLine`, the Lifts view's line), the snowmaking share and the lit runs.

Merged buildings are listed in the Buildings view, in one list with the area's own buildings, not here.
