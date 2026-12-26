// PanoramaSystem.Export - the trail map saved as a PNG in the game's Screenshots folder: Screen (the window's size, the whole mountain) or
// Poster (4096 x 2560: the whole mountain, a small picture per area, the band with stats, key, lifts and trails; a long trail list goes to a
// second file). With names off: the whole mountain with its lines alone.
// Every picture is painted by PanoramaSystem.Paint, one after another, so the memory of only one painting is held at a time. The small
// pictures lie on the painting where it has free ground (PrintSheet.Place), else beside it: the painting is then made again, narrower.
// The last thread puts the sheet together, letters the band, packs the PNG rows (PosterPng) and writes the file.
// Failure frees everything, logs one line and shows the reason in the panel; the hub's pictures are untouched. Nothing touches save data.
// Engine notes: EngineNotes/PanoramaSystem.Export.md

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using Unity.Collections;
using Unity.Mathematics;
using LetterWork = SkiResortMod.Systems.PosterWork<SkiResortMod.Systems.PanoAI<byte>, SkiResortMod.Systems.PanoLI<int>, SkiResortMod.Systems.PanoLF,
    SkiResortMod.Systems.PanoAI<uint>>;

namespace SkiResortMod.Systems
{
    public sealed partial class PanoramaSystem
    {
        // ---- what the hub asks for ----------------------------------------------------------------------------------------------------

        /// <summary>One export: the size choice and every text of the sheet in the player's language (the hub builds it on its trigger frame;
        /// the system only reads it). The picture's own texts are the input's (SetTexts).</summary>
        internal sealed class ExportOrder
        {
            public int Choice = PosterRules.SizePoster;
            public bool Labels = true;
            public int ScreenW, ScreenH;
            /// <summary>The ski area's name in the file name, and the fallback when it has none.</summary>
            public string Area = "", FallbackArea = "Ski area";
            /// <summary>"{NAME} trail map {DATE}" and "{NAME} trail list {DATE}" (LocaleEN TRAIL_MAP_EXPORT_FILE, TRAIL_MAP_EXPORT_FILE_LIST).</summary>
            public string FileTemplate = "", ListTemplate = "";
            /// <summary>The band: the stats, key and lifts, and the trail table. Null without one (Screen, or names off).</summary>
            public PosterRules.Facts Facts;
            public PrintSheet.Facts Trails;
            /// <summary>An area's name, the player's or the automatic one (called on a paint thread: no engine call).</summary>
            public Func<PanoramaAreaMap.Area, string> AreaText = a => a.Name ?? "";
            /// <summary>The Screenshots folder (main thread: Application.persistentDataPath).</summary>
            public string OutFolder = "";
        }

        internal const int ExportIdle = 0, ExportBusy = 1, ExportSaved = 2, ExportFailed = 3;
        /// <summary>The failure kinds the panel words: the folder could not be written, the picture could not be made.</summary>
        internal const int ExportFailFolder = 1, ExportFailOther = 2;

        /// <summary>bindings.ts TRAIL_MAP_EXPORT (idle, saving, saved, failed): the last export of this load.</summary>
        internal int ExportStatus { get; private set; }
        /// <summary>The saved file's name ("" until one is saved) and the trail list's ("" = the list is on the poster).</summary>
        internal string ExportFile { get; private set; } = "";
        internal string ExportTrails { get; private set; } = "";
        internal int ExportFail { get; private set; }
        /// <summary>Bumps when the export's status changed: the hub pushes the binding again.</summary>
        internal int ExportRevision { get; private set; }

        /// <summary>The deflate input chunk (bytes): the PNG writer's part size, so DeflateStream gets the same writes (the same file).
        /// One chunk is reused by every export (s_Chunk).</summary>
        internal const int ExportPartBytes = 2 << 20;

        private enum XStep : byte { Idle, Prefabs, Front, Paint, Sheet }

        private static readonly string[] s_XSteps = { "idle", "prefabs", "front", "paint", "sheet" };

