# Changelog

Newest release first. Every release entry is a `## X.Y.Z (PDX version N, YYYY-MM-DD)` heading followed by the
three fixed lines, then the notes. `tests/SaveBatch` (SL-CL) checks them: the newest entry's "Layout versions" line
must equal `SaveLayouts.ChangelogLine` (mod/SkiResortMod/Systems/SaveLayouts.cs), and an entry whose layouts differ
from the previous entry's must say "Do not load in older versions: yes". Rules: docs/research/release-update-
constraints-2026-10-18.md section 3 (patch rules) and section 4 item 9; the test-from-old-save checklist is
docs/research/field/old-save-checklist.md (local docs).

- **Save compatible with previous**: yes = a save made on the previous release loads with nothing lost (checklist
  run); no = say what is lost and why. `n/a` only on the first release.
- **Layout versions**: copy `SaveLayouts.ChangelogLine` (SaveBatch prints a FAIL with the exact text if it differs).
- **Do not load in older versions**: yes whenever any layout version went up (players can pick an older version on
  Paradox Mods; an older build reading a longer block throws "Data size mismatch"), or a new persisted type or a new
  prefab that an older build would turn into a placeholder was added. Then say it in the notes too.

Template (copy above the newest entry):

```
## X.Y.Z (PDX version N, YYYY-MM-DD)
- Save compatible with previous: yes
- Layout versions: Binding 1, TreeMember 2, SeasonPass 1, HistoryMonth 2, MonthInProgress 2, RunPropMember 1, RunPropSettings 1, LodgeNumber 1, TrackSnow 1, RunName 1, MergedLodge 1
- Do not load in older versions: no

Notes...
```

<!-- TODO(lead): the 1.1.0 line "Trails do not load in older versions. A save made before Keep trails still loads in 1.0.5 with its old runs,
but the glade trees of those runs lose their run" and the line "When a load in an older version removed trails, the hub says how many"
are UNVERIFIED until the old-save round runs path D (a 1.1 save loaded in pack 1.0.5). Keep, fix or drop them from its result.
The "Saves from a newer version" group was dropped: no release newer than 1.1 exists (DECISIONS 770.6). -->

## 1.1.0 (unreleased)

- Save compatible with previous: yes
- Layout versions: Binding 1, TreeMember 2, SeasonPass 1, HistoryMonth 2, MonthInProgress 2, RunPropMember 1, RunPropSettings 1, LodgeNumber 1, TrackSnow 1, RunName 1, MergedLodge 1, TrackPack 2, RulesStamp 1, PassPlan 1, PassArea 1, CustodyVehicle 1, LiftService 1, Trail 1, TrailPoint 1, TrailSnow 1, CoverageRow 1, Converted 1, Ability 1, TrailHazard 1, TrailNumber 1, TrailFeature 1
- Do not load in older versions: yes

<!-- box -->
**Skiers:**
- Skiers line up at the lifts, ride the chairs, cabins and trams, and ski from trail to trail back to a lift.
- Each skier has an ability from beginner to expert. Experts ski fast, beginners slowly. Residents learn at the ski school.
- Skiers dress for winter, eat lunch on the lodge decks and walk to the lift with their skis on the shoulder.
- Gondola cabins carry skis in door holders.

**Trails:**
- Draw a trail with a brush stroke. Each trail has a rating, a number, signs and its own snow.
- Trails join where they meet. A Connect button joins loose ends, and skiers change trails at every join.
- Terrain parks with kickers, rails, boxes and a halfpipe. Bowls painted with a brush.
- A trail map as a flat plan or a painted panorama, saved as a picture or a poster.
- Natural trails show the game's own snow.

**Mountain:**
- Avalanche danger, slides that bury trails and roads, snow sheds and storm stops on the lifts.
- After closing, the ski patrol sweeps the open trails. Ski patrol calls in staff from home when it needs them.
- Floodlights at dusk and groomers at night.

**Seasons and snow:**
- The Today page has a snow report with a snow stake: depth, new snow, season snowfall and temperature.
- Trails open with the first deep snow and close one at a time in spring. In summer only the aerial tram runs.

**Lifts and looks:**
- Fixed-grip chairs ride 15 m apart, like a real lift. A power cut holds the lift, and riders get off after one hour.
- Clock hands on the Grand Lodge tower and the tram base follow the game clock.
- New or refined models: gondola cabin, gondola top station, chairlift top terminal, Grand Lodge, Ski School, snow gun lance, tram stations.

**Hub:**
- People in line at each lift, a list of the day's events, and a problem row for every loose trail end.
- The header says Open, Limited, Closed for the night or Closed for the season.

**Older saves:**
- The first load of an older save offers to turn its painted runs into trails and bowls, with a preview. The game writes a backup save first.

**Before you uninstall:**
- Use Delete all ski resort content in the mod's Options, then save the city. A save made without the mod loses its trails and their names.
<!-- /box -->

