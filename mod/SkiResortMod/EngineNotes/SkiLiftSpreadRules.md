# SkiLiftSpreadRules: how skiers pick a lift

Header: `Systems/SkiLiftSpreadRules.cs`. The rules are pure. `SkiCarrierSystem.Spread.cs` applies them at a lift top and at a
run's end. `SkiRiderSystem.Day.cs` applies them at the lodge.

## The problem it solves
Without a spread rule, every lodge fed its nearest lift only. At a run's end, a skier lapped the nearest base of that run
while its time allowed. A chain onto another run came only when that lap was refused. So the lodge's lift kept its skiers all
day (65 to 90 riders). Lifts that skiers reach only by skiing stayed empty. Lifts that share the base area stayed empty too.

## The lift factor
Every choice that leads to a lift gets a weight from that lift. Three choices lead to a lift. They are a top run by the lift
at its end, a top transfer by its target, and a choice at a run's end. The weight is the product of these parts:
- `LineFactor`: a wait as long as the ride halves the weight. It never goes under `LineFloor`.
- `ExploreBonus`: for a lift the skier has not ridden today.
- `StayBonus`: for the lift it just rode. A skier laps a lift a few times before it moves on.
- `ClosedShare`: for a lift that takes no riders now.

The weight is soft. The classes of `PickTop` and `PickRoute` stay. A route home goes first, and the ability must fit. So a
beginner never goes down a run that does not fit.

## The run's end
A skier with time for a lap has three options:
- Lap the own base of the run. This is the default.
- Lead out to another base within `BottomReachM` of the end. This is a shared base area (`RunGraph.NearBases`).
- Ski a Run exit whose run ends at another lift. This is one hop at `ChainShare`. The band of the run must fit the skier
  (`SkiCarrierRules.BandFits`).

Each move must fit the time of the skier. `MoveInTime` adds the lap through that lift and `HomeMarginFrames`. For a day
skier, it also adds the longer walk home from that lift. So late in the day, skiers drift back toward their lodge. One seeded
weighted draw makes the choice (`SkiAbilityRules.PickSeed`). The draw is deterministic per skier and frame window. No state
is saved.

## The lodge
A lodge feeds every open lift whose base lies within `EntryExtraM` of its nearest one. The value is the same 150 m that a
run's end reaches. The hidden walk goes at 1.67 m/s, so 150 m takes 90 s. This is about `HomeMarginFrames` (30 game minutes)
and less than one lap. `EntryWeight` weights each lift. It uses the extra walk and the line wait against `EntryKneeS`. A
lodge never feeds a far lift, because the hidden walk covers only about 300 m per game hour.

## Feed (the "Skiers [lifts]" line)
The line tells why a lift gets riders or not. A lift gets riders when a lodge feeds it. It also gets riders when skiers reach
it. They reach it from the lift of a lodge through top runs, top transfers, run ends and their base areas. A lift gets no
riders in two cases:
- No run ends at its base and no top transfer reaches it (`NoWayIn`).
- Only runs and transfers from unfed lifts reach it (`OnlyFromUnfed`).

An empty unfed lift is correct.

The lodge side counts every standing lodge that takes arrivals (`TakesArrivals`), not only the ones a skier has reached. So the answer
is right at once after a load, at a second base and in a second ski area. Before the attraction has its first result of a load, the
feed is Unknown and no line is written. The list is copied again after every recompute (`ReadLodgesAgain`), so a lodge that is
bulldozed, switched off or moved counts as it stands.

Guests walk to the nearest lift that takes them. A lift the player closed or one without power is passed over (`IsOutOfService`), so the
next one in reach is fed. Snow, night and season closures do not change the layout.
A lift out of service carries nobody up. An upper lift that only its top leads to is `OnlyFromUnfed`, so the hub says that it gets no riders.
The closed lift itself keeps its feed. A lower lift without power has the same effect on the lift above it.

A lift with a rider today never reads as unreached (`FeedShown`). Example: snow closes the nearest lift, and guests walk to the next one.
After midnight, the riders of the day before count until the first lift hour is over.
This memory of riders is not saved: after a load it starts empty.
The mod writes the line again only when the text changes. A different distance to the nearest lodge is not a change.
