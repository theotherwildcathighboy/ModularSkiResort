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

## 1.2.0 (unreleased)

- Save compatible with previous: yes
- Layout versions: Binding 1, TreeMember 2, SeasonPass 1, HistoryMonth 2, MonthInProgress 2, RunPropMember 1, RunPropSettings 1, LodgeNumber 1, TrackSnow 1, RunName 1, MergedLodge 1, TrackPack 2, RulesStamp 1, PassPlan 1, PassArea 1, CustodyVehicle 1, LiftService 1, Trail 1, TrailPoint 1, TrailSnow 1, CoverageRow 1, Converted 1, Ability 1, TrailHazard 1, TrailNumber 1, TrailFeature 1, SeasonOpened 1, LiftNumber 1, MapArea 1, MapLift 1, GroomingShed 1, PumpHouse 1, TrailSlide 1, SnowOrder 1, MapSlide 1, SeasonMonth 1, Setting 1, News 1, AvalancheCannon 1, Record 1, TrailLoad 1
- Do not load in older versions: yes

**New lift: T-bar:**
- The T-bar pulls two guests at a time up the slope on their skis. It is the cheapest lift. The base station costs 30,000 and the top station 15,000. The upkeep is 650 a month plus 250 per km.
- It is a good first lift for a small hill. It carries fewer guests than a chairlift, about 1,200 an hour, and its score value is 3. A fixed-grip chairlift has 6.
- Storms never stop a T-bar.
- A T-bar that serves a terrain park adds 4 to the score of its ski area.
- The guests ride up on a track of packed snow under the rope. When no trail is open, and all summer, the T-bar stands still.
- A T-bar needs even ground and can be up to 1,200 m long. The lift tool tells you when a slope is too steep, dips down or tilts too much to the side.
- No road, track, path or water may cross its line. A bridge at least 7 m above the ground is fine.
- A T-bar can pass under another lift, but not over one.

**Gondola with a mid station:**
- Two gondolas now join at a mid station. Place the base station of the second gondola near the front of the first one's top station: it snaps into place, front to front and on one level. It also works the other way around.
- The upper gondola can go straight on or turn left or right. Choose it in the Lifts tab, or rotate the station while it is snapped.
- The cabins run through the mid station, and guests who go on stay in their seats. Others get off and on there. Trails can start there.
- You can close each gondola alone. Then the cabins of both turn around at the mid station, and guests change there.
- The upper gondola gets its power from the lower one. It needs no power line of its own.
- The hub shows the two gondolas together.
- Guests can ride down over the mid station too. Skiers whose day ends there ride down to their lodge.
- When the hill behind the mid station is too steep for a gondola, the preview is red and says so.
- Two gondolas that already stand front to front in your city count as well. Their cabins still turn around there. Build one of the two stations again, and they run through.

**The lifts make sounds:**
- Zoom in and you hear the motor at the base station and the wheels as a chair or cabin passes a tower. Most of the sounds are recordings of real lifts.
- A lift that stands still is silent. The World volume slider of the game sets how loud they are.

**New buildings: grooming shed and pump house:**
- The grooming shed's snow groomers groom your trails at night. It holds up to 4 groomers, and each grooms about 6 hectares a night.
- The pump house gives the snow guns their water. It holds up to 4 pumps, and each supplies about 6 hectares, more in very cold air.
- A new city needs both buildings to groom and to make snow. Your existing cities can do without them until their next ski season opens. The hub names the month.
- The grooming shed costs 60,000 and the pump house 45,000. Once your city needs them, trails pay only a quarter of their monthly charge for grooming and snowmaking.
- The groomers stand at the shed by day, drive to the trails after dark and come back. They go around park features, signs, trees and buildings.
- While you place or select one of the two buildings, colors on the trails show which trails it covers.
- The hub lists the trails with snow guns in the order they get snow. You can change that order.
- New trails get snow guns automatically once their ski area has a pump house. The trail fee includes them, and the Snowmaking check turns them off.
- In the Resort Planner, "Snowmaking near the base" starts checked when the ski area has a pump house.
- When a pump house stands and open groomed trails have no snow guns, the Buildings view has a button that adds them. It shows the price, and a second click confirms.
- Before you pay for snow guns, the tooltip shows the area they cover and the area that your pumps feed.
- Trails are groomed once a night, after they close.
- Guests notice missed grooming. A trail that is never groomed draws 25 % fewer guests, and one that is groomed in part lies in between. The hub shows how many guests this costs and on which trails. Natural trails do not count.

**Hotels and city buildings:**
- A hotel now belongs to the ski area by itself when its guests can walk to one of your road lodges in at most 900 m. It costs nothing, and you switch nothing on. The walk follows roads and paths, not a straight line. A lodge that you switched off has no hotels.
- The hub's Buildings view lists these hotels with their taken rooms. A hotel near two ski areas belongs to the one with the shorter walk.
- A landmark or signature building near the trails can still be a lodge. There is one switch, "Use as lodge", with one price. The lot decides the size of the lodge. A large landmark gets the largest size, so it now costs up to 1,200,000 once and 10,000 a month.
- The tile "As lodge" in the Lodges family outlines the buildings that can be used in green, and the ski area's hotels in blue.
- One card beside the game's panel replaces the merge card and the staff card. Every building of the mod has it, and so do the ski area's hotels. It says what the building does, how busy it is, what it costs and what helps.
- Buildings that you merged in an older version stay as they are, with their size, their price and their monthly fee. "Stop" on the card lets one go. The size cannot be changed any more.

**Ski season:**
- On a cold mountain the ski season is now longer. A month beside the normal season counts too when its average air at the height of your trails is 5 °C (9 °F) or more below freezing. On an arctic map, trails can open in September or October.
- On all other mountains the season keeps its dates, for example November to May with a December winter.
- The Trails view of the hub has a new line "Ski season" with the opening month and the last month of the ski area. You can change both. Until then they are the map's own months.
- With other months than the map's, the trails close at the end of the last month, even with snow left. A trail still opens only with enough snow.
- A season of all year, for example June to May, never closes the ski area. Its trails open and close with the snow.
- A closed trail can now open at 7:00 or at any full hour until noon, once it has had enough snow for 6 hours. Until now it could open only at 7:00.
- When a ski area opens earlier, its snow guns can start one month before the opening month.
- The season pass follows the ski season you set, unless you pick the sale months yourself. It is sold in the months up to the opening month.
- A season that is open on July 1 with at least half of it still ahead, for example June to May, sells its passes from July. This is for a December winter.
- A pass is worth less to residents in a shorter season and more in a longer one, from 50 % to 125 % of one for the map's own season. Only months with snow count. You still set the price.
- With the map's own months, the season pass sells as before.

