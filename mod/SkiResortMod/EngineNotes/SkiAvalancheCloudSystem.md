# SkiAvalancheCloudSystem: a never-saved, short-lived effect at a world position (1.1 T357)

Decompile-verified against Game.dll 1.7.0f1 (`tools/decompile/1.7.0f1`), except where a line says "unverified".
The research and the options we rejected are in `docs/research/1.1/T357-REPORT.md`.

## The mechanism

- **Prefabs (code-made, OnGamePreload, `AvalancheCloudAsset.Register`).**
  - One `EffectPrefab` on `AvalancheCloudRules.Graph` (SkiAvalancheCloudVFX). r16: the graph is WaterVaporHugeVFX only. The test slot 10
    look test and the owner picked it. BuildingCollapseVFX and DustcloudVFX read as brown dirt, so r16 took them out. It has a `VFX` component whose
    `m_Effect` is the vanilla prefab's VisualEffectAsset, copied by reference. `m_MaxCount` is 32 (our own budget). There are no
    conditions, and `m_DisableDistanceCulling` is true.
  - One carrier `TransformPrefab` (SkiAvalancheCloud) with one `EffectSource` row: that effect, the base scale (0.6),
    intensity 1, no bone, no animation.
  - The rumble is an `EffectPrefab` with an `SFX` component on our own clip. Its carrier is SkiAvalancheRumble. See "The rumble".
  - `PrefabSystem.AddPrefab` creates the entity immediately (PrefabSystem.cs:88-185). LateInitialize fills the carrier's
    `Effect` buffer later (EffectSource.cs:71-98).
- **Owner, one entity per cloud point.** Its archetype is `PrefabRef`, `Game.Objects.Transform`, `EnabledEffect`, `EffectInstance` and
  `EffectsUpdated`.
  - It has no `Object` and no `Event`, so EffectControlSystem treats it as a static owner (EffectControlSystem.cs:121).
  - It has no `CullingInfo`, so the effect cannot be owner-culled: an owner-culled effect needs a NearCamera owner (:169, :224-231).
    That is why `m_DisableDistanceCulling` is true (EffectData.m_OwnerCulling = !m_DisableDistanceCulling, EffectPrefab.cs:44).
  - A not-owner-culled static effect goes into the effect search tree (Effects/SearchSystem.cs:295-311, :129-145). It is culled by
    its own 1 m bounds (SearchSystem.cs:426-455). "Seen from far away" below has the distance.
- **Never saved.** SerializerSystem.cs:203-211 skips every entity with `EffectInstance`. ClearSystem destroys the owners on a load. The
  system only clears its lists in OnGameLoadingComplete.
- **Frame order.** The system creates and deletes owners in GameSimulation, which runs in LateUpdate (SystemOrder.cs:74).
  - The next MainLoop runs RenderingSystem/PreCulling, where EffectControlSystem runs (SystemOrder.cs:675). It also runs the effect
    SearchSystem. Both see the `EffectsUpdated` or `Deleted` tag before the Cleanup strips it (GameManager.cs:2493-2509).
  - This is the same pattern as the snow-gun plume (EngineNotes/SkiSnowGunPlumeSystem.md).
- **VFX slots.** VFXSystem gives each VFXData prefab its index and its m_MaxCount in Initialize, after each PreDeserialize.
  - A prefab added after that keeps m_Index 0 and draws in another effect's graph.
  - So the system spawns a cloud only when `VFXData.m_MaxCount == CloudMaxCount` and the carrier's Effect buffer has its row
    (`AvalancheCloudAsset.NotReady`).
  - Past m_MaxCount, VFXSystem drops instances silently. AV-C7 keeps MaxLiveSets x MaxPoints (24) at or below 36.
