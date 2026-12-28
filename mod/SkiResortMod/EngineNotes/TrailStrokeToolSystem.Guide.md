# TrailStrokeToolSystem.Guide: the suggested line of Keep to, its search and its cost

With Keep to set, the trail tool draws a dashed line in the rating's color. It starts at the end of the stroke, or at the cursor before
the press. It leads down to the rim of the Slope colors circle (300 m). The line is an offer. It changes no stroke, and nothing is saved.
The pure search is `TrailGuideRules`. Tests: tests/TrailBatch/TrailGuide.cs (TB-GL*), with the ground of three real mountains.

## The search

The ground is a lattice of 7 m nodes on fixed places of the world, so the line does not shiver while the cursor moves. A state is a node
and one of 32 directions. A step turns by three directions at most, and the price of a turn grows with its square. So one long traverse
wins over many short ones.

A step counts when its grade along the line stays under 80 % of the rating's S limit. The slope across the line is free, because a trail
rates by its own center line when that is easier. A step climbs 8 % at most, at a high price. Closed ground is water, the land outside
the city, a major road, a cliff (over 100 %) and a building lot. Half the trail's width is added to all of them. Lots within 35 m of the
start do not count: a line starts at a lift station.

The goal is the point of the rim with the most drop per cost. Where no step leads to the rim, the floor of a hollow is a goal, too. The
end shown now stays, unless another one is 10 % better.

The path is smoothed like a stroke and rated by `TrailRules.Profile` on the ground of the game. It is then smoothed and rated once more,
because a stroke along the line gets that smoothing, too.

The passes run in turn: 80 % and 90 % of the S limit, then both with short pitches up to the P limit. The last two are 70 % and 60 %.
The first line that keeps the rating wins. The first passes leave room for the hand. In the test a stroke strays 5 m from the line.
A black line stayed black on 161 of 162 starts, a blue one stayed blue on 101 of 125. A green line on steep ground has
little room. Without a line, the tooltip says "No blue line from here", but only where the ground goes down at least 20 m.

A stroke that climbs more than 10 m goes on uphill: the search runs on the heights turned over.

## The worker

One search runs at a time (`Task`, polled like the full grade solve). A new one starts after 10 m of way, and at most every 6 frames. The
main thread copies the terrain rows under the lattice and reads the water nodes. While a water job runs, it asks again in the next frame, up to 20 times. The lots around come from
one query over the buildings, again after 600 frames or a long way. The heights, the lots, the roads and the city limits go into the
lattice on the worker. The Slope colors keep their own tiles, and only while they show, so the search does not use them.

The dashes are cut once per answer. The overlay draws them from the one nearest to the present start on, through the tool's own queue.
The log gets one "[cost] suggested line" line per open of the tool. A failed search turns the line off until the next load.
