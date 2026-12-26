// ExportBench.cs - r9 export hitch (docs research 1.1 R9-EXPORT-HITCH-REPORT): the picture export's thread split and PNG writer on the
// host. The game runs PanoramaPlan's stages on its own export threads: the single steps on one thread, every row pass split row by row
// over a few threads (row i on thread i % n). The PNG writer reads the scanlines a 2 MB chunk at a time (PosterPng.Zlib / Png).
// - PT-13 the streamed writer gives the bytes of the 1.1 one-shot writer (RefEncode below: the T346 code, kept here as the reference).
// - PT-14 the plan on one thread and on four threads paints the same image and the same overlay (a 768 x 480 view of the scene); the four
//   thread run gives its buffers back after their last stage (PanoramaPlan.ReleaseAfter), as the game's export threads do.
// - PT-15 the export's peak native memory at poster size (with and without labels): every buffer at its high-water count (the game sizes a
//   Resize exactly, PanoramaSystem PanoList), measured after each stage, the canvas from paper on, the scanlines and deflate after. Under
//   PosterRules.ExportPeakBudgetMb. Also prints the buffers one by one and the 1.1 peak (power-of-two capacities, nothing released early).
// - --bench-export: the poster at full size, one thread against four (per stage), and the writer's time and managed allocation.
// - PT-17 (r10, --bench-export, info only): eight rounds of the export's process pattern (its peak native blocks, its eight threads) and
//   the private bytes after each round (the OS side of test slot 4's private bytes rise).
// Managed code on .NET 8 (the game runs the same functions under Burst): the times are relative, not the game's.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Threading;
using SkiResortMod.Systems;
using Unity.Mathematics;
using HWork = SkiResortMod.Systems.PanoramaWork<PanoramaBatch.HFloats, PanoramaBatch.HColors, PanoramaBatch.HItems<SkiResortMod.Systems.PanoTree>,
    PanoramaBatch.HItems<SkiResortMod.Systems.PanoItem>, PanoramaBatch.HItems<SkiResortMod.Systems.PanoContent>,
    PanoramaBatch.HItems<SkiResortMod.Systems.PanoTrail>, PanoramaBatch.HItems<SkiResortMod.Systems.PanoLift>,
    PanoramaBatch.HItems<SkiResortMod.Systems.PanoBuilding>, PanoramaBatch.HItems<SkiResortMod.Systems.PanoStation>,
    PanoramaBatch.HItems<Unity.Mathematics.float2>>;

namespace PanoramaBatch
{
    internal static class ExportBench
    {
        /// <summary>The 1.1 T346 writer (PosterPng.Encode before r9): parts copied out, one MemoryStream for the zlib stream, one for the
        /// file. PT-13's reference: the streamed writer must give these bytes.</summary>
        public static byte[] RefEncode(byte[] raw, int rawLen, int w, int h, int partBytes)
        {
            var parts = new List<byte[]>();
            for (int at = 0; at < rawLen; at += partBytes)
            {
                var p = new byte[Math.Min(partBytes, rawLen - at)];
                Array.Copy(raw, at, p, 0, p.Length);
                parts.Add(p);
            }
            uint s1 = 1, s2 = 0;
            var z = new MemoryStream();
            z.WriteByte(0x78);
            z.WriteByte(0x9C);
            using (var d = new DeflateStream(z, CompressionLevel.Optimal, true))
                foreach (byte[] p in parts)
                {
                    d.Write(p, 0, p.Length);
                    for (int i = 0; i < p.Length;)
                    {
                        int end = Math.Min(p.Length, i + 5552);
                        for (; i < end; i++)
                        {
                            s1 += p[i];
                            s2 += s1;
                        }
                        s1 %= 65521;
                        s2 %= 65521;
                    }
                }
            uint adler = (s2 << 16) | s1;
            z.Write(new[] { (byte)(adler >> 24), (byte)(adler >> 16), (byte)(adler >> 8), (byte)adler }, 0, 4);
            var png = new MemoryStream();
            png.Write(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }, 0, 8);
            var ihdr = new byte[13];
            Be(ihdr, 0, (uint)w);
            Be(ihdr, 4, (uint)h);
            ihdr[8] = 8;
            ihdr[9] = 2;
            Chunk(png, "IHDR", ihdr, 13);
            Chunk(png, "IDAT", z.GetBuffer(), (int)z.Length);
            Chunk(png, "IEND", null, 0);
            return png.ToArray();
        }

