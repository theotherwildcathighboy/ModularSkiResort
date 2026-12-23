# SkiLunchRules: the pure rules of the skier lunch break

Around midday, a day skier in custody may go to a lodge linked to a lift station. This happens when the skier reaches that station: at a top
unload, or at its arrival in the line of a base. It sits hidden on the lunch seat of the lodge (`SkiCustodyVehicle` kind 7, the `DeckSeat`
row of the custody matrix). `SkiDayLunchShareSystem` lists its citizen in the `LocationVisitor` buffer of the lodge while it eats. After the
stay, it skis off the top or walks back into the line of the base. `SkiRiderSystem.Lunch.cs` applies these rules. `SkiDayLunchShareSystem`
applies `LunchBufferRule`.

The file is pure: `System` and `Unity.Mathematics` only (`LiftBatch` `LunchTests` LU-1..LU-8 and `ResortBatch` `LunchBufferTests` link it).
The list parameters are `List<>`, not `IReadOnlyList<>`. The warm walk follows direct call tokens only. `get_Count` / `get_Item` reached
through the interface compiled at the first lunch decision (about 0.5 ms). On `List<>` they are warmed.

## Rules

- **link**: `Links` gives an own lodge (known tier, not a depot, not merged). The lodge is within `LinkM` (xz), or `BaseLinkM` in one base area (BaseLinkRules.md), of a lift station of the same
  ski area, and at most `ClimbM` above it. Skiers do not climb in boots. A lodge below is fine.
- **timing**:
  - `IsTaker`: 775 permille of the custody day skiers (600 for the clock outside custody), stable per citizen or party and day. The share
    keeps the number of lunches a day at its measured level (LT-7).
  - `HungryMinute`: a triangular draw 11:15-13:15, mode 12:15. `LastStartMinute` 13:45. `StayFrames`: 45-75 game minutes, shorter when late.
    `MayLunch` is the day guard: the lunch and one ride end by the deadline. Once a day.
  - `HungryAt` / `LeadMinutes` start a lunch at the decision point nearest the hungry minute, not the first one after it (LT-1..LT-4). A
    lunch starts at most half the gap to the next decision point of the rider early.
  - `HoldForAsk`: a ready rider in the line of a base boards only after its decision ran (LU-14, LT-6).
  - `NotTooLate` / `LateStayMinutes`: a lunch starts at most `LateMinutes` after the hungry minute. A late lunch ends when its own slot (the
    hungry minute plus the stay) ends, and at least after `LateStayMinMinutes` (LU-15, LT-7).
- **seats**:
  - `HasRoom`: a lunch starts only when the lodge has a seat for the whole party. The count includes the others inside at the last job pass,
    our lunchers, and the seats that a party memo still holds.
  - `PickLodge`: the nearest linked lodge with room, ties by entity index.
  - `PickLodgeBySeats` chooses among the lodges with room in reach (at most `ReachExtraM` farther than the nearest). On half the draws it
    takes the nearest. Otherwise it takes one weighted by free seats. It is stable per skier or party and day (`PickDraw`). With one lodge
    in reach it equals `PickLodge` (LU-13, LT-5).
- **party**: one decision per party (the hash of its key). The memo holds `MemoFrames`. A member joins with the same end (`JoinMemo`).
- **end**: `EndRoute` gives one of five ends. These are ski off the top, back into the line of the base, the line of another lift, and home.
  The fifth is a release (not a day rider).
- **off**: `Gate`: off (the Options switch, or an exception) ends every lunch, holds no memo and decides nothing.
- **buffer**: `LunchBufferRule.Classify`: one rule per `LocationVisitor` entry of our lodges.
- **tally**: `LunchWindowTally` (diagnostics only): the day skiers in custody while lunch could start. It is the denominator of the lunch
  rate in the hourly `Riders [day]` line and the rider read (LU-16). `CustodyDaySkiers` counts the day skiers on runs too.
  `MissKindAfterWindow` splits "missed" (asked inside the window) from "arrived after lunch" and "too late" (LU-18).
- **deck**: `PickDeckSeat` / `DeckHolds` / `SitPoseOf`: a luncher sits visibly on a free seat of the own seat props of the lodge. A family
  sits at one table where its seats allow, on seats that no vanilla visitor can reach first. A full deck leaves it inside (LU-17).
  `ReseatPick`: a luncher whose seat prop vanilla replaced takes the nearest open seat of the successor prop (`LiftBatch` LU106).