        /// <summary>What the last thread needs beside the pictures, and what it made.</summary>
        private sealed class SheetJob
        {
            public ExportOrder Order;
            public PosterRules.Size Size;
            public int Layout;
            public PosterRules.InsetLayout[] Boxes;
            /// <summary>Per small picture its area's index in the main picture's map.</summary>
            public readonly List<int> Areas = new List<int>();
            public DateTime Day;
            public string Path, ListPath;
            public long Bytes, ZBytes;
        }

        private XStep m_XStep;
        /// <summary>The picture being painted (then the sheet's work, which holds the finished ones as its Parts).</summary>
        private XWork m_XW;
        private readonly List<XWork> m_XDone = new List<XWork>();
        private SheetJob m_XSheet;
        private readonly Input m_XInput = new Input();
        private PanoramaAreaEdits m_XEdits;
        private PanoramaSplit m_XSplit;
        private static byte[] s_Chunk;
        // the [cost] line
        private long m_XStart, m_XLastTick;
        private int m_XStartFrame, m_XGc0;
        private readonly double[] m_XWorstMs = new double[3];
        private readonly string[] m_XWorstAt = new string[3];
        private long m_XManaged0, m_XReserved0, m_XMonoHeap0;
        /// <summary>Exports saved in this process (the log's number).</summary>
        private static int s_XSaved;
        /// <summary>Exports saved in this city. The first may grow the Unity reserve once. A later export that grows it by more than
        /// ExportReserveGrowthMb warns only when the export before it grew it too (PosterRules.ReserveStreak).</summary>
        private int m_XSavedHere, m_XGrowStreak;
        /// <summary>The highest reserve an earlier export of this city ended with. The guard measures a rise above it (PosterRules.ReserveRiseMb):
        /// a leak climbs on every export, a trim and re-reserve does not. A load starts again: a larger city reserves more on its own.</summary>
        private long m_XReserveHigh;
        internal const int ExportReserveGrowthMb = 8;

        internal bool ExportBusyNow => m_XStep != XStep.Idle;

        /// <summary>Starts an export of the input the hub just added (BeginInput ... SetTexts) with the player's area changes. False when one runs
        /// or the system is switched off (the layout guard).</summary>
        internal bool Export(float2 boxMin, float boxSize, PanoramaAreaEdits edits, ExportOrder order)
        {
            if (m_XStep != XStep.Idle || !Enabled || order == null || !(boxSize > 0f) || (m_Next.Trails.Count == 0 && m_Next.Lifts.Count == 0))
                return false;
            m_Next.BoxMin = boxMin;
            m_Next.BoxSize = boxSize;
            m_XInput.CopyFrom(m_Next);
            m_XEdits = CopyOf(edits);
            m_Splits.TryGetValue(m_XInput.Area, out m_XSplit);
            if (order.Choice != PosterRules.SizePoster || !order.Labels)
                order.Facts = null;
            int bandH = order.Facts != null ? PrintSheet.BandHeight(order.Facts, order.Trails) : 0;
            PosterRules.Size size = PosterRules.SizeOf(order.Choice, order.ScreenW, order.ScreenH, order.Facts != null, bandH);
            if (size.Band)
                size.PaintH = size.H - bandH;   // the band holds the trail table: taller than SizeOf's old limit
            m_XSheet = new SheetJob { Order = order, Size = size, Layout = PrintSheet.Over, Boxes = new PosterRules.InsetLayout[PanoramaParts.MaxParts], Day = DateTime.Now };
            m_XStart = Stopwatch.GetTimestamp();
            m_XLastTick = 0;
            m_XStartFrame = UnityEngine.Time.frameCount;
            Array.Clear(m_XWorstMs, 0, m_XWorstMs.Length);
            for (int i = 0; i < m_XWorstAt.Length; i++)
                m_XWorstAt[i] = "";
            m_XGc0 = GC.CollectionCount(0);
            m_XReserved0 = UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong();
            m_XMonoHeap0 = UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong();
            m_XManaged0 = GC.GetTotalMemory(false);
            ExportStatus = ExportBusy;
            ExportFile = ExportTrails = "";
            ExportFail = 0;
            ExportRevision++;
            m_XStep = XStep.Prefabs;
            return true;
        }

