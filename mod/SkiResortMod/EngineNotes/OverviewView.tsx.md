# OverviewView.tsx: the score receipt's layers and the Mountain fact sheet

## The receipt

The receipt multiplies nothing. Every number is a ResortLive field of C#'s model Result, and -1 or a missing live row renders "–"
(`numArg`). The total's tooltip spells out the equation "(runs + lifts [+ school] [+ terrain parks]) × variety × vertical"
(SkiResortScore.cs:468, S) and `HubRules.Terrain` = K × sqrt(S). The operators sit in fixed cells, because "√" is not on the Gameface
font safe list.

The view does not read `ResortLive.luxuryIgnored`. That field is always 0 and stays on the wire only for the contract.

## Layers

The view shows the receipt's terms and the result. A term's breakdown is its fold. A formula is in the tooltip of the number it
explains. The score shows once, in the result row; the tile above names it. The snow pair shows once, in the status line.

## The Mountain section

The Mountain section is the area's fact sheet, the numbers a resort's web page gives: rating counts, skiable area, runs and cat tracks,
the longest run, complete lifts by type, uphill capacity, snowmaking share and lit runs (`hubRules.mountainFacts` over the area's rows).

Merged buildings are listed in the Buildings view, in one list with the area's own buildings, not here.