- **Large slides (sizes 4 and 5) take more points.** One stands every 0.75 of the slide's width, from 45 m to 80 m apart, 14 at most.
  - A cloud is about 45 m wide. We estimated that from a photo (test slot 10, points 66 m apart, 6 s after the release).
  - The longest size 4 slide has 12 points instead of 6, and 9 of them burn at once. The longest size 5 slide has 14, and 10 burn at once.
  - Only one set at a time may have more than 6 points. A second large slide then takes 6, so the total stays at or below 14 + 3 x 6 = 32.
  - Each set can have one more point: the puff at the mouth of an avalanche cannon. That makes 36.
- **Seen from far away.** The effect tree gives every point the size of 1 m. A point is on while the camera is nearer than 1.12 x 540 x
  cot(view angle / 2) x the level of detail. The level of detail is the game's setting, times 0.8 at zoom 300 and 0.88 at zoom 600
  (`BatchDataSystem.GetLevelOfDetail`). With a 60 degree view that is about 460 m at the setting 0.5 and 640 m at 0.7.
  - `SearchSystem.GetBounds` uses `AudioEffectData.m_SourceSize` instead when the effect prefab has one. `AvalancheCloudAsset.SetReach` writes 6 m
    there for a large slide, which makes the distance 5.7 times longer: about 2.6 km at 0.5.
  - The component makes no sound. An effect counts as audio by its `AudioSourceData` buffer (EffectControlSystem.cs:944), and the cloud has none.
  - It is data of the running game. The prefab stays as registered and nothing is saved.
  - The game reads the size once, in the frame that turns the point on. `SkiAvalancheCloudSystem.Reach` therefore sets it before each point,
    and a small slide's point sets it back to 0. When both start in one drawn frame, the larger size counts for both.
- **Clock.** The plan is in simulation frames (60 a second, SimulationSystem.cs:238). The VFX play rate is frameDelta / (60 x dt)
  (VFXSystem.cs:268). So the burst keeps its shape at 8x and freezes when the game is paused.
- **The slide look runs on the same clock (r21).** The cloud's front runs at 30 m/s (stagger 2-10 s). The start zone's point burns 5 s,
  the runout end's point 9-15 s. `SkiHazardSystem.TrySlideLook` reads `AvalancheCloudRules.StaggerS` for the stages of the ribbon's
  slide look (`AvalancheLookRules.Motion`): the start zone first, the bed under the cloud, the pile after the front. A change to the
  stagger moves both. The patrol's controlled release asks for a cloud on its own short path (`SkiHazardSystem.Look.cs`), through the
  same admission.
- **The pace: a slow city shows the story in the normal time.** At 14 simulation frames a second the pile stood 69 s after the release instead of 16.
  - `SimulationSystem.smoothSpeed` is the game seconds per real second, smoothed with a half-life of 1 s (SimulationSystem.cs:203-271). It is 0 when
    paused. It contains the speed the player picked: about 1 at speed 1 and 3 at speed 3. A computer that manages only 14 frames a second gives 0.23.
  - `AvalancheCloudRules.Pace` answers only the case where the city falls behind the normal speed. Speed 3 or 8 on a fast computer gives 1,
    so the story runs 3 or 8 times faster, as before. A slow motion the player picked is divided out. The limits are 0.2 and 1.
  - The pace is fixed at the release. If the player then changes the speed, the rest of the story follows that change.
  - The pace scales the cloud's delays and lives, the look's elapsed time (`SkiHazardSystem.Stage`) and the graph's play rate.
    `SkiAvalancheCloudWindSystem` divides the rate VFXSystem wrote in the same frame. Without that, the puffs end before they grow.
  - All clouds share one graph. A slide that releases while a cloud burns takes that cloud's pace, so the rate never jumps in the middle of a cloud.
    The rate stays after the last cloud ends, because its puffs still fade.
  - Closures, damage, debris and the slowdown on roads and tracks count simulation frames. AV-C15 fails when another file reads the pace.
  - Nothing of it is saved. After a load the slide shows its final state at once, without a cloud.
  - A release while paused (dev bridge only) gets the pace 1.

## The rumble

