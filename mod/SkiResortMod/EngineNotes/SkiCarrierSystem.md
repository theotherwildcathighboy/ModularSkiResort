# SkiCarrierSystem: real citizens ski down on an invisible carrier

A skier rides an invisible ski carrier (`SkiSkierCarrierA`, kind 6). A Burst job moves the carrier along a spine (`ISpineSource`: arc length
to plan position, tangent, half width). The pure rules are in `SkiCarrierRules.cs` and are host-tested (`tests/LiftBatch` SC-1..SC-11,
SC-P). They cover lines across the width, S-turns, the lean, the time budget and the packed spine.

## Life of a skier

- **top**: the rider system calls `TopHandoff` for a rider whose chair reached the top station. The skill, tier and line of the skier come
  from its citizen hash (`Citizen.m_PseudoRandom`, `m_BirthDay`: saved by vanilla) and its age group. For a resident who took lessons, they
  also come from `SkiAbility` (`SkiCarrierSystem.Ability.cs`). The skill is frozen on `m_Aux` of the carrier for the run. A run whose spine
  starts within `GlideMaxM` of the station is picked by band and weight (`SkiRunGraphRules.PickTop`). The system creates a carrier at the
  composed pose of the rider with `SkiCustodyVehicle` (kind 6, `m_Host` = the run). Then `HandOff` of the rider system moves the rider onto
  it (one Set, `RidePassengerAnimation` = the stance below). With no run, it returns false and the rider system releases the rider at the
  top.
- **top transfer**: another lift base within 150 m of the top (a stacked lift) is a top transfer. `PickTop` weighs it against the runs of
  the top. The skier glides on its carrier straight to the line of that lift (`PhaseTransfer`, `SkiCarrierSystem.Graph.cs`).
- **down**: the job glides from the unload point to the run and skis the line. The skier has its own lane and turns. It leans INTO the turn
  by the sideways acceleration only, with the tier cap and 32 deg at most. It writes `Transform`, `InterpolatedTransform` and the culling
  bounds. The glide ends on the skier's own lane point at the entry. The lane holds from the entry and tapers only toward the end.
- **step off**: a fixed-grip chair keeps its riders to the crest at the unload line (`SkiCustodyRules.CrestUnloadM`). The crest stands
  1 m over the terrain, so the skier starts at its height (`CarrierState.StepOffM`) and comes down to the snow along the glide
  (`StationDeckRules.StepOffLift`). Not saved: after a load a skier in the glide stands on the snow.
- **unload**: the riders of one carrier come off at one top in one frame. Each starts `UnloadGapM` after the one before it
  (`UnloadSlot`, `SkiCarrierRules.UnloadStartS`). A later rider stands at the unload point until its turn. So a cabin empties one by one.
- **bottom**: near the end, the time budget decides (`SkiCarrierRules.AtBottom`: `Leisure.m_LastPossibleFrame` against a lap estimate, and
  the bottom lift accepting riders). Another lap: a lead-out to the line gate of the base station within `BottomReachM` of the end of the
  run. Then `TakeIntoLine` of the rider system takes it. Home: `ReleaseFromCarrier` of the rider system (the walk lanes of the station, else
  the nearest walk lane).
- **retire**: the empty carrier is deleted the next frame, after a check that its skier no longer sits in it.

## Custody rules

The custody rules (the custody section of the pipeline doc) hold here without exception.

- The seat is the vanilla boarding of the rider system. A carrier is never deleted while a creature sits in it.
- Every exit goes through the rider system (`EngagedInActivity` taken off). Check `Exists` and not `Deleted` before every touch.
- Every carrier carries `SkiCustodyVehicle` with `m_Host` set.
- Positions of off-screen riders are composed (parent `Transform` x `Relative`). Never use their own `Transform`.
- The decision matrix is `SkiCustodyRules.DecideSki`:
  - A carrier deleted while its run stands gets a new carrier at the same arc, with one Set (Hold). With Delete all: release.
  - The run is gone: the skier goes into the line of the bottom lift (Hold), or is released with `Delete all`.
  - A run edit: the skier is re-projected on the new spine. It eases over from its place to its line (`SkierClear.md`).
  - A lift gone, closed or out of power: nothing on the run. At the end the lift takes no riders and the skier goes home.
- Save and load: vanilla saves carrier and rider. Adoption rebuilds the state from the `Transform` of the carrier and `m_Host`.

## Stance

- A ride passenger with `RidePassengerAnimation` Standing plays the clip whose prop ID is `ActivityLocationElement[0].m_PropID` of the
  parent prefab (`ObjectInterpolateSystem.GetPropID:4807`, `RelativeObjectSystem:307-370`, decompile 1.7.0f1).
