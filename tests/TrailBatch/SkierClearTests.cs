// TB-KC: skiers keep out of the things that stand on a run (SkierClear, SkierClearBake). Random runs with park features, halfpipes, signs
// and masts; 100 % of the skiers' lines are the game's own (SkiCarrierRules.LineFor, FitToRun).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace TrailBatch
{
    internal static partial class Program
    {
        /// <summary>The job's native lists as arrays.</summary>
        private struct ClearArrays : IClearSource
        {
            public ClearSection[] Sections;
            public ClearGap[] Gaps;

            public int Count => Sections.Length;
            public ClearSection Section(int i) => Sections[i];
            public ClearGap Gap(int i) => Gaps[i];

            public static ClearArrays Of(ClearTable t) => new ClearArrays { Sections = t.Sections, Gaps = t.Gaps };
        }

        private sealed class SkiRun
        {
            public TrailShape Shape;
            public float[] Arc;
            public UniformSpine Spine;
            public float Usable, Width;
            public readonly List<SnowcatBox> Boxes = new List<SnowcatBox>();
            public readonly List<string> What = new List<string>();
            public readonly List<SnowcatPipe> Pipes = new List<SnowcatPipe>();
            public ClearArrays Clear;
            public ClearTable Table;

            public void Bake()
            {
                Table = SkierClearBake.Of(Spine, Boxes, Pipes);
                Clear = ClearArrays.Of(Table);
            }

            /// <summary>What a body at p stands in; null = nothing.</summary>
            public string In(float2 p, float grow)
            {
                for (int i = 0; i < Boxes.Count; i++)
                    if (Boxes[i].Holds(p, grow))
                        return What[i];
                foreach (SnowcatPipe k in Pipes)
                {
                    float2 d = p - k.Origin;
                    float along = math.dot(d, k.Axis), beside = math.abs(math.dot(d, new float2(-k.Axis.y, k.Axis.x)));
                    float wall = math.min(along, k.LengthM - along) < 12f ? 5f : SnowcatPipe.WallFromM - 0.1f;   // its ends are low
                    if (along > 0f && along < k.LengthM && beside > wall && beside > SnowcatPipe.WallFromM - 0.1f && beside < 0.5f * k.WidthM + grow)
                        return "halfpipe wall";
                }
                return null;
            }
        }

        private static SkiRun MakeRun(System.Random rnd, float width, float lengthM, float bend)
        {
            var pos = new List<float2>();
            var w = new List<float>();
            float2 at = float2.zero;
            float yaw = 0f, phase = 6f * (float)rnd.NextDouble(), wave = 300f + 400f * (float)rnd.NextDouble();
            for (float s = 0f; s <= lengthM; s += 20f)
            {
                pos.Add(at);
                w.Add(width * (1f + 0.08f * math.sin(s / 90f + phase)));
                yaw = bend * math.sin(2f * math.PI * s / wave + phase);
                at += 20f * new float2(math.sin(yaw), math.cos(yaw));
            }
            var run = new SkiRun { Shape = new TrailShape(0) { Pos = pos.ToArray(), Width = w.ToArray(), Flags = new int[pos.Count] }, Width = width };
            run.Arc = TrailRules.Arc(run.Shape.Pos);
            var source = new PolylineSpine(run.Shape);
            run.Spine = UniformSpine.Of(ref source);
            run.Usable = SkiCarrierRules.UsableRef(run.Spine.Half);
            return run;
        }

        private static void PutFeature(SkiRun run, ParkSpec spec, float at, float lateral)
        {
            TerrainParkRules.Frame(run.Shape, run.Arc, at, lateral, spec.LengthM, out float2 o, out float2 axis);
            if (spec.Kind == TerrainParkRules.KindPipe)
                run.Pipes.Add(new SnowcatPipe { Origin = o, Axis = axis, LengthM = spec.LengthM, WidthM = spec.WidthM });
            else
            {
                run.Boxes.Add(new SnowcatBox { Center = o + 0.5f * spec.LengthM * axis, Axis = axis, Half = 0.5f * new float2(spec.LengthM, spec.WidthM) });
                run.What.Add(spec.Prefab);
            }
        }

        private static void PutThing(SkiRun run, string what, float at, float share, float half)
        {
            float2 left = TerrainParkRules.LeftAt(run.Shape, run.Arc, at);
            run.Boxes.Add(new SnowcatBox { Center = TrailRules.PointAt(run.Shape.Pos, run.Arc, at) + share * TerrainParkRules.WidthAt(run.Shape, run.Arc, at) * left, Axis = new float2(1f, 0f), Half = half });
            run.What.Add(what);
        }

        private static void Furnish(SkiRun run, System.Random rnd)
        {
            float len = run.Arc[run.Arc.Length - 1];
            float at = 60f + 60f * (float)rnd.NextDouble();
            bool park = rnd.Next(3) > 0;
            while (at < len - 200f)
            {
                if (park)
                {
                    List<ParkSpec> fit = TerrainParkRules.Palette.Where(p => p.MinTrailWidthM <= run.Width * 0.92f).ToList();
                    if (fit.Count > 0)
                    {
                        ParkSpec spec = fit[rnd.Next(fit.Count)];
                        float room = math.max(0f, 0.5f * 0.92f * run.Width - 0.5f * spec.WidthM - TerrainParkRules.WallClearM);
                        PutFeature(run, spec, at, rnd.Next(4) == 0 ? room * (2f * (float)rnd.NextDouble() - 1f) : 0f);
                        at += spec.LengthM + spec.GapM + (rnd.Next(2) == 0 ? 0f : 60f * (float)rnd.NextDouble());
                        continue;
                    }
                }
                PutThing(run, rnd.Next(2) == 0 ? "sign" : "mast", at, (float)rnd.NextDouble() - 0.5f, 0.1f + 0.3f * (float)rnd.NextDouble());
                at += 15f + 150f * (float)rnd.NextDouble();
            }
        }

        private static SkiLine LineOn(SkiRun run, uint seed) =>
            SkiCarrierRules.FitToRun(SkiCarrierRules.LineFor(SkiCarrierRules.TierOf(math.hash(new uint2(seed, 7u))), math.hash(new uint2(seed, 99u))), run.Usable);

        private static SkiPath PathOn(SkiRun run, float from = 0f) => new SkiPath { SStart = from, SEnd = run.Spine.LengthM };

        private static float LateralOn(SkiRun run, in SkiLine line, in SkiPath path, float s, bool clear)
        {
            ClearNear near = clear ? SkierClear.Near(ref run.Clear, line, path, s) : default;
            run.Spine.Sample(s, out _, out _, out float half);
            return SkiCarrierRules.Lateral(line, path, s, SkiCarrierRules.UsableHalfWidth(half), near);
        }

        private static void SkierClearTests()
        {
            var rnd = new System.Random(31);
            var runs = new List<SkiRun>();
            for (int k = 0; k < 60; k++)
            {
                SkiRun run = MakeRun(rnd, k % 6 == 0 ? 42f + 20f * (float)rnd.NextDouble() : 14f + 40f * (float)rnd.NextDouble(), 900f, 0.35f * (float)rnd.NextDouble());
                Furnish(run, rnd);
                run.Bake();
                runs.Add(run);
            }
            SkierCost(runs);
            SkierContacts(runs);
            SkierLook();
        }

        // ---- TB-KC1: the cost --------------------------------------------------------------------------------------------------------

        private static void SkierCost(List<SkiRun> runs)
        {
            const int n = 2000;
            var lines = new SkiLine[n];
            var paths = new SkiPath[n];
            var at = new float[n];
            var on = new SkiRun[n];
            var rnd = new System.Random(5);
            for (int i = 0; i < n; i++)
            {
                on[i] = runs[rnd.Next(runs.Count)];
                lines[i] = LineOn(on[i], (uint)i);
                paths[i] = PathOn(on[i]);
                at[i] = (float)rnd.NextDouble() * on[i].Spine.LengthM;
            }
            float sink = 0f;
            double Run(bool clear)
            {
                double best = double.MaxValue;
                for (int rep = 0; rep < 150; rep++)
                {
                    var watch = Stopwatch.StartNew();
                    for (int i = 0; i < n; i++)
                    {
                        // as the job does: two poses and the ribbon's offset
                        SkiRun run = on[i];
                        ClearNear near = clear ? SkierClear.Near(ref run.Clear, lines[i], paths[i], at[i]) : default;
                        SkiPose a = SkiCarrierRules.Pose(ref run.Spine, lines[i], paths[i], at[i], near);
                        float s = SkiCarrierRules.Advance(at[i], 1f / 60f, a);
                        SkiPose b = SkiCarrierRules.Pose(ref run.Spine, lines[i], paths[i], s, near);
                        sink += b.Position.x + SkiCarrierRules.Lateral(lines[i], paths[i], s, 10f, near);
                    }
                    best = Math.Min(best, watch.Elapsed.TotalMilliseconds * 1000.0 / n);
                }
                return best;
            }
            Run(false);   // the runtime compiles its fast version meanwhile
            Run(true);
            double before = Run(false), after = Run(true);
            Console.WriteLine($"INFO  TB-KC1 a skier's line costs {before:F3} us a frame without things, {after:F3} us on a run full of them: {after - before:F3} us more ({sink:F0})");
            Check(after - before < 0.5, "TB-KC1", $"{after - before:F2} us more a skier and frame");
        }

        // ---- TB-KC2, 3: in things, smoothness ----------------------------------------------------------------------------------------

        private static void SkierContacts(List<SkiRun> runs)
        {
            long all = 0, was = 0, now = 0, ends = 0, steep = 0;
            var where = new Dictionary<string, string>();
            float3 mostWas = 0f, mostNow = 0f;
            float off = float.MinValue;
            double pathWas = 0, pathNow = 0, wayWas = 0, wayNow = 0;
            int narrow = 0, shut = 0, sections = 0;
            for (int r = 0; r < runs.Count; r++)
            {
                SkiRun run = runs[r];
                narrow += run.Table.Narrow;
                shut += run.Table.Shut;
                sections += run.Table.Sections.Length;
                for (uint k = 0; k < 150; k++)
                {
                    SkiLine line = LineOn(run, (uint)r * 1000u + k);
                    SkiPath path = PathOn(run);
                    float3 pa = 0f, pb = 0f;
                    for (float s = 0f; s < path.SEnd; s += 0.5f)
                    {
                        all++;
                        run.Spine.Sample(s, out float2 p, out float2 t, out float half);
                        float x = LateralOn(run, line, path, s, false), y = LateralOn(run, line, path, s, true);
                        off = math.max(off, math.abs(y) - half);
                        was += run.In(SpineMath.Offset(p, t, x), 0.2f) != null ? 1 : 0;
                        string what = run.In(SpineMath.Offset(p, t, y), 0.2f);
                        if (what != null && s > path.SEnd - SkiCarrierRules.LaneTaperM)
                            ends++;
                        else if (what != null)
                        {
                            now++;
                            where[$"run {r} {what}"] = $"width {run.Width:F0} skier {k} tier {line.Tier} at {s:F0}: {y:F1} m (own {x:F1})";
                        }
                        // the first three derivatives of the offset along the run
                        float3 da = new float3(x, (x - pa.x) / 0.5f, 0f), db = new float3(y, (y - pb.x) / 0.5f, 0f);
                        da.z = (da.y - pa.y) / 0.5f;
                        db.z = (db.y - pb.y) / 0.5f;
                        if (s > 2f)
                        {
                            mostWas = math.max(mostWas, math.abs(new float3(da.y, da.z, (da.z - pa.z) / 0.5f)));
                            mostNow = math.max(mostNow, math.abs(new float3(db.y, db.z, (db.z - pb.z) / 0.5f)));
                            steep += math.abs(db.y) > 2.1f ? 1 : 0;
                            pathWas += math.abs(da.y);
                            pathNow += math.abs(db.y);
                            wayWas += math.sqrt(1f + da.y * da.y);
                            wayNow += math.sqrt(1f + db.y * db.y);
                        }
                        pa = da;
                        pb = db;
                    }
                }
            }
            double shareWas = 100.0 * was / all, shareNow = 100.0 * now / all, shareSteep = 100.0 * steep / all;
            Console.WriteLine($"INFO  TB-KC2 {runs.Count} runs, {sections} sections ({narrow} narrow, {shut} shut): in a thing {shareWas:F2} % of the way before, {shareNow:F4} % now, {100.0 * ends / all:F4} % in the last 40 m");
            foreach (KeyValuePair<string, string> w in where.Take(8))
                Console.WriteLine($"INFO  TB-KC2 {w.Key}: {w.Value}");
            Check(shareWas > 5.0, "TB-KC2", $"without the sections only {shareWas:F2} % of the way is in a thing: this gate sees nothing");
            Check(shareNow < 0.002, "TB-KC2", $"skiers are in a thing on {shareNow:F4} % of the way");
            Check(ends * 1000L < all, "TB-KC2", $"skiers are in a thing on {ends} half meters of the last 40 m");
            Check(off < -0.4f, "TB-KC2", $"a skier's middle comes to {off:F2} m from the edge of the run");
            Console.WriteLine($"INFO  TB-KC3 sideways per meter of run: most speed {mostWas.x:F2} before, {mostNow.x:F2} now ({shareSteep:F4} % of the way over 2.1); acceleration {mostWas.y:F3}, {mostNow.y:F3}; jerk {mostWas.z:F3}, {mostNow.z:F3}; " +
                              $"mean speed {pathWas / all:F3}, {pathNow / all:F3}; the length of the way down changes by {100 * (wayNow / wayWas - 1):F1} %");
            Check(wayNow < 1.02 * wayWas && wayNow > 0.85 * wayWas, "TB-KC3", $"the way down changes by {100 * (wayNow / wayWas - 1):F1} %");
            Check(mostNow.x < 1.25f * mostWas.x && shareSteep < 0.005, "TB-KC3", $"skiers move aside at {mostNow.x:F2} m a meter, {mostWas.x:F2} on a free run");
            Check(mostNow.y < 1.25f * mostWas.y, "TB-KC3", $"the move aside bends with {mostNow.y:F3}, {mostWas.y:F3} on a free run");
            Check(mostNow.z < 1.05f * mostWas.z, "TB-KC3", $"the move aside jerks with {mostNow.z:F3}, {mostWas.z:F3} on a free run");
            Check(pathNow < 1.05 * pathWas, "TB-KC3", $"skiers go {pathNow / pathWas:F2} times as far sideways: a zigzag");
        }

        // ---- TB-KC4, 5, 6, 7: spread, halfpipes, changes, a free run ------------------------------------------------------------------

        private static SkiRun PlainRun(float width, float bend, Action<SkiRun> furnish)
        {
            SkiRun run = MakeRun(new System.Random(3), width, 500f, bend);
            furnish(run);
            run.Bake();
            return run;
        }


        private static ParkSpec Spec(int kind) => TerrainParkRules.Palette.Where(p => p.Kind == kind).OrderByDescending(p => p.WidthM * p.LengthM).First();

        /// <summary>The offsets of n skiers at s, sorted.</summary>
        private static float[] Across(SkiRun run, int n, float s, bool clear) =>
            Enumerable.Range(0, n).Select(k => LateralOn(run, LineOn(run, (uint)k + 5000u), PathOn(run), s, clear)).OrderBy(x => x).ToArray();

        /// <summary>The largest share of them within one meter.</summary>
        private static float Crowd(float[] x)
        {
            int most = 0;
            for (int i = 0, j = 0; i < x.Length; i++)
            {
                while (x[i] - x[j] > 1f)
                    j++;
                most = math.max(most, i - j + 1);
            }
            return (float)most / x.Length;
        }

        private static void SkierLook()
        {
            // the widest jump in the middle of a run of 40 m
            ParkSpec jump = TerrainParkRules.Palette.Where(p => p.Kind != TerrainParkRules.KindPipe && p.MinTrailWidthM <= 36f).OrderByDescending(p => p.WidthM).First();
            SkiRun run = PlainRun(40f, 0.15f, r => PutFeature(r, jump, 200f, 0f));
            float at = 200f + 0.5f * jump.LengthM;
            float[] free = Across(run, 1000, at, false), past = Across(run, 1000, at, true);
            int left = past.Count(x => x < 0f), swapped = 0;
            for (uint k = 0; k < 1000; k++)
            {
                SkiLine line = LineOn(run, k + 5000u);
                float x = LateralOn(run, line, PathOn(run), at, false), y = LateralOn(run, line, PathOn(run), at, true);
                bool clear = true;   // its own line passes the whole jump
                for (float s = 200f; s <= 200f + jump.LengthM; s += 1f)
                {
                    run.Spine.Sample(s, out float2 p, out float2 t, out _);
                    clear &= run.In(SpineMath.Offset(p, t, LateralOn(run, line, PathOn(run), s, false)), 0.5f) == null;
                }
                swapped += clear && x * y < 0f ? 1 : 0;
            }
            Console.WriteLine($"INFO  TB-KC4 {jump.Prefab} ({jump.WidthM:F0} m wide) on 40 m: {left} of 1000 left; most in one meter {100 * Crowd(free):F0} % on the free run, {100 * Crowd(past):F0} % beside the jump; {swapped} change sides");
            Check(left > 300 && left < 700, "TB-KC4", $"{left} of 1000 skiers pass the jump on the left");
            Check(Crowd(past) < 0.2f && Crowd(past) < 3.5f * Crowd(free), "TB-KC4", $"{100 * Crowd(past):F0} % of the skiers are within one meter beside the jump");
            Check(swapped <= 20, "TB-KC4", $"{swapped} of 1000 skiers whose own line passes the jump change to its other side");

            // a halfpipe that takes nearly all of the run, and one with room beside it
            ParkSpec pipe = Spec(TerrainParkRules.KindPipe);
            foreach (float width in new[] { 40f, 56f })
            {
                run = PlainRun(width, 0.1f, r => PutFeature(r, pipe, 150f, 0f));
                int into = 0, wall = 0, beside = 0;
                for (uint k = 0; k < 1000; k++)
                {
                    SkiLine line = LineOn(run, k + 5000u);
                    int seen = 0;
                    for (float s = 150f + 15f; s < 150f + pipe.LengthM - 15f; s += 1f)
                    {
                        run.Spine.Sample(s, out float2 p, out float2 t, out _);
                        float2 d = SpineMath.Offset(p, t, LateralOn(run, line, PathOn(run), s, true)) - run.Pipes[0].Origin;
                        float off = math.abs(math.dot(d, new float2(-run.Pipes[0].Axis.y, run.Pipes[0].Axis.x)));
                        seen |= off < SnowcatPipe.WallFromM ? 1 : off > 0.5f * pipe.WidthM ? 2 : 4;
                    }
                    into += seen == 1 ? 1 : 0;
                    beside += seen == 2 ? 1 : 0;
                    wall += seen != 1 && seen != 2 ? 1 : 0;
                }
                Console.WriteLine($"INFO  TB-KC5 {pipe.Prefab} ({pipe.WidthM:F0} m wide) on {width:F0} m: {into} of 1000 ski down its flat, {beside} pass beside it, {wall} touch a wall");
                Check(wall == 0, "TB-KC5", $"{wall} of 1000 skiers touch a wall of the halfpipe on {width:F0} m");
                Check(width > 50f ? into > 200 && beside > 100 : into == 1000, "TB-KC5", $"on {width:F0} m {into} ski in the halfpipe, {beside} beside it");
            }

            // a fork that cuts the path, a jump that comes or goes under a skier, a run with nothing
            run = PlainRun(40f, 0.15f, r => PutFeature(r, jump, 200f, 0f));
            SkiRun bare = PlainRun(40f, 0.15f, r => { });
            float cut = 0f, step = 0f, bend = 0f, load = 0f;
            bool same = true;
            for (uint k = 0; k < 300; k++)
            {
                SkiLine line = LineOn(run, k + 5000u);
                SkiPath path = PathOn(run), shorter = path;
                float s = 120f + 0.4f * k;
                shorter.SEnd = s + 45f;
                cut = math.max(cut, math.abs(LateralOn(run, line, path, s, true) - LateralOn(run, line, shorter, s, true)));
                same &= LateralOn(bare, line, path, s, true) == LateralOn(bare, line, path, s, false);
                // a load: from the place beside the jump, on the line of a path that begins at the run's top, before the things are read
                bare.Spine.Sample(s, out float2 p, out float2 t, out float half);
                float saved = LateralOn(run, line, new SkiPath { SStart = 35f, SEnd = path.SEnd }, s, true);
                var ease = new ClearNear { EaseM = SkierClear.EaseFrom(ref bare.Spine, line, path, s, SpineMath.Offset(p, t, saved)), EaseS = s };
                load = math.max(load, math.abs(SkiCarrierRules.Lateral(line, path, s, SkiCarrierRules.UsableHalfWidth(half), ease) - saved));
                foreach (bool comes in new[] { true, false })
                {
                    SkiRun old = comes ? bare : run, next = comes ? run : bare;
                    float2 was = SkierClear.ShiftAndSlope(ref old.Spine, ref old.Clear, line, path, s, 0f, 0f, 0f);
                    float2 rest = was - SkierClear.ShiftAndSlope(ref next.Spine, ref next.Clear, line, path, s, 0f, 0f, 0f);
                    float2 now = SkierClear.ShiftAndSlope(ref next.Spine, ref next.Clear, line, path, s, rest.x, rest.y, s);
                    step = math.max(step, math.abs(now.x - was.x));
                    bend = math.max(bend, math.abs(now.y - was.y));
                }
            }
            Console.WriteLine($"INFO  TB-KC6 a fork ahead moves nobody by more than {cut:F4} m; a jump that comes or goes moves nobody by more than {step:F4} m, and the way changes by {bend:F3} m a meter");
            Check(cut < 0.001f, "TB-KC6", $"a fork 45 m ahead moves a skier aside by {cut:F3} m at once");
            Check(step < 0.001f && bend < 0.03f, "TB-KC6", $"a jump that comes or goes moves a skier aside by {step:F3} m at once");
            Check(load < 0.05f, "TB-KC6", $"a load moves a skier aside by {load:F3} m at once");
            Check(same, "TB-KC7", "a run with nothing in the way gives other lines than before");
        }
    }
}