**Hub:**
- The hub's build strip has five fixed families: Lifts, Trails, Lodges, Services and Safety. A click on the open family closes the strip.
- A running tool shows its options in the build strip as labeled rows. More options holds the rest. The strip keeps one height and never scrolls.
- The status line shows the running tool's keys as set under Options, Keybindings. The Slope colors and Mergeable buildings toggles sit at its end.
- In the trail tool's Park mode, click a groomed trail on the map to build its terrain park features.
- Snow sheds are one tile in the Safety family. Its Width row picks 8, 16 or 24 m.
- The safety net fence is now in the hub's Safety family only. It left the Pathways menu of the game's toolbar. Fences already built stay.
- A problem row such as No power names the attraction the ski area reaches once the problem is fixed. Two lifts with the same problem share one row.
- In the Resort Planner, a group's switched-on cat tracks count toward its green trails, as a green way home.
- The header reads Open, Limited, Closed for the night or Closed for the season. A closed season names the month the ski area opens.
- A lift shows how many people stand in line, never minutes. A line that grows too long becomes a problem row, and its lever says to add a lift beside it.
- The Today page lists the day's events: power cuts, riders sent home, the evening sweep, danger changes, slides and storm stops.
- A click on a trail or a skier opens it in the hub. A game object under the cursor comes first.
- A trail that stops short of another trail shows a warning mark in the Trails list. Its Connect button joins the two for free, and a problem row names each loose end.
- The Trails list is sorted by trail number. The Close trail button matches Close lift.
**Trails:**
- Trails are drawn with a brush stroke: drag along the slope, and Ctrl + mouse wheel sets the width.
- The trail tool opens with Ctrl+Shift+T. Options, Keybindings sets another key.
- A trail costs its build fee by width and length. Deleting it refunds everything it paid.
- A right click deletes a trail, and Ctrl+Z undoes the last trail change.
- Delete all ski resort content removes trails too.
- A trail end snaps to a lift station or to another trail, and trails that meet form junctions.
- A trail end snaps to a trail within 25 m of its edge. Skiers change trails wherever two trails meet, also in the middle of a trail.
- A stroke that meets the end of a pending trail joins it, so one trail can be drawn in several strokes. Each stroke is one Ctrl+Z.
- A new trail waits as a pending trail, with its handles and readout, until you click Create or press Enter. Esc discards it.
- The trail tool joins loose ends within reach while you draw, and shows the joins in the preview.
- The trail tool warns when a stroke crosses the lot of a resort building. It refuses a highway or major road. Small and medium roads, tunnels and raised bridges are fine, and crossings already in a save stay.
- Drag a point of a trail to move it, or drag one side to widen or narrow that side. Shift + click splits a trail or joins two that meet. Shift + right click deletes one section.
- Each finished trail shows its rating at once.
- The cat track tool builds its cat tracks as trails.
- Each trail keeps its own snow every 10 m: made snow, grooming, ice and bare spots. Its snow bill follows that snow.
- Trails without snow guns open on 50 cm (20 in) of snow and stay open on 16 cm (6 in). Trails with snow guns still open at 91 cm (3 ft).
- Snow gun beacons light only on a running gun after dark.
- Natural trails show the game's own snow and nothing of ours. A groomed trail draws its snow after its first grooming pass.
- Snowmaking on trails narrower than 42 m was billed for made snow it never got. Now a trail gets the snow it pays for.
- Trails show their snow: corduroy where groomed, packed snow, an icy glaze, and the ground where the snow is gone.
- Snow guns and light masts stand along the edges of trails with snowmaking or lights.
- At night, snow groomers drive the groomed trails and cat tracks.
- The hub's Run tile is now the Trail tile. Its options pick a trail, a bowl or a terrain park, groomed or natural, Snowmaking, Night lights and Signs. The hub no longer paints runs.
- Pick a trail in the hub to edit it, delete it, groom it, or turn its snow guns and lights on or off.
- A trail's tooltip names its stretches with snow too thin to ski, and its icy meters.
- Each groomed or natural trail has a number in its ski area. It stays with the trail through edits and saves. The hub's trail rows and the trail map show it before the name, and Options, Trail numbers turns that off.
- Drawing or widening a trail clears the trees inside it, the same way the Resort Planner does. Glades keep their trees, and cleared trees stay cleared on Undo.
- Trail edges are smooth and gently curved, with round trail ends.
- Trail names and outlines on the terrain grow and shrink with the zoom, like the game's own district names and borders.
- Trail names stay inside narrow, curving trails.

**Snow report:**
- Today shows a snow report with a snow stake. It lists snow depth at the summit and base, new snow in 24 hours, season snowfall and the temperature.
- The Welcome Sign card shows the same snow report.
- New snow in 24 hours counts as settled snow. Season snowfall adds up what fell since the season began.
- The report counts 0.33 m (13 in) of new snow for every hour it snows below freezing.

