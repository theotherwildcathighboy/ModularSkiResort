# RiderGearRules: where the skis, poles and board of a rider go

`RiderGearRules` places the gear of riders off the runs: on a chair, in a gondola cabin, and in a lift line. It also places the poles of a
skier on the runs. It is pure (Unity.Mathematics only) and host-tested (tests/LiftBatch `R115Tests`). It is Burst-callable: the pose
calls use no managed arrays.

## The modes

- **Seat.** A rider on a chair has skis or the board on the feet. The chair is the fixed-grip triple or the detachable quad. The triple has
  no foot rest, so the skis hang nose-down from relaxed legs, tips low. On the quad they rest level on the foot bar. The foot bar is always
  down in the exported mesh (lift_chair.py `DQ_BAR`). The poles are in both hands. On the triple they are held in the lap and hang down
  beside the skis, nearly plumb. On the quad they point forward and down over the foot bar. Alternate seats use a steeper or flatter
  angle, so neighbors' poles never meet. The tram draws no gear. The riders are inside the painted glass, and a hidden pair is the honest
  choice.
- **Cabin.** This mode is for a rider in a gondola cabin (the 8D body, lift_cabin.py `--holders v1`). A skier's pair stands in its row's
  holder on the door leaves outside. The tail is in the pocket of its column, and the tips are up and leaned out. A boarder's board
  stands upright in the aisle between the two rows, at its column. Boards ride inside. There are no poles in a cabin.
- **Line.** A rider standing in a lift line has skis or the board flat on the terrain under the feet. The poles stand upright beside the
  boots, with their tips on the snow.
- **Runs.** A skier's poles sit in the hands of the frame its body shows (`SkiPoseRules.Hand`, or `StanceHand` for the still frame). They then
  counter-rotate about the grip by the body's pitch. So the shafts point down and back, and they do not read as a bar at chest height. The
  counter-rotation stops where a tip would come closer than `TipMarginM` to the snow.
- **Board on a chair.** The board hangs from the front foot. That is the left foot of a regular rider and the right foot of a goofy one.
  Its front binding holds that boot, and its rear binding sits empty under the seat. That is the way a rider rides a chair. There is never
  an empty binding ahead of the knees.

## Frames

The rider frame is the body's: +z forward, +y up, +x right. Its origin is the clip datum. For a standing rider that is the floor. For a
sitting rider it is the seat datum `SkiCustodyRules.SitDatumM` under the seat top. The chair frame is the carrier's. A seated rider's
Relative (`SkiCustodyRules.SeatOffset`) is its rider frame there, with identity rotation.

Gear meshes come from skier_gear.py. Skis and poles have their origin at the boot midpoint on the snow plane, nose +z. The board has its
origin at the midpoint between its bindings on its base, nose +z. `SkiCarrierRules.BoardMeshYawRad` turns it for the role.

## Where the numbers come from

The clip points are the vanilla Male_Bench_Sitting and Male_Idle joints. They are constant over the clip and were read from the game's
animation data offline. The gear sizes are skier_gear.py's, and the chair numbers are lift_chair.py's. `R115Tests` reads both scripts. It
fails when a number in this file drifts from them.
