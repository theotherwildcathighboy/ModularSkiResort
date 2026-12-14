# BaseApronRules: how the groomed runout between a trail end and a lift station is picked, shaped, drawn and clipped

Without an apron, a trail that ends near a lift station stops as a round tongue of snow 20-80 m short of the station, with ungroomed
ground between. `BaseApronRules` gives an unjoined trail end within reach of a station a groomed runout: the downhill end near a base
station, the uphill end near a top station. The runout is a second, flat ribbon (`TrailRibbonSystem.Apron.cs`) that
`TrailRibbonRules.Lay` lays on a derived shape. The shape starts under the trail's own end, runs on to the station and flares to the
station's keep-clear ring plus WrapM on each side. The runouts of one station overlap there, so the base reads as one groomed area
around the lift. Nothing is saved: the shape follows the trail, the station and the obstacles at every build. Tests: tests/TrailBatch
(TB-BA*).

## Pick

The end takes the nearest station of its kind within the reach (BaseReachM, TopReachM) that lies ahead of the end, at most MaxTurnDeg
off the end's outward direction.

## Shape

`UnderOf(...)` runs back along the trail, under its round end and its fray. Then a quadratic Bezier leaves the trail along the trail's
own direction and ends TipPastM past the station's center. Under the trail, the width is the trail's width less 2 x UnderInsetM. The
last FlareShare of the curve flares (smoothstep) to 2 x (keep-clear radius + WrapM). A width never exceeds 2 x FoldShare x the local bend
radius, so no row folds over its neighbor.

## Look

The apron takes the look of the trail's end segment, always groomed, because a base area is groomed whatever the trail is. It has a flat
top at FlatLiftM, under every trail's interior lift, so a trail draws over its apron and its frayed end dissolves into it. Its start is
square (as at a joined end, with no fray), because it lies under the trail.

## Clip

Buildings, at-grade roads, water and tree trunks are holes (`ApronClip`: a signed distance, negative inside). The spine stops at the
first obstacle that may cut it (`CutAt`: never a tree, never the box that holds the station itself) with a square end. So the groomed
snow runs up to a lodge's lot or a road, and the clip draws the edge. A runout shorter than MinRunM past the trail's end is dropped.
