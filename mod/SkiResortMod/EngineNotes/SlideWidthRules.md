# SlideWidthRules: the outline of a slide

The drawn snow and the ground that a slide hits come from the same numbers. So no house beside the snow is hit.

## The shape

Outlines mapped from satellite pictures and a path study from Glacier National Park show the same things:

- The start is wide and breaks along a clear line. The track below is narrower.
- A side is smooth over a long stretch and then steps in or out. The two sides do this on their own. Small bites come in some places only.
- The snow is narrow in a gully and wide on open ground.
- The deposit is a tongue that ends in two or three fingers of different length, with notches between them.

Sources: The Cryosphere 13, 3225 (2019), <https://tc.copernicus.org/articles/13/3225/2019/>, and
<https://www.fs.usda.gov/media/218043>.

## How a side is made

`Sides` gives the half width to the left and to the right every 2 m. Each value is a product, as a share of the slide's half width:

| Part | Value |
|---|---|
| Place | 0.94 to 0.76 in the start zone, 0.62 in the track, 0.90 to 0.72 in the deposit |
| Ground beside the path | 0.5 where it rises by 24 % or more, 1.32 where it falls by 20 % or more. Averaged over 18 m to each side |
| Bend | the outer side gets up to 28 % more |
| Uneven edge | steps about 120 m apart (24 %), bulges about 46 m (22 %), bites about 15 m (16 %). Shorter on a small slide |
| Swing | the whole track moves to one side and back, 13 % |

`Uneven` puts its places 0.2 to 1.8 waves apart. A sine has one distance, and the eye finds it at once on a slide 800 m long.

No side is wider than the saved half width, so everything that reads that number still holds. A side moves by 0.8 m per meter at most.

On test ground a size 5 track has a half width of 14 m in a gully. It is 28 m on an even slope and 34 m on a spur.

The deposit is 45 % of the runout up to 110 m, and a quarter of what is longer. Size 4 gets about 151 m, size 5 about 231 m.

## The same slide after a load

The seed is the release point in whole centimeters, as it is saved. The rest comes from the saved length and half width and from the
ground. Nothing new is saved. If the player shapes the ground below, the outline follows it at the next load.

## What it hits

`Rows` turns the sides into cross lines every 2 m. `AvalancheAreaRules.Arrives` tests a footprint against them, and the toe's fingers too.
The danger map does not know which slide will come. So it shows each path as wide as its snow can be at most (`ReachM`).

`SlideSnow` holds the rows and the end of one slide for the game's tests. A slide of the map hands over the rows it was drawn with. A slide on
a trail makes them from its saved record, as the look does. Its start zone hurts nothing: a hit is also within the slide's reach
from the runout (half width plus `AvalancheSizeRules.MarginM`). That reach only cuts at the top, because the snow is never wider.

The starting line is an arch. So the first rows of a trail's slide keep only their part below that line.

| What | Test | Hit by the full width | Hit by the snow |
|---|---|---|---|
| Lodges and stations | footprint, `Hits` with four corners | 16,740, of these 7,637 beside the snow | 8,634 |
| Lifts | line from station to station, `Under` | 10,973, of these 1,413 beside | 9,469 |
| Skiers | place of the carrier, `Hits` | 54,423, of these 36,813 beside | 16,026 |
| Roads, tracks, paths | nine samples, `Hits` | 11,493, of these 1,626 beside | 9,658 |

SkiHazardSystem.Roads.md has the road test. The counts are for made things around 41 slides on 14 real trails (TrailBatch AV-SS1 and AV-SS2). Everything in the middle of the track
is still hit. The drawing rounds its corners, the test does not. So a hit can lie up to 1 m outside the drawn line. At the two outer
corners of the end it is up to about 2 m. What a slide spares did not change: `HazardSlideRules.FateOf` decides after this test. The trails that close go by the
half width (`SlidePathRules.Span`).

No forecast shows the danger to one lift or lodge. The hub names the danger per trail, and the avalanche view leaves ski areas out.

## Cost

Once per slide on the main thread: about 0.25 ms for 660 m of path, on a fast desktop. An hour that chooses a slide asks up to four sizes.
`SlideSnow` of a trail's slide takes about 0.3 ms for 700 m of path.
A test of 1,000 places takes about 1 ms.

A trail's slide keeps its look until a trail or the terrain changes. The pile and the bed take about 10 ms.
The test against the buildings runs in a worker job. Nothing runs per frame.

Tests: TrailBatch AV-SW1 to AV-SW6, and AV-SS1 to AV-SS3 for slides on trails. `TB_SLIDEWIDTH_DIR` draws the outlines.
