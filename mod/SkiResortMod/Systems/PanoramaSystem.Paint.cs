// PanoramaSystem.Paint - one printed trail map picture, from the ski area's data to finished pixels, for the hub's pictures and the poster.
// Main thread, one part a frame (FrontStep): the input lists and grids, the Heights job, the Snapshot job, then the road names.
// Paint thread (PaintThread, BelowNormal, a quarter of the cores): the automatic areas (SplitJob, only for new geometry) with the player's
// changes, the view, PanoramaPlan's stages, then the lines and names (PrintScene, PrintMap). The heavy parts are Burst jobs through Run, so
// the game's own jobs never wait behind them. A runtime that refuses Run off the main thread runs the same code managed (XWork.Direct).
// Every buffer lives in one XWork, freed by whoever holds it (tools/check-export-frees.js).
// Engine notes: EngineNotes/PanoramaSystem.Export.md

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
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
using NameWork = SkiResortMod.Systems.PrintWork<SkiResortMod.Systems.PanoAI<byte>, SkiResortMod.Systems.PanoLI<int>, SkiResortMod.Systems.PanoLF,
    SkiResortMod.Systems.PanoAI<uint>>;

namespace SkiResortMod.Systems
{
    public sealed partial class PanoramaSystem
    {
        /// <summary>The area id of a picture of the whole mountain (areas start at 1).</summary>
        internal const int WholeId = 0;

        /// <summary>Rows (or columns) one thread paints per call: the cancel check between calls.</summary>
        internal const int PaintRowChunk = 16;
        /// <summary>The paint threads: a quarter of the logical cores, 1..4 (the game keeps the rest).</summary>
        internal static int PaintThreads => math.clamp(Environment.ProcessorCount / 4, 1, 4);

        // the threads' stages after PanoramaPlan's 15 (the [cost] line)
        private const int XSplit = 15, XFreePainting = 16, XPrint = 17, XSheet = 18, XScanlines = 19, XFreeCanvas = 20, XDeflate = 21, XFile = 22, XFree = 23, XProbe = 24;
        private const int XStageCount = 25;
        private static readonly string[] s_XStageNames =
        {
            "prepare", "raster", "suppress", "frame", "march", "light", "skyline", "shade", "ridges", "swath", "forest", "strokes", "foreground",
            "lines", "paper", "areas", "free painting", "names", "sheet", "scanlines", "free canvas", "deflate", "file", "free", "probe",
        };

        /// <summary>XRowsJob's pass past PanoramaPlan's: the PNG scanline filters (PosterPng.FilterRow).</summary>
        private const int XPassFilter = 9;

        /// <summary>The job types the threads Run, as slots of the managed-run flags (XWork.Managed, the warm Run). Bit k of a mask is slot k.</summary>
        private const int XJobProbe = 0, XJobPrepare = 1, XJobStep = 2, XJobRows = 3, XJobLetter = 4, XJobSplit = 5, XJobPrint = 6, XJobCount = 7;
        private static readonly string[] s_XJobNames = { "probe", "prepare", "step", "rows", "sheet", "areas", "names" };

        // ---- the fonts ---------------------------------------------------------------------------------------------------------------------

        private sealed class FontBlob
        {
            public byte[] Data;
            public int[] Bases;
            public int Found;
            /// <summary>The bundled hand face (Bases[FontFiles.Length]) opened as a TrueType face this reader draws.</summary>
            public bool Hand;
            /// <summary>The hand face's line for the first picture's Info: "yes (file, size)" or "no (why)".</summary>
            public string HandNote = "";

            /// <summary>The regular and the bold face are there: a picture can be lettered.</summary>
            public bool Ready => Bases[0] >= 0 && Bases[1] >= 0;
        }

        /// <summary>A managed byte array as a PosterText buffer (the hand face's check on the reading thread).</summary>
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

        private static Task<FontBlob> s_Fonts;
        private static string s_FontScript = "";

        /// <summary>The game's UI font files and the bundled hand face, read on a worker once per process, again when a picture's names or the
        /// player's language need another Chinese, Japanese or Korean face. Main thread (Application.dataPath). A failed read is tried again with
        /// the next picture.</summary>
        private static Task<FontBlob> Fonts(Input input)
        {
            string script = PosterRules.ScriptFont(Game.SceneFlow.GameManager.instance?.localizationManager?.activeLocaleId, input.Names());
            if (s_Fonts == null || s_Fonts.IsFaulted || s_Fonts.IsCompleted && !s_Fonts.Result.Ready || script != "" && script != s_FontScript)
            {
                string folder = FontFolder(), hand = HandFontPath();
                if (script != "")
                    s_FontScript = script;
                string scriptPath = s_FontScript == "" ? "" : Path.Combine(folder, s_FontScript);
                s_Fonts = Task.Run(() => ReadFonts(folder, hand, scriptPath));
            }
            return s_Fonts;
        }

        private static string FontFolder() => Path.Combine(UnityEngine.Application.dataPath, PosterRules.FontSubFolder);

        /// <summary>The bundled hand face's path (PosterRules.HandFontFile in the mod's HandFontFolder), "" for option C.</summary>
        private static string HandFontPath() =>
            string.IsNullOrEmpty(PosterRules.HandFontFile) || Mod.ModRootPath == null ? "" : Path.Combine(Mod.ModRootPath, PosterRules.HandFontFolder, PosterRules.HandFontFile);

