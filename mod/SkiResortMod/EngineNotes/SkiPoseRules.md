# SkiPoseRules: the body of a skier on a run

The game has no ski clip. A mod can choose a clip, its time and one second clip with a weight. It cannot turn a single bone. So all of
a skier's body work is a moment of a clip the game has.

## The bend of the knees

`Gympark_Squats` goes down for the first time from frame 34 (knee 16 deg) to frame 60 (104 deg). Both feet stay on the ground. A skier
uses frames 38 to 47 (34 to 82 deg). `Frame` adds up four parts:

- the speed: frame 38.8 when slow, 41.2 from 12 m/s on
- the turn: `Turn` is 0 between two turns and 1 in the middle of one. The skier sinks up to 2.6 frames, and 0.8 more per level.
- the skier's own habit, 0.6 frames either way

`Turn` comes from the phase of the line and not from the lean. The lean holds its cap through most of a turn and changes sides in about
0.2 s, which is too fast for knees. From the phase, the clip runs at 29 frames a second at most (test SP-1).

The body also leans ahead less when it is slow (`TiltRad`). The lean itself stays the one of `SkiCarrierRules.Pose`: into the turn, from
the speed and the curve, with a cap per level.

## The hands

`Hand` is the middle of the two hands per frame, read offline with `tools/anim-clips.cjs`. The two sexes are the same to the millimeter.
The poles take it, so the grips never leave the hands.

## The boarders

A boarder shows `Vehicle_Scooter01Stopped`, the only clip with the feet as wide as the bindings. It has no deeper knee. Its time runs, so
the hips and the head move a little. The loop closes: frame 121 equals frame 0.

## The clips' names

The game knows a clip by its short name: `Idle`, not `Male_Idle` as the file is called. `SkiStance.FindByName` looks for the whole name
`Idle`, because many names hold that word. Without the second clip a skier who rests keeps the squat's standing frame.

## The way to the renderer

`MoveJob` writes `CarrierState.Look` (time, weight, clip). `SkiCarrierSystem.CopySeated` copies the looks beside the bodies, and
`SkiRiderComposeSystem.PoseJob` writes them to `Animated`. All of it but the copy runs in Burst. Nothing is saved.