        // ---- the steps (main thread) ----------------------------------------------------------------------------------------------------

        /// <summary>One step of the export in flight (OnUpdate, every frame while one runs).</summary>
        private void ExportStep()
        {
            if (m_XStep == XStep.Idle)
                return;
            long t0 = Stopwatch.GetTimestamp();
            if (m_XLastTick != 0)
                RecordFrame(SkiFrameCost.TicksMs(t0 - m_XLastTick));
            m_XLastTick = t0;
            XStep step = m_XStep;
            try
            {
                switch (step)
                {
                    case XStep.Prefabs:
                        if (!m_PrefabsRead)
                            ReadPrefabs();   // once per load (the hub's first picture does the same on its own frame)
                        else
                            StartMain();
                        break;
                    case XStep.Front:
                        if (!FrontStep(m_XW))
                            break;
                        XWork x = m_XW;
                        StartThread(x, () => PaintThread(x, PaintThreads), "poster");
                        m_XStep = XStep.Paint;
                        break;
                    case XStep.Paint:
                        if (Volatile.Read(ref m_XW.Owner) == 0)
                            PictureDone(m_XW);
                        break;
                    case XStep.Sheet:
                        if (Volatile.Read(ref m_XW.Owner) == 0)
                            SheetDone(m_XW);
                        break;
                }
            }
            catch (Exception e)
            {
                FailExport($"EXCEPTION in step {step}: {e.GetType().Name}: {e.Message}", ExportFailOther);
                Mod.Log.Error($"!!! {Tag} [export] stack (logged once per export):\n{e}");
            }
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
            m_XWorstAt[at] = s_XSteps[(int)m_XStep] + (stage >= 0 ? "/" + s_XStageNames[stage] : "");
        }

        /// <summary>The whole mountain. On a poster its thread also finds the places of the small pictures: their number is known with the areas,
        /// their room with the lines.</summary>
        private void StartMain()
        {
            SheetJob sheet = m_XSheet;
            ExportOrder o = sheet.Order;
            bool band = sheet.Size.Band;
            long t0 = Stopwatch.GetTimestamp();
            int w = PrintSheet.MainW(sheet.Layout, sheet.Areas.Count, sheet.Size.W);
            XWork x = NewPicture(band ? "poster" : o.Choice == PosterRules.SizePoster ? "large picture" : "screen picture", m_XInput, GeoKey(m_XInput), m_XEdits, m_XSplit, WholeId, w, sheet.Size.PaintH);
            x.Labels = o.Labels;
            x.Plate = x.Compass = true;
            x.PlateAlways = !band;
            if (band)
                x.Keep = (work, taken) => KeepOnSheet(work, taken, sheet);
            x.Main("buffers", t0);
            m_XW = x;
            m_XStep = XStep.Front;
        }

        /// <summary>The boxes no name of the main picture may cover: the neatline's edge and the small pictures on the painting. Null when these
        /// find no free ground (the paint thread).</summary>
        private static List<float4> KeepOnSheet(XWork x, List<float4> taken, SheetJob sheet)
        {
            var keep = new List<float4>();
            var edge = new List<float>();
            PosterRules.Neatline(new List<float>(), edge, new PosterRules.Size { W = x.W, PaintH = x.PaintH, H = sheet.Size.H });
            for (int i = 0; i + 3 < edge.Count; i += 4)
                keep.Add(new float4(edge[i], edge[i + 1], edge[i + 2], edge[i + 3]));
            sheet.Areas.Clear();
            for (int a = 0; x.Map.Shown > 1 && a < x.Map.Areas.Count; a++)
                if (x.Map.Areas[a].Ends > 0 && !x.Map.Areas[a].PictureOff)
                    sheet.Areas.Add(a);
            int n = sheet.Areas.Count;
            if (n == 0)
                return keep;
            if (sheet.Layout == PrintSheet.Over)
            {
                if (!PrintSheet.Place(x.W, x.PaintH, n, x.Lines, x.Ground, PrintScene.Icons(x.Places, x.W, x.PaintH), taken, sheet.Boxes))
                    return null;
                for (int i = 0; i < n; i++)
                    keep.Add(new float4(sheet.Boxes[i].X, sheet.Boxes[i].Y, sheet.Boxes[i].W, sheet.Boxes[i].H));
            }
            else
                for (int i = 0; i < n; i++)
                    sheet.Boxes[i] = PrintSheet.Column(sheet.Size.W, x.PaintH, n, i);
            int2 small = PrintSheet.LocatorSize(sheet.Boxes[0].PicW, x.W / (float)x.PaintH);
            x.ThumbW = small.x;
            x.ThumbH = small.y;
            return keep;
        }

