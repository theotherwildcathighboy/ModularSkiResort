# TrackClimbRules: the climb on foot of a cat track or trail that goes uphill

A cat track or a trail can go down into a valley and up the other side. The grading does not object: it only limits the grade. Skiers cannot
glide up there. `TrackClimbRules` tells how many meters they climb on foot, and where. It is pure (GradeBatch GR-34). From 10 m in all
it is a hike-out. Real trails have them too, so the tool warns and never refuses.

## The walk

The input is the finished profile (`GradeProfile.Y`), or the ground under the center line (`OnGround`): a built track, and every
trail that is not graded. Bowls have no line and stay out. The heights are averaged over
6 m to each side, so the 3.5 m terrain cells do not count as rolls.

One skier goes from the higher end to the lower one. The drawing direction and the two-way flag do not matter. Ends within 2 m of
height have no downhill way: the walk runs both ways and the smaller climb counts.

- Energy per kg, step by step: the drop adds to it, friction and air take from it. It stays under the energy of the speed
  cap: 8 m/s on a cat track, 11 m/s on a trail (`SpeedCap`).
- At skating speed (1.5 m/s) the skater keeps going. Flat ground has no limit. A slope of at most 4 % works for 3 m of height.
  Each meter down gives one back.
- The height that is left is climbed on foot. Climbs less than 15 m apart are one. A climb under 2 m is a roll of the ground and does not count.
- The trail or track warns from 10 m in all.

## The constants

| Constant | Value | Where it comes from |
|---|---|---|
| `Friction` | 0.05 | Measured: 0.02 to 0.14 on groomed snow (Frontiers in Mechanical Engineering 2021, 728722), 0.03 at 5 m/s to 0.1 at 22 m/s (Journal of Glaciology) |
| `MaxSpeed` | 8 m/s (29 km/h) | An estimate: a moderate speed on a narrow track. 8 m/s carries a skier about 3 m up |
| `TrailMaxSpeed` | 11 m/s (40 km/h) | An estimate: on a wide trail, skiers who see a rise let the skis run. The mean speeds measured are 20 km/h for beginners and 32 km/h for intermediates. 11 m/s carries a skier about 6 m up, so rolls and benches stay quiet |
| `DragPerM` | 0.0035 per m | Calculated: 0.5 x 1.1 kg/m3 x 0.5 m2 / 80 kg |
| `SkateSpeed`, `SkateGrade` | 1.5 m/s, 4 % | An estimate: about 110 W for 85 kg |
| `WarnClimbM` | 10 m | A design choice: skiers accept a shorter hike |
| `SkateClimbM`, `StretchMinM`, `StretchGapM` | 3 m, 2 m, 15 m | Estimates, set so that the GR-34 cases come out right |

## The text

`Msg` gives `UPHILL` or `UPHILL_EVEN`. The second one also names the Even slope check, on cat tracks only. `EvenSlopeHelps` solves the ramp to find out. It
says no in these cases:

- The check is already on.
- Dig only: it fills no valley.
- The ends differ by less than 2 m or 1 %.
- The ramp is not feasible, or it needs more than 20 m of cut or fill.

## Where it shows

- The trail tool: while a cat track or a trail is drawn, for a pending piece, and as a notice after the build (EngineNotes/TrailStrokeToolSystem.Grade.md).
- A built trail or track: `TrailSystem.ClimbMetersOf` reads the ground once per shape and terrain epoch. The hub row has it as `climbM`
  (contract 163). It is a line in the tooltip of the trail's row, not a problem.

## Limits

- Each piece is judged alone. A valley drawn as two pieces that both start at the top does not warn.
- The walk starts at skating speed. It does not know that skiers come in fast from a steep trail.
- Ungroomed snow has the friction of groomed snow here. Deep snow brakes more.
- The Resort Planner uses this rule only when it smooths a cat track (EngineNotes/RunsFirstRealizer.md). AutoGenBatch counts the tracks and trails of its fixture plans that go uphill
  (`PlannerClimbs`).