        private static void Be(byte[] b, int at, uint v)
        {
            b[at] = (byte)(v >> 24);
            b[at + 1] = (byte)(v >> 16);
            b[at + 2] = (byte)(v >> 8);
            b[at + 3] = (byte)v;
        }

        private static uint[] s_Crc;

        private static uint Crc(uint c, byte[] b, int start, int count)
        {
            if (s_Crc == null)
            {
                var t = new uint[256];
                for (uint n = 0; n < 256; n++)
                {
                    uint k = n;
                    for (int j = 0; j < 8; j++)
                        k = (k & 1) != 0 ? 0xEDB88320u ^ (k >> 1) : k >> 1;
                    t[n] = k;
                }
                s_Crc = t;
            }
            for (int i = start; i < start + count; i++)
                c = s_Crc[(c ^ b[i]) & 0xFF] ^ (c >> 8);
            return c;
        }

        private static void Chunk(Stream s, string type, byte[] data, int count)
        {
            var head = new byte[8];
            Be(head, 0, (uint)count);
            for (int i = 0; i < 4; i++)
                head[4 + i] = (byte)type[i];
            s.Write(head, 0, 8);
            uint crc = Crc(0xFFFFFFFFu, head, 4, 4);
            if (count > 0)
            {
                s.Write(data, 0, count);
                crc = Crc(crc, data, 0, count);
            }
            var tail = new byte[4];
            Be(tail, 0, crc ^ 0xFFFFFFFFu);
            s.Write(tail, 0, 4);
        }

        // ---- the plan on n threads (PanoramaSystem.Export's PaintThread and RunRows, over the host's arrays) -------------------------------

        /// <summary>PanoramaPlan's stages over w: single steps on this thread, each row pass on <paramref name="threads"/> threads (row i
        /// on thread i % n), up to stage <paramref name="stop"/> (a picture dropped there). Returns the ms per stage.</summary>
        public static double[] Paint(ref HWork w, float az, int width, int height, int threads, out PanoramaState st, bool release = false,
            List<Dictionary<string, long>> held = null, int stop = int.MaxValue, float bottom = 0f)
        {
            var ms = new double[PanoramaPlan.Kind.Length];
            st = new PanoramaState { Framing = Renderer.Framing, Style = Renderer.Look, AzDeg = az, Width = width, Height = height, Bottom = bottom };
            for (int s = 0; s < PanoramaPlan.Kind.Length; s++)
            {
                var sw = Stopwatch.StartNew();
                int id = PanoramaPlan.Id[s];
                if (PanoramaPlan.Kind[s] == PanoramaPlan.Single)
                    PanoramaPlan.StepOf(ref w, ref st, id);
                else
                {
                    int count = PanoramaPlan.RowCount(id, width, height, w.InTrees.Count);
                    HWork shared = w;
                    PanoramaState copy = st;
                    var crew = new Thread[threads - 1];
                    Exception error = null;
                    for (int k = 1; k < threads; k++)
                    {
                        int p = k;
                        crew[k - 1] = new Thread(() =>
                        {
                            try
                            {
                                Rows(shared, copy, id, p, threads, count);
                            }
                            catch (Exception e)
                            {
                                error = e;   // a released buffer read by a later stage throws here (the run fails)
                            }
                        });
                        crew[k - 1].Start();
                    }
                    Rows(shared, copy, id, 0, threads, count);
                    foreach (Thread t in crew)
                        t.Join();
                    if (error != null)
                        throw new InvalidOperationException($"stage {PanoramaPlan.Name[s]}: {error.Message}", error);
                }
                ms[s] = sw.Elapsed.TotalMilliseconds;
                held?.Add(Held(w));
                if (release)
                    PanoramaPlan.ReleaseAfter(ref w, s);
                if (s >= stop || id == PanoramaPlan.StepPrepare && st.Ok == 0)
                    break;
            }
            return ms;
        }

