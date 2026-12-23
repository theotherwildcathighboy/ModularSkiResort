// PrintHost.cs - the printed look on the host: paints a view without its lines (PanoramaState.Print), draws lines and names with PrintWork,
// then the poster's own type (title, compass, roads) around them.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using SkiResortMod.Systems;
using Unity.Mathematics;

namespace PanoramaBatch
{
    using Printer = PrintWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>;

    internal static partial class Poster
    {
        internal sealed class Printed
        {
            public HItems<uint> Canvas;
            public int W, H, Along, Beside, Numbers;
            public List<string> Lost = new List<string>(), NumberNames = new List<string>(), Crossing = new List<string>(), Overlaps;
            public double PaintMs, PrintMs;
            public PanoramaState St;
            public Printer Work;
            public int Drawn;
            public PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>> Letters;
            public bool Cartouche;
            public HFloats Lines;
            /// <summary>The painting before its lines and names, and the boxes the caller asked to keep free.</summary>
            public HItems<uint> Bare;
            public float4[] Kept;
            public float[] Ground;
            public List<float2> Icons;
            public List<PrintClicks.Box> Clicks;
            public List<string> Strings;
        }

        /// <summary>The Old Tappan capture has no buildings: its lodges and its gate, from the city's positions (tests/TrailBatch BaseAreas).</summary>
        private static readonly float3[] s_TappanLodges = { new float3(-119.6f, 719.1f, 2162.1f), new float3(-253.9f, 719.2f, 2189.1f), new float3(410.5f, 1040.4f, 2701.1f),
            new float3(-847.1f, 1456f, 3597.8f), new float3(-185.4f, 1231f, 3944.8f), new float3(128.2f, 719.1f, 2091.3f) };

        /// <summary>The named bases of a scene: the game's outlines when the capture has them, else BaseAreaRules over the lifts and lodges. The
        /// height: the lowest lift bottom that belongs to the base, else its highest lift top, else the ground at its middle.</summary>
        public static void Bases(Scene s)
        {
            if (s.Bases.Count > 0)
                return;
            Field f = s.Field();
            bool tappan = s.Name.StartsWith("panorama-tappan");
            if (s.BaseRings.Count > 0 && !tappan)
            {
                foreach ((string name, float2[] ring) in s.BaseRings)
                {
                    float2 lo = new float2(float.MaxValue), hi = new float2(float.MinValue);
                    foreach (float2 p in ring)
                    {
                        lo = math.min(lo, p);
                        hi = math.max(hi, p);
                    }
                    float2 c = 0.5f * (lo + hi);
                    List<LiftIn> own = s.Lifts.Where(l => math.all(l.Base > lo) && math.all(l.Base < hi)).ToList();
                    // one lift bottom alone has no name (BaseName.None): its outline is one circle
                    if (own.Count == 1 && math.cmax(hi - lo) < 2.1f * BaseAreaRules.OutlineM)
                        continue;
                    s.Bases.Add((name, c, own.Count > 0 ? own.Min(l => f.Height(l.Base.x, l.Base.y)) : s.Lifts.Where(l => math.all(l.Top > lo) && math.all(l.Top < hi)).Select(l => f.Height(l.Top.x, l.Top.y)).DefaultIfEmpty(f.Height(c.x, c.y)).Max()));
                }
                return;
            }
            var members = new List<BaseMember>();
            float3 At(float2 p) => new float3(p.x, f.Height(p.x, p.y), p.y);
            foreach (LiftIn l in s.Lifts)
            {
                members.Add(new BaseMember { At = At(l.Base), Kind = BaseMemberKind.LiftBottom });
                members.Add(new BaseMember { At = At(l.Top), Kind = BaseMemberKind.LiftTop });
            }
            foreach (BuildingIn b in s.Buildings)
                if (b.Name.Contains("ResortGate"))
                    members.Add(new BaseMember { At = At(new float2(b.X, b.Z)), Kind = BaseMemberKind.Sign });
                else if (b.Name.StartsWith("SkiLodge") || b.Name.Contains("AFrameDayLodge") || b.Name.StartsWith("Lodge"))
                    members.Add(new BaseMember { At = At(new float2(b.X, b.Z)), Kind = BaseMemberKind.Lodge, Road = b.Name.Contains("Grand") || b.Name.Contains("AFrame") });
            for (int i = 0; tappan && i < s_TappanLodges.Length; i++)
                members.Add(new BaseMember { At = s_TappanLodges[i], Kind = i == 5 ? BaseMemberKind.Sign : BaseMemberKind.Lodge, Road = i < 2 });
            foreach (BaseGroup g in BaseAreaRules.Derive(members, out _))
                if (g.Name != BaseName.None)
                {
                    string n = g.Name == BaseName.Main ? "Main base" : g.Name == BaseName.Summit ? "Summit" : g.Name == BaseName.Mid ? "Mid-mountain" : g.Name + " base";
                    var low = g.Members.Where(i => members[i].Kind == BaseMemberKind.LiftBottom).Select(i => members[i].At.y).ToList();
                    s.Bases.Add((g.Number > 0 ? n + " " + g.Number : n, g.Center.xz, low.Count > 0 ? low.Min() : math.max(g.Center.y, g.TopM)));
                }
        }