        private void PictureDone(XWork x)
        {
            if (x.Split != null)
                m_XSplit = m_Splits[x.In.Area] = x.Split;
            if (x.Error != null)
                throw new InvalidOperationException($"{x.What} failed in {s_XStageNames[math.clamp(x.FailStage, 0, XStageCount - 1)]}: {x.Error.GetType().Name}: {x.Error.Message}", x.Error);
            if (x.Empty)
            {
                FailExport("the scene has no content to paint", ExportFailOther);
                return;
            }
            if (x.FontsFailed)
            {
                FailExport($"the game's fonts could not be read from {Mod.ScrubUserPath(FontFolder())}", ExportFailOther);
                return;
            }
            if (x.NoRoom)
            {
                m_XSheet.Layout = PrintSheet.Beside;
                m_XW = null;
                Drop(x, false);
                StartMain();
                return;
            }
            Mod.Log.Info(PictureCost(x, ""));
            m_XDone.Add(x);
            m_XW = null;
            SheetJob sheet = m_XSheet;
            if (m_XDone.Count <= sheet.Areas.Count)
            {
                XWork main = m_XDone[0];
                PosterRules.InsetLayout box = sheet.Boxes[m_XDone.Count - 1];
                int id = main.Map.Areas[sheet.Areas[m_XDone.Count - 1]].Id;
                XWork s = NewPicture("poster, area " + id, m_XInput, main.Geo, CopyOf(m_XEdits), m_XSplit, id, box.PicW, box.PicH);
                s.Share = PrintRules.PosterShare * PrintSheet.SmallType;
                s.TypeH = main.PaintH;
                float aspect = main.W / (float)main.PaintH;
                s.Keep = (work, taken) => new List<float4> { PrintSheet.LocatorBox(work.W, work.PaintH, aspect, work.Lines) };
                m_XW = s;
                m_XStep = XStep.Front;
                return;
            }
            var all = new XWork { What = "sheet", W = sheet.Size.W, H = sheet.Size.H, PaintH = sheet.Size.PaintH, Look = x.Look, Fonts = Fonts(m_XInput), Labels = sheet.Order.Labels, StartFrame = m_XStartFrame };
            all.Managed = new NativeArray<int>(XJobCount, Allocator.Persistent);
            all.Direct = x.Direct;
            all.Refusal = x.Refusal;
            all.Parts.AddRange(m_XDone);
            m_XDone.Clear();
            m_XW = all;
            StartThread(all, () => SheetThread(all, sheet, PaintThreads), "sheet");
            m_XStep = XStep.Sheet;
        }

