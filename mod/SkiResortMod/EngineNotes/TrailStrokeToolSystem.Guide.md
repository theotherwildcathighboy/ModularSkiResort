# TrailStrokeToolSystem.Guide: the suggested line of Keep to, its search and its cost

With Keep to set, the trail tool draws a dashed line in the rating's color. It starts at the end of the stroke, or at the cursor before
the press. It leads down to the rim of the Slope colors circle (300 m). The line is an offer, and nothing is saved.
The pure search is `TrailGuideRules`, the snap onto the line is `TrailGuideFollow`. Tests: tests/TrailBatch/TrailGuide.cs (TB-GL*, TB-GF*),
with the ground of three real mountains.

## The search

The ground is a lattice of 7 m nodes on fixed places of the world, so the line does not shiver while the cursor moves. A state is a node
and one of 32 directions. A step turns by three directions at most, and the price of a turn grows with its square. So one long traverse
wins over many short ones.

A step counts when its grade along the line stays under 80 % of the rating's S limit. The slope across the line is free, because a trail
rates by its own center line when that is easier. A step climbs 8 % at most, at a high price. Closed ground is water, the land outside
the city, a major road, a cliff and a building lot. Half the trail's width is added to all of them. A cliff is ground over 100 % on 14 m,
or a step of 9 m from a node to the next. Rough black ground has steps of 7 m, so a lower limit closes it. The lot of a lift station does
not count within 35 m of the start: a line starts there. Beside another lot only the added width is free, never the lot.

The goal is the point of the rim with the most drop per cost. Where no step leads to the rim, the floor of a hollow is a goal, too. The
end shown now stays, unless another one is 10 % better.

The path is smoothed like a stroke and checked against closed ground again, because the smoothing cuts bends. `TrailRules.Profile` rates it
on the ground of the game. It is then rated once more as the way on of the stroke. A stretch that rates both can start in the stroke, at
most 30 m of drop above its end. So `TrailGuideRules.Tail` takes the stroke back to that height, whatever its length. A stroke that is
past the rating already gets no line.

The passes run in turn: 80 % and 90 % of the S limit, then both with short pitches up to the P limit. The last two are 70 % and 60 %.
The first line that keeps the rating wins. Without a line, the tooltip says "No blue line within 300 m", but only where the ground goes
down at least 20 m.

A stroke that climbs more than 10 m goes on uphill: the search runs on the heights turned over.

## The snap onto the line

The first passes leave room for the hand, but not enough of it. The test draws 325 lines with a hand that strays 5 m from them. Free
drawing rates harder on 17 of 31 green lines, 23 of 128 blue ones and 1 of 166 black ones. With Snapping no stroke rates harder.

The stroke is caught when the cursor stays within 10 m of the line for 25 m of way along it. The part that strayed is put on the line. It
is let go when the cursor is more than 16 m away. After that, 5 m is the limit for the next catch. So a player who leaves the line can
run beside it. A stroke across the line, or the other way along it, makes no way along the line and is never caught. A station, a trail
or a pending piece at the cursor wins over the line. Without Snapping the hand is free.

While the stroke is near the line, no search starts from the stroke: the line has to stand still. When less than 150 m of it is left, a
search continues it from its end. Its first turn is no sharper than any other, and it is rated with the stroke and the rest of the line.

## The worker

One search runs at a time (`Task`, polled like the full grade solve). A new one starts after 10 m of way, and at most every 6 frames. The
main thread copies the terrain rows under the lattice and the stroke's tail, and reads the water nodes. The lots come from the static
object search tree: only objects with a lot, only around the circle, again after 600 frames or 100 m. While a job writes the water or the
tree, nothing is read and nothing waits: the next frame asks again. The heights, the lots, the roads and the city limits go into the
lattice on the worker. The Slope colors keep their own tiles, and only while they show, so the search does not use them.

The dashes are cut once per answer. The overlay draws them from the one nearest to the present start on, through the tool's own queue.
The log gets one "[cost] suggested line" line per open of the tool. An exception in the search, the snap or the drawing turns the line
off until the next load, never the tool. A search from before a load or a close carries an old key, and its answer is dropped.