        /// <summary>Each buffer's bytes at its high-water count (the game's exact allocation; the record lists at their element size).</summary>
        public static Dictionary<string, long> Held(HWork w)
        {
            var d = new Dictionary<string, long>();
            object boxed = w;
            foreach (var f in typeof(HWork).GetFields())
            {
                object v = f.GetValue(boxed);
                if (f.Name == "F")
                {
                    d["F.M (heights)"] = ((HFloats)v.GetType().GetField("M").GetValue(v)).G.High * 4L;
                    d["F.B (backdrop heights)"] = ((HFloats)v.GetType().GetField("B").GetValue(v)).G.High * 4L;
                    d["F.WM + F.WB + F.WS (water)"] = (((HFloats)v.GetType().GetField("WM").GetValue(v)).G.High + ((HFloats)v.GetType().GetField("WB").GetValue(v)).G.High +
                        ((HFloats)v.GetType().GetField("WS").GetValue(v)).G.High) * 4L;
                    continue;
                }
                object g = v?.GetType().GetField("G")?.GetValue(v);
                if (g == null)
                    continue;
                int high = (int)g.GetType().GetField("High").GetValue(g);
                Type el = g.GetType().GetGenericArguments()[0];
                d[f.Name] = (long)high * System.Runtime.InteropServices.Marshal.SizeOf(el);
            }
            return d;
        }

        /// <summary>The element type of a buffer field (the report's table).</summary>
        private static string ElementOf(string name)
        {
            if (name.StartsWith("F.", StringComparison.Ordinal))
                return "float";
            Type t = typeof(HWork).GetField(name).FieldType;
            if (t == typeof(HFloats))
                return "float";
            if (t == typeof(HColors))
                return "float3";
            return t.GetGenericArguments()[0].Name;
        }

        private static long Pow2Bytes(long bytes, int el)
        {
            long n = Math.Max(bytes / el, 64 / el), c = 1;
            while (c < n)
                c <<= 1;
            return bytes == 0 ? 0 : c * el;
        }

        private static int ElementBytes(string name)
        {
            string e = ElementOf(name);
            if (e == "float")
                return 4;
            if (e == "float3")
                return 12;
            return System.Runtime.InteropServices.Marshal.SizeOf(typeof(HWork).GetField(name).FieldType.GetGenericArguments()[0]);
        }