        /// <summary>One painting with printed lines and names. <paramref name="overview"/>: with title, compass, peaks and road names.
        /// <paramref name="share"/>: the type size as a share of the height. <paramref name="keep"/>: the boxes no name may cover, from the view's lines and the boxes taken already.</summary>
        internal static Printed Print(Scene s, float az, int w, int h, bool overview, float share, PosterRules.Facts fx, Func<float[], List<float4>, float[], List<float2>, float4[]> keep, HItems<byte> font, bool eu, int typeH = 0, bool panel = false)
        {
            var r = new Printed { W = w, H = h };
            var sw = Stopwatch.StartNew();
            var inks = s.Trails.Select(t => t.Ink).ToArray();
            InkGate.ApplyScheme(s, eu);
            var wk = Parity.Work(s);
            for (int i = 0; i < inks.Length; i++)
                s.Trails[i].Ink = inks[i];
            AreaPoints ap = AreaPoints.Of(s);
            Parity.Print = true;
            r.St = overview ? Parity.Run(ref wk, az, w, h, 1, ap.Summit, ap.Base, ap.Low, ap.PeakA, ap.PeakB) : Parity.Run(ref wk, az, w, h, 1, default, default);
            Parity.Print = false;
            r.PaintMs = sw.Elapsed.TotalMilliseconds;
            r.Canvas = HItems<uint>.New();
            r.Canvas.Resize(w * h);
            for (int i = 0; i < w * h; i++)
                r.Canvas.Set(i, TrailMapRules.PackRgba(wk.Img.Get(i)));
            r.Bare = HItems<uint>.New();
            r.Bare.Resize(w * h);
            for (int i = 0; i < w * h; i++)
                r.Bare.Set(i, r.Canvas.Get(i));
            sw.Restart();
            int[] bases = FontBases();
            var ps = new PrintScene
            {
                Area = !string.IsNullOrEmpty(fx.Area) ? fx.Area : "Ski area", Season = fx.Season, HeightText = Height, RoadNames = s.RoadNames.ToArray(), Overview = overview,
                Hand = bases.Length > 4 && bases[4] >= 0, W = w, H = h, Share = share, TypeH = typeH, Plate = !panel, Compass = !panel, AzDeg = r.St.V.AzDeg, Lines = Arr(wk.OvLines), Spots = Arr(wk.OvSpots),
            };
            for (int i = 0; i < s.Trails.Count; i++)
            {
                TrailIn t = s.Trails[i];
                int cls = (int)DisplayUnits.EuClassOf(t.Band, t.GradePct);
                ps.Trails.Add(new PrintScene.Trail { Name = t.Name, Number = NumberText(s, i), Shape = PosterRules.MarkShape(t.Band, cls, eu), Color = PosterRules.MarkColor(t.Band, cls, eu),
                    Ink = PanoramaPasses.TrailInkOf(t.Band, cls, eu), Loop = t.Loop, Pale = t.Pale });
            }
            foreach (LiftIn l in s.Lifts)
                ps.Lifts.Add(new PrintScene.Lift { Name = l.Name, Base = l.Base, Top = l.Top, Shows = l.Shows });
            Bases(s);
            foreach ((string name, float2 at, float m) in s.Bases)
                ps.Bases.Add(new PrintScene.Base { Name = name, At = at, M = m, Main = name == "Main base" });
            ps.Peaks.AddRange(new[] { ap.Summit, ap.PeakA, ap.PeakB });
            if (overview)
            {
                var size = new PosterRules.Size { W = w, PaintH = h, H = h };
                ps.Horizon = HorizonOf(wk, r.St, size);
                ps.Resort = ResortOf(wk, r.St, size);
            }
            var points = ps.Candidates();
            ps.Build(points, points.Select(p => wk.PlaceOf(r.St, p.At)).ToList());
            r.Cartouche = ps.Titled;
            List<string> strings = ps.Strings;
            List<float> reserved = ps.Reserved, cmd = ps.Cmd;
            PosterRules.Lettering lt = ps.Letter;
            PrintStyle style = ps.Style;
            bool hand = ps.Hand;
            List<float4> taken = ps.Kept();
            List<float2> icons = PrintScene.Icons(Arr(wk.OvPlaces), w, h);
            r.Kept = keep?.Invoke(Arr(wk.OvLines), taken, Arr(wk.OvGround), icons) ?? new float4[0];
            r.Ground = Arr(wk.OvGround);
            r.Icons = icons;
            foreach (float4 e in r.Kept)
                reserved.AddRange(new[] { e.x, e.y, e.z, e.w });
            HFloats glyphs = HFloats.New();
            Pictos.Table(ref glyphs);
            var pw = Writer(r.Canvas, w, h, h, strings, cmd, reserved, font, lt, glyphs);
            HFloats marks = HFloats.New(), pts = HFloats.New();
            foreach (float v in ps.Marks)
                marks.Add(v);
            foreach (float v in ps.Points)
                pts.Add(v);
            var print = new Printer
            {
                Font = font, FontBase0 = bases[0], FontBase1 = bases[1], FontBase2 = bases[2], FontBase3 = bases[3], FontBase5 = bases[5], Text = pw.Text, Str = pw.Str, Lines = wk.OvLines, Marks = marks,
                Points = pts, Reserved = HFloats.New(), Ground = wk.OvGround, TrailSlot = 0, LiftSlot = ps.LiftSlot, NumSlot = ps.NumSlot, W = w, H = h, L = style, Names = 1,
                Poly = HFloats.New(), Recs = HFloats.New(), Raw = HFloats.New(), Mask = HFloats.New(), Segs = HFloats.New(), Pts = HFloats.New(), Cov = HFloats.New(), Hal = HFloats.New(),
                Boxes = HFloats.New(), Best = HFloats.New(), Order = HFloats.New(), House = HFloats.New(), Dots = HFloats.New(), Tmp = HFloats.New(),
                Canvas = r.Canvas, OutBoxes = HFloats.New(), OutNames = HFloats.New(),
            };
            pw.Marks = HFloats.New();
            for (int i = 0; i < s.Trails.Count; i++)
            {
                pw.Marks.Add(PosterRules.MarkNone);
                pw.Marks.Add(0f);
                pw.Marks.Add(0f);
                pw.Marks.Add(0f);
            }
            pw.Lines = wk.OvLines;
            pw.Places = wk.OvPlaces;
            pw.Spots = wk.OvSpots;
            pw.FontBase4 = hand ? bases[4] : -1;
            pw.FontBase5 = bases[5];
            pw.Labels = 1;
            pw.Numbers = 0;
            pw.RoadSlot = ps.RoadSlot;
            PrintMap.Run(ref print, ref pw);
            r.Canvas = pw.Canvas;
            r.Letters = pw;
            r.Drawn = pw.Out.Get(PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.OutDrawnMask);
            r.PrintMs = sw.Elapsed.TotalMilliseconds;
            for (int o = 0; o + Printer.NameStride <= print.OutNames.Count; o += Printer.NameStride)
            {
                int kind = (int)print.OutNames.Get(o), index = (int)print.OutNames.Get(o + 1), set = (int)print.OutNames.Get(o + 2);
                string name = kind == PrintRules.KindLift ? s.Lifts[index].Name : s.Trails[index].Name;
                r.Along += set == PrintRules.SetAlong ? 1 : 0;
                r.Beside += set == PrintRules.SetBeside ? 1 : 0;
                r.Numbers += set == PrintRules.SetNumber ? 1 : 0;
                if (set == PrintRules.SetLost)
                    r.Lost.Add(name);
                if (set == PrintRules.SetNumber)
                    r.NumberNames.Add(name);
                else if (set != PrintRules.SetLost && print.OutNames.Get(o + 3) >= (kind == PrintRules.KindLift ? PrintRules.CostLiftOverTrail : PrintRules.CostCross))
                    r.Crossing.Add(name);
            }
            r.Work = print;
            r.Strings = ps.Strings;
            var owners = new List<string>();
            for (int o = 0; o + Printer.NameStride <= print.OutNames.Count; o += Printer.NameStride)
                owners.Add((int)print.OutNames.Get(o) == PrintRules.KindLift ? s.Lifts[(int)print.OutNames.Get(o + 1)].Name : s.Trails[(int)print.OutNames.Get(o + 1)].Name);
            r.Overlaps = PrintGate.Overlaps(print.OutBoxes, Printer.BoxStride, k => k < 0 ? "a base or peak" : owners[k]);
            r.Lines = wk.OvLines;
            r.Clicks = PrintClicks.Of(Arr(print.OutBoxes), Printer.BoxStride);
            return r;
        }

