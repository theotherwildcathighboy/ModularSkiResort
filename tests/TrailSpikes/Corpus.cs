// The run polygons the spikes read:
//   capture   tests/SlopeBatch/captures/*.skislope: hand-drawn runs from an owner city (2026-10-01), node heights included (deduplicated);
//   realized  data/realized-ft5.rings: every run the runs-first planner + realizer builds on the four field test 5 regions of the
//             MountainVillage heightmap (AutoGenBatch rf-realize with RF_RINGDUMP; the fixture heightmap is outside git), with the
//             realizer's own centerline as the ground truth of the spine;
//   synthetic shape families for the failure modes (Y-runs, blobs, aspect under 2.5, glade-like outlines, flares, doglegs, ...).
// Ash Flat has no exported polygons: S0 builds Ash Flat proxies from data/ashflat-runtexels.tsv instead (S0Snow.cs).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Unity.Mathematics;

namespace TrailSpikes
{
    internal sealed class RunShape
    {
        public string Id, Source, Kind, Family;
        public float2[] Ring;
        public float[] RingY;                 // node heights (null: Height set directly)
        public List<double2> Truth;           // the realizer's centerline (realized runs only)
        public Func<double2, double> HeightFn;

        public double Height(double2 q)
        {
            if (HeightFn != null)
                return HeightFn(q);
            // inverse distance (power 2) over the ring nodes
            double sw = 0.0, sy = 0.0;
            for (int i = 0; i < Ring.Length; i++)
            {
                double d2 = math.distancesq((double2)Ring[i], q);
                if (d2 < 1e-6)
                    return RingY[i];
                double wgt = 1.0 / d2;
                sw += wgt;
                sy += wgt * RingY[i];
            }
            return sy / sw;
        }

        public double TopY => RingY != null ? RingY.Max() : double.NaN;
        public double BottomY => RingY != null ? RingY.Min() : double.NaN;
    }

    internal static class Corpus
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public static List<RunShape> Captures(string dir)
        {
            var o = new List<RunShape>();
            if (!Directory.Exists(dir))
                return o;
            var seen = new HashSet<string>();
            foreach (string path in Directory.GetFiles(dir, "*.skislope").OrderBy(p => p, StringComparer.Ordinal))
            {
                string[] lines = File.ReadAllLines(path);
                int at = Array.FindIndex(lines, l => l.StartsWith("nodes "));
                if (at < 0)
                    continue;
                int n = int.Parse(lines[at].Split(' ')[1], Inv);
                var ring = new float2[n];
                var ys = new float[n];
                var key = new System.Text.StringBuilder();
                for (int i = 0; i < n; i++)
                {
                    string[] f = lines[at + 1 + i].Split(' ');
                    ring[i] = new float2(float.Parse(f[0], Inv), float.Parse(f[2], Inv));
                    ys[i] = float.Parse(f[1], Inv);
                    key.Append(lines[at + 1 + i]).Append('|');
                }
                if (!seen.Add(key.ToString()))
                    continue;
                o.Add(new RunShape { Id = Path.GetFileNameWithoutExtension(path), Source = "capture", Kind = "Groomed", Family = "hand-drawn", Ring = ring, RingY = ys });
            }
            return o;
        }

        public static List<RunShape> Realized(string file, string source = "realized")
        {
            var o = new List<RunShape>();
            if (!File.Exists(file))
                return o;
            string[] lines = File.ReadAllLines(file);
            for (int i = 0; i < lines.Length; i++)
            {
                if (!lines[i].StartsWith("run "))
                    continue;
                string[] h = lines[i].Split(' ');
                int n = int.Parse(h[5], Inv);
                var ring = new float2[n];
                var ys = new float[n];
                for (int k = 0; k < n; k++)
                {
                    string[] f = lines[i + 1 + k].Split(' ');
                    ring[k] = new float2(float.Parse(f[0], Inv), float.Parse(f[2], Inv));
                    ys[k] = float.Parse(f[1], Inv);
                }
                i += n + 1;
                int m = int.Parse(lines[i].Split(' ')[1], Inv);
                var truth = new List<double2>(m);
                for (int k = 0; k < m; k++)
                {
                    string[] f = lines[i + 1 + k].Split(' ');
                    truth.Add(new double2(double.Parse(f[0], Inv), double.Parse(f[1], Inv)));
                }
                i += m;
                string kind = h[3] == "CatTrack" ? "CatTrack" : h[3];
                o.Add(new RunShape
                {
                    Id = h[1] + "#" + h[2], Source = source, Kind = kind, Family = source == "realized" ? (h[4] == "1" ? "graded" : "planner") : (h[4] == "1" ? "graded" : "drawn"),
                    Ring = ring, RingY = ys, Truth = truth,
                });
            }
            return o;
        }

        /// <summary>A run of a saved city: the binding next to its outline (fixture .tsv: id, prefab, nodes, nameIndex, paid, flags, trees).</summary>
        internal sealed class SavedRun
        {
            public string Prefab;
            public int Paid, Flags, Trees;
        }

