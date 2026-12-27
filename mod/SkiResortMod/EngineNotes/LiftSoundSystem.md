# LiftSoundSystem: the sound of the lifts

Files:
- `LiftSoundRules.cs`: the table of kinds, the voices, the tower passes, the sample work. Pure. tests/LiftBatch links it (`LiftSoundTests`).
- `LiftSoundAsset.cs`: the effect prefabs and the clips.
- `LiftSoundSystem.cs`: the system and its Burst job. `LiftSoundSystem.Debug.cs`: the machine check of a dev build.
- `ChairPinSystem.Sound.cs`, `TramShuttleSystem.Sound.cs`: the data from the lifts.
- `LiftSoundSystem.Blast.cs`, `BlastSoundRules.cs`: the bang of an avalanche blast.

Engine citations are the 1.7.0f1 decompile.

## How the game plays a world sound
- A sound is an `EffectPrefab` with an `SFX` component: clip, volume, pitch, distances, mixer group (`Game.Prefabs.Effects/SFX.cs`).
- `AudioManager` owns the Unity sources. It keeps a list of the `SFX` objects (`Game.Audio/AudioManager.cs`, `RegisterSFX`).
- Jobs write to its queue (`SourceUpdateData`): `Add`, `Remove`, and `AddTemp` for a one shot at a place.
- `Add(entity, transform)` needs an entity with a `PrefabRef` to the effect prefab and an `EffectInstance`.
  `SyncAudioSources` reads the place and the intensity of the `EffectInstance` each frame.
- `WeatherAudioSystem` and `AudioGroupingSystem` play this way. Our voices are the same.
- A second `Add` for a running source only says "still on". `Remove` starts the fade.
- A one shot beyond the reach of its `SFX` is not started.

## Dangers
- An `SFX` without a clip throws inside `AudioManager`. `Row.Ready` keeps such a kind silent.
- Another mod can destroy a clip. `DropLostClips` tests each clip before the job and makes the kind silent until the next load.
- `AudioManager` picks a random row of the prefab's `AudioSourceData` buffer. The buffer is empty until `SFX.LateInitialize` runs.
  `LiftSoundAsset.StateOf` tests for one row.
- The game fades with `Time.deltaTime`. Unity caps it in a long frame. The rest time of a voice uses the same clock, not the real time.
- The game frees the data of clips over a memory limit (`AudioSourcePool.UnloadClips`). Our own clips have no file behind them.
  `Refill` writes them again.
- A loop must never go through `AddTemp`. It would never end.

## Mixer group
- `MixerGroup.World` fades out when the simulation is paused or a menu opens (`UpdateGameAudioSetting`).
- `MixerGroup.ServiceBuildings` plays on during a pause. A lift that stands still must not hum, so we use World.
- The volume sliders of the game hold for us. The mod has no slider of its own.

## The job
1. `LiftSoundRules.Assign` gives the voices to the nearest sources that run.
   Two loops at one station share one voice. It plays while one of them runs.
2. The job writes the `EffectInstance` of each voice and sends `Add` or `Remove`.
3. `LiftSoundRules.CollectPasses` tests each tower near the camera. A pass is a carrier's place that crosses the tower in this frame.
4. Each pass sends one `AddTemp`.

`AudioManager` waits for the job at Cleanup, later in the same frame. Without a lift in reach, no job is scheduled.

## Places
- Drive and station wheels: the bullwheel of the station (`WheelLocal`).
- Tower: the change of the rope's owner from one net entity to the next (`LiftSoundRules.TowersOf`). Each side of a tower is one place.
- Aerial tram: the drive at the base dock and the two cabins, while they travel.
- The travel of a loop is added up from the rope speed, like the bullwheels. A held loop adds nothing. A new loop cache gives the places again.

