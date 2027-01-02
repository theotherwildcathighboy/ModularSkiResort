# SkiRiderGearSystem: who wears gear where, who owns the gear entities, and why the system runs right after ChairPinSystem

## What the riders wear

- A visible rider on a fixed-grip or detachable chair wears its skis or board on the feet and holds its poles.
- A visible rider standing in a lift line stands on them. At the load gate they lie level on the station's load deck
  (`RiderGearRules.StandsOnDeck`: the body is more than `OnDeckM` over the terrain).
- A visible rider in a gondola cabin has no poles. Its skis (the carry pair, SkiSkierSkisCarry) are in the door holders outside. A board
  stands upright in the aisle.

`RiderGearRules` holds the poses and the modes. `SkiRiderSystem.Gear.cs` decides who wears gear. The tram draws none, because its glass
is painted. A lift closed for the season, a hidden rider, the hold anchor and a lunch seat draw none either.

## Ownership

Each geared rider owns one skis-or-board entity and one poles entity. The system makes them when it first sees the rider geared. That is
at boarding, when a line slot shows, or at a load. It deletes them in the frame the rider is not geared. That is at unload, at boarding
the next carrier, or when the rider is hidden.

The ski carrier keeps its own set. The top hand-off deletes this set, and the carrier makes its set in the same frame. So there is no
shared custody of gear and nothing to leak between the two systems. Gear is never saved (LivePath, the carriers' idiom). So a load
starts empty, and riders saved on chairs get gear at the first scan after the load.

## Phase

The system runs at Modification4B, right AFTER `ChairPinSystem` (Mod.cs). By then, ChairPin's mover job (on Dependency) has written the
chairs' Transform of this frame. The rider and carrier systems (earlier in 4B) have moved the riders. The pose job writes the gear's
Transform and InterpolatedTransform from the chair's Transform. Vanilla copies that Transform to the chair's drawn pose at Rendering. So
the gear never lags its chair.

## Threading

The main thread does a per-frame check of the geared riders and a scan of the rider table every ScanEvery frames. It also does the
structural changes. One Burst IJobParallelFor over the geared riders runs on Dependency.

## Log lines

The "Riders [gear]" ledger line lists the riders by mode, the gear entities held and alive, and the made and deleted counts. It also
lists leaked (= made - deleted - held) and the cost.