        /// <summary>Cuts the longest trails in two until there are <paramref name="want"/>, for a sheet with more trails than the captures have.</summary>
        public static void Lengthen(Scene s, int want)
        {
            string[] first = { "Aspen", "Birch", "Cedar", "Drifter", "Eagle", "Foxtail", "Granite", "Hickory", "Iron", "Juniper", "Kestrel", "Lantern" }, last = { "Run", "Alley", "Chute", "Bend", "Glade" };
            for (int made = 0; s.Trails.Count < want; made++)
            {
                TrailIn t = s.Trails.Where(q => !q.Loop).OrderByDescending(q => q.Pts.Zip(q.Pts.Skip(1), (a, b) => math.distance(a, b)).Sum()).First();
                if (t.Pts.Length < 6)
                    t.Pts = Enumerable.Range(0, 9).Select(q => q * (t.Pts.Length - 1) / 8f).Select(u => math.lerp(t.Pts[(int)u], t.Pts[math.min((int)u + 1, t.Pts.Length - 1)], u - (int)u)).ToArray();
                int cut = t.Pts.Length / 2;
                s.Trails.Add(new TrailIn { Name = first[made % first.Length] + " " + last[made % last.Length], Kind = t.Kind, Band = 1 + made % 4, WidthM = t.WidthM, GradePct = t.GradePct, Pts = t.Pts.Skip(cut).ToArray() });
                t.Pts = t.Pts.Take(cut + 1).ToArray();
            }
        }

