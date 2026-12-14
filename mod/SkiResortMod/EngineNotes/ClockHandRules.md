# ClockHandRules: clock hands that the engine turns with the game clock

`ClockHandRules` holds the pure rules of the clock hands. It is linked into tests/BuildingBatch (`ClockHandTests`). The Blender twin is
assets/blender/clock_hands.py, with the same numbers and the same bone names. Engine citations are `File.cs:line` against the Game.dll
decompile 1.7.0f1.

## How vanilla turns a hand

No code of ours turns a hand. The clocks are the Grand Lodge tower and the tram base station tower. They carry one TimeRotation bone per
hand (`Game.Prefabs.BoneType.TimeRotation` = 26, BoneType.cs:31). Vanilla poses it in ObjectInterpolateSystem's `UpdateTransformDataJob`.
That job is Burst, parallel, and for near-camera objects only (ObjectInterpolateSystem.cs:263-268). The pose is in AnimateStaticBone
:1022-1040: angle = timeOfDay x m_Speed, and rotation = rest x RotateY(angle).

`timeOfDay` is the rendered frame's day fraction, with 0 = midnight (RenderingSystem.cs:231, TimeSystem.cs:104-107). The UI clock reads
hour = 24 x the same fraction (TimeSystem.cs:187-194). `m_Speed` is authored in turns. MeshSystem.cs:479-480 converts it with the
authored-rate rule. So it is in turns per game day: 2 for the hour hand and 24 for the minute hand.

## Direction and rest pose

Unity is left-handed: a positive turn is clockwise seen from the tip of the bone's +Y. Our hand bones point out of the dial. So a
positive `m_Speed` runs clockwise seen from the front. Vanilla's TrainStation01ClockPointers01 points its bones into the dial and authors
-2 and -24 instead. The rest pose is 12:00. A hand stands still while its building has no power (RequireElectricity :1024).

## Cost

The mod spends 0 ms per frame. The engine spends one switch case and a quaternion per hand bone of a near-camera clock.

## The rules

- `HandAngles`: the clock rule, in degrees clockwise from 12 on a 12-hour face. The hour hand moves 30 per hour + 0.5 per minute. The
  minute hand moves 6 per minute.
- `EngineAngles`: what the engine draws for a day fraction with our speeds (timeOfDay x turns per day x 360).
- `IsHandBone` / `ExpectedSpeed`: the bone names that the generator writes (ClockHour<k>, ClockMinute<k>) and their m_Speed.
- `CheckBone`: one bone of a clock mesh as the import surgery must leave it (type 26, the speed of its hand).