        /// <summary>Keyed like the .rings ids ("<set>#<id>"); empty when the file is missing.</summary>
        public static Dictionary<string, SavedRun> SavedMeta(string file, string set)
        {
            var o = new Dictionary<string, SavedRun>();
            if (!File.Exists(file))
                return o;
            foreach (string line in File.ReadAllLines(file))
            {
                string[] f = line.Split('\t');
                if (f.Length < 7 || f[0] == "id")
                    continue;
                o[set + "#" + f[0]] = new SavedRun { Prefab = f[1], Paid = int.Parse(f[4], Inv), Flags = int.Parse(f[5], Inv), Trees = int.Parse(f[6], Inv) };
            }
            return o;
        }

        // ------------------------------------------------------------------ synthetic shapes
        private static readonly double Rot = 25.0 * Math.PI / 180.0;
        private static readonly double2 Origin = new double2(2000.0, 1500.0);

        /// <summary>Local (x across, y down the fall line) to world, rotated 25 degrees so nothing is grid-aligned.</summary>
        private static float2 W(double x, double y)
        {
            double c = Math.Cos(Rot), s = Math.Sin(Rot);
            return (float2)(Origin + new double2(c * x - s * y, s * x + c * y));
        }

        private static double LocalY(double2 q)
        {
            double2 d = q - Origin;
            double c = Math.Cos(Rot), s = Math.Sin(Rot);
            return -s * d.x + c * d.y;
        }

        private static RunShape Syn(string id, string family, string kind, IEnumerable<(double X, double Y)> local, double grade = 0.35)
        {
            float2[] ring = local.Select(p => W(p.X, p.Y)).ToArray();
            return new RunShape
            {
                Id = id, Source = "synthetic", Kind = kind, Family = family, Ring = ring,
                HeightFn = q => 1500.0 - grade * LocalY(q),
            };
        }

        private static IEnumerable<(double, double)> Rect(double w, double l) =>
            new[] { (-w / 2, 0.0), (w / 2, 0.0), (w / 2, l), (-w / 2, l) };

        /// <summary>A corridor along a local center polyline with a width per point (both sides offset, butt ends).</summary>
        private static IEnumerable<(double, double)> Ribbon(IList<(double X, double Y)> c, Func<int, double> width)
        {
            int n = c.Count;
            var left = new List<(double, double)>();
            var right = new List<(double, double)>();
            for (int i = 0; i < n; i++)
            {
                var a = c[Math.Max(0, i - 1)];
                var b = c[Math.Min(n - 1, i + 1)];
                double tx = b.X - a.X, ty = b.Y - a.Y, l = Math.Sqrt(tx * tx + ty * ty);
                tx /= l; ty /= l;
                double nx = -ty, ny = tx, h = 0.5 * width(i);
                left.Add((c[i].X + nx * h, c[i].Y + ny * h));
                right.Add((c[i].X - nx * h, c[i].Y - ny * h));
            }
            right.Reverse();
            return left.Concat(right);
        }