**Resort stars:**
- Every ski area now has one to five stars, on the first page of the hub. Under them you see the three nearest things the next star still needs. A click shows the rest.
- One star: a lift, a lodge, a trail and the first guest. Two stars: an attraction of 50, 100 guests in one month, 5 trails and 2 lifts.
- Three stars: 100 and 250 guests, 10 trails with a green, a blue and a black one, 3 lifts, 2 lodges, a ski school and a ski patrol.
- Four stars: 150 and 500 guests, 18 trails, 5 lifts, 3 lodges with one that no road reaches, a terrain park or another extra, 4 good months and a profit over twelve months.
- Five stars: 200 and 1,000 guests, 30 trails, 8 lifts, 5 lodges, two extras, a hotel near a lodge and 8 good months.
- A good month has many guests and lifts that run. For five stars, the ski area must also have room for its guests by day. At most 4 months of one season count.
- Trails and lifts count from 300 m. A ski area with trails from an older version gets its stars after you convert them.
- A ski area never loses a star. A bad day, a storm or a closed season changes nothing. A new Welcome Sign on the same lifts gets the stars of the old one.
- An existing city gets the stars that its records show when you load it.
- The stars also stand beside the ski area's name in the title bar of the hub, in the list of ski areas and on the saved trail map poster.
- Each star adds 1 % to the resort tourism bonus, up to 5 %, on top of the limit in the options. It counts while the ski area still has the attraction for that star.
- After each ski season, the hub has a season card with guests, net, lift rides and the best month beside the season before. A new record gets a stamp. The row "The ski season is over" on the first page opens it.

**Season goals:**
- Each ski season sets three goals for your ski area: one to build, one about guests, and one about running the hill. The goals fit your hill.
- The hub shows them under the stars, on one line. A click opens a bar for each goal. The season card shows the result.
- Each goal you reach brings 3 % more skiers in the next season, 9 % at most. With all three, the first morning of the next season brings a crowd.
- A missed goal costs nothing. You can play without them.
- The goal to build is often what the next star still needs.
- An existing city gets its first goals when you load it. After the winter they are for the next season, and what you build in summer counts already.

**What a ski area is known for:**
- What you build gives a ski area a name for something. Its own guests then come 15 % more often, and nobody comes less often.
- Families: a ski school, 2 green trails and 2 lodges bring more children and teenagers.
- Steep trails: 2 black trails, a third of all trails, and 400 m (1,310 ft) of vertical bring more expert skiers.
- Night skiing: 3 lit trails, or half of all trails, bring more residents in the evening.
- Big mountain: 8 lifts and 600 m (1,970 ft) of vertical bring more tourists.
- A ski area is known for at most two of these. The hub shows them under the stars and in the tooltips of the list of ski areas.

**Trail map:**
- The painted map now shows the names of the lifts, trails and base areas. Click a name to fly there.
- A large resort gets one picture for each part of the mountain, in the hub and on the poster. You can rename a part, turn its picture, move a lift to another part, or leave a part off the poster.
- Each ski area's painted map has an art style: Classic, Alpine or Watercolor. The pen on the trail map changes it.
- The poster lists every trail with its length, elevations and drop. With 25 or more trails, the list gets its own sheet.
- The poster also shows how many percent of the trails have each difficulty.
- Lodges and lift stations that stand close together form a base area. With the hub open, each base area has an outline and a name on the ground.

**Avalanches:**
- Avalanches now run down the slope, not along the trail. They can reach other trails, and every trail they reach closes.
- An avalanche now rumbles like snow. Before, you could hear breaking glass in it, even when no building was hit.
- Avalanches come in five sizes. Most are small, and their snow is cleared within hours. A large one is rare. It runs farther, takes longer to clear and can destroy buildings of your resort.
- You can now see on the snow where an avalanche came down in a bowl.
- Snow sheds now cost 1,000 per 8 m of length at 8 m wide, 1,500 at 16 m and 2,000 at 24 m. Until now they were free. They have no upkeep, and the sheds in your city cost nothing.
- Large avalanches also cover low bridges with snow. Traffic slows there until the road is cleared. The bridge itself is never destroyed.
- An avalanche from a trail no longer destroys houses or city buildings.
- Resort buildings with people inside stay standing when the option "Avalanches can injure people" is off.
- The avalanche danger now follows the new snow that the snow report shows.
- The ski patrol now closes a trail in the morning only when its avalanche danger is Considerable or higher. Trails open late less often.
- The Today page names the cause of the avalanche danger: new snow or a warm spell.
- After heavy snow you can now choose how the morning goes. The hub's Overview says how many trails are closed. "Send the patrol to blast" costs 1,500 for each trail that opens sooner by it: you see and hear the avalanches come down, and the trails open at about 09:00. You can also let the snow settle, which is free, or keep the trails closed for the day. If you do nothing, the trails open as before. An exclamation mark on the hub button shows that a choice is open.
- New building: the avalanche cannon, in the hub under Safety. Place it above a steep start zone. After heavy snow it fires on its own in the early morning, and the trails it covers open on time. It costs 25,000, and each shot takes 150 of gas for a trail. The ski area needs a patrol building. While you place it, the trails it covers light up and the cursor shows how many.
- Snow now builds up on steep start zones from storm to storm. The patrol and the cannons clear it on quiet mornings too, so it stays low and their avalanches stay small. Where nobody clears it, avalanches come more often and get larger. The hub tells you when a building or a lift lies below. If you keep trails closed on an avalanche morning, the snow that is not cleared yet stays too.
- A blast on a trail with a lot of snow starts a real avalanche. The trail stays closed until then, or until enough snow has settled. When buildings, roads, tracks or lifts lie in its path, the hub names them and asks you: fire, or keep the trail closed. For the largest avalanches it also asks when an open trail lies there. Nothing comes down on its own where a patrol or a cannon works. The card of the trail shows a high snow load.
- A large avalanche breaks the trees in its path. Stumps and dead trees stay behind, and new trees grow in their place within a year. Until then the slope holds less snow and is more dangerous. Trees of buildings, roads and parks stay.
- You hear the blasts of the patrol and of the cannon: a dull thump, then its echo from the slopes. From far away it comes later.
- On some mornings the trails open as usual, but the hub says that some of them will close for 2 hours later in the day. For 500 a trail you can blast early, and they stay open.
- Where no patrol covers a dangerous trail, the same message has a button that places a patrol hut.
- You can see the snow cloud of a large avalanche from farther away.
- New option "Avalanches across the whole map", off by default. Avalanches then also come down steep slopes outside your ski areas, one or two in a snowy winter. They can destroy or damage buildings of every kind, and people can die. An Early Disaster Warning System warns people first. The game's Disaster Control view shows the slopes outside your ski areas where an avalanche can reach a building, a road or a track. A legend beside the view's panel explains the colors. The Today page and Chirper name the district or street where an avalanche hit buildings.

**The ski day:**
- Trails without lights close at sunset and open at 09:00, or at sunrise when that is later. Lit trails close at 22:00.
- A lift that only leads to trails without lights closes at sunset. Skiers who are already on it ride up and ski down.
- Guests now walk to the lodge door before they put on their skis. They no longer disappear on the way.
- Guests walk from the lift line to the lodge for lunch and sit down there.
- Guests no longer stand in line all morning at a lift that waits for avalanche control. After about an hour they go to another lift, to lunch or home. They stay when the lift opens within the next hour.
- Guests without a family ride the gondola or the tram back down when no trail is open at the top. They also ride down when their day is over and the open trails are dark or too long. Chairlifts carry nobody down.
- Guests without a family ski one last run at the end of their day, also from the last chair. Before, they disappeared at the top.
- Skiers go around park features, halfpipe walls, signs and trees.
- Skiers bend their knees in every turn and stand up between two turns. They stand lower when they ski fast.
- Some skiers stop at the side of a trail for a short break, alone or in a small group. Families usually stop together. The skier card says "Taking a break".
- Now and then a skier falls and gets up again. Nobody is hurt. It happens more often on a trail that is too hard for the skier.
- Some groups cheer before they ski on. A family cheers when the one who fell is up again.
- Nobody stops or falls on a closed or dark trail, near a lift, near a road or at a park feature.

