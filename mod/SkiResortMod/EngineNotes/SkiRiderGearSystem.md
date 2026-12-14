# SkiRiderGearSystem: who wears gear where, who owns the gear entities, and why the system runs right after ChairPinSystem

## What the riders wear

A visible rider on a fixed-grip or detachable chair wears its skis or board on the feet and holds its poles. A visible rider standing in
a lift line stands on them. A visible rider in a gondola cabin has its skis (the carry pair, SkiSkierSkisCarry) in the door holders
outside, or its board upright in the aisle, and no poles. `RiderGearRules` holds the poses and the modes; `SkiRiderSystem.Gear.cs`
decides who wears gear. The tram draws none, because its glass is painted. A lift closed for the season, a hidden rider, the hold anchor
and a lunch seat draw none either.

## Ownership

Each geared rider owns one skis-or-board entity and one poles entity. They are made when the rider is first seen geared (boarding, a
line slot shown, a load) and deleted in the frame the rider is not (unload, boarding the next carrier, hidden). The ski carrier keeps its
own set: the top hand-off deletes this set, and the carrier makes its set in the same frame. So there is no shared custody of gear and
nothing to leak between the two systems. Gear is never saved (LivePath, the carriers' idiom), so a load starts empty, and riders saved on
chairs get gear at the first scan after the load.

## Phase

The system runs at Modification4B, right AFTER `ChairPinSystem` (Mod.cs). By then the chairs' Transform of this frame is written
(ChairPin's mover job, on Dependency), and the rider and carrier systems (earlier in 4B) have moved the riders. The pose job writes the
gear's Transform and InterpolatedTransform from the chair's Transform, which vanilla copies to the chair's drawn pose at Rendering, so
the gear never lags its chair.

## Threading

The main thread does a per-frame check of the geared riders, a scan of the rider table every ScanEvery frames, and the structural
changes. One Burst IJobParallelFor over the geared riders runs on Dependency.

## Log lines

The "Riders [gear]" ledger line lists the riders by mode, the gear entities held and alive, made and deleted, leaked (= made - deleted -
held) and the cost.
