# TrailSnowRules: the per-segment snow model of a spine trail

`TrailSnowRules` is pure: no ECS and no Unity engine types beyond Unity.Mathematics. tests/TrailBatch runs it headless.
`TrailSnowSystem` only feeds it the air, the natural snow and the clock.

## Segments

A trail is cut into segments of `SkiTrail.m_StepCm` (10 m) of arc, in skiing direction. Each segment keeps the values below.

- **Made**: the pack, in meters. It holds the guns' snow and the groomer's alike. It is a float while live. `SkiTrailSnow.m_DepthMm`
  saves it in whole millimeters. It melts at the segment's own air (`PackMeltM`). The guns build it (`PackStep`) where the trail has
  them.
- A groomed trail without guns has no gun state. Its `TrailGun` stays Stopped. While cold, its groomer tops the pack up to
  `GroomedTargetDepthM` (0.96 m). The grooming pass packs the natural snow into it (`GroomedPackM`). The top-up flags the segments
  as building (`SegMaking`, the ribbon's build look). It bills no snowmaking. TrailBatch TB-GT1.
  This free snow ends with the grace of the grooming sheds (`FreeTopUp` false): the groomer then only packs what fell.
- **The limits** of the grooming sheds and pump houses. `SkiOperationsSystem` sets them before each pass. The defaults limit nothing.
  With `GroomLimited`, tonight's pass covers the window `GroomFromM` to `GroomToM` only. `GunShare` is the part of the guns that has
  water. It scales the build and the making area. `WantAreaM2` is the area the guns want with full pumps. TrailBatch TB-CS.
- **When** a trail is groomed: `SnowcatWindow.TrailNow`, per trail. It is closed (30 minutes after its own close: sunset, or 22:00 with
  lights) and the sun is down, until 08:00. Cat tracks have no lights, so they count as unlit. Where the dark leaves less than an hour,
  closed is enough. So each trail has a window every night. TrailBatch TB-GW, ResortBatch GM-15.
- **Once a night**: noon parts two nights (`NoonFrame`), as in `OperationsRules.NightOf`. Before 1.2 the rule was half a day without a
  pass. A winter night is longer, so a trail was groomed twice in one night.
- The night's capacity is planned at noon in the fixed order of `GroomCapacityRules`. The hour a trail is groomed does not change its share.
- **Natural** snow is not ours. The vanilla grid holds it as fallen snow, read per segment (`RawNatural`, runtime only). `Natural` is that
  snow settled (`RunSnowRules.SettleStepM`). It is runtime only and never saved. See `RunSnowRules`.
- **The effective depth** is max(natural, made). This is the cat-track precedent (`TrackMadeSnow`). Made snow on top of natural snow is not
  added. So a grid read that already holds injected snow is never counted twice. An example is a legacy run under the trail.
- **The gun state** per segment. A segment whose natural pack reaches the stop depth stops its guns at once. Its neighbors run on.
- **Wear** (traffic, in permille), the groom and ice frame stamps, and the flags (making, bare, thawed, icy). The segment also keeps the
  natural depth at the time it iced.

## Open state

The trail's open state uses the same rule as the run areas, on segment weights. A closed trail needs its area at the open bar. That is 20
in, with or without snow guns (`TrailSnowModel.OpenBarM`). An open trail needs its area at the keep bar. That is 6 in (0.16 m), also
with or without snow guns (`MeasuredShare`). The continuity walk runs over `ContinuityBands` bands of arc, not elevation. A trail has a skiing
direction, so a bare run-out is a band at the end. The worst merged band is mapped onto the run scale (`OpenShare`). `NextState` adds the
hysteresis.

A closed trail opens at 07:00 or at a later full game hour up to 12:00 (`GatedState`, `CrossedOpenCheck`). It must hold the open bar for
`OpenHoldHours` first. After 07:00 its snow must also last until 20:00 in the air of the hours ahead (`LastsTheDay`). So no trail opens at
11:00 and closes in the warm afternoon. The hours at the bar are not saved. After a load, a closed trail whose first snow read is at the open
bar counts as having held it (`HoldAtFirstRead`). TrailBatch TB-R349.
An edit neither opens nor closes a trail (`EditMeasure`): the state and the hours at the bar go on. After a split or a join they are those of the
part that held the bar the shortest (`Rebuild`).

Weights are areas in texel units (`TexelAreaM2`). So the band minimums (`ContinuityMinBandTexels`) mean the same as on a run.

## The bill

The bill is the sum over segments of area x rate (`SkiRunUpkeepRates`). A piste bills through `PisteUpkeep`, by making area and cold area.
A cat track bills through `TrackUpkeep`, by plan area and making share. That is the same way run areas bill. The grooming plan
(`TrailRules.GroomingPlanMask`) scales grooming.

## Ice and bare spots

Ice and bare spots are look and stats only. The open rule reads depth. A segment ices when three things hold:

1. Its surface thawed and refroze. Thawed means the air, plus the sun on a sunny aspect, went above freezing.
2. It went ungroomed for `IceUngroomedHours`.
3. It is steep or worn.

Grooming clears the ice. Fresh snow clears it too: the natural depth must be `IceFreshSnowM` above the depth when it iced. The guns making
snow on the segment also clear it. A segment is bare when its effective depth is under `BareDepthM`.

## Melt

The melt is look only. `Warmth` is the trail's air above freezing, area weighted and smoothed over `WarmthTauHours`. So a night frost does
not grow the snow back. `Melt` is that warmth times the pack's thinness. The ribbon frays its edges wider and draws wet snow by it.