**Guests on the way:**
- Fewer guests set out for a ski day they cannot reach in time. The mod now learns how long trips really take in your city, also from guests who arrive late or give up.
- In a large city, more residents come to a ski area with a lot of room. Trails, lifts and lodges together make the room. For a day or two after you load a city, half of the extra guests come. A small hill, and any ski area in a town, keeps its guests as before.
- When the lots near the lodges are full, guests with a car now leave it at home and walk or take transit. Before, they stayed home.
- A public transport stop within 300 m (985 ft) of a lodge now counts from the first ski day: more guests without a car set out for that lodge.
- Residents with a season pass now plan their ski days. On a normal day about three in ten plan a ski day. More do after fresh snow, and fewer do in rain, in heavy snowfall or with few open trails. Not everyone who plans can go, so about one in ten skis on a good day.
- For a planned ski day they set out between 5:00 and 11:00, to the ski area of their pass. Most set out before 8:00. Whoever is not free then can go later in the morning. Planned ski days take less than half of the room there. Pass holders can still come without a plan, like other residents.

**Ski Bus Depot:**
- The Ski Bus Depot is now a real bus depot. It has 6 buses for the city's bus lines, and it opens bus stops and bus lines like the Bus Depot of the base game. Draw a bus line from town to a lodge, and guests ride it to the ski area.
- Guests no longer start a ski day at the depot. The coach that carried nobody is gone, and so is its bill.
- The depot now costs 4,000 a month, before it was 2,000 plus the coach bill. The price to build it stays 60,000.
- Depots in your saves get their buses when you load the city.
- The depot stays open in summer, so your bus lines keep their buses.
- The hub says so when a depot stands and no line serves a lodge, and when a depot has no road.

**Prices and passes:**
- A better resort can now charge more. From an attraction of 100 up, guests accept higher ticket prices, the highest at 300. The lift ticket now goes up to 500, before it was 200, and the season pass up to 3,000, before it was 2,000.
- At such a resort, a guest's own money counts. Rich households and tourists accept higher ticket and pass prices, poor ones stay away sooner. In a normal city the two even out. The price slider in the hub shows the average of your real guests.
- The attraction of a ski area now goes up to 300, before it was 200. Only a very large ski area gets above 200. It draws more tourists and can ask more for a ticket.
- More of the people who live close by go skiing at a resort with an attraction above 100.
- At an attraction of 100 or less, guests react to ticket prices up to 200 as before. Your own prices stay as you set them.
- The lift ticket is now automatic: 1 per point of attraction with everything open, at least 100. So a small ski area keeps its 100, and a large one no longer sells its days too cheaply. The season pass and the lesson follow.
- You can still set the ticket of each ski area in its Finances view. The round arrow there goes back to the automatic price.
- Ticket prices you set stay. Only a default price of 100 that you never changed becomes automatic. To keep 100 everywhere, turn off "Automatic lift ticket price" in the options.
- In an existing city that already sells this season's passes, the automatic ticket starts with the next season.
- The default season pass price is now automatic: 6 day tickets of the ski area, 1,200 at most. Until now it was 400 everywhere, so a large ski area sold its passes far too cheaply. You can still set your own price in Options or in the Finances view.
- A default price you never changed becomes automatic with the next season's sale. Your own prices stay.
- A very high ticket no longer sells extra season passes. Guests compare a pass with the ticket price that earns your ski area the most, 120 to 380. So a ski area with a ticket above that sells somewhat fewer passes than before.
- A ski area now sells only as many season passes as it has room for guests on one full day. While passes are on sale, the Finances view shows how many are sold, the limit and what sets it. When they are sold out, a line there says so, and guests pay day tickets.
- Passes you already sold stay good until the end of their season, even if they are above the new limit.
- Tourists on a destination pass now pay at most 80 % of the day ticket. Before, the highest day fee was the full ticket, also at the default prices.
- Tourists on an outing now see the whole ski area when they choose where to go, not one small lodge of it. More of them visit a large resort. The city does not get more tourists from this.

**Closed months cost less:**
- Grooming sheds and pump houses now close with the lodges and cost a tenth of their upkeep. They open again by themselves. A building you switch on or off yourself stays that way.
- Ski patrol buildings close in summer too, also where a tram runs. They open again when snow lies on a trail or when the avalanche danger rises.
- A lift with no open trail in its ski area costs a tenth of its upkeep, not a quarter.
- A lift you close yourself now costs a tenth of its upkeep too, as soon as its last rider is off. At night this starts after a full day closed.
- A lift that stays closed for a full day no longer adds to the attraction, and its trails count as trails without a lift. It counts again after an hour open.
- A wide trail along a steep side slope that starts at a lift top counts as reached by that lift. Before, it could count as a trail without a lift.
- The tooltip of "Close lift" shows what the lift costs while it runs and while it is closed.
- When a long thaw closes every trail, lodges stay open with half their staff. All staff return an hour after a trail opens.

**Ski areas:**
- Two ski areas never share a default name like "Ski area 1". If two in your save do, one of them gets the next free number when you load it.

**Trail tool:**
- A trail is built when you let go of the mouse button. The price stands at the cursor while you draw. Esc or right click during the stroke cancels it.
- A trail that cannot be built is dropped at once. The text at the cursor says why, and nothing is charged.
- Right click after that takes back what you built since you opened the tool. It never touches an older trail.
- Click a trail to change it. Only that trail shows its points now, so you can draw next to any other trail.
- The dock shows Split, Cut, Add point, Park, Trees and Delete for the trail you clicked.
- One tool draws every trail. The Shape row has Trail, Graded road, Dig only and Bowl. A graded road is the cat track of before, and the cat tracks in your saves stay as they are.
- The trail tool warns of a hike-out: a part of a trail or cat track where skiers must climb 10 m or more on foot, for example out of a valley. It marks the place on the ground, and you can still build. In the Trails list, the tooltip of the trail names the height.
- Smooth rolls is a new option for cat tracks. The track still follows the ground, but it never goes uphill: it cuts through humps and fills dips. The hike-out warning says when this option, Even slope or a T-bar solves it.
- A trail you built can become a graded road later, and go back: the Ground row of the trail in the hub. The price is in the tooltip.
- That row also has Undo while the last change was made to that trail.
- Graded roads can have night lights, and their signs can be off from the start.
- Undo now also gives back the trees that a trail felled and the ground that a cat track graded. The Resort Planner's Undo gives back the trees too. A deleted glade comes back with its trees.
- Undo brings back the snow of a trail only within 6 hours of game time. After that, the snow on the mountain today stays.
- Undo no longer pays for a trail that the Resort Planner's Undo or a bulldozed Welcome Sign already removed.
- To draw one trail in several strokes, turn off "Build on release" in the dock. The strokes then wait for Create.
- The key of the trail tool opens and closes it. It no longer switches to the bowl brush.
- A trail area from version 1.0, picked in the mod Find It, now opens the trail tool. Before, you could draw a new one there and pay without seeing a price.