        /// <summary>PT-15: the export's peak native memory at poster size, with and without labels (see the file header).</summary>
        public static void MemoryTests(Scene scene, Action<bool, string, string> check, Action<string> info)
        {
            float az = Poster.GameAzimuth(scene);
            int bandH = PosterRules.BandHeight(Poster.FactsOf(scene, Field.Of(scene.Main, scene.Back), out _, out _));
            foreach (bool labels in new[] { true, false })
            {
                PosterRules.Size size = PosterRules.SizeOf(PosterRules.SizePoster, 2560, 1440, labels, bandH);
                HWork w = Parity.Work(scene);
                var held = new List<Dictionary<string, long>>();
                Paint(ref w, az, size.W, size.PaintH, 4, out PanoramaState st, true, held);
                long canvas = (long)size.W * size.H * 4, raw = (long)size.H * PosterPng.RowBytes(size.W), z = raw + (raw >> 10) + 4096;
                long peak = 0, before = 0;
                string peakAt = "";
                var high = new Dictionary<string, long>();
                var first = new Dictionary<string, int>();
                var last = new Dictionary<string, int>();
                for (int s = 0; s < held.Count; s++)
                {
                    long sum = s >= PanoramaPlan.StagePaper ? canvas : 0;
                    foreach (var kv in held[s])
                    {
                        sum += kv.Value;
                        if (kv.Value > 0 && !first.ContainsKey(kv.Key))
                            first[kv.Key] = s;
                        if (kv.Value > 0)
                            last[kv.Key] = s;
                        high[kv.Key] = Math.Max(high.TryGetValue(kv.Key, out long h0) ? h0 : 0, kv.Value);
                    }
                    if (sum > peak)
                    {
                        peak = sum;
                        peakAt = PanoramaPlan.Name[s];
                    }
                }
                // after the paint: the canvas and the scanlines (lettering), then the scanlines and the deflate buffer (the canvas freed)
                if (canvas + raw > peak) { peak = canvas + raw; peakAt = "letters"; }
                if (raw + z > peak) { peak = raw + z; peakAt = "deflate"; }
                // 1.1: power-of-two capacities, the canvas from the start, every buffer held to the end
                foreach (var kv in high)
                    before += Pow2Bytes(kv.Value, ElementBytes(kv.Key));
                before += canvas;
                const double mb = 1048576.0;
                var line = new System.Text.StringBuilder($"PT-15 buffers {size.W} x {size.PaintH} painting ({(labels ? "labels" : "no labels")}), MB at the high-water count, held from stage to release:");
                var names = new List<string>(high.Keys);
                names.Sort((a, b) => high[b].CompareTo(high[a]));
                foreach (string n in names)
                {
                    if (high[n] < (1 << 20))
                        continue;
                    line.Append($" {n} {ElementOf(n)} {high[n] / mb:F1} ({PanoramaPlan.Name[first[n]]} to {PanoramaPlan.Name[last[n]]});");
                }
                line.Append($" canvas uint {canvas / mb:F1} (paper to scanlines); scanlines byte {raw / mb:F1}; deflate byte {z / mb:F1}");
                info(line.ToString());
                info($"PT-15 per stage MB ({(labels ? "labels" : "no labels")}):" + string.Join(",", PerStage(held, canvas)));
                check(peak / mb <= PosterRules.ExportPeakBudgetMb, "PT-15",
                    $"poster export peak native memory {peak / mb:F0} MB after {peakAt} ({(labels ? "labels" : "no labels")}, {size.W} x {size.PaintH} painting) within the budget {PosterRules.ExportPeakBudgetMb} MB (1.1: {before / mb:F0} MB)");
            }
        }

        private static IEnumerable<string> PerStage(List<Dictionary<string, long>> held, long canvas)
        {
            for (int s = 0; s < held.Count; s++)
            {
                long sum = s >= PanoramaPlan.StagePaper ? canvas : 0;
                foreach (long v in held[s].Values)
                    sum += v;
                yield return $" {PanoramaPlan.Name[s]} {sum / 1048576.0:F0}";
            }
        }

        private static void Rows(HWork w, PanoramaState st, int pass, int k, int n, int count)
        {
            for (int i = k; i < count; i += n)
                PanoramaPlan.RowOf(ref w, st, pass, i);
        }

        /// <summary>PT-14: one thread and four threads paint the same view (pixels and overlay).</summary>
        public static void ThreadTests(Scene scene, Action<bool, string, string> check, Action<string> info)
        {
            const int w = 768, h = 480;
            float az = Poster.GameAzimuth(scene);
            HWork one = Parity.Work(scene), four = Parity.Work(scene);
            double[] a = Paint(ref one, az, w, h, 1, out PanoramaState s1);
            double[] b = Paint(ref four, az, w, h, 4, out PanoramaState s4, true);
            bool same = s1.Ok == 1 && one.Img.Count == four.Img.Count && one.Img.Count == w * h;
            for (int i = 0; same && i < one.Img.Count; i++)
                same = one.Img.Get(i).Equals(four.Img.Get(i));
            bool ov = one.OvLines.Count == four.OvLines.Count && one.OvSpots.Count == four.OvSpots.Count && one.OvPlaces.Count == four.OvPlaces.Count;
            for (int i = 0; ov && i < one.OvPlaces.Count; i++)   // T353b
                ov = one.OvPlaces.Get(i).Equals(four.OvPlaces.Get(i));
            for (int i = 0; ov && i < one.OvLines.Count; i++)
                ov = one.OvLines.Get(i).Equals(four.OvLines.Get(i));
            for (int i = 0; ov && i < one.OvSpots.Count; i++)
                ov = one.OvSpots.Get(i).Equals(four.OvSpots.Get(i));
            check(same, "PT-14", $"the plan on four threads with the early releases paints the one-thread image bit for bit ({w} x {h}, {Sum(a):F0} ms one thread, {Sum(b):F0} ms four)");
            check(ov, "PT-14", $"the same overlay ({one.OvLines.Count} line floats, {one.OvSpots.Count} spot floats, {one.OvPlaces.Count} place floats)");
        }

