# AvalancheMorningRules: the choice of an avalanche morning

The pure rules are `AvalancheMorningRules.cs`. The city side is `SkiHazardSystem.Morning.cs`, the row is `MorningRow.tsx`.

- **Which mornings.** The ones that `AvalancheRules.Step` controls already, and quiet ones (below). Without a choice nothing is written, so the
  storm guard and the pacing of a season stay as they are.
- **What a choice moves.** Only `UntilFrame` of the trails that wait. `Step` never shortens it on the same day, so the hourly pass keeps the choice.
- **Which trails a blast takes.** Those that open at least half an hour sooner, and one hour before their own close. The close is 22:00 with
  lights and the sunset without. Only these are counted, billed and blasted.
- **Stay closed.** The trail keeps the frame of its morning decision in its own `SkiSetting` row, so "wait" gives exactly that time back.
  The row stands on the trail, so it survives a change of the ski area. A piece of a cut trail has no row. Then the danger of now decides.
- **Trails that join later.** After "stay closed" they stay closed too. After a blast the row asks again, for these trails alone.
- **The quiet morning.** `Step` closes a covered trail for 2 hours when its danger reaches `ControlAt` during the day. The year's weather table
  is known, so the forecast is exact. The row shows only when such a closure will take open hours from a trail.
  Its blast sets `FlagControlToday`, and `Step` then closes the trail no more that day. It must be done before the first chair.
- **What is saved.** The until frames and the flag (`SkiTrailHazard`), the choice with its day on the Welcome Sign, and the frame above on the
  trail. A blast is paid at the click. After a load the row says that it is paid, and the look comes back without a cloud.
- **Pause.** The choice is made in the UI phase and shows at once. The first blast comes 0.1 game hours later, when the time runs.
- **One after the other.** `AvalancheCloudRules.MaxLiveSets` clouds can burn at once. `BlastTick` waits for a free one until half an hour before the
  trails open. Then it goes on without a cloud. A blast with people below it goes to the end of the line.
- **The noise** is the rumble of the cloud. The city's noise pollution does not change: one short event would leave no trace in that map.
- **The price** is booked as trail upkeep of the ski area.