**Trails and lifts:**
- The groomed snow of a trail now runs on to the lift stations it connects to, right up to their walls, as if a snowcat had groomed the loading and unloading areas.
- Every trail opens with 50 cm of snow. Until now a trail with snow guns needed 91 cm.
- The Connect button now works on cat tracks. It joins the end of a cat track to a trail or another cat track nearby and levels the ground between them.
- A cat track supplies every lodge of the base area it reaches. It no longer has to end right beside the lodge.
- A lodge without a road or a cat track shows one icon, "Lodge not connected". Until now it showed several.
- A lift base station at a road now takes its power from the road, like a house. It needs a low-voltage wire only away from a road. In a saved city, a station with a wire keeps it, and a station at a road without a wire starts to run.
- The tooltip of a lift without power now says what is missing: power in its road, enough power from its wire, or any road or wire.
- A lift that stands still because the city is short of power now shows the game's own power warning on its base station. Until now only the hub said so. A lift you closed, or one that is closed for the season, shows none.
- You can now build a whole lift in one go: click the bottom, click the top, press Enter. The lift tool places both stations and the line. If a part cannot be built, nothing is, and the city keeps its money.
- The lift tool now shows a real station at the cursor from the start. After the first click it stays there and turns toward the cursor, and the second station follows the cursor.
- The lift tool now shows the whole lift while you move the mouse to its second end: stations, towers, rise, skiers per hour, price and what is wrong.
- You can change the lift type while you draw. The line stays where it is, so you can compare prices, towers and skiers per hour before you build.
- The lift tool now says so when a lift would stand outside the city limits.
- Single base and top stations are now behind the Parts tile of the Lifts family.
- Snow now builds up on the roofs of your lift stations, lodges and other resort buildings. It follows the snow on the ground beside each building and melts with it. Until now the roofs stayed bare unless it was freezing and snowing in the city.
- Each lift type now has a longest length, as real lifts do: T-bar 1,200 m, fixed-grip chairlift 3,000 m, detachable chairlift 3,500 m, aerial tram and each gondola section 6,000 m. Lifts you already have stay as they are.
- The lift tool plans long lines much faster, above all where they cross other lifts.
- A click near a rope no longer removes a section by accident. The cursor has to be within 12 m of the rope, and the section has to be red for a moment first.
- Arrows on the ground show which way a lift station faces while you place it. They turn red when the station faces the wrong way.
- You can no longer build trails, cat tracks or bowls outside the city limits. The trail turns red there while you draw. Trails you already have there stay.
- Undo brings a deleted trail back with its snow and grooming. Splitting, cutting and joining trails keeps the snow where it lies.
- A line at the cursor now says what the Ski Bus Depot is for while you place it.
- A new trail that starts at the end of a built trail no longer bends that trail. To move the end, hold Alt and drag it.
- When you draw several trails at once, only the ones you cannot build turn red.
- The tooltip of the trail tool never has more than five lines.

**Resort Planner:**
- After a scan, the Resort Planner shows up to three plans to pick from: First winter, Growing resort and Whole mountain. Each has a small map, its lifts, its trails by difficulty and its price.
- The planner starts with Growing resort. A click on another plan changes the trails and lifts on the map.
- After a build, the planner shows the new trails on the slope. Its list no longer counts cat tracks as green trails.
- First winter is one lift with a few trails. The trails and lifts that a plan leaves out stay on the map in gray, and a click adds them.
- A click on a lift in the plan also switches the lifts and trails that go with it. Your changes stay when the planner scans the region again.
- The setting "How many" is gone. The plans take its place.
- The planner no longer makes trails shorter than about 100 m. Such a piece is now part of the trail it continues, or a cat track. Trails you already have stay as they are.
- The planner's cat tracks now run in smooth lines and no longer in steps, and sharp corners of its trails are rounded. Cat tracks you already have stay as they are.
- Every new cat track has snow guns, also the ones from the planner. You can turn them off for each cat track. The button that adds snow guns to your trails now includes cat tracks, for free.
- Planned stations now keep about 30 m from the lines of other lifts, planned or built. Where the ground leaves no room, a station can still stand closer.
- After the lifts are built, one line says how many base stations still need a road or a wire with power, with a button to each one. It goes away when all have power.
- The first click on Build no longer scans the region again when nothing has changed.
- Skiers now get from every planned trail to the next one. Until now, some trails ended a few meters short of another trail, and skiers did not go on there.
- The planner leaves out a lift that no guest could reach, because no lodge can feed its base station and no trail leads there. It stays on the map in gray, and a click adds it.

**Hub:**
- The hub opens on a new Overview page. It shows this month beside the last one, the ski season as a chart, and what needs your attention.
- The list "Notices" names each problem and what it costs you. You can hide a hint, but not a problem. It comes back when it gets worse, or with the next ski season. Trails closed for avalanches are hidden for one day only.
- "News" on the Overview opens a new page: the result of each ski season, stars, season goals, avalanches, and lifts that had no power. Each line leads to its place. The news is saved with your city, and a number shows how many are new.
- The History view ends with "Records": the busiest day, the best season, the deepest snow, the largest avalanche and more, for each ski area and for the whole city. A broken record is in the news. A city from an older version starts with what its history holds.
- A click on a name under a record goes to the trail or the lift. A click on the skier with the most vertical in a day selects that person, and the camera follows.
- In a new city, the hub shows the way to the first ski day: what is missing, the next step with its price, and about what all of it costs. It stays until the first skier rides a lift. Then a button follows a skier on that lift.
- A new ski area in a city that already had skiers shows what is missing too.
- Ctrl+Shift+J opens and closes the hub. You can set another key in the options.
- The Attraction view now opens from the Attraction row of the Overview.
- The list of ski areas now shows how each one is doing, with its guests and its net this month.
- While you draw a trail or a lift, the hub shrinks to a small card, so you can see the mountain. For a trail, the card shows the difficulty, the price, the length and the slope from the side. The button "Full panel" brings the whole hub back.
- Each ski season has a page now: the year as a chart, its totals against the season before, the best month, and how much of the lift hours the lifts were open.
- The season page names up to three things to improve after the last season, for example months that cost more than they earned or a lift without snow.
- The row "Ski season" in the Finances view and above the History charts opens the page. The block "This season so far" moved there.
- Every closed section in the hub now shows its result beside its name, for example the ticket price, the season passes sold or this month's ski-day trips.
- "Other figures" is gone from the Finances view. The season's pass sales are in "Season pass", last month's ticket income is in the tooltip of the lift tickets, and the tourist spending is in the Attraction view.
- The Fence tile now also draws a rope line: an orange rope with pennants on bamboo poles. It replaces the 12 m rope among the signs, and ropes you already placed stay.
- The snow report shows how hard it snows right now.
- Trail ends that stop short of another trail are one line in "Notices" now, with their number. A click goes from one trail to the next. An end where skiers get across anyway no longer counts, and its trail has no warning mark.
- When the ground rises under a lift line, for example from a new trail, the towers now adjust so that the chairs do not hang too low.
- At large text sizes, texts in the hub no longer overlap, and the snow report shows all its rows.
- The card of a building no longer covers the game's panel when a list of stops or residents stands beside it. At large text sizes, its labels are no longer cut.
- The Today page keeps the same rows all day. Until now, lessons and lunches appeared only after the first one.
- When snowmaking is off on every trail, the snow note says so.
- A closed lift now says why in the Lifts view, and when it opens after avalanche control. "Capacity, running lifts" no longer counts lifts that are closed for the night.
- After closing time, the Trails view and the plan of the trail map now show every trail as closed.
- After sunset, the Trails tile no longer counts trails without lights as open.
- Every number of trails in the hub, on the Welcome Sign's card and on the trail map now leaves out the cat tracks. In the Trails list, the cat tracks are a group of their own at the end.
- Avalanche control no longer names a time after the trail's closing time.