        /// <summary>The game's four UI faces in one buffer (a worker thread: System.IO only), then the bundled hand face and the Chinese, Japanese
        /// or Korean face when <paramref name="hand"/> and <paramref name="script"/> name one. A face that is missing starts at -1.</summary>
        private static FontBlob ReadFonts(string folder, string hand, string script)
        {
            int faces = PosterRules.FontFiles.Length;
            var blob = new FontBlob { Bases = new int[faces + 2] };
            var parts = new List<byte[]>();
            int at = 0;
            for (int i = 0; i < blob.Bases.Length; i++)
            {
                string path = i < faces ? Path.Combine(folder, PosterRules.FontFiles[i]) : i == faces ? hand : script;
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

        // ---- one picture -------------------------------------------------------------------------------------------------------------------

        /// <summary>The views the pictures were painted from: the scan's pick per geometry (the same scene is not scanned twice), and the last
        /// view per picture, which a new scan keeps while it is nearly as good (PanoramaState.PrevAz: a trail edit cannot turn the view).</summary>
        private sealed class ViewMemory
        {
            private readonly Dictionary<long, float> m_At = new Dictionary<long, float>(), m_Last = new Dictionary<long, float>();

            public void Set(ref PanoramaState st, long geometry, long picture)
            {
                lock (m_At)
                {
                    st.HasPrev = m_Last.TryGetValue(picture, out st.PrevAz) ? 1 : 0;
                    st.AzAuto = m_At.TryGetValue(geometry, out st.AzDeg) ? 0 : 1;
                }
            }

            public void Keep(long geometry, long picture, float az)
            {
                lock (m_At)
                {
                    if (m_At.Count >= 32)
                        m_At.Clear();
                    m_At[geometry] = az;
                    if (m_Last.Count >= 64)
                        m_Last.Clear();
                    m_Last[picture] = az;
                }
            }

            public void Clear()
            {
                lock (m_At)
                {
                    m_At.Clear();
                    m_Last.Clear();
                }
            }
        }

        /// <summary>A name on a picture that is clicked (map units over the picture).</summary>
        internal struct NameBox
        {
            /// <summary>PrintRules.KindTrail, KindLift, or KindBase.</summary>
            public int Kind;
            public Entity Entity;
            public string Name;
            /// <summary>Only the trail's number is drawn.</summary>
            public bool Number;
            public float2 Center, Half;
            public float AngleDeg;
            public const int KindBase = 2;
        }

        /// <summary>The native lists of one lettering, freed and counted together.</summary>
        private sealed class ListSet
        {
            private readonly List<NativeList<float>> m_F = new List<NativeList<float>>();
            private readonly List<NativeList<int>> m_I = new List<NativeList<int>>();

            public PanoLF F()
            {
                PanoLF l = LF();
                m_F.Add(l.L);
                return l;
            }

            public PanoLF F(IEnumerable<float> values)
            {
                PanoLF l = F();
                foreach (float v in values)
                    l.L.Add(v);
                return l;
            }

            public PanoLI<int> I()
            {
                PanoLI<int> l = LI<int>();
                m_I.Add(l.L);
                return l;
            }

            public long Bytes()
            {
                long b = 0;
                foreach (NativeList<float> l in m_F)
                    b += 4L * l.Capacity;
                foreach (NativeList<int> l in m_I)
                    b += 4L * l.Capacity;
                return b;
            }

            public void Free()
            {
                foreach (NativeList<float> l in m_F)
                    PanoramaSystem.Free(l);
                foreach (NativeList<int> l in m_I)
                    PanoramaSystem.Free(l);
                m_F.Clear();
                m_I.Clear();
            }
        }

        /// <summary>One picture's native buffers and the thread work on them. One side holds it at a time (Owner): the main thread (with the
        /// Unity jobs it waits for) or a paint thread. A main-thread drop while a thread holds it (Owner 2) leaves the freeing to that
        /// thread.</summary>
        private sealed class XWork
        {
            // ---- what to paint: set on the main thread, then only read ----
            /// <summary>"whole mountain", "area 2", "poster" ... for the log.</summary>
            public string What = "";
            public Input In;
            public long Geo;
            /// <summary>The player's area changes (an own copy: PanoramaAreaMap.Of brings it up to date), null = none.</summary>
            public PanoramaAreaEdits Edits;
            /// <summary>The art style's record (PanoramaStyle.Of the edits' style).</summary>
            public PanoramaStyle Look;
            /// <summary>In: the ski area's last split, of this geometry or an older one, or null. Out: the split of this geometry.</summary>
            public PanoramaSplit Split;
            public int AreaId = WholeId;
            public ViewMemory Views;
            public Task<FontBlob> Fonts;
            /// <summary>Names, pictograms and heights; false: the painting with its lines.</summary>
            public bool Labels = true;
            /// <summary>The title plate, and the compass (PrintScene.Plate, PlateAlways, Compass).</summary>
            public bool Plate, PlateAlways, Compass;
            public float Share = PrintRules.PosterShare;
            /// <summary>The share of the height the content ends at (PanoramaState.Bottom), 0 = the usual one.</summary>
            public float Bottom;
            /// <summary>The sky above the content (PanoramaState.Sky) and what lies on the ground (the Overview's mountain only).</summary>
            public float Sky;
            public MountainGround Lies;
            /// <summary>Own line widths, null: PrintRules.StyleOf the Share.</summary>
            public PrintStyle? Own;
            public int TypeH;
            /// <summary>Once the lines are known (Lines, Places, Ground, Map): the boxes no name may cover, given the ones the title and the
            /// compass took. Null: the picture is not wanted like this (NoRoom), nothing more is painted.</summary>
            public Func<XWork, List<float4>, List<float4>> Keep;
            /// <summary>A small copy of the painting before its lines (Thumb), 0 = none. Keep may set it.</summary>
            public int ThumbW, ThumbH;
            /// <summary>Told the scanned view, to keep it (null: the player's view).</summary>
            public Action<float> KeepView;
            /// <summary>The bottom row first in Canvas (a texture's order).</summary>
            public bool Flip;
            public int W, H, PaintH;

            // ---- the buffers ----
            public LWork L;
            public bool LAllocated;
            public NativeArray<PanoramaState> State;
            public NativeArray<long> Stamps;
            public NativeArray<uint> Canvas;
            public NativeArray<uint> Thumb;
            public NativeArray<byte> Raw, Font, Z;
            public NativeArray<int> Probe;
            /// <summary>One flag per job type (XJob*): 1 when a Run of that type ran as managed code.</summary>
            public NativeArray<int> Managed;
            public ListSet Lists;
            /// <summary>The pictures a poster's sheet is made of (the sheet's work frees them).</summary>
            public readonly List<XWork> Parts = new List<XWork>();

            // ---- the main thread's part ----
            public JobHandle Jobs;
            public bool JobsOn;
            public int FrontAt;
            public double MainMs;
            public string MainAt = "";
            public long Start = Stopwatch.GetTimestamp();
            public int StartFrame;

            // ---- the thread ----
            /// <summary>0 the main thread, 1 a paint thread, 2 dropped by the main thread while a thread held it.</summary>
            public int Owner;
            public volatile bool Cancel;
            /// <summary>The thread's stage (s_XStageNames), -1 none; the main thread reads it for the frame attribution.</summary>
            public volatile int Stage = -1;
            /// <summary>Set last by a thread (the game's end waits for it).</summary>
            public volatile bool Finished = true;
            public Exception Error;
            /// <summary>The thread stage that threw (-1 none).</summary>
            public int FailStage = -1;
            /// <summary>Run off the main thread was refused (Refusal says why): the jobs' code runs as managed code on the thread.</summary>
            public bool Direct;
            public string Refusal = "";
            /// <summary>The managed-run flags read out before the thread hands the work back (bit k = XJob k ran managed).</summary>
            public int ManagedMask;
            public int Burst = -1, Threads;
            public readonly double[] StageMs = new double[XStageCount];
            public double FreeMaxMs, ReleaseMs;
            /// <summary>The most native bytes held at a measuring point (after each stage), and where.</summary>
            public long PeakBytes;
            public string PeakAt = "";

            // ---- what came out ----
            public bool FontsFailed, Empty, NoRoom;
            public PanoramaAreaMap Map;
            /// <summary>The painted area's index in Map, -1 = the whole mountain (also when the wanted area is gone).</summary>
            public int Area = -1;
            /// <summary>The painting's overlay (PanoramaPasses.Overlay), its places (Pictos.OvStride) and its ground map.</summary>
            public float[] Lines = new float[0], Spots = new float[0], Places = new float[0], Ground = new float[0];
            /// <summary>The named roads' names by name index (RoadNamesOf, read on the main thread right after the snapshot).</summary>
            public string[] RoadNames = new string[0];
            /// <summary>The skyline bins (PosterRules.HorizonBins, ResortBins): the title plate looks for free sky with them.</summary>
            public float[] Horizon, Resort;
            /// <summary>The painted view's azimuth: the compass reads it.</summary>
            public float AzDeg;
            public bool Titled;
            public readonly List<NameBox> Names = new List<NameBox>();
            /// <summary>Names along or beside their line, numbers alone, labels without a place, characters no font has.</summary>
            public int Named, Numbered, Lost, Missing;
            /// <summary>The pictogram kinds the picture shows (bit = Pictos id).</summary>
            public int DrawnMask;
            public string Counts = "";
            public string Water = "";

            /// <summary>Native buffers still held (the [cost] line's leak check).</summary>
            public int Held => (LAllocated ? 1 : 0) + (Lists != null ? 1 : 0) + (State.IsCreated ? 1 : 0) + (Stamps.IsCreated ? 1 : 0) +
                               (Canvas.IsCreated ? 1 : 0) + (Thumb.IsCreated ? 1 : 0) + (Raw.IsCreated ? 1 : 0) + (Font.IsCreated ? 1 : 0) + (Z.IsCreated ? 1 : 0) +
                               (Probe.IsCreated ? 1 : 0) + (Managed.IsCreated ? 1 : 0);

            /// <summary>The managed-run flags and the probe into ManagedMask (the side that holds the work, before it hands it back).</summary>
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
                long b = (LAllocated ? Bytes(ref L) : 0) + (Lists != null ? Lists.Bytes() : 0);
                b += (Canvas.IsCreated ? 4L * Canvas.Length : 0) + (Thumb.IsCreated ? 4L * Thumb.Length : 0) + (Raw.IsCreated ? Raw.Length : 0) +
                     (Font.IsCreated ? Font.Length : 0) + (Z.IsCreated ? Z.Length : 0);
                foreach (XWork p in Parts)
                    b += p.NowBytes();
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

            /// <summary>One main-thread step's time: the longest is kept.</summary>
            public void Main(string at, long since)
            {
                double ms = SkiFrameCost.Ms(since);
                if (ms > MainMs)
                {
                    MainMs = ms;
                    MainAt = at;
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
                Lists?.Free();
                Lists = null;
                if (Font.IsCreated) Font.Dispose();
            }

            /// <summary>Every buffer (whoever holds the work; no job and no thread may use it).</summary>
            public void FreeAll()
            {
                FreePainting();
                FreeLettering();
                if (Canvas.IsCreated) Canvas.Dispose();
                if (Thumb.IsCreated) Thumb.Dispose();
                if (Raw.IsCreated) Raw.Dispose();
                if (Z.IsCreated) Z.Dispose();
                if (Managed.IsCreated) Managed.Dispose();
                foreach (XWork p in Parts)
                    p.FreeAll();
                Parts.Clear();
            }
        }

        // ---- the main thread's steps ---------------------------------------------------------------------------------------------------------

        /// <summary>A picture's work with its (still empty) buffers.</summary>
        private XWork NewPicture(string what, Input input, long geo, PanoramaAreaEdits edits, PanoramaSplit kept, int areaId, int w, int h, bool fonts = true) => new XWork
        {
            What = what, In = input, Geo = geo, Edits = edits, Look = PanoramaStyle.Of(edits?.Style ?? PanoramaStyle.Classic), Split = kept, AreaId = areaId, Views = m_Views, Fonts = fonts ? Fonts(input) : null, W = w, H = h, PaintH = h,
            StartFrame = UnityEngine.Time.frameCount,
            L = NewWork(), LAllocated = true,
            State = new NativeArray<PanoramaState>(1, Allocator.Persistent), Stamps = new NativeArray<long>(3, Allocator.Persistent),
            Probe = new NativeArray<int>(1, Allocator.Persistent), Managed = new NativeArray<int>(XJobCount, Allocator.Persistent),
        };

        private static bool s_Rehearsed;

        /// <summary>One empty picture made and dropped behind the loading screen, once per process: the first picture of a game paid 1.4 ms of
        /// first-use cost in the frame that opened the map. The font files are not read: a player may never open it.</summary>
        private void Rehearse()
        {
            if (s_Rehearsed)
                return;
            s_Rehearsed = true;
            try
            {
                var input = new Input();
                input.CopyFrom(new Input());
                PosterRules.ScriptFont(Game.SceneFlow.GameManager.instance?.localizationManager?.activeLocaleId, input.Names());
                FontFolder();
                HandFontPath();
                Drop(NewPicture("rehearsal", input, GeoKey(input), CopyOf(new PanoramaAreaEdits()), null, WholeId, Px, Px, fonts: false), wait: true);
            }
            catch (Exception e)
            {
                Mod.Log.Warn($"{Tag} rehearsal failed ({e.GetType().Name}: {e.Message}): the first picture pays its first-use cost");
            }
        }

        /// <summary>One part of the front per call, each on a frame of its own: the lists and the grids, Heights, Snapshot, then (true) both are
        /// done and the road names are read.</summary>
        private bool FrontStep(XWork x)
        {
            long t0 = Stopwatch.GetTimestamp();
            switch (x.FrontAt)
            {
                case 0:
                    FillFront(ref x.L, x.State, x.In, x.Look, x.W, x.PaintH);
                    if (x.Bottom > 0f)
                    {
                        PanoramaState st = x.State[0];
                        st.Bottom = x.Bottom;
                        st.Sky = x.Sky;
                        st.Bare = x.Lies.Step >= MountainGroundRules.Steps ? 1f : 0f;
                        st.SnowLineM = x.Lies.Step > 0 && x.Lies.Step < MountainGroundRules.Steps ? x.Lies.LineM : 0f;
                        st.Fall = x.Lies.Leaf;
                        x.State[0] = st;
                    }
                    x.FrontAt = 1;
                    x.Main("lists", t0);
                    return false;
                case 1:
                    Game.Simulation.TerrainHeightData hd = m_Terrain.GetHeightData();
                    if (!hd.isCreated)
                        return false;   // no heightmap on the CPU yet (a load in progress): the next frame tries again
                    x.Jobs = ScheduleHeights(ref x.L, x.Stamps, hd);
                    x.JobsOn = true;
                    x.FrontAt = 2;
                    x.Main("heights schedule", t0);
                    return false;
                case 2:
                    x.Jobs = ScheduleSnapshot(ref x.L, x.Stamps, x.Jobs);
                    x.FrontAt = 3;
                    x.Main("snapshot schedule", t0);
                    return false;
            }
            if (!x.Jobs.IsCompleted)
                return false;
            x.Jobs.Complete();
            x.JobsOn = false;
            x.RoadNames = RoadNamesOf(ref x.L);   // before the paint thread releases the name table
            x.Counts = FormattableString.Invariant($"{x.L.InTrees.L.Length} trees read, {x.L.Buildings.L.Length} buildings, {RoadCount(ref x.L)} road edges, {x.L.Trails.L.Length} trails, {x.L.Lifts.L.Length} lifts");
            x.Water = WaterText(ref x.L);
            x.Main("road names", t0);
            return true;
        }

        private readonly List<XWork> m_Dropped = new List<XWork>();

        /// <summary>Stops a picture and frees its buffers. A thread that holds it stops at its next row chunk and frees them; jobs still running
        /// are waited for only with <paramref name="wait"/> (a load, the game's end), else a later frame frees them (Sweep). The main thread
        /// never waits for a thread here.</summary>
        private void Drop(XWork x, bool wait)
        {
            if (x == null)
                return;
            x.Cancel = true;
            if (x.JobsOn)
            {
                if (!wait && !x.Jobs.IsCompleted)
                {
                    m_Dropped.Add(x);
                    return;
                }
                x.Jobs.Complete();
                x.JobsOn = false;
            }
            if (Interlocked.CompareExchange(ref x.Owner, 2, 1) != 1)
                Task.Run(() => x.FreeAll());   // the main thread held it: freed off the frame
        }

        private void Sweep(bool wait)
        {
            for (int i = m_Dropped.Count - 1; i >= 0; i--)
                if (wait || m_Dropped[i].Jobs.IsCompleted)
                {
                    XWork x = m_Dropped[i];
                    m_Dropped.RemoveAt(i);
                    Drop(x, true);
                }
        }

        /// <summary>The game's end: a running thread is waited for (up to 2 s), so none runs on while the engine shuts down.</summary>
        private static void WaitFor(params XWork[] works)
        {
            s_XWarmStop = true;   // the warm Run ends at its next round
            var sw = Stopwatch.StartNew();
            while (s_XWarmRunning && sw.ElapsedMilliseconds < 500)
                Thread.Sleep(5);
            foreach (XWork x in works)
                while (x != null && !x.Finished && sw.ElapsedMilliseconds < 2000)
                    Thread.Sleep(5);
        }

        // ---- the threads --------------------------------------------------------------------------------------------------------------------

        private static void StartThread(XWork x, ThreadStart body, string what)
        {
            x.Finished = false;
            x.Owner = 1;
            try
            {
                NewThread(body, "SkiResort map " + what).Start();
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
                t.Priority = System.Threading.ThreadPriority.BelowNormal;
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

        /// <summary>One job on this thread: Burst through Run, or its code as it is when this game refuses Run off the main thread.</summary>
        private static void Go<T>(XWork x, T job) where T : struct, IJob
        {
            if (x.Direct)
                job.Execute();
            else
                job.Run();
        }

        private static void ProbeRun(XWork x)
        {
            x.Stage = XProbe;
            long t0 = Stopwatch.GetTimestamp();
            try
            {
                new XProbeJob { Out = x.Probe }.Run();
                x.Burst = x.Probe[0];
            }
            catch (Exception e)
            {
                x.Direct = true;
                x.Burst = 1;
                x.Refusal = $"{e.GetType().Name}: {e.Message}";
            }
            x.StageMs[XProbe] = SkiFrameCost.Ms(t0);
        }

        private static void PaintThread(XWork x, int threads)
        {
            Crew crew = null;
            try
            {
                ProbeRun(x);
                long t0 = Stopwatch.GetTimestamp();
                x.Stage = XSplit;
                SplitAreas(x);
                ChooseArea(x);
                x.StageMs[XSplit] = SkiFrameCost.Ms(t0);
                crew = new Crew(threads);
                x.Threads = crew.Size;
                PrintScene print = null;
                List<(int Kind, float2 At, float M, string Name)> points = null;
                var seen = new List<float4>();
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
                            Go(x, new PrepareJob { W = x.L, S = x.State, Managed = x.Managed });
                        else
                            Go(x, new StepJob { W = x.L, S = x.State, Step = id, Managed = x.Managed });
                    }
                    else
                        RunRows(crew, x, Arrays(ref x.L), id, PanoramaPlan.RowCount(id, x.W, x.PaintH, x.L.InTrees.L.Length));
                    x.Note(PanoramaPlan.Name[s]);
                    if (id == PanoramaPlan.StepPrepare && x.State[0].Ok == 0)
                    {
                        x.Empty = true;   // an empty scene paints nothing (the main thread says so)
                        break;
                    }
                    if (s == PanoramaPlan.StageRidges)
                    {
                        HorizonOf(x);   // Sky goes back with this stage's release
                        print = SceneOf(x);
                        points = print.Candidates();
                        foreach (var p in points)
                            seen.Add(x.L.PlaceOf(x.State[0], p.At));   // while the heights are there
                    }
                    if (s == PanoramaPlan.StageLines)
                    {
                        x.Lines = x.L.OvLines.L.AsArray().ToArray();
                        x.Spots = x.L.OvSpots.L.AsArray().ToArray();
                        x.Places = x.L.OvPlaces.L.AsArray().ToArray();
                        x.Ground = x.L.OvGround.L.AsArray().ToArray();
                        print.Lines = x.Lines;
                        print.Spots = x.Spots;
                        print.Build(points, seen);
                        x.Titled = print.Titled;
                        List<float4> keep = x.Keep != null ? x.Keep(x, print.Kept()) : new List<float4>();
                        if (keep == null)
                        {
                            x.NoRoom = true;
                            break;
                        }
                        foreach (float4 box in keep)
                            print.Keep(box);
                    }
                    long t1 = Stopwatch.GetTimestamp();
                    PanoramaPlan.ReleaseAfter(ref x.L, s);   // the buffers no later stage reads go back now
                    double rel = SkiFrameCost.Ms(t1);
                    x.ReleaseMs += rel;
                    x.FreeMaxMs = Math.Max(x.FreeMaxMs, rel);
                    x.StageMs[s] = SkiFrameCost.Ms(t0);
                }
                x.Stage = XFreePainting;
                t0 = Stopwatch.GetTimestamp();
                t_FreeMaxMs = 0.0;
                x.FreePainting();
                x.FreeMaxMs = Math.Max(x.FreeMaxMs, t_FreeMaxMs);
                x.StageMs[XFreePainting] = SkiFrameCost.Ms(t0);
                if (x.Cancel || x.Empty || x.NoRoom)
                    return;
                x.Stage = XPrint;
                t0 = Stopwatch.GetTimestamp();
                PrintNames(x, print);
                x.StageMs[XPrint] = SkiFrameCost.Ms(t0);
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

        /// <summary>The automatic areas of this geometry. A new geometry starts from the ski area's last split (PanoramaSplit.KeptFor), so a
        /// small change keeps the areas.</summary>
        private static void SplitAreas(XWork x)
        {
            if (x.Split != null && x.Split.Geo == x.Geo)
                return;
            var trails = new long[x.In.TrailEntities.Count];
            var lifts = new long[x.In.LiftEntities.Count];
            for (int t = 0; t < trails.Length; t++)
                trails[t] = MapAreaRows.KeyOf(x.In.TrailEntities[t]);
            for (int l = 0; l < lifts.Length; l++)
                lifts[l] = MapAreaRows.KeyOf(x.In.LiftEntities[l]);
            var set = new ListSet();
            try
            {
                var job = new SplitJob
                {
                    W = x.L, Out = x.Probe, Managed = x.Managed, HasKept = x.Split != null ? 1 : 0, Own = x.Split != null ? set.F(x.Split.KeptFor(trails, lifts)) : set.F(),
                    Elem = set.F(), Weight = set.F(), Link = set.F(), Loss = set.F(), Group = set.F(), Tmp = set.F(), At = set.F(), Ends = set.F(), Names = set.F(),
                };
                Go(x, job);
                x.Split = new PanoramaSplit
                {
                    Geo = x.Geo, Parts = x.Probe[0], Own = job.Own.L.AsArray().ToArray(), Names = job.Names.L.AsArray().ToArray(), At = job.At.L.AsArray().ToArray(),
                    Ends = job.Ends.L.AsArray().ToArray(), Trails = trails, Lifts = lifts,
                };
            }
            finally
            {
                set.Free();
            }
        }

        /// <summary>The areas with the player's changes, the lines of the painted one marked, and the view: the player's, the one this scene was
        /// painted from before, or a new scan.</summary>
        private static void ChooseArea(XWork x)
        {
            x.Map = PanoramaAreaMap.Of(x.Split, x.Edits ?? new PanoramaAreaEdits());
            x.Area = x.AreaId == WholeId ? -1 : x.Map.PictureOf(x.AreaId);
            PanoramaState st = x.State[0];
            long geo = x.Geo, picture = x.In.Area * 31L;
            if (x.Area >= 0)
            {
                for (int t = 0; t < x.L.Trails.L.Length; t++)
                {
                    PanoTrail trail = x.L.Trails.L[t];
                    trail.Pale = x.Map.Trail[t] != x.Area ? 1 : 0;
                    x.L.Trails.L[t] = trail;
                }
                for (int l = 0; l < x.L.Lifts.L.Length; l++)
                {
                    PanoLift lift = x.L.Lifts.L[l];
                    lift.Shows = x.Map.ShowsOf(x.Area, l);
                    x.L.Lifts.L[l] = lift;
                }
                st.Part = 1;
                st.AreaSummit = st.AreaBase = st.AreaLow = st.AreaPeakA = st.AreaPeakB = float4.zero;   // the area's own heights are its labels
                geo = unchecked(geo * 31L + x.Map.KeyOf(x.Area));
                picture += x.AreaId;
            }
            int view = x.Area >= 0 ? x.Map.Areas[x.Area].View : -1;
            if (view >= 0)
            {
                st.AzDeg = view * 360f / PanoramaParts.Views;
                st.AzAuto = 0;
            }
            else
                x.Views.Set(ref st, geo, picture);
            x.State[0] = st;
            x.KeepView = view < 0 ? az => x.Views.Keep(geo, picture, az) : (Action<float>)null;
        }

        /// <summary>The skyline bins of the painting from the Skyline pass's first ground row per column, and the painted view.</summary>
        private static void HorizonOf(XWork x)
        {
            PanoramaState st = x.State[0];
            x.AzDeg = st.V.AzDeg;
            x.KeepView?.Invoke(st.AzDeg);
            if (!x.Plate)
                return;
            float[] sky = x.L.Sky.L.AsArray().ToArray();
            float beyond = st.V.DB + PanoramaRules.KeepM;
            x.Horizon = PosterRules.HorizonBins(sky, x.W, x.PaintH, st.SynthRidge != 0, i => x.L.Depth.Get(i), beyond);
            x.Resort = PosterRules.ResortBins(sky, x.W, x.PaintH, i => x.L.Depth.Get(i), beyond);   // the ski mountain's own outline (the emblem)
        }

        /// <summary>What the picture says: the ski area's names, numbers, marks, bases and peaks.</summary>
        private static PrintScene SceneOf(XWork x)
        {
            Input i = x.In;
            FontBlob fonts = FontsOf(x);
            var p = new PrintScene
            {
                Area = i.AreaName, Title = i.Title, Season = i.Season, Stars = i.Stars, North = i.North, HeightText = i.HeightText, RoadNames = x.RoadNames, Overview = x.Area < 0,
                Plate = x.Plate && x.Labels, PlateAlways = x.PlateAlways, Compass = x.Compass && x.Labels, Hand = fonts != null && fonts.Hand,
                W = x.W, H = x.PaintH, Share = x.Share, TypeH = x.TypeH, AzDeg = x.AzDeg, Horizon = x.Horizon, Resort = x.Resort,
            };
            for (int t = 0; t < i.Trails.Count; t++)
                p.Trails.Add(new PrintScene.Trail
                {
                    Name = i.TrailNames[t], Number = i.Numbers[t] >= 1 ? i.Numbers[t].ToString(System.Globalization.CultureInfo.InvariantCulture) : "",
                    Shape = (int)i.Marks[t].x, Color = i.Marks[t].yzw, Ink = i.Trails[t].Ink, Loop = i.Trails[t].Loop != 0, Pale = x.L.Trails.L[t].Pale != 0,
                    Dry = x.State[0].Bare > 0f && x.L.Trails.L[t].Snow == 0,
                });
            for (int l = 0; l < i.Lifts.Count; l++)
                p.Lifts.Add(new PrintScene.Lift { Name = i.LiftNames[l], Base = i.Lifts[l].Base, Top = i.Lifts[l].Top, Shows = x.L.Lifts.L[l].Shows });
            p.Bases.AddRange(i.Bases);
            p.Peaks.Add(i.AreaSummit);
            p.Peaks.Add(i.AreaPeakA);
            p.Peaks.Add(i.AreaPeakB);
            return p;
        }

        /// <summary>The faces, or null when a picture cannot be lettered (FontsFailed).</summary>
        private static FontBlob FontsOf(XWork x)
        {
            FontBlob fonts = null;
            try
            {
                fonts = x.Fonts?.Result;   // this thread may wait for the files
            }
            catch (AggregateException)
            {
                // unreadable files: FontsFailed says it
            }
            if (fonts != null && fonts.Ready)
                return fonts;
            x.FontsFailed = x.Labels;
            return null;
        }

        /// <summary>The lines, the names, the pictograms and the roads' names on the painting (PrintMap), and where each name is clicked.</summary>
        private static void PrintNames(XWork x, PrintScene p)
        {
            FontBlob fonts = FontsOf(x);
            bool names = x.Labels && fonts != null;
            x.Lists = new ListSet();
            LetterWork t = LettersOf(x, fonts, p.Strings, p.Cmd, p.Reserved, p.Letter, x.PaintH);
            foreach (float v in x.Lines)
                t.Lines.L.Add(v);
            foreach (float v in x.Places)
                t.Places.L.Add(v);
            foreach (float v in x.Spots)
                t.Spots.L.Add(v);
            for (int i = 0; i < x.In.Trails.Count; i++)
                for (int k = 0; k < 4; k++)
                    t.Marks.L.Add(k == 0 ? PosterRules.MarkNone : 0f);
            t.FontBase4 = p.Hand ? fonts.Bases[4] : -1;
            t.Labels = 1;
            t.Numbers = 0;
            t.RoadSlot = p.RoadSlot;
            ListSet s = x.Lists;
            var n = new NameWork
            {
                Font = t.Font, FontBase0 = t.FontBase0, FontBase1 = t.FontBase1, FontBase2 = t.FontBase2, FontBase3 = t.FontBase3, FontBase5 = t.FontBase5, Text = t.Text, Str = t.Str,
                Lines = t.Lines, Marks = s.F(p.Marks), Points = s.F(p.Points), Reserved = s.F(), Ground = s.F(x.Ground),
                TrailSlot = 0, LiftSlot = p.LiftSlot, NumSlot = p.NumSlot, W = x.W, H = x.PaintH, L = x.Own ?? p.Style, Names = names ? 1 : 0,
                Poly = s.F(), Recs = s.F(), Raw = s.F(), Mask = s.F(), Segs = s.F(), Pts = s.F(), Cov = s.F(), Hal = s.F(), Boxes = s.F(), Best = s.F(), Order = s.F(),
                House = s.F(), Dots = s.F(), Tmp = s.F(), Canvas = t.Canvas, OutBoxes = s.F(), OutNames = s.F(),
            };
            if (x.ThumbW > 0 && x.ThumbH > 0)
                x.Thumb = new NativeArray<uint>(x.ThumbW * x.ThumbH, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            Go(x, new PrintJob { Names = n, Type = t, Thumb = x.Thumb, ThumbW = x.Thumb.IsCreated ? x.ThumbW : 0, ThumbH = x.ThumbH, Managed = x.Managed });
            x.Note("names");
            if (names)
                ReadNames(x, p, n, t);
            x.FreeLettering();
            if (x.Flip)
                FlipRows(x.Canvas, x.W, x.PaintH);
        }

        private static void ReadNames(XWork x, PrintScene p, in NameWork n, in LetterWork t)
        {
            x.FontsFailed |= t.Out.L.Length < 4 || t.Out.L[3] == 0;
            x.Missing = t.Out.L.Length > 2 ? t.Out.L[2] : 0;
            x.DrawnMask = t.Out.L.Length > LetterWork.OutDrawnMask ? t.Out.L[LetterWork.OutDrawnMask] : 0;
            float[] names = n.OutNames.L.AsArray().ToArray();
            for (int at = 0; at + NameWork.NameStride <= names.Length; at += NameWork.NameStride)
            {
                int set = (int)names[at + 2];
                x.Named += set == PrintRules.SetAlong || set == PrintRules.SetBeside ? 1 : 0;
                x.Numbered += set == PrintRules.SetNumber ? 1 : 0;
                x.Lost += set == PrintRules.SetLost ? 1 : 0;
            }
            float2 units = TrailMapRules.MapUnits / new float2(x.W, x.PaintH);
            foreach (PrintClicks.Box b in PrintClicks.Of(n.OutBoxes.L.AsArray().ToArray(), NameWork.BoxStride))
            {
                var name = new NameBox { Center = b.Center * units, Half = b.Half * units, AngleDeg = b.AngleDeg };
                if (b.Owner >= 0)
                {
                    int at = b.Owner * NameWork.NameStride, index = (int)names[at + 1];
                    bool lift = (int)names[at] == PrintRules.KindLift;
                    name.Kind = lift ? PrintRules.KindLift : PrintRules.KindTrail;
                    name.Entity = lift ? x.In.LiftEntities[index] : x.In.TrailEntities[index];
                    name.Name = lift ? x.In.LiftNames[index] : x.In.TrailNames[index];
                    name.Number = (int)names[at + 2] == PrintRules.SetNumber;
                }
                else
                {
                    string text = p.Strings[(int)p.Points[(-1 - b.Owner) * NameWork.PointStride + 3]];
                    int at = string.IsNullOrEmpty(text) ? -1 : x.In.Bases.FindIndex(q => q.Name == text);
                    if (at < 0)
                        continue;   // a peak's height
                    name.Kind = NameBox.KindBase;
                    name.Entity = x.In.BaseEntities[at];
                    name.Name = text;
                }
                if (name.Entity != Entity.Null)
                    x.Names.Add(name);
            }
        }

        /// <summary>A type writer over the picture's canvas with its strings, commands and reserved boxes; its lists go into x.Lists.</summary>
        private static LetterWork LettersOf(XWork x, FontBlob fonts, List<string> strings, List<float> cmd, List<float> reserved, PosterRules.Lettering lettering, int paintH)
        {
            if (!x.Font.IsCreated)
                x.Font = new NativeArray<byte>(fonts != null ? fonts.Data : new byte[0], Allocator.Persistent);
            PosterRules.Dress(cmd, x.Look);
            ListSet s = x.Lists;
            var w = new LetterWork
            {
                Text = s.I(), Str = s.I(), Out = s.I(), Cmd = s.F(cmd), Marks = s.F(), Reserved = s.F(reserved), Lines = s.F(), Spots = s.F(),
                Segs = s.F(), Pts = s.F(), Cov = s.F(), Hal = s.F(), Discs = s.F(), LiftSegs = s.F(), Placed = s.F(), Order = s.F(), Wins = s.F(),
                Places = s.F(), Glyphs = s.F(), Rows = s.F(), RowScratch = s.F(),
                Font = new PanoAI<byte> { A = x.Font }, FontBase0 = fonts?.Bases[0] ?? -1, FontBase1 = fonts?.Bases[1] ?? -1, FontBase2 = fonts?.Bases[2] ?? -1,
                FontBase3 = fonts?.Bases[3] ?? -1, FontBase4 = -1, FontBase5 = fonts?.Bases[5] ?? -1,
                Canvas = new PanoAI<uint> { A = x.Canvas }, W = x.W, H = x.H, PaintH = paintH, L = lettering,
            };
            foreach (string text in strings)
            {
                int first = w.Text.Count;
                PosterRules.CodePoints(text, ref w.Text);
                w.Str.Add(first);
                w.Str.Add(w.Text.Count - first);
            }
            Pictos.Table(ref w.Glyphs);
            return w;
        }

        private static void FlipRows(NativeArray<uint> a, int w, int h)
        {
            var row = new uint[w];
            for (int y = 0; y < h / 2; y++)
            {
                NativeArray<uint>.Copy(a, y * w, row, 0, w);
                NativeArray<uint>.Copy(a, (h - 1 - y) * w, a, y * w, w);
                NativeArray<uint>.Copy(row, 0, a, (h - 1 - y) * w, w);
            }
        }

        /// <summary>One row pass over the crew: thread k paints rows k, k + n, k + 2n, ... in calls of PaintRowChunk rows each (the
        /// cancel check between calls). A row pass writes only its own row, so the split gives the same pixels.</summary>
        private static void RunRows(Crew crew, XWork x, AWork a, int pass, int count)
        {
            int n = crew.Size;
            crew.Run(k =>
            {
                for (int from = k; from < count && !x.Cancel; from += n * PaintRowChunk)
                    Go(x, new XRowsJob
                    {
                        W = a, S = x.State, Pass = pass, From = from, Stride = n, To = Math.Min(count, from + n * PaintRowChunk),
                        Pixels = x.Canvas, Raw = x.Raw, CanvasW = x.W, Managed = x.Managed,
                    });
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
                    NewThread(() => Loop(p), "SkiResort map helper " + p).Start();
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
                    throw new InvalidOperationException($"a paint thread failed: {m_Error.GetType().Name}: {m_Error.Message}", m_Error);
            }

            public void Quit()
            {
                m_Quit = true;
                m_Start.SignalAndWait();   // the helpers see m_Quit and end
            }
        }

        /// <summary>One picture's [cost] line: what it shows, the worker time per stage, the main thread's longest step, the wall time, the memory.</summary>
        private static string PictureCost(XWork x, string more)
        {
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            var sb = new System.Text.StringBuilder();
            sb.Append(FormattableString.Invariant($"{Tag} [cost] {x.What}: {x.W} x {x.PaintH} at {x.AzDeg:F0} deg, {x.Named} names, {x.Numbered} numbers, {x.Lost} without a place"));
            sb.Append(x.Missing > 0 ? FormattableString.Invariant($", {x.Missing} characters no font has") : "").Append("; ");
            sb.Append(x.Counts).Append("; ");
            double paint = 0.0;
            for (int k = 0; k < PanoramaPlan.Name.Length; k++)
                paint += x.StageMs[k];
            sb.Append(FormattableString.Invariant($"areas {(x.Map != null ? x.Map.Areas.Count : 0)} in {x.StageMs[XSplit]:F0} ms, paint {paint:F0} ms ("));
            for (int k = 0; k < PanoramaPlan.Name.Length; k++)
                sb.Append(k > 0 ? ", " : "").Append(s_XStageNames[k]).Append(' ').Append(x.StageMs[k].ToString("F0", inv));
            sb.Append(FormattableString.Invariant($"), names {x.StageMs[XPrint]:F0} ms, {ThreadText(x)}; wall {SkiFrameCost.Ms(x.Start):F0} ms over {UnityEngine.Time.frameCount - x.StartFrame} frame(s); "));
            sb.Append(FormattableString.Invariant($"main thread longest {x.MainMs:F2} ms ({x.MainAt}){more}; peak native {x.PeakBytes / 1048576.0:F0} MB (after {x.PeakAt})")).Append(x.Water);
            return sb.ToString();
        }

        /// <summary>"4 threads, Burst yes" only when every job type this picture ran was Burst-compiled; else "Burst NO (managed: ...)". Then the
        /// warm Run's result (each job type is Run once at the first load).</summary>
        private static string ThreadText(XWork x)
        {
            string burst = x.Direct ? $"NO (Run refused: {x.Refusal})" : x.Burst < 0 ? "?" : x.ManagedMask == 0 ? "yes" : "NO (managed: " + ManagedNames(x.ManagedMask) + ")";
            return FormattableString.Invariant($"{x.Threads} thread(s), Burst {burst}, warm: {s_XBurstWarm ?? "not done yet"}");
        }

        // ---- the jobs ---------------------------------------------------------------------------------------------------------------------

        /// <summary>The automatic areas (PanoramaParts) of the trails and lifts over the main height grid.</summary>
        [BurstCompile]
        private struct SplitJob : IJob
        {
            public LWork W;
            public PanoLF Own, Elem, Weight, Link, Loss, Group, Tmp, At, Ends, Names;
            public int HasKept;
            /// <summary>The number of areas.</summary>
            public NativeArray<int> Out;
            /// <summary>The managed-run flags (XMarkManaged) and the warm Run (1: mark and return, nothing read).</summary>
            public NativeArray<int> Managed;
            public int Warm;

            public void Execute()
            {
                XMarkManaged(Managed, XJobSplit);
                if (Warm != 0)
                    return;
                var b = new PanoramaParts.Buffers<PanoLF> { Own = Own, Elem = Elem, Weight = Weight, Link = Link, Loss = Loss, Group = Group, Tmp = Tmp };
                int n = PanoramaParts.Split(ref W.F, ref W.Pts, ref W.Trails, ref W.Lifts, ref b, HasKept != 0, out _);
                PanoramaParts.Elements(ref W.F, ref W.Pts, ref W.Trails, ref W.Lifts, ref At, ref Ends);
                PanoramaParts.OrderAndName(ref At, ref b.Own, W.Trails.Count, n, ref b.Tmp, ref Names);
                Out[0] = n;
            }
        }

        /// <summary>The small copy of the bare painting, then the lines, the names and the rest of the type (PrintMap); without names the lines alone.</summary>
        [BurstCompile]
        private struct PrintJob : IJob
        {
            public NameWork Names;
            public LetterWork Type;
            public NativeArray<uint> Thumb;
            public int ThumbW, ThumbH;
            /// <summary>As SplitJob's.</summary>
            public NativeArray<int> Managed;
            public int Warm;

            public void Execute()
            {
                XMarkManaged(Managed, XJobPrint);
                if (Warm != 0)
                    return;
                if (ThumbW > 0)
                {
                    var to = new PanoAI<uint> { A = Thumb };
                    PrintSheet.Thumb(ref Names.Canvas, Names.W, Names.H, ref to, ThumbW, new int4(0, 0, ThumbW, ThumbH), PrintSheet.ThumbLighten);
                }
                if (Names.Names != 0)
                    PrintMap.Run(ref Names, ref Type);
                else
                    Names.Run();
            }
        }

        /// <summary>The band's rows as paper, then the sheet's own type and frames (PosterWork).</summary>
        [BurstCompile]
        private struct LetterJob : IJob
        {
            public LetterWork P;
            public uint Paper;
            /// <summary>As SplitJob's.</summary>
            public NativeArray<int> Managed;
            public int Warm;

            public void Execute()
            {
                XMarkManaged(Managed, XJobLetter);
                if (Warm != 0)
                    return;
                for (int i = P.W * P.PaintH; i < P.W * P.H; i++)
                    P.Canvas.Set(i, Paper);
                P.Run();
            }
        }

        /// <summary>Rows From, From + Stride, ... below To of one row pass: PanoramaPlan.RowOf (paper rows packed into the canvas, the top row
        /// first) or the PNG scanline filters (XPassFilter).</summary>
        [BurstCompile]
        private struct XRowsJob : IJob
        {
            public AWork W;
            [ReadOnly] public NativeArray<PanoramaState> S;
            public int Pass, From, Stride, To, CanvasW;
            [NativeDisableParallelForRestriction] public NativeArray<uint> Pixels;
            [NativeDisableParallelForRestriction] public NativeArray<byte> Raw;
            /// <summary>The managed-run flags (XMarkManaged). The warm Run passes From = To = 0 with the filter pass: nothing read.</summary>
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
                    if (Pass != PanoramaPlan.PassPaper || st.Ok == 0 || i >= st.V.Height)
                        continue;
                    int w = st.V.Width;
                    for (int x = 0; x < w; x++)
                        Pixels[i * CanvasW + x] = TrailMapRules.PackRgba(W.Img.Get(i * w + x));
                }
            }
        }

        /// <summary>The thread's first Run: Out[0] = 0 under Burst, 1 managed (the [cost] line's "Burst yes / NO").</summary>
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

        /// <summary>Flag <paramref name="slot"/> when the calling job runs as managed code. [BurstDiscard]: Burst drops the call, so a
        /// Burst run leaves the flag 0. Without it only the probe would report a managed run (the rows and letters could run managed unseen);
        /// every job type the threads Run reports itself (the [cost] line's "Burst yes" means all of them).</summary>
        [BurstDiscard]
        private static void XMarkManaged(NativeArray<int> managed, int slot)
        {
            if (managed.IsCreated)
                managed[slot] = 1;
        }

        // ---- the warm Run (PanoramaSystem.Warm starts it once per process) ------------------------------------------------------------

        /// <summary>The warm Run's result for the [cost] line ("Burst at the first Run", "first Run managed (...), Burst after N ms", ...).</summary>
        private static volatile string s_XBurstWarm;
        private static volatile bool s_XWarmStop, s_XWarmRunning;
        /// <summary>How long the warm Run waits for every job type to run Burst-compiled (ms), and its pause between rounds.</summary>
        internal const int WarmWaitMs = 20000, WarmPauseMs = 50;

        /// <summary>Without it, the first picture of a game would run its probe, row passes and lettering as managed code (every later one
        /// Burst). Each job type the paint threads Run is Run once off the main thread with nothing to do (Warm 1, or an empty row range), the
        /// way the threads run them, until all of them run Burst-compiled or WarmWaitMs passed. A BelowNormal thread at the first load,
        /// minutes before a player can open the map. Nothing is read or written but the flags. Why the first Run of a job type runs managed is
        /// unverified (Unity's native job code is not readable): the result line says what the warm saw.</summary>
        private static void StartWarmRuns()
        {
            if (s_XWarmRunning || s_XWarmStop)
                return;
            s_XWarmRunning = true;
            try
            {
                NewThread(WarmRuns, "SkiResort map warm").Start();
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
                    new SplitJob { Managed = managed, Warm = 1 }.Run();
                    new PrintJob { Managed = managed, Warm = 1 }.Run();
                    int mask = probe[0] != 0 ? 1 << XJobProbe : 0;
                    for (int k = 0; k < XJobCount; k++)
                        if (managed[k] != 0)
                            mask |= 1 << k;
                    rounds++;
                    if (first < 0)
                        first = mask;
                    double ms = SkiFrameCost.Ms(t0);
                    if (mask == 0)
                    {
                        s_XBurstWarm = first == 0
                            ? "Burst at the first Run"
                            : FormattableString.Invariant($"first Run managed ({ManagedNames(first)}), all Burst after {ms:F0} ms ({rounds} rounds)");
                        return;
                    }
                    if (ms > WarmWaitMs)
                    {
                        s_XBurstWarm = FormattableString.Invariant($"still managed after {ms:F0} ms: {ManagedNames(mask)}");
                        return;
                    }
                    Thread.Sleep(WarmPauseMs);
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
