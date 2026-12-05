// PanoramaSystem.Export (1.1 T346 "Save as picture", docs research 1.1 T346-REPORT): the trail map's painting saved as a PNG in the
// game's Screenshots folder, at the window's size (Screen) or 4096 x 2560 (Poster: the painting over a printed band of stats, map key
// and lift table), with the names lettered in the game's own font files (PosterText) or without them (the clean painting).
// One export at a time, one step per frame, no step over ~2 ms on the main thread:
//   request (the hub's trigger frame): the area's trails and lifts copied, the font files read on a worker thread (Task, System.IO only).
//   prefabs (only when no panorama was painted in this load: PrepStep's one-time read), then the buffers: an own PanoramaWork set (the shown
//     panorama keeps its own) and the canvas (UninitializedMemory, W x H RGBA).
//   schedule: ScheduleChain at the picture's painting size, rows top down (the same jobs as the shown panorama; Burst).
//   paint done: the overlay copied (KB), the painting buffers freed (hundreds of MB at poster size, before the next ones are made).
//   lettering: the strings, commands and marks (PosterRules, managed, small), the fonts into one native buffer, then LetterJob (Burst,
//     PosterWork: names placed and painted, the band, the title plate, the compass) and FilterJob (Burst, rows in parallel: PNG scanlines).
//   copy: the scanlines into managed parts, ExportPartBytes a frame (a 4096 x 2560 picture is 31 MB: 16 frames).
//   write (a worker thread): PosterPng.Encode (DeflateStream) and PosterPng.Write (a new file, never over another).
// Every native buffer is freed by the step after the one that used it; the managed parts go with the write. Failure (no fonts, no folder,
// a job exception, an empty scene) frees everything, logs ONE line and shows the reason in the panel; the panorama itself is untouched.
// The [cost] line is written after the file is saved (never inside a timed step). Never saved: nothing here touches save data.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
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

        /// <summary>The managed copy-out per frame (bytes): ~0.3 ms to allocate and ~0.3 ms to copy at 2 MB on this machine class.</summary>
        internal const int ExportPartBytes = 2 << 20;

        private enum XStep : byte { Idle, Prefabs, Alloc, Schedule, Paint, Letter, Filter, Copy, Write }

        private sealed class FontBlob
        {
            public byte[] Data;
            public int[] Bases;
            public int Found;
        }

        private XStep m_XStep;
        private ExportOrder m_XOrder;
        private readonly Input m_XInput = new Input();
        private PosterRules.Size m_XSize;
        private Task<FontBlob> m_XFonts;
        private Task<string> m_XWrite;
        private LWork m_X;
        private bool m_XAllocated;
        private NativeArray<PanoramaState> m_XState;
        private NativeArray<long> m_XStamps;
        private NativeArray<uint> m_XCanvas;
        private NativeArray<byte> m_XRaw, m_XFont;
        private LetterWork m_XLetter;
        private bool m_XLetterAllocated;
        private JobHandle m_XHandle;
        private bool m_XInFlight;
        private float[] m_XLines, m_XSpots;
        private List<byte[]> m_XParts;
        private int m_XCopyAt;
        // the [cost] line
        private long m_XStart;
        private int m_XStartFrame, m_XFrames;
        private double m_XMaxStepMs, m_XPaintMs, m_XLetterMs;
        private XStep m_XMaxStep;
        private long m_XLetterAt;
        private string m_XPaintStages = "";
        private int m_XPlaced, m_XDropped, m_XMissing;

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
            m_XFonts = order.Labels || m_XSize.Band ? Task.Run(() => ReadFonts(folder)) : Task.FromResult(new FontBlob { Data = new byte[0], Bases = new[] { -1, -1, -1, -1 } });
            m_XStart = Stopwatch.GetTimestamp();
            m_XStartFrame = UnityEngine.Time.frameCount;
            m_XFrames = 0;
            m_XMaxStepMs = m_XPaintMs = m_XLetterMs = 0.0;
            m_XPaintStages = "";
            ExportStatus = ExportBusy;
            ExportFile = "";
            ExportFail = 0;
            ExportRevision++;
            m_XStep = XStep.Prefabs;
            return true;
        }

        /// <summary>The game's four UI faces in one buffer (a worker thread: System.IO only). A face that is missing starts at -1.</summary>
        private static FontBlob ReadFonts(string folder)
        {
            var blob = new FontBlob { Bases = new int[PosterRules.FontFiles.Length] };
            var parts = new List<byte[]>();
            int at = 0;
            for (int i = 0; i < PosterRules.FontFiles.Length; i++)
            {
                string path = Path.Combine(folder, PosterRules.FontFiles[i]);
                if (!File.Exists(path))
                {
                    blob.Bases[i] = -1;
                    continue;
                }
                byte[] b = File.ReadAllBytes(path);
                blob.Bases[i] = at;
                at += b.Length;
                parts.Add(b);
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

        // ---- the steps ----------------------------------------------------------------------------------------------------------------

        /// <summary>One step of the export in flight (OnUpdate, every frame while one runs).</summary>
        private void ExportStep()
        {
            if (m_XStep == XStep.Idle)
                return;
            long t0 = Stopwatch.GetTimestamp();
            XStep step = m_XStep;
            m_XFrames++;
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
                        m_X = NewWork();
                        m_XAllocated = true;
                        m_XState = new NativeArray<PanoramaState>(1, Allocator.Persistent);
                        m_XStamps = new NativeArray<long>(s_Stages.Length + 1, Allocator.Persistent);
                        m_XCanvas = new NativeArray<uint>(m_XSize.W * m_XSize.H, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
                        m_XStep = XStep.Schedule;
                        break;
                    case XStep.Schedule:
                    {
                        TerrainHeightData hd = m_Terrain.GetHeightData();
                        if (!hd.isCreated)
                            break;   // no heightmap on the CPU yet: the next frame tries again
                        m_XHandle = ScheduleChain(ref m_X, m_XState, m_XCanvas, m_XStamps, m_XInput, hd, m_XSize.W, m_XSize.PaintH, 1);
                        m_XInFlight = true;
                        m_XStep = XStep.Paint;
                        break;
                    }
                    case XStep.Paint:
                        if (!m_XHandle.IsCompleted)
                            break;
                        PaintDone();
                        break;
                    case XStep.Letter:
                        if (!m_XFonts.IsCompleted)
                            break;
                        ScheduleLetter();
                        break;
                    case XStep.Filter:
                        if (!m_XHandle.IsCompleted)
                            break;
                        LetterDone();
                        break;
                    case XStep.Copy:
                        CopyPart();
                        break;
                    case XStep.Write:
                        if (!m_XWrite.IsCompleted)
                            break;
                        WriteDone();
                        return;
                }
            }
            catch (Exception e)
            {
                FailExport($"EXCEPTION in step {step}: {e.GetType().Name}: {e.Message}", ExportFailOther);
                Mod.Log.Error($"!!! {Tag} [export] stack (logged once per export):\n{e}");
                return;
            }
            double ms = Ms(Stopwatch.GetTimestamp() - t0);
            if (ms > m_XMaxStepMs)
            {
                m_XMaxStepMs = ms;
                m_XMaxStep = step;
            }
        }

        private void PaintDone()
        {
            m_XHandle.Complete();
            m_XInFlight = false;
            PanoramaState st = m_XState[0];
            if (st.Ok == 0)
            {
                FailExport("the scene has no content to paint", ExportFailOther);
                return;
            }
            m_XLines = m_X.OvLines.L.AsArray().ToArray();
            m_XSpots = m_X.OvSpots.L.AsArray().ToArray();
            m_XPaintMs = Ms(m_XStamps[s_Stages.Length] - m_XStamps[0]);
            var stages = new System.Text.StringBuilder();
            for (int k = 1; k <= s_Stages.Length; k++)
                stages.Append(k > 1 ? ", " : "").Append(s_Stages[k - 1]).Append(' ').Append(Ms(m_XStamps[k] - m_XStamps[k - 1]).ToString("F0", System.Globalization.CultureInfo.InvariantCulture));
            m_XPaintStages = stages.ToString();
            FreePainting();   // the painting's buffers go before the lettering's are made
            m_XStep = XStep.Letter;
        }

        private void ScheduleLetter()
        {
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
            ExportOrder o = m_XOrder;
            int w = m_XSize.W, paintH = m_XSize.PaintH;
            // the strings by slot (trail names, lift names, the spot texts, then the commands' own)
            var strings = new List<string>();
            int trailSlot = strings.Count;
            strings.AddRange(m_XInput.TrailNames);
            int liftSlot = strings.Count;
            strings.AddRange(m_XInput.LiftNames);
            float summitM = float.NaN, baseM = float.NaN;
            for (int i = 0; i + 4 < m_XSpots.Length; i += 5)
                if (m_XSpots[i + 4] > 0.5f)
                {
                    if ((int)m_XSpots[i] == 0) summitM = m_XSpots[i + 3];
                    else baseM = m_XSpots[i + 3];
                }
            int summitSlot = PosterRules.AddString(strings, !float.IsNaN(summitM) && o.SummitText != null ? o.SummitText(summitM) : "");
            int baseSlot = PosterRules.AddString(strings, !float.IsNaN(baseM) && o.BaseText != null ? o.BaseText(baseM) : "");
            var cmd = new List<float>();
            var reserved = new List<float>();
            PosterRules.Lettering lt = PosterRules.LetteringOf(paintH);
            if (o.Labels)
            {
                float4 comp = PosterRules.Compass(cmd, strings, o.North, w, ViewAzimuth(m_XInput), lt.CompassPx);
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
                    o.Facts.StatValue[2] = o.HeightText(summitM - baseM);
                }
                PosterRules.Band(o.Facts, m_XSize, strings, cmd);
            }

            m_XLetter = new LetterWork
            {
                Text = LI<int>(), Str = LI<int>(), Out = LI<int>(),
                Cmd = LF(), Marks = LF(), Reserved = LF(), Lines = LF(), Spots = LF(),
                Segs = LF(), Pts = LF(), Cov = LF(), Hal = LF(), Discs = LF(), LiftSegs = LF(), Placed = LF(), Order = LF(), Wins = LF(),
            };
            m_XLetterAllocated = true;
            foreach (string s in strings)
            {
                int first = m_XLetter.Text.Count;
                PosterRules.CodePoints(s, ref m_XLetter.Text);
                m_XLetter.Str.Add(first);
                m_XLetter.Str.Add(m_XLetter.Text.Count - first);
            }
            foreach (float v in cmd) m_XLetter.Cmd.Add(v);
            foreach (float v in reserved) m_XLetter.Reserved.Add(v);
            foreach (float v in m_XLines) m_XLetter.Lines.Add(v);
            foreach (float v in m_XSpots) m_XLetter.Spots.Add(v);
            for (int i = 0; i < m_XInput.Trails.Count; i++)
            {
                float4 m = i < o.Marks.Count ? o.Marks[i] : float4.zero;
                m_XLetter.Marks.Add(m.x); m_XLetter.Marks.Add(m.y); m_XLetter.Marks.Add(m.z); m_XLetter.Marks.Add(m.w);
            }
            m_XFont = new NativeArray<byte>(fonts.Data, Allocator.Persistent);
            m_XLetter.Font = new PanoAI<byte> { A = m_XFont };
            m_XLetter.FontBase0 = fonts.Bases[0];
            m_XLetter.FontBase1 = fonts.Bases[1];
            m_XLetter.FontBase2 = fonts.Bases[2];
            m_XLetter.FontBase3 = fonts.Bases[3];
            m_XLetter.Canvas = new PanoAI<uint> { A = m_XCanvas };
            m_XLetter.W = w;
            m_XLetter.H = m_XSize.H;
            m_XLetter.PaintH = paintH;
            m_XLetter.Labels = o.Labels ? 1 : 0;
            m_XLetter.TrailSlot = trailSlot;
            m_XLetter.LiftSlot = liftSlot;
            m_XLetter.SummitSlot = summitSlot;
            m_XLetter.BaseSlot = baseSlot;
            m_XLetter.L = lt;
            m_XRaw = new NativeArray<byte>(m_XSize.H * PosterPng.RowBytes(w), Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            JobHandle h = new LetterJob { P = m_XLetter, Paper = TrailMapRules.PackRgba(PosterRules.Paper), Fonts = needFonts ? 1 : 0 }.Schedule();
            m_XHandle = new FilterJob { Canvas = m_XCanvas, Raw = m_XRaw, W = w }.Schedule(m_XSize.H, 8, h);
            m_XInFlight = true;
            m_XLetterAt = Stopwatch.GetTimestamp();
            m_XStep = XStep.Filter;
        }

        private void LetterDone()
        {
            m_XHandle.Complete();
            m_XInFlight = false;
            m_XLetterMs = Ms(Stopwatch.GetTimestamp() - m_XLetterAt);
            NativeList<int> res = m_XLetter.Out.L;
            bool fontsOk = res.Length >= 4 && res[3] != 0;
            m_XPlaced = res.Length >= 4 ? res[0] : 0;
            m_XDropped = res.Length >= 4 ? res[1] : 0;
            m_XMissing = res.Length >= 4 ? res[2] : 0;
            FreeLettering();
            if (!fontsOk && (m_XOrder.Labels || m_XSize.Band))
            {
                FailExport("the game's fonts did not open as TrueType faces", ExportFailOther);
                return;
            }
            m_XParts = new List<byte[]>();
            m_XCopyAt = 0;
            m_XStep = XStep.Copy;
        }

        private void CopyPart()
        {
            int n = math.min(ExportPartBytes, m_XRaw.Length - m_XCopyAt);
            var part = new byte[n];
            NativeArray<byte>.Copy(m_XRaw, m_XCopyAt, part, 0, n);
            m_XParts.Add(part);
            m_XCopyAt += n;
            if (m_XCopyAt < m_XRaw.Length)
                return;
            m_XRaw.Dispose();
            List<byte[]> parts = m_XParts;
            m_XParts = null;
            int w = m_XSize.W, h = m_XSize.H;
            string folder = m_XOrder.OutFolder, template = m_XOrder.FileTemplate, area = m_XOrder.Area, fallback = m_XOrder.FallbackArea;
            DateTime day = DateTime.Now;
            m_XWrite = Task.Run(() =>
            {
                byte[] png = PosterPng.Encode(parts, w, h);
                parts.Clear();
                return PosterPng.Write(folder, k => PosterRules.FileName(template, area, day, k, fallback), png);
            });
            m_XStep = XStep.Write;
        }

        private void WriteDone()
        {
            Task<string> t = m_XWrite;
            m_XWrite = null;
            if (t.IsFaulted || t.Result == null)
            {
                Exception e = t.Exception?.InnerException;
                bool folder = e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException;
                FailExport($"the picture could not be written to {Mod.ScrubUserPath(m_XOrder.OutFolder)} ({e?.GetType().Name}: {e?.Message})", folder ? ExportFailFolder : ExportFailOther);
                return;
            }
            string path = t.Result;
            long bytes = 0;
            try
            {
                bytes = new FileInfo(path).Length;
            }
            catch (Exception)
            {
                // only the log's size
            }
            ExportFile = Path.GetFileName(path);
            ExportStatus = ExportSaved;
            ExportRevision++;
            m_XStep = XStep.Idle;
            bool names = m_XOrder.Labels;
            m_XOrder = null;
            m_XFonts = null;
            Mod.Log.Info(FormattableString.Invariant(
                $"{Tag} [cost] [export] saved {Mod.ScrubUserPath(path)} ({bytes / 1024} KB): {m_XSize.W} x {m_XSize.H}, painting {m_XSize.W} x {m_XSize.PaintH}, ") +
                FormattableString.Invariant($"{(m_XSize.Band ? "band" : "no band")}, names {(names ? "on" : "off")} (placed {m_XPlaced}, dropped {m_XDropped}, characters missing {m_XMissing}); ") +
                FormattableString.Invariant($"worker ms: paint {m_XPaintMs:F0} ({m_XPaintStages}), letters + scanlines {m_XLetterMs:F0}; ") +
                FormattableString.Invariant($"wall {Ms(Stopwatch.GetTimestamp() - m_XStart):F0} ms over {UnityEngine.Time.frameCount - m_XStartFrame} frame(s); ") +
                FormattableString.Invariant($"main thread: longest step {m_XMaxStepMs:F2} ms ({m_XMaxStep}); memory estimate {PosterRules.MemoryMb(m_XSize):F0} MB, all freed"));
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

        /// <summary>Stops the export in flight (a load, the system's end, a failure): jobs completed, every buffer freed. A write task
        /// already running holds only its own managed copy and finishes on its own; its result is not read.</summary>
        private void CancelExport()
        {
            if (m_XInFlight)
            {
                m_XHandle.Complete();
                m_XInFlight = false;
            }
            FreePainting();
            FreeLettering();
            if (m_XCanvas.IsCreated) m_XCanvas.Dispose();
            if (m_XRaw.IsCreated) m_XRaw.Dispose();
            m_XParts = null;
            m_XWrite = null;
            m_XFonts = null;
            m_XOrder = null;
            m_XStep = XStep.Idle;
        }

        private void FreePainting()
        {
            if (m_XAllocated)
            {
                FreeWork(ref m_X);
                m_X = default;
                m_XAllocated = false;
            }
            if (m_XState.IsCreated) m_XState.Dispose();
            if (m_XStamps.IsCreated) m_XStamps.Dispose();
        }

        private void FreeLettering()
        {
            if (m_XLetterAllocated)
            {
                Free(m_XLetter.Text); Free(m_XLetter.Str); Free(m_XLetter.Out);
                Free(m_XLetter.Cmd); Free(m_XLetter.Marks); Free(m_XLetter.Reserved); Free(m_XLetter.Lines); Free(m_XLetter.Spots);
                Free(m_XLetter.Segs); Free(m_XLetter.Pts); Free(m_XLetter.Cov); Free(m_XLetter.Hal); Free(m_XLetter.Discs); Free(m_XLetter.LiftSegs);
                Free(m_XLetter.Placed); Free(m_XLetter.Order); Free(m_XLetter.Wins);
                m_XLetter = default;
                m_XLetterAllocated = false;
            }
            if (m_XFont.IsCreated) m_XFont.Dispose();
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

            public void Execute()
            {
                for (int i = P.W * P.PaintH; i < P.W * P.H; i++)
                    P.Canvas.Set(i, Paper);
                if (Fonts != 0)
                    P.Run();
                else
                    while (P.Out.Count < 4)
                        P.Out.Add(0);
            }
        }

        /// <summary>One PNG scanline per index (PosterPng.FilterRow).</summary>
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
    }
}