**Looks:**
- The lift stations, towers and chairs, four lodges and the ski school have new models.
- Fixed-grip lifts now have green steel and detachable chairlifts gray steel. You can still color each station.
- A fixed-grip chair now has a closed loop around its riders, with the chair number on top.

**Options:**
- The options are now on six tabs: General, Guests, Mountain, Appearance, Building and Controls.
- The page shows 30 options instead of 56. The game's Show Advanced button at the top right shows 23 more.
- 4 options are no longer on the page, because the hub or a tool sets them. A value you changed keeps its effect. "Reset all options to defaults" puts it back.
- The price of a ski lesson is now in the Finances view of each ski area, beside the lift ticket and the season pass. It is an amount of money, not a multiple of the ticket. A higher price loses students, a lower one brings a few more. Without your change, the price and the number of lessons stay as before.
- "Constant grade" for cat tracks is now the "Even slope" check in the trail tool's Cat track mode.
- An option that does nothing because another one is off is gray.
- "Outline width of 1.0 runs" shows only in a city that still has such runs.
- "Copy diagnostics" now lists every option you changed.

**Fixes:**
- The game could crash when a vehicle was removed while a family was still getting in. The mod now prevents this in every city, also without a ski area.
- The snow cloud of an avalanche no longer stops at a small bump in the slope.
- An avalanche no longer runs in slow motion when a large city slows the game down.
- A new cat track shows the game's own snow until its first grooming.
- A lift station can now be placed at the end of a lift line on steep ground. Before, the game said "Overlapping items".
- A lift station that snaps to the end of a lift line on gentle ground is no longer refused with "Invalid shape".
- A lift station now snaps only to a free end of a lift line of its own type, with its line side right at the end. It no longer snaps to a tower inside a line.
- A lift station with its line can be moved up to 3 m along the line again without "Overlapping items".
- A station placed at the end of a lift line no longer removes the line's nearest tower.
- A lift station moved away from its line now leaves it for good. Before, the station could keep a broken link to the line's old end.
- A station placed too far from its line in an older version keeps the line when you move it closer. When you move it away or to the side, it leaves the line. Draw the line to it again.
- A lift tower that was left without a line is gone after the city loads.
- "Lift line needed" no longer stays over a finished lift whose line was drawn before its station.
- The tooltip of a lift station no longer tells you to turn the station around because a station of another lift stands right behind it. This helps when you build a mid station from two gondolas.
- The rise in that tooltip now always counts from the base station up to the top station. Until now it was negative while you placed or moved the base station.
- After you load a city, closed trails with enough snow now open at the next opening hour. Until now they could stay closed for one more day.
- Renaming or editing a closed trail no longer opens it at night or out of season.
- With two ski areas, a lift no longer stops while it leads to an open trail of the other area. If that trail is open at night, the lift runs until 22:00.
- The hub no longer says "no skiers reach it" about a lift whose lodge has had no guest yet. That happened after a load, at a second base and in a second ski area.
- A new Welcome Sign now also takes the trails of the lifts that join it. Until now they stayed with the old ski area, and the lifts stopped. A trail that lifts of both areas reach stays where it is.
- When you bulldoze a Welcome Sign, trails whose lifts join another ski area now move there with them. Only the other trails are deleted. The dialog says how many.
- When the nearest ski area is sold out or sells no passes, households now buy a season pass from the next one in reach. When the nearest one is sold out, that pass is good only where it was sold.
- A household that did not buy the season pass of one ski area is now asked once more when it skis at another area that still sells passes and where that pass would not be good or costs over 20 % less.
- Season passes of ski areas on the default price are now good at another such area only when its early price is at most 25 % above what the household paid. Passes sold before this update stay good where they were.
- When you delete a ski area with its own pass plan, its season passes are no longer lost. They are good at your other ski areas with the default pass plan.
- The pass plan of a season is now fixed when the first pass is sold, no longer when the sale starts. Until then you can still change it.
- "Guests not arriving in time" no longer appears because guests went to another ski area.
- Night skiing at one ski area no longer keeps the snow groomers of the others at the shed.
- Ski areas without a name of their own keep their number when you place another Welcome Sign.
- The hub now also switches to the ski area of a lodge, ski school, patrol building or bus depot you place, as it does for trails and lift stations.
- You can now click skiers on the slopes to see who they are. Until now a click worked only on people in a lift line or on a lift.
- A click close beside a moving skier counts too. The trail opens only when no skier is near the click.
- A selected skier has a small card beside the game's panel. It shows the level, what the person does now, the lift rides of the day, the ticket and the favorite trail.
- The card stays with the person from the way to the lodge until the way home. A click on a trail or lift name in it opens the hub there.
- In photo mode, a click on a skier or a trail no longer selects anything. Until now it could close photo mode or open the hub.
- When you merge two ski areas, the lodges on the card, the fee and the final count now always agree.
- The build key no longer builds a lift line that runs back through its own station. The tooltip tells you to turn the station around.
- When the game refuses a lift line, the tooltip now names the real cause, for example a line too close to the ground. Until now it often told you to move the towers away from something.
- The lift tool plans a line faster in a large city.
- The patrol hut and the patrol headquarters now say how much they cover: 12 ha (30 acres) and 24 ha (59 acres) of trails.
- A city that you save in 1.2 and load without the mod no longer loses its guests on the mountain. They get off, or are back at home.
- Several texts in the mod's options were wrong or hard to understand. They are corrected and shorter.

## 1.1.3 (PDX version 10, 2026-12-22)

- Save compatible with previous: yes
- Layout versions: Binding 1, TreeMember 2, SeasonPass 1, HistoryMonth 2, MonthInProgress 2, RunPropMember 1, RunPropSettings 1, LodgeNumber 1, TrackSnow 1, RunName 1, MergedLodge 1, TrackPack 2, RulesStamp 1, PassPlan 1, PassArea 1, CustodyVehicle 1, LiftService 1, Trail 1, TrailPoint 1, TrailSnow 1, CoverageRow 1, Converted 1, Ability 1, TrailHazard 1, TrailNumber 1, TrailFeature 1, SeasonOpened 1, LiftNumber 1
- Do not load in older versions: no

**Trail map:**
- Fixed a crash when opening the painted trail map in cities with 1,000 or more buildings near the resort.

## 1.1.2 (PDX version 9, 2026-12-22)

- Save compatible with previous: yes
- Layout versions: Binding 1, TreeMember 2, SeasonPass 1, HistoryMonth 2, MonthInProgress 2, RunPropMember 1, RunPropSettings 1, LodgeNumber 1, TrackSnow 1, RunName 1, MergedLodge 1, TrackPack 2, RulesStamp 1, PassPlan 1, PassArea 1, CustodyVehicle 1, LiftService 1, Trail 1, TrailPoint 1, TrailSnow 1, CoverageRow 1, Converted 1, Ability 1, TrailHazard 1, TrailNumber 1, TrailFeature 1, SeasonOpened 1, LiftNumber 1
- Do not load in older versions: no

**Saves:**
- Fixed a bug that could bloat your save. Leftover data from deleted Welcome Signs doubled every time you saved and loaded without restarting the game. In one large city it grew so big that the game could no longer save.
- Cities that already have this problem are repaired when you load them. Save once afterward to keep the repair. Nothing in your resort changes.

## 1.1.1 (PDX version 8, 2026-12-22)