        private void SheetDone(XWork x)
        {
            SheetJob s = m_XSheet;
            if (x.Error != null || x.FontsFailed || s.Path == null)
            {
                Exception e = x.Error;
                bool folder = e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException;
                FailExport(folder ? $"the picture could not be written to {Mod.ScrubUserPath(s.Order.OutFolder)} ({e.GetType().Name}: {e.Message})"
                    : e != null ? $"the sheet failed in {s_XStageNames[math.clamp(x.FailStage, 0, XStageCount - 1)]} ({e.GetType().Name}: {e.Message})"
                    : x.FontsFailed ? "the game's fonts did not open" : "the sheet's thread stopped before the file was written", folder ? ExportFailFolder : ExportFailOther);
                return;
            }
            ExportFile = Path.GetFileName(s.Path);
            ExportTrails = s.ListPath != null ? Path.GetFileName(s.ListPath) : "";
            ExportStatus = ExportSaved;
            ExportRevision++;
            m_XStep = XStep.Idle;
            m_XW = null;
            m_XSheet = null;
            m_XSplit = null;
            long reserved = UnityEngine.Profiling.Profiler.GetTotalReservedMemoryLong(), monoHeap = UnityEngine.Profiling.Profiler.GetMonoHeapSizeLong();
            s_XSaved++;
            m_XSavedHere++;
            Mod.Log.Info(CostLine(x, s, reserved, monoHeap));
            double grewMb = PosterRules.ReserveRiseMb(reserved, m_XReserveHigh);
            m_XReserveHigh = math.max(m_XReserveHigh, reserved);
            m_XGrowStreak = PosterRules.ReserveStreak(m_XSavedHere, grewMb, m_XGrowStreak, ExportReserveGrowthMb);
            if (PosterRules.ReserveWarn(m_XGrowStreak))
                Mod.Log.Warn(FormattableString.Invariant(
                    $"{Tag} [export] Unity reserved memory ended {grewMb:F0} MB above the highest end of this city's exports before (export {m_XSavedHere} of this load), {m_XGrowStreak} exports in a row (a leak climbs on every export; limit {ExportReserveGrowthMb} MB). Native buffers left: {x.Held}"));
        }

        /// <summary>The [cost] [export] line: the file, the sheet's thread, the export's three worst frames with what ran then, the GC and the buffers
        /// left. The paintings have a line each.</summary>
        private string CostLine(XWork x, SheetJob s, long reserved, long monoHeap)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(FormattableString.Invariant($"{Tag} [cost] [export] saved {Mod.ScrubUserPath(s.Path)} ({s.Bytes / 1024} KB): {x.W} x {x.H}, painting {x.PaintH} high, "));
            sb.Append(s.Areas.Count == 0 ? "no small pictures" : FormattableString.Invariant($"{s.Areas.Count} small pictures {(s.Layout == PrintSheet.Over ? "on" : "beside")} the painting"));
            sb.Append(s.ListPath != null ? ", the trail list in a second file" : "").Append("; worker ms: ");
            for (int k = XSheet; k <= XFree; k++)
                sb.Append(k > XSheet ? ", " : "").Append(s_XStageNames[k]).Append(' ').Append(x.StageMs[k].ToString("F0", System.Globalization.CultureInfo.InvariantCulture));
            sb.Append(FormattableString.Invariant($"; wall {SkiFrameCost.Ms(m_XStart):F0} ms over {UnityEngine.Time.frameCount - m_XStartFrame} frame(s); worst frames: "));
            for (int k = 0; k < m_XWorstMs.Length; k++)
                if (m_XWorstMs[k] > 0.0)
                    sb.Append(k > 0 ? ", " : "").Append(FormattableString.Invariant($"{m_XWorstMs[k]:F1} ms ({m_XWorstAt[k]})"));
            const double mb = 1048576.0;
            sb.Append(FormattableString.Invariant($"; GC collections {GC.CollectionCount(0) - m_XGc0}, managed {m_XManaged0 / mb:F0} -> {GC.GetTotalMemory(false) / mb:F0} MB; "));
            sb.Append(FormattableString.Invariant($"peak native of the sheet {x.PeakBytes / mb:F0} MB (after {x.PeakAt}), native buffers left {x.Held}; "));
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

        /// <summary>Stops the export in flight (a load, the system's end, a failure).</summary>
        private void CancelExport()
        {
            Drop(m_XW, true);
            m_XW = null;
            foreach (XWork done in m_XDone)
                Drop(done, true);
            m_XDone.Clear();
            m_XSheet = null;
            m_XSplit = null;
            m_XStep = XStep.Idle;
        }