**Trail map:**
- A trail map shows the ski area from above: trails in their rating colors at their width, natural trails dashed, bowls, lifts, names and the shape of the terrain.
- Open it from the hub's title bar or the Trails tab. Click a name to fly there.
- Its colors follow the grading set in Options, North American or European. Thin and icy stretches show on each trail.
- The terrain under the trails is a smooth shaded relief that shows its slopes from every side and gets whiter toward the summit. Forests show in green and lakes in blue. Up to three spot heights mark the summit, the base and the highest lift tops, in the units set in Options.
- Esc closes the trail map first, then the hub.
- The Trails tab's "Piste map" check box is now called "Ground colors", so it is not mixed up with the trail map.
- The trail map has two views. Plan is the flat map. Panorama paints the mountain like a paper trail map, with trails, lifts, lodges, forests, lakes, the main roads and a frame of stats below.
- Panorama has a Back side view for trails the ridge hides, painted from their own side.
- Save as picture saves the map as a PNG in the game's Screenshots folder, at screen size or as a 4096 by 2560 poster with the stats, the map key and the lifts.
- Roads show on the map by size. Small roads show only near the resort, and the access road to the base carries its name.
- Parking lots show as painted lots with a P badge.
- A numbered trail whose name does not fit shows its number in a disc on its line, and the key lists the name.

**Signs:**
- Trails carry signs: a trailhead sign with the difficulty marker at the top of each trail, and edge poles along groomed trails and cat tracks. The trail's number shows on European grading.
- Sign gantries at trail junctions point to the trails and lifts that leave there, and to lodges nearby. A closed trail reads Closed on them.
- Closed trails get ropes across their entrances with a Closed plate, and an orange X on European grading.
- Merge signs stand where trails join. Caution crosses stand where a cat track crosses a trail. Slow signs stand above a lift base where trails run together.
- Each lift has a status board.
- Options, Trail signs shows or hides all signs. With the Write Everywhere mod, signs show trail names.
- Signs by hand: the Safety family has a Signs tile with kinds such as Caution, Slow, Merge and Rope line. They are saved with the city. Signs Off keeps them, and the automatic signs keep clear of them.

**Terrain parks:**
- Any groomed trail can be a terrain park. Turn it on in the trail's hub rows.
- Build kickers in three sizes, straight and kinked rails, boxes and a halfpipe. Edit features opens the trail tool on that trail: click to build, right click to remove.
- Auto line fills the trail with features that fit its slope and difficulty.
- Each feature needs its own slope and enough trail width, and the tooltip says why one does not fit.
- Features stand while the trail is open. A halfpipe also needs snow guns on its trail and deep snow. Lit halfpipes get floodlights along both walls.
- Features follow their trail through edits. A feature that no longer fits is removed and refunded.
- Turning a terrain park off keeps its features for later, unbuilt and unbilled. Remove all refunds them.
- Terrain parks add to a resort's attraction while a lift serves their trail: the best one by its biggest feature, and a little for each other.
- The trail map marks each terrain park with an orange badge.
- A terrain park has an entrance gate at its first feature.
- A halfpipe has tall flags at its corners.
- A halfpipe fits a gently curving trail. It still needs snow guns on its trail, even ground across and no kink.
- Kickers, rails, boxes and the halfpipe clear the trees where they stand. The trees stay cleared when the features go.

**Bowls:**
- Bowls are painted with a brush: press the trail tool key a second time for the bowl brush, then drag over the slope. Ctrl + mouse wheel sets the brush size.
- Paint over a bowl to grow it. Shift + drag cuts a part out of it, so a stand of trees can stay inside a bowl.
- A bowl costs its build fee by area. Deleting it refunds everything it paid, and Ctrl+Z undoes the last bowl change.
- A bowl is ungroomed natural snow. Skiers enter at its top and leave at its lowest point.

**Runs from older saves:**
- The first load of a save from an older version offers to turn its painted runs into trails and bowls. A preview shows what each run becomes.
- The game writes a backup save before it changes anything.
- The old runs stay on the map, out of service, until you choose Keep trails or Undo conversion. The bulldozer cannot remove them in that time.
- Undo conversion brings the old runs back with what they paid. They stay out of service until they are converted.
- A run that cannot become a trail is removed at Keep trails, and everything it paid comes back.
- Converted runs keep their names, ratings, paid fees, snow and glade trees. Cat tracks keep their graded ground.
- Until you choose, the old runs earn nothing and draw no skiers.
- Trails do not load in older versions. A save made before Keep trails still loads in 1.0.5 with its old runs, but the glade trees of those runs lose their run.
- Runs painted in this version are never offered for conversion.
- When a load in an older version removed trails, the hub says how many.
- Old runs that wait for conversion take no skiers. The hub says Convert old runs, and a closed winter never reads as summer on such a save.
- Converting a save joins the loose trail ends it finds within reach.