- Save compatible with previous: yes
- Layout versions: Binding 1, TreeMember 2, SeasonPass 1, HistoryMonth 2, MonthInProgress 2, RunPropMember 1, RunPropSettings 1, LodgeNumber 1, TrackSnow 1, RunName 1, MergedLodge 1, TrackPack 2, RulesStamp 1, PassPlan 1, PassArea 1, CustodyVehicle 1, LiftService 1, Trail 1, TrailPoint 1, TrailSnow 1, CoverageRow 1, Converted 1, Ability 1, TrailHazard 1, TrailNumber 1, TrailFeature 1, SeasonOpened 1, LiftNumber 1
- Do not load in older versions: yes

**Lodges:**
- People can walk to the Grand Lodge again. In 1.1.0 nobody could reach a new Grand Lodge on foot or by car, so it stayed without guests.
  The Grand Lodges in your saves are repaired when you load the city.
- A lodge with no road whose cat track stops short of a road lodge or bus depot now says so in the hub, with the distance that is missing.
- A lodge with no road that a cat track supplies has lit windows at night again. In 1.1.0 it stayed black.

**Cat tracks:**
- Cat tracks are now a mode of the trail tool. You draw them with the same brush, points and Undo as a trail. Pieces you have drawn stay when you
  switch between Trail and Cat track.
- The Ski way check is now called "Dig only (steep slopes)". It cuts the track into the uphill side and never fills.
- Ctrl + mouse wheel sets the width of a Dig only track from 8 to 12 m. The normal track and Dig only each keep their own width.
- A track can start at a station and pass a building. The ground under the building stays, and the track blends in around it.
- A track can cut into the ground under a lift line. It still refuses fill that comes too close to the rope, and any change at a tower.
- Either end of a track snaps to either station of a lift.
- New cat tracks get snow guns. A check in the dock turns this off.

**Trail tool:**
- Right click takes back one stroke. It never deletes a finished trail.
- A Snapping check in the dock turns the snapping to lifts and trails off.
- With the hub open, names show for closed trails and bowls too. A narrow trail shows its name once you zoom in. With the hub closed, bowl names follow the snow as trail names do.

**Lifts:**
- A lift keeps its number. A new lift takes the lowest free number, and no other lift changes. Until now the numbers followed the
  height of the top stations, so one new lift could renumber the others. The lifts in your saves keep the numbers they have now.

**Season:**
- A resort that has opened keeps its staff and its lodges until the open season ends, also while a thaw closes every trail.
- In the open season with no open trail the hub says "waiting for snow", never "summer".
- A lift stops when no open trail can be reached from its top. A lower lift that leads to an open upper lift keeps running.
- A lower lift does not count the trails above a closed upper lift. A storm hold or a power cut at the upper lift counts after a game hour.
- Skiers use a cat track or a bowl only while it has enough snow.

**Jobs and money:**
- Lodges and the ski school employ more people: A-frame 4, Chalet 8, Summit 6, Grand 16, ski school 6. Lifts now have staff: a fixed grip 1,
  a detachable or a gondola 2, a tram 3. They work at the nearest lodge with a road, or at the Welcome Sign.
- Guests spend about 50 more each at the lodges, which pays for the staff. At a ticket of 100 it is 80 at a hut or A-frame, 100 at a Chalet
  and 140 at a Summit or Grand lodge. The option "Lodge spend per guest" now goes up to 200. If you had set your own value, it is raised by 50 once.

**Looks:**
- The roof of a snow shed no longer looks black in winter.
- Ski racks, snow guns, snow sheds and terrain park features have simpler models for far views.

**Performance:**
- Drawing a long trail is much smoother. Our test with a 5 km stroke went from 31 to 13 ms per frame.
- Several short stutters in large cities are gone, also right after loading.
- The mod does much less work while the game is paused.
- Trail names no longer cause a stutter in resorts with bowls.
- The tram takes less time per frame.

## 1.1.0 (PDX version 7, 2026-12-16)

- Save compatible with previous: yes
- Layout versions: Binding 1, TreeMember 2, SeasonPass 1, HistoryMonth 2, MonthInProgress 2, RunPropMember 1, RunPropSettings 1, LodgeNumber 1, TrackSnow 1, RunName 1, MergedLodge 1, TrackPack 2, RulesStamp 1, PassPlan 1, PassArea 1, CustodyVehicle 1, LiftService 1, Trail 1, TrailPoint 1, TrailSnow 1, CoverageRow 1, Converted 1, Ability 1, TrailHazard 1, TrailNumber 1, TrailFeature 1
- Do not load in older versions: yes

<!-- box -->
**Top 5**
- **Let's finally go skiing!** Cims now ski or snowboard down the trails based on their abilities, ride the chairlifts, gondolas and trams, and take lessons at the ski school. They even eat lunch on the decks of your lodges.
- **Trails drawn with a brush.** Drag a trail down the slope and it gets a rating, a number, signs and its own snow. Trails join where they meet, and skiers change trails at every join.
- **Terrain parks and bowls.** Kickers, rails, boxes and a halfpipe on any groomed trail. Open bowls painted with a brush.
- **Avalanches and the ski patrol.** Avalanche danger from fresh snow, morning avalanche control, slides that bury trails and roads, and snow sheds to protect them. After closing, the patrol sweeps the open trails.
- **Your own trail map.** A flat plan or a painted panorama of your mountain, saved as a picture or a poster.

**Skiing**
- Skiers pick trails that suit their ability and lead back to a lift. Experts ski fast, beginners slowly, and residents get better with lessons.
- Skiers dress for winter and walk to the lift with their skis on the shoulder. Gondola cabins carry skis in door holders.
- At closing time every lift runs until the last skier is off.

**Trails**
- Ctrl + mouse wheel sets the width. A Connect button joins loose ends, and the hub lists every loose end as a problem.
- Trailhead signs, edge poles and sign gantries at junctions that point to trails, lifts and lodges.
- Natural trails show the game's own snow. Bowls grow when you paint over them, and Shift + drag cuts trees back out.

**Mountain**
- Storms stop exposed lifts. A trail without patrol cover closes while its danger is high.
- Mountain Report and Ski Patrol post in Chirper about powder days, record days, new lifts and avalanches.

**Seasons and snow**
- A snow report with a snow stake: depth at the summit and base, new snow, season snowfall and temperature.
- Each trail keeps its own snow: made snow, grooming, ice and bare spots. Trails close one at a time in spring.

**Lifts and buildings**
- Fixed-grip chairs ride 15 m apart, like a real lift. A power cut holds the lift.
- New or refined gondola cabin, top stations, Grand Lodge, Ski School, snow guns and tram stations. Clocks follow the game clock.
- Off-road lodges work without a power line. The Grand Lodge has lit hotel windows at night.

**Hub**
- A new build strip with five families: Lifts, Trails, Lodges, Services and Safety. Tool options show as rows.
- Lift lines, the day's events and clearer open and closed status.

**Money**
- Resort income shows on the Park Fees line of the Budget. Guests who paid a park's entry fee skip the lift ticket.

**And more**
- Many fixes and speedups across lifts, skiers, the hub and loading. The full list is on the docs site.

**Older saves**
- The first load of an older save offers to turn its painted runs into trails and bowls, with a preview. The game writes a backup save first.

**Before you uninstall**
- Use Delete all ski resort content in the mod's Options, then save the city. A save made without the mod loses its trails and their names.
<!-- /box -->