- The clip is `Sounds/rumble.wav`: 14 s, a loop without a seam. `tools/make-blast-sound.js` computes it from noise. No recording is in it.
- The script has two choices (`RUMBLES`). B is the clip in the mod: it has more between 180 and 900 Hz, for small speakers. A is deeper.
  `--rumble=A` writes the other one.
- The volume, the distances (100-300 m), the mixer group, the rolloff and the 3 s fade out are those of vanilla BuildingCollapseSFX.
- The fade in is 1 s, not vanilla's 3 s. The clip has no rise of its own, because the game starts it at a random place.
- Until r403 the clip was vanilla's too. It has breaking glass in it, and a slide that broke nothing sounded like a building that falls.
  LS403-2 (tests/LiftBatch) fails when a vanilla clip comes back.
- Without the file there is no rumble prefab and no rumble. The line `Hazard [cloud] prefabs:` gives the reason once.
- A larger slide is deeper (`AvalancheCloudRules.RumblePitch`). It also sounds longer, because its middle point lives longer.
  The game reads the pitch when it starts the source, so `TuneRumble` sets it before each rumble.
- The game can free the data of a clip (`AudioSourcePool.UnloadClips`). `TuneRumble` then writes our samples into a new clip.
- **A building that a slide destroys still plays the game's own collapse sound.** Nothing of the mod plays it.
  - `BuildingInitializeSystem` (:326-395) gives every building prefab an effect row with `BuildingConfigurationData.m_CollapseSFX`, at the building.
  - Our Destroy event reaches `DestroySystem`. It adds `Destroyed` with `m_Cleared` under 0 and `Updated` (DestroySystem.cs:187-197).
  - `EffectControlSystem` tests the condition Collapsing: a `Destroyed` owner with `m_Cleared` under 0 (EffectControlData.cs:574-580).
    `AudioManager` then plays the effect until `CollapsedBuildingSystem` (:116-124) ends the fall.
  - The rumble has a prefab and a clip of its own. The vanilla prefab is only read.

## Rejected

- **The clip of BuildingCollapseSFX for the rumble.** See "The rumble".
- **`EditorContainer` owners.**
  - FilterLoadedSystem.cs:180-198 destroys them on NewGame.
  - EditorGizmoSystem's query (EditorContainer, None Owner/Deleted/Hidden, :526-534) reads `CullingInfo` unguarded (:350-353).
- **`AudioManager` one-shot (AddTemp, AudioManager.cs:1063) for the rumble.** The clip is a loop, so a one-shot never
  ends. A rumble on an owner fades out when the owner is deleted (AudioManager.cs:1286-1340).
- **Vanilla effect prefabs directly.** Their conditions (Collapsing, Operational) need a building owner. Their m_MaxCount is shared with
  every chimney and collapse in the city.

## Gates

- ResortBatch AV-C1..AV-C8, AV-C14 and AV-C15 (tests/ResortBatch/HazardCloudTests.cs). TrailBatch AV-PC1 (tests/TrailBatch/SlideStory.cs).
- AV-C8 is a source gate. It checks that the owner archetype has `EffectInstance` and none of Object / Static / EditorContainer /
  CullingInfo / Owner. It also checks that Slide asks for the cloud once, through the try/catch helper.
- LiftBatch LS403-1 and LS403-2 (tests/LiftBatch/LiftSoundTests.cs): the clip of the rumble and where it comes from.
- game-surface lock: the types EnabledEffect, EffectInstance, VFX, VFXData, SFX and TransformPrefab.

## Open (in game)

- Settled in test slot 10: the look. WaterVaporHugeVFX at scale 0.6 is a clear white cloud along the path by day and night at about 400 m.
  The two other graphs were small brown puffs. A scale A/B (bridge `hazard cloud scale=`) is still open.
- Does the cloud jump or linger when a point ends? VFXSystem deletes an instance by a swap with the last one.
- Does a large slide's cloud show from a camera that shows the whole slide? The code says yes from the setting 0.35 up (AV-C14).
- How wide is one point's cloud really? A photo at a known distance settles it.
- What do frame times show during the burst?