        /// <summary>The game's end: the export stopped, and the threads of the export and of the hub's picture waited for.</summary>
        private void EndExport(XWork hub, XWork mountain)
        {
            XWork x = m_XW;
            CancelExport();
            WaitFor(x, hub, mountain);
        }

        // ---- the sheet's thread ---------------------------------------------------------------------------------------------------------

        /// <summary>The paintings and the band on one canvas, then the file; a long trail list on a sheet of its own.</summary>
        private static void SheetThread(XWork x, SheetJob s, int threads)
        {
            Crew crew = null;
            byte[] chunk = null;
            bool done = false;
            try
            {
                x.Stage = XSheet;
                long t0 = Stopwatch.GetTimestamp();
                x.Burst = x.Direct ? 1 : 0;
                chunk = Interlocked.Exchange(ref s_Chunk, null) ?? new byte[ExportPartBytes];
                crew = new Crew(threads);
                x.Threads = crew.Size;
                ExportOrder o = s.Order;
                bool band = s.Size.Band;
                if (band)
                    Compose(x, s);
                else
                {
                    x.Canvas = x.Parts[0].Canvas;   // one picture is the whole sheet
                    x.Parts[0].Canvas = default;
                }
                x.StageMs[XSheet] = SkiFrameCost.Ms(t0);
                if (x.Cancel || x.FontsFailed)
                    return;
                WriteFile(x, s, crew, o.FileTemplate, chunk, out string path);
                if (band && !x.Cancel && PrintSheet.OwnSheet(o.Trails.Trails.Count))
                {
                    x.Stage = XSheet;
                    t0 = Stopwatch.GetTimestamp();
                    var cmd = new List<float>();
                    var strings = new List<string>();
                    PrintSheet.TrailSheet(o.Facts, o.Trails, x.W, x.H, strings, cmd);
                    PosterRules.Neatline(cmd, new List<float>(), new PosterRules.Size { W = x.W, PaintH = x.H, H = x.H });
                    x.Canvas = new NativeArray<uint>(x.W * x.H, Allocator.Persistent);
                    Letter(x, strings, cmd, x.H, 0);
                    x.StageMs[XSheet] += SkiFrameCost.Ms(t0);
                    WriteFile(x, s, crew, o.ListTemplate, chunk, out s.ListPath);
                }
                s.Path = path;
                done = path != null;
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
                x.ReadManaged();   // before FreeAll frees the flags
                x.Stage = XFree;
                long t1 = Stopwatch.GetTimestamp();
                x.FreeAll();   // saved, failed or canceled: nothing stays (the main thread only reads the results)
                if (done)
                    x.StageMs[XFree] = SkiFrameCost.Ms(t1);
                HandBack(x);
            }
        }