**Skiing:**
- Each skier has an ability from beginner to expert. Most are intermediate, and children and older citizens start lower. A skier keeps the same ability after a save and load.
- Skiers choose trails that suit their ability and lead back to a lift. If none suits them, they take the easiest trail that leads back. They prefer a quiet trail to a crowded one.
- Skiers change trails wherever two trails meet, also in the middle of a trail. A family decides together.
- Beginners ski slowly in long turns across the whole trail. Experts ski fast in short, quick turns down the steepest line. One skier in four is a snowboarder, with wider turns.
- Residents who take lessons at a ski school get better over the seasons and move on to harder trails, and they improve a little with every day they ski. Citizens born in your city once it has a ski resort start as beginners.
- Skiers walk from their lodge to the lift line with their skis or board on the shoulder, and walk back at the end of their day. They go around buildings, through parking lots and across lodge forecourts, and no longer walk across roads. If no short walkable way exists, they reach the line out of sight.
- On the snow, skiers wear winter clothes from the game's own outfits: jackets or coats, long pants and boots. In summer nobody carries skis or boards, and the ski racks on the lodges stand empty.
- A lift that starts near the top of another lift now gets skiers from it. They glide over to its line, with no trail or path needed in between.
- Around midday, skiers stop for lunch at a lodge near a lift station. They sit at the tables and benches on the lodge's deck, or eat inside when the deck is full. A skier who finds no seat skips lunch. The lodge rows in the hub show who eats there.
- The Today list notes a long lift line (20 or more waiting).
- A trail tooltip says when its end leads to no lift. Skiers who finish that trail go home.

**Trails:**
- Trails are drawn with a brush stroke: drag along the slope, and Ctrl + mouse wheel sets the width. The trail tool opens with Ctrl+Shift+T, and Options, Keybindings sets another key.
- A new trail waits as a pending trail, with its handles and readout, until you click Create or press Enter. Esc discards it. A stroke that meets the end of a pending trail joins it, so one trail can be drawn in several strokes.
- A right click deletes a trail, and Ctrl+Z undoes the last trail change.
- A trail costs its build fee by width and length. Deleting it refunds everything it paid.
- A trail end snaps to a lift station, or to another trail within 25 m of its edge. While you draw, the tool also joins loose ends within reach and shows the joins in the preview.
- A trail that stops short of another trail shows a warning mark in the Trails list, and a problem row names each loose end. Its Connect button joins the two for free.
- Drag a point of a trail to move it, or drag one side to widen or narrow that side. Shift + click splits a trail or joins two that meet. Shift + right click deletes one section.
- The trail tool warns when a stroke crosses the lot of a resort building. It refuses a highway or major road. Small and medium roads, tunnels and raised bridges are fine, and crossings already in a save stay.
- Each finished trail shows its rating at once and gets a number in its ski area. The number stays with the trail, and Options, Trail numbers turns it off.
- Drawing or widening a trail clears the trees inside it, the same way the Resort Planner does. Glades keep their trees, and cleared trees stay cleared on Undo.
- Each trail keeps its own snow every 10 m: made snow, grooming, ice and bare spots. A groomed trail shows corduroy, packed snow, an icy glaze, or bare ground where the snow is gone. Its snow bill follows that snow, and its tooltip names stretches where the snow is too thin to ski.
- Natural trails show the game's own snow and nothing of ours.
- Trails without snow guns open on 50 cm (20 in) of snow and stay open on 16 cm (6 in). Trails with snow guns still open at 91 cm (3 ft).
- A trail narrower than 42 m was billed for more made snow than it got. Now a trail gets the snow it pays for.
- Snow guns and light masts stand along the edges of trails with snowmaking or lights.
- Pick a trail in the hub to edit it, delete it, groom it, or turn its snow guns and lights on or off. The hub's Trail tile replaces the old Run tile and no longer paints runs.
- The cat track tool builds its cat tracks as trails. Glade trees stay off cat tracks.

**Terrain parks:**
- Any groomed trail can be a terrain park. Turn it on in the trail's hub rows. Edit features opens the trail tool on that trail: click to build, right click to remove.
- Build kickers in three sizes, straight and kinked rails, boxes and a halfpipe. Auto line fills the trail with features that fit its slope and difficulty.
- Each feature needs its own slope and enough trail width. When one does not fit, the tooltip says what it measured and the limit. A feature that no longer fits after a trail edit is removed and refunded.
- A halfpipe fits a curving trail and needs snow guns on its trail and deep snow. It shapes its own bed into the slope, and the earthworks are added to its price. The ground stays shaped when the halfpipe goes. A lit halfpipe gets floodlights along both walls.
- Features clear the trees where they stand, and the trees stay cleared when the features go.
- A terrain park has an entrance gate at its first feature, and the trail map marks it with an orange badge.
- Turning a terrain park off keeps its features for later, unbuilt and unbilled. Remove all refunds them.
- Terrain parks add to a resort's attraction while a lift serves their trail.

**Bowls:**
- Press the trail tool key a second time for the bowl brush, then drag over the slope. Ctrl + mouse wheel sets the brush size.
- Paint over a bowl to grow it. Shift + drag cuts a part out of it, so a stand of trees can stay inside a bowl.
- A bowl costs its build fee by area. Deleting it refunds everything it paid.
- A bowl is ungroomed natural snow. Skiers enter at its top and leave at its lowest point.

**Trail map:**
- The trail map shows the ski area from above: trails in their rating colors at their width, natural trails dashed, bowls, lifts, names and the shape of the terrain. Thin and icy stretches show on each trail. Its colors follow the grading set in Options.
- Open it from the hub's title bar or the Trails tab. Click a name to fly there.
- The terrain is a shaded relief that gets whiter toward the summit, with forests in green and lakes in blue. Up to three spot heights mark the summit, the base and the highest lift tops.
- Plan is the flat map. Panorama paints the mountain like a paper trail map, with a frame of stats below, and its Back side view shows trails that the ridge hides.
- Save as picture saves the map as a PNG in the game's Screenshots folder, at screen size or as a 4096 by 2560 poster with the stats, the map key and the lifts.
- Roads show by size, and the access road to the base carries its name. Parking lots show with a P badge.
- The Trails tab's "Piste map" check box is now called "Ground colors", so it is not mixed up with the trail map.

**Avalanches:**
- Each trail has an avalanche danger from fresh snow, warm spells and its steepest stretch. The hub shows the highest danger in each ski area, from Low to Extreme.
- A trail under patrol cover opens late after morning avalanche control. A trail without cover closes while its danger is high, and skiers already on it ski out. An experts-only trail opens 2 hours later when the danger is Considerable, and stays closed at High.
- A dangerous trail without cover can slide in the early morning, when nobody is on it and the city's Natural disasters setting is on. During lift hours an open trail without cover can slide too, though rarely.
- A slide buries a stretch of the trail with debris. The trail stays closed until the debris is cleared: 12 hours with a patrol building in the ski area, 36 hours without. Lifts whose lines cross the debris close for the same time.
- A slide can destroy up to 3 buildings in its path, including houses and other city buildings. Welcome Signs are spared. A lift stops when its station is destroyed.
- A slide that catches skiers can injure up to 2 of them, or 1 with a patrol building in the ski area. An ambulance takes them to a hospital.
- A slide that reaches a road leaves debris on it. Cars drive at half speed until a road crew clears it, at the latest after 24 hours. While debris blocks the road to a Welcome Sign or a base station, no new guests arrive at that ski area, and the hub names the road.
- A slide that reaches a railway or tram track halves the trains' speed there until a crew clears it. Debris on a footpath does not slow walkers.
- Snow sheds come in three widths, 8, 16 and 24 m: a concrete gallery over a road, railway or path. A slide leaves no debris under a shed, nor on a road, railway or path more than 5 m above the ground, such as a bridge.
- A snow shed can follow a road or track onto a bridge. It takes its height from the road, track or path under it.
- Snow sheds close at bends. The sheds in your city do too.
- During a storm, lifts high on the mountain stop and run again after it. Chairs stop first and trams last.
- The hub says why a trail or lift is closed and when it reopens. The Today list names each slide, closure and storm stop.

