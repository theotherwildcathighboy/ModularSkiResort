# TrailMap.tsx: what the map draws and how its labels are placed

## Plan view

- The SVG uses map units 0..TRAIL_MAP_UNITS.
- Terrain (contract 73): the most common code is painted once as the background. Runs of equal codes follow. Each run is the shadow hue toward its elevation band's snow tint. The map is paper while nothing is built.
- Since contract 74, the smooth relief image that C# makes of the same box replaces the cells. It is one `<img>` under the SVG. The cells come back when the image errors or does not load in RELIEF_LOAD_MS. C# hears this through trailMapReliefFailed.
- The image sits at the box the texture holds. Before the first build it is plain paper. It never shows the cells of a box that is being built.
- Bowls and old run areas are tinted outlines.
- Trails are their spines in the rating colors of the grading in use (North American or European). The width is at most STROKE_MAX_U.
- Natural trails are dashed. They are separate polylines with butt caps, and the pattern scales to the stroke. Dash arrays are not proven in Gameface.
- A closed trail is hollow in its rating color (paper core), also one closed for the night or by a hazard. `ShutWatch` reads the live rows and the lift riders, so the plan draws again only when a mark changes. The names keep their places at dusk. Thin and icy stretches are drawn over the spine.
- Lifts are thin dark lines with a square base station and a round top station.
- Spot heights (contract 73) are small HTML text. They are the summit (a triangle), the lowest lift base and the lift tops, at most 3 from C#. They are placed last, after every name. They use the game's height unit (Unit.Height follows its unit setting, as the scale bar's Unit.Length does).
- The scale bar and the north mark are HTML corners. The scale bar sits on a label plate.
- The legend is a paper strip of fixed rows. A third row covers forest and water.

## Names

- Names are HTML buttons over the SVG. Placement is greedy, with up to six spots each (trailMapRules.placeLabels).
- A trail chip carries its rating mark and a rating-colored border. A lift chip has the lift line's color.
- A click flies the camera there (focusRun / focusLift).
- Names rank lifts first, then trails by map length. They keep off station and summit marks.
- When every near spot is taken (a crowded summit), a name takes a leader line to a spot farther out.

## Panorama (contract 78, areas since 111)

- View chips above the picture: Plan and Panorama. A resort that C# splits into areas gets Plan, Whole mountain and one chip for each area that has a lift. Long names take more chip rows (viewRows).
- Plan is the default on each load. A chip asks C# for its picture (trailMapView, trailMapArea). C# paints one picture at a time and keeps the last ones.
- While a picture is painted, the old one stays dimmed under a "Painting the map" plate (panoBusy).
- C# prints the names, marks and pictograms into the picture (PrintMap). It places them again for each picture, so a closer picture shows more names.
- The UI draws one clear click box over each printed name (panoNames). A click flies the camera there, as in Plan. The box of a trail that shows only its number has the trail's name as its tooltip.
- There is no scale bar and no north mark: a perspective view has neither. The compass (see Panel layout) stands in for the north mark. C# keeps its corner free of names (PanoCompassShare).
- The pen at the right end of the chips opens the area card in the place of the facts. For an area it has the name, the view and the poster picture. The lift list moves a lift with its trails to a different area. On the whole mountain the card lists every lift.
- Each change goes to C# at once (trailMapAreaName and the other area triggers). C# paints the pictures that the change touches again.
- An image that errors, or does not load in RELIEF_LOAD_MS, tells C# (trailMapPanoFailed). C# then turns the painted view off for the load and shows Plan. Its chips are disabled with the reason.

## Panel layout

- The panel reads like a paper trail map. Under the picture are a share bar of the trails by rating and a stats block. The stats block shows summit, base, vertical, longest trail, trails, lifts, uphill capacity and snowmaking (trailMapRules mapFrame, the layout as data for the poster).
- Then come the legend in map words (Easy, More difficult, Most difficult, Experts only).
- A services row follows (lodges, lit trails), only when there are any.
- The Plan / Panorama choice is a row of the hub's flat chips above the picture (pickerChip, the chosen one pickerChipOn: the hub's one chosen look).
- The panorama has a small compass top right. The view turns with the lifts, so north needs a mark (contract 79 panoAzDeg).
