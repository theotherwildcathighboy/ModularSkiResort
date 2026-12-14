# TrailSnowRules: the per-segment snow model of a spine trail

`TrailSnowRules` is pure: no ECS and no Unity engine types beyond Unity.Mathematics. tests/TrailBatch runs it headless, and
`TrailSnowSystem` only feeds it the air, the natural snow and the clock.

## Segments

A trail is cut into segments of `SkiTrail.m_StepCm` (10 m) of arc, in skiing direction. Each segment keeps:

- **Made**: the made pack, in meters as a float while live; `SkiTrailSnow.m_DepthMm` saves it in whole millimeters. It melts at the
  segment's own air (`PackMeltM`), and the guns build it (`PackStep`) where the trail has them.
- **Natural** snow is not ours. The vanilla grid holds it as fallen snow, read per segment (`RawNatural`, runtime only). `Natural` is that
  snow settled (`RunSnowRules.SettleStepM`, runtime only and never saved; see `RunSnowRules`).
- **The effective depth** is max(natural, made), the cat-track precedent (`TrackMadeSnow`). Made snow on top of natural snow is not
  added, so a grid read that already holds injected snow (a legacy run under the trail) is never counted twice.
- **The gun state** per segment. A segment whose natural pack reaches the stop depth stops its guns at once; its neighbors run on.
- **Wear** (traffic, in permille), the groom and ice frame stamps, flags (making, bare, thawed, icy) and the natural depth when it iced.

## Open state

The trail's open state uses the same rule as the run areas, on segment weights. A closed trail needs its area at the open bar (3 ft with
snowmaking on, 20 in without: `TrailSnowModel.OpenBarM`); an open trail needs its area at the keep bar (1 ft, or 6 in without
snowmaking) (`MeasuredShare`). The continuity walk runs over `ContinuityBands` bands of arc, not elevation: a trail has a skiing direction,
so a bare run-out is a band at the end. The worst merged band is mapped onto the run scale (`OpenShare`). `NextState` adds the
hysteresis.

Weights are areas in texel units (`TexelAreaM2`), so the band minimums (`ContinuityMinBandTexels`) mean the same as on a run.

## The bill

The bill is the sum over segments of area x rate (`SkiRunUpkeepRates`). A piste bills through `PisteUpkeep` (making area, cold area), and
a cat track through `TrackUpkeep` (plan area, making share), the same way run areas bill. The grooming plan
(`TrailRules.GroomingPlanMask`) scales grooming.

## Ice and bare spots

Ice and bare spots are look and stats only; the open rule reads depth. A segment ices when three things hold: its surface thawed (the air,
plus the sun on a sunny aspect, above freezing) and refroze; it went ungroomed for `IceUngroomedHours`; and it is steep or worn.
Grooming, fresh snow (natural depth `IceFreshSnowM` above the depth when it iced) or the guns making snow on it clear the ice. A segment is
bare when its effective depth is under `BareDepthM`.

## Melt

The melt is look only. `Warmth` is the trail's air above freezing, area weighted and smoothed over `WarmthTauHours`, so a night frost does
not grow the snow back. `Melt` is that warmth times the pack's thinness. The ribbon frays its edges wider and draws wet snow by it.
