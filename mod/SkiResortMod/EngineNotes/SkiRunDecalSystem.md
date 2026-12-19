# SkiRunDecalSystem: how the live decal material of our ski-run surfaces is upgraded at runtime

The system upgrades the live material behind our ski-run decal surfaces at runtime. It needs no Editor re-import, no custom shader and no change to a shared
asset. `AreaBatchSystem` clones the shared `AreaDecalShader` material once per surface prefab. It names the clone
"Area batch (<prefab name>)" (AreaBatchSystem.cs 2094-2097). `RenderedArea` does not expose everything: the shader's snow slots, the
`_MATERIAL_AFFECTS_*` keywords and the `_Affect*` toggles. Only a mutation of that clone reaches them. Mutating our clone cannot leak to other surfaces,
because we never touch the shared `m_RenderedAreaMaterial` or any other prefab's clone.

## Each load (Game and Editor)

1. Probe: on first sight of each live clone, dump the shader name and every property with its pre-mutation value.
2. Apply, safe defaults only:
   - our decal texture pair -> `_BaseColorMap` / `_NormalMap` (live material only, the prefab's fields are
     `AssetReference<TextureAsset>`)
   - the groomed-corduroy pair -> `_Snow_BaseColorMap` / `_Snow_Normal` (fed by the global `_SnowMap`, SnowSystem.cs 277/369. For groomed
     only, see `Tuning.ApplySnowSlots`)
   - the scalars known to be safe: `_NormalOpacity` 1, `_NormalAlphaSource` 1, `_Smoothness` 0.4. Each scalar is mirrored onto the `RenderedArea`
     field of the same name so later batches agree.
3. Re-assert: a texture-quality change re-Loads the prefab's assets into the live clone (`AreaBatchSystem.UpdateTextures`, 1964), and batch
   rebuilds Destroy our mutated clone. So a periodic sentinel verifies our values and re-applies them (loudly) when the game overwrote them.

We leave `_Snow` float, `_MATERIAL_AFFECTS_ALBEDO` and `_Wetness` / `_Porosity` alone. The vanilla material already whitens in winter,
and we only change what the white is.

## Seasonal dress

The active pair follows snow presence on the runs. The source is `SkiSnowInjectionSystem.TryGetDressDepth`: the managed mean or, with no managed
measurement this load, the natural runs' measured mean. The fallback is the 24-hour mean temperature, not the instantaneous ambient. The instantaneous
ambient flipped the dress daily and read 0 C before a session's first tick.

- Winter wears the per-run wear/corduroy set at per-type alpha. Snowmaking is near-clear, because its winter body is injected snow. Groomed keeps a visible corduroy lane.
- Summer wears the shared faded green.
- Prefab texture references are re-pointed per season too, so the game's own batch re-derivations stay in season.

## The m_Version gotcha

`AreaBatchSystem` mutates `RenderedArea.m_Version` to OverrideMaterial in place the first time a batch builds with `m_Material == null`.
We never assign `m_Material`, so this cannot arise here. This note records it so a future escalation trips over the note before the bug.

## Scheduling and logging

The system runs in PreCulling, anchored after `AreaBatchSystem` (clones build lazily on prefab Created). It runs every frame in Game and Editor, paused included,
so the retry countdown and the re-assert sentinel tick. Logging and the defensive contract are the ChairPinSystem pattern. The system logs a property
write only when it changes the slot (texture: not the object already bound, by `UnityEngine.Object`'s `!=`; float: a
different value). Every write still happens, and the system records it for the sentinel. The system finds clones by name and retries until it finds them.

## Reassert back-off (r238)

The reassert check scans every loaded material: FindObjectsOfTypeAll, plus one name string for each material.
This scan runs while a batch material stays destroyed. Each miss doubles the gap between two scans, up to 64 checks.
That is 16,384 frames: about 4.6 min at 60 fps and 13.7 min at 20 fps.
Only the scan backs off. The check itself still runs every 256 frames, so a drift is re-applied as before.
These events reset the back-off: a find, a batch destroyed since the last scan, a run painted or deleted (BindGeneration), and a load.
So a newly painted run gets its values back within 256 frames.
Before, a destroyed batch that the game never rebuilt made the check scan every 256 frames, also while paused.

## Shared textures (r239)

The four groomed targets (groomed, snowmaking, night, cat track) load the same two PNGs with the same winter alpha scale.
Before, each target loaded its own copy: 8 textures, 42.7 MiB of VRAM (perf-vram/VRAM.md).
Now `SharedPng` keeps one instance per file, color space and winter alpha scale. Targets with a different scale get their own instance.
Each shared instance has one unique name, so it has one user-db asset. The drift sentinel sees the same instance on both sides.
Expected: 2 textures instead of 8 (about -32 MiB VRAM and -32 MB RAM). Check the night, snowmaking and cat track looks in game.

CPU copies: `TextureAsset.SetData` needs a readable texture and copies its pixels (Colossal.IO.AssetDatabase TextureAsset.cs:137, 1.6.2f1
decompile, not checked on 1.7). So the registration runs first. Then `DropCpuCopy` frees the Unity CPU copy of every registered texture.
The asset keeps its own pixel copy (m_RawData), so the RAM saving is about half of the readable size.
The snow pair is never registered: it loads non-readable at once. ScaleColors is the only pixel reader, and it runs before the registration.
The texture formats stay RGBA32 (a compressed format changes the look).