        /// <summary>Japanese names for every trail and lift, and one trail in Thai, which no face here draws: it keeps its number.</summary>
        public static void Japanese(Scene s)
        {
            string[] first = { "白樺", "銀嶺", "もみの木", "朝日", "北風", "雪うさぎ", "カモシカ", "大滝" }, last = { "ゲレンデ", "コース", "の沢", "尾根" };
            for (int i = 0; i < s.Trails.Count; i++)
                s.Trails[i].Name = i == 1 ? "ทางลาดหิมะ" : first[i % first.Length] + last[(i / first.Length + i) % last.Length];
            for (int i = 0; i < s.Lifts.Count; i++)
                s.Lifts[i].Name = first[(i + 3) % first.Length] + (i % 2 == 0 ? "リフト" : "ゴンドラ");
        }

        /// <summary>The boxes (x, y, w, h) of the pictogram rows a writer drew.</summary>
        internal static List<float4> BadgeBoxes(this PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>> w)
        {
            var list = new List<float4>();
            HFloats all = HFloats.New();
            w.PlanBadges(ref all);
            for (int k = 0; k + 3 < all.Count; k += 4)
                list.Add(new float4(all.Get(k), all.Get(k + 1), all.Get(k + 2), all.Get(k + 3)));
            return list;
        }

        private static void Save(Printed p, string outDir, string name) =>
            File.WriteAllBytes(Path.Combine(outDir, name + ".png"), Png.EncodeRgb(Rgb(p.Canvas, p.W * p.H), p.W, p.H));

        private static void Tell(Printed p, string what, Action<bool, string, string> check, Action<string> info)
        {
            info($"{what}: {p.W} x {p.H}, scale {p.St.V.Scale:F3} px/m, az {p.St.V.AzDeg:F0}, names along {p.Along} beside {p.Beside}, numbers {p.Numbers} ({string.Join(", ", p.NumberNames)}), paint {p.PaintMs:F0} ms, lines and names {p.PrintMs:F0} ms");
            if (p.Crossing.Count > 0)
                info($"{what}: over a line, with no other place free: {string.Join(", ", p.Crossing)}");
            CheckLabels(p, what, check);
            // the names are PrintWork's: the poster's writer places pictograms and road names only
            var kinds = new List<int>();
            for (int k = 0; k + PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.PlacedStride <= p.Letters.Placed.Count; k += PosterWork<HItems<byte>, HItems<int>, HFloats, HItems<uint>>.PlacedStride)
                kinds.Add((int)p.Letters.Placed.Get(k));
            int twice = kinds.Count(k => k != 3 && k != 4 && k != 6 && k != 7);
            check(twice == 0, "PR-twice", $"{what}: {twice} names of the poster's own writer beside the printed ones ({kinds.Count} pictogram rows and road names)");
        }