**Ski patrol:**
- After closing, patrollers ride up after the last skier and ski the open trails, hardest first. The Today list counts the trails they covered.
- A patrol hut covers 12 ha of trails within 1 km of their tops, and a patrol HQ 24 ha. The hub's Mountain page shows the share of trails under patrol cover.
- When too few patrollers are on duty at night, the patrol calls staff in from home. Staff who live far from their lift get the call at 13:00, so they reach it in daylight.

**Lifts:**
- Close lift stops boarding: the lift runs until it is empty, then stops. The choice is saved.
- A tram closed mid-line finishes its run to the next station and parks. A reopened tram starts where it stands.
- Lifts built before 1.1 clear any trees left under their chairs when the city loads.
- At closing time every lift runs until the last skier is off. The first chair runs at 09:00.
- A lift row shows its last ride: day skiers board until then, never after closing time. A lift that gets no skiers says why on its row, for example "No riders: no trail or lift leads to its base".
- Fixed-grip chairs ride about 15 m apart (about 1,800 riders an hour), like a real lift. Older lifts re-space once when the save loads.
- On a power cut a lift stops where it is. Riders stay seated for one hour, then get off.
- A tram closed mid-line finishes its run to the next station and parks. A reopened tram starts where it stands.
- Building a lift fells the trees in its station footprints. Lifts from older saves clear their line of trees once when the save loads.
- Gondola cabins have clear glass and a seated interior. Skis ride in holders at the doors, and boards ride inside.
- Tram stations light their decks with the same floodlights as other lift stations. Their glass is plain with no rooms behind it, the tram base is gray stone, and the tram top is an open gantry.
- Clock hands on the Grand Lodge tower and the tram base follow the game clock, and stop in a power cut.
- New or refined models: the gondola cabin and grip, the gondola top station, the chairlift top terminal, the Grand Lodge, the Ski School and the snow gun lance.

**Snow and seasons:**
- Trails wear where skiers actually ski them.
- Today shows the snow report with a snow stake. Each hour of snowfall below freezing adds 0.35 m (14 in) of new snow to the report.
- Each ski area has one season state, and the hub, the lifts, the bills and the skiers all follow it. Cat tracks alone do not keep an area open.
- In spring the snow thaws over weeks, and trails close one at a time.
- In the off season a lodge counts a quarter of its winter value toward the attraction.
- Parasols, deck chairs, tables and heaters stay out on the lodge decks all year, so a winter deck is lively.
- Mountain Report and Ski Patrol post in Chirper about opening days, powder days, record days, new lifts, lifts without power, avalanches and the evening all clear, at most three posts a day. Locals post when they ski their first black trail.

**Hub:**
- The build strip has five fixed families: Lifts, Trails, Lodges, Services and Safety. A running tool shows its options as labeled rows, and More options holds the rest.
- The status line shows the running tool's keys as set under Options, Keybindings.
- Snow sheds are one tile in the Safety family, and its Width row picks 8, 16 or 24 m. The safety net fence is now in the Safety family only and left the Pathways menu of the game's toolbar. Fences already built stay.
- The header reads Open, Limited, Closed for the night or Closed for the season. A closed season names the month the ski area opens.
- A problem row such as No power names the attraction the ski area reaches once the problem is fixed. Two lifts with the same problem share one row.
- A lift shows how many people stand in line. A line that grows too long becomes a problem row, and its lever says to add a lift beside it.
- The Today page lists the day's events: power cuts, riders sent home, the evening sweep, danger changes, slides and storm stops.
- A click on a trail or a skier opens it in the hub, but a game object under the cursor comes first.
- In the Resort Planner, switched-on cat tracks of a group count toward its green trails, as a green way home.

**Signs:**
- A trailhead sign with the difficulty marker stands at the top of each trail, and edge poles line groomed trails and cat tracks.
- Sign gantries at trail junctions point to the trails and lifts that leave there, and to lodges nearby. A closed trail reads Closed on them.
- Closed trails get ropes across their entrances with a Closed plate, and an orange X on European grading.
- Merge signs stand where trails join, caution crosses where a cat track crosses a trail, and slow signs above a lift base where trails run together. Each lift has a status board.
- Options, Trail signs shows or hides all signs. With the Write Everywhere mod, signs show trail names.
- To place signs yourself, use the Signs tile in the Safety family. They are saved with the city. Signs Off keeps them, and the automatic signs keep clear of them.

**Lodges:**
- Off-road lodges no longer need a power line. They work without one and take power when a line reaches them.
- The Grand Lodge shows lit hotel-room windows at night. The other lodges, the Ski Patrol HQ and the Ski Patrol Hut light their rooms at night too. A lodge glows while it is open and its guests are inside, then keeps a few rooms lit after closing. Patrol buildings stay lit all night.

**Money:**
- Resort income now shows on the Park Fees line of the Budget instead of Public Transport Fees. Income booked before this version stays on the old line, so a year's chart splits between the two.
- If a park district covers your ski area, guests who paid its entry fee skip the lift ticket.
- A lift without power bills 25 % and has no line. A lift held for the season bills 25 %. A lift that runs while its area has no counted trail, such as the summer tram, bills in full.

**Options:**
- The options "Runs need snow top to bottom" and "Moving parts for older lift stations" are gone. Both rules are always on.
- The cold weather option is now a threshold slider, -10 to -40 °C. Your old setting carries over.
- New options: Snow on trails, Guns and lights along trails, Mountain hazards, Hazard frequency (25 to 200 %), Avalanches and Storm holds, Lunch break, Powder-day rush, Early skiers, Trail signs, Trail numbers, and Chirps from ski areas.
- New option "Avalanches can injure people", on by default. Off, it also turns off the slides during lift hours.

**Older saves:**
- The first load of a save from an older version offers to turn its painted runs into trails and bowls. A preview shows what each run becomes, and the game writes a backup save before it changes anything.
- Until you choose Keep trails or Undo conversion, the old runs stay on the map out of service. They earn nothing, draw no skiers and cannot be bulldozed.
- Undo conversion brings the old runs back with what they paid. A run that cannot become a trail is removed at Keep trails, and everything it paid comes back.
- Converted runs keep their names, ratings, paid fees, snow and glade trees. Cat tracks keep their graded ground. Converting also joins the loose trail ends it finds within reach.
- Trails do not load in older versions. A 1.1 save still loads in 1.0.5 without errors, but its trails are gone, and glade trees and snow guns lose their trail.

**Before you uninstall:**
- A save made without the mod loses its trails and their names. Use Delete all ski resort content in Options before you remove the mod, then save the city.

**Speed:**
- Editing a trail re-plans only the trails next to it, and loading a city spreads its first work over several frames.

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