        private static double Sum(double[] a)
        {
            double s = 0;
            foreach (double v in a)
                s += v;
            return s;
        }

        /// <summary>--bench-export: the poster painting on one and four threads, per stage; then the writer, streamed and the reference.</summary>
        public static void Bench(Scene scene, Action<bool, string, string> check, Action<string> info)
        {
            PosterRules.Size size = PosterRules.SizeOf(PosterRules.SizePoster, 2560, 1440, true, PosterRules.BandHeight(Poster.FactsOf(scene, Field.Of(scene.Main, scene.Back), out _, out _)));
            float az = Poster.GameAzimuth(scene);
            HWork one = Parity.Work(scene), four = Parity.Work(scene);
            double[] a = Paint(ref one, az, size.W, size.PaintH, 1, out _);
            double[] b = Paint(ref four, az, size.W, size.PaintH, 4, out _, true);
            var line = new System.Text.StringBuilder($"bench paint {size.W} x {size.PaintH}, ms one thread / four threads:");
            for (int s = 0; s < a.Length; s++)
                line.Append($" {PanoramaPlan.Name[s]} {a[s]:F0}/{b[s]:F0}");
            line.Append($"; total {Sum(a):F0} / {Sum(b):F0}");
            info(line.ToString());
            bool same = one.Img.Count == four.Img.Count;
            for (int i = 0; same && i < one.Img.Count; i++)
                same = one.Img.Get(i).Equals(four.Img.Get(i));
            check(same, "PT-14", $"bench: the poster painting on four threads is the one-thread painting bit for bit ({one.Img.Count} pixels)");

            // the writer: the painting's scanlines (paper rows only: the bench has no fonts), streamed against the reference
            var canvas = HItems<uint>.New();
            canvas.Resize(size.W * size.H);
            for (int i = 0; i < size.W * size.PaintH; i++)
                canvas.Set(i, TrailMapRules.PackRgba(one.Img.Get(i)));
            for (int i = size.W * size.PaintH; i < size.W * size.H; i++)
                canvas.Set(i, TrailMapRules.PackRgba(PosterRules.Paper));
            var raw = HItems<byte>.New();
            raw.Resize(size.H * PosterPng.RowBytes(size.W));
            var sw = Stopwatch.StartNew();
            for (int y = 0; y < size.H; y++)
                PosterPng.FilterRow(ref canvas, ref raw, size.W, y);
            double filterMs = sw.Elapsed.TotalMilliseconds;
            byte[] chunk = new byte[2 << 20];
            var z = new MemoryStream(raw.Count + (raw.Count >> 10) + 4096);   // the game's native sink: sized once, before the count
            var file = new MemoryStream(raw.Count);
            long alloc0 = GC.GetAllocatedBytesForCurrentThread();
            sw.Restart();
            long zlen = PosterPng.Zlib(new PosterPng.ArraySource(raw.G.A, raw.Count), z, chunk);
            double deflateMs = sw.Elapsed.TotalMilliseconds;
            sw.Restart();
            PosterPng.Png(file, size.W, size.H, new PosterPng.ArraySource(z.GetBuffer(), zlen), chunk);
            double pngMs = sw.Elapsed.TotalMilliseconds;
            long alloc = GC.GetAllocatedBytesForCurrentThread() - alloc0;
            alloc0 = GC.GetAllocatedBytesForCurrentThread();
            sw.Restart();
            byte[] refPng = RefEncode(raw.G.A, raw.Count, size.W, size.H, 2 << 20);
            double refMs = sw.Elapsed.TotalMilliseconds;
            long refAlloc = GC.GetAllocatedBytesForCurrentThread() - alloc0;
            byte[] got = file.ToArray();
            bool eq = got.Length == refPng.Length;
            for (int i = 0; eq && i < got.Length; i++)
                eq = got[i] == refPng[i];
            info($"bench writer {size.W} x {size.H}: scanlines {filterMs:F0} ms one thread; streamed deflate {deflateMs:F0} ms + file bytes {pngMs:F0} ms, " +
                 $"managed allocation {alloc / 1024} KB; the 1.1 writer {refMs:F0} ms, managed allocation {refAlloc / 1048576} MB; file {got.Length / 1024} KB");
            check(eq, "PT-13", "bench: the streamed writer gives the 1.1 writer's bytes at poster size");
            check(alloc < 1 << 20, "PT-13", $"bench: the streamed writer allocates under 1 MB on the managed heap ({alloc / 1024} KB; the 1.1 writer {refAlloc / 1048576} MB)");
            RepeatTest(check, info);
        }

