# SkiRiderSystem.DeckSeats: visible lunch on the own seats of the lodge

A luncher on the hidden kind-7 lunch seat (`SkiRiderSystem.Lunch.cs`) sits visibly on a free vanilla seat of its lodge. This lasts from the
end of its walk in (`ArriveAt`) to its `LunchEnd`. The pure picker is `SkiLunchRules.PickDeckSeat` / `DeckHolds` / `SitPoseOf` (`LiftBatch`
LU-17).

## Seat cache

- Per lunch lodge, the cache holds the `BenchSitting` `ActivityLocationElement`s of its sub-object props (`TableSetCommercial`,
  `GardenBench`, `ChairCommercial`, `DeckChair`: the engine registers them as seats). They are stored as world poses: prop `Transform` x
  element pose. This is the pose where vanilla seats a walker (`CreatureUtils.CalculateTransformPosition`, 1.7.0f1 `:342-393`).
- The cache is built with the lunch link rebuild (`RefreshLunchLinks`, main thread, never per frame).
- Each seat keeps the `Transform` of its prop. Vanilla keeps the sub-object entities when their owner is updated (`SubObjectSystem.cs:2643,
  3478-3523`), so a rotated or nudged lodge keeps live props at new poses.
- The `Transform` of the lodge is compared when a seat is asked or checked. The prop `Transform` of the seat is compared when it is taken or
  checked. A change caches the lodge again, re-poses its seated lunchers (and the kind-7 anchor when the lodge moved) or stands them up.
- One `Lunch [seats]` line per lodge and load, on change only (through `LogAfterFrame`: the rebuild can run in the timed pass).
- Vanilla makes the sub-objects of a building again when its snow flag flips. The trigger is `WetnessSystem.cs:62-95` (1.7.0f1): the
  accumulated snow of the `Surface` crosses 15 of 255. It sends a `SubObjectsUpdated` event when the sub-object mask of the prefab has
  `Snow`. `SubObjectSystem.cs:3384` sets the `Snow` requirement.
- The deck chairs, outdoor sofas and parasols forbid snow (`WeatherObject`, docs/research/art/prop-weathering.md 4.2). On our buildings
  the patio patch of `SkiSeasonDressSystem` keeps them out all year (lunch on the deck in winter is intended). A rebuild still makes the
  props again, and the placeholders roll their variants again.
- Seen on Corwen in spring: Grand 20 -> 31 seat props at about 11:55, Hut 5 -> 7 and Summit 10 -> 16 at about 13:00. Before this rule
  the cache kept the gone props until its next rebuild.
- A seated check or a pick compares the direct sub-object list of the lodge (`DeckSubChanged`). It reads the list at most once per
  `DeckSigFrames` per lodge. A change caches the lodge again at once. The bridge read and the lunch link rebuild compare it too.
- A luncher whose prop was replaced moves to the nearest open seat of the successor prop (`SkiLunchRules.ReseatPick`). The successor
  stands within `ReseatPropM` of the old prop. With none, the luncher stands up hidden.
- An open seat has no luncher of ours, no live hold and no town visitor. The rebuild reads the town visitors first when the lodge has
  reachable seats. A live family hold on a replaced prop moves to the successor too, so the next members of the family sit at that table.
- Every rebuild whose sub-object list changed counts as a deck rebuild, whichever path asked for it.
- The hourly phrase counts the seats a town visitor held at the last seat check of each lodge. The seat finds of the load are a sum over
  every check. They climb all day (236 of 268 seats in the field read). The phrase names them as finds.

## Sit

At `ArriveAt` (`LunchPass`, its visibility budget) the system does the following.

1. One `Relative` Set (the seat pose in the frame of the kind-7 anchor) and the `RidePassengerAnimation` activity.
2. It writes the own `Transform` and `InterpolatedTransform` of the rider to the composed pose. This is harmless:
   `RelativeObjectSystem.cs:167-170` draws the `InterpolatedTransform` of the anchor x `Relative`, so the writes only keep reads honest.
3. It sets the `InterpolatedTransform` of the anchor to its `Transform` (a loaded anchor has none: `IEmptySerializable`), then Show.

- Culling and LOD of a passenger use the bounds of the anchor, copied every frame (`PreCullingSystem.cs:1357-1363`). They are measured to
  the lodge center, so a far seat can pop in or out by its offset from it.
- The activity is `BenchSitting` when every character style of the creature has it (`CharacterStyleData.m_ActivityMask`. The
  `CreatureData.m_SupportedActivities` of vanilla is the union of these masks, `ObjectInitializeSystem.cs:1424-1427`). Otherwise it is
  `JoyRideSitting` (the pose of chair riders) when every style has that. Otherwise the luncher stays inside.
- A passenger activity with no clip plays `clips[0]` (`ObjectInterpolateSystem.FindAnimationClip`, `:4713-4715`). A non-Standing passenger
  takes `AnimatedPropID.Any` (`GetPropID`, `:4810-4827`), so the clip needs no prop.

## Family and vanilla seats

- A family sits at one table where its seats allow. The first member holds seats for the members still walking in. The next members take a
  held seat or a seat at the table of a seated member.
- Seats on props linked to a walk lane can hold a town visitor. Those seats come last. Before one is used, the moving object search tree is
  read (read only, once per lodge and frame). The test is the own test of vanilla (`CreatureUtils.ActivityLocationIterator`, `:24-52`): is a
  moving object within 0.5 m of the 1 m forward segment of the seat? A visitor already sitting keeps its seat.
- Vanilla cannot see our luncher, because a passenger is in no search tree. So a visitor may later sit on it. This is accepted: it is rare,
  and roadless lodges have no linked seat.

## End

`LunchEnd` hides the luncher before the ski-out or walk-back set (`EndLunch`). With a full deck, no seats or no sitting clip, the luncher
stays hidden inside. Show and Hide take one unit each of the visibility budget of the line pass. A stand-up hide is never refused: with the
budget out it is forced and counted, so no luncher stays visible on a freed seat.

## Memory

Memory only. A load adopts a seated luncher with its lunch over, and `AdoptLunch` hides it at once (its saved pose has no `Unspawned`). The
"asked inside the window" set is memory only too. After a reload past 13:45, the takers not lunched read "arrived after lunch".
