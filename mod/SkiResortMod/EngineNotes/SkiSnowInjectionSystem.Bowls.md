# SkiSnowInjectionSystem.Bowls: how a bowl's snow share is measured from the vanilla snow map

This partial of `SkiSnowInjectionSystem` measures a bowl. A bowl is natural (no guns and no grooming, `TrailRules.FeaturesOf`), so its
snow is the vanilla snow the game lays and melts.

## The measure

The measure reads the newest snapshot of the snow map (`TrySampleDepthM`, a 3 x 3 texel mean). It takes one sample per 14 m texel over
the bowl's mask (`TrailSystem.SnowSamplesOf`). Each sample is weighted by its coverage. The share of samples at or above the no-gun trail bar
(`RunSnowRules.TrailOpenBarM`, 20 in) is the bowl's share. The usual open / close hysteresis (`RunSnowRules.NextState`) is kept per bowl
for this load. Without a snapshot (no readback yet, or all stale), the bowl gets the estimate `GetRunSnow` gives every unmeasured run. The
measure is read again every BowlRefreshFrames sim frames, not per call.

## The snapshot

A bowl counts as a natural run for the measure-only readback (`BowlsToMeasure` in Topup), so a city whose only runs are bowls is
measured too. The per-segment trail model (`TrailSnowRules`) takes over corridor trails. A bowl stays on this grid measure.

## Settling

The map's depth is snow as fallen. Each sample's snow is settled like a trail segment's (`RunSnowRules.SettleStepM`). The settle state is
runtime only: the first read of a load, or of a reshaped bowl, starts at SettleStartM. The share and the shown mean both read the settled
depth.
