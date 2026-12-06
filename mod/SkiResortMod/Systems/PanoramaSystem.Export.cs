// PanoramaSystem.Export (1.1 T346 "Save as picture", docs research 1.1 T346-REPORT): the trail map's painting saved as a PNG in the
// game's Screenshots folder, at the window's size (Screen) or 4096 x 2560 (Poster: the painting over a printed band of stats, map key
// and lift table), with the names lettered in the game's own font files (PosterText) or without them (the clean painting).
// r9 (export hitch, docs research 1.1 R9-EXPORT-HITCH-REPORT): test slot 3 measured a 300-360 ms frame on every export, a 18-35 ms main
// thread step (Paint) and +40 MB of process memory per export. Causes and fixes:
//   1. The painting's job chain (about 720 ms of Burst work at poster size) ran on the game's job workers. A parallel pass keeps every
//      worker that enters it until its last row is taken (IJobParallelForExtensions: the GetWorkStealingRange loop), so the game's own
//      frame jobs waited behind ours. Now only Heights and Snapshot (14 ms: the terrain, the search trees, the component lookups) are
//      Unity jobs. Every other stage runs on the export's own threads (BelowNormal, a quarter of the cores, at most 4): the same Burst
//      jobs through Run, in PanoramaPlan's order, the row passes split row by row over the threads. If Run is refused off the main
//      thread, the export falls back to the 1.1 chain on Unity jobs (one log line; the [cost] line says "mode jobs").
//   2. The Paint step freed the painting's buffers on the main thread (823 MB allocated, about 420-490 MB of it touched; a host bench
//      frees 720 MB of touched pages in 15-16 ms, so the free explains part of the step, not all of it). The export's threads free
//      every buffer now.
//   3. The canvas (W x H x 4 bytes: 42 MB at poster size) was never freed after a saved picture. Every buffer now lives in one XWork,
//      freed by whoever holds it, and the [cost] line counts what is left ("native buffers left 0").
//   4. The PNG writer copied 31 MB of scanlines to the managed heap and grew two MemoryStreams (about 70 MB of garbage per export). It
//      reads the native buffers through one reusable 2 MB chunk now (PosterPng.Zlib / Png); the font files are read once per process.
//   5. Peak memory: a poster allocated 823 MB. NativeList.Resize rounds a capacity up to a power of two (8.8 M pixels took 16.8 M
//      elements a buffer), the canvas lived from the start and every buffer to the end. Now PanoList sizes each buffer exactly, the
//      export threads give each buffer back after its last reader (PanoramaPlan.ReleaseAfter) and the canvas is made before paper:
//      419 MB with labels, 491 MB without (Mt Corwen, PT-15). The floor is the shade stage (nine full-size buffers, 44 bytes a pixel).
//      The [cost] line measures it in game ("peak native": every list's capacity and every array, after each stage).
// r10 (export burst, docs research 1.1 R10-EXPORT-BURST-REPORT; test slot 4 I):
//   6. The first export of a game ran its probe, row passes and lettering as managed code (letters 618 ms, later 25-28), every later one
//      Burst. The probe alone was reported. Now every job type the threads Run flags a managed run (XMarkManaged), and "Burst yes" on the
//      [cost] line means all of them. The warm Run (StartWarmRuns, at the first load) Runs each type once with nothing to do, off the
//      main thread, until all run Burst. Why a first Run runs managed is unverified. CompileSynchronously has no reader in the game's
//      Unity.Burst.dll (BurstCompilerOptions.TryGetOptions has no caller there), so it was not used.
//   7. The [cost] line gives the process side: the Unity reserve and the Mono heap from the trigger to the end. A later export that grows
//      the Unity reserve by more than ExportReserveGrowthMb logs a warning (slot 4: +16 MB at the first export only); T353c: only when the
//      export before it grew it too (one re-reserve after a scheme, unit or season change is not a leak, R12-SETTINGS-EXPORT-DIAG item 2).
// Steps, one per frame, each under ~2 ms on the main thread:
//   request (the hub's trigger frame): the area's trails and lifts copied, the font files read on a worker thread (once per process).
//   prefabs (only when no panorama was painted in this load), alloc (an own PanoramaWork set; the canvas comes before paper), front
//   (ScheduleFront: the input lists, Heights, Snapshot), snapshot (wait, then the paint thread starts), paint (wait), letter (the
//   strings, commands and marks: PosterRules, managed, small; then the back thread: LetterJob, the PNG scanlines, deflate, the file),
//   write (wait, then the [cost] line).
// Failure (no fonts, no folder, a job exception, an empty scene) frees everything, logs ONE line and shows the reason in the panel; the
// panorama itself is untouched. A load or the system's end during an export: the thread stops at its next row chunk and frees its own
// buffers (the main thread never waits for it, except at the game's end). Never saved: nothing here touches save data.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Game.Simulation;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using LWork = SkiResortMod.Systems.PanoramaWork<SkiResortMod.Systems.PanoLF, SkiResortMod.Systems.PanoLC, SkiResortMod.Systems.PanoLI<SkiResortMod.Systems.PanoTree>,
    SkiResortMod.Systems.PanoLI<SkiResortMod.Systems.PanoItem>, SkiResortMod.Systems.PanoLI<SkiResortMod.Systems.PanoContent>,
    SkiResortMod.Systems.PanoLI<SkiResortMod.Systems.PanoTrail>, SkiResortMod.Systems.PanoLI<SkiResortMod.Systems.PanoLift>,
    SkiResortMod.Systems.PanoLI<SkiResortMod.Systems.PanoBuilding>, SkiResortMod.Systems.PanoLI<SkiResortMod.Systems.PanoStation>,
    SkiResortMod.Systems.PanoLI<Unity.Mathematics.float2>>;
using AWork = SkiResortMod.Systems.PanoramaWork<SkiResortMod.Systems.PanoAF, SkiResortMod.Systems.PanoAC, SkiResortMod.Systems.PanoAI<SkiResortMod.Systems.PanoTree>,
    SkiResortMod.Systems.PanoAI<SkiResortMod.Systems.PanoItem>, SkiResortMod.Systems.PanoAI<SkiResortMod.Systems.PanoContent>,
    SkiResortMod.Systems.PanoAI<SkiResortMod.Systems.PanoTrail>, SkiResortMod.Systems.PanoAI<SkiResortMod.Systems.PanoLift>,
    SkiResortMod.Systems.PanoAI<SkiResortMod.Systems.PanoBuilding>, SkiResortMod.Systems.PanoAI<SkiResortMod.Systems.PanoStation>,
    SkiResortMod.Systems.PanoAI<Unity.Mathematics.float2>>;
using LetterWork = SkiResortMod.Systems.PosterWork<SkiResortMod.Systems.PanoAI<byte>, SkiResortMod.Systems.PanoLI<int>, SkiResortMod.Systems.PanoLF,
    SkiResortMod.Systems.PanoAI<uint>>;

namespace SkiResortMod.Systems
{
    public sealed partial class PanoramaSystem
    {
        // ---- what the hub asks for ----------------------------------------------------------------------------------------------------

        /// <summary>One export: the size choice, the lettering, the band's facts and every text in the player's language (the hub builds
        /// it on its trigger frame; the system only reads it).</summary>
        internal sealed class ExportOrder
        {
            public int Choice = PosterRules.SizePoster;
            public bool Labels = true;
            public int ScreenW, ScreenH;
            /// <summary>The area's name (title plate, band, file name) and the fallback when it has none.</summary>
            public string Area = "", FallbackArea = "Ski area";
            public string Title = "Trail map", North = "N";
            /// <summary>"{NAME} trail map {DATE}" (LocaleEN TRAIL_MAP_EXPORT_FILE).</summary>
            public string FileTemplate = "";
            /// <summary>The band (Poster with names). Its summit, base and vertical cells are filled from the painting's own elevations.</summary>
            public PosterRules.Facts Facts;
            /// <summary>The painting's summit and base texts ("Summit 2,345 m"), and the three height cells of the band, from meters.</summary>
            public Func<float, string> SummitText, BaseText, HeightText;
            /// <summary>Per trail, in the AddTrail order: the mark (PosterRules.MarkShape) and its color.</summary>
            public readonly List<float4> Marks = new List<float4>();
            /// <summary>T352f steps 4 and 5: per trail, in the AddTrail order: its number on the picture (0 = none: Options "Trail numbers" off, no
            /// saved number, or a fallback name that already holds it). A numbered trail reads "12 Name" and falls back to a plate.</summary>
            public readonly List<int> Numbers = new List<int>();
            /// <summary>T352f step 3: the inset's heading by side (PosterRules.SideIndex: north, northeast, ... northwest; LocaleEN TRAIL_MAP_SIDE).</summary>
            public string[] SideNames = { "North side", "Northeast side", "East side", "Southeast side", "South side", "Southwest side", "West side", "Northwest side" };
            /// <summary>The game's UI font folder and the Screenshots folder (main thread: Application.dataPath / persistentDataPath).</summary>
            public string FontFolder = "", OutFolder = "";
        }

        internal const int ExportIdle = 0, ExportBusy = 1, ExportSaved = 2, ExportFailed = 3;
        /// <summary>The failure kinds the panel words: the folder could not be written, the picture could not be made.</summary>
        internal const int ExportFailFolder = 1, ExportFailOther = 2;

        /// <summary>bindings.ts TRAIL_MAP_EXPORT (idle, saving, saved, failed): the last export of this load.</summary>
        internal int ExportStatus { get; private set; }
        /// <summary>The saved file's name ("" until one is saved).</summary>
        internal string ExportFile { get; private set; } = "";
        internal int ExportFail { get; private set; }
        /// <summary>Bumps when the export's status changed: the hub pushes the binding again.</summary>
        internal int ExportRevision { get; private set; }

        /// <summary>The deflate input chunk (bytes): the 1.1 T346 writer's part size, so DeflateStream gets the same writes (the same file).
        /// One chunk is reused by every export (s_Chunk).</summary>
        internal const int ExportPartBytes = 2 << 20;
        /// <summary>Rows (or columns) one export thread paints per Run call: the cancel check between calls.</summary>
        internal const int ExportRowChunk = 16;
        /// <summary>The export's threads: a quarter of the logical cores, 1..4 (the game keeps the rest).</summary>
        internal static int ExportThreads => math.clamp(Environment.ProcessorCount / 4, 1, 4);

        private enum XStep : byte { Idle, Prefabs, Alloc, Front, Snapshot, Paint, Letter, Filter, Write, Inset }

        private static readonly string[] s_XSteps = { "idle", "prefabs", "alloc", "front", "snapshot", "paint", "letter", "filter", "write", "inset" };

        // the export threads' stages after PanoramaPlan's 15 (the frame attribution and the [cost] line)
        private const int XFreePainting = 15, XLetters = 16, XScanlines = 17, XFreeCanvas = 18, XDeflate = 19, XFile = 20, XFree = 21, XProbe = 22;
        private const int XStageCount = 23;
        private static readonly string[] s_XStageNames =
        {
            "prepare", "raster", "suppress", "frame", "march", "light", "skyline", "shade", "ridges", "swath", "forest", "strokes", "foreground",
            "lines", "paper", "free painting", "letters", "scanlines", "free canvas", "deflate", "file", "free", "probe",
        };

        /// <summary>XRowsJob's pass past PanoramaPlan's: the PNG scanline filters (PosterPng.FilterRow).</summary>
        private const int XPassFilter = 9;

        /// <summary>r10: the job types the export threads Run, as slots of the managed-run flags (XWork.Managed, the warm Run). Bit k of a
        /// mask is slot k.</summary>
        private const int XJobProbe = 0, XJobPrepare = 1, XJobStep = 2, XJobRows = 3, XJobLetter = 4, XJobCount = 5;
        private static readonly string[] s_XJobNames = { "probe", "prepare", "step", "rows", "letters" };

