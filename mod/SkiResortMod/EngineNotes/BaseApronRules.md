# BaseApronRules: how the groomed runout between a trail end and a lift station is picked, shaped, drawn and clipped

Without an apron, a trail that ends near a lift station stops as a round tongue of snow. That tongue ends 20-80 m short of the station,
with ungroomed ground between. `BaseApronRules` gives an unjoined trail end within reach of a station a groomed runout. This applies to
the downhill end near a base station and to the uphill end near a top station.

The runout is a second, flat ribbon (`TrailRibbonSystem.Apron.cs`). `TrailRibbonRules.Lay` lays it on a derived shape. The shape starts
under the trail's own end and runs on to the station. There it flares to the station's keep-clear ring plus WrapM on each side. The
runouts of one station overlap there, so the base reads as one groomed area around the lift. Nothing is saved: the shape follows the
trail, the station and the obstacles at every build. Tests: tests/TrailBatch (TB-BA*).

## Pick

The end takes the nearest station of its kind within the reach (BaseReachM, TopReachM). That station must lie ahead of the end, at most
MaxTurnDeg off the end's outward direction.

## Shape

`UnderOf(...)` runs back along the trail, under its round end and its fray. Then a quadratic Bezier leaves the trail along the trail's
own direction. The curve ends TipPastM past the station's center. Under the trail, the width is the trail's width less 2 x
UnderInsetM. The last FlareShare of the curve flares (smoothstep) to 2 x (keep-clear radius + WrapM). A width never exceeds 2 x
FoldShare x the local bend radius, so no row folds over its neighbor.

## Look

The apron takes the look of the trail's end segment and is always groomed. A base area is groomed whatever the trail is. The apron is
never icy. The aprons of one station overlap at one lift, and the sag raise lifts each on its own grid. So they cut through each other.
One color hides that. Ice has half the albedo of groomed snow, so an icy apron shows as dark, streaked pieces in its neighbors (TB-BA12).
This does not cure the grainy, teal flakes beside a station, which occur with no ice on any trail (Known fault, below). The apron has a
flat top at FlatLiftM, under every trail's interior lift. So a trail draws over its apron, and its frayed end dissolves into it. The
apron's start is square, as at a joined end with no fray, because it lies under the trail.

## Clip

Buildings, at-grade roads, water and tree trunks are holes (`ApronClip`: a signed distance, negative inside). The spine stops with a
square end at the first obstacle that may cut it. `CutAt` never picks a tree or the box that holds the station itself. So the groomed
snow runs up to a lodge's lot or a road, and the clip draws the edge. A runout shorter than MinRunM past the trail's end is dropped.

## Known fault: the ground shows through beside a leveled lot

Grainy, teal flakes with straight edges can show in the aprons, in the smoothing band (8 m) around a station's cut. They are the game's
ground. Measured on one city: over the base heightmap the sheets clear the ground everywhere, so the base ground is not the cause.
The model has a station cut: level ground, then a straight 8 m bank. At the top edge of the bank, its ground stands up to 0.04 m over the aprons.
The sheets are draped on 3.5 m texels, and the camera's height cascades draw the cut finer. An apron's flat top is only FlatLiftM over the
read ground. StationBank holes only banks steeper than BankGrade as read, so a low bank keeps its sheet. Not proven: the drawn
heights themselves were not read.
