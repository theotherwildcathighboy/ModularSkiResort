# RiderGearRules: where the skis, poles and board of a rider go

`RiderGearRules` places the gear of riders off the runs (on a chair, in a gondola cabin, in a lift line) and the poles of a skier on the
runs. It is pure (Unity.Mathematics only), host-tested (tests/LiftBatch `R115Tests`) and Burst-callable (no managed arrays in the pose
calls).

## The modes

- **Seat.** A rider on a chair (the fixed-grip triple or the detachable quad) has skis or the board on the feet. On the triple, which has
  no foot rest, they hang nose-down from relaxed legs, tips low. On the quad they rest level on the foot bar, which is always down in the
  exported mesh (lift_chair.py `DQ_BAR`). The poles are in both hands: on the triple they are held in the lap and hang down beside the
  skis, nearly plumb; on the quad they point forward and down over the foot bar. Alternate seats use a steeper or flatter angle, so
  neighbors' poles never meet. The tram draws no gear: the riders are inside the painted glass, and a hidden pair is the honest choice.
- **Cabin.** A rider in a gondola cabin (the 8D body, lift_cabin.py `--holders v1`): a skier's pair stands in its row's holder on the door
  leaves outside, tail in the pocket of its column, tips up and leaned out. A boarder's board stands upright in the aisle between the two
  rows at its column: boards ride inside. There are no poles in a cabin.
- **Line.** A rider standing in a lift line has skis or the board flat on the terrain under the feet, and the poles upright beside the
  boots with their tips on the snow.
- **Runs.** A skier's poles sit in the hands of its stance variant (`StanceHand`: the squat frame's hands at the hips). They then
  counter-rotate about the grip by the body's pitch, so the shafts point down and back instead of reading as a bar at chest height. The
  counter-rotation stops where a tip would come closer than `TipMarginM` to the snow.
- **Board on a chair.** The board hangs from the front foot (the left foot of a regular rider, the right of a goofy one). Its front
  binding holds that boot, and its rear binding sits empty under the seat, the way a rider rides a chair. There is never an empty binding
  ahead of the knees.

## Frames

The rider frame is the body's: +z forward, +y up, +x right. Its origin is the clip datum: the floor of a standing rider, or the seat datum
`SkiCustodyRules.SitDatumM` under the seat top of a sitting one. The chair frame is the carrier's: a seated rider's Relative
(`SkiCustodyRules.SeatOffset`) is its rider frame there, with identity rotation.

Gear meshes come from skier_gear.py. Skis and poles have their origin at the boot midpoint on the snow plane, nose +z. The board has its
origin at the midpoint between its bindings on its base, nose +z; `SkiCarrierRules.BoardMeshYawRad` turns it for the role.

## Where the numbers come from

The clip points are the vanilla Male_Bench_Sitting and Male_Idle joints, which are constant over the clip and were read from the game's
animation data offline. The gear sizes are skier_gear.py's, and the chair numbers are lift_chair.py's. `R115Tests` reads both scripts and
fails when a number in this file drifts from them.