        private sealed class FontBlob
        {
            public byte[] Data;
            public int[] Bases;
            public int Found;
            /// <summary>T352d: the bundled hand face (Bases[FontFiles.Length]) opened as a TrueType face this reader draws.</summary>
            public bool Hand;
            /// <summary>r12 (test slot 7 idea): the hand face's line for the first export's Info: "yes (file, size)" or "no (why)".</summary>
            public string HandNote = "";
        }

        /// <summary>T352d: a managed byte array as a PosterText buffer (the hand face's check on the reading thread).</summary>
        private struct BytesView : PanoramaPasses.IItems<byte>
        {
            public byte[] A;
            public byte Get(int i) => A[i];
            public void Set(int i, byte v) => A[i] = v;
            public int Count => A.Length;
            public void Add(byte v) { }
            public void Clear() { }
            public void Resize(int n) { }
            public void Release() { }
        }

        /// <summary>T352d: the bundled hand face's path (PosterRules.HandFontFile in the mod's HandFontFolder), "" for option C.</summary>
        private static string HandFontPath() =>
            string.IsNullOrEmpty(PosterRules.HandFontFile) || Mod.ModRootPath == null ? "" : Path.Combine(Mod.ModRootPath, PosterRules.HandFontFolder, PosterRules.HandFontFile);

        /// <summary>One export's native buffers and the thread work on them. One side holds it at a time (Owner): the main thread (with
        /// the Unity jobs it waits for) or an export thread. A main-thread drop while a thread holds it (Owner 2) leaves the freeing to
        /// that thread.</summary>
        private sealed class XWork
        {
            public LWork L;
            public bool LAllocated;
            public NativeArray<PanoramaState> State;
            public NativeArray<long> Stamps;
            public NativeArray<uint> Canvas;
            public NativeArray<byte> Raw, Font, Z;
            public NativeArray<int> Probe;
            /// <summary>r10: one flag per job type (XJob*): 1 when a Run of that type ran as managed code in this export.</summary>
            public NativeArray<int> Managed;
            /// <summary>r10: the flags read out by the threads before they hand the work back (bit k = XJob k ran managed).</summary>
            public int ManagedMask;
            public LetterWork Letter;
            public bool LetterAllocated;
            public uint Paper;
            public int Fonts;
            public int W, H, PaintH;
            /// <summary>0 the main thread, 1 an export thread, 2 dropped by the main thread while a thread held it.</summary>
            public int Owner;
            public volatile bool Cancel;
            /// <summary>The thread's stage (s_XStageNames), -1 none; the main thread reads it for the frame attribution.</summary>
            public volatile int Stage = -1;
            /// <summary>Set last by a thread (the game's end waits for it).</summary>
            public volatile bool Finished = true;
            public Exception Error;
            /// <summary>The thread stage that threw (-1 none).</summary>
            public int FailStage = -1;
            public bool Refused, FontsFailed, Empty;
            public int Burst = -1, Threads;
            public readonly double[] StageMs = new double[XStageCount];
            public double FreeMaxMs;
            /// <summary>r9 peak memory: the most native bytes this export held at a measuring point (after each paint stage, before its
            /// releases; the lettering; deflate), and where. ReleaseMs: the paint's early releases (PanoramaPlan.ReleaseAfter).</summary>
            public long PeakBytes;
            public string PeakAt = "";
            public double ReleaseMs;
            public float[] Lines, Spots;
            /// <summary>T353c: the places' overlay records (Pictos.OvStride): T353b's OvPlaces of the painting, copied like Spots (contract
            /// section 7; empty without places).</summary>
            public float[] Places = new float[0];
            /// <summary>T352d: the named roads' names by name index (RoadNamesOf, read on the main thread right after the snapshot).</summary>
            public string[] RoadNames = new string[0];
            /// <summary>T352e: the skyline bins (PosterRules.HorizonBins), read from the Skyline pass's row before the buffer goes back; the
            /// title cartouche looks for free sky with them.</summary>
            public float[] Horizon, Resort;
            /// <summary>T352f step 1: the painted view's azimuth (the scan's pick, or the cached one): the compass reads it.</summary>
            public float AzDeg;
            /// <summary>T352f step 2: the painting's hidden set (PanoramaState.Back, HiddenShare, LowTrails), copied with the overlay.</summary>
            public int Back, LowTrails;
            public float HiddenShare;
            /// <summary>T352f step 3: the painting's OvHidden (the back set), the back side's own painting (a child work with its own Owner: its
            /// paint thread holds it alone; the parent's back thread letters it, copies it into the canvas and frees it), its box on the poster,
            /// each inset trail's index in the main input, and what happened (the [cost] line).</summary>
            public float[] Hidden;
            public XWork Inset;
            public PosterRules.InsetLayout InsetLay;
            public readonly List<int> InsetMap = new List<int>();
            public string InsetNote = "none (no back side)";
            public int InsetPlaced, InsetDropped, InsetDiscs;
            public int Placed, Dropped, Missing;
            /// <summary>r12: the badge rows placed (building rows + P badges), dropped, the base row's fallback (1 = it moved), the glyphs the
            /// key named and the glyphs the rows drew (bit = Pictos id).</summary>
            public int BadgeRows, BadgeLots, BadgeDropped, BadgeFallback, KeyMask, DrawnMask;
            /// <summary>T352f step 5: the number plates placed, of them the last-resort ones, the legend's rows, numbered trails lost (0).</summary>
            public int Discs, Forced, LegendRows, Lost;
            public long ZBytes, Bytes;
            public string Folder, Template, Area, Fallback, Path;
            public DateTime Day;

            /// <summary>Native buffers still held (the [cost] line's leak check).</summary>
            public int Held => (LAllocated ? 1 : 0) + (LetterAllocated ? 1 : 0) + (State.IsCreated ? 1 : 0) + (Stamps.IsCreated ? 1 : 0) +
                               (Canvas.IsCreated ? 1 : 0) + (Raw.IsCreated ? 1 : 0) + (Font.IsCreated ? 1 : 0) + (Z.IsCreated ? 1 : 0) + (Probe.IsCreated ? 1 : 0) +
                               (Managed.IsCreated ? 1 : 0);

            /// <summary>r10: the managed-run flags and the probe into ManagedMask (the side that holds the work, before it hands it back).</summary>
            public void ReadManaged()
            {
                if (Managed.IsCreated)
                    for (int k = 0; k < XJobCount; k++)
                        if (Managed[k] != 0)
                            ManagedMask |= 1 << k;
                if (Burst == 1)
                    ManagedMask |= 1 << XJobProbe;
            }

            /// <summary>The native bytes held now: every list's capacity and every array (State, Stamps, Probe: a few bytes, left out).</summary>
            public long NowBytes()
            {
                long b = LAllocated ? Bytes(ref L) : 0;
                if (LetterAllocated)
                {
                    var v = new BytesVisitor();
                    v.On(Letter.Text.L); v.On(Letter.Str.L); v.On(Letter.Out.L);
                    v.On(Letter.Cmd.L); v.On(Letter.Marks.L); v.On(Letter.Reserved.L); v.On(Letter.Lines.L); v.On(Letter.Spots.L);
                    v.On(Letter.Segs.L); v.On(Letter.Pts.L); v.On(Letter.Cov.L); v.On(Letter.Hal.L); v.On(Letter.Discs.L); v.On(Letter.LiftSegs.L);
                    v.On(Letter.Placed.L); v.On(Letter.Order.L); v.On(Letter.Wins.L);
                    v.On(Letter.Places.L); v.On(Letter.Glyphs.L); v.On(Letter.Rows.L); v.On(Letter.RowScratch.L);
                    b += v.Bytes;
                }
                b += (Canvas.IsCreated ? (long)Canvas.Length * 4 : 0) + (Raw.IsCreated ? Raw.Length : 0) + (Font.IsCreated ? Font.Length : 0) +
                     (Z.IsCreated ? Z.Length : 0);
                XWork inset = Inset;
                if (inset != null && Volatile.Read(ref inset.Owner) == 0)
                    b += inset.NowBytes();   // T352f: the inset's buffers count with the pair (never read while its paint thread holds it)
                return b;
            }

            /// <summary>Measures the bytes held now (on the side that holds the work) and keeps the peak.</summary>
            public void Note(string at)
            {
                long b = NowBytes();
                if (b > PeakBytes)
                {
                    PeakBytes = b;
                    PeakAt = at;
                }
            }

            public void FreePainting()
            {
                if (LAllocated)
                {
                    FreeWork(ref L);
                    L = default;
                    LAllocated = false;
                }
                if (State.IsCreated) State.Dispose();
                if (Stamps.IsCreated) Stamps.Dispose();
                if (Probe.IsCreated) Probe.Dispose();
            }

            public void FreeLettering()
            {
                if (LetterAllocated)
                {
                    Free(Letter.Text); Free(Letter.Str); Free(Letter.Out);
                    Free(Letter.Cmd); Free(Letter.Marks); Free(Letter.Reserved); Free(Letter.Lines); Free(Letter.Spots);
                    Free(Letter.Segs); Free(Letter.Pts); Free(Letter.Cov); Free(Letter.Hal); Free(Letter.Discs); Free(Letter.LiftSegs);
                    Free(Letter.Placed); Free(Letter.Order); Free(Letter.Wins);
                    Free(Letter.Places); Free(Letter.Glyphs); Free(Letter.Rows); Free(Letter.RowScratch);
                    Letter = default;
                    LetterAllocated = false;
                }
                if (Font.IsCreated) Font.Dispose();
            }

            /// <summary>Every buffer (whoever holds the work; no job and no thread may use it).</summary>
            public void FreeAll()
            {
                FreePainting();
                FreeLettering();
                if (Canvas.IsCreated) Canvas.Dispose();
                if (Raw.IsCreated) Raw.Dispose();
                if (Z.IsCreated) Z.Dispose();
                if (Managed.IsCreated) Managed.Dispose();   // r10: the last Run (letters, scanlines) is done when FreeAll runs
                FreeInset();
            }

            /// <summary>T352f: the inset's buffers, unless its paint thread still holds them (CancelExport handed that thread the freeing: Owner 2).</summary>
            public void FreeInset()
            {
                XWork inset = Inset;
                Inset = null;
                if (inset != null && Volatile.Read(ref inset.Owner) == 0)
                    inset.FreeAll();
            }
        }

        private XStep m_XStep;
        private XWork m_XW;
        private ExportOrder m_XOrder;
        private readonly Input m_XInput = new Input();
        /// <summary>T352f step 3: the back set's input (SubsetOf) and the inset step's phase (0 schedule its front, 1 start its paint thread,
        /// 2 wait for that thread).</summary>
        private readonly Input m_XInsetInput = new Input();
        private int m_XInsetPhase;
        private PosterRules.Size m_XSize;
        private Task<FontBlob> m_XFonts;
        private JobHandle m_XHandle;
        private bool m_XInFlight;
        /// <summary>This export's paint runs on the export threads (false: the 1.1 chain on Unity jobs).</summary>
        private bool m_XThreads;
        /// <summary>Run off the main thread: 0 not tried in this process, 1 works, -1 refused (every later export uses Unity jobs).</summary>
        private static int s_XThreadMode;
        private static byte[] s_Chunk;
        private static FontBlob s_FontCache;
        private static string s_FontCacheFolder;
        // the [cost] line
        private long m_XStart, m_XLastTick;
        private int m_XStartFrame;
        private readonly double[] m_XStepMs = new double[10];
        private readonly int[] m_XStepFrames = new int[10];
        private readonly double[] m_XWorstMs = new double[3];
        private readonly string[] m_XWorstAt = new string[3];
        private int m_XGc0;
        private long m_XManaged0;
        private double m_XHeightsMs, m_XSnapshotMs, m_XJobsPaintMs, m_XJobsLetterMs;
        private string m_XJobsStages = "", m_XModeText = "";
        private long m_XLetterAt;
        /// <summary>r10 (slot 4: private bytes +18 MB at the first export, +24 MB between two later exports): the Unity reserved native
        /// memory and the Mono heap at the trigger, for the [cost] line's "process" part.</summary>
        private long m_XReserved0, m_XMonoHeap0;
        /// <summary>Exports saved in this process. The first may grow the Unity reserve once (slot 4: +16 MB). T353c (R12-SETTINGS-EXPORT-DIAG
        /// item 2): a later export that grows it by more than ExportReserveGrowthMb warns only when the export before it grew it too
        /// (PosterRules.ReserveStreak): a scheme, unit or season change re-reserves once (slot 6: +32 MB, then +0).</summary>
        private static int s_XSaved, s_XGrowStreak;
        /// <summary>r14 (test slot 8: +32 MB on exports 1, 3 and 4 with the reserve back at 3,627 MB between them, ends 3,659 / 3,556 / 3,659 /
        /// 3,659 MB: Unity trims and re-reserves a block, no leak): the highest reserve any earlier export ended with. The guard measures a
        /// rise above it (PosterRules.ReserveRiseMb), not growth over the trigger value; a leak climbs every export, a trim does not.</summary>
        private static long s_XReserveHigh;
        internal const int ExportReserveGrowthMb = 8;