        private static string LengthText(float m) => s_Imperial ? (m * 1.09361f < 500f ? $"{Math.Round(m * 1.09361f):#,0} yd" : $"{m / 1609.344f:0.0} mi") : m < 1000f ? $"{Math.Round(m):#,0} m" : $"{m / 1000f:0.0} km";

        /// <summary>The trail table's rows and the split's shapes, as the catalog's LengthM, TopM, BottomM and DropM give them in the game. An
        /// area's length is its fall line, from its highest to its lowest edge.</summary>
        internal static PrintSheet.Facts TrailFacts(Scene s, bool eu, out float longestM)
        {
            longestM = 0f;
            var p = new PrintSheet.Facts();
            Field f = s.Field();
            for (int i = 0; i < s.Trails.Count; i++)
            {
                TrailIn t = s.Trails[i];
                float len = 0f, top = float.MinValue, low = float.MaxValue;
                float2 a = default, b = default;
                for (int q = 0; q < t.Pts.Length; q++)
                {
                    if (q > 0)
                        len += math.distance(t.Pts[q], t.Pts[q - 1]);
                    float h = f.Height(t.Pts[q].x, t.Pts[q].y);
                    if (h > top)
                    {
                        top = h;
                        a = t.Pts[q];
                    }
                    if (h < low)
                    {
                        low = h;
                        b = t.Pts[q];
                    }
                }
                int cls = (int)DisplayUnits.EuClassOf(t.Band, t.GradePct);
                p.Trails.Add(new PrintSheet.TrailRow { Number = int.TryParse(NumberText(s, i), out int no) ? no : 0, Name = t.Name, Shape = PosterRules.MarkShape(t.Band, cls, eu), Color = PosterRules.MarkColor(t.Band, cls, eu),
                    Length = LengthText(t.Loop ? math.distance(a, b) : len), Top = Height(top), Bottom = Height(low), Drop = Height(PrintSheet.Drop(top, low, s_Imperial ? 3.28084f : 1f)) });
                longestM = math.max(longestM, t.Loop ? math.distance(a, b) : len);
            }
            PrintSheet.Sort(p.Trails);
            for (int b = 0; b < 5 && !eu; b++)
                if (s.Trails.Any(t => math.clamp(t.Band, 0, 4) == b))
                    p.ShareShapes.Add(PosterRules.MarkShape(b, 0, false));
            for (int c = 0; c <= 5 && eu; c++)
                if (s.Trails.Any(t => (int)DisplayUnits.EuClassOf(t.Band, t.GradePct) == c))
                    p.ShareShapes.Add(PosterRules.MarkShape(0, c, true));
            return p;
        }

        /// <summary>The key and the color bar in European grading, as the hub's FactsOf fills them.</summary>
        private static void European(PosterRules.Facts fx, Scene s)
        {
            float3[] colors = { PosterRules.Flat, PosterRules.Green, PosterRules.Blue, PosterRules.Red, PosterRules.Black, PosterRules.Route };
            string[] words = { "", "Green", "Blue", "Red", "Black", "Ski route" };
            fx.Key.Clear();
            fx.ShareCounts.Clear();
            fx.ShareColors.Clear();
            for (int c = 0; c <= 5; c++)
            {
                int n = s.Trails.Count(t => (int)DisplayUnits.EuClassOf(t.Band, t.GradePct) == c);
                if (n == 0)
                    continue;
                fx.ShareCounts.Add(n);
                fx.ShareColors.Add(colors[c]);
                if (c > 0)
                    fx.Key.Add(new PosterRules.KeyRow { Shape = PosterRules.MarkShape(0, c, true), Color = PosterRules.MarkColor(0, c, true), Word = words[c] });
            }
        }