## Blast
- A controlled release bangs once: by the patrol at the top of the start zone, by a cannon at the mouth of its pipe. A natural slide does not.
- `SkiHazardSystem.Bang` reports the place. The bang sounds even when the cloud has no room.
- It is one more one shot of the table. It uses the same clips folder, the same refill and the same mixer group.
- It has no vanilla stand-in. Without its files it is silent.
- The bang comes later by the distance to the camera, 340 m in a second. The game does the same with its thunder (`PlayLightningSFX`).
- Two bangs have at least 1.1 s between them, and at most 3 wait. The others are left out, so 30 trails in one minute are a series.
- The clock of the bangs counts real seconds, because a clip plays in real seconds. It stands while the city is paused.
- The blast is heard up to 800 m. `MaxReachM` leaves it out, so the search for near lifts stays as small as before.
- `tools/make-blast-sound.js` computes the clips. It also prints the level and the spectrum of every clip in the folder.
- The rumble of the slide is not one of these sounds. It belongs to the cloud (`SkiAvalancheCloudSystem.md`, The rumble).

## Clips
- The game has no lift sound. The first version uses vanilla motors and wheels as stand-ins.
- A file `Sounds/<id>.wav` in the mod folder replaces the stand-in of its kind. The ids are in `LiftSoundRules.Table`.
- A pass kind takes up to four files (`<id>.wav`, `<id>-2.wav`, ...). One of them plays at random.
- Loops are made endless with a half second blend. All recordings get one loudness, so the volumes of the table still hold.
- Each file needs a line in `Sounds/ATTRIBUTION.txt` (test LS387-11).

## Not saved
- The serializer skips entities with an `EffectInstance` (`Game.Serialization/SerializerSystem.cs:203-211`).
- `ClearSystem` destroys them at a load. The system makes 13 voices again.
- No saved entity names our effect prefabs. A city without the mod has no trace of the sounds.

## Log lines
- `Lifts [sound] ARMED: ...`: once per load. It names the clips, each kind that stays silent, and why the pass sound is missing.
  A kind plays from the frame it is ready. It does not wait for this line.
- `Lifts [sound]: the clip of ... is gone`: another mod destroyed the clip.
- `!!! Lifts [sound]: ...`: a throw. The lifts are silent until the next load.

## Overview

```
  Where     LiftSoundRules.Table is the one table: volume, pitch, reach and voices of each kind. The nearest sources get the voices,
            so 20 lifts in view sound like the few that are near. Nothing is heard from farther than about 100 m.
  Loops     a fixed pool of voice entities, each { PrefabRef -> our effect prefab, EffectInstance }: the way WeatherAudioSystem and
            AudioGroupingSystem play their sounds (Game.Audio, 1.7.0f1). A Burst job writes the place and tells AudioManager's queue
            Play or Stop. AudioManager owns the Unity sources and the fades.
  Passes    the same job asks each tower near the camera whether a carrier's place crossed it in this frame, and queues a one shot.
  Volume    the World group of the game's mixer: the game's own sliders and its fade on pause hold for us.
Never saved: the serializer skips every entity with an EffectInstance (Game.Serialization/SerializerSystem.cs:203-211) and a load
destroys them (ClearSystem). Without the mod nothing of ours is in the save.
Structural changes: the voices, once per load. Per frame none.
```

## Clip order

```
The clip of a kind, in this order:
  1. a recording: Sounds/<id>.wav in the mod folder (for a pass sound also <id>-2.wav to <id>-4.wav, one of them plays at random). It is
     read at the load, made endless when the kind loops, and brought to one loudness, so the table's volume holds for every recording.
  2. the stand-in: the clip of the vanilla effect prefab the table names, by reference. The game ships no lift sound. The pass sound is a
     0.7 s piece cut from the loop of the train wheels.
The game reads the clip, the volume and the pitch of an SFX object each time it starts a source (AudioManager.cs, SetAudioSourceData,
1.7.0f1), so a new clip or volume in this object holds from the next start on.
An SFX without a clip throws inside AudioManager: Row.Ready keeps such a kind silent.
```
