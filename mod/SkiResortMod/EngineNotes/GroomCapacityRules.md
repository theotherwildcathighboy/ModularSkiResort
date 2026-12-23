# GroomCapacityRules and GroomNetwork: who is groomed tonight

Pure rules (no engine types). `tests/TrailBatch/GroomCapacity.cs` runs them (TB-GN, TB-GC). `SkiOperationsSystem` feeds them.

## The network (GroomNetwork)

- Input: the trails of one ski area on which a machine can drive. Groomed pistes, cat tracks and natural open trails are in. Bowls and
  glades are out.
- Nodes stand at the ends of every trail, where two trails join or cross, and at most 400 m apart. An edge is the drive along the spine.
  Machines drive up and down.
- `Route` holds the shortest way between every two nodes. `Order` is the list of trails that need a groomer.
- The order in which one tour visits trails (`Visit`) does not depend on the shed: nearest neighbor, then 2-opt. So a moved shed changes
  the ways to the trails, not the picture on them.
- A trail groomed every 2nd or 4th night has a phase (`Phase`). The phases spread the area over four nights (`CycleNights`). `DueOn`
  answers for a night's number. The number comes from the date, so a load does not shift it.

## The budget

- A groomer drives `NightBudgetM` = 8,000 m a night. Its work on a trail is area / `WorkWidthM` (8 m). 6 ha are 7,500 m of work, and the
  500 m that are left are the ways of a shed beside its trails.
- The visible machine drives 3.33 m/s, that is 606 m a game hour. From 17:00 to 08:00 that is about 9.1 km. So the budget and the picture
  agree. With night skiing the machines have fewer hours. The driven tours then go up to 6.4 m/s (SnowcatNight.md).
- The ways count from the shed's door to the trail, between trails, and home.

## Shed to trail

- The door links to every piece of the network within `ShedLinkM` (250 m), over the snow beside the trail.
- No snow route: the straight distance times `NoRouteFactor` (2). No way counts more than `MaxWayM` (3,000 m). So a trail that no route
  reaches can still be groomed, and its machine appears on it.

## Who comes first

1. The plan: every night before every 2nd night before every 4th.
2. The way from the shed in rings of 250 m, counted from the nearest trail on. Without the rings, a few easy trails far away used up the
   night of all groomers. On a real 19-trail resort, 4 groomers then did 11 ha instead of 18.
3. The easier trail, then the gentler one, the smaller one and the start point. No entity index is in the order: it changes at a load.

The last trail that fits gets a part. A trail gets the same share on each of its nights, so nothing flickers from night to night.

## The readers

- The snow model reads `GroomPlan.Share`, `FromM` and `ToM` (`Assign`).
- The driving snowcats read `Tours` and `Drive`: per groomer the stops in order, the way to each and the way home.
- The coverage colors read `LookSteps` (`Look` runs it to the end). It is a plan with one more shed at a position, once with 1 and once with 4 groomers. `Keep` holds the ways of
  the standing sheds, so a moved ghost pays only for its own.

A longer way never gives more while the served order stays the same. When a move turns the order of two trails, the sum can rise a
little. TB-GC3d holds it under 1.5 ha, and under 0.5 % of the steps.
