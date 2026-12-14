# TrailSignSystem.Closures: the live layers of the derived trail signs

The plan of the derived signs (`TrailSignRules.PlanDerived`) is pure. This partial keeps the live side. That is what changes with the
trails' flags, the hazards and the season, without a re-plan. Nothing here is saved. Everything is rebuilt from the trails and the flags
after a load (`ResetState` via `ResetDerived`).

## The closed layer

The check runs every `ClosureCheckFrames` frames, when no re-plan and no burst is running. This is the lamp idiom of
TrailSignSystem.Junctions.cs. Each piste's flags are read straight from its SkiTrail, and `TrailSignRules.ShowsClosed` decides. A trail
shows closed in three cases: the player closed it, its snow does not open it, or a hazard closes it (`HazardClosed`). This applies only
while the trail's area (its Welcome Sign) has a piste open by snow.

On a change, only that trail's rope sets stand or go. They are `Standing.Closures`: planned with the trail, stood only while closed. Every
gantry with a blade naming the trail stands again. The reason is that Write Everywhere freezes a blade's text per entity. So "(Closed)"
needs a new blade, and so does the A2 sash. There is at most one [closed] line per `ClosureLogS` of real time.

## The seasonal layer

The same check handles each trail's slow, merge and caution signs (`TrailSignRules.IsSeasonal`). They are `Standing.Seasonal`: planned
with the trail. They stand only while their area is in season. So a summer hill shows no slow zone (`CheckSeasonal`).

## The hazard seam

`HazardClosed` is the one-function seam to the hazard system: `HazardRules.ClosesTrail(SkiHazardSystem.On, SkiHazardSystem.ReasonOf)`.
It is the rule that `HazardRules.TakesSkiers` reads. So the ropes stand exactly while a hazard keeps skiers out. "Mountain hazards" can be
off, or the first hazard pass may not have run. Then `ReasonOf` reads None, and the layer follows the two flag bits alone. A hazard reason
change moves `SkiHazardSystem.Version`. But the layer needs no hook, because it reads every `ClosureCheckFrames` frames.

## The trailhead name

Each standing trailhead name strip (`SkiTrailheadNameStrip`) maps to its trail (`m_TrailheadOf`). The Write Everywhere formula
`SkiSignWe.TrailheadName` uses that map. A strip stands only with Write Everywhere names and a named trail. Without it, the header alone
is a finished sign.

## The lodges

The gantries' Lodge rows list every lodge of every ski area, active and inactive, but not merged buildings (`GatherLodges`). The door is
taken as the footprint center, because the real door is not read. The rendered name is used while names are on. `LodgeRevision` feeds the
input hash.