        private static void Compose(XWork x, SheetJob s)
        {
            XWork main = x.Parts[0];
            uint paper = TrailMapRules.PackRgba(x.Look.Paper);
            x.Canvas = new NativeArray<uint>(x.W * x.H, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            for (int i = 0; i < x.W; i++)
                x.Canvas[i] = paper;
            for (int y = 1; y < x.PaintH; y++)
                NativeArray<uint>.Copy(x.Canvas, 0, x.Canvas, y * x.W, x.W);
            Blit(main.Canvas, main.W, main.PaintH, x.Canvas, x.W, 0, 0);
            x.Note("sheet");
            main.Canvas.Dispose();
            var cmd = new List<float>();
            var strings = new List<string>();
            int drawn = main.DrawnMask;
            for (int i = 0; i < s.Areas.Count && !x.Cancel; i++)
            {
                XWork p = x.Parts[1 + i];
                PosterRules.InsetLayout box = s.Boxes[i];
                int area = s.Areas[i], left = (int)box.PicX, top = (int)box.PicY;
                Blit(p.Canvas, p.W, p.PaintH, x.Canvas, x.W, left, top);
                p.Canvas.Dispose();
                drawn |= p.DrawnMask;
                float4 at = PrintSheet.LocatorBox(p.W, p.PaintH, main.W / (float)main.PaintH, p.Lines) + new float4(left, top, 0f, 0f);
                Blit(main.Thumb, main.ThumbW, main.ThumbH, x.Canvas, x.W, (int)at.x, (int)at.y);
                PosterRules.DrawInset(cmd, strings, box, s.Order.AreaText(main.Map.Areas[area]), new float2(-1f));
                PrintSheet.Locator(cmd, at, main.Lines, t => main.Map.Trail[t] == area, l => main.Map.LiftBase[l] == area || main.Map.LiftTop[l] == area, box.K);
            }
            PrintSheet.Band(s.Order.Facts, s.Order.Trails, x.W, x.PaintH, x.H, !main.Titled, strings, cmd);
            PosterRules.Neatline(cmd, new List<float>(), s.Size);
            Letter(x, strings, cmd, x.PaintH, drawn);
        }

        private static void Blit(NativeArray<uint> from, int w, int h, NativeArray<uint> to, int toW, int left, int top)
        {
            for (int y = 0; y < h; y++)
                NativeArray<uint>.Copy(from, y * w, to, (top + y) * toW + left, w);
        }

        /// <summary>The sheet's own type and frames over the canvas; the key names the pictograms the pictures drew.</summary>
        private static void Letter(XWork x, List<string> strings, List<float> cmd, int paintH, int drawn)
        {
            FontBlob fonts = FontsOf(x);
            if (fonts == null)
                return;
            x.Lists = new ListSet();
            LetterWork t = LettersOf(x, fonts, strings, cmd, new List<float>(), PosterRules.LetteringOf(paintH), paintH);
            t.DrawnBefore = drawn;
            Go(x, new LetterJob { P = t, Paper = TrailMapRules.PackRgba(x.Look.Paper), Managed = x.Managed });
            x.FontsFailed |= t.Out.L.Length < 4 || t.Out.L[3] == 0;
            x.Note("sheet type");
            x.FreeLettering();
        }

        /// <summary>The canvas as a PNG file; the canvas, the rows and the packed data are freed as soon as each was read.</summary>
        private static void WriteFile(XWork x, SheetJob s, Crew crew, string template, byte[] chunk, out string path)
        {
            path = null;
            x.Stage = XScanlines;
            long t0 = Stopwatch.GetTimestamp();
            x.Raw = new NativeArray<byte>(x.H * PosterPng.RowBytes(x.W), Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            x.Note("scanlines");
            RunRows(crew, x, default, XPassFilter, x.H);
            x.StageMs[XScanlines] += SkiFrameCost.Ms(t0);
            x.Stage = XFreeCanvas;
            t0 = Stopwatch.GetTimestamp();
            x.Canvas.Dispose();
            x.StageMs[XFreeCanvas] += SkiFrameCost.Ms(t0);
            if (x.Cancel)
                return;
            x.Stage = XDeflate;
            t0 = Stopwatch.GetTimestamp();
            long rawLen = x.Raw.Length;
            // deflate's worst case is a few bytes per 16 KB over the input (stored blocks): this bound is far above it
            x.Z = new NativeArray<byte>((int)(rawLen + (rawLen >> 10) + 4096), Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            s.ZBytes = PosterPng.Zlib(new NativeSource(x.Raw, rawLen), new NativeSink(x.Z), chunk);
            x.Note("deflate");
            x.Raw.Dispose();
            x.StageMs[XDeflate] += SkiFrameCost.Ms(t0);
            if (x.Cancel)
                return;
            x.Stage = XFile;
            t0 = Stopwatch.GetTimestamp();
            var zlib = new NativeSource(x.Z, s.ZBytes);
            path = PosterPng.Write(s.Order.OutFolder, k => PosterRules.FileName(template, s.Order.Area, s.Day, k, s.Order.FallbackArea), f =>
            {
                PosterPng.Png(f, x.W, x.H, zlib, chunk);
                s.Bytes += f.Position;
            });
            x.Z.Dispose();
            x.StageMs[XFile] += SkiFrameCost.Ms(t0);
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
    }
}