**Lifts:**
- Skiers line up at the lifts, ride the chairs, cabins and trams, and get off at the top.
- At closing time, every lift runs until the last skier is off.
- Close lift stops boarding. The lift runs until it is empty, then stops. The choice is saved.
- Lifts limit how many skiers a resort serves a day. When the lifts are the limit, the hub says so.
- A lift line keeps the trees that stand well below its chairs.
- Each lift row shows its last ride: day skiers board until then, never after closing time.
- A lift that gets no skiers says why on its row, for example "No riders: no trail or lift leads to its base".
- A lift the planner built no longer warns that its chairs pass too low.
- Tower and trailhead numbers stay visible as far as the tower or sign they are on.
- Tram stations light their decks with the same floodlights as the other lift stations.
- Tram stations from older saves switch to the new floodlights when the save loads.
- The first chair runs at 09:00.
- Fixed-grip chairs ride about 15 m apart (about 1,800 riders an hour), like a real lift. Older lifts re-space once when the save loads. The chairs of a new lift close up to an even gap.
- On a power cut a lift stops where it is. Riders stay seated for one hour, then get off.
- A tram never jumps. A tram closed mid-line finishes its run to the next station and parks. A reopened tram starts where it stands. Close lift unloads a cabin docked at its base.
- A lift the player closed gives no summer sightseeing.
- Building a lift fells the trees in its station footprints. Lifts from older saves clear their line of trees once when the save loads.
- Gondola cabins have clear glass and a seated interior. Each door has a ski and board holder. Skis ride in the holders of a loaded cabin, and boards ride inside.
- Station plates show a pictogram of the lift type. The fixed-grip base station's power pole stands clear of the loading deck, also on older saves.
- Clock hands on the Grand Lodge tower and on the tram base follow the game clock. They stop with a power cut.
- Tram stations use plain glass with no rooms behind it. The tram base is gray stone, and the tram top stays an open gantry.
- New or refined models: the gondola cabin and grip, the gondola top station and the chairlift top terminal.
- New or refined models: the Grand Lodge, the Ski School and the snow gun lance.

**Skiing:**
- Skiers ski from one trail onto the next where trails meet, all the way down to a lift.
- Skiers pick trails that lead back to a lift and suit their ability. If none suits them, they take the easiest trail that leads back.
- Each skier has an ability, from beginner to expert. Most are intermediate. Children and older citizens start lower.
- Skiers favor trails at their own level, prefer an emptier trail to a crowded one, and often try another trail on the next lap.
- Beginners ski slowly, in long turns across the whole trail. Experts ski fast, in short, quick turns down the fall line.
- One skier in four is a snowboarder, with wider turns.
- Residents who take lessons at a ski school get better over the seasons and move on to harder trails. Their progress is saved.
- Residents also get a little better with every day they ski. Lessons stay the bigger step.
- Citizens born in the city once it has a ski resort start as beginners and learn at the ski school. Children and teens learn faster.
- Children on a ski holiday ski better than children who live in the city.
- A skier keeps the same ability and line after a save and load.
- Trail wear follows the skiers who really ski each trail.
- The trail tooltip says when a trail's end leads to no lift. Skiers who finish that trail go home.
- A lift that starts near the top of another lift now gets skiers from it: they glide over to its line, no trail or path needed in between.
- The Skiing tooltip of a lift says when no trail and no other lift starts at its top.
- Skiers walk from their lodge to the lift line with their skis or board on the shoulder, and walk back to the lodge at the end of their day. Walks go around buildings, and a lodge's forecourt is walkable.
- When no walkable way exists or it is too long, skiers go to the line out of sight.
- Skiers carry their pair of skis together on one shoulder, base to base.
- Riders keep their skis on their feet in the line and on the chair. The skis hang from the seat, and the poles stay in their hands.
- Skiers walk back to their lodge however their day ends: at a lift base, at a lift top, or as a family.
- Walks keep off the roads.
- Families ride a lift together and ski as a group.
- A typical skier rides 3 to 4 laps a day. Advanced skiers ski faster and ride more laps than beginners.
- Skiers and snowboarders on the snow wear winter clothes from the game's own outfits: jackets or coats, long pants and boots. No shorts, skirts or sandals.
- Skiers can take a trail that starts on the side of another trail, the same way they take the next trail at an end. One decision per fork, and a family decides together.
- Skiers can walk through parking lots on the way to the lift.
- In summer nobody carries skis or boards. Ski racks on the lodges stand empty, with pegs.
- Skiers explore connected lifts, avoid long lines and still lap a favorite, instead of crowding the lift next to their lodge.
- Local skiers come mostly in the morning, so more of them are on the hill by 11:00. Options, Early skiers turns that off.
- Around midday, skiers stop for lunch at a lodge near a lift station, then ski on. They sit at the tables and benches on the lodge's deck and eat inside when the deck is full. Seats limit how many eat at once, and a family eats together.
- Lunches start between 11:15 and 13:45. A lunch lasts 45 to 75 minutes. A skier who finds no seat by then skips lunch. The lodge rows in the hub show who eats there and how many lunches the day had.
- On a powder day, more skiers come between 5 and 9 in the morning, and the lines at the lifts grow. The Today list notes it when 20 or more wait at a lift.

**Ski patrol:**
- After closing, patrollers ride up after the last skier and ski the open trails, hardest first, up to four trails per patroller on duty.
- Patrol staff keep their jobs, homes and pay.
- When too few patrollers are on duty at a night close, the patrol calls staff in from home, with a standby for each, and staff who come in later go first.
- Staff who live far from their lift get the call at 13:00, so they reach it in daylight. A patroller still at work fills a place nobody at home can reach in time.
- A patrol hut covers 12 ha of trails within 1 km of their tops, a patrol HQ 24 ha. The hub's Mountain page shows the share of trails under patrol cover.

