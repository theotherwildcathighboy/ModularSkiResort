# PanoramaSystem.Export: why the picture export runs on its own threads

Header: `Systems/PanoramaSystem.Paint.cs` (the painter that the hub's pictures and the export share) and `Systems/PanoramaSystem.Export.cs`.

## Job workers
A parallel job pass keeps every worker that enters it until its last row is taken (`IJobParallelForExtensions`: the `GetWorkStealingRange`
loop). A poster-size painting chain (about 720 ms of Burst work) would hold the game's job workers. The game's own frame jobs would wait
behind it.

One painter runs at a time. A press of "Save as picture" comes after the hub picture that is being painted. A poster paints the areas first,
then the whole mountain, then the sheet with its bar and tables.

Only Heights and Snapshot are Unity jobs (about 14 ms: the terrain, the search trees, the component lookups). Every other stage runs on the
export's own threads (BelowNormal, a quarter of the cores, at most 4). They run the same Burst jobs through `Run`, in PanoramaPlan's order.
The row passes are split row by row over the threads.

If `Run` is refused off the main thread, the export falls back to the Unity-jobs chain. It logs one line, and the [cost] line says
"mode jobs".

## Memory
- The export's threads free the painting's buffers, not the main thread (a host bench frees 720 MB of touched pages in 15-16 ms).
- Every buffer of one picture lives in one `XWork`, freed by whoever holds it. A poster's sheet holds the works of its pictures. The [cost] line counts what is left ("native buffers left 0").
- The PNG writer reads the native buffers through one reusable 2 MB chunk (`PosterPng.Zlib` / `Png`). So no scanlines are copied to the
  managed heap and no MemoryStream grows. The font files are read once per process.
- `NativeList.Resize` rounds a capacity up to a power of two (8.8 M pixels took 16.8 M elements a buffer). So `PanoList` sizes each buffer
  exactly.
- The export threads give each buffer back after its last reader (`PanoramaPlan.ReleaseAfter`). The canvas (W x H x 4 bytes, 42 MB at
  poster size) is made before paper, after the large buffers went back.
- Peak: 419 MB with labels, 491 MB without (Mt Corwen, PT-15). The floor is the shade stage (nine full-size buffers, 44 bytes a pixel).
  The [cost] line measures it in game ("peak native": every list's capacity and every array, after each stage).

## Burst on the export threads
The first managed (non-Burst) Run of a job type is slow (lettering 618 ms against 25-28 ms Burst). Every job type the threads Run flags a
managed run (`XMarkManaged`). "Burst yes" on the [cost] line means all of them ran Burst.

The warm Run (`StartWarmRuns`, at the first load) Runs each type once with nothing to do, off the main thread, until all run Burst. Why a
first Run runs managed is unverified. `CompileSynchronously` has no reader in the game's Unity.Burst.dll (`BurstCompilerOptions.TryGetOptions`
has no caller there), so it is not used.

## Process memory line
The [cost] line gives the Unity reserve and the Mono heap from the trigger to the end. A later export can grow the Unity reserve by more
than `ExportReserveGrowthMb`. It logs a warning only when the export before it grew it too (`PosterRules.ReserveStreak`). One re-reserve
after a scheme, unit or season change is not a leak.

The guard measures a rise above the highest reserve any earlier export ended with (`PosterRules.ReserveRiseMb`). Unity trims and
re-reserves a block, but a leak climbs every export.