        /// <summary>The poster in one of the two layouts (PrintSheet.Beside, Over): the paintings, the band, and the trail list's own sheet when
        /// it is long. Returns the share of the sheet the whole mountain takes.</summary>
        internal static float PrintPoster(Scene scene, string tag, int layout, string outDir, HItems<byte> font, Action<bool, string, string> check, Action<string> info, bool eu = false)
        {
            s_Imperial = scene.Imperial;
            const int W = PosterRules.PosterW, H = PosterRules.PosterH;
            PosterRules.Facts fx = FactsOf(scene, scene.Field(), out _, out _);
            if (eu)
                European(fx, scene);
            PrintSheet.Facts p = TrailFacts(scene, eu, out float longestM);
            fx.StatValue[3] = LengthText(longestM);   // the trail table's own figure
            int paintH = H - PrintSheet.BandHeight(fx, p);
            Parts.Split split = Parts.Of(scene);
            int n = split.Count > 1 ? split.Count : 0;
            float az = GameAzimuth(scene);
            var boxes = new PosterRules.InsetLayout[n];
            var cmd = new List<float>();
            var strings = new List<string>();
            var edge = new List<float>();
            PosterRules.Neatline(cmd, edge, new PosterRules.Size { W = W, PaintH = paintH, H = H });
            string what = $"{tag} {(layout == PrintSheet.Over ? "over" : "beside")}";
            Printed main;
            while (true)
            {
                int mw = PrintSheet.MainW(layout, n, W);
                bool all = true;
                main = Print(scene, az, mw, paintH, true, PrintRules.PosterShare, fx, (lines, taken, ground, icons) =>
                {
                    if (n > 0 && layout == PrintSheet.Over)
                        all = PrintSheet.Place(W, paintH, n, lines, ground, icons, taken, boxes);
                    var keep = new List<float4>();
                    if (layout == PrintSheet.Over && all)
                        keep.AddRange(boxes.Select(b => new float4(b.X, b.Y, b.W, b.H)));
                    for (int i = 0; i + 3 < edge.Count; i += 4)
                        keep.Add(new float4(edge[i], edge[i + 1], edge[i + 2], edge[i + 3]));
                    return keep.ToArray();
                }, font, eu);
                if (all)
                    break;
                info($"{what}: no free ground for {n} small pictures, the layout beside is taken");
                layout = PrintSheet.Beside;
            }
            Tell(main, what, check, info);
            for (int k = 0; k < n && layout == PrintSheet.Beside; k++)
                boxes[k] = PrintSheet.Column(W, paintH, n, k);
            var canvas = HItems<uint>.New();
            canvas.Resize(W * H);
            uint paper = TrailMapRules.PackRgba(PosterRules.PanoPaper);
            for (int i = 0; i < W * H; i++)
                canvas.Set(i, paper);
            Copy(main.Canvas, main.W, main.H, canvas, W, 0, 0);
            float[] whole = Arr(main.Lines);
            int drawn = main.Drawn;
            for (int k = 0; k < n; k++)
            {
                PosterRules.InsetLayout lay = boxes[k];
                Scene ps = scene.PartOf(k, split.Trail, split.LiftBase, split.LiftTop);
                Printed small = Print(ps, float.NaN, lay.PicW, lay.PicH, false, PrintRules.PosterShare * PrintSheet.SmallType, fx, (lines, taken, ground, icons) => new[] { PrintSheet.LocatorBox(lay.PicW, lay.PicH, main.W / (float)main.H, lines) }, font, eu, paintH);
                Tell(small, $"{what} \"{split.Names[k]}\"", check, info);
                Copy(small.Canvas, small.W, small.H, canvas, W, (int)lay.PicX, (int)lay.PicY);
                drawn |= small.Drawn;
                float4 at = small.Kept[0] + new float4(lay.PicX, lay.PicY, 0f, 0f);
                PrintSheet.Thumb(ref main.Bare, main.W, main.H, ref canvas, W, (int4)at, PrintSheet.ThumbLighten);
                PosterRules.DrawInset(cmd, strings, lay, split.Names[k], new float2(-1f));
                int part = k;
                PrintSheet.Locator(cmd, at, whole, t => split.Trail[t] == part, l => split.LiftBase[l] == part || split.LiftTop[l] == part, lay.K);
            }
            PrintSheet.Band(fx, p, W, paintH, H, !main.Cartouche, strings, cmd);
            // the neatline goes over everything: its commands were added first
            var line = cmd.GetRange(0, PosterRules.Stride * 12);
            cmd.RemoveRange(0, line.Count);
            cmd.AddRange(line);
            Finish(canvas, W, H, paintH, strings, cmd, font, drawn, Path.Combine(outDir, $"poster-{tag}-{(layout == PrintSheet.Over ? "over" : "beside")}.png"));
            float share = (main.W * (float)paintH - (layout == PrintSheet.Over ? boxes.Sum(b => b.W * b.H) : 0f)) / (W * (float)H);
            info($"{what}: the whole mountain covers {100f * share:F0} % of the sheet ({100f * main.W * paintH / (W * (float)H):F0} % with what lies over it), band {H - paintH} px, trails {p.Trails.Count}{(PrintSheet.OwnSheet(p.Trails.Count) ? " on a sheet of their own" : "")}");
            if (PrintSheet.OwnSheet(p.Trails.Count))
                TrailSheetPicture(fx, p, font, Path.Combine(outDir, $"poster-{tag}-trails.png"));
            return share;
        }