**Avalanches:**
- Each trail has an avalanche danger from fresh snow, warm spells and its steepest stretch. The hub shows the highest danger in each ski area, from Low to Extreme.
- A trail under patrol cover opens late after morning avalanche control. A trail without cover closes while its danger is high. Skiers already on it ski out.
- Without cover, a dangerous trail can slide in the early morning, when nobody is on it and the city's Natural disasters setting is on. A slide throws up a white cloud and rumbles.
- A slide buries a stretch of the trail with debris. The trail stays closed until the debris is cleared: 12 hours with a patrol building in the ski area, 36 hours without.
- Lifts whose lines cross the debris close for the same time. A lift stops when its station is destroyed.
- A slide can destroy up to 3 buildings in its path, including houses and other city buildings. Welcome Signs are spared.
- During a storm, lifts high on the mountain stop and run again after it. Chairs stop first and trams last.
- The hub says why a trail or lift is closed and when it reopens, and the Today list names each slide, closure and storm stop.
- During lift hours, an open trail without patrol cover can slide too, though rarely. Skiers above its start zone make it more likely.
- A slide that catches skiers can injure up to 2 of them, or 1 with a patrol building in the ski area. An ambulance takes them to a hospital.
- Dense forest around the top of a trail lowers its danger.
- An experts-only trail opens 2 hours later when the ski area's danger is Considerable, and stays closed at High.
- A slide that reaches a road leaves debris on it. Cars drive at half speed until a road crew clears it, at the latest after 24 hours.
- While debris blocks the road to a Welcome Sign or a base station, no new guests arrive at that ski area. The hub names the road.
- A slide that reaches a railway or tram track halves the trains' speed there until a crew clears it, at the latest after 24 hours. Debris on a footpath does not slow walkers.
- New snow sheds in three widths, 8, 16 and 24 m: a concrete gallery with an earth roof over a road, railway or path. A slide leaves no debris under a shed.
- A shed covers a road, railway or path only at its own height. While a shed is drawn, its tooltip names a road that runs above or below it.
- A slide runs under bridges: a road, railway or path more than 5 m above the ground gets no debris.
- Avalanche debris has a new look: rounded blocks of many sizes, a crown where the slide broke off, a longer start zone on long slides, and dirt where it crossed thin snow or trees.
- The Today list names roads with debris, says when they are clear again, and counts the trails the evening sweep covered.

**Chirper:**
- Mountain Report and Ski Patrol post in Chirper about opening days, powder days, record days, new lifts and lifts without power. Locals post when they ski their first black trail. At most three posts come each day.
- Each avalanche gets one post with its most serious news, at most 2 a day. After the evening sweep, Ski Patrol posts an all clear when it covered every open trail, and says how many it covered when it did not.


**Seasons:**
- Each ski area has one season state. The hub, the lifts, the bills and the skiers all follow it. Cat tracks alone do not keep an area open.
- Trails open at the 07:00 check once they have the snow, from one month before the climate's winter. In spring the snow thaws over weeks and trails close one at a time.
- In summer only the aerial tram runs, for sightseeing. A lodge within 400 m feeds it and stays open all summer.
- A closed ski area adds nothing for its held lifts. In the off season a lodge counts a quarter of its winter value toward the attraction, and the hub says so.
- Parasols, deck chairs, tables and heaters stay out on the lodge decks all year, so a winter deck is lively.
**Options:**
- The options "Runs need snow top to bottom" and "Moving parts for older lift stations" are gone. Both rules are always on.
- The cold weather option is now a threshold slider, -10 to -40 °C. Your old setting carries over.
- New option "Snow on trails" shows or hides the snow on trails.
- New option "Guns and lights along trails" sets how many snow guns and light masts stand along trails.
- New options: Mountain hazards, Hazard frequency (25 to 200 %), Avalanches and Storm holds, Lunch break, Powder-day rush, Early skiers, Trail signs, Trail numbers, and Chirps from ski areas. Hazard frequency sets how often hazards come. The others turn their feature on or off.
- New option "Avalanches can injure people", on by default. Off, it also turns off the slides during lift hours.


**Speed:**
- Editing a trail re-plans only the trails next to it. Loading a city spreads its first work over several frames.

**Uninstall:**
- A save made without the mod loses its trails and their names. Use Delete all ski resort content in Options before you remove the mod, then save the city.
**Money:**
- Resort income now shows on the Park Fees line of the Budget instead of Public Transport Fees. Income booked before this version stays on the old line, so a year's chart splits between the two.
- If a park district covers your ski area, guests who paid its entry fee skip the lift ticket.
- A lift without power bills 25 % and has no line. A lift held for the season bills 25 %. A lift that runs while its area has no counted trail, such as the summer tram, bills in full.

**Lodges:**
- Off-road lodges no longer need a power line. They work without one and take power when a line reaches them.
- The Grand Lodge shows lit hotel-room windows at night. Its entrance canopy roof is no longer black, and its clock tower is walnut with brown trim.
- The Swanky Summit Lodge, Chalet Lodge, A-Frame Day Lodge, Mountain Hut, Ski Patrol HQ and Ski Patrol Hut light their rooms at night. A lodge glows while it is open and its guests are inside, then keeps a few rooms lit after closing. Patrol buildings stay lit all night.

