# SlopeLoadRules: the snow that lies in a trail's start zone

The pure rules are `SlopeLoadRules.cs`. The city side is `SkiHazardSystem.Load.cs`, the saved value is `SkiTrailLoad.cs`, the hub's part is
`LoadRow.tsx`.

- **Two numbers, two questions.** The danger (`AvalancheRules`) reads the snow of the last 24 hours. It says when a slide can come, and when the
  patrol closes a trail. The load is the snow since the last slide or blast. It says how large the slide is. A storm is in both, but it never
  counts twice in one answer: the size roll reads the load in place of the 24 hours.
- **The unit.** Meters of snow as it falls, 0.33 m for an hour of snow. A place gets 40 to 60 such meters in a snowy year. They settle by 22 % a day, and
  each degree above 1 °C takes 0.15 m an hour. Without any slide the load comes to 9 to 13 m in the snowy climates.
- **Low.** Below 9 m a blast is the small release that harms nothing. The patrol clears each of its trails from 1 m on, every morning
  before the lifts open. It costs nothing, closes nothing and says nothing. A cannon that protects a trail alone fires a shot for it, with its gas and its closure
  until the lifts open.
- **Why a controlled trail never gets there.** One day of snow without a break adds less than 8 m, and it starts from less than 1 m.
- **High.** From 9 m on a blast brings down a slide of size 3, from 10.5 m on size 4, from 12 m on size 5. The slope caps the size. A trail
  with a patrol or a cannon then stays closed (`HoldStep`). Only snow, trees and trails in the way: the blast comes before the lifts open, without
  a question. A building, a road, a track or a lift in the way: the hub shows them and asks.
- **The question.** "Fire" costs the patrol's price or the cannon's gas. The blast comes when nobody is on the trail, on a trail that it crosses or at a
  building in the way. When it reaches more than the hub showed, it asks again. "Keep closed" asks no more. The load then goes down by thaw or
  by a slide of its own.
- **Nobody clears it.** On a trail without a patrol and a cannon the load raises the chance of a natural slide. So it does on a trail that the
  player closed. Up to 4.5 m the factor is 1, from 12 m on it is 3. It multiplies the chance that the danger gives, so a slope that never slides still does not.
- **After a slide.** Size 3 and more take all of the load. Size 2 leaves a quarter, size 1 a half.
- **Out of the season** a patrol that rests still clears its zones, so an area does not open under 12 m of snow.
- **What is saved.** The load, the hour up to which it counts and the player's choice, on the trail. A trail without it starts at 0, so an old
  city does not start with a wave of slides. An undone delete and a cut trail keep it.
- **The slides of the whole map** have no load. They are a few in a year from the snow of a height band, and no zone of them is known between two slides.