        /// <summary>PT-17 (r10, test slot 4 I: private bytes +18 MB at the first export, +24 MB later, Unity's allocation flat). Eight
        /// rounds of the export's process pattern outside Unity: the native buffers of the poster's peak set (PT-15, labels: 419 MB in 15
        /// blocks), every page touched, freed in the threads' order; the eight BelowNormal threads of one export (paint 1 + 3 helpers, picture
        /// 1 + 3), each touching 256 KB of its stack, started and ended. Info only (it runs no mod code): private bytes after rounds 2-8 against round 1 show whether the
        /// OS gives back thread stacks and large blocks. What this cannot show: the Unity allocator's own pools (the game's [cost] line reports
        /// the Unity reserve for that).</summary>
        private static void RepeatTest(Action<bool, string, string> check, Action<string> info)
        {
            long[] mb = { 100, 33, 33, 33, 33, 33, 33, 33, 33, 11, 5, 4, 4, 4, 4 };   // Img, Depth, Wx, Wz, Wh, LitPx, GPx, CanopyPx, SparsePx, LMain, F.M, the raster
            var after = new List<long>();
            Process self = Process.GetCurrentProcess();
            for (int round = 0; round < 8; round++)
            {
                var blocks = new List<IntPtr>();
                foreach (long m in mb)
                {
                    long n = m << 20;
                    IntPtr p = System.Runtime.InteropServices.Marshal.AllocHGlobal((IntPtr)n);
                    for (long at = 0; at < n; at += 4096)
                        System.Runtime.InteropServices.Marshal.WriteByte(p, (int)at, 1);
                    blocks.Add(p);
                }
                for (int crew = 0; crew < 2; crew++)
                {
                    var threads = new Thread[4];
                    for (int k = 0; k < 4; k++)
                    {
                        threads[k] = new Thread(TouchStack) { IsBackground = true, Priority = ThreadPriority.BelowNormal };
                        threads[k].Start();
                    }
                    foreach (Thread t in threads)
                        t.Join();
                }
                foreach (IntPtr p in blocks)
                    System.Runtime.InteropServices.Marshal.FreeHGlobal(p);
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, true, true);   // the host heap gives back what it can: a steady base
                GC.WaitForPendingFinalizers();
                self.Refresh();
                after.Add(self.PrivateMemorySize64 >> 20);
            }
            long spread = 0;
            for (int r = 1; r < after.Count; r++)
                spread = Math.Max(spread, after[r] - after[0]);   // growth only: the bench's earlier managed arrays may still go back
            info($"PT-17 private MB after each of 8 export-pattern rounds (419 MB of native blocks touched and freed, 8 BelowNormal threads): {string.Join(", ", after)}");
            info($"PT-17 (no check: Windows and .NET, not mod code) private bytes after rounds 2-8 grow {spread} MB over round 1");
        }

        private static void TouchStack()
        {
            Span<byte> s = stackalloc byte[256 * 1024];
            s.Fill(1);
            Thread.Sleep(5);
        }
    }
}