**Glades:**
- Glade trees stay off cat tracks.

## 1.0.5 (PDX version 6, 2026-12-03)

- Save compatible with previous: yes
- Layout versions: Binding 1, TreeMember 2, SeasonPass 1, HistoryMonth 2, MonthInProgress 2, RunPropMember 1, RunPropSettings 1, LodgeNumber 1, TrackSnow 1, RunName 1, MergedLodge 1, TrackPack 2, RulesStamp 1, PassPlan 1, PassArea 1
- Do not load in older versions: no

**Game version 1.7.0:**
- The mod works on game version 1.7.0 (the Park Adventures update).
- Build lifts in the Resort Planner works again.
- Resort buildings run at full efficiency again. The game's new park maintenance does not apply to them, and they show no "Low maintenance", "No visitors" or "Too crowded" icons.
- Ski days last as long as before, and tourists ski again.
- The guest count counts skiers only.
- Runs and cat tracks draw over the ground in the right order again, also in old saves.
- The coach shows its livery again.
- Safety fences span ridges and gullies again.
- Runs open in Edit mode. The game's new Replace mode is not available for runs.

**Lodges and parking:**
- Lodges have seats: A-frame 100, Hut 55, Mid 200, Summit 135, Grand 300. Town visitors and skiers on their lunch break share them.
- Parking near a lodge limits how many skiers come by car. When the lots are full, the hub names parking as the limit. Skiers who walk or come by bus are not limited by parking.
- Old resorts with little parking near their lodges may see fewer car skiers.
- The bus depot no longer draws town visitors.

## 1.0.4 (PDX version 5, 2026-11-22)

- Save compatible with previous: yes
- Layout versions: Binding 1, TreeMember 2, SeasonPass 1, HistoryMonth 2, MonthInProgress 2, RunPropMember 1, RunPropSettings 1, LodgeNumber 1, TrackSnow 1, RunName 1, MergedLodge 1, TrackPack 2, RulesStamp 1, PassPlan 1, PassArea 1
- Do not load in older versions: yes

**Prices per ski area:**
- Each ski area has its own lift ticket price and its own season pass plan, set in its Finances view.
- A pass plan has an early price, a rise size (up to +50 %, at most 3 rises) and a 12-month strip of the months on sale and the months a price rise starts.
- Passes for the next season can go on sale from July. Late in the winter fewer households buy: the less winter is left, the fewer buyers.
- Once a season's sales start, its prices stay as planned. A change applies from the next season, and the Finances view shows it.
- A pass is good at the ski area that sold it. Passes of areas that use the default prices are good at every such area.
- Pass sales count at each household's nearest ski area.
- The price lines say in plain words how many guests a ticket price turns away and how many buyers a pass price puts off.
- With a lift ticket price of 0, the pass controls stay in place, dimmed: there are no pass sales while lift tickets are off.
- The Options prices are now the default for every ski area that has no price of its own. Lowering the default pass price after a season's sales started applies from the next season.
- Old saves keep today's prices and calendar until you change an area's prices.

**Hub:**
- Long views turn pages with a footer row: Back on the left, dots in the middle, and a button on the right that names the next page (for example "Income and costs").
- The view stays on the rows you are looking at while you change a price.
- The Net row tooltip in History is short: year over year.
- With Snow visuals off in the game's Options, the Runs view says that the runs still work but show no snow.
- A price slider no longer jumps back to its old value for a moment while the game is paused.
- A click on the build strip arrow while a build tool is on ends the tool and closes the strip.
- The pass lines show the early price and the price on sale now with its rise. The Demand word judges the price on sale now.
- After a load, the Finances demand and tourist share lines wait for the first ski day instead of showing a stale word.
- "Pass holder visits" counts visits by pass holders. The Passes sold tooltip gives the average price paid.

**Tourism:**
- Cold weather no longer keeps tourists away while a ski area is open: the game's cold cut on new tourists now starts at -30 °C instead of -10 °C (new option, on by default).

**Snow and runs:**
- Runs now open only with snow from top to bottom, with the run details in the Hub showing which stretches are thin.
- Snow guns now build a base on bare ground up to about 3 °C (37 °F). Before, that snow melted as fast as the guns made it. Snowmaking runs and cat tracks in mild climates open sooner and stay open longer.

**Slope colors:**
- New slope colors, off by default: the ground within 300 m of the cursor shows its slope in the run colors. The hub's Runs tab has a Slope colors button, and a key can be bound.
- The run heat-map while you draw has smooth edges, like the slope colors.

**Lifts:**
- Fixed-grip chairlift bullwheels now turn with the rope. They stand still while the lift is stopped or the game is paused.
- New fixed-grip station art: the rope enters the station with no gap, at the line cable's width, and the base station's nose sheave train tilts with the first span.
- On the fixed-grip base station, the communication wire from the towers now ends at a junction box instead of in midair.
- Every lift base station has a low-voltage service pole and an electrical box.

