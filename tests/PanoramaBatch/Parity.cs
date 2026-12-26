// Parity.cs - PB-P1: the shared pass port (mod/SkiResortMod/Systems/PanoramaPasses.cs, what the game's Burst jobs run) against this
// host's own orchestration (Render.cs Renderer.Render, Labels.BakeLines). Both paint the same scene and view; the bytes must be equal.
// The pass order below is the game's job chain (PanoramaSystem), one call per job, each parallel job's index loop run in order here.
// Also prints the per-stage host timings of the port at the size the game builds (managed, one thread: an upper bound for the jobs).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    /// <summary>A growable host buffer (the NativeList twin). High: the largest count it held since it was made or released (the game sizes a
    /// Resize exactly, so High is the game's allocation; PT-15). Release: a later read throws (a release table that frees too early fails the
    /// run). The game's lists check nothing and grow over used memory, so this one is stricter: an index outside the count throws, and a
    /// new element holds NaN / -1 until it is written, never a quiet zero or the value from before.</summary>
    internal sealed class Grow<T> where T : struct
    {
        public T[] A = new T[16];
        public int N, High;

        public T this[int i]
        {
            get => (uint)i < (uint)N ? A[i] : throw Outside(i);
            set
            {
                if ((uint)i >= (uint)N)
                    throw Outside(i);
                A[i] = value;
            }
        }

        private Exception Outside(int i) => new IndexOutOfRangeException($"index {i} of a list of {N} {typeof(T).Name}");

        public void Resize(int n)
        {
            Ensure(n);
            if (n > N)
                MemoryMarshal.AsBytes(A.AsSpan(N, n - N)).Fill(0xFF);
            N = n;
        }

        public void Ensure(int n)
        {
            if (n > High)
                High = n;
            if (A.Length < n)
                Array.Resize(ref A, math.max(n, A.Length * 2));
        }

        public void Release()
        {
            A = Array.Empty<T>();
            N = 0;
            High = 0;
        }
    }

    internal struct HFloats : PanoramaPasses.IFloats
    {
        public Grow<float> G;
        public static HFloats New() => new HFloats { G = new Grow<float>() };
        public float Get(int i)
        {
            float v = G[i];
            return BitConverter.SingleToInt32Bits(v) != -1 ? v : throw new InvalidOperationException($"element {i} of {G.N} is read before it is written");
        }
        public void Set(int i, float v) => G[i] = v;
        public int Count => G.N;
        public void Add(float v)
        {
            G.Ensure(G.N + 1);
            G.A[G.N++] = v;
        }
        public void Clear() => G.N = 0;
        public void Resize(int n) => G.Resize(n);

        public void Release() => G.Release();

        /// <summary>n zeros (a line mask of this host: its strokes read before they write).</summary>
        public void Zero(int n)
        {
            G.Resize(n);
            Array.Clear(G.A, 0, n);
        }
    }

    internal struct HItems<T> : PanoramaPasses.IItems<T> where T : struct
    {
        public Grow<T> G;
        public static HItems<T> New() => new HItems<T> { G = new Grow<T>() };
        public T Get(int i) => G[i];
        public void Set(int i, T v) => G[i] = v;
        public int Count => G.N;
        public void Add(T v)
        {
            G.Ensure(G.N + 1);
            G.A[G.N++] = v;
        }
        public void Clear() => G.N = 0;
        public void Resize(int n) => G.Resize(n);

        public void Release() => G.Release();
    }

    internal struct HColors : PanoramaPasses.IColors
    {
        public Grow<float3> G;
        public float3 Get(int i) => G[i];
        public void Set(int i, float3 c) => G[i] = c;
        public int Count => G.N;
        public void Resize(int n) => G.Resize(n);

        public void Release() => G.Release();
    }

    internal static class Parity
    {
        public static double[] LastMs = new double[0];
        public static readonly string[] StageNames = { "prepare", "raster", "suppress", "prepare2", "frame", "march", "light", "skyline+shade", "ridges+swath+mass", "strokes", "lines", "paper", "overlay" };

        /// <summary>The port's work for a scene: inputs from the scene (the game's snapshot job fills the same records).</summary>
        public static PanoramaWork<HFloats, HColors, HItems<PanoTree>, HItems<PanoItem>, HItems<PanoContent>, HItems<PanoTrail>, HItems<PanoLift>, HItems<PanoBuilding>, HItems<PanoStation>, HItems<float2>> Work(Scene s)
        {
            Part = s.Part;
            var w = new PanoramaWork<HFloats, HColors, HItems<PanoTree>, HItems<PanoItem>, HItems<PanoContent>, HItems<PanoTrail>, HItems<PanoLift>, HItems<PanoBuilding>, HItems<PanoStation>, HItems<float2>>();
            object boxed = w;
            // every buffer field gets its own backing store
            foreach (var f in typeof(PanoramaWork<HFloats, HColors, HItems<PanoTree>, HItems<PanoItem>, HItems<PanoContent>, HItems<PanoTrail>, HItems<PanoLift>, HItems<PanoBuilding>, HItems<PanoStation>, HItems<float2>>).GetFields())
            {
                Type t = f.FieldType;
                if (t == typeof(HFloats))
                    f.SetValue(boxed, HFloats.New());
                else if (t == typeof(HColors))
                    f.SetValue(boxed, new HColors { G = new Grow<float3>() });
                else if (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(HItems<>))
                {
                    object item = Activator.CreateInstance(t);
                    t.GetField("G").SetValue(item, Activator.CreateInstance(typeof(Grow<>).MakeGenericType(t.GetGenericArguments()[0])));
                    f.SetValue(boxed, item);
                }
            }
            w = (PanoramaWork<HFloats, HColors, HItems<PanoTree>, HItems<PanoItem>, HItems<PanoContent>, HItems<PanoTrail>, HItems<PanoLift>, HItems<PanoBuilding>, HItems<PanoStation>, HItems<float2>>)boxed;
            // heights
            var fld = new PanoField<HFloats> { M = HFloats.New(), B = HFloats.New(), WM = HFloats.New(), WB = HFloats.New(), WS = HFloats.New(), FadeM = 200f };
            if (s.Main != null)
            {
                fld.HasM = 1;
                fld.MG = new PanoGrid { MinX = s.Main.MinX, MinZ = s.Main.MinZ, Cell = s.Main.CellM, Cols = s.Main.Cols, Rows = s.Main.Rows };
                foreach (float h in s.Main.H)
                    fld.M.Add(h);
            }
            if (s.Back != null)
            {
                fld.HasB = 1;
                fld.BG = new PanoGrid { MinX = s.Back.MinX, MinZ = s.Back.MinZ, Cell = s.Back.CellM, Cols = s.Back.Cols, Rows = s.Back.Rows };
                foreach (float h in s.Back.H)
                    fld.B.Add(h);
            }
            // T352c: the water codes (the game's HeightsJob writes them with the heights; WS, its [cost] stats, is not read by a pass)
            Field hf = s.Field();
            if (hf.HasW)
            {
                fld.HasW = 1;
                if (hf.WM != null)
                    foreach (float c in hf.WM)
                        fld.WM.Add(c);
                if (hf.WB != null)
                    foreach (float c in hf.WB)
                        fld.WB.Add(c);
            }
            w.F = fld;
            foreach (TreeRow t in s.Trees)
                w.InTrees.Add(new PanoTree { X = t.X, Z = t.Z, Y = t.Y, CrownW = t.CrownW, HeightM = t.HeightM, State = t.State, Broadleaf = t.Broadleaf ? 1 : 0 });
            foreach (TrailIn tr in s.Trails)
            {
                w.Trails.Add(new PanoTrail { First = w.Pts.Count, Count = tr.Pts.Length, Kind = tr.Kind, Band = tr.Band, Loop = tr.Loop ? 1 : 0, WidthM = tr.WidthM, Ink = tr.Ink, Pale = tr.Pale ? 1 : 0, Snow = SnowTrails && w.Trails.Count % 2 == 0 ? 1 : 0 });
                foreach (float2 q in tr.Pts)
                    w.Pts.Add(q);
            }
            foreach (LiftIn l in s.Lifts)
            {
                var pl = new PanoLift { Shows = l.Shows, Base = l.Base, Top = l.Top, TowerFirst = w.Pts.Count, TowerCount = l.Towers == null ? -1 : l.Towers.Length };
                if (l.Towers != null)
                    foreach (float2 q in l.Towers)
                        w.Pts.Add(q);
                w.Lifts.Add(pl);
            }
            foreach (BuildingIn b in s.Buildings)
                w.Buildings.Add(new PanoBuilding { X = b.X, Z = b.Z, W = b.W, D = b.D, H = b.H, AngleDeg = b.AngleDeg, Lodge = b.Kind == "lodge" ? 1 : 0, Shape = b.Shape });
            foreach (float v in s.Places)   // T353b: the hub's world places (extras.json places[])
                w.Places.Add(v);
            foreach (RoadIn rd in s.Roads)
            {
                // the snapshot's record (PanoramaSystem.SnapshotJob after PanoramaRoads.SelectRoads; Scene.SelectRoads): n, width, kind, name,
                // then n x (x, y, z)
                w.RoadPts.Add(rd.Pts.Length);
                w.RoadPts.Add(rd.WidthM);
                w.RoadPts.Add(rd.Kind);
                w.RoadPts.Add(rd.Name);
                foreach (float3 q in rd.Pts)
                {
                    w.RoadPts.Add(q.x);
                    w.RoadPts.Add(q.y);
                    w.RoadPts.Add(q.z);
                }
            }
            return w;
        }

        /// <summary>Puts the inputs of <paramref name="fresh"/> into the lists of <paramref name="used"/>. Every other list keeps its memory and what
        /// the last picture left there, as the game's allocator hands out used memory.</summary>
        public static void Reuse(ref PanoramaWork<HFloats, HColors, HItems<PanoTree>, HItems<PanoItem>, HItems<PanoContent>, HItems<PanoTrail>, HItems<PanoLift>, HItems<PanoBuilding>, HItems<PanoStation>, HItems<float2>> used,
            PanoramaWork<HFloats, HColors, HItems<PanoTree>, HItems<PanoItem>, HItems<PanoContent>, HItems<PanoTrail>, HItems<PanoLift>, HItems<PanoBuilding>, HItems<PanoStation>, HItems<float2>> fresh)
        {
            used.F = fresh.F;
            used.InTrees = fresh.InTrees;
            used.Trails = fresh.Trails;
            used.Pts = fresh.Pts;
            used.Lifts = fresh.Lifts;
            used.Buildings = fresh.Buildings;
            used.Places = fresh.Places;
            used.RoadPts = fresh.RoadPts;
        }

        /// <summary>The next Run paints the picture of one part (PanoramaState.Part): the last Work's scene is one (Scene.Part).</summary>
        private static bool Part;

        /// <summary>The next Run leaves the lines to PrintWork (PanoramaState.Print).</summary>
        public static bool Print;

        /// <summary>The next Run keeps the foot of the picture free (PanoramaState.Bottom).</summary>
        public static float Bottom;
        /// <summary>Every other trail of the next Work holds snow where the ground is bare.</summary>
        public static bool SnowTrails;
        /// <summary>The next Run's sky share and its ground without snow (PanoramaState.Sky, Bare, Fall).</summary>
        public static float Sky, Bare, Fall;

        /// <summary>Runs the port's job chain in order (one thread) for <paramref name="az"/> at w x h; LastMs gets the stage times.</summary>
        public static PanoramaState Run(ref PanoramaWork<HFloats, HColors, HItems<PanoTree>, HItems<PanoItem>, HItems<PanoContent>, HItems<PanoTrail>, HItems<PanoLift>, HItems<PanoBuilding>, HItems<PanoStation>, HItems<float2>> wk,
            float az, int w, int h, int areaGiven = 0, float4 areaSummit = default, float4 areaBase = default, float4 areaLow = default, float4 peakA = default, float4 peakB = default)
        {
            var ms = new List<double>();
            var sw = Stopwatch.StartNew();
            double last = 0;
            void Stamp()
            {
                double now = sw.Elapsed.TotalMilliseconds;
                ms.Add(now - last);
                last = now;
            }
            var st = new PanoramaState { Framing = Renderer.Framing, Style = Renderer.Look, Part = Part ? 1 : 0, Print = Print ? 1 : 0, Bottom = Bottom, Sky = Sky, Bare = Bare, Fall = Fall, AzDeg = az, Width = w, Height = h, AreaGiven = areaGiven, AreaSummit = areaSummit, AreaBase = areaBase, AreaLow = areaLow, AreaPeakA = peakA, AreaPeakB = peakB };
            if (float.IsNaN(az))
            {
                st.AzDeg = 0f;   // T352f step 1: NaN = the game's pick (PanoramaWork.ScanAzimuth in the frame step)
                st.AzAuto = 1;
            }
            wk.Prepare(ref st);
            Stamp();
            for (int r = 0; r < st.RRows; r++)
                wk.RasterRow(ref st, r);
            Stamp();
            for (int i = 0; i < wk.InTrees.Count; i++)
                wk.SuppressTree(ref st, i);
            Stamp();
            wk.Prepare2(ref st);
            Stamp();
            wk.ScanAzimuth(ref st);
            wk.Frame(ref st);
            Stamp();
            for (int c = 0; c < w; c++)
                wk.MarchColumn(st, c);
            Stamp();
            for (int r = 0; r < PanoramaPasses.LightMainMaxRows; r++)
                wk.LightRow(st, true, r);
            for (int r = 0; r < PanoramaPasses.LightBackMaxRows; r++)
                wk.LightRow(st, false, r);
            Stamp();
            wk.Skyline(ref st);
            for (int y = 0; y < h; y++)
                wk.ShadeRow(st, y);
            Stamp();
            wk.SynthRidges(ref st);
            wk.FarBand(st);
            for (int y = 0; y < h; y++)
                wk.SwathEdgeRow(st, y);
            for (int y = 0; y < h; y++)
                wk.ForestMassRow(st, y);
            Stamp();
            wk.Roads(st);
            wk.Strokes(ref st);
            wk.GroundMap(st);
            Stamp();
            for (int y = 0; y < h; y++)
                wk.ForegroundRow(st, y);
            wk.LiftLines(st);
            wk.BakeLines(st);
            Stamp();
            for (int y = 0; y < h; y++)
                wk.PaperRow(st, y);
            Stamp();
            wk.Overlay(st);
            wk.HiddenSet(ref st);   // T352f step 2
            Stamp();
            LastMs = ms.ToArray();
            return st;
        }

        /// <summary>PB-P1: port vs host bytes for one view. Returns the differing byte count; <paramref name="maxDiff"/> the largest.</summary>
        public static int Compare(Prepared prep, Scene s, float az, int w, int h, out int maxDiff, out string where)
        {
            var wk = Work(s);
            PanoramaState st = Run(ref wk, az, w, h);
            ViewResult r = Renderer.Render(prep, az, w, h);
            byte[] host = Renderer.ToRgb(r.Img);
            int diff = 0;
            maxDiff = 0;
            where = "";
            if (st.Ok == 0)
            {
                where = "port: no content";
                return host.Length;
            }
            for (int i = 0; i < w * h; i++)
            {
                float3 c = wk.Img.Get(i);
                for (int k = 0; k < 3; k++)
                {
                    int b = math.clamp((int)math.round(c[k]), 0, 255);
                    int d = Math.Abs(b - host[3 * i + k]);
                    if (d == 0)
                        continue;
                    if (diff == 0)
                        where = $"first at pixel ({i % w}, {i / w}) channel {k}: port {b}, host {host[3 * i + k]}";
                    diff++;
                    maxDiff = Math.Max(maxDiff, d);
                }
            }
            // the frame and the march (where a difference starts)
            if (math.abs(st.V.Scale - r.V.Scale) > 1e-4f || st.V.TableCount != r.V.TableCount)
                where += $"; view differs: scale {st.V.Scale} vs {r.V.Scale}, tables {st.V.TableCount} vs {r.V.TableCount}";
            int dDepth = 0;
            for (int i = 0; i < w * h; i++)
                if (wk.Depth.Get(i) != r.Depth[i])
                    dDepth++;
            if (dDepth > 0)
                where += $"; depth differs at {dDepth} px";
            if (st.TreesSuppressed != prep.TreesSuppressed || st.FillersAdded != prep.FillersAdded)
                where += $"; trees: suppressed {st.TreesSuppressed} vs {prep.TreesSuppressed}, fillers {st.FillersAdded} vs {prep.FillersAdded}";
            return diff;
        }
    }
}