        public static List<RunShape> Synthetic()
        {
            var o = new List<RunShape>();
            foreach (double w in new[] { 12.0, 20.0, 28.0, 35.0, 42.0, 56.0, 70.0, 100.0, 140.0 })
                o.Add(Syn($"straight-{w:0}", "straight", "Groomed", Rect(w, 800.0)));
            // a curve: arc of radius 300 m over 120 degrees
            foreach (double w in new[] { 40.0, 70.0 })
            {
                var arc = new List<(double, double)>();
                for (int i = 0; i <= 40; i++)
                {
                    double a = -Math.PI / 3 + 2 * Math.PI / 3 * i / 40;
                    arc.Add((300.0 - 300.0 * Math.Cos(a), 300.0 * Math.Sin(a) + 300.0));
                }
                o.Add(Syn($"curve-{w:0}", "curve", "Groomed", Ribbon(arc, _ => w)));
            }
            // flare 30 -> 90 m, hourglass 80 -> 25 -> 80 m, a wandering width 35-75 m
            {
                var c = new List<(double, double)>();
                for (int i = 0; i <= 30; i++) c.Add((0.0, 20.0 * i));
                o.Add(Syn("flare-30-90", "flare", "Groomed", Ribbon(c, i => 30.0 + 60.0 * i / 30.0)));
                o.Add(Syn("hourglass-80-25", "hourglass", "Groomed", Ribbon(c, i => 25.0 + 55.0 * Math.Abs(i - 15) / 15.0)));
                o.Add(Syn("wander-35-75", "wander", "Groomed", Ribbon(c, i => 55.0 + 20.0 * Math.Sin(i * 0.7))));
                var s = new List<(double, double)>();
                for (int i = 0; i <= 30; i++) s.Add((60.0 * Math.Sin(i * 0.35), 20.0 * i));
                o.Add(Syn("snake-45", "curve", "Groomed", Ribbon(s, _ => 45.0)));
            }
            // dogleg: 400 m down, then 300 m across (a cat-track-like turn), width 50
            o.Add(Syn("dogleg-50", "dogleg", "Groomed", new[] { (-25.0, 0.0), (25.0, 0.0), (25.0, 375.0), (325.0, 375.0), (325.0, 425.0), (-25.0, 425.0) }));
            // switchback cat track, width 12
            {
                var c = new List<(double, double)>();
                // four 300 m legs 60 m apart joined by half circles of radius 30 m (a ribbon of 12 m never touches itself)
                for (int leg = 0; leg < 4; leg++)
                {
                    double x0 = leg % 2 == 0 ? 0.0 : 300.0, x1 = leg % 2 == 0 ? 300.0 : 0.0;
                    for (int i = 0; i < 15; i++) c.Add((x0 + (x1 - x0) * i / 15.0, leg * 60.0));
                    if (leg == 3)
                    {
                        c.Add((x1, leg * 60.0));
                        break;
                    }
                    double side = leg % 2 == 0 ? 1.0 : -1.0;
                    for (int i = 0; i < 12; i++)
                    {
                        double a = Math.PI * i / 12.0;
                        c.Add((x1 + side * 30.0 * Math.Sin(a), leg * 60.0 + 30.0 * (1.0 - Math.Cos(a))));
                    }
                }
                o.Add(Syn("switchback-12", "switchback", "CatTrack", Ribbon(c, _ => 12.0), 0.08));
            }
            // Y-runs: a 50 m trunk, two 40 m arms at +-35 degrees; and a wide Y (70 m trunk, 60 m arms, 250 m arms)
            o.Add(Syn("y-run-50-40", "y-run", "Groomed", Y(50, 400, 40, 350, 35)));
            o.Add(Syn("y-run-70-60", "y-run", "Groomed", Y(70, 300, 60, 250, 30)));
            o.Add(Syn("y-run-short-arm", "y-run", "Groomed", Y(50, 500, 40, 90, 40)));
            // blobs and low aspect
            o.Add(Syn("blob-300x220", "blob", "Natural", Ellipse(150, 110, 48)));
            o.Add(Syn("blob-500x400", "blob", "Natural", Ellipse(250, 200, 48)));
            o.Add(Syn("rect-100x240", "low-aspect", "Groomed", Rect(100.0, 240.0)));
            o.Add(Syn("rect-120x240", "low-aspect", "Groomed", Rect(120.0, 240.0)));
            o.Add(Syn("rect-160x240", "low-aspect", "Groomed", Rect(160.0, 240.0)));
            o.Add(Syn("rect-150x300", "low-aspect", "Groomed", Rect(150.0, 300.0)));
            o.Add(Syn("rect-200x600", "wide", "Groomed", Rect(200.0, 600.0)));
            // fan: a bowl top narrowing to a 40 m run-out
            o.Add(Syn("fan-250-40", "fan", "Natural", new[] { (-125.0, 0.0), (125.0, 0.0), (20.0, 500.0), (-20.0, 500.0) }));
            // glade-like: an irregular wide natural outline (deterministic radial noise), elongated 1.6x
            for (int g = 0; g < 3; g++)
            {
                var pts = new List<(double, double)>();
                var rng = new System.Random(17 + g);
                int n = 44;
                for (int i = 0; i < n; i++)
                {
                    double a = 2 * Math.PI * i / n;
                    double r = 1.0 + 0.22 * (rng.NextDouble() - 0.5) + 0.12 * Math.Sin(3 * a + g);
                    pts.Add((180.0 * r * Math.Cos(a), 300.0 + 290.0 * r * Math.Sin(a)));
                }
                o.Add(Syn($"glade-{g}", "glade", "Natural", pts));
            }
            return o;
        }

        private static IEnumerable<(double, double)> Ellipse(double a, double b, int n)
        {
            for (int i = 0; i < n; i++)
            {
                double t = 2 * Math.PI * i / n;
                yield return (a * Math.Cos(t), b + b * Math.Sin(t));
            }
        }

        /// <summary>A Y: trunk (width wt, length lt, along local y from 0) and two arms (width wa, length la, at +-deg) from the trunk top.</summary>
        private static IEnumerable<(double, double)> Y(double wt, double lt, double wa, double la, double deg)
        {
            double r = deg * Math.PI / 180.0, sx = Math.Sin(r), cy = Math.Cos(r), h = wa / 2;
            // right arm: center (0, lt) + s (sx, cy); outward normal (cy, -sx)
            double s0 = h * cy / sx;   // the inner edges meet on x = 0
            var crotch = (0.0, lt + s0 * cy + h * sx);
            return new[]
            {
                (-wt / 2, 0.0), (wt / 2, 0.0), (wt / 2, lt - 10.0),
                (la * sx + h * cy, lt + la * cy - h * sx), (la * sx - h * cy, lt + la * cy + h * sx),
                crotch,
                (-(la * sx - h * cy), lt + la * cy + h * sx), (-(la * sx + h * cy), lt + la * cy - h * sx),
                (-wt / 2, lt - 10.0),
            };
        }
    }
}
