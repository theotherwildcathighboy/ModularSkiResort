# SlopeLoadRules: the snow that lies in a trail's start zone

The pure rules are `SlopeLoadRules.cs`. The city side is `SkiHazardSystem.Load.cs`, the saved value is `SkiTrailLoad.cs`, the hub's part is
`LoadRow.tsx`.

- **Two numbers, two questions.** The danger (`AvalancheRules`) reads the snow of the last 24 hours. It says when a slide can come, and when the
  patrol closes a trail. The load is the snow since the last slide or blast. It says how large the slide is. A storm is in both, but it never
  counts twice in one answer: the size roll reads the load in place of the 24 hours.
- **The unit.** Meters of snow as it falls, 0.33 m for an hour of snow. A place gets 40 to 60 such meters in a snowy year. They settle by 22 % a day, and
  each degree above 1 °C takes 0.15 m an hour. Without any slide the load comes to 9 to 13 m in the snowy climates.
- **Low.** Below 9 m a blast is the small release that harms nothing. The patrol clears each of its trails from 1 m on, every morning
  before the lifts open, also a trail that the player closed. It costs nothing, closes nothing and says nothing. A cannon that protects a trail alone fires a shot for it, with its gas and its closure
  until the lifts open.
- **Why a covered trail does not get there.** One day of snow without a break adds less than 8 m, and it starts from less than 1 m.
- **The cap.** On a covered trail the load stops at 8.99 m (`Capped`), unless the player chose "stay closed" on an avalanche morning. That choice leaves the snow
  that is not cleared yet on the slope, and `FlagSkipped` keeps it until the next clearing. So the first morning of a new patrol hut or cannon in the middle of the winter is a
  small release. So is the first one after debris, and after the avalanches were off for more than 2 hours. With the avalanches or the natural
  disasters off no trail goes past the cap.
- **No slide by itself.** On a trail with a working patrol or cannon nothing comes down that the player did not order or that could reach
  something. That holds for a trail that waits for an answer, and for one that the player keeps closed.
- **High.** From 9 m on a blast brings down a slide of size 3, from 10.5 m on size 4, from 12 m on size 5. The slope caps the size. No small release
  runs there any more. A trail with a patrol or a cannon then stays closed (`HoldStep`). Only snow and trees in the way: the blast comes before the lifts open, without
  a question. A building, a road, a track or a lift in the way: the hub shows them and asks. From size 4 on it asks for an open trail in the way too.
  A size 3 slide closes such a trail for a short time only.
- **The question.** "Fire" costs the patrol's price or the cannon's gas. The blast comes when nobody is on the trail, on a trail that it crosses or at a
  building in the way. The hub asks again when the blast does more or costs more than the player approved
  (`LoadOrder`). A new count never changes what was approved, so snow that settles and falls again asks no second time. After a load the approved list is not known, and the hub asks. Each building,
  street, lift and trail is compared by itself: a new building in the place of an old one is new. The count ignores who is where at the moment. With injuries off
  the slide spares a building with people. It then takes no other building in its place. "Keep closed" asks no more. No slide comes down, the snow
  settles and thaws, and the trail opens when the load is under 9 m. The price is the closed trail.
- **A trail that the player closed** gets no large blast and no question (`LoadHold.Closed`). An order that waits is void when the player closes the trail.
- **Large slides switched off** (avalanches or natural disasters): every order and hold ends at once (`EndLoadsWhenOff`), and the hub has no row for it.
- **Nobody clears it.** On a trail without a patrol and a cannon the load raises the chance of a natural slide. Up to 4.5 m the factor is 1, from 12 m on it is 3. It multiplies the chance that the danger gives, so a slope that never slides still does not.
- **What the hub says before.** An area with more than one question has one row that opens the Trails list. An area with a high load that nobody clears
  has one row, when a building or a lift lies in the way. The count takes the largest slide that the slope can carry.
- **No record.** A blast of the resort, ordered or automatic, is not in the ski area's book of records (`m_OwnBlast`). A natural slide is.
- **The cost of a count.** A count at once took 7 to 41 ms in one frame of a large city with 55 trails. It is due for each trail with a high load, once a day and
  after each trail edit. The parts:
  - The city. All buildings and all road and track edges were copied to the main thread for each count, about the same time for each slide size.
  - The trails. Every 2 m of each trail near the slide was measured against the whole path. This part grew with the slide and with the trails around it.
  - The slide's snow. Its path, its sides and its rows ask for thousands of heights.
  - The buildings and edges in the box around the slide. Most of them are far from the path, but each one had the full test.
  - The lifts. Each piece of each lift line was measured against every 4 m of the whole runout, also where no lift is near.
- **What does less now.** `SlidePathRules.Span` looks from both ends of a trail and skips the places that the distance to the slide rules out.
  `SlideSnow.MayHit` rules out a building or an edge by one circle. `SlideSnow.Under` rules out a piece of a lift line by the box of the slide.
  Between the fingers of the slide's end, `AvalancheAreaRules.Over` asks only the rows near the line. Burst jobs list the city around the slide (`SlideReachBurst`). The answers are the same (tests AV-LC).
- **The slices.** The rest runs in parts (`SlicedCount`), 0.5 ms and one part more every 16 frames (`SkiLoadCountSystem`). One trail after the other, first those that wait for a blast.
  The row changes when a count is complete. A trail edit or terraforming starts the count again. After an edit no count runs until the start zones are read again.
  A finished row keeps the trails, the ground and the start zone of its count. When one of them is not the same any more, the next hourly pass has it counted again.
- **At once.** The player's order and the last look before a blast do the same steps in one frame, with a new largest slide. So what the player approves is up to date.
  The order also copies the buildings again, because the player can build while the game is paused. When the slope carries no large slide any more, the hold ends. A try of a waiting blast
  first asks for people at the known places. While somebody is there, it does not count.
- **The largest slide.** The hourly pass asked for it for every trail with a high load, one path walk each. It is kept now (`LoadSize`). `WarmSize` reads one trail an update again each
  day and after terraforming, from 6 m of snow on. After a load the first pass of the hazards does it before its own work, in its slices.
- **To measure.** The `Hazard [load]` line has the longest slice and the time of each part. `Hazard [cost]` has the longest of all. The bridge's `hazard load {trail, count: true}`
  counts a size 5 slide at once. Its reply has `countMs` for that and `sliceMaxMs`, `slices`, `slicedMs`, `parts` and `due` for the counts in slices.
- **After a slide.** Size 3 and more take all of the load. Size 2 leaves a quarter, size 1 a half.
- **Out of the season** a patrol that rests still clears its zones, so an area does not open under 12 m of snow.
- **What is saved.** The load, the hour up to which it counts and the player's choice, on the trail. A trail without it starts at 0, so an old
  city does not start with a wave of slides. An undone delete and a cut trail keep it.
- **The slides of the whole map** have no load. They are a few in a year from the snow of a height band, and no zone of them is known between two slides.
