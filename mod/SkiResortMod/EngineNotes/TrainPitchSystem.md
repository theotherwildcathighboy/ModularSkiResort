# TrainPitchSystem: how a tower's sheave trains follow the rope, and where the bones are written

Header: `Systems/TrainPitchSystem.cs`.

```text
A line tower's sheave trains pitch with the rope.
CS2 draws each span's rope straight to the tower's anchor, so the rope corners there. A rigid train cannot seat its wheels on a corner.
The trains are articulated: two half-trains hinged on the main pin, which lies on the anchor, each
pitched to its own span's rope. The tower mesh is skinned with bones "TrainFront*" (the half on the tower's +z side) and "TrainBack*"
(-z). Each bone's origin is the anchor its rope corners at (a second rope on the same half, the tram's haul rope, gets its own bone,
e.g. "TrainFrontHaul"). The pitch is visual only. The tower Transform stays yaw-only (AlignSystem resets it on every node update) unless
TowerLeanSystem leans it. The rope lanes keep anchoring on the prefab's sub-lane ends, which the bones turn about.
  TrainPitchSystem (Modification4B, after LiftCensusSystem): per tower with train bones, it takes the pitches from the rope lanes the
    engine built (LaneSystem runs at Modification4). Every lift-edge rope lane end on the tower's anchors gives its angle along the
    tower's +z (LiftAlignMath.LaneEndPitch). The lanes leaving toward +z average to the front pitch, those toward -z to the back pitch
    (LiftAlignMath.HalfPitches: each clamped to TrainPitchLimit, the type's steepest rope but at most 30 deg. The half-break is clamped
    to MaxHalfBreakDeg). The system keeps the result in TrainPitch and the TrainBonePose buffer (not saved: the first census of a load
    recomputes every tower).
  Wide tram saddles: a tower whose mesh is a tram tower of art letter D or later (LiftAlignMath.WideTramSaddle on
    the RenderPrefab name) takes the tram saddle's limits instead (LiftAlignMath.TrainLimits: each half to TramSaddlePitchLimitDeg
    60, the half-break to TramHalfBreakMaxDeg 30). The letter C meshes keep 30 / 20, so this code never folds them past their art.
  Train limits (hub row LiftTrainLimit): the same pass measures every line tower with anchors, rigged or not, by how far its
    rope asks past those limits (LiftAlignMath.TrainOverDeg on the unclamped pitches). A tower over TrainWarnDeg enters TrainOver. When
    that set changes the pass asks LiftCensusSystem for a coalesced build, which reads it into LiftCensus.Node.TrainOverDeg.
  TrainBoneSystem (Rendering, after InitializeBonesSystem): writes the bones. Skeletons exist only near the camera. They come back at rest
    on every (re)allocation (InitializeBonesSystem.cs:57-70, :161-171). Vanilla never writes a None bone (ObjectInterpolateSystem
    AnimateStaticBone has no case for it). So a Burst job re-applies the rotations each frame where they differ.
The bone indices come from the mesh's ProceduralAnimationProperties by name (bone names are not kept at runtime). The engine builds the
ProceduralBone buffer in m_Bones order with m_BindIndex = that index (MeshSystem.cs:549-562). Then it sorts the buffer by hierarchy
depth, parent and source (InitializeMeshJob, MeshSystem.cs:162-164, :237). Sibling order is not kept, so the slot is the one whose
m_BindIndex matches. The Bone buffer follows the sorted slots (ProceduralSkeletonSystem.GetSkinMatrices). The Skeleton index is the
prefab SubMesh index (ObjectInterpolateSystem.cs:344-351).
  Head: a DQ / GD mesh with a bone named "Head*" (child of Root, origin on the
    same pivot line as the halves) is headed. The head (gantry, deck, trains' carrier) turns to LiftAlignMath.HeadPitch: the bisector
    Of the ropes clamped to +-HeadRelMaxDeg (20) relative to the mast.
    The halves turn to the head +- MaxHalfBreakDeg (HeadedHalfPitches). Its train limit is HeadedTrainOverDeg. Head
    and halves are siblings on the mast. A pose change re-arms TowerNumberTileSystem, which poses the tiles (and the GD beacon)
    through the head.
  Mast lean: TowerLeanSystem leans a steep tower's mast about its foot. Every bone is local to the mast, so the pass
    takes the mast's pitch (LiftAlignMath.MastPitch of the tower rotation, 0 on a plumb tower) off the absolute lane-end pitches
    before every limit above. So the train limits and the hub row are relative to the mast.
  Padded face uphill: TowerLeanSystem turns a tower 180 deg where vanilla's yaw put its +z (pad, TrainFront)
    downhill. Nothing here depends on the yaw. Front / back, the pitches and MastPitch are all read along the tower's current +z.
    So on a turned tower TrainFront is the uphill half, and both halves read nose up (LiftBatch PF-3).
  Carrier clearance: the carrier hangs plumb in the world. So the system clamps, last, a half whose WORLD pitch
    (half + mast) passes the art's limit for the tower's family and head (LiftAlignMath.WorldHalfMaxDeg: FG support / Break 41.5,
    GD support 55, GD Hold 45, DQ Hold 57.5. The head comes from the prefab name, LiftTowerPlanConstants.HeadOfTwin).
    The clamp is LiftAlignMath.PoseTrain: one rule for the system and LiftBatch PC-9. Therefore a built tower past the limit never
    renders the carrier through its train. Its excess joins the train limit (hub row LiftTrainLimit).
  Stations: the line's end node at a station is owned by the station, and the first span's rope corners at the station's
    anchors. A station mesh with bones "NoseTrain*" (the outer half of its nose train: origin on the anchor, rest pose along the
    in-station rope) pitches that half to the line rope (LiftAlignMath.StationNosePose: the tower limits, the inner half is static
    on the in-station rope). A hosted end tower with train bones (the fixed-grip top's) takes the tower rule, with the in-station
    rope (anchor to the bullwheel's tangent point, from the catalog's WheelLocal) as the rope of its station side. An over-limit
    station is logged only: it is not in the hub row. A station-side entity that loses its line goes back to rest.
```
