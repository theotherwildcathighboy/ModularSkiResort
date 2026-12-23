# BaseLinkRules: which rules a base area links, and when a base is known

A link rule that asks for a base reads `linked = its own distance OR one of the tests here`. So a base only adds links, and a city without
derived bases gets the distance rules alone. Tests: tests/TrailBatch TB-BL1-TB-BL6
(both real cities and random layouts: nothing lost), tests/BuildingBatch LB1-LB5 and LG8, tests/LiftBatch LU-4, LT-8 and TS125-ENTRY.

## The two tests
- `SameBase`: two members, by the number of their base. Numbers are unique over all ski areas, so two resorts side by side never link.
- `Inside` / `Enters`: a point or a cat track's outline in the base's outline. That is 125 m around every member, plus the notches the drawn
  outline rounds off (`BaseAreaRules.Outline`). Two members 250 m apart have only touching circles, but the drawn outline is up to 170 m wide
  between them. Without the drawn part, a track could end visibly inside a base and not count.

## Who asks
| Rule | Base clause | Kept |
|---|---|---|
| Cat track supply, both ends (`LodgeSupplyRule.Arrives`) | the track enters the base's outline | 25 m from the lot |
| Lunch (`SkiLunchRules.Links`) | same base, up to `BaseLinkM` 350 m | 200 m, at most 25 m of climb, +150 m spread |
| A tram's summer lodge (`SkiLiftSpreadRules.SummerLodge`) | same base | 400 m |
| Summit lodge served (`LiftServedRule.SummitServed`) | the lift's top station in the lodge's base | 300 m of a top, 100 m of a served trail |

Lunch stops at 350 m. The way back is timed and drawn as a walk only up to 400 m, measured to the load point. Beyond that it is a ski run.

## Who does not ask, and why
- Parking: the blue ring tells the player where car spaces count. A space inside the outline but over 600 m from the lodge lies outside
  that ring, and its guests would have the longest walks. It needs a base over 475 m wide.
- The coach's far end: today the coach goes to another lodge's door when the hill lodge has no road within 400 m. A farther road of the base
  would replace that stop with a turn on an open road.
- A tram as a winter entry lift: the clause could only send guests with a nearer lift on a walk over 400 m.
- The loose end of a cat track (`TrailEndRules.Held`): inside a base, Connect still joins a track to a trail.

## When a base is known
`SkiResortAttractivenessSystem.Recompute` calls `SkiBaseAreaSystem.Refresh` right after it linked the lodges to their signs. So the supply walk
and the summit lodges of a recompute read the bases of that recompute. The poll of SkiBaseAreaSystem (every 32 frames, paused too) finds a member
that moved without a recompute. Its `Revision` then asks for one, for a new lift charge snapshot and for new lunch links.
Before the first recompute of a load, and after an error, every number is 0 and every place is null.

A base can fall apart when the building between two parts goes. Supply then holds for one game hour like after a deleted track section
(`LodgeSupplyRule.HoldFrames`). Lunch, the tram and the summit lodge follow at once, as when a lift goes.
