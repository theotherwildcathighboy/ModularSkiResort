# SkiStance: how vanilla clips give skiers and snowboarders their stance

`SkiStance` builds the ski stance from vanilla animation clips. Every slope skier rides with `RidePassengerAnimation { Squats }`. The
frame comes from `SkiPoseRules` (the bend of the knees). Without it the clip is pinned at `SquatT0`, or one frame either side of it
(`RiderGearRules.StanceVariant`). Skiers get no blend:
`SquatMixW` is 0, and the e-scooter clip is only a comparison for the test bridge. Snowboarders show their relabeled
`Skateboarding_Gliding`. Its time runs through the loop of the blend clip, or is pinned at `BoardT0` without `SkiPoseRules`. It is blended at `BoardMixW0 = 1` toward `Vehicle_Scooter01Stopped` (route 1b). Engine
citations are `File.cs:line` against the Game.dll decompile 1.7.0f1, as they stood in the source header.

## Nothing is saved

`Animated` is `IEmptySerializable`. The relabel is a run-time edit of prefab-entity buffers and is redone at every load.
`RidePassengerAnimation` holds a vanilla activity. So when the mod is removed, a saved Squats rider plays the squat loop, which vanilla
picks for it. The bridge op `skier pose` overrides any value for a test (dev only). A load puts the production values back.

## Route 1: the squat

With an activity other than None, Standing, Enter or Exit, `GetPropID` returns Any. `FindAnimationClip(Idle, Squats, Body, Any)` then
picks `*_Gympark_Squats` (ObjectInterpolateSystem.cs:4807-4828, 4711-4748). `SkiRiderComposeSystem` pins the clip time: it writes
`m_MovementSpeed.x = 1` and `m_Time.x = t x length`.

In `RelativeObjectSystem` the movement delta of a Relative rider is 0 (:346/353/355, ObjectInterpolateSystem.cs:4385). So with a
nonzero speed the time stays put (:4498-4500). The write lands after `RelativeObjectSystem` queued this frame, so it shapes the next
frame (RelativeObjectSystem.cs:373).

## Route 1b: the blend

The blend uses `Body0I` plus `m_Interpolation`, the slot vanilla uses for its turning blend (AnimatedSystem.cs:426-430), toward the
e-scooter clip. The passenger path never resets `Body0I` while the clip matches (:4405-4450).

## The snowboard relabel

`*_Skateboarding_Gliding` has activity None and type None, a pair that no human code path asks for. It is variation 54 of a 69-clip
group. Its buffer element becomes Idle plus an activity that no human Body Idle clip uses, variation 0 of 1, FullLoop. The passenger path
then picks it for every boarder (`FindAnimationClip`, :4721-4729).

The relabel is restored at every load's `OnGamePreload`, because prefab entities live for the whole session. `SkiCarrierSystem`'s prefab
step redoes it.

The relabel and the restore write label fields only (`ClipLabelRules`). These are `m_Type`, `m_Activity`, the variation pairs and
`m_Playback` on the live element, never the rest. The element also holds `m_InfoIndex`, the renderer's slot of the loaded clip.
`AnimatedSystem.LoadAnimation` writes it (:1490). A game session never unloads a loaded clip. Only the editor does (:1620-1680).
A restore of the whole element, as saved at the first relabel, would write `m_InfoIndex` -1 back. Boarders drawn in that load had the
clip loaded and marked loaded. So after the next load the clip would stay "loaded" with index -1. `SetAnimationFrame` then draws the rest
pose for a Body0 clip with no info (:345-380). Every boarder would stand in a bind pose (T-pose).

## The boot walk blend

A boot walker shows the walk clip in `Body0I` over the idle clip of its activity (`SkiRiderComposeSystem`, WalkJob). In the lift line it keeps
that activity, so the game never resets the slot. StandJob clears it (`BootWalkRules.WalkLeft`). Else the rider stands in line in mid-stride.

## The blend target

The look is `Vehicle_Scooter01Stopped` at weight 1. The feet are about +-0.25 m apart on the +-0.265 bindings, with the knees bent. That
clip is not relabeled itself. It is Standing / Idle with the Scooter01 prop, the clip vanilla asks for when a Scooter01 rider stops
(`GetPropID`, ObjectInterpolateSystem.cs:4807-4828). A relabel would leave that rider without it, because on a miss `FindAnimationClip`
gives `clips[0]` (:4713-4715). The `Body0I` slot plays it at the Body0 time (AnimatedSystem.cs:426-430).