        internal bool ExportBusyNow => m_XStep != XStep.Idle;

        /// <summary>Starts an export of the input the hub just added (BeginInput / AddTrail / AddLift). False when one runs or the system
        /// is switched off (the layout guard).</summary>
        internal bool Export(float2 boxMin, float boxSize, ExportOrder order)
        {
            if (m_XStep != XStep.Idle || !Enabled || order == null || !(boxSize > 0f) || (m_Next.Trails.Count == 0 && m_Next.Lifts.Count == 0))
                return false;
            m_Next.BoxMin = boxMin;
            m_Next.BoxSize = boxSize;
            m_XInput.CopyFrom(m_Next);
            m_XOrder = order;
            // the band is fitted to its content (its texts are known now; only the three heights are filled in later, same rows)
            int bandH = order.Labels && order.Facts != null ? PosterRules.BandHeight(order.Facts) : PosterRules.PosterBandH;
            m_XSize = PosterRules.SizeOf(order.Choice, order.ScreenW, order.ScreenH, order.Labels, bandH);
            string folder = order.FontFolder;
            if (!(order.Labels || m_XSize.Band))
                m_XFonts = Task.FromResult(new FontBlob { Data = new byte[0], Bases = new[] { -1, -1, -1, -1, -1 } });
            else if (s_FontCache != null && s_FontCacheFolder == folder)
                m_XFonts = Task.FromResult(s_FontCache);   // r9: the font files once per process (they never change while the game runs)
            else
            {
                string hand = HandFontPath();
                m_XFonts = Task.Run(() => ReadFonts(folder, hand));
            }
            m_XStart = Stopwatch.GetTimestamp();
            m_XLastTick = 0;
            m_XStartFrame = UnityEngine.Time.frameCount;
            Array.Clear(m_XStepMs, 0, m_XStepMs.Length);
            Array.Clear(m_XStepFrames, 0, m_XStepFrames.Length);
            Array.Clear(m_XWorstMs, 0, m_XWorstMs.Length);
            for (int i = 0; i < m_XWorstAt.Length; i++)
                m_XWorstAt[i] = "";
            m_XGc0 = GC.CollectionCount(0);
            m_XReserved0 = UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong();
            m_XMonoHeap0 = UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong();
            m_XManaged0 = GC.GetTotalMemory(false);
            m_XHeightsMs = m_XSnapshotMs = m_XJobsPaintMs = m_XJobsLetterMs = 0.0;
            m_XJobsStages = "";
            m_XModeText = "";
            ExportStatus = ExportBusy;
            ExportFile = "";
            ExportFail = 0;
            ExportRevision++;
            m_XStep = XStep.Prefabs;
            return true;
        }

        /// <summary>The game's four UI faces in one buffer (a worker thread: System.IO only), then (T352d) the bundled hand face when
        /// <paramref name="hand"/> names one. A face that is missing starts at -1.</summary>
        private static FontBlob ReadFonts(string folder, string hand)
        {
            int faces = PosterRules.FontFiles.Length;
            var blob = new FontBlob { Bases = new int[faces + 1] };
            var parts = new List<byte[]>();
            int at = 0;
            for (int i = 0; i <= faces; i++)
            {
                string path = i < faces ? Path.Combine(folder, PosterRules.FontFiles[i]) : hand;
                if (string.IsNullOrEmpty(path))
                {
                    blob.Bases[i] = -1;
                    if (i == faces)
                        blob.HandNote = "no (no hand face named: the mod's folder is unknown)";
                    continue;
                }
                if (!File.Exists(path))
                {
                    blob.Bases[i] = -1;
                    if (i == faces)
                        blob.HandNote = $"no ({Path.GetFileName(path)} missing in {Mod.ScrubUserPath(Path.GetDirectoryName(path))})";
                    continue;
                }
                byte[] b = File.ReadAllBytes(path);
                if (i == faces)
                {
                    var view = new BytesView { A = b };
                    blob.Hand = PosterText.Open(ref view, 0).Ok != 0;
                    string size = b.Length.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture);
                    blob.HandNote = blob.Hand ? $"yes ({Path.GetFileName(path)}, {size} bytes)" : $"no ({Path.GetFileName(path)}, {size} bytes, did not open as a TrueType face)";
                    if (!blob.Hand)
                    {
                        blob.Bases[i] = -1;
                        continue;
                    }
                }
                blob.Bases[i] = at;
                at += b.Length;
                parts.Add(b);
                if (i < faces)
                    blob.Found++;
            }
            blob.Data = new byte[at];
            at = 0;
            foreach (byte[] b in parts)
            {
                Buffer.BlockCopy(b, 0, blob.Data, at, b.Length);
                at += b.Length;
            }
            return blob;
        }

        // ---- the steps (main thread) ----------------------------------------------------------------------------------------------------

        /// <summary>One step of the export in flight (OnUpdate, every frame while one runs).</summary>
        private void ExportStep()
        {
            if (m_XStep == XStep.Idle)
                return;
            long t0 = Stopwatch.GetTimestamp();
            if (m_XLastTick != 0)
                RecordFrame(Ms(t0 - m_XLastTick));
            m_XLastTick = t0;
            XStep step = m_XStep;
            m_XStepFrames[(int)step]++;
            try
            {
                switch (m_XStep)
                {
                    case XStep.Prefabs:
                        if (!m_PrefabsRead)
                            ReadPrefabs();   // once per load (the shown panorama's PrepStep does the same on its own frame)
                        m_XStep = XStep.Alloc;
                        break;
                    case XStep.Alloc:
                        StepAlloc();
                        break;
                    case XStep.Front:
                        StepFront();
                        break;
                    case XStep.Snapshot:
                        StepSnapshot();
                        break;
                    case XStep.Paint:
                        StepPaint();
                        break;
                    case XStep.Letter:
                        StepLetter();
                        break;
                    case XStep.Filter:
                        StepFilter();
                        break;
                    case XStep.Inset:
                        StepInset();
                        break;
                    case XStep.Write:
                        if (Volatile.Read(ref m_XW.Owner) != 0)
                            break;
                        m_XStepMs[(int)step] = Math.Max(m_XStepMs[(int)step], Ms(Stopwatch.GetTimestamp() - t0));
                        WriteDone();
                        return;   // the [cost] line is not timed
                }
            }
            catch (Exception e)
            {
                FailExport($"EXCEPTION in step {step}: {e.GetType().Name}: {e.Message}", ExportFailOther);
                Mod.Log.Error($"!!! {Tag} [export] stack (logged once per export):\n{e}");
                return;
            }
            m_XStepMs[(int)step] = Math.Max(m_XStepMs[(int)step], Ms(Stopwatch.GetTimestamp() - t0));
        }

        /// <summary>One frame's time (from this step to the last), kept when it is among the export's three worst, with what ran.</summary>
        private void RecordFrame(double ms)
        {
            int at = m_XWorstMs.Length;
            while (at > 0 && ms > m_XWorstMs[at - 1])
                at--;
            if (at >= m_XWorstMs.Length)
                return;
            for (int k = m_XWorstMs.Length - 1; k > at; k--)
            {
                m_XWorstMs[k] = m_XWorstMs[k - 1];
                m_XWorstAt[k] = m_XWorstAt[k - 1];
            }
            int stage = m_XW != null ? m_XW.Stage : -1;
            m_XWorstMs[at] = ms;
            m_XWorstAt[at] = s_XSteps[(int)m_XStep] + (stage >= 0 ? "/" + s_XStageNames[stage] : m_XInFlight ? "/jobs" : "");
        }

        private void StepAlloc()
        {
            var x = new XWork { W = m_XSize.W, H = m_XSize.H, PaintH = m_XSize.PaintH };
            m_XW = x;
            x.L = NewWork();
            x.LAllocated = true;
            x.State = new NativeArray<PanoramaState>(1, Allocator.Persistent);
            x.Stamps = new NativeArray<long>(s_Stages.Length + 1, Allocator.Persistent);
            x.Probe = new NativeArray<int>(1, Allocator.Persistent);
            x.Managed = new NativeArray<int>(XJobCount, Allocator.Persistent);   // r10: cleared (NativeArrayOptions.ClearMemory)
            // r9 peak memory: the canvas (W x H x 4) is made when the paint needs it (before paper), after the large buffers went back
            m_XStep = XStep.Front;
        }

        private void StepFront()
        {
            TerrainHeightData hd = m_Terrain.GetHeightData();
            if (!hd.isCreated)
                return;   // no heightmap on the CPU yet: the next frame tries again
            XWork x = m_XW;
            m_XHandle = ScheduleFront(ref x.L, x.State, x.Stamps, m_XInput, hd, x.W, x.PaintH);
            m_XInFlight = true;
            m_XStep = XStep.Snapshot;
        }

        private void StepSnapshot()
        {
            if (!m_XHandle.IsCompleted)
                return;
            m_XHandle.Complete();
            m_XInFlight = false;
            XWork x = m_XW;
            m_XHeightsMs = Ms(x.Stamps[1] - x.Stamps[0]);
            m_XSnapshotMs = Ms(x.Stamps[2] - x.Stamps[1]);
            x.RoadNames = RoadNamesOf(ref x.L);   // T352d: before the paint thread releases the name table
            m_XThreads = s_XThreadMode >= 0;
            if (m_XThreads)
                StartThread(x, () => PaintThread(x, ExportThreads), "paint");
            else
                ScheduleTailJobs(x);
            m_XStep = XStep.Paint;
        }

