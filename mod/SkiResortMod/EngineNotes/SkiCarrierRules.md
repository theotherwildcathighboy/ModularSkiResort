# SkiCarrierRules: how a carried skier picks its line, leans and decides on another lap

`SkiCarrierRules` holds the pure rules of the ski carriers (skiers on an abstract spine). `SkiCarrierSystem` applies them, and
tests/LiftBatch `SkiCarrierTests` pins them.

## Ability tier

The tier is a stable hash of the citizen (`Citizen.m_PseudoRandom` + `m_BirthDay`, both saved by vanilla). The hash maps into the mix
green 20, blue 60, black 15 and double black 5 (an estimate). The tier itself is not saved. It is a stand-in until a saved SkiAbility row
takes over. The ability system then keeps the seed or replaces `TierOf`.

## The line

Every skier has its own line down the spine: a lane across the trail width plus its own S-turns. Both are in units of the usable half
width. So |lane| + amplitude <= 1 keeps the line inside the width at every point. Ability sets them. Beginners traverse the whole width in
long, wide turns. Experts stay near the fall line (the spine) with short, tight turns. Lane and turns taper to the spine over the first
and last meters, so handoff points sit on it.

## Lean

A skier leans into the turn, from the sideways acceleration only. The along-track part of the acceleration tipped bodies forward. The lean
is capped by tier at 15, 19, 23 and 25 degrees. It never goes past `MaxLeanDeg` = 32. Body up = normalize(g up + a_side).

## The path

A skier glides in from the lift top (the unload point) to the entry arc, skis the spine, then leads out to the lift gate. Speed ramps from
`GlideSpeedMps` to the skier's speed and back near the end. The spine parameter advances at v / |dP/ds|. So the skier's real speed along
its winding line is v.

## Time budget

At the run's end, the skier can take another lap. Two things must hold: it can board before its deadline, and the ride ends within an hour
of it (`LapFits` / `LapBudgetFrames`: the last chair). `AtBottom` is the stricter rule that the tests compare. It uses the whole lap plus
`HomeMarginFrames`. Otherwise the skier goes home and is released at a walk lane.