        internal static void TrailSheetPicture(PosterRules.Facts fx, PrintSheet.Facts p, HItems<byte> font, string path)
        {
            const int W = PosterRules.PosterW, H = PosterRules.PosterH;
            var canvas = HItems<uint>.New();
            canvas.Resize(W * H);
            var cmd = new List<float>();
            var strings = new List<string>();
            PrintSheet.TrailSheet(fx, p, W, H, strings, cmd);
            PosterRules.Neatline(cmd, new List<float>(), new PosterRules.Size { W = W, PaintH = H, H = H });
            Finish(canvas, W, H, H, strings, cmd, font, 0, path);
        }

        private static void Finish(HItems<uint> canvas, int w, int h, int paintH, List<string> strings, List<float> cmd, HItems<byte> font, int drawn, string path)
        {
            var glyphs = HFloats.New();
            Pictos.Table(ref glyphs);
            var frame = Writer(canvas, w, h, paintH, strings, cmd, new List<float>(), font, PosterRules.LetteringOf(paintH), glyphs);
            frame.DrawnBefore = drawn;
            frame.Run();
            File.WriteAllBytes(path, Png.EncodeRgb(Rgb(frame.Canvas, w * h), w, h));
        }

        /// <summary>--harness DIR: what the hub's binding holds for this scene, for the hub harness (mod/SkiResortUI/harness): panorama-TAG-K.png
        /// (the hub's picture at half size; 0 = the whole mountain, then the areas) and panorama-TAG.js (TrailMapArea, TrailMapPanoName, the lifts' areas).
        /// Entities: trail i is 201 + i, lift i 301 + i, base i 501 + i.</summary>
        public static void Harness(Scene scene, string tag, string dir, Action<bool, string, string> check, Action<string> info)
        {
            string fonts = FontDir();
            if (fonts == null || !LoadFonts(fonts, out HItems<byte> font, out _))
                return;
            Directory.CreateDirectory(dir);
            const int Px = 1024;
            // as PanoramaSystem.Hub: no plate, and the panel draws the compass over a corner without names
            const float Corner = TrailMapRules.PanoCompassShare * Px;
            float4[] Keep(float[] a, List<float4> b, float[] c, List<float2> d) => new[] { new float4(Px - Corner, 0f, Corner, Corner) };
            PosterRules.Facts fx = FactsOf(scene, scene.Field(), out _, out _);
            Parts.Split split = Parts.Of(scene);
            int n = split.Count > 1 ? split.Count : 0;
            var views = new List<object>();
            var areas = new List<object>();
            for (int k = -1; k < n; k++)
            {
                Printed v = k < 0 ? Print(scene, GameAzimuth(scene), Px, Px, true, PrintRules.HubShare, fx, Keep, font, false, 0, true)
                    : Print(scene.PartOf(k, split.Trail, split.LiftBase, split.LiftTop), float.NaN, Px, Px, false, PrintRules.HubShare, fx, Keep, font, false, 0, true);
                Tell(v, $"{tag} hub {(k < 0 ? "whole" : split.Names[k])}", check, info);
                byte[] rgb = Rgb(v.Canvas, Px * Px), half = new byte[rgb.Length / 4];
                for (int i = 0; i < half.Length; i++)
                {
                    int at = (i / 3 / (Px / 2) * 2 * Px + i / 3 % (Px / 2) * 2) * 3 + i % 3;
                    half[i] = (byte)((rgb[at] + rgb[at + 3] + rgb[at + 3 * Px] + rgb[at + 3 * Px + 3] + 2) / 4);
                }
                File.WriteAllBytes(Path.Combine(dir, $"panorama-{tag}-{k + 1}.png"), Png.EncodeRgb(half, Px / 2, Px / 2));
                var names = new List<object>();
                foreach (PrintClicks.Box b in v.Clicks)
                {
                    int kind = 2, index, at = b.Owner * Printer.NameStride;
                    string text;
                    if (b.Owner >= 0)
                    {
                        kind = (int)v.Work.OutNames.Get(at);
                        index = (int)v.Work.OutNames.Get(at + 1);
                        text = kind == PrintRules.KindLift ? scene.Lifts[index].Name : scene.Trails[index].Name;
                    }
                    else
                    {
                        text = v.Strings[(int)v.Work.Points.Get((-1 - b.Owner) * Printer.PointStride + 3)];
                        index = scene.Bases.FindIndex(q => q.Name == text);
                        if (index < 0)
                            continue;   // a peak's height
                    }
                    float2 c = b.Center * TrailMapRules.MapUnits / Px, half2 = b.Half * TrailMapRules.MapUnits / Px;
                    names.Add(new { kind, entity = new { index = (kind == 2 ? 501 : kind == PrintRules.KindLift ? 301 : 201) + index, version = 1 }, name = text,
                        number = b.Owner >= 0 && (int)v.Work.OutNames.Get(at + 2) == PrintRules.SetNumber, x = Math.Round(c.x, 1), y = Math.Round(c.y, 1), w = Math.Round(2f * half2.x, 1),
                        h = Math.Round(2f * half2.y, 1), angle = Math.Round(b.AngleDeg, 1) });
                }
                views.Add(new { pano = $"/harness/panorama-{tag}-{k + 1}.png", panoAzDeg = v.St.AzDeg, panoMask = v.Drawn, panoNames = names });
                if (k >= 0)
                    areas.Add(new { id = k + 1, name = split.Names[k], picture = true, poster = true, view = (int)math.round(v.St.AzDeg / 15f) % 24 });
            }
            string json = System.Text.Json.JsonSerializer.Serialize(new { views, areas,
                lifts = scene.Lifts.Select((l, i) => new { name = l.Name, area = n > 0 ? split.LiftBase[i] + 1 : 0, areaTop = n > 0 ? split.LiftTop[i] + 1 : 0 }) });
            File.WriteAllText(Path.Combine(dir, $"panorama-{tag}.js"), "// Generated by tests/PanoramaBatch --parts --print --harness (do not edit).\nwindow.SkiPanorama = window.SkiPanorama || {};\n" +
                $"window.SkiPanorama[\"{tag}\"] = {json.Replace("},{\"kind\"", "},\n{\"kind\"")};\n");
            info($"harness: panorama-{tag}.js with {views.Count} views in {dir}");
        }