- At load the system writes the e-scooter prop ID (found by clip name, `ElectricScooter`) on the `SkiSkierCarrierA` prefab. The prop ID serves
  only the riders of the holding anchor (Standing). Line riders (`WaitingAccess`) do not use it.
- Every rider activity write goes through `SkiStance.ActivityFor(line.Board)`. Skiers get `Squats`. MoveJob picks the frame of the
  squat from the turn, the speed and the level (`SkiPoseRules.md`), and `SkiRiderComposeSystem` writes it. The pole grips follow the
  hands of that frame. Boarders get the relabeled glide clip (relabeled in `SetUpPrefab`, once per load).
- With `SkiPoseRules.Posture` off, and with a bridge override, a skier on its run holds one frame. It is frame 42 of 357: knees 58 deg, hands at the
  hips. `RiderGearRules.StanceVariant` moves it one frame either way, and the grips follow `StanceHand`.
- The relabel and its restore write the label fields only (`SkiStance.WithLabel`, `ClipLabelRules`). They never write `m_InfoIndex`,
  the renderer's slot of the loaded clip. A restore of the whole element writes a stale -1 over a loaded clip (`AnimatedSystem:1490`).
  A Body0 clip with no info draws the rest pose (`:345-380`). Then every boarder shows a T-pose from the second load of a session.
- The bridge op `skier pose` overrides the values until the next load (`SkiCarrierSystem.Stance.cs`).

## Body frame and gear

- `SkiCarrierRules.BodyRotation`: the carrier origin is the boot midpoint on the snow. The carrier, and so the rider, turns about it:
  heading plus roll (the lean plus the cross slope, at most 32 deg: `StackRoll`). Then `BodySlopeShare` of the slope pitch plus
  `ForwardTiltDeg` about the side axis. Then the side-on yaw of a boarder.
- The stack (skis or board and their rider) is lifted by `BoardLift` (at most 0.03 m) when the gear is edged.
- `BoarderShare` of the riders board (`SkiCarrierRules.BoardOf`, from the citizen hash: nothing saved). `GoofyShare` of those are goofy.
- Gear is `SkiSkierSkis` (skiers) or `SkiSkierBoard` (boarders), when loaded. It is one never-saved entity per carrier (`LivePath`). It is
  posed in the ski frame (`SkiCarrierRules.GearAxes`). The pose is on the terrain normal from four probes, edged by the lean that the cross
  slope leaves, with the board yawed per role. `SkiSkierPoles` (skiers) sit in the BODY frame, since the hands move with the body.
- Each gear entity gets a `PseudoRandomSeed` from the rider hash (`SkiLine.GearSeed` / `PoleSeed`). Its worn color is the color of the rider
  and stays the same after a reload.
- Object prefab names have no letter suffix: a re-export only repoints their meshes. A missing prefab is logged once per load and that gear
  is skipped.

## Phase and thread

`Modification4B`, AFTER `SkiRiderSystem` (its `TopHandoff` runs inside it) and BEFORE `SkiCustodyHeal` (`Mod.cs`). Main thread: events,
handoffs and structural changes (rare). Per frame: one `IJobParallelFor` over the carriers on `Dependency`, with terrain heights as a CPU
reader. `SkierCounts(run)` gives the skiers per `SegmentM` segment of a run.

## Run graph

- The spines come from one of three sources. For a trail, they come from its points. For a bowl, they come from its fall lines
  (`TrailSystem.LinesOf`: one spine per line, entry in the top band, all ending at the exit). For a 1.0.x run area, they come from its
  centerline (`GroomerCenterline`).
- The run graph (`SkiRunGraphRules`) chains the end of a run to a lift base, another run or a run-out. The skier picks by ability and by
  "leads back to a lift".
- The real traffic per segment goes to `TrailSnowSystem.SetTraffic`. A run whose end leads nowhere is named in the hub (`RunLive.runEnd`)
  and in the "Skiers [graph]" line.
- A chain keeps the skier on its carrier (no seat change). Only `m_Host` of the carrier moves to the next run. So a load adopts it on the
  run it skis.

## Log discipline

"Skiers" lines: created, the stance and gear lines once per load, ARMED and adoption per load, and one line per removal event. A summary of
handoffs comes every 4096 frames while skiers ski. The graph line comes when its counts change. An EXCEPTION line names one
skier that is out, or the full stop of the skiers (`EngineNotes/SkiRiderSystem.md`, Faults).
