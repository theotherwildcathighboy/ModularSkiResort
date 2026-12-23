// CrowdGate.cs - the printed names on made-up resorts of 5 to 120 trails, tightly packed and spread out: every trail and lift keeps a name or
// a number, no label lies on another, a small change to the resort moves few labels.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    using Printer = PrintWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>;

    internal static partial class Poster
    {
        private static readonly string[] s_First = { "Aspen", "Birch", "Cedar", "Drifter", "Eagle", "Foxtail", "Granite", "Hickory", "Iron", "Juniper", "Kestrel", "Lantern", "Marten", "North", "Old Mill", "Powder", "Quarry", "Raven", "Sugar", "Timber", "Upper", "Lower", "Wolverine", "Yankee" };
        private static readonly string[] s_Last = { "Run", "Alley", "Chute", "Bend", "Glade", "Bowl", "Way", "Express", "Hollow", "Face", "Cutoff", "Traverse" };

        /// <summary>A resort nobody built: three summits over a valley, lifts from the valley and from halfway up, trails that wind from a lift's top to
        /// a lift's bottom, every fifth one a short link between two others. <paramref name="wide"/>: the resort's width in meters; <paramref name="bases"/>: its lifts and trails keep to that
        /// many separate valleys (1 = one row of lifts).</summary>
        internal static Scene MadeUp(int trails, float wide, uint seed, int bases = 1)
        {
            var rnd = new Unity.Mathematics.Random(seed);
            float deep = math.min(0.7f * wide, 2200f), rise = 0.42f * deep;
            float Height(float x, float z)
            {
                float up = math.smoothstep(-0.55f * deep, 0.5f * deep, z) * rise, h = 500f + up;
                for (int k = -1; k <= 1; k++)
                    h += 0.22f * rise * math.exp(-(math.pow((x - k * 0.33f * wide) / (0.13f * wide), 2f) + math.pow((z - 0.5f * deep) / (0.4f * deep), 2f)));
                return h - 0.25f * math.max(0f, z - 0.5f * deep) + 6f * math.sin(x / 90f) * math.cos(z / 70f);
            }
            HeightGrid Grid(float half, float cell)
            {
                int n = (int)(2f * half / cell) + 1;
                var g = new HeightGrid { MinX = -half, MinZ = -half, CellM = cell, Cols = n, Rows = n, H = new float[n * n] };
                for (int i = 0; i < n * n; i++)
                    g.H[i] = Height(-half + i % n * cell, -half + i / n * cell);
                return g;
            }
            var s = new Scene { Name = $"made-up-{trails}", Title = "Made-up", Main = Grid(0.75f * wide + 300f, math.max(8f, wide / 300f)), Back = Grid(3f * wide + 2000f, 64f), BoxMin = new float2(-0.7f * wide), BoxSize = 1.4f * wide };
            int lifts = math.max(2, (int)math.round(trails / 5f));
            for (int l = 0; l < lifts; l++)
            {
                float x = ((l + 0.5f) / lifts - 0.5f) * wide * 0.94f;
                if (bases > 1)
                    x = ((l * bases / lifts + 0.5f) / bases - 0.5f) * wide + ((l * bases % lifts + 0.5f) / lifts - 0.5f) * 0.4f * wide / bases;
                bool upper = l % 3 == 2;
                var a = new float2(x + rnd.NextFloat(-0.03f, 0.03f) * wide, (upper ? -0.05f : -0.5f) * deep + rnd.NextFloat(-0.03f, 0.03f) * deep);
                var b = new float2(x + rnd.NextFloat(-0.08f, 0.08f) * wide, (upper || l % 2 == 0 ? 0.47f : 0.15f) * deep + rnd.NextFloat(-0.04f, 0.04f) * deep);
                s.Lifts.Add(new LiftIn { Name = s_First[(l * 5 + 3) % s_First.Length] + (l % 4 == 0 ? " Gondola" : l % 4 == 1 ? " Express" : ""), Base = a, Top = b, Shows = PanoramaParts.LiftWhole });
            }
            for (int t = 0; t < trails; t++)
            {
                float2 from, to;
                if (t % 5 == 4 && t > 5)
                {
                    int near = rnd.NextInt(t - 1);
                    float2[] p = s.Trails[near].Pts, q = s.Trails[bases > 1 ? near : rnd.NextInt(t - 1)].Pts;
                    from = p[p.Length / 3];
                    to = q.OrderBy(v => math.abs(math.distance(v, from) - 0.16f * wide) + (Height(v.x, v.y) > Height(from.x, from.y) ? 1e4f : 0f)).First();
                }
                else
                {
                    int l = t % lifts;
                    from = s.Lifts[l].Top + rnd.NextFloat2(-25f, 25f);
                    to = s.Lifts.Where(o => o.Base.y < from.y - 150f).OrderBy(o => math.distance(o.Base, s.Lifts[l].Base)).Skip(rnd.NextInt(math.min(3, lifts))).Concat(s.Lifts.Take(1)).First().Base + rnd.NextFloat2(-30f, 30f);
                }
                float len = math.distance(from, to), side = rnd.NextFloat(-0.35f, 0.35f) * len, wave = rnd.NextFloat(0.02f, 0.07f) * len, phase = rnd.NextFloat(0f, 6f);
                float2 d = math.normalizesafe(to - from, new float2(0f, -1f)), n = new float2(-d.y, d.x);
                int steps = math.max(6, (int)(len / 25f));
                var pts = new float2[steps + 1];
                for (int i = 0; i <= steps; i++)
                {
                    float u = i / (float)steps, mid = 4f * u * (1f - u);
                    pts[i] = math.lerp(from, to, u) + n * (side * mid + wave * mid * math.sin(phase + 9f * u));
                }
                s.Trails.Add(new TrailIn { Name = s_First[(t * 7 + t / s_First.Length) % s_First.Length] + " " + s_Last[(t * 5 + t / 60) % s_Last.Length], Kind = 0, Band = 1 + (t * 3 + t / 7) % 4, WidthM = 30f, GradePct = 20f + 12f * (t % 4), Pts = pts });
            }
            Bases(s);
            s.SmoothTrails();
            return s;
        }

        /// <summary>What a label shows and where on its own line it stands (a share of its length), by the name of its lift or trail.</summary>
        private static Dictionary<string, (int Set, float At)> Labels(Printed p, Scene s)
        {
            var got = new Dictionary<string, (int, float)>();
            for (int o = 0; o + Printer.NameStride <= p.Work.OutNames.Count; o += Printer.NameStride)
            {
                bool lift = (int)p.Work.OutNames.Get(o) == PrintRules.KindLift;
                int index = (int)p.Work.OutNames.Get(o + 1);
                got[lift ? "lift " + s.Lifts[index].Name + index : s.Trails[index].Name] = ((int)p.Work.OutNames.Get(o + 2), p.Work.OutNames.Get(o + 4));
            }
            return got;
        }

        public static void Crowd(string outDir, Action<bool, string, string> check, Action<string> info, string only)
        {
            string dir = FontDir();
            if (dir == null || !LoadFonts(dir, out HItems<byte> font, out _))
            {
                info("SKIP crowded maps: no game install found (they draw with the game's own fonts)");
                return;
            }
            var fx = new PosterRules.Facts { Area = "Made-up", Season = "" };
            foreach (int n in new[] { 5, 11, 20 })
            {
                if (only != null && only != "old")
                    continue;
                Scene s = MadeUp(n, 1000f * math.pow(n, 0.45f), (uint)(n * 2));
                Outlines(s);
                Printed p = Print(s, GameAzimuth(s), 1040, 1040, true, PrintRules.HubShare, fx, null, font, false);
                info($"{n} old runs: {p.Along + p.Beside} names, {p.Numbers} numbers");
                CheckLabels(p, $"{n} old runs", check);
                if (outDir != null)
                    Save(p, outDir, $"crowd-{n}-old-runs-hub");
            }
            foreach (int n in new[] { 5, 20, 60, 120 })
                foreach (string shape in new[] { "dense", "spread", "three bases" })
                {
                    bool dense = shape == "dense";
                    int bases = shape == "three bases" ? 3 : 1;
                    if (only != null && only != n.ToString() || bases > 1 && n < 60)
                        continue;
                    // a small hill, up to a resort as large as the game's biggest
                    float wide = (dense ? 420f : 1000f) * math.pow(n, 0.45f);
                    string what = $"{n} trails {shape}", file = $"crowd-{n}-{shape.Replace(' ', '-')}";
                    Scene s = MadeUp(n, wide, (uint)(n * 2 + (dense ? 1 : 0)), bases);
                    float az = GameAzimuth(s);
                    Printed Map(Scene m, bool hub) => Print(m, az, hub ? 1040 : 2048, hub ? 1040 : 994, true, hub ? PrintRules.HubShare : PrintRules.PosterShare, fx, null, font, false);
                    var numbers = new HashSet<string>();
                    foreach (bool hub in new[] { false, true })
                    {
                        Printed p = Map(s, hub);
                        info($"{what}, {(hub ? "hub" : "poster")}: {s.Lifts.Count} lifts, {p.Along + p.Beside} names, {p.Numbers} numbers, {p.Lost.Count} without, {p.Crossing.Count} names over a line, {p.Overlaps.Count} overlaps, {p.PrintMs:F0} ms");
                        CheckLabels(p, $"{what} {(hub ? "hub" : "poster")}", check);
                        if (outDir != null)
                            Save(p, outDir, $"{file}{(hub ? "-hub" : "")}");
                        if (hub)
                            numbers.UnionWith(p.NumberNames);
                    }
                    // the numbers of the whole mountain get their names in the pictures of the areas
                    Parts.Split split = Parts.Of(s);
                    int areas = split.Count > 1 ? split.Count : 0, named = 0;
                    info($"{what}: {split.Count} areas, gain {100f * split.Gain:F1} %");
                    for (int k = 0; k < areas; k++)
                    {
                        Printed p = Print(s.PartOf(k, split.Trail, split.LiftBase, split.LiftTop), float.NaN, 1040, 1040, false, PrintRules.HubShare, fx, null, font, false);
                        CheckLabels(p, $"{what} area {k + 1}", check);
                        named += numbers.Count(name => split.Trail[s.Trails.FindIndex(t => t.Name == name)] == k && !p.NumberNames.Contains(name));
                        if (outDir != null)
                            Save(p, outDir, $"{file}-area{k + 1}");
                    }
                    if (areas > 0)
                    {
                        info($"{what}: {areas} areas name {named} of the {numbers.Count} trails that are numbers in the hub's whole picture");
                        check(named >= 0.25f * numbers.Count, "CR-areas", $"{what}: the pictures of the areas name a good part of the trails that are numbers on the whole mountain ({named} of {numbers.Count})");
                    }
                    // a trail moved a little, and one trail more: how many other labels change
                    var before = Labels(Map(s, false), s);
                    foreach (bool more in new[] { false, true })
                    {
                        Scene c = MadeUp(n, wide, (uint)(n * 2 + (dense ? 1 : 0)), bases);
                        TrailIn t = c.Trails[n / 2];
                        if (more)
                            c.Trails.Add(new TrailIn { Name = "One More", Band = 2, WidthM = 30f, Pts = t.Pts.Select(q => q + new float2(35f, 0f)).ToArray() });
                        else
                            t.Pts = t.Pts.Select((q, i) => q + new float2(8f * i / t.Pts.Length, 0f)).ToArray();
                        c.RawTrailPts = null;
                        c.SmoothTrails();
                        var after = Labels(Map(c, false), c);
                        int moved = before.Count(b => b.Key != t.Name && after.TryGetValue(b.Key, out var a) && (a.Set == PrintRules.SetNumber != (b.Value.Set == PrintRules.SetNumber) || math.abs(a.At - b.Value.At) > 0.15f));
                        info($"{what}: {(more ? "one trail more" : "one trail moved by 8 m")} changes {moved} of {before.Count} labels");
                        check(moved <= math.max(2, 0.12f * before.Count), "CR-stable", $"{what}: {(more ? "a new trail" : "a moved trail")} changes few other labels ({moved} of {before.Count})");
                    }
                }
            CloseBases(fx, font, check);
        }

        /// <summary>CR-bases: of two bases that stand close together the higher ranked one has the marker, whatever their order; one apart keeps its own.</summary>
        private static void CloseBases(PosterRules.Facts fx, HItems<byte> font, Action<bool, string, string> check)
        {
            Scene s = MadeUp(20, 1000f * math.pow(20f, 0.45f), 40);
            float2 main = s.Lifts[1].Base, far = s.Lifts.OrderByDescending(l => math.distance(l.Base, main)).First().Base;
            s.Bases.Clear();
            s.Bases.Add(("North", main + new float2(45f, 0f), 560f));
            s.Bases.Add(("Main base", main, 540f));
            s.Bases.Add(("East", far, 550f));
            Printed p = Print(s, GameAzimuth(s), 1040, 1040, true, PrintRules.HubShare, fx, null, font, false);
            var shown = new HashSet<string>();
            for (int k = 0; k + Printer.BoxStride <= p.Work.OutBoxes.Count; k += Printer.BoxStride)
            {
                int point = -1 - (int)p.Work.OutBoxes.Get(k + 6);
                if (point < 0)
                    continue;
                int slot = (int)p.Work.Points.Get(point * Printer.PointStride + 3), first = p.Work.Str.Get(slot * 2);
                shown.Add(string.Concat(Enumerable.Range(first, p.Work.Str.Get(slot * 2 + 1)).Select(i => char.ConvertFromUtf32(p.Work.Text.Get(i)))));
            }
            check(shown.Contains("Main base") && shown.Contains("East") && !shown.Contains("North"), "CR-bases", $"of two bases side by side the main one has the marker (shown: {string.Join(", ", shown)})");
        }

        /// <summary>The trails as the run areas of an old save: each one the outline of its strip.</summary>
        internal static void Outlines(Scene s)
        {
            foreach (TrailIn t in s.Trails)
            {
                if (t.Loop)
                    continue;
                float2[] p = t.Pts;
                float half = 0.5f * math.max(t.WidthM, 24f);
                float2 Side(int i)
                {
                    float2 u = math.normalizesafe(p[math.min(i + 1, p.Length - 1)] - p[math.max(i - 1, 0)]);
                    return half * new float2(-u.y, u.x);
                }
                t.Pts = Enumerable.Range(0, p.Length).Select(i => p[i] + Side(i)).Concat(Enumerable.Range(0, p.Length).Reverse().Select(i => p[i] - Side(i))).ToArray();
                t.Loop = true;
                t.WidthM = 0f;
            }
            s.RawTrailPts = null;
        }

        /// <summary>The names that stand off their own area: nearer to another trail, or in another area, without a line to their own; and the lift
        /// names with a letter on a station's dot, or nearer to another lift.</summary>
        private static List<string> Strays(Printed p)
        {
            const int RecStride = 11, PolyStride = 3, DotStride = 4;
            HFloats recs = p.Work.Recs, poly = p.Work.Poly, dots = p.Work.Dots, names = p.Work.OutNames, boxes = p.Work.OutBoxes;
            int n = recs.Count / RecStride;
            // the drawn line in steps of about a pixel
            IEnumerable<float2> Line(int r)
            {
                int first = (int)recs.Get(r * RecStride + 2), m = (int)recs.Get(r * RecStride + 3);
                for (int i = first; i + 1 < first + m; i++)
                {
                    if ((int)recs.Get(r * RecStride) != PrintRules.KindLift && (poly.Get(i * PolyStride + 2) < 0.5f || poly.Get((i + 1) * PolyStride + 2) < 0.5f))
                        continue;
                    float2 a = new float2(poly.Get(i * PolyStride), poly.Get(i * PolyStride + 1)), b = new float2(poly.Get((i + 1) * PolyStride), poly.Get((i + 1) * PolyStride + 1));
                    int steps = math.clamp((int)math.distance(a, b), 1, 4000);
                    for (int q = 0; q <= steps; q++)
                        yield return math.lerp(a, b, (float)q / steps);
                }
            }
            bool Inside(int r, float2 c)
            {
                float2[] a = Enumerable.Range((int)recs.Get(r * RecStride + 2), (int)recs.Get(r * RecStride + 3)).Select(i => new float2(poly.Get(i * PolyStride), poly.Get(i * PolyStride + 1))).ToArray();
                bool odd = false;
                for (int i = 0, j = a.Length - 1; i < a.Length; j = i++)
                    odd ^= a[i].y > c.y != a[j].y > c.y && c.x < (a[j].x - a[i].x) * (c.y - a[i].y) / (a[j].y - a[i].y) + a[i].x;
                return odd;
            }
            var strays = new List<string>();
            for (int k = 0; k + Printer.BoxStride <= boxes.Count; k += Printer.BoxStride)
            {
                int owner = (int)boxes.Get(k + 6);
                if (owner < 0 || k > 0 && (int)boxes.Get(k - Printer.BoxStride + 6) == owner || (int)names.Get(owner * Printer.NameStride + 2) != PrintRules.SetBeside)
                    continue;
                int kind = (int)names.Get(owner * Printer.NameStride), index = (int)names.Get(owner * Printer.NameStride + 1);
                float2 c = new float2(boxes.Get(k), boxes.Get(k + 1)), half = new float2(boxes.Get(k + 2), boxes.Get(k + 3)) - 0.12f * p.Work.L.TrailPx;
                float Near(int r) => Line(r).Select(q => math.length(math.max(0f, math.abs(q - c) - half))).DefaultIfEmpty(float.MaxValue).Min();
                int own = Enumerable.Range(0, n).First(r => (int)recs.Get(r * RecStride) == kind && (int)recs.Get(r * RecStride + 1) == index);
                bool lead = k + Printer.BoxStride < boxes.Count && (int)boxes.Get(k + Printer.BoxStride + 6) == owner;
                string name = kind + ":" + index;
                if (kind == PrintRules.KindArea && !lead && !Inside(own, c) && Enumerable.Range(0, n).Any(r => r != own && ((int)recs.Get(r * RecStride) == PrintRules.KindArea && Inside(r, c) || Near(r) < Near(own) - 1f)))
                    strays.Add("trail " + name);
                if (kind == PrintRules.KindLift && Enumerable.Range(0, dots.Count / DotStride).Any(d => math.all(math.abs(new float2(dots.Get(d * DotStride), dots.Get(d * DotStride + 1)) - c) < half + p.Work.L.DotR)))
                    strays.Add("lift on a station " + name);
                if (kind == PrintRules.KindLift && Enumerable.Range(0, n).Any(r => r != own && (int)recs.Get(r * RecStride) == PrintRules.KindLift && Near(r) < Near(own) - 1f))
                    strays.Add("lift " + name);
            }
            return strays;
        }

        internal static void CheckLabels(Printed p, string what, Action<bool, string, string> check)
        {
            // a lift has no number to fall back on: a real mountain has a clear place for each, a made-up crowd not for all
            List<string> strays = Strays(p);
            int lifts = Enumerable.Range(0, p.Work.OutNames.Count / Printer.NameStride).Count(n => (int)p.Work.OutNames.Get(n * Printer.NameStride) == PrintRules.KindLift);
            check(strays.All(s => s.StartsWith("lift")) && strays.Count <= (p.Work.OutNames.Count / Printer.NameStride > PrintRules.CrowdNames ? lifts : p.Work.OutNames.Count / Printer.NameStride > 40 ? lifts / 4 : 0), "PR-near",
                $"{what}: a name off its own trail stands nearest to it or on a line to it, a lift's name on no station and nearest to its own lift ({strays.Count} of {lifts} lifts: {string.Join(", ", strays)})");
            check(p.Lost.Count == 0, "PR-names", $"{what}: every lift and trail is named or numbered (without: {string.Join(", ", p.Lost)})");
            check(p.Overlaps.Count == 0, "PR-overlap", $"{what}: no label lies on another ({string.Join(", ", p.Overlaps)})");
            var clicks = p.Clicks.Where(c => c.Owner >= 0).GroupBy(c => c.Owner).ToDictionary(g => g.Key, g => g.ToList());
            int names = p.Work.OutNames.Count / Printer.NameStride, dead = 0;
            for (int n = 0; n < names; n++)
                dead += (int)p.Work.OutNames.Get(n * Printer.NameStride + 2) != PrintRules.SetLost && !clicks.ContainsKey(n) ? 1 : 0;
            for (int k = 0; k + Printer.BoxStride <= p.Work.OutBoxes.Count; k += Printer.BoxStride)
            {
                float2 c = new float2(p.Work.OutBoxes.Get(k), p.Work.OutBoxes.Get(k + 1));
                int owner = (int)p.Work.OutBoxes.Get(k + 6);
                if (owner >= 0 && (owner >= names || !clicks[owner].Any(b =>
                {
                    math.sincos(math.radians(b.AngleDeg), out float sin, out float cos);
                    float2 d = c - b.Center;
                    return math.abs(d.x * cos + d.y * sin) <= b.Half.x + 1f && math.abs(d.y * cos - d.x * sin) <= b.Half.y + 1f;
                })))
                    dead++;
            }
            check(dead == 0 && clicks.All(g => g.Value.Count <= PrintClicks.ClickParts), "PR-click", $"{what}: every label is clicked where its letters are ({p.Clicks.Count} boxes, {dead} letters outside)");
        }
    }
}