        /// <summary>One printed picture of the whole mountain, for the scene run.</summary>
        public static void PrintCheck(Scene scene, string tag, Action<bool, string, string> check, Action<string> info)
        {
            string dir = FontDir();
            if (dir == null || !LoadFonts(dir, out HItems<byte> font, out _))
            {
                info("SKIP printed map: no game install found (it draws with the game's own fonts)");
                return;
            }
            Tell(Print(scene, GameAzimuth(scene), 2560, 1800, true, PrintRules.PosterShare * 1.05f, FactsOf(scene, scene.Field(), out _, out _), null, font, false), tag + " printed", check, info);
        }

        /// <summary>The whole mountain, both poster layouts and the parts. <paramref name="eu"/>: the poster alone, in European grading.</summary>
        public static void PrintPictures(Scene scene, string tag, string outDir, Action<bool, string, string> check, Action<string> info, bool eu = false, string only = null)
        {
            string dir = FontDir();
            if (dir == null || !LoadFonts(dir, out HItems<byte> font, out _))
            {
                info("SKIP printed maps: no game install found (they draw with the game's own fonts)");
                return;
            }
            s_Imperial = scene.Imperial;
            if (eu)
            {
                PrintPoster(scene, tag + "-eu", PrintSheet.Beside, outDir, font, check, info, true);
                return;
            }
            PosterRules.Facts fx = FactsOf(scene, scene.Field(), out _, out _);
            bool Want(string what) => only == null || only == what;
            if (Want("whole"))
            {
                Printed whole = Print(scene, GameAzimuth(scene), 2560, 1800, true, PrintRules.PosterShare * 1.05f, fx, null, font, false);
                Tell(whole, tag + " whole", check, info);
                Save(whole, outDir, $"print-{tag}-whole");
            }
            Parts.Split split = Parts.Of(scene);
            if (Want("beside"))
                PrintPoster(scene, tag, PrintSheet.Beside, outDir, font, check, info);
            if (split.Count > 1 && Want("over"))
                PrintPoster(scene, tag, PrintSheet.Over, outDir, font, check, info);
            for (int k = 0; Want("parts") && split.Count > 1 && k < split.Count; k++)
            {
                Scene ps = scene.PartOf(k, split.Trail, split.LiftBase, split.LiftTop);
                Printed p = Print(ps, float.NaN, 1400, 1100, false, PrintRules.HubShare, fx, null, font, false);
                Tell(p, $"{tag} \"{split.Names[k]}\"", check, info);
                Save(p, outDir, $"print-{tag}-part{k}");
            }
        }
    }
}