**Buildings and art:**
- New textures on the lodges, the Ski School, the patrol buildings, the Ski Bus Depot, the lift stations, the aerial tram and the Welcome Sign.
- Sharper roofs on the aerial tram, detachable quad and gondola stations and on the A-Frame Day Lodge.
- See-through gaps in walls and roof edges are closed.
- The Swanky Grand Lodge has darker walnut walls with chocolate gables, and its clock tower has a belfry.
- The moss on the Swanky Summit Lodge's terrace side fades in softly.
- The fixed-grip counterweight is matte concrete instead of shiny paint.
- The Ski School has a new pictogram: a skier on a sign tile.
- The Welcome Sign is cleaned up: new header lettering, the new mark and new colors.

## 1.0.3 (PDX version 4, 2026-11-19)

- Save compatible with previous: yes
- Layout versions: Binding 1, TreeMember 2, SeasonPass 1, HistoryMonth 2, MonthInProgress 2, RunPropMember 1, RunPropSettings 1, LodgeNumber 1, TrackSnow 1, RunName 1, MergedLodge 1, TrackPack 2, RulesStamp 1
- Do not load in older versions: no

**Season passes:**
- Passes go on sale before the winter and sell for four months. The price rises 15 % halfway through.
- Sales end in the fifth month of the season. Guests who first arrive after that pay day tickets.
- Tourists can now ski on a destination pass. They pay a reduced day fee, never skip a ski day over the price, and the fee counts as pass income.
- The Finances view shows how long passes stay on sale, and the destination fee with the share of tourists on a pass.
- Pass texts in the Finances and Guests views are reworded ("On a pass", "Season passes sold").

**Lift tickets:**
- Tourist groups that the game sends on outings now react to the ticket price. Above the default ticket some walk away, about half at the highest ticket.
- The Guests view counts them as "Turned away by price".

**Lodges:**
- Lodge spending now follows the ticket price, damped: a higher ticket brings more per guest, but less than the ticket rises. At the default ticket nothing changes.

**History:**
- A revenue chart in the season block: income and costs by part on one scale, the net gap between them, and the pass share of lift income. Each part has a tooltip.

**Behind the scenes:**
- The mod now carries its real version number (1.0.3) instead of 1.0.0, so Skyve and the game show the right version.
- Saves from 1.0.0 to 1.0.2 load as before.

## 1.0.2 (PDX version 3, 2026-11-18)

- Save compatible with previous: yes
- Layout versions: Binding 1, TreeMember 2, SeasonPass 1, HistoryMonth 2, MonthInProgress 2, RunPropMember 1, RunPropSettings 1, LodgeNumber 1, TrackSnow 1, RunName 1, MergedLodge 1, TrackPack 2, RulesStamp 1
- Do not load in older versions: yes

**What you may notice on load:**
- Some runs may change difficulty band, mostly from black to blue, under the new rating rule (Runs, below).
- The season pass is now set as a price. Your Options value carries over as that price.

**Saves:**
- What you build from now on remembers the version that built it, so a later update can bring older objects up to date.
- A city saved with 1.0.2 still loads in 1.0.1, but that version forgets which version built what.

**Sync resort:**
- When an update changes how resort objects look, the Attraction view lists the out-of-date ones under "Sync resort". First: Patrol Huts from before 1.0.1 get their firewood pile.
- Sync is free, per object, and has no undo.

