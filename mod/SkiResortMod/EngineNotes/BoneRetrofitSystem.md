# BoneRetrofitSystem: skeletons for an old save's lift stations and clock buildings

`BoneRetrofitSystem` gives an old save's lift stations and clock buildings the skeleton that their current mesh needs.
`BoneRetrofitVerifySystem` checks the result a few updates later.

## Why a loaded object can lack its skeleton

The game gives an object Skeleton + Bone + BoneHistory only in one case. Its prefab archetype must be built from a mesh with
ProceduralAnimationProperties (Game.Prefabs/ObjectGeometryPrefab.cs:92-95, 157-161, decompile 1.6.4f1). A loaded entity keeps the
archetype of its save. Vanilla's `RequiredComponentSystem` adds only BoneHistory to entities that already have Bone
(Game.Serialization/RequiredComponentSystem.cs:494, 1187-1190). It never adds a skeleton.

Take a station placed with a mesh without bones (the FG O stations, ET62P). Load it with a mesh that has bones (P, ET62Q). Then it has no
skeleton. The bullwheel and nose-train bones are never uploaded, and the art stays in its rest pose. On a 1.0.3 save, 4 of 4 FG stations
and the hosted SkiLiftTerminalTowerTop had no Skeleton after the load.

The same holds for the clock hands (`ClockHandRules`). These are TimeRotation bones that vanilla turns with the game clock. Without the
retrofit, a Grand Lodge or a tram base station placed before its mesh had hand bones would keep its hands at 12:00 forever.

## What the retrofit does

The system runs once per load, in the Deserialize phase, right after `RequiredComponentSystem`. That is before the batch and culling
post-deserialize steps (SystemOrder.cs:803, :865, :891). One structural call adds the three buffers to every object of
`RetrofitPrefabs` that has no Skeleton. The prefab's mesh must carry a bone that one of our writers drives, or a clock hand bone:

- "Bullwheel*" (`BullwheelBoneSystem`).
- "NoseTrain*", "TrainFront*", "TrainBack*", "Head*" (`TrainBoneSystem`).
- "ClockHour*", "ClockMinute*" (vanilla's TimeRotation in ObjectInterpolateSystem.cs:1022-1040, decompile 1.7.0f1).

A prefab whose mesh has no driven bone gets nothing. So no empty markers go into saves. The result is the state that vanilla loads for a
skeleton object from a save. All three components are IEmptySerializable. The buffers load empty, and `InitializeBonesSystem` sizes them
near the camera (InitializeBonesSystem.cs:59, 129-146).

## Never in a running city

A run-time add exited the game in a probe. That add was Skeleton + Bone without BoneHistory, from a bridge op at UIUpdate. The exact path
is unproven, because the Updated tag of that op does not survive to the next culling pass. A second reason holds without it.
BatchDataSystem.cs:734-741 reads `Skeleton[meshIndex]` with no length check. So a skeleton added after the load and not yet sized is read
out of range at the next full property update.

## Scope

Only the exact prefabs in `RetrofitPrefabs` are touched, and they are all ours. tools/check-archetype-swap.js (ARCHSWAP) fails a
released prefab that gains bones and is not listed. The retrofit is safe to repeat: the query excludes entities that already have a
Skeleton. The prefabs resolve through `PrefabLookup`, with the PrefabID fast path first and then a name scan. SkiLodgeGrand is
Editor-saved (version 1), and the name-only key misses it on the pack.

## Logging and failure

- One "Lifts [retrofit]:" line per Deserialize run, with the count, the prefabs and the scan time. In the same update every added entity
  must show all three buffers. Else the system writes one "!!!" line.
- One "Clocks [cost]:" line per load. It says which clock prefabs carry hand bones and whether each bone is authored right. The rule is
  `ClockHandRules.CheckBone`: m_Type 26, m_Speed 2 or 24. The line also says that the mod spends 0 ms per frame on the clocks.
- `BoneRetrofitVerifySystem` checks the buffers again `VerifyAfterUpdates` main-loop updates later. It writes one OK line, or one WARN.
- An exception is the off switch. The system writes one "!!!" line, adds nothing, and does no check until the next load. The stations
  then keep their rest pose. The retrofit always runs. There is no option for it.