        /// <summary>The 1.1 chain's rest on Unity jobs (the fallback when Run is refused off the main thread).</summary>
        private void ScheduleTailJobs(XWork x)
        {
            if (!x.Canvas.IsCreated)
                x.Canvas = new NativeArray<uint>(x.W * x.H, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            m_XHandle = ScheduleTail(ref x.L, x.State, x.Canvas, x.Stamps, x.W, x.PaintH, 1, default);
            m_XInFlight = true;
            if (m_XModeText.Length == 0)
                m_XModeText = "jobs (export threads refused earlier in this game)";
        }

        private void StepPaint()
        {
            XWork x = m_XW;
            if (m_XThreads)
            {
                if (Volatile.Read(ref x.Owner) != 0)
                    return;
                if (x.Refused)
                {
                    // Run off the main thread refused: this export and every later one take the Unity-job chain (one line per game)
                    s_XThreadMode = -1;
                    m_XThreads = false;
                    m_XModeText = $"jobs (export threads refused: {x.Error?.GetType().Name}: {x.Error?.Message})";
                    Mod.Log.Warn($"{Tag} [export] the export threads could not run a job ({x.Error?.GetType().Name}: {x.Error?.Message}); this game's exports use the game's job workers (a long frame per export)");
                    x.Error = null;
                    x.Refused = false;
                    ScheduleTailJobs(x);
                    return;
                }
                s_XThreadMode = 1;
                if (x.Error != null)
                    throw new InvalidOperationException($"the paint thread failed in {s_XStageNames[math.clamp(x.FailStage, 0, XStageCount - 1)]}: {x.Error.GetType().Name}: {x.Error.Message}", x.Error);
                if (x.Empty)
                {
                    FailExport("the scene has no content to paint", ExportFailOther);
                    return;
                }
                m_XModeText = ThreadModeText(x);   // the paint's jobs; WriteDone adds the lettering's and the scanlines'
                m_XStep = InsetPlan(x) ? XStep.Inset : XStep.Letter;   // T352f step 3
                return;
            }
            if (!m_XHandle.IsCompleted)
                return;
            m_XHandle.Complete();
            m_XInFlight = false;
            if (x.State[0].Ok == 0)
            {
                FailExport("the scene has no content to paint", ExportFailOther);
                return;
            }
            x.Lines = x.L.OvLines.L.AsArray().ToArray();
            x.Spots = x.L.OvSpots.L.AsArray().ToArray();
            x.Places = x.L.OvPlaces.L.AsArray().ToArray();   // T353b / T353c: the badge rows' anchors
            KeepState(x);   // T352f
            HorizonOf(x);   // T352e (the job chain keeps every buffer)
            x.Note("paint (jobs)");
            m_XJobsPaintMs = Ms(x.Stamps[s_Stages.Length] - x.Stamps[0]);
            var stages = new System.Text.StringBuilder();
            for (int k = 3; k <= s_Stages.Length; k++)
                stages.Append(k > 3 ? ", " : "").Append(s_Stages[k - 1]).Append(' ').Append(Ms(x.Stamps[k] - x.Stamps[k - 1]).ToString("F0", System.Globalization.CultureInfo.InvariantCulture));
            m_XJobsStages = stages.ToString();
            // the painting's buffers go on a worker (hundreds of MB of touched pages: 15-20 ms to give back), before the lettering's are made
            LWork l = x.L;
            NativeArray<PanoramaState> state = x.State;
            NativeArray<long> stamps = x.Stamps;
            x.L = default;
            x.LAllocated = false;
            x.State = default;
            x.Stamps = default;
            Task.Run(() =>
            {
                FreeWork(ref l);
                state.Dispose();
                stamps.Dispose();
            });
            if (x.Back != 0)
                x.InsetNote = "none (the inset paints on the export threads; this game refused them)";
            m_XStep = XStep.Letter;
        }

        // ---- T352f step 3: the back side inset ------------------------------------------------------------------------------------------

        /// <summary>Is an inset wanted and does it fit? The poster with names and the band, a back side in the painting, a free corner
        /// (PosterRules.InsetPlace, with the compass and the cartouche the lettering will draw: both are pure, so StepLetter finds the same
        /// boxes). Sets x.InsetLay and the note.</summary>
        private bool InsetPlan(XWork x)
        {
            ExportOrder o = m_XOrder;
            if (x.Back == 0 || !o.Labels || !m_XSize.Band || o.Facts == null || x.Hidden == null)
                return false;
            if (Environment.GetEnvironmentVariable("SKIRESORT_EXPORT_INSET") == "0")
            {
                x.InsetNote = "none (switched off for a test)";
                return false;
            }
            float4 comp = InsetCompass(x, o), cbox;
            bool cart = PosterRules.Cartouche(new List<float>(), new List<string>(), !string.IsNullOrEmpty(o.Facts.Area) ? o.Facts.Area : o.FallbackArea, o.Title,
                o.Facts.Season, x.W, x.PaintH, x.Horizon, x.Resort, x.Lines, x.Spots, comp, out cbox);
            if (!PosterRules.InsetPlace(x.W, x.PaintH, comp, cart, cbox, x.Lines, x.Spots, out PosterRules.InsetLayout lay))
            {
                x.InsetNote = "none (no free corner for it)";
                return false;
            }
            x.InsetLay = lay;
            m_XInsetPhase = 0;
            return true;
        }

        private static float4 InsetCompass(XWork x, ExportOrder o) =>
            PosterRules.Compass(new List<float>(), new List<string>(), o.North, x.W, x.AzDeg, PosterRules.LetteringOf(x.PaintH).CompassPx);

        /// <summary>The inset's painting: the back set's input (SubsetOf), its own front jobs (its own scan picks its view), then PanoramaPlan's
        /// stages on its own paint thread, after the main painting's buffers went back (the canvas and the overlay stay: the pair's peak is the
        /// canvas plus the inset's paint). A failed or empty inset leaves the poster as it would be without a back side.</summary>
        private void StepInset()
        {
            XWork x = m_XW;
            if (m_XInsetPhase == 0)
            {
                SubsetOf(m_XInput, x.Hidden, m_XInsetInput, x.InsetMap);
                if (m_XInsetInput.Trails.Count == 0)
                {
                    x.InsetNote = "none (the back set has no trail)";
                    m_XStep = XStep.Letter;
                    return;
                }
                TerrainHeightData hd = m_Terrain.GetHeightData();
                if (!hd.isCreated)
                    return;
                var xi = new XWork { W = x.InsetLay.PicW, H = x.InsetLay.PicH, PaintH = x.InsetLay.PicH, Burst = x.Burst };
                xi.L = NewWork();
                xi.LAllocated = true;
                xi.State = new NativeArray<PanoramaState>(1, Allocator.Persistent);
                xi.Stamps = new NativeArray<long>(s_Stages.Length + 1, Allocator.Persistent);
                xi.Probe = new NativeArray<int>(1, Allocator.Persistent);
                xi.Managed = new NativeArray<int>(XJobCount, Allocator.Persistent);
                x.Inset = xi;
                m_XHandle = ScheduleFront(ref xi.L, xi.State, xi.Stamps, m_XInsetInput, hd, xi.W, xi.PaintH);
                m_XInFlight = true;
                m_XInsetPhase = 1;
                return;
            }
            XWork inset = x.Inset;
            if (m_XInsetPhase == 1)
            {
                if (!m_XHandle.IsCompleted)
                    return;
                m_XHandle.Complete();
                m_XInFlight = false;
                StartThread(inset, () => PaintThread(inset, ExportThreads), "inset");
                m_XInsetPhase = 2;
                return;
            }
            if (Volatile.Read(ref inset.Owner) != 0)
                return;
            if (inset.Refused || inset.Error != null || inset.Empty)
            {
                x.InsetNote = inset.Empty ? "none (the back set painted nothing)" : $"none (its paint failed: {inset.Error?.GetType().Name}: {inset.Error?.Message})";
                x.FreeInset();
                m_XStep = XStep.Letter;
                return;
            }
            // the pair's peak: the main work's canvas and lists with the inset's own peak (its painting, freed by now)
            long pair = x.NowBytes() - inset.NowBytes() + inset.PeakBytes;
            if (pair > x.PeakBytes)
            {
                x.PeakBytes = pair;
                x.PeakAt = "inset " + inset.PeakAt;
            }
            x.InsetNote = FormattableString.Invariant($"{inset.W} x {inset.H} at {inset.AzDeg:F0} deg, {m_XInsetInput.Trails.Count} trails and {m_XInsetInput.Lifts.Count} lifts, its view hides {inset.HiddenShare * 100f:F0} %, paint {Sum(inset.StageMs):F0} ms, peak {inset.PeakBytes / 1048576.0:F0} MB");
            m_XStep = XStep.Letter;
        }

        private static double Sum(double[] a)
        {
            double s = 0.0;
            foreach (double v in a)
                s += v;
            return s;
        }

        /// <summary>T352f step 3: the inset's lettering work: its trails' and lifts' names (numbered as the main picture's), its lines, no
        /// elevations, places or commands, the main picture's type sizes and fonts (x.Font, shared: the inset never frees it).</summary>
        private void InsetLetters(XWork x, FontBlob fonts, PosterRules.Lettering lt)
        {
            XWork xi = x.Inset;
            if (xi == null || !xi.Canvas.IsCreated)
                return;
            ExportOrder o = m_XOrder;
            // fix round (M1, M2): the inset names only what its own view shows (a trail under InsetNameShare visible there, a lift it hides:
            // no name, no plate)
            var strings = new List<string>();
            for (int i = 0; i < m_XInsetInput.TrailNames.Count; i++)
                strings.Add(PosterRules.InsetNamesTrail(xi.Hidden, i) ? TrailText(o, x.InsetMap[i], m_XInsetInput.TrailNames[i]) : "");
            int liftSlot = strings.Count;
            for (int l = 0; l < m_XInsetInput.LiftNames.Count; l++)
                strings.Add(PosterRules.InsetNamesLift(xi.Hidden, l) ? m_XInsetInput.LiftNames[l] : "");
            int numSlot = strings.Count;
            for (int i = 0; i < m_XInsetInput.Trails.Count; i++)
                strings.Add(PosterRules.InsetNamesTrail(xi.Hidden, i) ? NumberText(o, x.InsetMap[i]) : "");
            int empty = PosterRules.AddString(strings, "");
            xi.Letter = new LetterWork
            {
                Text = LI<int>(), Str = LI<int>(), Out = LI<int>(),
                Cmd = LF(), Marks = LF(), Reserved = LF(), Lines = LF(), Spots = LF(),
                Segs = LF(), Pts = LF(), Cov = LF(), Hal = LF(), Discs = LF(), LiftSegs = LF(), Placed = LF(), Order = LF(), Wins = LF(),
                Places = LF(), Glyphs = LF(), Rows = LF(), RowScratch = LF(),
            };
            xi.LetterAllocated = true;
            foreach (string s in strings)
            {
                int first = xi.Letter.Text.Count;
                PosterRules.CodePoints(s, ref xi.Letter.Text);
                xi.Letter.Str.Add(first);
                xi.Letter.Str.Add(xi.Letter.Text.Count - first);
            }
            foreach (float v in xi.Lines) xi.Letter.Lines.Add(v);
            Pictos.Table(ref xi.Letter.Glyphs);
            for (int i = 0; i < m_XInsetInput.Trails.Count; i++)
            {
                int t = x.InsetMap[i];
                float4 m = t < o.Marks.Count ? o.Marks[t] : float4.zero;
                xi.Letter.Marks.Add(m.x); xi.Letter.Marks.Add(m.y); xi.Letter.Marks.Add(m.z); xi.Letter.Marks.Add(m.w);
            }
            xi.Letter.Font = new PanoAI<byte> { A = x.Font };
            xi.Letter.FontBase0 = fonts.Bases[0];
            xi.Letter.FontBase1 = fonts.Bases[1];
            xi.Letter.FontBase2 = fonts.Bases[2];
            xi.Letter.FontBase3 = fonts.Bases[3];
            xi.Letter.FontBase4 = -1;
            xi.Letter.Canvas = new PanoAI<uint> { A = xi.Canvas };
            xi.Letter.W = xi.W;
            xi.Letter.H = xi.H;
            xi.Letter.PaintH = xi.PaintH;
            xi.Letter.Labels = 1;
            xi.Letter.TrailSlot = 0;
            xi.Letter.LiftSlot = liftSlot;
            xi.Letter.SummitSlot = xi.Letter.BaseSlot = xi.Letter.PeakSlot = xi.Letter.LowSlot = xi.Letter.RoadSlot = empty;
            xi.Letter.NumSlot = numSlot;
            xi.Letter.Numbers = m_XInsetInput.Trails.Count;
            xi.Letter.L = lt;
        }

        /// <summary>T352f step 4: a trail's name on the picture: "12 Falcon Plunge" while it carries a number (as the panel labels it), else the name.</summary>
        private static string TrailText(ExportOrder o, int t, string name)
        {
            string n = NumberText(o, t);
            return n.Length > 0 && !string.IsNullOrEmpty(name) ? n + " " + name : name ?? "";
        }

        private static string NumberText(ExportOrder o, int t) =>
            t >= 0 && t < o.Numbers.Count && o.Numbers[t] >= 1 ? o.Numbers[t].ToString(System.Globalization.CultureInfo.InvariantCulture) : "";

        /// <summary>T352f step 3: the inset's lettering, then its picture copied into the poster's canvas at its box (the parent's back thread).</summary>
        private static void InsetPicture(XWork x)
        {
            XWork xi = x.Inset;
            if (xi == null || !xi.LetterAllocated || !xi.Canvas.IsCreated)
                return;
            new LetterJob { P = xi.Letter, Paper = x.Paper, Fonts = 1, Managed = x.Managed }.Run();
            NativeList<int> res = xi.Letter.Out.L;
            if (res.Length >= LetterWork.OutCount)
            {
                x.InsetPlaced = res[0];
                x.InsetDropped = res[1];
                x.InsetDiscs = res[LetterWork.OutDiscs];
            }
            x.Note("inset letters");
            int x0 = (int)x.InsetLay.PicX, y0 = (int)x.InsetLay.PicY;
            for (int y = 0; y < xi.H; y++)
            {
                int dy = y0 + y;
                if (dy < 0 || dy >= x.PaintH)
                    continue;
                int n = math.min(xi.W, x.W - x0);
                if (n > 0 && x0 >= 0)
                    NativeArray<uint>.Copy(xi.Canvas, y * xi.W, x.Canvas, dy * x.W + x0, n);
            }
            x.FreeInset();
        }

        private void StepLetter()
        {
            if (!m_XFonts.IsCompleted)
                return;
            if (m_XFonts.IsFaulted || m_XFonts.Result == null)
            {
                FailExport($"the game's fonts could not be read from {Mod.ScrubUserPath(m_XOrder.FontFolder)} ({m_XFonts.Exception?.InnerException?.Message})", ExportFailOther);
                return;
            }
            FontBlob fonts = m_XFonts.Result;
            bool needFonts = m_XOrder.Labels || m_XSize.Band;
            if (needFonts && (fonts.Bases[0] < 0 || fonts.Bases[1] < 0))
            {
                FailExport($"the game's fonts are not in {Mod.ScrubUserPath(m_XOrder.FontFolder)}", ExportFailOther);
                return;
            }
            if (needFonts && fonts != s_FontCache)
            {
                s_FontCache = fonts;
                s_FontCacheFolder = m_XOrder.FontFolder;
                // r12 (test slot 7 idea): the in-game twin of the host batch's "hand face yes", once per read (the first export of the process)
                Mod.Log.Info($"{Tag} [export] hand face {fonts.HandNote}; the road names {(fonts.Hand ? "use it" : "use the game's bold face (option C)")}");
            }
            XWork x = m_XW;
            ExportOrder o = m_XOrder;
            int w = x.W, paintH = x.PaintH;
            // the strings by slot (trail names, lift names, the spot texts, then the commands' own)
            var strings = new List<string>();
            int trailSlot = strings.Count;
            // T352f step 4: "12 Falcon Plunge" while it carries a number; fix round (M9): beside an inset a numbered back-set trail keeps its
            // plate only (PosterRules.PlateOnly: the inset names it)
            for (int i = 0; i < m_XInput.TrailNames.Count; i++)
                strings.Add(PosterRules.PlateOnly(x.Inset != null, x.Hidden, i, NumberText(o, i)) ? "" : TrailText(o, i, m_XInput.TrailNames[i]));
            int liftSlot = strings.Count;
            strings.AddRange(m_XInput.LiftNames);
            int numSlot = strings.Count;   // T352f step 5: the plates' numbers by trail
            for (int i = 0; i < m_XInput.Trails.Count; i++)
                strings.Add(NumberText(o, i));
            int bareSlot = strings.Count;  // fix round (M4): the legend's bare names
            for (int i = 0; i < m_XInput.Trails.Count; i++)
                strings.Add(i < m_XInput.TrailNames.Count ? m_XInput.TrailNames[i] ?? "" : "");
            float summitM = float.NaN, baseM = float.NaN;
            float[] spots = x.Spots;
            var peakTexts = new List<string>();
            string lowText = "";
            for (int i = 0; i + 4 < spots.Length; i += 5)
                if (spots[i + 4] > 0.5f)
                {
                    int sk = (int)spots[i];
                    if (sk == PanoramaPasses.SpotSummit) summitM = spots[i + 3];
                    else if (sk == PanoramaPasses.SpotBase) baseM = spots[i + 3];
                    else if (sk == PanoramaPasses.SpotPeak && peakTexts.Count < PanoramaPasses.PeakSlots && o.HeightText != null) peakTexts.Add(o.HeightText(spots[i + 3]));
                    else if (sk == PanoramaPasses.SpotLow && o.HeightText != null) lowText = o.HeightText(spots[i + 3]);
                }
            // T352d: the road names by name index (capitals for option C)
            int roadSlot = strings.Count;
            foreach (string rn in x.RoadNames)
                strings.Add(PosterRules.RoadText(rn, fonts.Hand));
            int summitSlot = PosterRules.AddString(strings, !float.IsNaN(summitM) && o.SummitText != null ? o.SummitText(summitM) : "");
            int baseSlot = PosterRules.AddString(strings, !float.IsNaN(baseM) && o.BaseText != null ? o.BaseText(baseM) : "");
            // T353a: a secondary peak and the lowest point read as their height alone, no word
            int peakSlot = strings.Count;
            for (int i = 0; i < PanoramaPasses.PeakSlots; i++)
                PosterRules.AddString(strings, i < peakTexts.Count ? peakTexts[i] : "");
            int lowSlot = PosterRules.AddString(strings, lowText);
            var cmd = new List<float>();
            var reserved = new List<float>();
            PosterRules.Lettering lt = PosterRules.LetteringOf(paintH);
            float4 comp = default;
            if (o.Labels)
            {
                comp = PosterRules.Compass(cmd, strings, o.North, w, x.AzDeg, lt.CompassPx);   // T352f: the painted view's (the scan's) azimuth
                reserved.Add(comp.x); reserved.Add(comp.y); reserved.Add(comp.z); reserved.Add(comp.w);
                if (!m_XSize.Band)
                {
                    float4 plate = PosterRules.TitlePlate(cmd, strings, string.IsNullOrEmpty(o.Area) ? o.FallbackArea : o.Area, o.Title, paintH, w * 0.4f);
                    reserved.Add(plate.x); reserved.Add(plate.y); reserved.Add(plate.z); reserved.Add(plate.w);
                }
            }
            if (m_XSize.Band && o.Facts != null)
            {
                // the band's heights are the painting's own (its summit and base marks), so the picture never shows two summits
                if (o.HeightText != null && !float.IsNaN(summitM) && !float.IsNaN(baseM))
                {
                    o.Facts.StatValue[0] = o.HeightText(summitM);
                    o.Facts.StatValue[1] = o.HeightText(baseM);
                }
                // T352e: the title cartouche in the free sky corner (the band carries the title when none is free), then the band and the
                // neatline over the whole sheet
                bool cart = PosterRules.Cartouche(cmd, strings, !string.IsNullOrEmpty(o.Facts.Area) ? o.Facts.Area : o.FallbackArea, o.Title, o.Facts.Season, w,
                    paintH, x.Horizon, x.Resort, x.Lines, spots, comp, out float4 cbox);
                if (cart)
                {
                    reserved.Add(cbox.x); reserved.Add(cbox.y); reserved.Add(cbox.z); reserved.Add(cbox.w);
                }
                if (x.Inset != null)
                {
                    // T352f step 3: the inset's box is reserved (no main name under it); its frame, heading and arrow are commands
                    PosterRules.InsetLayout lay = x.InsetLay;
                    reserved.Add(lay.X); reserved.Add(lay.Y); reserved.Add(lay.W); reserved.Add(lay.H);
                    float2 from = x.Hidden.Length >= PanoramaPasses.HiddenHead && x.Hidden[3] >= 0f
                        ? new float2(x.Hidden[3] * w / TrailMapRules.MapUnits, x.Hidden[4] * paintH / TrailMapRules.MapUnits) : new float2(-1f);
                    int side = PosterRules.SideIndex(x.Inset.AzDeg);
                    PosterRules.DrawInset(cmd, strings, lay, side < o.SideNames.Length ? o.SideNames[side] : "", from);
                    PosterRules.ReserveArrow(reserved, lay, from);   // fix round (M7): no name or pill on the arrow
                }
                PosterRules.Band(o.Facts, m_XSize, strings, cmd, cart);
                PosterRules.Neatline(cmd, reserved, m_XSize);
            }

            x.Letter = new LetterWork
            {
                Text = LI<int>(), Str = LI<int>(), Out = LI<int>(),
                Cmd = LF(), Marks = LF(), Reserved = LF(), Lines = LF(), Spots = LF(),
                Segs = LF(), Pts = LF(), Cov = LF(), Hal = LF(), Discs = LF(), LiftSegs = LF(), Placed = LF(), Order = LF(), Wins = LF(),
                Places = LF(), Glyphs = LF(), Rows = LF(), RowScratch = LF(),
            };
            x.LetterAllocated = true;
            foreach (string s in strings)
            {
                int first = x.Letter.Text.Count;
                PosterRules.CodePoints(s, ref x.Letter.Text);
                x.Letter.Str.Add(first);
                x.Letter.Str.Add(x.Letter.Text.Count - first);
            }
            foreach (float v in cmd) x.Letter.Cmd.Add(v);
            foreach (float v in reserved) x.Letter.Reserved.Add(v);
            foreach (float v in x.Lines) x.Letter.Lines.Add(v);
            foreach (float v in spots) x.Letter.Spots.Add(v);
            foreach (float v in x.Places) x.Letter.Places.Add(v);   // T353c
            Pictos.Table(ref x.Letter.Glyphs);
            for (int i = 0; i < m_XInput.Trails.Count; i++)
            {
                float4 m = i < o.Marks.Count ? o.Marks[i] : float4.zero;
                x.Letter.Marks.Add(m.x); x.Letter.Marks.Add(m.y); x.Letter.Marks.Add(m.z); x.Letter.Marks.Add(m.w);
            }
            x.Font = new NativeArray<byte>(fonts.Data, Allocator.Persistent);
            x.Letter.Font = new PanoAI<byte> { A = x.Font };
            x.Letter.FontBase0 = fonts.Bases[0];
            x.Letter.FontBase1 = fonts.Bases[1];
            x.Letter.FontBase2 = fonts.Bases[2];
            x.Letter.FontBase3 = fonts.Bases[3];
            x.Letter.FontBase4 = fonts.Hand && fonts.Bases.Length > 4 ? fonts.Bases[4] : -1;
            x.Letter.Canvas = new PanoAI<uint> { A = x.Canvas };
            x.Letter.W = w;
            x.Letter.H = x.H;
            x.Letter.PaintH = paintH;
            x.Letter.Labels = o.Labels ? 1 : 0;
            x.Letter.TrailSlot = trailSlot;
            x.Letter.LiftSlot = liftSlot;
            x.Letter.SummitSlot = summitSlot;
            x.Letter.BaseSlot = baseSlot;
            x.Letter.PeakSlot = peakSlot;
            x.Letter.LowSlot = lowSlot;
            x.Letter.RoadSlot = roadSlot;
            x.Letter.L = lt;
            x.Letter.NumSlot = numSlot;
            x.Letter.Numbers = m_XInput.Trails.Count;
            x.Letter.BareSlot = m_XInput.Trails.Count > 0 ? bareSlot : 0;
            InsetLetters(x, fonts, lt);   // T352f step 3 (after x.Font: the inset shares it)
            x.Paper = TrailMapRules.PackRgba(PosterRules.Paper);
            x.Fonts = needFonts ? 1 : 0;
            x.Raw = new NativeArray<byte>(x.H * PosterPng.RowBytes(w), Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            x.Note("letter setup");
            x.Folder = o.OutFolder;
            x.Template = o.FileTemplate;
            x.Area = o.Area;
            x.Fallback = o.FallbackArea;
            x.Day = DateTime.Now;
            if (m_XThreads)
            {
                StartThread(x, () => BackThread(x, true, ExportThreads), "picture");
                m_XStep = XStep.Write;
                return;
            }
            JobHandle h = new LetterJob { P = x.Letter, Paper = x.Paper, Fonts = x.Fonts }.Schedule();
            m_XHandle = new FilterJob { Canvas = x.Canvas, Raw = x.Raw, W = w }.Schedule(x.H, 8, h);
            m_XInFlight = true;
            m_XLetterAt = Stopwatch.GetTimestamp();
            m_XStep = XStep.Filter;
        }

        /// <summary>The fallback's lettering and scanline jobs done: the results read, the back thread writes the file.</summary>
        private void StepFilter()
        {
            if (!m_XHandle.IsCompleted)
                return;
            m_XHandle.Complete();
            m_XInFlight = false;
            XWork x = m_XW;
            m_XJobsLetterMs = Ms(Stopwatch.GetTimestamp() - m_XLetterAt);
            if (!ReadLetters(x) && x.Fonts != 0)
            {
                FailExport("the game's fonts did not open as TrueType faces", ExportFailOther);
                return;
            }
            x.FreeLettering();   // small lists and the font copy (1-2 MB)
            StartThread(x, () => BackThread(x, false, 1), "picture");
            m_XStep = XStep.Write;
        }

        /// <summary>LetterJob's results (placed, dropped, characters missing, fonts opened). True when the fonts opened.</summary>
        private static bool ReadLetters(XWork x)
        {
            NativeList<int> res = x.Letter.Out.L;
            bool ok = res.Length >= 4 && res[3] != 0;
            x.Placed = res.Length >= 4 ? res[0] : 0;
            x.Dropped = res.Length >= 4 ? res[1] : 0;
            x.Missing = res.Length >= 4 ? res[2] : 0;
            if (res.Length >= LetterWork.OutCount)
            {
                x.BadgeRows = res[7];
                x.BadgeDropped = res[8];
                x.BadgeLots = res[9];
                x.BadgeFallback = res[10];
                x.KeyMask = res[11];
                x.DrawnMask = res[12];
                x.Discs = res[LetterWork.OutDiscs];   // T352f step 5
                x.Forced = res[LetterWork.OutForced];
                x.LegendRows = res[LetterWork.OutLegend];
                x.Lost = res[LetterWork.OutLost];
            }
            return ok;
        }

        private void WriteDone()
        {
            XWork x = m_XW;
            if (x.Error != null)
            {
                Exception e = x.Error;
                bool folder = e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException;
                FailExport(folder
                    ? $"the picture could not be written to {Mod.ScrubUserPath(m_XOrder.OutFolder)} ({e.GetType().Name}: {e.Message})"
                    : $"the picture thread failed in {s_XStageNames[math.clamp(x.FailStage < 0 ? XFile : x.FailStage, 0, XStageCount - 1)]} ({e.GetType().Name}: {e.Message})",
                    folder ? ExportFailFolder : ExportFailOther);
                return;
            }
            if (x.FontsFailed)
            {
                FailExport("the game's fonts did not open as TrueType faces", ExportFailOther);
                return;
            }
            if (x.Path == null)
            {
                FailExport("the picture thread stopped before the file was written", ExportFailOther);
                return;
            }
            if (m_XThreads)
                m_XModeText = ThreadModeText(x);
            ExportFile = Path.GetFileName(x.Path);
            ExportStatus = ExportSaved;
            ExportRevision++;
            m_XStep = XStep.Idle;
            bool names = m_XOrder.Labels;
            m_XOrder = null;
            m_XFonts = null;
            m_XW = null;
            long reserved = UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong(), monoHeap = UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong();
            s_XSaved++;
            Mod.Log.Info(CostLine(x, names, reserved, monoHeap));
            double grewMb = PosterRules.ReserveRiseMb(reserved, s_XReserveHigh);
            s_XReserveHigh = math.max(s_XReserveHigh, reserved);
            s_XGrowStreak = PosterRules.ReserveStreak(s_XSaved, grewMb, s_XGrowStreak, ExportReserveGrowthMb);
            if (PosterRules.ReserveWarn(s_XGrowStreak))
                Mod.Log.Warn(FormattableString.Invariant(
                    $"{Tag} [export] Unity reserved memory ended {grewMb:F0} MB above the highest end of the exports before (export {s_XSaved} of this game), {s_XGrowStreak} exports in a row (a leak climbs on every export; limit {ExportReserveGrowthMb} MB). Native buffers left: {x.Held}"));
        }

        /// <summary>r10: the mode of the thread path: "threads (n, Burst yes)" only when every job type this export ran (the probe, the
        /// paint's single steps and row passes, the lettering, the scanlines) ran Burst-compiled; else "Burst NO (managed: ...)" with the
        /// types that ran managed. Then the warm Run's result (PanoramaSystem.Warm: the export's job types Run once at the first load).</summary>
        private static string ThreadModeText(XWork x)
        {
            string burst = x.Burst < 0 ? "?" : x.ManagedMask == 0 ? "yes" : "NO (managed: " + ManagedNames(x.ManagedMask) + ")";
            return FormattableString.Invariant($"threads ({x.Threads}, Burst {burst}; warm: {s_XBurstWarm ?? "not done yet"})");
        }

        /// <summary>r12: the Pictos ids' names for the [cost] line (Pictos.Tickets .. PaidParking).</summary>
        private static readonly string[] s_PlaceIdNames = { "tickets", "food", "school", "first aid", "restrooms", "lodging", "medical", "bus", "train", "P", "P$" };

        /// <summary>r12: a glyph mask as names ("none" when empty).</summary>
        private static string PlaceIds(int mask)
        {
            var sb = new System.Text.StringBuilder();
            for (int id = 0; id < s_PlaceIdNames.Length; id++)
                if ((mask & (1 << id)) != 0)
                    sb.Append(sb.Length > 0 ? ", " : "").Append(s_PlaceIdNames[id]);
            return sb.Length > 0 ? sb.ToString() : "none";
        }

        /// <summary>The [cost] [export] line: what was made, how (threads or jobs), the worker time per stage, the main thread's longest
        /// time per step, the frames waited per step, the export's three worst frames with what ran then, the GC and the buffers left.</summary>
        private string CostLine(XWork x, bool names, long reserved, long monoHeap)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            sb.Append(FormattableString.Invariant($"{Tag} [cost] [export] saved {Mod.ScrubUserPath(x.Path)} ({x.Bytes / 1024} KB): {x.W} x {x.H}, painting {x.W} x {x.PaintH}, "));
            sb.Append(FormattableString.Invariant($"{(m_XSize.Band ? "band" : "no band")}, names {(names ? "on" : "off")} (placed {x.Placed}, dropped {x.Dropped}, characters missing {x.Missing}); "));
            // r12 (slot 7 FAIL 2): the badge rows and the key's glyphs, so a field log shows a dropped row and a key that names only drawn glyphs
            sb.Append(FormattableString.Invariant($"badges placed {x.BadgeRows + x.BadgeLots} ({x.BadgeLots} P), dropped {x.BadgeDropped}{(x.BadgeFallback != 0 ? ", base row moved" : "")}; key glyphs {PlaceIds(x.KeyMask)} (drawn {PlaceIds(x.DrawnMask)}); "));
            // T352f: the number plates (and the last-resort ones), the legend, the azimuth and the back side's inset
            sb.Append(FormattableString.Invariant($"plates {x.Discs} ({x.Forced} last resort), legend rows {x.LegendRows}, numbered lost {x.Lost}; view {x.AzDeg:F0} deg; "));
            sb.Append(FormattableString.Invariant($"back side {(x.Back != 0 ? "yes" : "no")} (hidden {x.HiddenShare * 100f:F0} %, low trails {x.LowTrails}), inset {x.InsetNote}; "));
            sb.Append("mode ").Append(m_XModeText).Append("; ");
            sb.Append(FormattableString.Invariant($"worker ms: heights {m_XHeightsMs:F0}, snapshot {m_XSnapshotMs:F0}, "));
            if (m_XJobsStages.Length > 0)
                sb.Append(FormattableString.Invariant($"paint jobs {m_XJobsPaintMs:F0} ({m_XJobsStages}), letters + scanlines jobs {m_XJobsLetterMs:F0}, "));
            else
            {
                double paint = 0.0;
                for (int k = 0; k < PanoramaPlan.Name.Length; k++)
                    paint += x.StageMs[k];
                sb.Append(FormattableString.Invariant($"paint {paint:F0} ("));
                for (int k = 0; k < PanoramaPlan.Name.Length; k++)
                    sb.Append(k > 0 ? ", " : "").Append(s_XStageNames[k]).Append(' ').Append(x.StageMs[k].ToString("F0", inv));
                sb.Append(FormattableString.Invariant($"), free painting {x.StageMs[XFreePainting]:F0}, letters {x.StageMs[XLetters]:F0}, scanlines {x.StageMs[XScanlines]:F0}, "));
            }
            sb.Append(FormattableString.Invariant($"free canvas {x.StageMs[XFreeCanvas]:F0}, deflate {x.StageMs[XDeflate]:F0} ({x.ZBytes / 1024} KB), file {x.StageMs[XFile]:F0}, "));
            sb.Append(FormattableString.Invariant($"free {x.StageMs[XFree]:F0}, largest single free {x.FreeMaxMs:F1}; "));
            sb.Append(FormattableString.Invariant($"wall {Ms(Stopwatch.GetTimestamp() - m_XStart):F0} ms over {UnityEngine.Time.frameCount - m_XStartFrame} frame(s); "));
            int longest = 1;
            for (int k = 1; k < m_XStepMs.Length; k++)
                if (m_XStepMs[k] > m_XStepMs[longest])
                    longest = k;
            sb.Append("main thread ms (longest per step): ");
            for (int k = 1; k < m_XStepMs.Length; k++)
                sb.Append(k > 1 ? ", " : "").Append(s_XSteps[k]).Append(' ').Append(m_XStepMs[k].ToString("F2", inv));
            sb.Append(FormattableString.Invariant($"; longest step {m_XStepMs[longest]:F2} ms ({s_XSteps[longest]}); frames per step: "));
            for (int k = 1; k < m_XStepFrames.Length; k++)
                sb.Append(k > 1 ? ", " : "").Append(s_XSteps[k]).Append(' ').Append(m_XStepFrames[k]);
            sb.Append("; worst frames: ");
            for (int k = 0; k < m_XWorstMs.Length; k++)
                if (m_XWorstMs[k] > 0.0)
                    sb.Append(k > 0 ? ", " : "").Append(m_XWorstMs[k].ToString("F1", inv)).Append(" ms (").Append(m_XWorstAt[k]).Append(')');
            sb.Append(FormattableString.Invariant($"; GC collections during the export {GC.CollectionCount(0) - m_XGc0}, managed {m_XManaged0 / 1048576} -> {GC.GetTotalMemory(false) / 1048576} MB; "));
            sb.Append(FormattableString.Invariant($"peak native {x.PeakBytes / 1048576.0:F0} MB (after {x.PeakAt}; early releases {x.ReleaseMs:F0} ms), native buffers left {x.Held}; "));
            // r10: the process side (export n of this game): Unity's reserve and the Mono heap from the trigger to now
            const double mb = 1048576.0;
            sb.Append(FormattableString.Invariant(
                $"process (export {s_XSaved} of this game): unity reserved {m_XReserved0 / mb:F0} -> {reserved / mb:F0} MB, mono heap {m_XMonoHeap0 / mb:F0} -> {monoHeap / mb:F0} MB"));
            return sb.ToString();
        }

        // ---- failure and the buffers -------------------------------------------------------------------------------------------------

        private void FailExport(string why, int kind)
        {
            CancelExport();
            ExportStatus = ExportFailed;
            ExportFail = kind;
            ExportRevision++;
            Mod.Log.Warn($"{Tag} [export] failed: {why}. Nothing was saved; the trail map is unchanged.");
        }

        /// <summary>Stops the export in flight (a load, the system's end, a failure). Unity jobs in flight are completed (Heights and
        /// Snapshot: ~14 ms; the fallback's chain: up to its rest). A thread that holds the work stops at its next row chunk and frees it;
        /// otherwise the buffers are freed on a worker. The main thread never waits for a thread here.</summary>
        private void CancelExport()
        {
            if (m_XInFlight)
            {
                m_XHandle.Complete();
                m_XInFlight = false;
            }
            XWork x = m_XW;
            m_XW = null;
            if (x != null)
            {
                XWork inset = x.Inset;
                if (inset != null)
                {
                    // T352f: the inset's paint thread frees its own work (Owner 2); otherwise the parent's freeing takes it
                    inset.Cancel = true;
                    if (Interlocked.CompareExchange(ref inset.Owner, 2, 1) == 1)
                        x.Inset = null;
                }
                x.Cancel = true;
                if (Interlocked.CompareExchange(ref x.Owner, 2, 1) != 1)
                    Task.Run(() => x.FreeAll());   // the main thread held it: freed off the frame
            }
            m_XFonts = null;
            m_XOrder = null;
            m_XStep = XStep.Idle;
        }

        /// <summary>The game's end: the export stopped, and a running thread waited for (up to 2 s), so no export thread runs on while
        /// the engine shuts down.</summary>
        private void EndExport()
        {
            s_XWarmStop = true;   // r10: the warm Run ends at its next round (one round is five empty Runs)
            XWork x = m_XW;
            XWork inset = x?.Inset;
            CancelExport();
            var sw = Stopwatch.StartNew();
            while (s_XWarmRunning && sw.ElapsedMilliseconds < 500)
                Thread.Sleep(5);
            if (x == null)
                return;
            while ((!x.Finished || (inset != null && !inset.Finished)) && sw.ElapsedMilliseconds < 2000)
                Thread.Sleep(5);
        }

        // ---- the export threads ---------------------------------------------------------------------------------------------------------

        private static void StartThread(XWork x, ThreadStart body, string what)
        {
            x.Finished = false;
            x.Owner = 1;
            try
            {
                NewThread(body, "SkiResort export " + what).Start();
            }
            catch (Exception)
            {
                x.Owner = 0;
                x.Finished = true;
                throw;
            }
        }

        /// <summary>A background thread below the game's (BelowNormal: the game's threads win every core they want). A runtime that
        /// refuses the priority gets a normal one.</summary>
        private static Thread NewThread(ThreadStart body, string name)
        {
            var t = new Thread(body) { IsBackground = true, Name = name };
            try
            {
                t.Priority = ThreadPriority.BelowNormal;
            }
            catch (Exception)
            {
                // the priority is a courtesy, not a need
            }
            return t;
        }

        /// <summary>The thread's end: the work goes back to the main thread, or, when the main thread dropped it meanwhile, is freed here.</summary>
        private static void HandBack(XWork x)
        {
            x.Stage = -1;
            if (Interlocked.CompareExchange(ref x.Owner, 0, 1) == 2)
                x.FreeAll();
            x.Finished = true;
        }

        /// <summary>The painting on the export threads: a probe job (Run off the main thread allowed? Burst?), then PanoramaPlan's stages
        /// in order, the overlay copied out, the painting's buffers freed.</summary>
        /// <summary>T352e: the skyline bins of the painting from the Skyline pass's first ground row per column (a few KB; no new buffer).</summary>
        private static void HorizonOf(XWork x)
        {
            if (x.State[0].Ok == 0)
                return;
            float[] sky = x.L.Sky.L.AsArray().ToArray();
            float beyond = x.State[0].V.DB + PanoramaRules.KeepM;
            x.Horizon = PosterRules.HorizonBins(sky, x.W, x.PaintH, x.State[0].SynthRidge != 0, i => x.L.Depth.Get(i), beyond);
            x.Resort = PosterRules.ResortBins(sky, x.W, x.PaintH, i => x.L.Depth.Get(i), beyond);   // the ski mountain's own outline (the emblem)
        }

        /// <summary>T352f: the painted view's azimuth and hidden set out of the state (before the state goes back).</summary>
        private static void KeepState(XWork x)
        {
            PanoramaState st = x.State[0];
            x.AzDeg = st.AzDeg;
            x.Back = st.Back;
            x.LowTrails = st.LowTrails;
            x.HiddenShare = st.HiddenShare;
            x.Hidden = x.L.OvHidden.L.AsArray().ToArray();   // T352f step 3: the back set (a few hundred bytes)
        }

        private static void PaintThread(XWork x, int threads)
        {
            Crew crew = null;
            try
            {
                x.Stage = XProbe;
                long t0 = Stopwatch.GetTimestamp();
                try
                {
                    new XProbeJob { Out = x.Probe }.Run();
                }
                catch (Exception e)
                {
                    x.Refused = true;
                    x.Error = e;
                    return;
                }
                x.Burst = x.Probe[0];
                x.StageMs[XProbe] = Ms(Stopwatch.GetTimestamp() - t0);
                crew = new Crew(threads);
                x.Threads = crew.Size;
                for (int s = 0; s < PanoramaPlan.Kind.Length && !x.Cancel; s++)
                {
                    x.Stage = s;
                    t0 = Stopwatch.GetTimestamp();
                    int id = PanoramaPlan.Id[s];
                    if (s == PanoramaPlan.StagePaper && !x.Canvas.IsCreated)
                        x.Canvas = new NativeArray<uint>(x.W * x.H, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                    if (PanoramaPlan.Kind[s] == PanoramaPlan.Single)
                    {
                        if (id == PanoramaPlan.StepPrepare)
                            new PrepareJob { W = x.L, S = x.State, Managed = x.Managed }.Run();
                        else
                            new StepJob { W = x.L, S = x.State, Step = id, Managed = x.Managed }.Run();
                    }
                    else
                        RunRows(crew, x, Arrays(ref x.L, false), id, PanoramaPlan.RowCount(id, x.W, x.PaintH, x.L.InTrees.L.Length));
                    x.Note(PanoramaPlan.Name[s]);
                    if (s == PanoramaPlan.StageRidges)
                        HorizonOf(x);   // T352e: Sky goes back with this stage's release
                    long t1 = Stopwatch.GetTimestamp();
                    PanoramaPlan.ReleaseAfter(ref x.L, s);   // r9 peak memory: the buffers no later stage reads go back now
                    double rel = Ms(Stopwatch.GetTimestamp() - t1);
                    x.ReleaseMs += rel;
                    x.FreeMaxMs = Math.Max(x.FreeMaxMs, rel);
                    x.StageMs[s] = Ms(Stopwatch.GetTimestamp() - t0);
                    if (id == PanoramaPlan.StepPrepare && x.State[0].Ok == 0)
                    {
                        x.Empty = true;   // an empty scene paints nothing (the main thread fails the export)
                        break;
                    }
                }
                if (!x.Cancel && !x.Empty)
                {
                    x.Lines = x.L.OvLines.L.AsArray().ToArray();
                    x.Spots = x.L.OvSpots.L.AsArray().ToArray();
                    x.Places = x.L.OvPlaces.L.AsArray().ToArray();   // T353b / T353c
                    KeepState(x);   // T352f
                }
                x.Stage = XFreePainting;
                t0 = Stopwatch.GetTimestamp();
                t_FreeMaxMs = 0.0;
                x.FreePainting();
                x.FreeMaxMs = Math.Max(x.FreeMaxMs, t_FreeMaxMs);
                x.StageMs[XFreePainting] = Ms(Stopwatch.GetTimestamp() - t0);
            }
            catch (Exception e)
            {
                x.Error = e;
                x.FailStage = x.Stage;
            }
            finally
            {
                crew?.Quit();
                x.ReadManaged();
                HandBack(x);
            }
        }

        /// <summary>The picture on the export threads: the lettering and the scanlines (when <paramref name="letters"/>; the fallback ran
        /// them as jobs), the canvas freed, deflate into a native buffer, the scanlines freed, the file, the rest freed.</summary>
        private static void BackThread(XWork x, bool letters, int threads)
        {
            Crew crew = null;
            byte[] chunk = null;
            bool done = false;
            try
            {
                long t0;
                if (letters)
                {
                    x.Stage = XLetters;
                    t0 = Stopwatch.GetTimestamp();
                    InsetPicture(x);   // T352f step 3: the inset lettered and copied in first (its box is reserved, so the main names keep off it)
                    if (x.Cancel)
                        return;
                    new LetterJob { P = x.Letter, Paper = x.Paper, Fonts = x.Fonts, Managed = x.Managed }.Run();
                    x.Note("letters");
                    bool fontsOk = ReadLetters(x);
                    x.FreeLettering();
                    x.StageMs[XLetters] = Ms(Stopwatch.GetTimestamp() - t0);
                    if (!fontsOk && x.Fonts != 0)
                    {
                        x.FontsFailed = true;
                        return;
                    }
                    if (x.Cancel)
                        return;
                    x.Stage = XScanlines;
                    t0 = Stopwatch.GetTimestamp();
                    crew = new Crew(threads);
                    x.Threads = Math.Max(x.Threads, crew.Size);
                    RunRows(crew, x, default, XPassFilter, x.H);
                    x.StageMs[XScanlines] = Ms(Stopwatch.GetTimestamp() - t0);
                }
                x.Stage = XFreeCanvas;
                t0 = Stopwatch.GetTimestamp();
                x.Canvas.Dispose();
                x.StageMs[XFreeCanvas] = Ms(Stopwatch.GetTimestamp() - t0);
                if (x.Cancel)
                    return;
                x.Stage = XDeflate;
                t0 = Stopwatch.GetTimestamp();
                chunk = Interlocked.Exchange(ref s_Chunk, null) ?? new byte[ExportPartBytes];
                long rawLen = x.Raw.Length;
                // deflate's worst case is a few bytes per 16 KB over the input (stored blocks): this bound is far above it
                x.Z = new NativeArray<byte>((int)(rawLen + (rawLen >> 10) + 4096), Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                x.ZBytes = PosterPng.Zlib(new NativeSource(x.Raw, rawLen), new NativeSink(x.Z), chunk);
                x.Note("deflate");
                x.Raw.Dispose();
                x.StageMs[XDeflate] = Ms(Stopwatch.GetTimestamp() - t0);
                if (x.Cancel)
                    return;
                x.Stage = XFile;
                t0 = Stopwatch.GetTimestamp();
                var zlib = new NativeSource(x.Z, x.ZBytes);
                byte[] c = chunk;
                x.Path = PosterPng.Write(x.Folder, k => PosterRules.FileName(x.Template, x.Area, x.Day, k, x.Fallback), s =>
                {
                    PosterPng.Png(s, x.W, x.H, zlib, c);
                    x.Bytes = s.Position;
                });
                x.StageMs[XFile] = Ms(Stopwatch.GetTimestamp() - t0);
                done = true;
            }
            catch (Exception e)
            {
                x.Error = e;
                x.FailStage = x.Stage;
            }
            finally
            {
                if (chunk != null)
                    Interlocked.Exchange(ref s_Chunk, chunk);
                crew?.Quit();
                x.ReadManaged();   // r10: before FreeAll frees the flags
                x.Stage = XFree;
                long t1 = Stopwatch.GetTimestamp();
                t_FreeMaxMs = 0.0;
                x.FreeAll();   // saved, failed or canceled: nothing stays (the main thread only reads the results)
                x.FreeMaxMs = Math.Max(x.FreeMaxMs, t_FreeMaxMs);
                if (done)
                    x.StageMs[XFree] = Ms(Stopwatch.GetTimestamp() - t1);
                HandBack(x);
            }
        }

        /// <summary>One row pass over the crew: thread k paints rows k, k + n, k + 2n, ... in calls of ExportRowChunk rows each (the
        /// cancel check between calls). A row pass writes only its own row, so the split gives the parallel job's pixels.</summary>
        private static void RunRows(Crew crew, XWork x, AWork a, int pass, int count)
        {
            int n = crew.Size;
            crew.Run(k =>
            {
                for (int from = k; from < count && !x.Cancel; from += n * ExportRowChunk)
                    new XRowsJob
                    {
                        W = a, S = x.State, Pass = pass, From = from, Stride = n, To = Math.Min(count, from + n * ExportRowChunk),
                        Pixels = x.Canvas, Raw = x.Raw, CanvasW = x.W, Managed = x.Managed,
                    }.Run();
            });
        }

        /// <summary>The calling thread and size - 1 helpers (BelowNormal), one row pass at a time: Run returns when every thread finished
        /// its share; a helper's exception is thrown there.</summary>
        private sealed class Crew
        {
            public readonly int Size;
            private readonly Barrier m_Start, m_End;
            private Action<int> m_Work;
            private volatile bool m_Quit;
            private Exception m_Error;

            public Crew(int size)
            {
                Size = Math.Max(1, size);
                m_Start = new Barrier(Size);
                m_End = new Barrier(Size);
                for (int k = 1; k < Size; k++)
                {
                    int p = k;
                    NewThread(() => Loop(p), "SkiResort export helper " + p).Start();
                }
            }

            private void Loop(int p)
            {
                while (true)
                {
                    m_Start.SignalAndWait();
                    if (m_Quit)
                        return;
                    try
                    {
                        m_Work(p);
                    }
                    catch (Exception e)
                    {
                        m_Error = e;
                    }
                    m_End.SignalAndWait();
                }
            }

            public void Run(Action<int> work)
            {
                m_Work = work;
                m_Error = null;
                m_Start.SignalAndWait();
                try
                {
                    work(0);
                }
                catch (Exception e)
                {
                    m_Error = e;
                }
                m_End.SignalAndWait();
                if (m_Error != null)
                    throw new InvalidOperationException($"an export thread failed: {m_Error.GetType().Name}: {m_Error.Message}", m_Error);
            }

            public void Quit()
            {
                m_Quit = true;
                m_Start.SignalAndWait();   // the helpers see m_Quit and end
            }
        }

        /// <summary>A native buffer as PosterPng's source (NativeArray.Copy: thread safe, UnsafeUtility.MemCpy).</summary>
        private sealed class NativeSource : PosterPng.IByteSource
        {
            private readonly NativeArray<byte> m_A;
            private readonly long m_N;

            public NativeSource(NativeArray<byte> a, long n)
            {
                m_A = a;
                m_N = n;
            }

            public long Length => m_N;

            public void Read(long at, byte[] buf, int count) => NativeArray<byte>.Copy(m_A, (int)at, buf, 0, count);
        }

        /// <summary>DeflateStream's output into a native buffer (write only, never past its end).</summary>
        private sealed class NativeSink : Stream
        {
            private NativeArray<byte> m_A;
            private long m_At;

            public NativeSink(NativeArray<byte> a) => m_A = a;

            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => m_At;

            public override long Position
            {
                get => m_At;
                set => throw new NotSupportedException();
            }

            public override void Flush()
            {
            }

            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

            public override void SetLength(long value) => throw new NotSupportedException();

            public override void Write(byte[] buffer, int offset, int count)
            {
                if (m_At + count > m_A.Length)
                    throw new IOException("the compressed picture outgrew its buffer");
                NativeArray<byte>.Copy(buffer, offset, m_A, (int)m_At, count);
                m_At += count;
            }

            public override void WriteByte(byte value)
            {
                if (m_At >= m_A.Length)
                    throw new IOException("the compressed picture outgrew its buffer");
                m_A[(int)m_At++] = value;
            }
        }

        // ---- the jobs ---------------------------------------------------------------------------------------------------------------------

        /// <summary>The band's rows as paper, then the lettering (PosterWork over the game's fonts; Fonts 0: no text at all, the clean
        /// painting without a band).</summary>
        [BurstCompile]
        private struct LetterJob : IJob
        {
            public LetterWork P;
            public uint Paper;
            public int Fonts;
            /// <summary>r10: the managed-run flags (XMarkManaged) and the warm Run (1: mark and return, nothing read).</summary>
            public NativeArray<int> Managed;
            public int Warm;

            public void Execute()
            {
                XMarkManaged(Managed, XJobLetter);
                if (Warm != 0)
                    return;
                for (int i = P.W * P.PaintH; i < P.W * P.H; i++)
                    P.Canvas.Set(i, Paper);
                if (Fonts != 0)
                    P.Run();
                else
                    while (P.Out.Count < 4)
                        P.Out.Add(0);
            }
        }

        /// <summary>One PNG scanline per index (PosterPng.FilterRow; the fallback's Unity job).</summary>
        [BurstCompile]
        private struct FilterJob : IJobParallelFor
        {
            [ReadOnly] public NativeArray<uint> Canvas;
            [NativeDisableParallelForRestriction] public NativeArray<byte> Raw;
            public int W;

            public void Execute(int y)
            {
                var c = new PanoAI<uint> { A = Canvas };
                var r = new PanoAI<byte> { A = Raw };
                PosterPng.FilterRow(ref c, ref r, W, y);
            }
        }

        /// <summary>r9: rows From, From + Stride, ... below To of one row pass, on an export thread (Run): PanoramaPlan.RowOf (paper rows
        /// packed into the canvas top down) or the PNG scanline filters (XPassFilter).</summary>
        [BurstCompile]
        private struct XRowsJob : IJob
        {
            public AWork W;
            [ReadOnly] public NativeArray<PanoramaState> S;
            public int Pass, From, Stride, To, CanvasW;
            [NativeDisableParallelForRestriction] public NativeArray<uint> Pixels;
            [NativeDisableParallelForRestriction] public NativeArray<byte> Raw;
            /// <summary>r10: the managed-run flags (XMarkManaged). The warm Run passes From = To = 0 with the filter pass: nothing read.</summary>
            [NativeDisableParallelForRestriction] public NativeArray<int> Managed;

            public void Execute()
            {
                XMarkManaged(Managed, XJobRows);
                if (Pass == XPassFilter)
                {
                    var c = new PanoAI<uint> { A = Pixels };
                    var r = new PanoAI<byte> { A = Raw };
                    for (int y = From; y < To; y += Stride)
                        PosterPng.FilterRow(ref c, ref r, CanvasW, y);
                    return;
                }
                PanoramaState st = S[0];
                for (int i = From; i < To; i += Stride)
                {
                    PanoramaPlan.RowOf(ref W, st, Pass, i);
                    if (Pass == PanoramaPlan.PassPaper)
                        RowsJob.Pack(ref W, st, Pixels, 1, i);
                }
            }
        }

        /// <summary>r9: the export thread's first Run: Out[0] = 0 under Burst, 1 managed (the [cost] line's "Burst yes / NO").</summary>
        [BurstCompile]
        private struct XProbeJob : IJob
        {
            public NativeArray<int> Out;

            public void Execute()
            {
                int managed = 0;
                MarkManaged(ref managed);
                Out[0] = managed;
            }

            [BurstDiscard]
            private static void MarkManaged(ref int managed) => managed = 1;
        }

        /// <summary>r10: flag <paramref name="slot"/> when the calling job runs as managed code. [BurstDiscard]: Burst drops the call, so a
        /// Burst run leaves the flag 0. Slot 4 saw the first export's probe, rows and letters run managed while the probe alone was
        /// reported; now every job type the export Runs reports itself (the [cost] line's "Burst yes" means all of them).</summary>
        [BurstDiscard]
        private static void XMarkManaged(NativeArray<int> managed, int slot)
        {
            if (managed.IsCreated)
                managed[slot] = 1;
        }

        // ---- r10: the warm Run (PanoramaSystem.Warm starts it once per process) ------------------------------------------------------------

        /// <summary>The warm Run's result for the [cost] line ("Burst at the first Run", "first Run managed (...), Burst after N ms", ...).</summary>
        private static volatile string s_XBurstWarm;
        private static volatile bool s_XWarmStop, s_XWarmRunning;
        /// <summary>How long the warm Run waits for every export job type to run Burst-compiled (ms), and its pause between rounds.</summary>
        internal const int ExportWarmWaitMs = 20000, ExportWarmPauseMs = 50;

        /// <summary>r10 (slot 4: the first export of a game ran its probe, row passes and lettering as managed code, every later one Burst).
        /// Each job type the export threads Run, Run once off the main thread with nothing to do (Warm 1, or an empty row range), the way
        /// the export runs them, until all of them run Burst-compiled or ExportWarmWaitMs passed. A BelowNormal thread at the first load,
        /// minutes before a player can export. Nothing is read or written but the flags. Why the first Run of a job type runs managed is
        /// unverified (Unity's native job code is not readable): the result line says what the warm saw.</summary>
        private static void StartWarmRuns()
        {
            if (s_XWarmRunning || s_XWarmStop)
                return;
            s_XWarmRunning = true;
            try
            {
                NewThread(WarmRuns, "SkiResort export warm").Start();
            }
            catch (Exception e)
            {
                s_XWarmRunning = false;
                s_XBurstWarm = $"not started ({e.GetType().Name})";
            }
        }

        private static void WarmRuns()
        {
            var managed = new NativeArray<int>(XJobCount, Allocator.Persistent);
            var probe = new NativeArray<int>(1, Allocator.Persistent);
            var state = new NativeArray<PanoramaState>(1, Allocator.Persistent);
            try
            {
                long t0 = Stopwatch.GetTimestamp();
                int first = -1, rounds = 0;
                while (!s_XWarmStop)
                {
                    for (int k = 0; k < XJobCount; k++)
                        managed[k] = 0;
                    probe[0] = 0;
                    new XProbeJob { Out = probe }.Run();
                    new PrepareJob { S = state, Managed = managed, Warm = 1 }.Run();
                    new StepJob { S = state, Managed = managed, Warm = 1 }.Run();
                    new XRowsJob { S = state, Pass = XPassFilter, From = 0, To = 0, Stride = 1, Managed = managed }.Run();
                    new LetterJob { Managed = managed, Warm = 1 }.Run();
                    int mask = probe[0] != 0 ? 1 << XJobProbe : 0;
                    for (int k = 0; k < XJobCount; k++)
                        if (managed[k] != 0)
                            mask |= 1 << k;
                    rounds++;
                    if (first < 0)
                        first = mask;
                    double ms = Ms(Stopwatch.GetTimestamp() - t0);
                    if (mask == 0)
                    {
                        s_XBurstWarm = first == 0
                            ? "Burst at the first Run"
                            : FormattableString.Invariant($"first Run managed ({ManagedNames(first)}), all Burst after {ms:F0} ms ({rounds} rounds)");
                        return;
                    }
                    if (ms > ExportWarmWaitMs)
                    {
                        s_XBurstWarm = FormattableString.Invariant($"still managed after {ms:F0} ms: {ManagedNames(mask)}");
                        return;
                    }
                    Thread.Sleep(ExportWarmPauseMs);
                }
                s_XBurstWarm = "stopped (the game ended)";
            }
            catch (Exception e)
            {
                s_XBurstWarm = $"Run refused off the main thread ({e.GetType().Name}: {e.Message})";
            }
            finally
            {
                managed.Dispose();
                probe.Dispose();
                state.Dispose();
                s_XWarmRunning = false;
            }
        }

        /// <summary>"probe, rows" for a managed mask.</summary>
        private static string ManagedNames(int mask)
        {
            var sb = new System.Text.StringBuilder();
            for (int k = 0; k < XJobCount; k++)
                if ((mask & (1 << k)) != 0)
                    sb.Append(sb.Length > 0 ? ", " : "").Append(s_XJobNames[k]);
            return sb.ToString();
        }
    }
}