**Prices:**
- Sliders in the Finances view for the lift ticket price and the season pass price.
- The ticket price shows one demand word, from unaffected to very low. Its tooltip says how many fewer guests come.
- Season pass price: 20 to 2,000, default 400. Above 4 day tickets' worth, fewer households buy one.
- Season passes go on sale in August (the season's second month), whether or not anything is open yet. Households judge the resort as if it were fully open.
- Ticket tolerance reads the same everywhere: 40, 60 with a Chalet Lodge, 80 with a Swanky Summit or Grand Lodge.
- Tooltips name the lever, such as "build better lodges".

**Hub:**
- Sliders for snow gun and light spacing on runs, and for tree density.
- History: a "This season so far" block with totals, the best month, the average ticket and the income and cost mix, against last season.
- Snow report on the Welcome Sign card and in the status tooltip: summit and base, snow depth, temperature, new snow and season snowfall.
- "Closed for the summer" in the off-season, instead of "Too warm for snow".
- Lodges and the school closed for the off-season are no longer listed as a problem.
- "Ski-day cars not arriving" names the main cause: no route, stuck on the way, never left home, or out of time.
- The merge card shows only with the hub open. Tiers the city cannot pay for are blocked.
- The build strip keeps its size: a tab click never closes it, the chevron does.
- One height for all text buttons. The Resort Planner's features are check boxes.
- The Start card says a lift needs low-voltage power.
- The full problem list moves the view down instead of covering it.

**Tourism:**
- Resort tourism bonus: ski areas raise the whole city's attractiveness, as an airport does. Up to 10 % by default (Options, 0 to 20 %, 0 turns it off). It brings tourists to the city, not skiers to the runs.
- New Attraction view rows: tourists in the city, guests at resort hotels (merged buildings), and the tourist spending the ski area draws.
- "City tourist income" is now "Tourist spending" and shows under Tourism Overhaul too. It is spending at city businesses, so it stays out of the resort's net.

**Runs:**
- Blue runs are easier to get: a steep pitch makes a run black only when it is 40 m or longer. A narrow steep spot, such as a cat track bank, no longer does.
- While you draw, the rating reads "(so far)" until the outline is closed.
- Black and double black shading is easier to see in evening light.
- A run that costs more than the city has shows the game's no-money icon.
- Run labels change color when you switch the run grading.
- Runs that cannot be rated are pale orange, apart from the orange ski route.

**Snow:**
- Snow guns build a 2 m base, then stop, and start again below 1.95 m. Runs stay open longer through a thaw.
- Made snow melts at the game's own rate, on runs and cat tracks alike. A run and a cat track over the same height open together, at any game speed.
- Some narrow runs that never opened on made snow now do.
- A cat track pays snowmaking for the part of it the guns work on.
- After a load the snow guns continue as they were: no plume flash, no missed bill.

**Groomers and lights:**
- Groomers work from dusk to dawn. They arrive one after another, nearest first, and leave at dawn.
- Groomers leave a cat track below 80 % snow cover, so they no longer drive on grass.
- On short cat tracks, groomers rest at each end.
- Run floodlights, snow gun beacons and groomer lamps turn on at dusk, like street lights, instead of at 18:00.

**Lift tool:**
- Lifts can cross at 15°, down from 20°.
- Right click a tower to remove it. Right click elsewhere or Esc still steps back.
- A line the city cannot pay for says so.

**Buildings:**
- Placing a lodge, the ski school or a patrol building no longer opens the Happiness view.
- A merged building's goods trade no longer makes the ski area's efficiency jump off-season.
- The Ski Bus roof roundel reads right from every side.
- Menu and Find It icons show the building alone, like vanilla.

**Options:**
- The ski area radius is measured from the Welcome Sign in a straight line, not along roads.

## 1.0.1 (PDX version 2, 2026-11-16)
- Save compatible with previous: yes
- Layout versions: Binding 1, TreeMember 2, SeasonPass 1, HistoryMonth 2, MonthInProgress 2, RunPropMember 1, RunPropSettings 1, LodgeNumber 1, TrackSnow 1, RunName 1, MergedLodge 1, TrackPack 2
- Do not load in older versions: yes

**Resort Planner:**
- No more long green lines outside the region while planning.
- The lift list scrolls, and the steps read in a clearer order.
- The planner stays open when you build a lift that needs hand placement.
- No station on top of another station.
- Runs reach the run they join, and cat tracks come out in one piece.
- The planner is on by default.

**Hub:**
- Fly to an unfinished lift.
- Click a run to go to it.
- Mountain stats.
- Clearer wording when the ski school is not working, for example off-season.
- Warnings say "open" when the runs exist but are all closed, for example "no open green run or cat track".
- The Mountain section labels its number: "Vertical drop".
- An open cat track counts as the ski school's run. Cat tracks do not count toward Variety.

**Units:**
- Degrees for slopes everywhere.
- Four display options: run grading, lengths and elevation, and weather are Auto by default (grading follows the city's map theme, the units follow the game's setting). Slope shows degrees by default.
- European grading: green, blue, red, black, ski route.
- Imperial lengths switch from yards to miles at 500 yd.

**Assets:**
- Staff Only signs on the doors.
- New flags.
- Patrol Hut firewood.
- 3D icons.
- The Chalet, A-Frame and Grand run off-grid when a cat track links them to a road lodge or bus depot.
- New thumbnail and launcher icon.

**Season:**
- A run or cat track needs real snow to read Open, with clearer snow text.
- Snow guns on cat tracks now work like the guns on runs: they follow the air temperature, and they need about one game hour to build the snow.
- The planner's tree filler keeps out of lift corridors, the tram's too.

**Economy:**
- Ticket default 80 to 100, season pass x2 to x4.
- Lodges and the school close off-season (an option).
- Cat tracks pay snowmaking only while their guns make snow.
- Guests without a car who live far from every lodge start at the bus depot.

**Ski way:**
- A narrow grading mode in the cat track tool: the Ski way button in the hub's Runs tab, or Ctrl+Shift+J.

**Behind the scenes:**
- Dev-only screens out of the release build.
- Lift towers keep their saved shape on load.
- Less log noise.
- Saves from 1.0.0 load fine.

## 1.0.0 (PDX version 1, 2026-11-12)
- Save compatible with previous: n/a (first release)
- Layout versions: Binding 1, TreeMember 2, SeasonPass 1, HistoryMonth 2, MonthInProgress 2, RunPropMember 1, RunPropSettings 1, LodgeNumber 1, TrackSnow 1, RunName 1, MergedLodge 1
- Do not load in older versions: no

First public release. Every feature, number and setting is on the docs site: https://theotherwildcathighboy.github.io/ModularSkiResort

## Beta notes (pre-release, not a release entry)
Early beta builds only: the first working chairlift network (drawn line, station snapping, sagging cable) and snow-line
groundwork. Everything above came after. Beta saves are not supported by the first public release.
