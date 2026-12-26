# AvalancheMorningRules: the choice of an avalanche morning

The pure rules are `AvalancheMorningRules.cs`. The city side is `SkiHazardSystem.Morning.cs`, the row is `MorningRow.tsx`.

- **Which mornings.** The ones that `AvalancheRules.Step` controls already. The choice adds no closure and changes no danger, so the storm guard
  and the pacing of a season stay as they are.
- **What a choice moves.** Only `UntilFrame` of the trails that wait. `Step` never shortens it on the same day, so the hourly pass keeps the choice.
- **What is saved.** The until frames (`SkiTrailHazard`) and one `SkiSetting` row on the Welcome Sign, the day and the choice. A blast is paid at
  the click. After a load the row says that it is paid, and the look comes back without a cloud.
- **Pause.** The choice is made in the UI phase and shows at once. The first blast comes 0.1 game hours later, when the time runs.
- **One after the other.** `AvalancheCloudRules.MaxLiveSets` clouds can burn at once. `BlastTick` waits for a free one until half an hour before the
  trails open. Then it goes on without a cloud.
- **The noise** is the rumble of the cloud. The city's noise pollution does not change: one short event would leave no trace in that map.
- **The price** is booked as trail upkeep of the ski area.
