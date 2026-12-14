# TrailSignSystem.Closures: the live layers of the derived trail signs

The plan of the derived signs (`TrailSignRules.PlanDerived`) is pure. This partial keeps the live side: what changes with the trails'
flags, the hazards and the season, without a re-plan. Nothing here is saved: everything is rebuilt from the trails and the flags after a
load (`ResetState` via `ResetDerived`).

## The closed layer

Every `ClosureCheckFrames` frames, when no re-plan and no burst is running (the lamp idiom of TrailSignSystem.Junctions.cs), each piste's
flags are read straight from its SkiTrail, and `TrailSignRules.ShowsClosed` decides. A trail shows closed when it is closed by the player,
not open by its snow, or under a hazard closure (`HazardClosed`), and only while the trail's area (its Welcome Sign) has a piste open by
snow.

On a change, only that trail's rope sets stand or go (`Standing.Closures`: planned with the trail, stood only while closed). Every gantry
with a blade naming the trail stands again, because Write Everywhere freezes a blade's text per entity: "(Closed)" needs a new blade, and
so does the A2 sash. There is at most one [closed] line per `ClosureLogS` of real time.

## The seasonal layer

In the same check, each trail's slow, merge and caution signs (`TrailSignRules.IsSeasonal`; `Standing.Seasonal`: planned with the trail)
stand only while its area is in season, so a summer hill shows no slow zone (`CheckSeasonal`).

## The hazard seam

`HazardClosed` is the one-function seam to the hazard system: `HazardRules.ClosesTrail(SkiHazardSystem.On, SkiHazardSystem.ReasonOf)`.
It is the rule that `HazardRules.TakesSkiers` reads, so the ropes stand exactly while a hazard keeps skiers out. With "Mountain hazards"
off, or before the first hazard pass, `ReasonOf` reads None, and the layer follows the two flag bits alone. A hazard reason change moves
`SkiHazardSystem.Version`, but the layer needs no hook: it reads every `ClosureCheckFrames` frames.

## The trailhead name

Each standing trailhead name strip (`SkiTrailheadNameStrip`, stood only with Write Everywhere names and a named trail: the header alone is
a finished sign) maps to its trail (`m_TrailheadOf`) for the Write Everywhere formula `SkiSignWe.TrailheadName`.

## The lodges

The gantries' Lodge rows list every lodge of every ski area, active and inactive, but not merged buildings (`GatherLodges`). The door is
taken as the footprint center, because the real door is not read. The rendered name is used while names are on. `LodgeRevision` feeds the
input hash.
